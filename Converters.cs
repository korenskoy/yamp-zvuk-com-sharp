using Microsoft.UI.Xaml;
using Windows.UI;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using ZvukPlayer.Services;

namespace ZvukPlayer;

/// <summary>bool → одна из двух строк. ConverterParameter: "приИстине|приЛжи".
/// Обычно это глифы Segoe Fluent Icons, но в App.xaml он же зарегистрирован как BoolText для подсказок.</summary>
public sealed class BoolGlyphConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var parts = ((string)parameter).Split('|');
        return value is true ? parts[0] : parts[1];
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

/// <summary>bool → акцентная/вторичная кисть (активное состояние кнопок).</summary>
/// <summary>Индикатор скробблинга: фирменный красный Last.fm, пока трек не отправлен — обычный текстовый цвет.</summary>
public sealed class ScrobbleBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush LastFmRed = new(Color.FromArgb(255, 213, 16, 7));

    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is true ? LastFmRed : (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"];

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

/// <summary>Та же пара состояний: заскробблено — в полную силу, ожидание — едва заметно (как в оригинале).</summary>
public sealed class ScrobbleOpacityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) => value is true ? 1.0 : 0.2;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed class BoolBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var key = value is true ? "AccentTextFillColorPrimaryBrush" : "TextFillColorSecondaryBrush";
        return (Brush)Application.Current.Resources[key];
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

/// <summary>
/// bool/int &gt; 0/не-null → Visible. ConverterParameter="invert" инвертирует результат.
/// </summary>
public sealed class BoolVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var flag = value switch
        {
            bool b => b,
            int i => i > 0,
            null => false,
            _ => true
        };
        if (parameter as string == "invert") flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

/// <summary>bool → !bool (для IsEnabled на время busy-операций).</summary>
public sealed class BoolNotConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) => value is not true;

    public object ConvertBack(object value, Type targetType, object parameter, string language) => value is not true;
}

/// <summary>string → Visibility (Visible, если строка непустая).</summary>
public sealed class StringVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is string { Length: > 0 } ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

/// <summary>bool → акцентная/обычная кисть текста (подсветка текущего трека в списках).</summary>
public sealed class BoolAccentBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var key = value is true ? "AccentTextFillColorPrimaryBrush" : "TextFillColorPrimaryBrush";
        return (Brush)Application.Current.Resources[key];
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

/// <summary>
/// Детерминированная обложка-заглушка из идентификатора — порт GeneratedCoverView из
/// yamp-zvuk-com. Один и тот же id всегда даёт один и тот же градиент, поэтому плейлист
/// без обложки выглядит одинаково от запуска к запуску, а не серым прямоугольником.
/// </summary>
public sealed class SeedBrushConverter : IValueConverter
{
    private static readonly Dictionary<string, Brush> Cache = new();
    private const int CacheLimit = 512;

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var seed = value as string ?? "";
        lock (Cache)
        {
            if (Cache.TryGetValue(seed, out var cached)) return cached;
            var brush = Build(seed);
            if (Cache.Count >= CacheLimit) Cache.Clear();
            Cache[seed] = brush;
            return brush;
        }
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();

    private static Brush Build(string seed)
    {
        // FNV-1a: нужен стабильный хеш, а не string.GetHashCode — тот рандомизирован между запусками.
        uint hash = 2166136261;
        foreach (var ch in seed) { hash ^= ch; hash *= 16777619; }
        var hue = hash % 360;
        var shift = 30 + hash / 360 % 60;
        return new LinearGradientBrush(new GradientStopCollection
        {
            new() { Color = FromHsl(hue, 0.45, 0.42), Offset = 0 },
            new() { Color = FromHsl((hue + shift) % 360, 0.45, 0.28), Offset = 1 }
        }, 45);
    }

    private static Color FromHsl(double hue, double saturation, double lightness)
    {
        var c = (1 - Math.Abs(2 * lightness - 1)) * saturation;
        var x = c * (1 - Math.Abs(hue / 60 % 2 - 1));
        var m = lightness - c / 2;
        var (r, g, b) = hue switch
        {
            < 60 => (c, x, 0d),
            < 120 => (x, c, 0d),
            < 180 => (0d, c, x),
            < 240 => (0d, x, c),
            < 300 => (x, 0d, c),
            _ => (c, 0d, x)
        };
        return Color.FromArgb(255, Channel(r + m), Channel(g + m), Channel(b + m));
    }

    private static byte Channel(double value) => (byte)Math.Clamp(Math.Round(value * 255), 0, 255);
}

/// <summary>RepeatMode → глиф кнопки повтора.</summary>
public sealed class RepeatGlyphConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is RepeatMode.One ? "\uE8ED" : "\uE8EE";

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

/// <summary>RepeatMode → кисть (Off — приглушённая, All/One — акцентная).</summary>
public sealed class RepeatBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var key = value is RepeatMode.Off or null ? "TextFillColorSecondaryBrush" : "AccentTextFillColorPrimaryBrush";
        return (Brush)Application.Current.Resources[key];
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
