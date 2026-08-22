using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using ZvukApiSharp;
using ZvukPlayer.Models;
using ZvukPlayer.Services;
using ZvukPlayer.Views;

namespace ZvukPlayer.ViewModels;

/// <summary>«Чёрный список»: скрытые артисты и треки с возможностью вернуть их обратно. Порт BlacklistViewModel.</summary>
public partial class BlacklistViewModel : ObservableObject
{
    private readonly ZvukService _zvuk;
    private readonly CacheService _cache;
    private readonly NavigationService _navigation;
    private readonly LogService _log;

    public BlacklistViewModel(ZvukService zvuk, CacheService cache, NavigationService navigation, LogService log)
    {
        _zvuk = zvuk;
        _cache = cache;
        _navigation = navigation;
        _log = log;
    }

    public ObservableCollection<CardItem> Artists { get; } = new();
    public ObservableCollection<TrackItem> Tracks { get; } = new();

    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial bool IsEmpty { get; private set; }
    [ObservableProperty] public partial string? Error { get; private set; }

    public bool HasArtists => Artists.Count > 0;
    public bool HasTracks => Tracks.Count > 0;

    public async Task LoadAsync()
    {
        if (IsLoading) return;
        IsLoading = true;
        Error = null;
        try
        {
            // Запросы строго последовательно — правило оригинала.
            var hidden = await _cache.GetHiddenCollectionAsync();

            Artists.Clear();
            var artistIds = hidden.Artists.Select(a => a.Id).OfType<string>().ToArray();
            if (artistIds.Length > 0)
                foreach (var artist in await _cache.GetArtistsAsync(artistIds))
                    Artists.Add(CardItem.FromArtist(artist));

            Tracks.Clear();
            var trackIds = hidden.Tracks.Select(t => t.Id).OfType<string>().ToArray();
            if (trackIds.Length > 0)
                foreach (var track in TrackItem.FromTracks(await _cache.GetTracksAsync(trackIds)))
                    Tracks.Add(track);
        }
        catch (Exception ex)
        {
            _log.LogLocal("getAllHiddenCollection", ex.ToString());
            Error = ZvukService.FriendlyError(ex);
        }
        finally
        {
            IsLoading = false;
            Refresh();
        }
    }

    public Task UnhideArtistAsync(CardItem artist) =>
        UnhideAsync(artist.Id, CollectionItemType.Artist, () => Artists.Remove(artist));

    public Task UnhideTrackAsync(TrackItem track) =>
        UnhideAsync(track.Id, CollectionItemType.Track, () => Tracks.Remove(track));

    private async Task UnhideAsync(string id, CollectionItemType type, Action removeLocally)
    {
        try
        {
            await _zvuk.Client.RemoveFromHiddenAsync(id, type);
            removeLocally();
            _cache.InvalidateHiddenCollection();
            Refresh();
        }
        catch (Exception ex)
        {
            _log.LogLocal($"removeItemFromHidden {type} {id}", ex.ToString());
            Error = ZvukService.FriendlyError(ex);
        }
    }

    public void OpenArtist(CardItem artist) => _navigation.Navigate<ArtistPage>(artist.Id);

    private void Refresh()
    {
        IsEmpty = Artists.Count == 0 && Tracks.Count == 0;
        OnPropertyChanged(nameof(HasArtists));
        OnPropertyChanged(nameof(HasTracks));
    }
}
