using ZvukPlayer.Models;

namespace ZvukPlayer.Services;

/// <summary>
/// Опрашивает MetaDataUrl радиостанции и сообщает, когда в эфире сменился трек.
///
/// Расписание адаптивное, как у веб-клиента zvuk.com: тот берёт из ответа время окончания
/// текущего трека и планирует ровно один запрос на этот момент, а не долбит сервер с
/// постоянным интервалом. Провайдеры, которые расписания не дают, опрашиваются раз в
/// 30 секунд — втрое реже, чем запасные 10 секунд у веб-клиента.
///
/// Запускать с UI-потока: обратный вызов приходит в него же.
/// </summary>
public sealed class RadioMetadataPoller
{
    /// <summary>Шаг для провайдеров, не сообщающих, когда закончится трек.</summary>
    private static readonly TimeSpan FallbackInterval = TimeSpan.FromSeconds(30);

    /// <summary>Ниже этого порога не опускаемся, даже если расписание говорит «уже пора».</summary>
    private static readonly TimeSpan MinimumInterval = TimeSpan.FromSeconds(10);

    private readonly HttpClient _http = CreateClient();
    private CancellationTokenSource? _cts;
    private string? _lastId;

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgentHelper.GetEdgeUserAgent());
        return http;
    }

    /// <summary>Начать опрос. Повторный вызов заменяет предыдущий цикл.</summary>
    public void Start(string url, Action<RadioNowPlaying> onChange)
    {
        Stop();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return;
        var cts = _cts = new CancellationTokenSource();
        _ = PollAsync(uri, onChange, cts.Token);
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts = null;
        _lastId = null;
    }

    private async Task PollAsync(Uri uri, Action<RadioNowPlaying> onChange, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var nowPlaying = await FetchAsync(uri, ct);
            if (ct.IsCancellationRequested) return;

            if (nowPlaying is { DisplayLine: not null } && IsNewEntry(nowPlaying)) onChange(nowPlaying);

            try { await Task.Delay(DelayAfter(nowPlaying), ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>
    /// Смену определяем по идентификатору записи, а когда его нет — по самой паре
    /// «исполнитель — название».
    /// </summary>
    private bool IsNewEntry(RadioNowPlaying nowPlaying)
    {
        var key = nowPlaying.Id ?? nowPlaying.DisplayLine;
        if (key == _lastId) return false;
        _lastId = key;
        return true;
    }

    /// <summary>
    /// Ошибки и таймауты гасим молча: метаданные — украшение, из-за них звук прерываться
    /// не должен. Хосты чужие и падают независимо от Zvuk.
    /// </summary>
    private async Task<RadioNowPlaying?> FetchAsync(Uri uri, CancellationToken ct)
    {
        try
        {
            var json = await _http.GetStringAsync(uri, ct);
            return RadioNowPlaying.Parse(json);
        }
        catch
        {
            return null;
        }
    }

    private static TimeSpan DelayAfter(RadioNowPlaying? nowPlaying)
    {
        if (nowPlaying == null) return FallbackInterval;
        if (nowPlaying.EndsAt is { } endsAt)
        {
            var left = endsAt - DateTimeOffset.Now;
            return left > TimeSpan.Zero && left > MinimumInterval ? left : MinimumInterval;
        }
        if (nowPlaying.Runtime is > 0 and var runtime)
        {
            var byRuntime = TimeSpan.FromSeconds(runtime);
            return byRuntime > MinimumInterval ? byRuntime : MinimumInterval;
        }
        return FallbackInterval;
    }
}
