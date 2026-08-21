using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using ZvukApiSharp.Models;
using ZvukPlayer.Models;
using ZvukPlayer.Services;
using ZvukPlayer.Views;

namespace ZvukPlayer.ViewModels;

/// <summary>
/// Вкладки коллекции. У оригинала их три (треки, артисты, альбомы) — плейлисты он держит
/// только в сайдбаре; здесь плейлисты оставлены четвёртой вкладкой, чтобы не убирать с экрана
/// то, что на нём уже было.
/// </summary>
public enum LibraryTab { Tracks, Artists, Releases, Playlists }

public partial class LibraryViewModel : ObservableObject
{
    /// <summary>Размер страницы коллекции — тот же, что у сервера по умолчанию.</summary>
    private const int PageSize = 30;

    private readonly ZvukService _zvuk;
    private readonly CacheService _cache;
    private readonly CollectionService _collection;
    private readonly NavigationService _navigation;
    private readonly PlayerService _player;

    private readonly Dictionary<LibraryTab, string?> _cursors = new();
    private readonly Dictionary<LibraryTab, List<CardItem>> _cardsByTab = new();
    private readonly HashSet<LibraryTab> _loaded = new();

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

    /// <summary>Сетка карточек — одна на вкладки «Артисты», «Альбомы» и «Плейлисты».</summary>
    public ObservableCollection<CardItem> Cards { get; } = new();

    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial bool IsLoadingMore { get; private set; }
    [ObservableProperty] public partial string? Error { get; private set; }
    [ObservableProperty] public partial LibraryTab SelectedTab { get; private set; } = LibraryTab.Tracks;

    public bool IsAuthorized => _zvuk.IsAuthorized;
    public bool ShowTracks => SelectedTab == LibraryTab.Tracks;
    public bool ShowCards => SelectedTab != LibraryTab.Tracks;

    public bool CanLoadMore => SelectedTab != LibraryTab.Tracks && _loaded.Contains(SelectedTab)
        && _cursors.TryGetValue(SelectedTab, out var cursor) && !string.IsNullOrEmpty(cursor);

    partial void OnSelectedTabChanged(LibraryTab value)
    {
        OnPropertyChanged(nameof(ShowTracks));
        OnPropertyChanged(nameof(ShowCards));
    }

    public async Task LoadAsync()
    {
        if (!IsAuthorized || IsLoading || _loaded.Contains(SelectedTab)) return;
        await LoadTabAsync(SelectedTab);
    }

    public async Task SelectTabAsync(LibraryTab tab)
    {
        if (SelectedTab == tab) return;
        SelectedTab = tab;
        ShowCurrentTab();
        if (!IsAuthorized || _loaded.Contains(tab)) return;
        await LoadTabAsync(tab);
    }

    /// <summary>Следующая страница текущей вкладки (вызывается при прокрутке к концу списка).</summary>
    public async Task LoadMoreAsync()
    {
        if (IsLoading || IsLoadingMore || !CanLoadMore) return;
        IsLoadingMore = true;
        try { await FetchAsync(SelectedTab, append: true); }
        catch (Exception ex) { Error = ZvukService.FriendlyError(ex); }
        finally { IsLoadingMore = false; }
    }

    private async Task LoadTabAsync(LibraryTab tab)
    {
        IsLoading = true;
        Error = null;
        try { await FetchAsync(tab, append: false); }
        catch (Exception ex) { Error = ZvukService.FriendlyError(ex); }
        finally { IsLoading = false; }
    }

    private async Task FetchAsync(LibraryTab tab, bool append)
    {
        // Запросы идут один за другим: оригинал запрещает распараллеливать обращения к API.
        await _collection.EnsureLoadedAsync();

        if (tab == LibraryTab.Tracks)
        {
            var liked = await _cache.GetLikedTracksAsync();
            Tracks.Clear();
            foreach (var t in TrackItem.FromTracks(liked)) Tracks.Add(t);
            _collection.SyncLikes(Tracks);
            _loaded.Add(tab);
            OnPropertyChanged(nameof(CanLoadMore));
            return;
        }

        var into = _cardsByTab.TryGetValue(tab, out var list) ? list : _cardsByTab[tab] = new List<CardItem>();
        var after = append && _cursors.TryGetValue(tab, out var c) ? c : null;
        // Запрашиваем только нужную секцию: `after` в getPaginatedCollectionAll общий на все типы,
        // поэтому листать их одним запросом всё равно нельзя.
        var collection = await _zvuk.Client.GetPaginatedCollectionAsync(
            limit: PageSize, after: after,
            withPlaylists: tab == LibraryTab.Playlists,
            withReleases: tab == LibraryTab.Releases,
            withArtists: tab == LibraryTab.Artists);

        if (!append) into.Clear();
        switch (tab)
        {
            case LibraryTab.Artists:
                into.AddRange((collection.Artists?.Items ?? Array.Empty<CollectionArtist>()).Select(CardItem.FromCollectionArtist));
                _cursors[tab] = collection.Artists?.Page.EndCursor;
                break;
            case LibraryTab.Releases:
                into.AddRange((collection.Releases?.Items ?? Array.Empty<CollectionRelease>()).Select(CardItem.FromCollectionRelease));
                _cursors[tab] = collection.Releases?.Page.EndCursor;
                break;
            case LibraryTab.Playlists:
                into.AddRange((collection.Playlists?.Items ?? Array.Empty<CollectionPlaylist>()).Select(CardItem.FromCollectionPlaylist));
                _cursors[tab] = collection.Playlists?.Page.EndCursor;
                break;
        }

        if (tab == SelectedTab) RefillCards(into);
        _loaded.Add(tab);
        OnPropertyChanged(nameof(CanLoadMore));
    }

    private void ShowCurrentTab()
    {
        if (!ShowCards) return;
        RefillCards(_cardsByTab.TryGetValue(SelectedTab, out var list) ? list : new List<CardItem>());
        OnPropertyChanged(nameof(CanLoadMore));
    }

    private void RefillCards(IEnumerable<CardItem> items)
    {
        Cards.Clear();
        foreach (var card in items) Cards.Add(card);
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
