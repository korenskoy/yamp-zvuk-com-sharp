using Microsoft.UI.Xaml.Controls;
using ZvukPlayer.Models;
using ZvukPlayer.Services;
using ZvukPlayer.ViewModels;

namespace ZvukPlayer.Views;

public sealed partial class SearchPage : Page
{
    /// <summary>Насколько близко к концу списка начинать подгрузку следующей страницы.</summary>
    private const double LoadMoreThreshold = 300;

    public SearchViewModel ViewModel { get; }

    public SearchPage()
    {
        ViewModel = new SearchViewModel(
            AppServices.Get<ZvukService>(), AppServices.Get<CollectionService>(),
            AppServices.Get<NavigationService>(), AppServices.Get<PlayerService>(), AppServices.Get<LogService>());
        InitializeComponent();
        DataContext = ViewModel;
    }

    private async void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
            await ViewModel.UpdateSuggestionsAsync(sender.Text);
    }

    private async void SearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        await RunSearch(args.QueryText);
    }

    private async void SearchBox_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        await RunSearch(args.SelectedItem?.ToString() ?? sender.Text);
    }

    private async Task RunSearch(string query)
    {
        await ViewModel.SearchAsync(query);
        ShowErrorIfAny();
    }

    private async void Tabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem?.Tag is not string tag || !Enum.TryParse<SearchTab>(tag, out var tab)) return;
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

    private async void TopTrackList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is TrackItem track) await ViewModel.PlayTopTrack(track);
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
