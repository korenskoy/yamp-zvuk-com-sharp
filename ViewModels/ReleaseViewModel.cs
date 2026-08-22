using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZvukApiSharp.Models;
using ZvukPlayer.Models;
using ZvukPlayer.Services;
using ZvukPlayer.Views;

namespace ZvukPlayer.ViewModels;

public partial class ReleaseViewModel : ObservableObject
{
    private readonly CacheService _cache;
    private readonly CollectionService _collection;
    private readonly NavigationService _navigation;
    private readonly PlayerService _player;
    private string _releaseId = "";

    public ReleaseViewModel(CacheService cache, CollectionService collection, NavigationService navigation, PlayerService player)
    {
        _cache = cache;
        _collection = collection;
        _navigation = navigation;
        _player = player;
    }

    public ObservableCollection<TrackItem> Tracks { get; } = new();
    public ObservableCollection<CardItem> Related { get; } = new();

    /// <summary>Исполнители релиза — строка в шапке собирается из них ссылками (порт artistsRow).</summary>
    public IReadOnlyList<SimpleArtist> Artists { get; private set; } = Array.Empty<SimpleArtist>();

    /// <summary>Список артистов сменился — шапке нужно перестроить ссылки.</summary>
    public event EventHandler? ArtistsChanged;

    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial string? Error { get; private set; }
    [ObservableProperty] public partial string? CoverUrl { get; private set; }
    [ObservableProperty] public partial string Title { get; private set; } = "";
    [ObservableProperty] public partial string ArtistsString { get; private set; } = "";
    [ObservableProperty] public partial string YearString { get; private set; } = "";
    [ObservableProperty] public partial bool IsLiked { get; private set; }
    /// <summary>Идентификатор для градиента-заглушки, когда обложки нет.</summary>
    [ObservableProperty] public partial string CoverSeed { get; private set; } = "";


    public async Task LoadAsync(string releaseId)
    {
        if (IsLoading || (_releaseId == releaseId && Tracks.Count > 0)) return;
        _releaseId = releaseId;
        IsLoading = true;
        Error = null;
        try
        {
            // Последовательно, а не Task.WhenAll: оригинал запрещает параллельные запросы к API.
            await _collection.EnsureLoadedAsync();
            var release = await _cache.GetReleaseAsync(releaseId);
            if (release == null)
            {
                Error = "Релиз не найден.";
                return;
            }
            CoverSeed = releaseId;
            CoverUrl = release.Image?.GetUrl(300, 300);
            Title = release.Title;
            ArtistsString = string.Join(", ", release.Artists.Select(a => a.Title));
            Artists = release.Artists;
            ArtistsChanged?.Invoke(this, EventArgs.Empty);
            YearString = release.Year?.ToString() ?? "";
            IsLiked = _collection.IsReleaseLiked(releaseId);

            Tracks.Clear();
            foreach (var t in TrackItem.FromSimple(release.Tracks)) Tracks.Add(t);
            _collection.SyncLikes(Tracks);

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
        await _collection.ToggleReleaseLikeAsync(_releaseId);
        IsLiked = _collection.IsReleaseLiked(_releaseId);
    }

    public Task PlayAt(int index) => _player.PlayQueue(Tracks.ToArray(), index);

    public void OpenCard(CardItem card) => _navigation.Navigate<ReleasePage>(card.Id);

    public void OpenArtist(string artistId) => _navigation.Navigate<ArtistPage>(artistId);
}
