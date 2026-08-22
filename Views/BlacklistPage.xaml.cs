using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using ZvukPlayer.Models;
using ZvukPlayer.Services;
using ZvukPlayer.ViewModels;

namespace ZvukPlayer.Views;

public sealed partial class BlacklistPage : Page
{
    public BlacklistViewModel ViewModel { get; }

    public BlacklistPage()
    {
        ViewModel = new BlacklistViewModel(
            AppServices.Get<ZvukService>(), AppServices.Get<CacheService>(),
            AppServices.Get<NavigationService>(), AppServices.Get<LogService>());
        InitializeComponent();
        DataContext = ViewModel;
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await ViewModel.LoadAsync();
        ShowErrorIfAny();
    }

    private void Artist_Tapped(object sender, TappedRoutedEventArgs e)
    {
        // Tapped всплывает и от кнопки (см. AGENTS.md, грабля 12) — крестик не должен открывать артиста.
        for (var d = e.OriginalSource as DependencyObject; d != null && !ReferenceEquals(d, sender); d = VisualTreeHelper.GetParent(d))
            if (d is Button) return;

        if (sender is FrameworkElement { DataContext: CardItem artist }) ViewModel.OpenArtist(artist);
    }

    private async void UnhideArtist_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: CardItem artist }) return;
        await ViewModel.UnhideArtistAsync(artist);
        ShowErrorIfAny();
    }

    private async void TrackList_RemoveClicked(object sender, TrackItem track)
    {
        await ViewModel.UnhideTrackAsync(track);
        ShowErrorIfAny();
    }

    private void ShowErrorIfAny()
    {
        if (ViewModel.Error == null) return;
        ErrorBar.Message = ViewModel.Error;
        ErrorBar.IsOpen = true;
    }
}
