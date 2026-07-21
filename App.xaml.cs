using Microsoft.UI.Xaml;
using ZvukPlayer.Services;

namespace ZvukPlayer;

public partial class App : Application
{
    /// <summary>Ошибка инициализации API (показывается в оболочке).</summary>
    public static string? StartupError { get; private set; }

    public App()
    {
        InitializeComponent();
        AppServices.Init();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            await AppServices.Get<ZvukService>().InitializeAsync(AppServices.Get<AuthService>());
        }
        catch (Exception ex)
        {
            StartupError = ZvukService.FriendlyError(ex);
        }

        var window = new MainWindow();
        window.Activate();
    }
}
