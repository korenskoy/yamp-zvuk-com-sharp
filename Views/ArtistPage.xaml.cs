using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using ZvukPlayer.Controls;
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
            AppServices.Get<ZvukService>(), AppServices.Get<CacheService>(), AppServices.Get<CollectionService>(),
            AppServices.Get<PlayerService>(), AppServices.Get<LogService>());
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

    private async void Cover_Tapped(object sender, TappedRoutedEventArgs e) =>
        await CoverPreview.ShowAsync(XamlRoot, ViewModel.CoverUrl, ViewModel.Title);
}
