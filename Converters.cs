using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using ZvukPlayer.Services;

namespace ZvukPlayer;

/// <summary>bool → глиф Segoe Fluent Icons. ConverterParameter: "trueGlyph|falseGlyph".</summary>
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
