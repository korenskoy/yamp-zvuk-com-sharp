using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using ZvukPlayer.Services;

namespace ZvukPlayer.Controls;

/// <summary>
/// Обложка в полный размер по клику на шапке релиза, плейлиста или артиста — так же,
/// как в оригинале, где тап по обложке открывает лист с большой картинкой.
/// Плеер-бар для этого использует свой CoverSheetControl, привязанный к текущему треку.
/// </summary>
public static class CoverPreview
{
    private const int Size = 600;

    public static async Task ShowAsync(XamlRoot? xamlRoot, string? coverUrl, string title)
    {
        if (xamlRoot == null || string.IsNullOrEmpty(coverUrl)) return;

        var cover = new Rectangle { Width = Size, Height = Size, RadiusX = 12, RadiusY = 12 };
        var brush = new ImageBrush { Stretch = Stretch.UniformToFill };
        CachedImage.SetSource(brush, coverUrl);
        cover.Fill = brush;

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = title,
            Content = cover,
            CloseButtonText = "Закрыть"
        };
        // Тап по картинке закрывает, как в оригинале; кнопка нужна для клавиатуры.
        cover.Tapped += (_, e) => { e.Handled = true; dialog.Hide(); };
        await dialog.ShowAsync();
    }
}
