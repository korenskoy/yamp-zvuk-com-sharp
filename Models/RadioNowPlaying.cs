using System.Globalization;
using System.Text.Json;

namespace ZvukPlayer.Models;

/// <summary>
/// Данные «сейчас в эфире», которые отдаёт RadioStation.MetaDataUrl.
///
/// Формат у каждого провайдера свой: emgsound и meta.fmgid.com присылают
/// uniqueid/artist/title/cover, volna.top — те же смыслы под другими ключами плюс
/// расписание, детские потоки Zvuk добавляют runtime. Один и тот же адрес может
/// ответить и полным набором, и одним uniqueid, поэтому обязательных полей здесь нет
/// вовсе: отсутствие данных — норма, а не ошибка.
/// </summary>
public sealed record RadioNowPlaying(
    string? Id = null,
    string? Artist = null,
    string? Title = null,
    string? CoverUrl = null,
    string? Album = null,
    int? Runtime = null,
    DateTimeOffset? EndsAt = null)
{
    /// <summary>
    /// Строка для плеера: «исполнитель — название». null означает, что показывать нечего:
    /// станция прислала пустые поля (так выглядит реклама и техпауза) либо один uniqueid.
    /// </summary>
    public string? DisplayLine
    {
        get
        {
            var parts = new[] { Artist, Title }
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => p!.Trim())
                .ToArray();
            return parts.Length == 0 ? null : string.Join(" — ", parts);
        }
    }

    /// <summary>Разбор ответа станции. Ничего не бросает: чужой хост может ответить чем угодно.</summary>
    public static RadioNowPlaying? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            return new RadioNowPlaying(
                Id: Str(root, "uniqueid") ?? Str(root, "id"),
                Artist: Str(root, "artist"),
                Title: Str(root, "title"),
                CoverUrl: Str(root, "cover") ?? Str(root, "cover_url"),
                Album: Str(root, "album"),
                Runtime: Int(root, "runtime"),
                EndsAt: Schedule(Str(root, "stop_now")));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Провайдеры смешивают строки и числа в одних и тех же полях.</summary>
    private static string? Str(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.ToString(),
            _ => null
        };
    }

    private static int? Int(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)) return number;
        return int.TryParse(Str(root, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
    }

    /// <summary>volna.top отдаёт время как «2026-08-12 09:00:57» в московской зоне.</summary>
    private static DateTimeOffset? Schedule(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (!DateTime.TryParseExact(value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var local)) return null;
        try
        {
            var moscow = TimeZoneInfo.FindSystemTimeZoneById("Russian Standard Time");
            return new DateTimeOffset(local, moscow.GetUtcOffset(local));
        }
        catch (TimeZoneNotFoundException)
        {
            // Зона может отсутствовать в системе — тогда считаем время в UTC+3 напрямую.
            return new DateTimeOffset(local, TimeSpan.FromHours(3));
        }
    }
}
