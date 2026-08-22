using System.Text;
using System.Text.RegularExpressions;

namespace ZvukPlayer.Services;

/// <summary>
/// Превращает не-JSON ответы Last.fm в понятное исключение. Тело разбирает сам пакет, и на
/// XML-отказе он бросает JsonException с бесполезным «'&lt;' is an invalid start of a value».
/// Между тем Last.fm умеет отвечать своим XML-конвертом с кодом ошибки в обход format=json —
/// так выглядит отказ на входе, до разбора параметров: код 11 «Access Denied» прилетает,
/// например, с IP, которые сервис у себя блокирует (частый случай для VPN-выходов).
///
/// Исключение перехватывают вызывающие методы LastFmService: они пишут одну внятную строку
/// в журнал, а прослушивание остаётся в очереди и уходит при следующей возможности.
/// </summary>
internal sealed partial class LastFmErrorHandler : DelegatingHandler
{
    private const int SnippetLength = 200;

    public LastFmErrorHandler(HttpMessageHandler inner) : base(inner)
    {
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var response = await base.SendAsync(request, ct).ConfigureAwait(false);
        if (response.Content.Headers.ContentType?.MediaType is "application/json" or "text/json") return response;

        var body = Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false))
            .ReplaceLineEndings(" ").Trim();
        var status = (int)response.StatusCode;

        if (LastFmError().Match(body) is { Success: true } error)
            throw new HttpRequestException(
                $"Last.fm отказал: код {error.Groups[1].Value} — {error.Groups[2].Value} (HTTP {status})");

        var type = response.Content.Headers.ContentType?.MediaType ?? "тип не указан";
        var snippet = body.Length > SnippetLength ? body[..SnippetLength] + "…" : body;
        throw new HttpRequestException($"Last.fm ответил не JSON: HTTP {status}, {type} — {snippet}");
    }

    /// <summary>Конверт ошибки Last.fm: &lt;error code="11"&gt;Access Denied&lt;/error&gt;.</summary>
    [GeneratedRegex("""<error code="(\d+)"[^>]*>(.*?)</error>""", RegexOptions.Singleline)]
    private static partial Regex LastFmError();
}
