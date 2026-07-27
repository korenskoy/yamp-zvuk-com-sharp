using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using ZvukPlayer.Services;
using ZvukPlayer.ViewModels;

namespace ZvukPlayer.Views;

public sealed partial class LoginPage : Page
{
    public LoginViewModel ViewModel { get; }

    public LoginPage()
    {
        InitializeComponent();
        ViewModel = new LoginViewModel(
            AppServices.Get<ZvukService>(), AppServices.Get<AuthService>(), AppServices.Get<NavigationService>());
        DataContext = ViewModel;
    }

    private void OpenLog_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e) => LogWindow.ShowSingleton();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        // IsAuthorized мог измениться с прошлого посещения страницы.
        ViewModel.RefreshState();
    }

    private async void LoginButton_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        await ViewModel.LoginCommand.ExecuteAsync(TokenBox.Password);
        ShowError();
    }

    private async void LogoutButton_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        await ViewModel.LogoutCommand.ExecuteAsync(null);
        ShowError();
    }

    private void ShowError()
    {
        ErrorBar.IsOpen = false;
        if (ViewModel.Error != null)
        {
            ErrorBar.Message = ViewModel.Error;
            ErrorBar.IsOpen = true;
        }
    }
}
