using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using ZvukPlayer.Models;
using ZvukPlayer.Services;
using ZvukPlayer.ViewModels;

namespace ZvukPlayer.Views;

public sealed partial class LibraryPage : Page
{
    /// <summary>Насколько близко к концу списка начинать подгрузку следующей страницы.</summary>
    private const double LoadMoreThreshold = 300;

    public LibraryViewModel ViewModel { get; }

    public LibraryPage()
    {
        ViewModel = new LibraryViewModel(
            AppServices.Get<ZvukService>(), AppServices.Get<CacheService>(), AppServices.Get<CollectionService>(),
            AppServices.Get<NavigationService>(), AppServices.Get<PlayerService>());
        InitializeComponent();
        DataContext = ViewModel;
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await ViewModel.LoadAsync();
        ShowErrorIfAny();
    }

    private async void Tabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem?.Tag is not string tag || !Enum.TryParse<LibraryTab>(tag, out var tab)) return;
        await ViewModel.SelectTabAsync(tab);
        ShowErrorIfAny();
    }

    /// <summary>Бесконечная прокрутка: страница целиком в одном ScrollViewer, догружаем у нижнего края.</summary>
    private async void PageScroller_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (e.IsIntermediate || !ViewModel.CanLoadMore) return;
        if (PageScroller.VerticalOffset < PageScroller.ScrollableHeight - LoadMoreThreshold) return;
        await ViewModel.LoadMoreAsync();
        ShowErrorIfAny();
    }

    private void ShowErrorIfAny()
    {
        if (ViewModel.Error == null) return;
        ErrorBar.Message = ViewModel.Error;
        ErrorBar.IsOpen = true;
    }

    private async void TrackList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is TrackItem track) await ViewModel.PlayTrack(track);
    }

    private void CardGrid_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is CardItem card) ViewModel.OpenCard(card);
    }
}
