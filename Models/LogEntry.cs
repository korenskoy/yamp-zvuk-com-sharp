using System.Text.Json;
using Microsoft.UI;
using Microsoft.UI.Xaml.Media;
using ZvukApiSharp.Networking;

namespace ZvukPlayer.Models;

/// <summary>
/// Структурированная запись сетевого журнала (по образцу LogStore.Entry из yamp-zvuk-com).
/// Тела запроса/ответа хранятся целиком — для детального просмотра.
/// </summary>
public sealed class LogEntry
{
    private static readonly SolidColorBrush OkBrush = new(Colors.LightGreen);
    private static readonly SolidColorBrush ErrorBrush = new(Colors.Salmon);
    private static readonly SolidColorBrush TextBrush = new(Colors.White);

    public DateTimeOffset Timestamp { get; init; }
    public string Method { get; init; } = "";
    public string Url { get; init; } = "";
    public int? StatusCode { get; init; }
    public TimeSpan Duration { get; init; }
    public string? Error { get; init; }
    public int BytesSent { get; init; }
    public int BytesReceived { get; init; }
    public string? RequestBody { get; init; }
    public string? ResponseBody { get; init; }

    public bool IsError => Error != null || StatusCode >= 400;
    /// <summary>Есть что показать в панели деталей. У локальных ошибок и Last.fm тел нет,
    /// но есть текст ошибки со стек-трейсом — раньше по таким записям не открывалось ничего.</summary>
    public bool HasDetails => RequestBody != null || ResponseBody != null || Error != null;

    /// <summary>Вкладки «Ответ»/«Запрос» нужны, только когда тела действительно есть.</summary>
    public bool HasBodies => RequestBody != null || ResponseBody != null;

    public string FormattedTime => Timestamp.ToString("HH:mm:ss.fff");

    public string StatusText => StatusCode?.ToString() ?? "ERR";
    public Brush StatusBrush => IsError ? ErrorBrush : OkBrush;
    public Brush UrlBrush => IsError ? ErrorBrush : TextBrush;

    public string DurationText => Duration.TotalSeconds < 1
        ? $"{(int)Duration.TotalMilliseconds}мс"
        : $"{Duration.TotalSeconds:0.0}с";

    public string SizeText => BytesReceived switch
    {
        0 => "",
        < 1024 => $"{BytesReceived}B",
        _ => $"{BytesReceived / 1024.0:0.0}KB"
    };

    /// <summary>Имя GraphQL-операции из тела запроса (если это GraphQL).</summary>
    public string? OperationName
    {
        get
        {
            if (RequestBody == null || !Url.Contains("graphql")) return null;
            try
            {
                using var doc = JsonDocument.Parse(RequestBody);
                return doc.RootElement.TryGetProperty("operationName", out var op) ? op.GetString() : null;
            }
            catch { return null; }
        }
    }

    /// <summary>Короткое имя запроса: "GraphQL: userTracks" или последний сегмент URL.</summary>
    public string ShortUrl
    {
        get
        {
            if (Url.Contains("graphql")) return OperationName is { } op ? $"GraphQL: {op}" : "GraphQL";
            return Uri.TryCreate(Url, UriKind.Absolute, out var uri)
                ? uri.AbsolutePath.Trim('/').Split('/').LastOrDefault() ?? Url
                : Url;
        }
    }

    /// <summary>Первая строка тела ответа (до 128 символов).</summary>
    public string? Preview
    {
        get
        {
            // Для локальной ошибки в строке списка показываем её первую строку — иначе
            // у записи не видно ничего, кроме имени операции.
            var source = string.IsNullOrEmpty(ResponseBody) ? Error : ResponseBody;
            if (string.IsNullOrEmpty(source)) return null;
            var clean = source.Replace('\n', ' ').Replace('\r', ' ').Trim();
            return clean.Length > 128 ? clean[..128] + "…" : clean;
        }
    }

    public static LogEntry FromNetwork(NetworkLogEntry e, string? secret) => new()
    {
        Timestamp = e.Timestamp,
        Method = e.Method,
        Url = e.Url,
        StatusCode = e.StatusCode,
        Duration = e.Duration,
        Error = Mask(e.Error, secret),
        BytesSent = e.BytesSent,
        BytesReceived = e.BytesReceived,
        RequestBody = Mask(e.RequestBody, secret),
        ResponseBody = Mask(e.ResponseBody, secret)
    };

    public static LogEntry Local(string operation, string error) => new()
    {
        Timestamp = DateTimeOffset.Now,
        Method = "LOCAL",
        Url = operation,
        Error = error
    };

    /// <summary>Обращение к Last.fm — отдельный канал журнала, как LogStore.appendLastFM в оригинале.</summary>
    public static LogEntry LastFm(string method, TimeSpan duration, string? error, string? detail) => new()
    {
        Timestamp = DateTimeOffset.Now,
        Method = "LAST.FM",
        Url = detail == null ? method : $"{method} — {detail}",
        StatusCode = error == null ? 200 : null,
        Duration = duration,
        Error = error
    };

    private static string? Mask(string? text, string? secret) =>
        text != null && secret is { Length: > 0 } ? text.Replace(secret, "***") : text;
}
