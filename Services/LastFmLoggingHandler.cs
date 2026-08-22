using System.Text.RegularExpressions;

namespace ZvukPlayer.Services;

/// <summary>
/// Пишет в журнал ответы Last.fm, которые не являются JSON. Разбирает тело сам пакет, и на
/// HTML-заглушке (502 от их CDN, страница провайдера, перехват прокси) он бросает JsonException
/// с бесполезным «'&lt;' is an invalid start of a value» — по такому сообщению не понять,
/// что вообще прилетело. Тела успешных JSON-ответов не логируются: в auth.getSession лежит
/// ключ сессии, а это такой же секрет, как токен Zvuk.
/// </summary>
internal sealed class LastFmLoggingHandler : DelegatingHandler
{
    private const int SnippetLength = 200;

    private readonly LogService _log;

    public LastFmLoggingHandler(LogService log, HttpMessageHandler inner) : base(inner)
    {
        _log = log;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var started = DateTimeOffset.UtcNow;
        var response = await base.SendAsync(request, ct).ConfigureAwait(false);

        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (mediaType is "application/json" or "text/json") return response;

        // Тело вычитано целиком, поэтому подкладываем его обратно — читать поток дальше будет пакет.
        var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        var buffered = new ByteArrayContent(bytes);
        foreach (var header in response.Content.Headers) buffered.Headers.TryAddWithoutValidation(header.Key, header.Value);
        response.Content = buffered;

        var body = System.Text.Encoding.UTF8.GetString(bytes).ReplaceLineEndings(" ").Trim();
        _log.LogLastFm(MethodOf(request), DateTimeOffset.UtcNow - started,
            $"HTTP {(int)response.StatusCode}, тип ответа {mediaType ?? "не указан"} — это не JSON",
            body.Length > SnippetLength ? body[..SnippetLength] + "…" : body);
        return response;
    }

    /// <summary>Имя метода Last.fm — из тела формы (POST) или из строки запроса (GET).</summary>
    private static string MethodOf(HttpRequestMessage request)
    {
        var source = request.RequestUri?.Query ?? "";
        // Проверяем тип содержимого, а не класс: пакет может слать форму и обычным StringContent.
        if (request.Content is { } content && content.Headers.ContentType?.MediaType == "application/x-www-form-urlencoded")
        {
            try { source = content.ReadAsStringAsync().GetAwaiter().GetResult(); }
            catch { /* тело уже недоступно — обойдёмся строкой запроса */ }
        }
        var match = Regex.Match(source, @"(?:^|[?&])method=([^&]+)");
        return match.Success ? Uri.UnescapeDataString(match.Groups[1].Value) : "запрос";
    }
}
