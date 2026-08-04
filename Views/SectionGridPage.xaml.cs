using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using ZvukPlayer.Models;
using ZvukPlayer.Services;

namespace ZvukPlayer.Views;

/// <summary>Развёрнутая секция карточек: весь список гридом (аналог GridSheet из оригинала).</summary>
public sealed partial class SectionGridPage : Page
{
    public SectionGridPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is CardSection section) DataContext = section;
    }

    private void CardGrid_ItemClick(object sender, ItemClickEventArgs e)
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
}
