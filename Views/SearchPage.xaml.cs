using Microsoft.UI.Xaml.Controls;
using ZvukPlayer.Models;
using ZvukPlayer.Services;
using ZvukPlayer.ViewModels;

namespace ZvukPlayer.Views;

public sealed partial class SearchPage : Page
{
    public SearchViewModel ViewModel { get; }

    public SearchPage()
    {
        InitializeComponent();
        ViewModel = new SearchViewModel(
            AppServices.Get<ZvukService>(), AppServices.Get<NavigationService>(), AppServices.Get<PlayerService>());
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
        if (ViewModel.Error != null)
        {
            ErrorBar.Message = ViewModel.Error;
            ErrorBar.IsOpen = true;
        }
    }

    private async void TrackList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is TrackItem track) await ViewModel.PlayTrack(track);
    }

    private void CardList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is CardItem card) ViewModel.OpenCard(card);
    }
}
