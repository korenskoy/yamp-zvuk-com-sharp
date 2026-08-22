using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using ZvukPlayer.Models;
using ZvukPlayer.Services;

namespace ZvukPlayer.Controls;

/// <summary>
/// Карточка с воспроизведением по наведению — порт ReleaseThumbnailView, PlayableCoverView и
/// соседей из yamp-zvuk-com. Играет сама через PlayerService, как TrackListControl сам следит
/// за текущим треком: хостящим спискам об этом знать не нужно.
/// </summary>
public sealed partial class CardControl : UserControl
{
    /// <summary>Та же длительность, что задана правилом оригинала для оверлея.</summary>
    private static readonly TimeSpan FadeDuration = TimeSpan.FromMilliseconds(200);

    private readonly PlayerService _player;

    public CardControl()
    {
        _player = AppServices.Get<PlayerService>();
        InitializeComponent();
    }

    private CardItem? Card => DataContext as CardItem;

    /// <summary>У артиста нет трек-листа, поэтому и кнопки — как в оригинале.</summary>
    private bool CanPlay => Card is { Kind: CardKind.Release or CardKind.Playlist };

    private void Card_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (!CanPlay) return;
        HoverOverlay.Visibility = Visibility.Visible;
        Fade(1);
    }

    private void Card_PointerExited(object sender, PointerRoutedEventArgs e) => Fade(0);

    private void Fade(double to)
    {
        var animation = new DoubleAnimation
        {
            To = to,
            Duration = FadeDuration,
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut },
            EnableDependentAnimation = true
        };
        var storyboard = new Storyboard();
        Storyboard.SetTarget(animation, HoverOverlay);
        Storyboard.SetTargetProperty(animation, "Opacity");
        storyboard.Children.Add(animation);
        if (to == 0) storyboard.Completed += (_, _) => HoverOverlay.Visibility = Visibility.Collapsed;
        storyboard.Begin();
    }

    // Список поднимает ItemClick по нажатию указателя, а Button его не гасит (см. AGENTS.md,
    // грабля 12) — поэтому нажатие на кнопке останавливаем сами, иначе карточка ещё и откроется.
    private void Play_PointerPressed(object sender, PointerRoutedEventArgs e) => e.Handled = true;

    private async void Play_Click(object sender, RoutedEventArgs e)
    {
        if (Card is not { } card || !CanPlay) return;
        await _player.PlayCardAsync(card.Kind, card.Id);
    }
}
