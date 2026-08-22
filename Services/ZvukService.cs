using ZvukApiSharp;

namespace ZvukPlayer.Services;

/// <summary>Владеет экземпляром ZvukClient и состоянием авторизации.</summary>
public sealed class ZvukService
{
    private readonly LogService _log;
    private ZvukClient? _client;

    public ZvukService(LogService log)
    {
        _log = log;
    }

    public ZvukClient Client => _client ?? throw new InvalidOperationException("ZvukService не инициализирован");
    public bool IsAuthorized { get; private set; }

    /// <summary>Реальная ошибка последней проверки авторизации (null — её не было).</summary>
    public Exception? LastAuthError { get; private set; }

    /// <summary>Срабатывает после SetToken — страницы должны перезагрузить данные.</summary>
    public event EventHandler? ClientChanged;

    /// <summary>Загружает сохранённый токен или получает анонимный.</summary>
    public async Task InitializeAsync(AuthService auth, CancellationToken ct = default)
    {
        var token = auth.LoadToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            token = await ZvukClient.GetAnonymousTokenAsync(ct, UserAgentHelper.GetEdgeUserAgent()).ConfigureAwait(false);
        }
        SetToken(token);
        await RefreshAuthorizationAsync(ct).ConfigureAwait(false);
    }

    public void SetToken(string token)
    {
        _client = new ZvukClient(token, rateLimit: 5, userAgent: UserAgentHelper.GetEdgeUserAgent());
        _client.OnNetworkLog = e => _log.Log(e);
        _log.Secret = token;
        ClientChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Выход из аккаунта: сохранённый токен стирается, клиент переводится на анонимный.
    /// Смена токена сама сбрасывает кэш и коллекцию — они слушают ClientChanged.
    /// </summary>
    public async Task LogoutAsync(AuthService auth, CancellationToken ct = default)
    {
        auth.ClearToken();
        var token = await ZvukClient.GetAnonymousTokenAsync(ct, UserAgentHelper.GetEdgeUserAgent()).ConfigureAwait(true);
        SetToken(token);
        await RefreshAuthorizationAsync(ct).ConfigureAwait(true);
    }

    public async Task RefreshAuthorizationAsync(CancellationToken ct = default)
    {
        try
        {
            IsAuthorized = await Client.IsAuthorizedAsync(ct).ConfigureAwait(false);
            LastAuthError = null;
        }
        catch (Exception ex)
        {
            IsAuthorized = false;
            LastAuthError = ex;
        }
    }

    /// <summary>
    /// Понятное сообщение об ошибке API для InfoBar. null — показывать нечего:
    /// так выглядит отмена (пользователь ушёл со страницы), её оригинал тоже игнорирует.
    /// </summary>
    public static string? FriendlyError(Exception ex) => ex is OperationCanceledException ? null : ex is ZvukException ze ? ze.Kind switch
    {
        ZvukErrorKind.Unauthorized => "Требуется авторизация. Войдите по токену в настройках.",
        ZvukErrorKind.SubscriptionRequired => "Нужна подписка Zvuk для этого действия.",
        ZvukErrorKind.RateLimited => $"Слишком много запросов. Повторите через {ze.RetryAfter ?? 30} сек.",
        ZvukErrorKind.BotDetected => "Сервис заподозрил бота. Попробуйте позже или смените сеть.",
        ZvukErrorKind.QualityNotAvailable => "Запрошенное качество недоступно для этого трека.",
        ZvukErrorKind.TimedOut => "Превышено время ожидания. Проверьте соединение.",
        ZvukErrorKind.Network => "Ошибка сети. Проверьте подключение к интернету.",
        ZvukErrorKind.NotFound => "Не найдено.",
        _ => $"Ошибка API: {ze.Message}"
    } : $"Неожиданная ошибка: {ex.Message}";
}
