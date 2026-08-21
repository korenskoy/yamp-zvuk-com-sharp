using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZvukPlayer.Services;

namespace ZvukPlayer.ViewModels;

/// <summary>
/// «Настройки»: аккаунт, подписка, качество потока, кэш обложек и версия.
/// Порт SettingsView из оригинала без разделов, которых в плеере нет (Last.fm, строка меню).
/// </summary>
public partial class SettingsViewModel : ObservableObject
{
    private readonly ZvukService _zvuk;
    private readonly SettingsService _settings;
    private readonly LogService _log;

    public SettingsViewModel(ZvukService zvuk, SettingsService settings, LogService log)
    {
        _zvuk = zvuk;
        _settings = settings;
        _log = log;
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

    public async Task LoadAsync()
    {
        if (IsLoading || !IsAuthorized) return;
        IsLoading = true;
        Error = null;
        try
        {
            // Последовательно: оригинал запрещает параллельные запросы к API.
            var profile = await _zvuk.Client.GetProfileAsync();
            AccountName = Blank(profile.Result?.Name ?? profile.Result?.Username);
            AccountEmail = Blank(profile.Result?.Email);

            var subscriptions = await _zvuk.Client.GetSubscriptionsAsync();
            var main = subscriptions.Main;
            HasSubscription = main != null;
            if (main == null) return;
            PlanName = main.Name;
            PlanStatus = main.Status;
            PlanPrice = main.Price is { } price ? $"{price:0.##} ₽" : Blank(main.SubscriptionType?.Price?.ToString("0.##"));
            PlanExpires = FormatDate(main.ExpirationDate);
            PlanPlatform = Blank(main.Platform);
            IsTrial = main.IsTrial;
        }
        catch (Exception ex)
        {
            Error = ZvukService.FriendlyError(ex);
            _log.LogLocal("settings", ex.ToString());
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
