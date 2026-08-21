using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using ZvukPlayer.Models;
using ZvukPlayer.Services;
using ZvukPlayer.ViewModels;

namespace ZvukPlayer.Views;

public sealed partial class PlaylistPage : Page
{
    public PlaylistViewModel ViewModel { get; }

    public PlaylistPage()
    {
        InitializeComponent();
        ViewModel = new PlaylistViewModel(AppServices.Get<CacheService>(), AppServices.Get<CollectionService>(), AppServices.Get<PlayerService>());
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

    private async void TrackList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is TrackItem track) await ViewModel.PlayTrack(track);
    }
}
