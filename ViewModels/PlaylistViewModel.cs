using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZvukPlayer.Models;
using ZvukPlayer.Services;

namespace ZvukPlayer.ViewModels;

public partial class PlaylistViewModel : ObservableObject
{
    private readonly ZvukService _zvuk;
    private readonly PlayerService _player;
    private string _playlistId = "";

    public PlaylistViewModel(ZvukService zvuk, PlayerService player)
    {
        _zvuk = zvuk;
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

    public async Task LoadAsync(string playlistId)
    {
        if (IsLoading || (_playlistId == playlistId && Tracks.Count > 0)) return;
        _playlistId = playlistId;
        IsLoading = true;
        Error = null;
        try
        {
            // У Playlist нет CollectionItemData — лайк определяем по составу коллекции.
            var playlistTask = _zvuk.Client.GetPlaylistAsync(playlistId);
            var collectionTask = _zvuk.IsAuthorized
                ? _zvuk.Client.GetUserPlaylistsAsync()
                : Task.FromResult((IReadOnlyList<ZvukApiSharp.Models.CollectionItem>)Array.Empty<ZvukApiSharp.Models.CollectionItem>());
            await Task.WhenAll(playlistTask, collectionTask);

            var playlist = playlistTask.Result;
            if (playlist == null)
            {
                Error = "Плейлист не найден.";
                return;
            }
            CoverUrl = playlist.Image?.GetUrl(300, 300);
            Title = playlist.Title;
            Description = playlist.Description ?? "";
            DurationString = FormatDuration(playlist.Duration);
            IsLiked = collectionTask.Result.Any(c => c.Id == playlistId);

            Tracks.Clear();
            foreach (var t in TrackItem.FromSimple(playlist.Tracks)) Tracks.Add(t);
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
        try
        {
            var ok = IsLiked
                ? await _zvuk.Client.UnlikePlaylistAsync(_playlistId)
                : await _zvuk.Client.LikePlaylistAsync(_playlistId);
            if (ok) IsLiked = !IsLiked;
        }
        catch (Exception ex) { Error = ZvukService.FriendlyError(ex); }
    }

    public Task PlayTrack(TrackItem track) =>
        _player.PlayQueue(Tracks.ToArray(), Tracks.IndexOf(track));

    private static string FormatDuration(int seconds)
    {
        var ts = TimeSpan.FromSeconds(seconds);
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours} ч {ts.Minutes} мин"
            : $"{ts.Minutes} мин";
    }
}
