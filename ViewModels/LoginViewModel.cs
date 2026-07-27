using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZvukPlayer.Services;
using ZvukPlayer.Views;

namespace ZvukPlayer.ViewModels;

public partial class LoginViewModel : ObservableObject
{
    private readonly ZvukService _zvuk;
    private readonly AuthService _auth;
    private readonly NavigationService _navigation;

    public LoginViewModel(ZvukService zvuk, AuthService auth, NavigationService navigation)
    {
        _zvuk = zvuk;
        _auth = auth;
        _navigation = navigation;
    }

    [ObservableProperty] public partial bool IsBusy { get; private set; }
    [ObservableProperty] public partial string? Error { get; private set; }

    public bool IsAuthorized => _zvuk.IsAuthorized;

    /// <summary>Обновляет привязки состояния при входе на страницу.</summary>
    public void RefreshState() => OnPropertyChanged(nameof(IsAuthorized));

    [RelayCommand]
    private async Task OpenTokenPage()
    {
        // Токен берётся из ответа https://zvuk.com/api/tiny/profile (поле result.token).
        await Windows.System.Launcher.LaunchUriAsync(new Uri("https://zvuk.com/api/tiny/profile"));
    }

    [RelayCommand]
    private async Task Login(string? token)
    {
        // Кавычки — для тех, кто копирует значение прямо из JSON: "abc123".
        token = token?.Trim().Trim('"').Trim();
        if (string.IsNullOrEmpty(token))
        {
            Error = "Вставьте токен из ответа API.";
            return;
        }
        IsBusy = true;
        Error = null;
        try
        {
            _zvuk.SetToken(token);
            await _zvuk.RefreshAuthorizationAsync();
            if (_zvuk.IsAuthorized)
            {
                _auth.SaveToken(token);
                OnPropertyChanged(nameof(IsAuthorized));
                _navigation.Navigate<HomePage>();
            }
            else if (_zvuk.LastAuthError != null)
            {
                // Реальная причина (сеть, анти-бот, ошибка разбора ответа) — смотрите журнал ниже.
                Error = ZvukService.FriendlyError(_zvuk.LastAuthError);
            }
            else
            {
                Error = "Токен не принят: API вернул анонимную сессию (is_anonymous: true). " +
                        "Убедитесь, что вы вошли в аккаунт на zvuk.com в том же браузере — на странице токена должно быть is_anonymous: false. Подробности — в журнале запросов.";
            }
        }
        catch (Exception ex)
        {
            Error = ZvukService.FriendlyError(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Пропустить вход — анонимный режим (главная и поиск доступны).</summary>
    [RelayCommand]
    private void ContinueAnonymously() => _navigation.Navigate<HomePage>();

    [RelayCommand]
    private async Task Logout()
    {
        IsBusy = true;
        Error = null;
        try
        {
            _auth.ClearToken();
            // Переинициализация вернёт анонимный токен и сбросит IsAuthorized.
            await _zvuk.InitializeAsync(_auth);
            OnPropertyChanged(nameof(IsAuthorized));
        }
        catch (Exception ex)
        {
            Error = ZvukService.FriendlyError(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
