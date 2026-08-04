using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using ZvukPlayer.Services;

namespace ZvukPlayer;

/// <summary>Attached property для ImageBrush: грузит обложку через ImageCacheService
/// (дисковый кэш, TTL 30 дней) вместо прямого скачивания по URL.
/// Использование: &lt;ImageBrush local:CachedImage.Source="{Binding CoverUrl}" .../&gt;</summary>
public static class CachedImage
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.RegisterAttached(
        "Source", typeof(string), typeof(CachedImage), new PropertyMetadata(null, OnSourceChanged));

    public static string? GetSource(ImageBrush brush) => (string?)brush.GetValue(SourceProperty);

    public static void SetSource(ImageBrush brush, string? value) => brush.SetValue(SourceProperty, value);

    private static async void OnSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ImageBrush brush) return;
        var url = e.NewValue as string;
        if (string.IsNullOrEmpty(url))
        {
            brush.ImageSource = null;
            return;
        }
        var image = await ImageCacheService.Shared.GetImageAsync(url);
        // URL мог смениться, пока грузили (виртуализация списков) — не затираем чужую картинку.
        if (GetSource(brush) == url)
            brush.ImageSource = image;
    }
}
