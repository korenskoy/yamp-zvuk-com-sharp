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
    private readonly PlayerService _player;
    private readonly LogService _log;
    private string _artistId = "";

    public ArtistViewModel(ZvukService zvuk, CacheService cache, PlayerService player, LogService log)
    {
        _zvuk = zvuk;
        _cache = cache;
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
    [ObservableProperty] public partial bool IsLiked { get; private set; }

    public async Task LoadAsync(string artistId)
    {
        if (IsLoading || (_artistId == artistId && PopularTracks.Count > 0)) return;
        _artistId = artistId;
        IsLoading = true;
        Error = null;
        try
        {
            var artist = await _cache.GetArtistAsync(artistId,
                withReleases: true, withPopularTracks: true, withRelatedArtists: true, withDescription: true);
            if (artist == null)
            {
                Error = "Артист не найден.";
                return;
            }
            CoverUrl = artist.Image?.GetUrl(300, 300);
            Title = artist.Title;
            Description = artist.Description;
            HasDescription = !string.IsNullOrWhiteSpace(artist.Description);
            IsLiked = artist.IsLiked;

            PopularTracks.Clear();
            foreach (var t in TrackItem.FromSimple(artist.PopularTracks)) PopularTracks.Add(t);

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
    private Task PlayAll() => _player.PlayQueue(PopularTracks.ToArray(), 0);

    [RelayCommand]
    private async Task ToggleLike()
    {
        try
        {
            var ok = IsLiked
                ? await _zvuk.Client.UnlikeArtistAsync(_artistId)
                : await _zvuk.Client.LikeArtistAsync(_artistId);
            if (ok) { IsLiked = !IsLiked; _cache.InvalidateArtist(_artistId); }
        }
        catch (Exception ex) { Error = ZvukService.FriendlyError(ex); }
    }

    public Task PlayAt(int index) => _player.PlayQueue(PopularTracks.ToArray(), index);

    /// <summary>Лайк трека из списка (та же механика, что в PlayerService.ToggleLikeCurrent).</summary>
    public async Task ToggleTrackLike(TrackItem track)
    {
        try
        {
            var ok = track.IsLiked
                ? await _zvuk.Client.UnlikeTrackAsync(track.Id)
                : await _zvuk.Client.LikeTrackAsync(track.Id);
            if (ok)
            {
                track.IsLiked = !track.IsLiked;
                _cache.InvalidateLikedTracks();
                _cache.InvalidateTrack(track.Id);
            }
        }
        catch (Exception ex) { Error = ZvukService.FriendlyError(ex); }
    }
}
