using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace ZvukPlayer.Controls;

/// <summary>Карточка обложки текущего трека (порт CoverSheetView из yamp-zvuk-com).</summary>
public sealed partial class CoverSheetControl : UserControl
{
    /// <summary>Тап по артисту — закрыть sheet и перейти на артиста (id в аргументе).</summary>
    public event EventHandler<string>? ArtistClicked;

    public CoverSheetControl()
    {
        InitializeComponent();
    }

    private void Root_Tapped(object sender, TappedRoutedEventArgs e)
    {
        // Только поглощаем: Tapped в WinUI 3 всплывает даже от Button, иначе клик по любой
        // кнопке долетал бы до оверлея и закрывал sheet. Закрытие — по затемнению снаружи и Esc.
        e.Handled = true;
    }

    private void Artist_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id } && !string.IsNullOrEmpty(id))
            ArtistClicked?.Invoke(this, id);
    }
}
