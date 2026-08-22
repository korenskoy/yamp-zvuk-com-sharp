using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using ZvukApiSharp.Models;
using ZvukPlayer.Models;
using ZvukPlayer.Services;
using ZvukPlayer.Views;

namespace ZvukPlayer.ViewModels;

public partial class PopularViewModel : ObservableObject
{
    private readonly CacheService _cache;
    private readonly NavigationService _navigation;
    private readonly PlayerService _player;

    public PopularViewModel(CacheService cache, NavigationService navigation, PlayerService player)
    {
        _cache = cache;
        _navigation = navigation;
        _player = player;
    }

    /// <summary>Секции грида, которые не нужно отображать (как ignoredGridSections в оригинале).</summary>
    private static readonly HashSet<string> IgnoredGridSections = new(StringComparer.Ordinal)
    {
        "top_100_artists_new_web"
    };

    /// <summary>Секции вперемешку: CardSection (карточки) и TrackListSection (треки, grid type "content").</summary>
    public ObservableCollection<object> Sections { get; } = new();

    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial string? Error { get; private set; }

    public async Task LoadAsync(bool force = false)
    {
        if (IsLoading || (Sections.Count > 0 && !force)) return;
        IsLoading = true;
        Error = null;
        try
        {
            var grid = await _cache.GetGridAsync(GridName.PopularMusic);
            Sections.Clear();
            // Фильтр ровно как в оригинале: берём все включённые секции, а требования к
            // заголовку и к содержимому предъявляем уже внутри веток. Раньше здесь стояло
            // ещё и `Header != null` — из-за него трековая секция без заголовка (а сервер
            // отдаёт её именно такой) отваливалась целиком.
            foreach (var section in grid.Sections.Where(s => s.Enabled))
            {
                // В оригинале обрабатываются только listing (карточки) и content (треки),
                // остальные типы пропускаются; часть списков скрыта по имени (ignoredGridSections).
                switch (section.Type)
                {
                    case "content":
                        var tracksSection = await LoadTrackListSectionAsync(section);
                        if (tracksSection != null) Sections.Add(tracksSection);
                        break;
                    case "listing" when !IgnoredGridSections.Contains(section.Content?.List ?? ""):
                        // Секция карточек без заголовка не показывается — как в оригинале.
                        if (section.Header?.Title is not { Length: > 0 } title) break;
                        var items = await LoadSectionItemsAsync(section);
                        if (items.Count > 0) Sections.Add(new CardSection { Title = title, Items = items });
                        break;
                }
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
            cards.AddRange((await _cache.GetReleasesAsync(section.ReleaseIds))
                .Select(CardItem.FromRelease));
        if (section.PlaylistIds.Count > 0)
            cards.AddRange((await _cache.GetSimplePlaylistsAsync(section.PlaylistIds))
                .Select(CardItem.FromPlaylist));
        if (section.ArtistIds.Count > 0)
            cards.AddRange((await _cache.GetArtistsAsync(section.ArtistIds))
                .Select(CardItem.FromArtist));
        return cards;
    }

    /// <summary>Content-секция: первый плейлист грузится целиком — в оригинале очередь строится из всех его треков.</summary>
    private async Task<TrackListSection?> LoadTrackListSectionAsync(GridSection section)
    {
        if (section.PlaylistIds.Count == 0) return null;
        var playlistId = section.PlaylistIds[0];
        var playlist = await _cache.GetPlaylistAsync(playlistId);
        if (playlist == null || playlist.Tracks.Count == 0) return null;
        return new TrackListSection
        {
            // Без своего заголовка секция берёт название плейлиста — как в оригинале.
            Title = section.Header?.Title is { Length: > 0 } title ? title : playlist.Title,
            PlaylistId = playlistId,
            Tracks = TrackItem.FromSimple(playlist.Tracks)
        };
    }

    public Task PlayAt(TrackListSection section, int index) => _player.PlayQueue(section.Tracks, index);

    public void OpenSection(TrackListSection section) => _navigation.Navigate<PlaylistPage>(section.PlaylistId);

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
