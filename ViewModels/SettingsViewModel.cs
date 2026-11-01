using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZvukApiSharp;
using ZvukPlayer.Services;
using ZvukPlayer.Views;

namespace ZvukPlayer.ViewModels;

/// <summary>
/// «Настройки»: аккаунт, подписка, Last.fm, качество потока, кэш обложек и версия.
/// Порт SettingsView из оригинала без разделов, которых в плеере нет (строка меню).
/// </summary>
public partial class SettingsViewModel : ObservableObject
{
    private readonly ZvukService _zvuk;
    private readonly SettingsService _settings;
    private readonly LogService _log;
    private readonly LastFmService _lastFm;
    private readonly AuthService _auth;
    private readonly PlayerService _player;
    private readonly NavigationService _navigation;

    public SettingsViewModel(ZvukService zvuk, SettingsService settings, LogService log, LastFmService lastFm,
        AuthService auth, PlayerService player, NavigationService navigation)
    {
        _zvuk = zvuk;
        _settings = settings;
        _log = log;
        _lastFm = lastFm;
        _auth = auth;
        _player = player;
        _navigation = navigation;
        Version = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "—";
        RefreshCacheSize();
    }

    /// <summary>Для биндинга ComboBox качества — тот же объект, что использует PlayerBar.</summary>
    public SettingsService Settings => _settings;

    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial string? Error { get; private set; }

    [ObservableProperty] public partial string AccountName { get; private set; } = "—";
    [ObservableProperty] public partial string AccountEmail { get; private set; } = "—";

    [ObservableProperty] public partial bool HasSubscription { get; private set; }
    [ObservableProperty] public partial string PlanName { get; private set; } = "";
    [ObservableProperty] public partial string PlanStatus { get; private set; } = "";
    [ObservableProperty] public partial string PlanPrice { get; private set; } = "";
    [ObservableProperty] public partial string PlanExpires { get; private set; } = "";
    [ObservableProperty] public partial string PlanPlatform { get; private set; } = "";
    [ObservableProperty] public partial bool IsTrial { get; private set; }

    [ObservableProperty] public partial string CacheSize { get; private set; } = "";
    [ObservableProperty] public partial string Version { get; private set; }

    public bool IsAuthorized => _zvuk.IsAuthorized;

    /// <summary>Открыть экран входа. Отдельного пункта в сайдбаре нет — как и в оригинале,
    /// где экран входа показывается вместо окна, пока пользователь не вошёл.</summary>
    [RelayCommand]
    private void Login() => _navigation.Navigate<LoginPage>();

    /// <summary>Выход из аккаунта — как в настройках оригинала: кэш сбрасывается, плеер
    /// останавливается, приложение возвращается на экран входа.</summary>
    [RelayCommand]
    private async Task Logout()
    {
        IsLoading = true;
        Error = null;
        try
        {
            _player.StopAndClear();
            await _zvuk.LogoutAsync(_auth);
            _navigation.Navigate<LoginPage>();
        }
        catch (Exception ex)
        {
            Error = ZvukService.FriendlyError(ex);
            _log.LogLocal("logout", ex.ToString());
        }
        finally
        {
            IsLoading = false;
        }
    }

    // --- Last.fm ---

    /// <summary>Ключи подставлены при сборке. Без Secrets.props раздел показывает подсказку.</summary>
    public bool IsLastFmConfigured => _lastFm.IsConfigured;
    public bool IsLastFmConnected => _lastFm.State == LastFmState.Connected;
    public bool IsLastFmConnecting => _lastFm.State == LastFmState.Connecting;
    public bool CanConnectLastFm => _lastFm.State == LastFmState.Disconnected;

    public string LastFmStatus => _lastFm.State switch
    {
        LastFmState.Connected => _lastFm.Username is { Length: > 0 } name ? $"Подключён как {name}" : "Подключён",
        LastFmState.Connecting => "Подтвердите доступ в браузере…",
        _ => "Не подключён"
    };

    /// <summary>Накопившиеся прослушивания — видно, что скробблинг встал (порт pendingScrobbleCount).</summary>
    public bool HasLastFmPending => _lastFm.PendingCount > 0;
    public string LastFmPendingText => $"Ждут отправки: {_lastFm.PendingCount}";

    public bool ScrobblingEnabled
    {
        get => _settings.ScrobblingEnabled;
        set
        {
            if (_settings.ScrobblingEnabled == value) return;
            _settings.ScrobblingEnabled = value;
            _settings.Save();
            OnPropertyChanged();
        }
    }

    /// <summary>Состояние подключения меняется асинхронно — страница зовёт это по событию сервиса.</summary>
    public void RefreshLastFm()
    {
        OnPropertyChanged(nameof(IsLastFmConnected));
        OnPropertyChanged(nameof(IsLastFmConnecting));
        OnPropertyChanged(nameof(CanConnectLastFm));
        OnPropertyChanged(nameof(LastFmStatus));
        OnPropertyChanged(nameof(HasLastFmPending));
        OnPropertyChanged(nameof(LastFmPendingText));
    }

    [RelayCommand]
    private async Task ConnectLastFm()
    {
        await _lastFm.ConnectAsync();
        RefreshLastFm();
    }

    [RelayCommand]
    private void DisconnectLastFm()
    {
        _lastFm.Disconnect();
        RefreshLastFm();
    }

    public async Task LoadAsync()
    {
        if (IsLoading || !IsAuthorized) return;
        IsLoading = true;
        Error = null;
        try
        {
            // Последовательно, но независимо: блокировка REST-профиля не скрывает подписку.
            try
            {
                var subscriptions = await _zvuk.Client.GetSubscriptionsAsync();
                var main = subscriptions.Main;
                HasSubscription = main != null;
                PlanName = main?.Name ?? "";
                PlanStatus = main?.Status ?? "";
                PlanPrice = main == null ? "" : main.Price is { } price
                    ? $"{price:0.##} ₽" : Blank(main.SubscriptionType?.Price?.ToString("0.##"));
                PlanExpires = main == null ? "" : FormatDate(main.ExpirationDate);
                PlanPlatform = main == null ? "" : Blank(main.Platform);
                IsTrial = main?.IsTrial ?? false;
            }
            catch (Exception ex)
            {
                Error = ZvukService.FriendlyError(ex);
                _log.LogLocal("settings/subscription", ex.ToString());
            }

            AccountName = "—";
            AccountEmail = "—";
            try
            {
                var profile = await _zvuk.Client.GetProfileAsync();
                AccountName = Blank(profile.Result?.Name ?? profile.Result?.Username);
                AccountEmail = Blank(profile.Result?.Email);
            }
            catch (ZvukException ex) when (ex.Kind == ZvukErrorKind.BotDetected)
            {
                // Подписка уже загружена; отсутствие профиля при 418 — ожидаемая деградация.
                _log.LogLocal("settings/profile", ex.ToString());
            }
            catch (Exception ex)
            {
                Error ??= ZvukService.FriendlyError(ex);
                _log.LogLocal("settings/profile", ex.ToString());
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void ClearImageCache()
    {
        ImageCacheService.Shared.Clear();
        RefreshCacheSize();
    }

    private void RefreshCacheSize()
    {
        var bytes = ImageCacheService.Shared.DiskUsageBytes;
        CacheSize = bytes >= 1024 * 1024
            ? $"{bytes / 1024.0 / 1024.0:0.#} МБ"
            : $"{bytes / 1024.0:0.#} КБ";
    }

    private static string Blank(string? value) => string.IsNullOrWhiteSpace(value) ? "—" : value;

    /// <summary>Дата подписки приходит строкой ISO-8601; показываем по-человечески.</summary>
    private static string FormatDate(string? iso) =>
        DateTimeOffset.TryParse(iso, out var date) ? date.ToLocalTime().ToString("d MMMM yyyy") : Blank(iso);
}
