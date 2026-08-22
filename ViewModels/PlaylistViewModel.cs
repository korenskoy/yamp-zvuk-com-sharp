using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZvukPlayer.Models;
using ZvukPlayer.Services;

namespace ZvukPlayer.ViewModels;

public partial class PlaylistViewModel : ObservableObject
{
    private readonly CacheService _cache;
    private readonly CollectionService _collection;
    private readonly PlayerService _player;
    private string _playlistId = "";

    public PlaylistViewModel(CacheService cache, CollectionService collection, PlayerService player)
    {
        _cache = cache;
        _collection = collection;
        _player = player;
    }

    public ObservableCollection<TrackItem> Tracks { get; } = new();

    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial string? Error { get; private set; }
    [ObservableProperty] public partial string? CoverUrl { get; private set; }
    [ObservableProperty] public partial string Title { get; private set; } = "";
    [ObservableProperty] public partial string Description { get; private set; } = "";
    [ObservableProperty] public partial string DurationString { get; private set; } = "";
    [ObservableProperty] public partial bool IsLiked { get; private set; }
    /// <summary>Идентификатор для градиента-заглушки, когда обложки нет.</summary>
    [ObservableProperty] public partial string CoverSeed { get; private set; } = "";


    public async Task LoadAsync(string playlistId)
    {
        if (IsLoading || (_playlistId == playlistId && Tracks.Count > 0)) return;
        _playlistId = playlistId;
        IsLoading = true;
        Error = null;
        try
        {
            // Последовательно, а не Task.WhenAll: оригинал запрещает параллельные запросы к API.
            // У Playlist нет CollectionItemData — лайк берём из состава коллекции.
            await _collection.EnsureLoadedAsync();
            var playlist = await _cache.GetPlaylistAsync(playlistId);
            if (playlist == null)
            {
                Error = "Плейлист не найден.";
                return;
            }
            CoverSeed = playlistId;
            CoverUrl = playlist.Image?.GetUrl(300, 300);
            Title = playlist.Title;
            Description = playlist.Description ?? "";
            DurationString = FormatDuration(playlist.Duration);
            IsLiked = _collection.IsPlaylistLiked(playlistId);

            Tracks.Clear();
            foreach (var t in TrackItem.FromSimple(playlist.Tracks)) Tracks.Add(t);
            _collection.SyncLikes(Tracks);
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

    [RelayCommand]
    private Task PlayAll() => _player.PlayQueue(Tracks.ToArray(), 0);

    [RelayCommand]
    private async Task ToggleLike()
    {
        await _collection.TogglePlaylistLikeAsync(_playlistId);
        IsLiked = _collection.IsPlaylistLiked(_playlistId);
    }

    public Task PlayAt(int index) => _player.PlayQueue(Tracks.ToArray(), index);

    private static string FormatDuration(int seconds)
    {
        var ts = TimeSpan.FromSeconds(seconds);
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours} ч {ts.Minutes} мин"
            : $"{ts.Minutes} мин";
    }
}
