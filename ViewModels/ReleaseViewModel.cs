using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZvukPlayer.Models;
using ZvukPlayer.Services;
using ZvukPlayer.Views;

namespace ZvukPlayer.ViewModels;

public partial class ReleaseViewModel : ObservableObject
{
    private readonly ZvukService _zvuk;
    private readonly CacheService _cache;
    private readonly NavigationService _navigation;
    private readonly PlayerService _player;
    private string _releaseId = "";

    public ReleaseViewModel(ZvukService zvuk, CacheService cache, NavigationService navigation, PlayerService player)
    {
        _zvuk = zvuk;
        _cache = cache;
        _navigation = navigation;
        _player = player;
    }

    public ObservableCollection<TrackItem> Tracks { get; } = new();
    public ObservableCollection<CardItem> Related { get; } = new();

    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial string? Error { get; private set; }
    [ObservableProperty] public partial string? CoverUrl { get; private set; }
    [ObservableProperty] public partial string Title { get; private set; } = "";
    [ObservableProperty] public partial string ArtistsString { get; private set; } = "";
    [ObservableProperty] public partial string YearString { get; private set; } = "";
    [ObservableProperty] public partial bool IsLiked { get; private set; }

    public async Task LoadAsync(string releaseId)
    {
        if (IsLoading || (_releaseId == releaseId && Tracks.Count > 0)) return;
        _releaseId = releaseId;
        IsLoading = true;
        Error = null;
        try
        {
            var release = await _cache.GetReleaseAsync(releaseId);
            if (release == null)
            {
                Error = "Релиз не найден.";
                return;
            }
            CoverUrl = release.Image?.GetUrl(300, 300);
            Title = release.Title;
            ArtistsString = string.Join(", ", release.Artists.Select(a => a.Title));
            YearString = release.Year?.ToString() ?? "";
            IsLiked = release.IsLiked;

            Tracks.Clear();
            foreach (var t in TrackItem.FromSimple(release.Tracks)) Tracks.Add(t);

            Related.Clear();
            foreach (var c in release.Related.Select(CardItem.FromRelease)) Related.Add(c);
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
    private Task PlayAll() => _player.PlayQueue(Tracks.ToArray(), 0);

    [RelayCommand]
    private async Task ToggleLike()
    {
        try
        {
            var ok = IsLiked
                ? await _zvuk.Client.UnlikeReleaseAsync(_releaseId)
                : await _zvuk.Client.LikeReleaseAsync(_releaseId);
            if (ok) { IsLiked = !IsLiked; _cache.InvalidateRelease(_releaseId); }
        }
        catch (Exception ex) { Error = ZvukService.FriendlyError(ex); }
    }

    public Task PlayTrack(TrackItem track) =>
        _player.PlayQueue(Tracks.ToArray(), Tracks.IndexOf(track));

    public void OpenCard(CardItem card) => _navigation.Navigate<ReleasePage>(card.Id);
}
