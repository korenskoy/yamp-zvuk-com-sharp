using ZvukApiSharp.Models;
using ZvukPlayer.Models;

namespace ZvukPlayer.Services;

/// <summary>Трек лайкнули или сняли лайк — точка подключения Last.fm love/unlove.</summary>
public sealed class TrackLoveEventArgs : EventArgs
{
    public required TrackItem Track { get; init; }
    public required bool IsLoved { get; init; }
}

/// <summary>
/// Единый источник состояния «лайкнуто» и единственная точка переключения лайков.
/// Порт CollectionService из yamp-zvuk-com: идентификаторы грузятся одним запросом
/// userCollection, переключение оптимистичное — множество меняется сразу, а при ошибке
/// откатывается. Раньше лайк читался из collectionItemData, которого большинство запросов
/// не селектит, поэтому сердечки почти везде оставались пустыми.
/// Используется с UI-потока: продолжения намеренно возвращаются в него (без ConfigureAwait(false)).
/// </summary>
public sealed class CollectionService
{
    private readonly ZvukService _zvuk;
    private readonly CacheService _cache;
    private readonly LogService _log;
    private readonly object _gate = new();

    private HashSet<string> _tracks = NewSet();
    private HashSet<string> _artists = NewSet();
    private HashSet<string> _releases = NewSet();
    private HashSet<string> _playlists = NewSet();
    private Task? _loading;

    public CollectionService(ZvukService zvuk, CacheService cache, LogService log)
    {
        _zvuk = zvuk;
        _cache = cache;
        _log = log;
        // Смена токена — лайки прошлого аккаунта не должны утечь в новую сессию.
        _zvuk.ClientChanged += (_, _) => Reset();
    }

    public bool IsLoaded { get; private set; }

    /// <summary>Растёт при каждом изменении набора плейлистов — сайдбару пора перечитать список.</summary>
    public int PlaylistsVersion { get; private set; }

    /// <summary>Любой лайк изменился — страницы обновляют свои индикаторы.</summary>
    public event EventHandler? Changed;

    /// <summary>Трек лайкнут или снят с лайка — на это подписывается интеграция с Last.fm.</summary>
    public event EventHandler<TrackLoveEventArgs>? TrackLoveChanged;

    public bool IsTrackLiked(string id) { lock (_gate) return _tracks.Contains(id); }
    public bool IsArtistLiked(string id) { lock (_gate) return _artists.Contains(id); }
    public bool IsReleaseLiked(string id) { lock (_gate) return _releases.Contains(id); }
    public bool IsPlaylistLiked(string id) { lock (_gate) return _playlists.Contains(id); }

    /// <summary>Проставить состояние лайка элементам, построенным из ответа API.</summary>
    public void SyncLikes(IEnumerable<TrackItem> items)
    {
        foreach (var item in items) item.IsLiked = IsTrackLiked(item.Id);
    }

    public void Reset()
    {
        lock (_gate)
        {
            _tracks = NewSet();
            _artists = NewSet();
            _releases = NewSet();
            _playlists = NewSet();
            _loading = null;
        }
        IsLoaded = false;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Загрузить коллекцию один раз за сессию; параллельные вызовы делят одну задачу.</summary>
    public Task EnsureLoadedAsync(CancellationToken ct = default)
    {
        if (IsLoaded || !_zvuk.IsAuthorized) return Task.CompletedTask;
        lock (_gate) return _loading ??= LoadAsync(ct);
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        try
        {
            var collection = await _zvuk.Client.GetCollectionAsync(ct);
            lock (_gate)
            {
                _tracks = Ids(collection.Tracks);
                _artists = Ids(collection.Artists);
                _releases = Ids(collection.Releases);
                _playlists = Ids(collection.Playlists);
            }
            IsLoaded = true;
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            // Сбрасываем задачу, но не IsLoaded — следующий вызов попробует снова.
            lock (_gate) _loading = null;
            _log.LogLocal("loadCollection", ex.ToString());
        }
    }

    private static HashSet<string> NewSet() => new(StringComparer.Ordinal);

    private static HashSet<string> Ids(IEnumerable<CollectionItem> items) =>
        items.Select(i => i.Id).Where(id => !string.IsNullOrEmpty(id)).Select(id => id!).ToHashSet(StringComparer.Ordinal);

    // --- Переключение лайков ---

    public async Task ToggleTrackLikeAsync(TrackItem track, CancellationToken ct = default)
    {
        var liked = await ToggleAsync(_tracks, track.Id, "Track",
            id => _zvuk.Client.LikeTrackAsync(id, ct), id => _zvuk.Client.UnlikeTrackAsync(id, ct));
        if (liked == null) return;
        track.IsLiked = liked.Value;
        _cache.InvalidateLikedTracks();
        _cache.InvalidateTrack(track.Id);
        TrackLoveChanged?.Invoke(this, new TrackLoveEventArgs { Track = track, IsLoved = liked.Value });
    }

    public async Task ToggleArtistLikeAsync(string artistId, CancellationToken ct = default)
    {
        if (await ToggleAsync(_artists, artistId, "Artist",
                id => _zvuk.Client.LikeArtistAsync(id, ct), id => _zvuk.Client.UnlikeArtistAsync(id, ct)) == null) return;
        _cache.InvalidateArtist(artistId);
    }

    public async Task ToggleReleaseLikeAsync(string releaseId, CancellationToken ct = default)
    {
        if (await ToggleAsync(_releases, releaseId, "Release",
                id => _zvuk.Client.LikeReleaseAsync(id, ct), id => _zvuk.Client.UnlikeReleaseAsync(id, ct)) == null) return;
        _cache.InvalidateRelease(releaseId);
    }

    public async Task TogglePlaylistLikeAsync(string playlistId, CancellationToken ct = default)
    {
        if (await ToggleAsync(_playlists, playlistId, "Playlist",
                id => _zvuk.Client.LikePlaylistAsync(id, ct), id => _zvuk.Client.UnlikePlaylistAsync(id, ct)) == null) return;
        _cache.InvalidatePlaylist(playlistId);
        _cache.InvalidateUserPlaylists();
        PlaylistsVersion++;
    }

    /// <summary>
    /// Оптимистичное переключение: множество меняется до запроса и откатывается при ошибке.
    /// Возвращает новое состояние лайка либо null, если операция не удалась.
    /// </summary>
    private async Task<bool?> ToggleAsync(HashSet<string> set, string id, string kind,
        Func<string, Task<bool>> like, Func<string, Task<bool>> unlike)
    {
        if (string.IsNullOrEmpty(id)) return null;
        bool wasLiked;
        lock (_gate)
        {
            wasLiked = set.Contains(id);
            if (wasLiked) set.Remove(id); else set.Add(id);
        }
        Changed?.Invoke(this, EventArgs.Empty);
        try
        {
            if (wasLiked ? await unlike(id) : await like(id)) return !wasLiked;
            throw new InvalidOperationException("API ответил отказом");
        }
        catch (Exception ex)
        {
            lock (_gate) { if (wasLiked) set.Add(id); else set.Remove(id); }
            Changed?.Invoke(this, EventArgs.Empty);
            _log.LogLocal($"{(wasLiked ? "unlike" : "like")}{kind} {id}", ex.ToString());
            return null;
        }
    }
}
