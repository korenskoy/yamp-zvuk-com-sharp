using System.Collections.ObjectModel;
using Microsoft.UI.Dispatching;
using ZvukApiSharp.Networking;

namespace ZvukPlayer.Services;

/// <summary>
/// Журнал сетевых запросов для панели диагностики (страница «Вход»).
/// Токен в телах ответов маскируется — это полный доступ к аккаунту.
/// </summary>
public sealed class LogService
{
    private const int MaxEntries = 200;

    // Создаётся на UI-потоке (через DI при первом запросе ZvukService в App.OnLaunched).
    private readonly DispatcherQueue? _uiQueue = DispatcherQueue.GetForCurrentThread();

    public ObservableCollection<string> Entries { get; } = new();

    /// <summary>Секрет, маскируемый в логах (текущий токен).</summary>
    public string? Secret { get; set; }

    public void Log(NetworkLogEntry e)
    {
        var line = Format(e);
        if (_uiQueue is { HasThreadAccess: false }) _uiQueue.TryEnqueue(() => Add(line));
        else Add(line);
    }

    private void Add(string line)
    {
        Entries.Insert(0, line);
        while (Entries.Count > MaxEntries) Entries.RemoveAt(Entries.Count - 1);
    }

    private string Format(NetworkLogEntry e)
    {
        var body = e.ResponseBody;
        if (!string.IsNullOrEmpty(body))
        {
            body = body.Replace('\n', ' ').Replace('\r', ' ').Trim();
            if (body.Length > 300) body = body[..300] + "…";
        }
        var line = $"[{e.Timestamp:HH:mm:ss}] {e.Method} {e.Url} → {(e.StatusCode?.ToString() ?? "—")}, {e.BytesReceived} B, {(int)e.Duration.TotalMilliseconds} мс"
            + (e.Error != null ? $"\n    ошибка: {e.Error}" : "")
            + (body != null ? $"\n    {body}" : "");
        return Secret is { Length: > 0 } secret ? line.Replace(secret, "***") : line;
    }
}
