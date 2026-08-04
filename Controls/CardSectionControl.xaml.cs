using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ZvukPlayer.Models;
using ZvukPlayer.Services;
using ZvukPlayer.Views;

namespace ZvukPlayer.Controls;

/// <summary>Секция карточек: заголовок, кнопка «Показать все» и один ряд без горизонтального скролла.</summary>
public sealed partial class CardSectionControl : UserControl
{
    public CardSectionControl()
    {
        InitializeComponent();
    }

    private void Card_Click(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not CardItem card) return;
        var navigation = AppServices.Get<NavigationService>();
        switch (card.Kind)
        {
            case CardKind.Release: navigation.Navigate<ReleasePage>(card.Id); break;
            case CardKind.Artist: navigation.Navigate<ArtistPage>(card.Id); break;
            case CardKind.Playlist: navigation.Navigate<PlaylistPage>(card.Id); break;
        }
    }

    private void Expand_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is CardSection section)
            AppServices.Get<NavigationService>().Navigate<SectionGridPage>(section);
    }
}
