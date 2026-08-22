using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZvukApiSharp;
using ZvukPlayer.Models;
using ZvukPlayer.Services;

namespace ZvukPlayer.ViewModels;

public partial class ArtistViewModel : ObservableObject
{
    private readonly ZvukService _zvuk;
    private readonly CacheService _cache;
    private readonly CollectionService _collection;
    private readonly PlayerService _player;
    private readonly LogService _log;
    private string _artistId = "";

    public ArtistViewModel(ZvukService zvuk, CacheService cache, CollectionService collection, PlayerService player, LogService log)
    {
        _zvuk = zvuk;
        _cache = cache;
        _collection = collection;
        _player = player;
        _log = log;
    }

    public ObservableCollection<TrackItem> PopularTracks { get; } = new();
    /// <summary>Секции карточек: «Альбомы», «Синглы», «Похожие артисты» — только непустые.</summary>
    public ObservableCollection<CardSection> Sections { get; } = new();

    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial string? Error { get; private set; }
    [ObservableProperty] public partial string? CoverUrl { get; private set; }
    [ObservableProperty] public partial string Title { get; private set; } = "";
    [ObservableProperty] public partial string? Description { get; private set; }
    [ObservableProperty] public partial bool HasDescription { get; private set; }

    /// <summary>Описание развёрнуто. В оригинале свёрнутое занимает три строки, и по нажатию раскрывается.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DescriptionLines))]
    [NotifyPropertyChangedFor(nameof(ExpandDescriptionText))]
    public partial bool IsDescriptionExpanded { get; private set; }

    /// <summary>MaxLines для описания: 0 в WinUI означает «без ограничения».</summary>
    public int DescriptionLines => IsDescriptionExpanded ? 0 : CollapsedDescriptionLines;

    public string ExpandDescriptionText => IsDescriptionExpanded ? "Свернуть" : "Ещё";

    private const int CollapsedDescriptionLines = 3;
    [ObservableProperty] public partial bool IsLiked { get; private set; }
    /// <summary>Артист в чёрном списке — «Не нравится» на его странице.</summary>
    [ObservableProperty] public partial bool IsDisliked { get; private set; }
    /// <summary>Идентификатор для градиента-заглушки, когда обложки нет.</summary>
    [ObservableProperty] public partial string CoverSeed { get; private set; } = "";


    public async Task LoadAsync(string artistId)
    {
        if (IsLoading || (_artistId == artistId && PopularTracks.Count > 0)) return;
        _artistId = artistId;
        IsLoading = true;
        Error = null;
        try
        {
            // Запросы к API идут последовательно — оригинал запрещает их распараллеливать.
            await _collection.EnsureLoadedAsync();
            var artist = await _cache.GetArtistAsync(artistId,
                withReleases: true, withPopularTracks: true, withRelatedArtists: true, withDescription: true);
            if (artist == null)
            {
                Error = "Артист не найден.";
                return;
            }
            CoverSeed = artistId;
            CoverUrl = artist.Image?.GetUrl(300, 300);
            Title = artist.Title;
            Description = artist.Description;
            HasDescription = !string.IsNullOrWhiteSpace(artist.Description);
            IsDescriptionExpanded = false;
            IsLiked = _collection.IsArtistLiked(artistId);
            IsDisliked = await _cache.IsArtistHiddenAsync(artistId);

            PopularTracks.Clear();
            foreach (var t in TrackItem.FromSimple(artist.PopularTracks)) PopularTracks.Add(t);
            _collection.SyncLikes(PopularTracks);

            // Альбомы и синглы — отдельные секции, как в оригинале (deluxe относим к альбомам)
            Sections.Clear();
            var albums = artist.Releases.Where(r => r.Type is ReleaseType.Album or ReleaseType.Ep or ReleaseType.Compilation or ReleaseType.Deluxe).ToArray();
            var singles = artist.Releases.Where(r => r.Type is ReleaseType.Single).ToArray();
            if (albums.Length > 0) Sections.Add(new CardSection { Title = "Альбомы", Items = albums.Select(CardItem.FromRelease).ToArray() });
            if (singles.Length > 0) Sections.Add(new CardSection { Title = "Синглы", Items = singles.Select(CardItem.FromRelease).ToArray() });
            if (artist.RelatedArtists.Count > 0) Sections.Add(new CardSection { Title = "Похожие артисты", Items = artist.RelatedArtists.Select(CardItem.FromArtist).ToArray() });
        }
        catch (Exception ex)
        {
            Error = ZvukService.FriendlyError(ex);
            _log.LogLocal("artist", ex.ToString());
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void ToggleDescription() => IsDescriptionExpanded = !IsDescriptionExpanded;

    [RelayCommand]
    private Task PlayAll() => _player.PlayQueue(PopularTracks.ToArray(), 0);

    [RelayCommand]
    private async Task ToggleLike()
    {
        await _collection.ToggleArtistLikeAsync(_artistId);
        IsLiked = _collection.IsArtistLiked(_artistId);
    }

    /// <summary>Скрыть артиста или вернуть его из чёрного списка (порт toggleDislike).</summary>
    [RelayCommand]
    private async Task ToggleDislike()
    {
        var wasDisliked = IsDisliked;
        try
        {
            if (wasDisliked) await _zvuk.Client.RemoveFromHiddenAsync(_artistId, CollectionItemType.Artist);
            else await _zvuk.Client.AddToHiddenAsync(_artistId, CollectionItemType.Artist);
            _cache.InvalidateHiddenCollection();
            IsDisliked = !wasDisliked;
        }
        catch (Exception ex)
        {
            _log.LogLocal($"{(wasDisliked ? "removeItemFromHidden" : "addItemToHidden")} artist {_artistId}", ex.ToString());
            Error = ZvukService.FriendlyError(ex);
        }
    }

    public Task PlayAt(int index) => _player.PlayQueue(PopularTracks.ToArray(), index);

    /// <summary>Лайк трека из списка. Ошибки и откат — внутри CollectionService.</summary>
    public Task ToggleTrackLike(TrackItem track) => _collection.ToggleTrackLikeAsync(track);
}
