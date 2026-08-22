using Microsoft.UI.Dispatching;

namespace ZvukPlayer.Services;

/// <summary>
/// Непрочитанные новости: флаг для бейджа в сайдбаре и фоновая проверка раз в шесть часов —
/// порт hasUnreadNews / startNewsPolling из AppState.
/// </summary>
public sealed class NewsService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromHours(6);

    private readonly ZvukService _zvuk;
    private readonly LogService _log;
    // Создаётся на UI-потоке (из конструктора MainWindow), как и LogService.
    private readonly DispatcherQueue? _uiQueue = DispatcherQueue.GetForCurrentThread();
    private DispatcherQueueTimer? _timer;

    public NewsService(ZvukService zvuk, LogService log)
    {
        _zvuk = zvuk;
        _log = log;
        // Смена аккаунта гасит бейдж: непрочитанное прошлого пользователя к новому отношения не имеет.
        _zvuk.ClientChanged += async (_, _) =>
        {
            SetUnread(false);
            await CheckAsync();
        };
    }

    public bool HasUnread { get; private set; }

    public event EventHandler? Changed;

    public async Task CheckAsync()
    {
        if (!_zvuk.IsAuthorized)
        {
            SetUnread(false);
            return;
        }
        try
        {
            SetUnread(await _zvuk.Client.HasUnreadNotificationsAsync());
        }
        catch (Exception ex)
        {
            _log.LogLocal("notificationsHasUnread", ex.ToString());
        }
    }

    /// <summary>Открытая лента гасит бейдж — как markNewsAsRead в onAppear оригинала.</summary>
    public async Task MarkReadAsync()
    {
        if (!HasUnread) return;
        SetUnread(false);
        try
        {
            await _zvuk.Client.ReadAllNotificationsAsync();
        }
        catch (Exception ex)
        {
            _log.LogLocal("readAllNotifications", ex.ToString());
        }
    }

    public void StartPolling()
    {
        if (_timer != null || _uiQueue == null) return;
        _timer = _uiQueue.CreateTimer();
        _timer.Interval = PollInterval;
        _timer.Tick += async (_, _) => await CheckAsync();
        _timer.Start();
    }

    private void SetUnread(bool value)
    {
        if (HasUnread == value) return;
        HasUnread = value;
        if (_uiQueue is { HasThreadAccess: false }) _uiQueue.TryEnqueue(() => Changed?.Invoke(this, EventArgs.Empty));
        else Changed?.Invoke(this, EventArgs.Empty);
    }
}
