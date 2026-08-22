using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using ZvukApiSharp.Models;
using ZvukPlayer.Models;
using ZvukPlayer.Services;
using ZvukPlayer.Views;

namespace ZvukPlayer.ViewModels;

/// <summary>
/// Вкладки поиска, как в оригинале. «Подкасты» из оригинала пропущены: в плеере нет
/// страницы подкаста, и карточка вела бы в никуда.
/// </summary>
public enum SearchTab { Top, Artists, Tracks, Releases, Playlists }

/// <summary>«Поиск»: быстрый результат на вкладке «Топ» и посекционный поиск с курсорной пагинацией.</summary>
public partial class SearchViewModel : ObservableObject
{
    private const int PageSize = 30;

    private readonly ZvukService _zvuk;
    private readonly CollectionService _collection;
    private readonly NavigationService _navigation;
    private readonly PlayerService _player;
    private readonly LogService _log;

    private readonly Dictionary<SearchTab, string?> _cursors = new();
    private readonly HashSet<SearchTab> _loaded = new();
    // Карточки хранятся по вкладкам: возврат на уже открытую вкладку не должен снова ходить в API.
    private readonly Dictionary<SearchTab, List<CardItem>> _cardsByTab = new();
    private CancellationTokenSource? _suggestCts;
    private string _query = "";

    public SearchViewModel(ZvukService zvuk, CollectionService collection, NavigationService navigation,
        PlayerService player, LogService log)
    {
        _zvuk = zvuk;
        _collection = collection;
        _navigation = navigation;
        _player = player;
        _log = log;
    }

    public ObservableCollection<string> Suggestions { get; } = new();

    /// <summary>Вкладка «Топ»: треки и ряды карточек, как раньше.</summary>
    public ObservableCollection<TrackItem> TopTracks { get; } = new();
    public ObservableCollection<CardSection> TopSections { get; } = new();

    /// <summary>Вкладка «Треки».</summary>
    public ObservableCollection<TrackItem> Tracks { get; } = new();

    /// <summary>Вкладки «Артисты», «Альбомы», «Плейлисты» — одна сетка карточек на все три.</summary>
    public ObservableCollection<CardItem> Cards { get; } = new();

    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial bool IsLoadingMore { get; private set; }
    [ObservableProperty] public partial bool HasSearched { get; private set; }
    [ObservableProperty] public partial string? Error { get; private set; }
    [ObservableProperty] public partial SearchTab SelectedTab { get; private set; } = SearchTab.Top;

    public bool ShowTop => SelectedTab == SearchTab.Top;
    public bool ShowTracks => SelectedTab == SearchTab.Tracks;
    public bool ShowCards => SelectedTab is SearchTab.Artists or SearchTab.Releases or SearchTab.Playlists;

    /// <summary>
    /// Вкладка загружена и пуста — вместо пустого места показываем заглушку
    /// (ContentUnavailableView в оригинале). Пока идёт загрузка молчим: там крутится индикатор.
    /// </summary>
    public bool ShowEmpty => HasSearched && !IsLoading && CurrentTabLoaded && CurrentTabIsEmpty;

    private bool CurrentTabLoaded => SelectedTab == SearchTab.Top || _loaded.Contains(SelectedTab);

    private bool CurrentTabIsEmpty => SelectedTab switch
    {
        SearchTab.Top => TopTracks.Count == 0 && TopSections.Count == 0,
        SearchTab.Tracks => Tracks.Count == 0,
        _ => Cards.Count == 0
    };

    /// <summary>Есть ли ещё страница на текущей вкладке (у «Топа» пагинации нет).</summary>
    public bool CanLoadMore => SelectedTab != SearchTab.Top && _loaded.Contains(SelectedTab)
        && _cursors.TryGetValue(SelectedTab, out var cursor) && !string.IsNullOrEmpty(cursor);

    partial void OnSelectedTabChanged(SearchTab value)
    {
        OnPropertyChanged(nameof(ShowTop));
        OnPropertyChanged(nameof(ShowTracks));
        OnPropertyChanged(nameof(ShowCards));
        OnPropertyChanged(nameof(ShowEmpty));
    }

    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(ShowEmpty));

    /// <summary>Подсказки при вводе, с debounce.</summary>
    public async Task UpdateSuggestionsAsync(string query)
    {
        _suggestCts?.Cancel();
        if (string.IsNullOrWhiteSpace(query))
        {
            Suggestions.Clear();
            return;
        }
        var cts = _suggestCts = new CancellationTokenSource();
        try
        {
            await Task.Delay(400, cts.Token);
            // searchAutocomplete отдаёт готовые строки-запросы одним полем. Раньше здесь на каждое
            // нажатие уходил quickSearch — треки, артисты, релизы и плейлисты с обложками, — из
            // которого брались только заголовки.
            var hints = await _zvuk.Client.GetSearchAutocompleteAsync(query, 8, cts.Token);
            if (cts.IsCancellationRequested) return;
            if (hints.Count == 0) hints = await QuickSearchTitlesAsync(query, cts.Token);
            if (cts.IsCancellationRequested) return;
            Suggestions.Clear();
            foreach (var s in hints.Take(8)) Suggestions.Add(s);
        }
        catch (OperationCanceledException) { }
        // Подсказки не критичны для экрана, но молча терять ошибку API нельзя.
        catch (Exception ex) { _log.LogLocal("searchAutocomplete", ex.ToString()); }
    }

    /// <summary>Запасной вариант, если автодополнение ничего не вернуло: заголовки быстрого поиска.</summary>
    private async Task<IReadOnlyList<string>> QuickSearchTitlesAsync(string query, CancellationToken ct)
    {
        var quick = await _zvuk.Client.QuickSearchAsync(query, 5, ct: ct);
        return quick.Tracks.Select(t => t.Title)
            .Concat(quick.Artists.Select(a => a.Title))
            .Concat(quick.Releases.Select(r => r.Title))
            .Concat(quick.Playlists.Select(p => p.Title))
            .Distinct()
            .ToArray();
    }

    /// <summary>Новый запрос: грузим «Топ» и, если открыта другая вкладка, её первую страницу.</summary>
    public async Task SearchAsync(string query)
    {
        query = query.Trim();
        if (query.Length < 2 || IsLoading) return;
        _query = query;
        ResetTabs();
        HasSearched = true;
        IsLoading = true;
        Error = null;
        try
        {
            await _collection.EnsureLoadedAsync();
            var quick = await _zvuk.Client.QuickSearchAsync(_query, 20);

            TopTracks.Clear();
            foreach (var t in TrackItem.FromSimple(quick.Tracks)) TopTracks.Add(t);
            _collection.SyncLikes(TopTracks);

            TopSections.Clear();
            AddSection(TopSections, "Артисты", quick.Artists.Select(CardItem.FromArtist));
            AddSection(TopSections, "Альбомы", quick.Releases.Select(CardItem.FromRelease));
            AddSection(TopSections, "Плейлисты", quick.Playlists.Select(CardItem.FromPlaylist));
        }
        catch (Exception ex)
        {
            Error = ZvukService.FriendlyError(ex);
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(ShowEmpty));
        }
        if (SelectedTab != SearchTab.Top) await LoadTabAsync(SelectedTab);
    }

    /// <summary>Переключение вкладки: категории грузятся лениво, один раз на запрос.</summary>
    public async Task SelectTabAsync(SearchTab tab)
    {
        if (SelectedTab == tab) return;
        SelectedTab = tab;
        ShowCurrentTab();
        if (!HasSearched || tab == SearchTab.Top || _loaded.Contains(tab)) return;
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

    private async Task LoadTabAsync(SearchTab tab)
    {
        IsLoading = true;
        Error = null;
        try { await FetchAsync(tab, append: false); }
        catch (Exception ex) { Error = ZvukService.FriendlyError(ex); }
        finally { IsLoading = false; }
    }

    private async Task FetchAsync(SearchTab tab, bool append)
    {
        var cursor = append && _cursors.TryGetValue(tab, out var c) ? c : null;
        var into = _cardsByTab.TryGetValue(tab, out var list) ? list : _cardsByTab[tab] = new List<CardItem>();
        switch (tab)
        {
            case SearchTab.Tracks:
            {
                var page = await _zvuk.Client.SearchTracksAsync(_query, PageSize, cursor);
                if (!append) Tracks.Clear();
                foreach (var t in TrackItem.FromSimple(page.Items)) Tracks.Add(t);
                _collection.SyncLikes(Tracks);
                _cursors[tab] = page.Page?.Cursor;
                break;
            }
            case SearchTab.Artists:
            {
                var page = await _zvuk.Client.SearchArtistsAsync(_query, PageSize, cursor);
                FillCards(tab, into, append, page.Items.Select(CardItem.FromArtist));
                _cursors[tab] = page.Page?.Cursor;
                break;
            }
            case SearchTab.Releases:
            {
                var page = await _zvuk.Client.SearchReleasesAsync(_query, PageSize, cursor);
                FillCards(tab, into, append, page.Items.Select(CardItem.FromRelease));
                _cursors[tab] = page.Page?.Cursor;
                break;
            }
            case SearchTab.Playlists:
            {
                var page = await _zvuk.Client.SearchPlaylistsAsync(_query, PageSize, cursor);
                FillCards(tab, into, append, page.Items.Select(CardItem.FromPlaylist));
                _cursors[tab] = page.Page?.Cursor;
                break;
            }
            default:
                return;
        }
        _loaded.Add(tab);
        OnPropertyChanged(nameof(CanLoadMore));
        OnPropertyChanged(nameof(ShowEmpty));
    }

    private void FillCards(SearchTab tab, List<CardItem> into, bool append, IEnumerable<CardItem> items)
    {
        if (!append) into.Clear();
        into.AddRange(items);
        if (tab == SelectedTab) ShowCards_Refill(into);
    }

    /// <summary>Показать уже загруженное для выбранной вкладки: сетка одна на три вкладки.</summary>
    private void ShowCurrentTab()
    {
        if (!ShowCards) return;
        ShowCards_Refill(_cardsByTab.TryGetValue(SelectedTab, out var list) ? list : new List<CardItem>());
    }

    private void ShowCards_Refill(IEnumerable<CardItem> items)
    {
        Cards.Clear();
        foreach (var card in items) Cards.Add(card);
        OnPropertyChanged(nameof(ShowEmpty));
    }

    private void ResetTabs()
    {
        _cursors.Clear();
        _loaded.Clear();
        _cardsByTab.Clear();
        Tracks.Clear();
        Cards.Clear();
        OnPropertyChanged(nameof(CanLoadMore));
        OnPropertyChanged(nameof(ShowEmpty));
    }

    private static void AddSection(ObservableCollection<CardSection> target, string title, IEnumerable<CardItem> items)
    {
        var cards = items.ToArray();
        if (cards.Length > 0) target.Add(new CardSection { Title = title, Items = cards });
    }

    public Task PlayTopAt(int index) => _player.PlayQueue(TopTracks.ToArray(), index);

    public Task PlayAt(int index) => _player.PlayQueue(Tracks.ToArray(), index);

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
