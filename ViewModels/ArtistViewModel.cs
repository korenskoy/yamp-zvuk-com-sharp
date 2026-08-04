using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZvukPlayer.Models;
using ZvukPlayer.Services;
using ZvukPlayer.Views;

namespace ZvukPlayer.ViewModels;

public partial class ArtistViewModel : ObservableObject
{
    private readonly ZvukService _zvuk;
    private readonly CacheService _cache;
    private readonly NavigationService _navigation;
    private readonly PlayerService _player;
    private string _artistId = "";

    public ArtistViewModel(ZvukService zvuk, CacheService cache, NavigationService navigation, PlayerService player)
    {
        _zvuk = zvuk;
        _cache = cache;
        _navigation = navigation;
        _player = player;
    }

    public ObservableCollection<TrackItem> PopularTracks { get; } = new();
    public ObservableCollection<CardItem> Releases { get; } = new();
    public ObservableCollection<CardItem> RelatedArtists { get; } = new();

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

            Releases.Clear();
            foreach (var c in artist.Releases.Select(CardItem.FromRelease)) Releases.Add(c);

            RelatedArtists.Clear();
            foreach (var c in artist.RelatedArtists.Select(CardItem.FromArtist)) RelatedArtists.Add(c);
        }
        catch (Exception ex)
        {
            Error = ZvukService.FriendlyError(ex);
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

    public void OpenCard(CardItem card)
    {
        switch (card.Kind)
        {
            case CardKind.Release: _navigation.Navigate<ReleasePage>(card.Id); break;
            case CardKind.Artist: _navigation.Navigate<ArtistPage>(card.Id); break;
        }
    }
}
