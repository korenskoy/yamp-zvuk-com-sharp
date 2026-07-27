using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using ZvukPlayer.Services;
using ZvukPlayer.Views;

namespace ZvukPlayer;

public sealed partial class MainWindow : Window
{
    private readonly NavigationService _navigation;
    private readonly PlayerService _player;
    private readonly LogService _log;

    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SystemBackdrop = new MicaBackdrop();
        SetTitleBar(AppTitleBar);
        Title = "Звук [unofficial]";
        AppWindow.Resize(new SizeInt32(1280, 800));

        _navigation = AppServices.Get<NavigationService>();
        _player = AppServices.Get<PlayerService>();
        _log = AppServices.Get<LogService>();

        _navigation.Initialize(ContentFrame);
        PlayerBarControl.DataContext = _player;

        Nav.ItemInvoked += OnNavItemInvoked;
        Nav.BackRequested += (_, _) => _navigation.GoBack();
        _navigation.Navigated += (_, _) =>
        {
            Nav.IsBackEnabled = _navigation.CanGoBack;
            SyncSelection();
        };
        _player.ErrorOccurred += (_, message) =>
        {
            ShowError(message);
            _log.LogLocal("player", message);
        };

        if (App.StartupError != null) ShowError(App.StartupError);

        // Как в оригинальном плеере: без сохранённого токена сначала экран входа с инструкцией.
        if (AppServices.Get<AuthService>().LoadToken() != null)
        {
            Nav.SelectedItem = Nav.MenuItems[0];
            _navigation.Navigate<HomePage>();
        }
        else
        {
            Nav.SelectedItem = LoginNavItem;
            _navigation.Navigate<LoginPage>();
        }
    }

    private object LoginNavItem => Nav.FooterMenuItems[1];

    private void OnNavItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer?.Tag is not string tag) return;
        if (tag == "logs")
        {
            LogWindow.ShowSingleton();
            SyncSelection();
            return;
        }
        var target = tag switch
        {
            "home" => typeof(HomePage),
            "search" => typeof(SearchPage),
            "library" => typeof(LibraryPage),
            "login" => typeof(LoginPage),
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
            var t when t == typeof(SearchPage) => Nav.MenuItems[1],
            var t when t == typeof(LibraryPage) => Nav.MenuItems[2],
            var t when t == typeof(LoginPage) => LoginNavItem,
            _ => Nav.SelectedItem
        };
    }

    private void ShowError(string message)
    {
        ErrorBar.Message = message;
        ErrorBar.IsOpen = true;
    }
}
