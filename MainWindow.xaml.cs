using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using ZvukPlayer.Services;
using ZvukPlayer.Views;

namespace ZvukPlayer;

public sealed partial class MainWindow : Window
{
    private readonly NavigationService _navigation;
    private readonly PlayerService _player;
    private readonly LogService _log;
    private readonly ZvukService _zvuk;
    private readonly NewsService _news;
    private readonly SettingsService _settings;
    private readonly DispatcherTimer _placementTimer;
    private readonly TrayIcon _trayIcon;
    private readonly List<NavigationViewItem> _playlistItems = new();
    private bool _playlistsDirty = true;

    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SystemBackdrop = new MicaBackdrop();
        SetTitleBar(AppTitleBar);
        Title = "Звук [unofficial]";

        // Окно возвращается туда же, где его оставили. Геометрию пишем не на каждое событие,
        // а через паузу после последнего: иначе одно перетаскивание — это сотни записей на диск.
        _settings = AppServices.Get<SettingsService>();
        WindowPlacement.Restore(AppWindow, _settings);
        _placementTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _placementTimer.Tick += (_, _) =>
        {
            _placementTimer.Stop();
            WindowPlacement.Capture(AppWindow, _settings);
        };
        AppWindow.Changed += (_, args) =>
        {
            if (!args.DidPositionChange && !args.DidSizeChange) return;
            _placementTimer.Stop();
            _placementTimer.Start();
        };
        // Восстановленную геометрию сразу пишем обратно: если окно пришлось подвинуть
        // (монитор отключили), исправленное положение переживёт и аварийное завершение.
        WindowPlacement.Capture(AppWindow, _settings);

        // Крестик прячет окно в трей; настоящий выход — через меню иконки в трее.
        _trayIcon = new TrayIcon("Звук [unofficial]");
        _trayIcon.ShowRequested += (_, _) =>
        {
            AppWindow.Show();
            Activate();
        };
        _trayIcon.ExitRequested += (_, _) =>
        {
            SavePlacementNow();
            _trayIcon.Dispose();
            Application.Current.Exit();
        };
        AppWindow.Closing += (_, args) =>
        {
            args.Cancel = true;
            SavePlacementNow();
            AppWindow.Hide();
        };

        _navigation = AppServices.Get<NavigationService>();
        _player = AppServices.Get<PlayerService>();
        _log = AppServices.Get<LogService>();
        _zvuk = AppServices.Get<ZvukService>();
        _news = AppServices.Get<NewsService>();

        _navigation.Initialize(ContentFrame);
        PlayerBarControl.DataContext = _player;
        PlayerBarControl.CoverClicked += (_, _) => ShowCoverSheet();
        CoverSheet.DataContext = _player;
        CoverSheet.ArtistClicked += (_, id) =>
        {
            HideCoverSheet();
            _navigation.Navigate<ArtistPage>(id);
        };

        Nav.ItemInvoked += OnNavItemInvoked;
        Nav.BackRequested += (_, _) => _navigation.GoBack();
        // Боковые кнопки мыши (XButton1/2) — назад/вперёд, как MouseNavigationHandler в оригинале.
        Content.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnMouseNavButtonPressed), true);
        _navigation.Navigated += async (_, _) =>
        {
            Nav.IsBackEnabled = _navigation.CanGoBack;
            SyncSelection();
            await LoadSidebarPlaylistsAsync();
        };
        _zvuk.ClientChanged += (_, _) => _playlistsDirty = true;
        _player.ErrorOccurred += (_, message) =>
        {
            ShowError(message);
            _log.LogLocal("player", message);
        };

        // Бейдж непрочитанных новостей и фоновая проверка раз в шесть часов, как в оригинале.
        _news.Changed += (_, _) => NewsBadge.Visibility = _news.HasUnread ? Visibility.Visible : Visibility.Collapsed;
        _news.StartPolling();
        _ = _news.CheckAsync();

        if (App.StartupError != null) ShowError(App.StartupError);

        // Как в оригинальном плеере: без сохранённого токена сначала экран входа с инструкцией.
        // Отдельного пункта меню у него нет — туда же приводит «Выйти» из настроек.
        if (AppServices.Get<AuthService>().LoadToken() != null)
        {
            Nav.SelectedItem = Nav.MenuItems[0];
            _navigation.Navigate<HomePage>();
        }
        else
        {
            _navigation.Navigate<LoginPage>();
        }
    }

    /// <summary>Записать геометрию сразу — когда ждать таймер уже некогда (уход в трей и выход).</summary>
    private void SavePlacementNow()
    {
        _placementTimer.Stop();
        WindowPlacement.Capture(AppWindow, _settings);
    }

    private object NewsNavItem => Nav.FooterMenuItems[0];

    private object BlacklistNavItem => Nav.FooterMenuItems[1];

    private object SettingsNavItem => Nav.FooterMenuItems[3];

    private void OnMouseNavButtonPressed(object sender, PointerRoutedEventArgs e)
    {
        var kind = e.GetCurrentPoint(null).Properties.PointerUpdateKind;
        if (kind == Microsoft.UI.Input.PointerUpdateKind.XButton1Pressed && _navigation.CanGoBack)
        {
            _navigation.GoBack();
            e.Handled = true;
        }
        else if (kind == Microsoft.UI.Input.PointerUpdateKind.XButton2Pressed && _navigation.CanGoForward)
        {
            _navigation.GoForward();
            e.Handled = true;
        }
    }

    private void OnNavItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer?.Tag is not string tag) return;
        if (tag == "logs")
        {
            LogWindow.ShowSingleton();
            SyncSelection();
            return;
        }
        if (tag.StartsWith("playlist:", StringComparison.Ordinal))
        {
            _navigation.Navigate<PlaylistPage>(tag["playlist:".Length..]);
            return;
        }
        var target = tag switch
        {
            "home" => typeof(HomePage),
            "popular" => typeof(PopularPage),
            "search" => typeof(SearchPage),
            "library" => typeof(LibraryPage),
            "history" => typeof(HistoryPage),
            "radio" => typeof(RadioPage),
            "news" => typeof(NewsPage),
            "blacklist" => typeof(BlacklistPage),
            "wave" => typeof(WavePage),
            "settings" => typeof(SettingsPage),
            _ => null
        };
        if (target != null && ContentFrame.CurrentSourcePageType != target)
            _navigation.Navigate(target);
    }

    /// <summary>Синхронизация выделения меню с текущей страницей (навигация бывает и не из меню).</summary>
    private void SyncSelection()
    {
        Nav.SelectedItem = ContentFrame.CurrentSourcePageType switch
        {
            var t when t == typeof(HomePage) => Nav.MenuItems[0],
            var t when t == typeof(PopularPage) => Nav.MenuItems[1],
            var t when t == typeof(SearchPage) => Nav.MenuItems[2],
            var t when t == typeof(LibraryPage) => Nav.MenuItems[3],
            var t when t == typeof(HistoryPage) => Nav.MenuItems[4],
            var t when t == typeof(RadioPage) => Nav.MenuItems[5],
            var t when t == typeof(WavePage) => Nav.MenuItems[6],
            var t when t == typeof(NewsPage) => NewsNavItem,
            var t when t == typeof(BlacklistPage) => BlacklistNavItem,
            var t when t == typeof(SettingsPage) => SettingsNavItem,
            _ => Nav.SelectedItem
        };
    }

    /// <summary>Плейлисты пользователя в сайдбаре (как секция «Плейлисты» в оригинале). Ленивая загрузка по флагу.</summary>
    private async Task LoadSidebarPlaylistsAsync()
    {
        if (!_playlistsDirty) return;
        _playlistsDirty = false;

        foreach (var item in _playlistItems) Nav.MenuItems.Remove(item);
        _playlistItems.Clear();

        if (!_zvuk.IsAuthorized) return;
        try
        {
            var cache = AppServices.Get<CacheService>();
            var ids = await cache.GetUserPlaylistIdsAsync();
            var playlists = await cache.GetSimplePlaylistsAsync(ids);
            foreach (var p in playlists)
            {
                var item = new NavigationViewItem
                {
                    Content = p.Title,
                    Tag = $"playlist:{p.Id}",
                    Icon = new FontIcon { Glyph = "\uE8FD" }
                };
                // Удаление из контекстного меню — как в сайдбаре оригинала.
                var delete = new MenuFlyoutItem { Text = "Удалить", Icon = new FontIcon { Glyph = "\uE74D" } };
                delete.Click += async (_, _) => await DeletePlaylistAsync(p.Id, p.Title);
                item.ContextFlyout = new MenuFlyout { Items = { delete } };
                _playlistItems.Add(item);
                Nav.MenuItems.Add(item);
            }
        }
        catch (Exception ex)
        {
            _log.LogLocal("sidebar", $"Не удалось загрузить плейлисты: {ex.Message}");
        }
    }

    /// <summary>Удалить свой плейлист с подтверждением и перечитать сайдбар.</summary>
    private async Task DeletePlaylistAsync(string id, string title)
    {
        var confirm = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "Удалить плейлист?",
            Content = $"«{title}» будет удалён безвозвратно.",
            PrimaryButtonText = "Удалить",
            CloseButtonText = "Отмена",
            DefaultButton = ContentDialogButton.Close
        };
        if (await confirm.ShowAsync() != ContentDialogResult.Primary) return;

        try
        {
            if (!await _zvuk.Client.RemovePlaylistAsync(id))
            {
                ShowError("Не удалось удалить плейлист.");
                return;
            }
            var cache = AppServices.Get<CacheService>();
            cache.InvalidateUserPlaylists();
            cache.InvalidatePlaylist(id);
            _playlistsDirty = true;
            // Если открыт удалённый плейлист, оставаться на нём незачем.
            if (ContentFrame.CurrentSourcePageType == typeof(PlaylistPage)) _navigation.Navigate<HomePage>();
            await LoadSidebarPlaylistsAsync();
        }
        catch (Exception ex)
        {
            _log.LogLocal($"removePlaylist {id}", ex.ToString());
            if (ZvukService.FriendlyError(ex) is { } message) ShowError(message);
        }
    }

    private void ShowError(string message)
    {
        ErrorBar.Message = message;
        ErrorBar.IsOpen = true;
    }

    private void ShowCoverSheet()
    {
        CoverOverlay.Visibility = Visibility.Visible;
        CoverOverlay.Focus(FocusState.Programmatic);
    }

    private void HideCoverSheet() => CoverOverlay.Visibility = Visibility.Collapsed;

    private void CoverOverlay_Tapped(object sender, TappedRoutedEventArgs e) => HideCoverSheet();

    private void CoverOverlay_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape)
        {
            HideCoverSheet();
            e.Handled = true;
        }
    }
}
