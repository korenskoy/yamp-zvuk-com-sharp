using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using ZvukPlayer.Models;
using ZvukPlayer.Services;
using ZvukPlayer.ViewModels;

namespace ZvukPlayer.Views;

public sealed partial class NewsPage : Page
{
    /// <summary>Насколько близко к концу списка начинать подгрузку следующей страницы.</summary>
    private const double LoadMoreThreshold = 300;

    private readonly NewsService _news;

    public NewsViewModel ViewModel { get; }

    public NewsPage()
    {
        _news = AppServices.Get<NewsService>();
        ViewModel = new NewsViewModel(
            AppServices.Get<ZvukService>(), AppServices.Get<CacheService>(), AppServices.Get<PlayerService>(),
            AppServices.Get<NavigationService>(), AppServices.Get<LogService>());
        InitializeComponent();
        DataContext = ViewModel;
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        // Открытая лента считается прочитанной — бейдж в сайдбаре гаснет, как в оригинале.
        await _news.MarkReadAsync();
        await ViewModel.LoadAsync();
        ShowErrorIfAny();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ViewModel.CancelPlayAll();
    }

    private async void Tabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem?.Tag is not string tag || !Enum.TryParse<NewsTab>(tag, out var tab)) return;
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

    private void PlayAll_Click(object sender, RoutedEventArgs e) => ViewModel.PlayAll();

    private void Row_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: NewsItem item }) ViewModel.Open(item);
    }

    private void ShowErrorIfAny()
    {
        if (ViewModel.Error == null) return;
        ErrorBar.Message = ViewModel.Error;
        ErrorBar.IsOpen = true;
    }
}
