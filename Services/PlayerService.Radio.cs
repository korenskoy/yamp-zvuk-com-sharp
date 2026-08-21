using CommunityToolkit.Mvvm.ComponentModel;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Streaming.Adaptive;
using Windows.Storage.Streams;
using ZvukApiSharp.Models;
using ZvukPlayer.Models;

namespace ZvukPlayer.Services;

/// <summary>
/// Интернет-радио живёт в том же MediaPlayer, что и музыка: громкость, медиа-клавиши и
/// системный оверлей — общие ресурсы приложения, и второй плеер пришлось бы с этим
/// синхронизировать. Очередь при переходе в эфир намеренно сохраняется, чтобы музыка
/// продолжилась там же, где её прервали.
/// </summary>
public partial class PlayerService
{
    private readonly RadioMetadataPoller _radioPoller = new();

    [ObservableProperty] public partial RadioStation? CurrentStation { get; private set; }
    [ObservableProperty] public partial RadioNowPlaying? OnAir { get; private set; }

    /// <summary>Играет эфир, а не трек из очереди.</summary>
    public bool IsRadio => CurrentStation != null;

    partial void OnCurrentStationChanged(RadioStation? value) => OnPropertyChanged(nameof(IsRadio));

    /// <summary>Включить радиостанцию.</summary>
    public async Task PlayStationAsync(RadioStation station)
    {
        if (station.StreamUrl is not { Length: > 0 } stream || !Uri.TryCreate(stream, UriKind.Absolute, out var uri))
        {
            var message = $"У станции «{station.Name}» нет ссылки на поток";
            _log.LogLocal($"playStation {station.Id}", message);
            ErrorOccurred?.Invoke(this, message);
            return;
        }

        CurrentStation = station;
        OnAir = null;
        IsLoading = true;
        try
        {
            var source = await CreateStreamSourceAsync(uri, station);
            if (source == null) return;
            // Позиция и длительность к эфиру неприменимы: таймер останавливаем, а показания
            // обнуляем, чтобы на полосе прогресса не осталось времени прошлого трека.
            _positionTimer.Stop();
            PositionSeconds = 0;
            DurationSeconds = 0;
            PositionText = "0:00";
            DurationText = "0:00";
            _player.Source = source;
            CurrentTrack = RadioTrackItem(station, null);
            UpdateSmtcForRadio();
            SetTrackCommandsEnabled(false);
            _player.Play();
            _radioPoller.Start(station.MetaDataUrl ?? "", nowPlaying => HandleOnAirChange(nowPlaying, station));
        }
        catch (Exception ex)
        {
            _log.LogLocal($"playStation {station.Id}", ex.ToString());
            if (ZvukService.FriendlyError(ex) is { } message) ErrorOccurred?.Invoke(this, message);
            StopRadio();
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>
    /// Выйти из режима радио. Звук не трогаем: вызывающая сторона либо ставит свой элемент,
    /// либо останавливает плеер сама.
    /// </summary>
    public void StopRadio()
    {
        if (CurrentStation == null) return;
        CurrentStation = null;
        OnAir = null;
        _radioPoller.Stop();
        _lastFm.CancelRadioScrobble();
        SetTrackCommandsEnabled(true);
    }

    private void HandleOnAirChange(RadioNowPlaying nowPlaying, RadioStation station)
    {
        if (CurrentStation?.Id != station.Id) return;
        OnAir = nowPlaying;
        CurrentTrack = RadioTrackItem(station, nowPlaying);
        UpdateSmtcForRadio();
        _lastFm.RadioTrackChanged(nowPlaying, station.Name);
    }

    /// <summary>
    /// HLS разбирает AdaptiveMediaSource; для Icecast (.mp3, .aacp, без расширения)
    /// он не годится — там достаточно обычного MediaSource.
    /// </summary>
    private async Task<MediaSource?> CreateStreamSourceAsync(Uri uri, RadioStation station)
    {
        if (!uri.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase))
            return MediaSource.CreateFromUri(uri);

        var result = await AdaptiveMediaSource.CreateFromUriAsync(uri);
        if (result.Status == AdaptiveMediaSourceCreationStatus.Success)
            return MediaSource.CreateFromAdaptiveMediaSource(result.MediaSource);

        _log.LogLocal($"radio {station.Id}", $"HLS не открылся ({result.Status}), пробуем обычным потоком");
        return MediaSource.CreateFromUri(uri);
    }

    /// <summary>
    /// PlayerBar показывает CurrentTrack, поэтому эфир подставляется туда же синтетическим
    /// элементом: название и обложка берутся из метаданных, а без них — из самой станции.
    /// </summary>
    private static TrackItem RadioTrackItem(RadioStation station, RadioNowPlaying? onAir)
    {
        var cover = onAir?.CoverUrl ?? station.LogoColored?.Png ?? station.LogoWhite?.Png;
        return new TrackItem
        {
            Id = RadioTrackId(station),
            Title = onAir?.Title ?? onAir?.DisplayLine ?? station.Name,
            ArtistsString = string.IsNullOrWhiteSpace(onAir?.Artist) ? station.Name : onAir!.Artist!,
            CoverUrl = cover,
            CoverUrlLarge = cover
        };
    }

    /// <summary>Префикс отличает эфир от трека: лайкать и писать в историю его нельзя.</summary>
    internal static string RadioTrackId(RadioStation station) => $"radio:{station.Id}";

    private void UpdateSmtcForRadio()
    {
        if (CurrentStation is not { } station) return;
        var updater = _player.SystemMediaTransportControls.DisplayUpdater;
        updater.Type = MediaPlaybackType.Music;
        updater.MusicProperties.Title = OnAir?.Title ?? station.Name;
        updater.MusicProperties.Artist = OnAir?.Artist ?? station.Name;
        updater.MusicProperties.AlbumTitle = station.Name;
        var cover = OnAir?.CoverUrl ?? station.LogoColored?.Png;
        updater.Thumbnail = cover != null && Uri.TryCreate(cover, UriKind.Absolute, out var coverUri)
            ? RandomAccessStreamReference.CreateFromUri(coverUri)
            : null;
        updater.Update();
    }

    /// <summary>Перемотка и переходы между треками к эфиру неприменимы.</summary>
    private void SetTrackCommandsEnabled(bool enabled)
    {
        var smtc = _player.SystemMediaTransportControls;
        smtc.IsNextEnabled = enabled;
        smtc.IsPreviousEnabled = enabled;
    }
}
