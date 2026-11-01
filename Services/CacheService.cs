using ZvukApiSharp;
using ZvukApiSharp.Models;

namespace ZvukPlayer.Services;

/// <summary>
/// TTL-кэш сущностей и результатов запросов поверх ZvukClient.
/// Порт CacheService из yamp-zvuk-com (macOS): те же TTL, лимиты и вытеснение по времени вставки.
/// При смене токена (ZvukService.ClientChanged) кэш полностью сбрасывается.
/// </summary>
public sealed class CacheService
{
    private sealed class CacheEntry<T>
    {
        public required T Value { get; init; }
        public required DateTime InsertedAt { get; init; }
        public required TimeSpan Ttl { get; init; }
        public bool IsExpired => DateTime.UtcNow - InsertedAt > Ttl;
    }

    private static class TTL
    {
        public static readonly TimeSpan StableEntity = TimeSpan.FromMinutes(30);
        public static readonly TimeSpan SimplePlaylist = TimeSpan.FromMinutes(10);
        public static readonly TimeSpan FullPlaylist = TimeSpan.FromMinutes(5);
        public static readonly TimeSpan Lyrics = TimeSpan.FromHours(1);
        public static readonly TimeSpan QueryResult = TimeSpan.FromMinutes(2);
        public static readonly TimeSpan Recommendations = TimeSpan.FromMinutes(30);
        public static readonly TimeSpan Stream = TimeSpan.FromMinutes(9);
    }

    private static class Limits
    {
        public const int Tracks = 2000;
        public const int Artists = 500;
        public const int Releases = 500;
        public const int Playlists = 100;
        public const int SimplePlaylists = 200;
        public const int Lyrics = 200;
        public const int Streams = 500;
    }

    /// <summary>Размер страницы лайкнутых треков и потолок числа страниц (защита от бесконечного курсора).</summary>
    private const int LikedTracksPageSize = 100;
    private const int LikedTracksMaxPages = 50;

    /// <summary>Весь каталог радио забирается одним запросом — станций в нём около 160.</summary>
    private const int RadioCatalogueLimit = 200;

    private readonly ZvukService _zvuk;
    private readonly object _gate = new();

    // Кэши сущностей
    private readonly Dictionary<string, CacheEntry<Track>> _tracks = new();
    private readonly Dictionary<string, CacheEntry<Artist>> _artists = new();
    private readonly Dictionary<string, CacheEntry<Release>> _releases = new();
    private readonly Dictionary<string, CacheEntry<Playlist>> _playlists = new();
    private readonly Dictionary<string, CacheEntry<SimplePlaylist>> _simplePlaylists = new();
    private readonly Dictionary<string, CacheEntry<Lyrics?>> _lyrics = new();
    private readonly Dictionary<string, CacheEntry<string>> _streams = new();

    // Кэши результатов запросов
    private CacheEntry<string[]>? _likedTrackIds;
    private CacheEntry<string[]>? _userPlaylistIds;
    private CacheEntry<string[]>? _editorialPlaylistIds;
    private CacheEntry<IReadOnlyList<RadioStation>>? _radioStations;
    private CacheEntry<HiddenCollection>? _hiddenCollection;
    private CacheEntry<DynamicBlock>? _recommendations;
    private Task<DynamicBlock>? _recommendationsInflight;
    private int _recommendationsInflightGeneration;
    private readonly Dictionary<string, CacheEntry<GridPage>> _grids = new();

    public CacheService(ZvukService zvuk)
    {
        _zvuk = zvuk;
        _zvuk.ClientChanged += (_, _) => InvalidateAll();
    }

    private ZvukClient Client => _zvuk.Client;

    // --- Треки ---

    public async Task<Track?> GetTrackAsync(string id, CancellationToken ct = default) =>
        (await GetTracksAsync(new[] { id }, ct).ConfigureAwait(false)).FirstOrDefault();

    public async Task<IReadOnlyList<Track>> GetTracksAsync(IReadOnlyList<string> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0) return Array.Empty<Track>();

        var result = new Dictionary<string, Track>();
        var missing = new List<string>();
        lock (_gate)
        {
            foreach (var id in ids)
            {
                if (_tracks.TryGetValue(id, out var entry) && !entry.IsExpired)
                    result[id] = entry.Value;
                else
                    missing.Add(id);
            }
        }

        if (missing.Count > 0)
        {
            var fetched = await Client.GetTracksAsync(missing, ct).ConfigureAwait(false);
            lock (_gate)
            {
                foreach (var track in fetched)
                {
                    _tracks[track.Id] = new CacheEntry<Track> { Value = track, InsertedAt = DateTime.UtcNow, Ttl = TTL.StableEntity };
                    result[track.Id] = track;
                }
                EvictIfNeeded(_tracks, Limits.Tracks);
            }
        }

        return ids.Where(result.ContainsKey).Select(id => result[id]).ToArray();
    }

    // --- Артисты ---

    public async Task<Artist?> GetArtistAsync(string id, bool withReleases = false, bool withPopularTracks = false,
        bool withRelatedArtists = false, bool withDescription = false, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_artists.TryGetValue(id, out var entry) && !entry.IsExpired)
            {
                var cached = entry.Value;
                var satisfies =
                    (!withReleases || cached.Releases.Count > 0) &&
                    (!withPopularTracks || cached.PopularTracks.Count > 0) &&
                    (!withRelatedArtists || cached.RelatedArtists.Count > 0) &&
                    (!withDescription || cached.Description != null);
                if (satisfies) return cached;
            }
        }

        var artist = await Client.GetArtistAsync(id, withReleases, withPopularTracks: withPopularTracks,
            withRelatedArtists: withRelatedArtists, withDescription: withDescription, ct: ct).ConfigureAwait(false);
        if (artist != null)
        {
            lock (_gate)
            {
                _artists[id] = new CacheEntry<Artist> { Value = artist, InsertedAt = DateTime.UtcNow, Ttl = TTL.StableEntity };
                EvictIfNeeded(_artists, Limits.Artists);
            }
        }
        return artist;
    }

    public async Task<IReadOnlyList<Artist>> GetArtistsAsync(IReadOnlyList<string> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0) return Array.Empty<Artist>();

        var result = new Dictionary<string, Artist>();
        var missing = new List<string>();
        lock (_gate)
        {
            foreach (var id in ids)
            {
                if (_artists.TryGetValue(id, out var entry) && !entry.IsExpired)
                    result[id] = entry.Value;
                else
                    missing.Add(id);
            }
        }

        if (missing.Count > 0)
        {
            var fetched = await Client.GetArtistsAsync(missing, ct: ct).ConfigureAwait(false);
            lock (_gate)
            {
                foreach (var artist in fetched)
                {
                    _artists[artist.Id] = new CacheEntry<Artist> { Value = artist, InsertedAt = DateTime.UtcNow, Ttl = TTL.StableEntity };
                    result[artist.Id] = artist;
                }
                EvictIfNeeded(_artists, Limits.Artists);
            }
        }

        return ids.Where(result.ContainsKey).Select(id => result[id]).ToArray();
    }

    // --- Релизы ---

    public async Task<Release?> GetReleaseAsync(string id, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_releases.TryGetValue(id, out var entry) && !entry.IsExpired)
                return entry.Value;
        }

        var release = await Client.GetReleaseAsync(id, ct).ConfigureAwait(false);
        if (release != null)
        {
            lock (_gate)
            {
                _releases[id] = new CacheEntry<Release> { Value = release, InsertedAt = DateTime.UtcNow, Ttl = TTL.StableEntity };
                EvictIfNeeded(_releases, Limits.Releases);
            }
        }
        return release;
    }

    public async Task<IReadOnlyList<Release>> GetReleasesAsync(IReadOnlyList<string> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0) return Array.Empty<Release>();

        var result = new Dictionary<string, Release>();
        var missing = new List<string>();
        lock (_gate)
        {
            foreach (var id in ids)
            {
                if (_releases.TryGetValue(id, out var entry) && !entry.IsExpired)
                    result[id] = entry.Value;
                else
                    missing.Add(id);
            }
        }

        if (missing.Count > 0)
        {
            var fetched = await Client.GetReleasesAsync(missing, ct: ct).ConfigureAwait(false);
            lock (_gate)
            {
                foreach (var release in fetched)
                {
                    _releases[release.Id] = new CacheEntry<Release> { Value = release, InsertedAt = DateTime.UtcNow, Ttl = TTL.StableEntity };
                    result[release.Id] = release;
                }
                EvictIfNeeded(_releases, Limits.Releases);
            }
        }

        return ids.Where(result.ContainsKey).Select(id => result[id]).ToArray();
    }

    // --- Плейлисты ---

    public async Task<Playlist?> GetPlaylistAsync(string id, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_playlists.TryGetValue(id, out var entry) && !entry.IsExpired)
                return entry.Value;
        }

        var playlist = await Client.GetPlaylistAsync(id, ct).ConfigureAwait(false);
        if (playlist != null)
        {
            lock (_gate)
            {
                _playlists[id] = new CacheEntry<Playlist> { Value = playlist, InsertedAt = DateTime.UtcNow, Ttl = TTL.FullPlaylist };
                EvictIfNeeded(_playlists, Limits.Playlists);
            }
        }
        return playlist;
    }

    public async Task<IReadOnlyList<SimplePlaylist>> GetSimplePlaylistsAsync(IReadOnlyList<string> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0) return Array.Empty<SimplePlaylist>();

        var result = new Dictionary<string, SimplePlaylist>();
        var missing = new List<string>();
        lock (_gate)
        {
            foreach (var id in ids)
            {
                if (_simplePlaylists.TryGetValue(id, out var entry) && !entry.IsExpired)
                    result[id] = entry.Value;
                else
                    missing.Add(id);
            }
        }

        if (missing.Count > 0)
        {
            var fetched = await Client.GetShortPlaylistAsync(missing, ct).ConfigureAwait(false);
            lock (_gate)
            {
                foreach (var pl in fetched)
                {
                    _simplePlaylists[pl.Id] = new CacheEntry<SimplePlaylist> { Value = pl, InsertedAt = DateTime.UtcNow, Ttl = TTL.SimplePlaylist };
                    result[pl.Id] = pl;
                }
                EvictIfNeeded(_simplePlaylists, Limits.SimplePlaylists);
            }
        }

        return ids.Where(result.ContainsKey).Select(id => result[id]).ToArray();
    }

    // --- Тексты ---

    public async Task<Lyrics?> GetLyricsAsync(string trackId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_lyrics.TryGetValue(trackId, out var entry) && !entry.IsExpired)
                return entry.Value;
        }

        var lyrics = await Client.GetLyricsAsync(trackId, ct).ConfigureAwait(false);
        lock (_gate)
        {
            _lyrics[trackId] = new CacheEntry<Lyrics?> { Value = lyrics, InsertedAt = DateTime.UtcNow, Ttl = TTL.Lyrics };
            EvictIfNeeded(_lyrics, Limits.Lyrics);
        }
        return lyrics;
    }

    // --- Стрим-URL (GraphQL: Tiny API блокируется защитой от ботов) ---

    public async Task<string> ResolveStreamUrlAsync(string trackId, StreamQuality quality, CancellationToken ct = default)
    {
        var key = $"{trackId}_{ModelHelpers.EnumValue(quality)}";
        lock (_gate)
        {
            if (_streams.TryGetValue(key, out var entry) && !entry.IsExpired)
                return entry.Value;
        }

        var gqlQuality = quality switch
        {
            StreamQuality.Mid => Quality.Mid,
            StreamQuality.High => Quality.High,
            StreamQuality.Flac => Quality.Flac,
            _ => throw new ArgumentOutOfRangeException(nameof(quality))
        };
        string url;
        var usedFallback = false;
        try
        {
            url = await Client.GetStreamURLAsync(trackId, gqlQuality, ct).ConfigureAwait(false);
        }
        catch (ZvukException ex) when (ex.Kind == ZvukErrorKind.SubscriptionRequired && quality != StreamQuality.Mid)
        {
            url = await Client.GetStreamURLAsync(trackId, Quality.Mid, ct).ConfigureAwait(false);
            usedFallback = true;
        }

        lock (_gate)
        {
            var entry = new CacheEntry<string> { Value = url, InsertedAt = DateTime.UtcNow, Ttl = TTL.Stream };
            _streams[key] = entry;
            // Без подписки повторный запуск не должен снова запрашивать платное качество.
            if (usedFallback) _streams[$"{trackId}_mid"] = entry;
            EvictIfNeeded(_streams, Limits.Streams);
        }
        return url;
    }

    // --- Гриды ---

    public async Task<GridPage> GetGridAsync(string name, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_grids.TryGetValue(name, out var entry) && !entry.IsExpired)
                return entry.Value;
        }

        var grid = await Client.GetGridAsync(name, ct).ConfigureAwait(false);
        lock (_gate)
        {
            _grids[name] = new CacheEntry<GridPage> { Value = grid, InsertedAt = DateTime.UtcNow, Ttl = TTL.StableEntity };
        }
        return grid;
    }

    // --- Радиостанции (результат запроса) ---

    /// <summary>Каталог интернет-радио целиком: он небольшой и меняется редко.</summary>
    public async Task<IReadOnlyList<RadioStation>> GetRadioStationsAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_radioStations is { IsExpired: false } cached) return cached.Value;
        }

        var stations = await Client.GetRadioStationsAsync(RadioCatalogueLimit, 0, ct).ConfigureAwait(false);
        lock (_gate)
        {
            _radioStations = new CacheEntry<IReadOnlyList<RadioStation>>
            { Value = stations, InsertedAt = DateTime.UtcNow, Ttl = TTL.StableEntity };
        }
        return stations;
    }

    // --- Лайкнутые треки (результат запроса: страницы полных треков) ---

    /// <summary>
    /// Лайкнутые треки. `getPaginatedCollection` отдаёт сразу полные треки страницами, поэтому здесь
    /// один запрос на страницу вместо прежней пары «все id разом (userTracks) + getTracks на весь
    /// список» — при большой коллекции второй запрос уходил с тысячами id в одном теле.
    /// </summary>
    public async Task<IReadOnlyList<Track>> GetLikedTracksAsync(CancellationToken ct = default)
    {
        string[]? ids;
        lock (_gate)
        {
            ids = _likedTrackIds is { IsExpired: false } cached ? cached.Value : null;
        }
        // Треки страниц кладутся в _tracks, так что повторный вызов в пределах TTL запросов не делает.
        if (ids != null) return await GetTracksAsync(ids, ct).ConfigureAwait(false);

        var liked = new List<Track>();
        var seen = new HashSet<string>();
        string? cursor = null;
        for (var page = 0; page < LikedTracksMaxPages; page++)
        {
            ct.ThrowIfCancellationRequested();
            var result = await Client.GetPaginatedCollectionTracksAsync(LikedTracksPageSize, cursor, ct).ConfigureAwait(false);
            foreach (var track in result.Items)
                if (track.Id.Length > 0 && seen.Add(track.Id)) liked.Add(track);
            cursor = result.Page.EndCursor;
            // hasNextPage документ не селектит, поэтому идём, пока есть курсор и страница была полной.
            if (string.IsNullOrEmpty(cursor) || result.Items.Count < LikedTracksPageSize) break;
        }

        ids = liked.Select(t => t.Id).ToArray();
        lock (_gate)
        {
            foreach (var track in liked)
                _tracks[track.Id] = new CacheEntry<Track> { Value = track, InsertedAt = DateTime.UtcNow, Ttl = TTL.StableEntity };
            EvictIfNeeded(_tracks, Limits.Tracks);
            _likedTrackIds = new CacheEntry<string[]> { Value = ids, InsertedAt = DateTime.UtcNow, Ttl = TTL.QueryResult };
        }
        return liked;
    }

    // --- Плейлисты пользователя (результат запроса) ---

    public async Task<IReadOnlyList<string>> GetUserPlaylistIdsAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_userPlaylistIds is { IsExpired: false } cached)
                return cached.Value;
        }

        var items = await Client.GetUserPlaylistsAsync(ct).ConfigureAwait(false);
        var ids = items.Select(i => i.Id).OfType<string>().ToArray();
        lock (_gate)
        {
            _userPlaylistIds = new CacheEntry<string[]> { Value = ids, InsertedAt = DateTime.UtcNow, Ttl = TTL.QueryResult };
        }
        return ids;
    }

    // --- Рекомендации (результат запроса) ---

    public async Task<DynamicBlock> GetRecommendationsAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_recommendations is { IsExpired: false } cached)
                return cached.Value;
        }

        var block = await Client.GetMusicRecommendationsAsync(ct: ct).ConfigureAwait(false);
        lock (_gate)
        {
            _recommendations = new CacheEntry<DynamicBlock> { Value = block, InsertedAt = DateTime.UtcNow, Ttl = TTL.Recommendations };
        }
        return block;
    }

    /// <summary>
    /// Догружает все недостающие страницы рекомендаций последовательно и кэширует полный набор.
    /// Параллельные вызовы делят одну in-flight задачу — повторного трафика к API не происходит.
    /// </summary>
    public async Task<DynamicBlock> LoadAllRecommendationsAsync(CancellationToken ct = default)
    {
        Task<DynamicBlock>? inflight;
        lock (_gate) inflight = _recommendationsInflight;
        if (inflight != null) return await inflight.ConfigureAwait(false);

        int generation;
        Task<DynamicBlock> task;
        lock (_gate)
        {
            generation = ++_recommendationsInflightGeneration;
            task = PerformLoadAllRecommendationsAsync(ct);
            _recommendationsInflight = task;
        }
        try
        {
            return await task.ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
            {
                // Очищаем только свою задачу: отменённый/перезапущенный вызов не должен обнулять чужой inflight.
                if (_recommendationsInflightGeneration == generation) _recommendationsInflight = null;
            }
        }
    }

    private async Task<DynamicBlock> PerformLoadAllRecommendationsAsync(CancellationToken ct)
    {
        var initial = await GetRecommendationsAsync(ct).ConfigureAwait(false);
        // totalPages=0 означает «сервер поле не прислал» — угадывать число страниц нельзя.
        if (initial.TotalPages <= 0 || initial.TotalPages <= initial.Pages.Count)
            return initial;

        DateTime insertedAt;
        lock (_gate) insertedAt = _recommendations?.InsertedAt ?? DateTime.UtcNow;

        var pagesByNumber = initial.Pages.ToDictionary(p => p.Page);
        foreach (var page in Enumerable.Range(1, initial.TotalPages).Where(p => !pagesByNumber.ContainsKey(p)))
        {
            ct.ThrowIfCancellationRequested();
            var block = await Client.GetMusicRecommendationsAsync(pages: new[] { page }, ct: ct).ConfigureAwait(false);
            // API может прислать чужую/дубликат страницу — берём только ту, что запрашивали.
            var actual = block.Pages.FirstOrDefault(p => p.Page == page);
            if (actual == null) break;
            pagesByNumber[page] = actual;
        }

        var merged = new DynamicBlock(initial.TotalPages, pagesByNumber.Keys.OrderBy(k => k).Select(k => pagesByNumber[k]).ToArray());
        lock (_gate)
        {
            _recommendations = new CacheEntry<DynamicBlock> { Value = merged, InsertedAt = insertedAt, Ttl = TTL.Recommendations };
        }
        return merged;
    }

    // --- Редакционные плейлисты (результат запроса) ---

    public async Task<IReadOnlyList<string>> GetEditorialPlaylistIdsAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_editorialPlaylistIds is { IsExpired: false } cached)
                return cached.Value;
        }

        var ids = (await Client.GetEditorialPlaylistIdsAsync(ct).ConfigureAwait(false)).ToArray();
        lock (_gate)
        {
            _editorialPlaylistIds = new CacheEntry<string[]> { Value = ids, InsertedAt = DateTime.UtcNow, Ttl = TTL.QueryResult };
        }
        return ids;
    }

    // --- Чёрный список (результат запроса) ---

    /// <summary>Скрытые артисты и треки. Ответ содержит только идентификаторы — один запрос на сессию.</summary>
    public async Task<HiddenCollection> GetHiddenCollectionAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_hiddenCollection is { IsExpired: false } cached)
                return cached.Value;
        }

        var hidden = await Client.GetHiddenCollectionAsync(ct).ConfigureAwait(false);
        lock (_gate)
        {
            _hiddenCollection = new CacheEntry<HiddenCollection> { Value = hidden, InsertedAt = DateTime.UtcNow, Ttl = TTL.QueryResult };
        }
        return hidden;
    }

    /// <summary>Скрыт ли артист — для кнопки «Не нравится» на его странице.</summary>
    public async Task<bool> IsArtistHiddenAsync(string id, CancellationToken ct = default)
    {
        var hidden = await GetHiddenCollectionAsync(ct).ConfigureAwait(false);
        return hidden.Artists.Any(a => a.Id == id);
    }

    // --- Инвалидация ---

    public void InvalidateLikedTracks() { lock (_gate) _likedTrackIds = null; }
    public void InvalidateHiddenCollection() { lock (_gate) _hiddenCollection = null; }
    public void InvalidateUserPlaylists() { lock (_gate) _userPlaylistIds = null; }

    public void InvalidatePlaylist(string id)
    {
        lock (_gate)
        {
            _playlists.Remove(id);
            _simplePlaylists.Remove(id);
        }
    }

    public void InvalidateRelease(string id) { lock (_gate) _releases.Remove(id); }
    public void InvalidateArtist(string id) { lock (_gate) _artists.Remove(id); }
    public void InvalidateTrack(string id) { lock (_gate) _tracks.Remove(id); }

    public void InvalidateAll()
    {
        lock (_gate)
        {
            _tracks.Clear();
            _artists.Clear();
            _releases.Clear();
            _playlists.Clear();
            _simplePlaylists.Clear();
            _lyrics.Clear();
            _streams.Clear();
            _likedTrackIds = null;
            _userPlaylistIds = null;
            _editorialPlaylistIds = null;
            _radioStations = null;
            _hiddenCollection = null;
            _recommendations = null;
            _recommendationsInflight = null;
            _recommendationsInflightGeneration++;
            _grids.Clear();
        }
    }

    // --- Вытеснение ---

    private static void EvictIfNeeded<T>(Dictionary<string, CacheEntry<T>> store, int max)
    {
        // Вызывается только под _gate.
        if (store.Count <= max) return;
        foreach (var key in store.OrderBy(kv => kv.Value.InsertedAt).Take(store.Count - max).Select(kv => kv.Key).ToArray())
            store.Remove(key);
    }
}
