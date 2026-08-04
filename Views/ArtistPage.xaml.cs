using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using ZvukPlayer.Models;
using ZvukPlayer.Services;
using ZvukPlayer.ViewModels;

namespace ZvukPlayer.Views;

public sealed partial class ArtistPage : Page
{
    public ArtistViewModel ViewModel { get; }

    public ArtistPage()
    {
        InitializeComponent();
        ViewModel = new ArtistViewModel(
            AppServices.Get<ZvukService>(), AppServices.Get<CacheService>(),
            AppServices.Get<NavigationService>(), AppServices.Get<PlayerService>());
        DataContext = ViewModel;
        PopularTracksList.TrackClicked += async (_, index) => await ViewModel.PlayAt(index);
        PopularTracksList.LikeClicked += async (_, track) => await ViewModel.ToggleTrackLike(track);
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

    private void CardList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is CardItem card) ViewModel.OpenCard(card);
    }
}
