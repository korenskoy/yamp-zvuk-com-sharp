using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using ZvukPlayer.Models;
using ZvukPlayer.Services;
using ZvukPlayer.Views;

namespace ZvukPlayer.ViewModels;

public partial class LibraryViewModel : ObservableObject
{
    private readonly ZvukService _zvuk;
    private readonly CacheService _cache;
    private readonly CollectionService _collection;
    private readonly NavigationService _navigation;
    private readonly PlayerService _player;

    public LibraryViewModel(ZvukService zvuk, CacheService cache, CollectionService collection,
        NavigationService navigation, PlayerService player)
    {
        _zvuk = zvuk;
        _cache = cache;
        _collection = collection;
        _navigation = navigation;
        _player = player;
    }

    public ObservableCollection<TrackItem> Tracks { get; } = new();
    public ObservableCollection<CardSection> Sections { get; } = new();

    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial string? Error { get; private set; }

    public bool IsAuthorized => _zvuk.IsAuthorized;

    public async Task LoadAsync()
    {
        if (!IsAuthorized || IsLoading || Tracks.Count > 0) return;
        IsLoading = true;
        Error = null;
        try
        {
            // Запросы идут один за другим: оригинал запрещает распараллеливать обращения к API.
            await _collection.EnsureLoadedAsync();
            var liked = await _cache.GetLikedTracksAsync();
            var collection = await _zvuk.Client.GetPaginatedCollectionAsync(
                withPlaylists: true, withReleases: true, withArtists: true);

            Tracks.Clear();
            foreach (var t in TrackItem.FromTracks(liked)) Tracks.Add(t);
            _collection.SyncLikes(Tracks);

            Sections.Clear();
            if (collection.Playlists?.Items.Count > 0)
                Sections.Add(new CardSection { Title = "Плейлисты", Items = collection.Playlists.Items.Select(CardItem.FromCollectionPlaylist).ToArray() });
            if (collection.Releases?.Items.Count > 0)
                Sections.Add(new CardSection { Title = "Релизы", Items = collection.Releases.Items.Select(CardItem.FromCollectionRelease).ToArray() });
            if (collection.Artists?.Items.Count > 0)
                Sections.Add(new CardSection { Title = "Артисты", Items = collection.Artists.Items.Select(CardItem.FromCollectionArtist).ToArray() });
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

    public Task PlayTrack(TrackItem track) =>
        _player.PlayQueue(Tracks.ToArray(), Tracks.IndexOf(track));

    public void OpenCard(CardItem card)
    {
        switch (card.Kind)
        {
            case CardKind.Release: _navigation.Navigate<ReleasePage>(card.Id); break;
            case CardKind.Artist: _navigation.Navigate<ArtistPage>(card.Id); break;
            case CardKind.Playlist: _navigation.Navigate<PlaylistPage>(card.Id); break;
        }
    }
}
