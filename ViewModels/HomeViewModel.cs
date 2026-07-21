using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using ZvukApiSharp.Models;
using ZvukPlayer.Models;
using ZvukPlayer.Services;
using ZvukPlayer.Views;

namespace ZvukPlayer.ViewModels;

public partial class HomeViewModel : ObservableObject
{
    private readonly ZvukService _zvuk;
    private readonly NavigationService _navigation;

    public HomeViewModel(ZvukService zvuk, NavigationService navigation)
    {
        _zvuk = zvuk;
        _navigation = navigation;
    }

    public ObservableCollection<CardSection> Sections { get; } = new();

    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial string? Error { get; private set; }

    public async Task LoadAsync(bool force = false)
    {
        if (IsLoading || (Sections.Count > 0 && !force)) return;
        IsLoading = true;
        Error = null;
        try
        {
            var grid = await _zvuk.Client.GetGridAsync(GridName.PopularMusic);
            Sections.Clear();
            foreach (var section in grid.Sections.Where(s => s.Enabled && s.Header != null && s.Data.Count > 0))
            {
                var items = await LoadSectionItemsAsync(section);
                if (items.Count > 0)
                    Sections.Add(new CardSection { Title = section.Header!.Title, Items = items });
            }
        }
        catch (Exception ex)
        {
            Error = ZvukService.FriendlyError(ex);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task<IReadOnlyList<CardItem>> LoadSectionItemsAsync(GridSection section)
    {
        var cards = new List<CardItem>();
        if (section.ReleaseIds.Count > 0)
            cards.AddRange((await _zvuk.Client.GetReleasesAsync(section.ReleaseIds, relatedLimit: 0))
                .Select(CardItem.FromRelease));
        if (section.PlaylistIds.Count > 0)
            cards.AddRange((await _zvuk.Client.GetPlaylistsAsync(section.PlaylistIds))
                .Select(CardItem.FromPlaylist));
        if (section.ArtistIds.Count > 0)
            cards.AddRange((await _zvuk.Client.GetArtistsAsync(section.ArtistIds))
                .Select(CardItem.FromArtist));
        return cards;
    }

    public void OpenCard(CardItem card)
    {
        switch (card.Kind)
        {
            case CardKind.Release: _navigation.Navigate<ReleasePage>(card.Id); break;
            case CardKind.Artist: _navigation.Navigate<ArtistPage>(card.Id); break;
            case CardKind.Playlist: _navigation.Navigate<PlaylistPage>(card.Id); break;
        }
    }
}
