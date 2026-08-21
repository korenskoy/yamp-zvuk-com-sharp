using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using ZvukPlayer.Models;
using ZvukPlayer.Services;
using ZvukPlayer.Views;

namespace ZvukPlayer.ViewModels;

public partial class SearchViewModel : ObservableObject
{
    private readonly ZvukService _zvuk;
    private readonly NavigationService _navigation;
    private readonly PlayerService _player;
    private readonly LogService _log;
    private CancellationTokenSource? _suggestCts;

    public SearchViewModel(ZvukService zvuk, NavigationService navigation, PlayerService player, LogService log)
    {
        _zvuk = zvuk;
        _navigation = navigation;
        _player = player;
        _log = log;
    }

    public ObservableCollection<string> Suggestions { get; } = new();
    public ObservableCollection<TrackItem> Tracks { get; } = new();
    public ObservableCollection<CardSection> Sections { get; } = new();

    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial bool HasResults { get; private set; }
    [ObservableProperty] public partial string? Error { get; private set; }

    /// <summary>Подсказки при вводе, с debounce.</summary>
    public async Task UpdateSuggestionsAsync(string query)
    {
        _suggestCts?.Cancel();
        if (string.IsNullOrWhiteSpace(query))
        {
            Suggestions.Clear();
            return;
        }
        var cts = _suggestCts = new CancellationTokenSource();
        try
        {
            await Task.Delay(400, cts.Token);
            // searchAutocomplete отдаёт готовые строки-запросы одним полем. Раньше здесь на каждое
            // нажатие уходил quickSearch — треки, артисты, релизы и плейлисты с обложками, — из
            // которого брались только заголовки.
            var hints = await _zvuk.Client.GetSearchAutocompleteAsync(query, 8, cts.Token);
            if (cts.IsCancellationRequested) return;
            if (hints.Count == 0) hints = await QuickSearchTitlesAsync(query, cts.Token);
            if (cts.IsCancellationRequested) return;
            Suggestions.Clear();
            foreach (var s in hints.Take(8)) Suggestions.Add(s);
        }
        catch (OperationCanceledException) { }
        // Подсказки не критичны для экрана, но молча терять ошибку API нельзя.
        catch (Exception ex) { _log.LogLocal("searchAutocomplete", ex.ToString()); }
    }

    /// <summary>Запасной вариант, если автодополнение ничего не вернуло: заголовки быстрого поиска.</summary>
    private async Task<IReadOnlyList<string>> QuickSearchTitlesAsync(string query, CancellationToken ct)
    {
        var quick = await _zvuk.Client.QuickSearchAsync(query, 5, ct: ct);
        return quick.Tracks.Select(t => t.Title)
            .Concat(quick.Artists.Select(a => a.Title))
            .Concat(quick.Releases.Select(r => r.Title))
            .Concat(quick.Playlists.Select(p => p.Title))
            .Distinct()
            .ToArray();
    }

    public async Task SearchAsync(string query)
    {
        if (string.IsNullOrWhiteSpace(query) || IsLoading) return;
        IsLoading = true;
        Error = null;
        try
        {
            var result = await _zvuk.Client.SearchAsync(query, 20,
                podcasts: false, episodes: false, profiles: false, books: false);

            Tracks.Clear();
            var tracks = TrackItem.FromSimple(result.Tracks?.Items ?? Array.Empty<ZvukApiSharp.Models.SimpleTrack>());
            foreach (var t in tracks) Tracks.Add(t);

            Sections.Clear();
            if (result.Releases?.Items.Count > 0)
                Sections.Add(new CardSection { Title = "Релизы", Items = result.Releases.Items.Select(CardItem.FromRelease).ToArray() });
            if (result.Artists?.Items.Count > 0)
                Sections.Add(new CardSection { Title = "Артисты", Items = result.Artists.Items.Select(CardItem.FromArtist).ToArray() });
            if (result.Playlists?.Items.Count > 0)
                Sections.Add(new CardSection { Title = "Плейлисты", Items = result.Playlists.Items.Select(CardItem.FromPlaylist).ToArray() });

            HasResults = Tracks.Count > 0 || Sections.Count > 0;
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

    public Task PlayTrack(TrackItem track) =>
        _player.PlayQueue(Tracks.ToArray(), Tracks.IndexOf(track));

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
