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

        _navigation.Initialize(ContentFrame);
        PlayerBarControl.DataContext = _player;

        Nav.ItemInvoked += OnNavItemInvoked;
        Nav.BackRequested += (_, _) => _navigation.GoBack();
        _navigation.Navigated += (_, _) =>
        {
            Nav.IsBackEnabled = _navigation.CanGoBack;
            // Синхронизация выделения меню с текущей страницей (навигация бывает и не из меню).
            Nav.SelectedItem = ContentFrame.CurrentSourcePageType switch
            {
                var t when t == typeof(HomePage) => Nav.MenuItems[0],
                var t when t == typeof(SearchPage) => Nav.MenuItems[1],
                var t when t == typeof(LibraryPage) => Nav.MenuItems[2],
                var t when t == typeof(LoginPage) => Nav.FooterMenuItems[0],
                _ => Nav.SelectedItem
            };
        };
        _player.ErrorOccurred += (_, message) => ShowError(message);

        if (App.StartupError != null) ShowError(App.StartupError);

        // Как в оригинальном плеере: без сохранённого токена сначала экран входа с инструкцией.
        if (AppServices.Get<AuthService>().LoadToken() != null)
        {
            Nav.SelectedItem = Nav.MenuItems[0];
            _navigation.Navigate<HomePage>();
        }
        else
        {
            Nav.SelectedItem = Nav.FooterMenuItems[0];
            _navigation.Navigate<LoginPage>();
        }
    }

    private void OnNavItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer?.Tag is not string tag) return;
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

    private void ShowError(string message)
    {
        ErrorBar.Message = message;
        ErrorBar.IsOpen = true;
    }
}
