using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using ZvukApiSharp.Models;
using ZvukPlayer.Models;
using ZvukPlayer.Services;
using ZvukPlayer.Views;

namespace ZvukPlayer.ViewModels;

/// <summary>«Главная»: рекомендации (dynamic block) + подборки редакции. Порт YAMP HomeViewModel.</summary>
public partial class HomeViewModel : ObservableObject
{
    private readonly CacheService _cache;
    private readonly NavigationService _navigation;
    private readonly LogService _log;
    private CancellationTokenSource? _backgroundCts;

    public HomeViewModel(CacheService cache, NavigationService navigation, LogService log)
    {
        _cache = cache;
        _navigation = navigation;
        _log = log;
    }

    public ObservableCollection<CardSection> Sections { get; } = new();

    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial bool IsBackgroundLoading { get; private set; }
    [ObservableProperty] public partial string? Error { get; private set; }

    public async Task LoadAsync()
    {
        if (IsLoading || Sections.Count > 0) return;
        IsLoading = true;
        Error = null;
        try
        {
            var block = await _cache.GetRecommendationsAsync();
            var recommendations = DedupedItems(block.Pages.SelectMany(p => p.Items));

            Sections.Clear();
            if (recommendations.Count > 0)
                Sections.Add(new CardSection { Title = "Рекомендации", Items = recommendations });

            var editorialIds = await _cache.GetEditorialPlaylistIdsAsync();
            if (editorialIds.Count > 0)
            {
                var playlists = await _cache.GetSimplePlaylistsAsync(editorialIds);
                if (playlists.Count > 0)
                    Sections.Add(new CardSection { Title = "Подборки редакции", Items = playlists.Select(CardItem.FromPlaylist).ToArray() });
            }

            if (block.Pages.Count < block.TotalPages)
                StartBackgroundLoad();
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

    private void StartBackgroundLoad()
    {
        _backgroundCts?.Cancel();
        var cts = _backgroundCts = new CancellationTokenSource();
        // Без Task.Run — продолжения должны остаться на UI-потоке (ObservableCollection).
        _ = BackgroundLoadAsync(cts);
    }

    private async Task BackgroundLoadAsync(CancellationTokenSource cts)
    {
        IsBackgroundLoading = true;
        try
        {
            var full = await _cache.LoadAllRecommendationsAsync(cts.Token);
            if (cts.IsCancellationRequested) return;
            var recommendations = DedupedItems(full.Pages.SelectMany(p => p.Items));
            if (recommendations.Count > 0 && Sections.Count > 0)
                Sections[0] = new CardSection { Title = "Рекомендации", Items = recommendations };
        }
        catch (OperationCanceledException) { }
        // Фон-загрузка не критична для экрана, но молча терять ошибку API нельзя.
        catch (Exception ex) { _log.LogLocal("loadAllRecommendations", ex.ToString()); }
        finally
        {
            IsBackgroundLoading = false;
        }
    }

    /// <summary>Дедупликация по type:id; unknown отбрасываются, элементы с пустым id не схлопываются (как в Swift).</summary>
    private static IReadOnlyList<CardItem> DedupedItems(IEnumerable<JsonElement> items)
    {
        var seen = new HashSet<string>();
        var result = new List<CardItem>();
        foreach (var item in items)
        {
            var card = ParseItem(item);
            if (card == null) continue;
            if (card.Id.Length == 0 || seen.Add($"{card.Kind}:{card.Id}"))
                result.Add(card);
        }
        return result;
    }

    private static CardItem? ParseItem(JsonElement item)
    {
        var typename = item.TryGetProperty("__typename", out var t) ? t.GetString() : null;
        switch (typename)
        {
            case "Artist":
                var artist = item.Deserialize<RecommendationArtist>(JsonDefaults.Options);
                return artist == null ? null : new CardItem
                {
                    Id = artist.Id, Kind = CardKind.Artist, Title = artist.Title,
                    CoverUrl = artist.Image?.GetUrl(300, 300)
                };
            case "Release":
                var release = item.Deserialize<RecommendationRelease>(JsonDefaults.Options);
                return release == null ? null : new CardItem
                {
                    Id = release.Id, Kind = CardKind.Release, Title = release.Title,
                    Subtitle = string.Join(", ", release.Artists.Select(a => a.Title)),
                    CoverUrl = release.Image?.GetUrl(300, 300)
                };
            case "Playlist":
                var playlist = item.Deserialize<RecommendationPlaylist>(JsonDefaults.Options);
                // У RecommendationPlaylist нет своей обложки — берём обложку релиза первого трека.
                return playlist == null ? null : new CardItem
                {
                    Id = playlist.Id, Kind = CardKind.Playlist, Title = playlist.Title,
                    CoverUrl = playlist.Tracks.FirstOrDefault()?.Release?.Image?.GetUrl(300, 300)
                };
            default:
                return null;
        }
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
