using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using ZvukApiSharp;
using ZvukApiSharp.Models;
using ZvukPlayer.Models;
using ZvukPlayer.Services;
using ZvukPlayer.Views;

namespace ZvukPlayer.ViewModels;

/// <summary>Вкладки ленты новостей — порт NewsTab. Отличаются только набором типов уведомлений.</summary>
public enum NewsTab { All, Music, Podcasts, Books, Friends }

/// <summary>«Новости»: релизы артистов, эпизоды подкастов, книги и активность друзей, на которых подписан пользователь.</summary>
public partial class NewsViewModel : ObservableObject
{
    private const int PageSize = 30;

    private static readonly NotificationType[] AllTypes =
    [
        NotificationType.NewRelease, NotificationType.NewPodcastEpisode, NotificationType.NewBook,
        NotificationType.NewProfilePlaylist, NotificationType.PlaylistTracksAdded, NotificationType.PlaylistLiked
    ];

    private static readonly CultureInfo NewsCulture = new("ru-RU");

    private readonly ZvukService _zvuk;
    private readonly CacheService _cache;
    private readonly PlayerService _player;
    private readonly NavigationService _navigation;
    private readonly LogService _log;

    private readonly List<NewsItem> _items = new();
    private CancellationTokenSource? _playAllCts;
    private string? _cursor;

    public NewsViewModel(ZvukService zvuk, CacheService cache, PlayerService player,
        NavigationService navigation, LogService log)
    {
        _zvuk = zvuk;
        _cache = cache;
        _player = player;
        _navigation = navigation;
        _log = log;
    }

    /// <summary>Лента, разбитая на дни: «Сегодня», «Вчера», дальше дата.</summary>
    public ObservableCollection<NewsGroup> Groups { get; } = new();

    [ObservableProperty] public partial NewsTab SelectedTab { get; private set; } = NewsTab.All;
    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial bool IsLoadingMore { get; private set; }
    [ObservableProperty] public partial bool IsEmpty { get; private set; }
    [ObservableProperty] public partial string? Error { get; private set; }
    [ObservableProperty] public partial bool HasNextPage { get; private set; }

    /// <summary>Идёт сбор треков для «Слушать всё»: кнопка показывает счётчик и не нажимается.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressText))]
    [NotifyPropertyChangedFor(nameof(CanPlayAll))]
    public partial bool IsCollecting { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressText))]
    public partial int CollectedCount { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressText))]
    public partial int CollectTotal { get; private set; }

    public string ProgressText => $"{CollectedCount} / {CollectTotal}";

    /// <summary>Книги плеер не играет — на их вкладке кнопки нет, как и в оригинале.</summary>
    public bool CanPlayAll => SelectedTab != NewsTab.Books && _items.Count > 0 && !IsLoading && !IsCollecting;

    public bool CanLoadMore => HasNextPage && !string.IsNullOrEmpty(_cursor);

    private static NotificationType[] TypesFor(NewsTab tab) => tab switch
    {
        NewsTab.Music => [NotificationType.NewRelease],
        NewsTab.Podcasts => [NotificationType.NewPodcastEpisode],
        NewsTab.Books => [NotificationType.NewBook],
        NewsTab.Friends =>
        [
            NotificationType.NewProfilePlaylist, NotificationType.PlaylistTracksAdded, NotificationType.PlaylistLiked
        ],
        _ => AllTypes
    };

    public async Task SelectTabAsync(NewsTab tab)
    {
        if (SelectedTab == tab) return;
        SelectedTab = tab;
        await LoadAsync();
    }

    public async Task LoadAsync()
    {
        if (IsLoading) return;
        CancelPlayAll();
        IsLoading = true;
        Error = null;
        _cursor = null;
        HasNextPage = false;
        try
        {
            var feed = await _zvuk.Client.GetNotificationsAsync(TypesFor(SelectedTab), limit: PageSize);
            _items.Clear();
            Append(feed);
        }
        catch (Exception ex)
        {
            _log.LogLocal("getNotifications", ex.ToString());
            Error = ZvukService.FriendlyError(ex);
            _items.Clear();
            Rebuild();
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(CanPlayAll));
        }
    }

    public async Task LoadMoreAsync()
    {
        if (IsLoading || IsLoadingMore || !CanLoadMore) return;
        IsLoadingMore = true;
        try
        {
            var feed = await _zvuk.Client.GetNotificationsAsync(TypesFor(SelectedTab), _cursor, PageSize);
            Append(feed);
        }
        catch (Exception ex)
        {
            _log.LogLocal("getNotifications", ex.ToString());
            Error = ZvukService.FriendlyError(ex);
        }
        finally
        {
            IsLoadingMore = false;
        }
    }

    private void Append(NotificationsFeed feed)
    {
        // Уведомления неизвестного типа (FromNotification вернул null) просто выпадают из ленты.
        _items.AddRange(feed.Notifications.Select(NewsItem.FromNotification).OfType<NewsItem>());
        _cursor = feed.PageInfo.Cursor;
        HasNextPage = feed.PageInfo.HasNextPage;
        Rebuild();
    }

    /// <summary>Пересобирает группы по дням. Лента приходит отсортированной — порядок сохраняем.</summary>
    private void Rebuild()
    {
        Groups.Clear();
        foreach (var group in _items.GroupBy(DayLabel))
            Groups.Add(new NewsGroup { Label = group.Key, Items = group.ToArray() });
        IsEmpty = _items.Count == 0;
        OnPropertyChanged(nameof(CanLoadMore));
        OnPropertyChanged(nameof(CanPlayAll));
    }

    private static string DayLabel(NewsItem item)
    {
        var today = DateTimeOffset.Now.Date;
        var day = item.CreatedAt.Date;
        if (day == today) return "Сегодня";
        if (day == today.AddDays(-1)) return "Вчера";
        return day.Year == today.Year
            ? item.CreatedAt.ToString("d MMMM", NewsCulture)
            : item.CreatedAt.ToString("d MMMM, yyyy 'г'", NewsCulture);
    }

    public void Open(NewsItem item)
    {
        if (!item.CanOpen || item.TargetId is not { } id) return;
        if (item.Kind == NewsKind.Release) _navigation.Navigate<ReleasePage>(id);
        else _navigation.Navigate<PlaylistPage>(id);
    }

    /// <summary>
    /// «Слушать всё»: треки собираются последовательно и отдаются плееру батчами —
    /// воспроизведение начинается с первого готового, не дожидаясь всех тридцати запросов.
    /// </summary>
    public void PlayAll()
    {
        CancelPlayAll();
        var cts = _playAllCts = new CancellationTokenSource();
        _ = CollectAndPlayAsync(cts.Token);
    }

    /// <summary>Сбор отменяется при уходе со страницы и при смене вкладки: фоновые батчи
    /// не должны дописываться в очередь, которую пользователь уже сменил.</summary>
    public void CancelPlayAll()
    {
        _playAllCts?.Cancel();
        _playAllCts = null;
    }

    private async Task CollectAndPlayAsync(CancellationToken ct)
    {
        var playable = _items.Where(i => i.IsPlayable).ToArray();
        if (playable.Length == 0) return;

        CollectedCount = 0;
        CollectTotal = playable.Length;
        IsCollecting = true;
        var started = false;
        var generation = 0;
        try
        {
            foreach (var item in playable)
            {
                ct.ThrowIfCancellationRequested();
                // Очередь перехватили другим воспроизведением — досыпать в неё чужие треки нельзя.
                if (started && _player.QueueGeneration != generation) return;

                var batch = await FetchTracksAsync(item, ct);
                ct.ThrowIfCancellationRequested();
                if (batch.Count > 0)
                {
                    if (started)
                    {
                        _player.AppendToQueue(batch);
                    }
                    else
                    {
                        await _player.PlayQueue(batch, 0);
                        generation = _player.QueueGeneration;
                        started = true;
                    }
                }
                CollectedCount++;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _log.LogLocal("newsPlayAll", ex.ToString());
            Error = ZvukService.FriendlyError(ex);
        }
        finally
        {
            IsCollecting = false;
        }
    }

    /// <summary>Треки одной новости. Ошибка по одному элементу не роняет весь сбор — транспорт её уже записал.</summary>
    private async Task<IReadOnlyList<TrackItem>> FetchTracksAsync(NewsItem item, CancellationToken ct)
    {
        try
        {
            switch (item.Kind)
            {
                case NewsKind.Release when item.TargetId is { } releaseId:
                {
                    var release = await _cache.GetReleaseAsync(releaseId, ct);
                    return release == null ? [] : TrackItem.FromSimple(release.Tracks);
                }
                case NewsKind.Playlist when item.TargetId is { } playlistId:
                {
                    var playlist = await _cache.GetPlaylistAsync(playlistId, ct);
                    return playlist == null ? [] : TrackItem.FromSimple(playlist.Tracks);
                }
                case NewsKind.Episode when item.TrackId is { } trackId:
                {
                    var track = await _cache.GetTrackAsync(trackId, ct);
                    return track == null ? [] : [TrackItem.FromTrack(track)];
                }
                default:
                    return [];
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { return []; }
    }
}
