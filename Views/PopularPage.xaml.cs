using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using ZvukPlayer.Controls;
using ZvukPlayer.Models;
using ZvukPlayer.Services;
using ZvukPlayer.ViewModels;

namespace ZvukPlayer.Views;

public sealed partial class PopularPage : Page
{
    public PopularViewModel ViewModel { get; }

    public PopularPage()
    {
        InitializeComponent();
        ViewModel = new PopularViewModel(
            AppServices.Get<CacheService>(), AppServices.Get<NavigationService>(), AppServices.Get<PlayerService>());
        DataContext = ViewModel;
        SectionsList.ItemTemplateSelector = new SectionTemplateSelector
        {
            CardTemplate = (DataTemplate)Resources["CardSectionTemplate"],
            TrackListTemplate = (DataTemplate)Resources["TrackListSectionTemplate"]
        };
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await ViewModel.LoadAsync();
        if (ViewModel.Error != null)
        {
            ErrorBar.Message = ViewModel.Error;
            ErrorBar.IsOpen = true;
        }
    }

    private void TrackSectionHeader_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TrackListSection section })
            ViewModel.OpenSection(section);
    }

    private async void TrackList_TrackClicked(object sender, int index)
    {
        if (sender is TrackListControl { DataContext: TrackListSection section })
            await ViewModel.PlayAt(section, index);
    }

    private sealed class SectionTemplateSelector : DataTemplateSelector
    {
        public required DataTemplate CardTemplate { get; init; }
        public required DataTemplate TrackListTemplate { get; init; }

        protected override DataTemplate SelectTemplateCore(object item, DependencyObject container) =>
            item is TrackListSection ? TrackListTemplate : CardTemplate;
    }
}
