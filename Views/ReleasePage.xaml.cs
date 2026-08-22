using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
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
        ViewModel.ArtistsChanged += (_, _) => BuildArtistsLine();
    }

    /// <summary>Сколько исполнителей показываем сразу — как maxInlineArtists в оригинале.</summary>
    private const int InlineArtists = 8;

    private bool _allArtists;

    /// <summary>
    /// Строка исполнителей ссылками — порт artistsRow. Собирается кодом, а не разметкой:
    /// ссылки внутри текста в WinUI живут только в RichTextBlock, зато он переносит их
    /// по строкам, чего не сделала бы горизонтальная панель кнопок на сборнике из сорока имён.
    /// </summary>
    private void BuildArtistsLine()
    {
        ArtistsLine.Blocks.Clear();
        var artists = ViewModel.Artists;
        if (artists.Count == 0) return;

        var visible = _allArtists ? artists.Count : Math.Min(artists.Count, InlineArtists);
        var paragraph = new Paragraph();
        for (var i = 0; i < visible; i++)
        {
            if (i > 0) paragraph.Inlines.Add(new Run { Text = ", " });
            var artist = artists[i];
            var link = new Hyperlink { UnderlineStyle = UnderlineStyle.None };
            link.Inlines.Add(new Run { Text = artist.Title });
            link.Click += (_, _) => ViewModel.OpenArtist(artist.Id);
            paragraph.Inlines.Add(link);
        }

        var remaining = artists.Count - visible;
        if (remaining > 0)
        {
            // «и ещё N» разворачивает список на месте; в оригинале здесь открывается лист с сеткой.
            var more = new Hyperlink { UnderlineStyle = UnderlineStyle.None };
            more.Inlines.Add(new Run { Text = $"  и ещё {remaining}" });
            more.Click += (_, _) => { _allArtists = true; BuildArtistsLine(); };
            paragraph.Inlines.Add(more);
        }
        ArtistsLine.Blocks.Add(paragraph);
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is string id)
        {
            _allArtists = false;
            await ViewModel.LoadAsync(id);
            // Возврат на уже загруженный релиз не поднимает событие — строку строим сами.
            BuildArtistsLine();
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
