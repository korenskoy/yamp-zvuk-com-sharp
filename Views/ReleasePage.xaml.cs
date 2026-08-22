using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using ZvukPlayer.Controls;
using ZvukPlayer.Models;
using ZvukPlayer.Services;
using ZvukPlayer.ViewModels;

namespace ZvukPlayer.Views;

public sealed partial class ReleasePage : Page
{
    public ReleaseViewModel ViewModel { get; }

    public ReleasePage()
    {
        InitializeComponent();
        ViewModel = new ReleaseViewModel(
            AppServices.Get<CacheService>(), AppServices.Get<CollectionService>(),
            AppServices.Get<NavigationService>(), AppServices.Get<PlayerService>());
        DataContext = ViewModel;
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is string id)
        {
            await ViewModel.LoadAsync(id);
            if (ViewModel.Error != null)
            {
                ErrorBar.Message = ViewModel.Error;
                ErrorBar.IsOpen = true;
            }
        }
    }

    private async void TrackList_TrackClicked(object sender, int index) => await ViewModel.PlayAt(index);

    private void CardList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is CardItem card) ViewModel.OpenCard(card);
    }

    private async void Cover_Tapped(object sender, TappedRoutedEventArgs e) =>
        await CoverPreview.ShowAsync(XamlRoot, ViewModel.CoverUrl, ViewModel.Title);
}
