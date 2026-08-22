using System.Text.RegularExpressions;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage.Streams;
using ZvukPlayer.Models;

namespace ZvukPlayer.Services;

/// <summary>
/// Воспроизведение: очередь треков, потоковые URL (non-DRM Tiny API),
/// интеграция с системным медиа-оверлеем Windows (SMTC).
/// Создавать и использовать только на UI-потоке.
/// </summary>
public partial class PlayerService : ObservableObject
{
    private readonly ZvukService _zvuk;
    private readonly CacheService _cache;
    private readonly CollectionService _collection;
    private readonly SettingsService _settings;
    private readonly ListeningHistoryStore _history;
    private readonly LogService _log;
    private readonly LastFmService _lastFm;
    private readonly MediaPlayer _player = new();
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherTimer _positionTimer;

    private List<TrackItem> _tracks = new();
    private List<int> _order = new();
    private int _orderPos;
    private bool _advancing;
    private WaveParams? _waveParams;

    public PlayerService(ZvukService zvuk, CacheService cache, CollectionService collection,
        SettingsService settings, ListeningHistoryStore history, LogService log, LastFmService lastFm)
    {
        _zvuk = zvuk;
        _cache = cache;
        _collection = collection;
        _settings = settings;
        _history = history;
        _log = log;
        _lastFm = lastFm;
        // Лайк мог измениться на любой странице — держим сердечки очереди в актуальном состоянии.
        _collection.Changed += (_, _) => Enqueue(SyncQueueLikes);
        _dispatcher = DispatcherQueue.GetForCurrentThread();

        Volume = settings.Volume;

        _player.AudioCategory = MediaPlayerAudioCategory.Media;
        _player.Volume = Volume;
        _player.MediaEnded += (_, _) => Enqueue(OnMediaEnded);
        _player.MediaFailed += (_, args) => Enqueue(() => OnMediaFailed(args.ErrorMessage));
        _player.PlaybackSession.PlaybackStateChanged += (_, _) => Enqueue(OnPlaybackStateChanged);
        _player.PlaybackSession.NaturalDurationChanged += (_, _) => Enqueue(OnPlaybackStateChanged);

        var smtc = _player.SystemMediaTransportControls;
        smtc.IsEnabled = true;
        smtc.IsPlayEnabled = true;
        smtc.IsPauseEnabled = true;
        smtc.IsNextEnabled = true;
        smtc.IsPreviousEnabled = true;
        smtc.ButtonPressed += (_, args) => Enqueue(() => OnSmtcButton(args.Button));

        _positionTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _positionTimer.Tick += (_, _) => UpdatePosition();
    }

    // --- Состояние для UI (частичные свойства — требование CsWinRT, MVVMTK0045) ---

    public ObservableCollection<TrackItem> Queue { get; } = new();

    [ObservableProperty] public partial TrackItem? CurrentTrack { get; private set; }
    [ObservableProperty] public partial bool IsPlaying { get; private set; }
    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial double PositionSeconds { get; private set; }
    [ObservableProperty] public partial double DurationSeconds { get; private set; }
    [ObservableProperty] public partial string PositionText { get; private set; } = "0:00";
    [ObservableProperty] public partial string DurationText { get; private set; } = "0:00";
    [ObservableProperty] public partial string? LyricsText { get; private set; }
    [ObservableProperty] public partial bool LyricsLoading { get; private set; }
    [ObservableProperty] public partial double Volume { get; set; }

    public bool Shuffle => _settings.Shuffle;
    public RepeatMode Repeat => _settings.Repeat;
    public bool HasQueue => _tracks.Count > 0;

    /// <summary>Номер текущей очереди: растёт каждый раз, когда очередь заменяют целиком.
    /// Заменяет PlaybackContext оригинала — фоновому сбору треков нужно знать лишь одно:
    /// не перехватил ли очередь кто-то другой, пока он догружал следующий батч.</summary>
    public int QueueGeneration { get; private set; }
    public int CurrentQueueIndex => _order.Count > 0 ? _order[_orderPos] : -1;

    /// <summary>Ошибки воспроизведения/потока для InfoBar оболочки.</summary>
    public event EventHandler<string>? ErrorOccurred;

    partial void OnVolumeChanged(double value)
    {
        _player.Volume = value;
        _settings.Volume = value;
        _settings.Save();
    }

    // --- Очередь ---

    public async Task PlayQueue(IReadOnlyList<TrackItem> tracks, int startIndex)
    {
        if (tracks.Count == 0) return;
        StopRadio();
        _waveParams = null;
        QueueGeneration++;
        _tracks = tracks.ToList();
        Queue.Clear();
        foreach (var t in _tracks) Queue.Add(t);
        // Элементы приходят со страниц, где лайк неизвестен, — берём его из коллекции.
        SyncQueueLikes();
        BuildOrder(startIndex);
        await PlayCurrentAsync();
    }

    /// <summary>Очередь персональной волны: в конце очереди догружаются новые треки (loadMoreWave в оригинале).</summary>
    public async Task PlayWaveQueue(IReadOnlyList<TrackItem> tracks, WaveParams waveParams)
    {
        if (tracks.Count == 0) return;
        StopRadio();
        _waveParams = waveParams;
        QueueGeneration++;
        _tracks = tracks.ToList();
        Queue.Clear();
        foreach (var t in _tracks) Queue.Add(t);
        // Элементы приходят со страниц, где лайк неизвестен, — берём его из коллекции.
        SyncQueueLikes();
        BuildOrder(0);
        await PlayCurrentAsync();
    }

    /// <summary>
    /// Играть содержимое карточки — кнопка воспроизведения, появляющаяся на обложке при наведении
    /// (в оригинале это PlayableCoverView и соседи). Артисты кнопку не получают, как и там.
    /// </summary>
    public async Task PlayCardAsync(CardKind kind, string id)
    {
        try
        {
            var tracks = kind switch
            {
                CardKind.Release => (await _cache.GetReleaseAsync(id))?.Tracks,
                CardKind.Playlist => (await _cache.GetPlaylistAsync(id))?.Tracks,
                _ => null
            };
            if (tracks is not { Count: > 0 }) return;
            await PlayQueue(TrackItem.FromSimple(tracks), 0);
        }
        catch (Exception ex)
        {
            _log.LogLocal($"playCard {kind} {id}", ex.ToString());
            if (ZvukService.FriendlyError(ex) is { } message) ErrorOccurred?.Invoke(this, message);
        }
    }

    /// <summary>
    /// Дописать треки в конец текущей очереди, ничего не прерывая (порт appendToQueue) —
    /// «Слушать всё» в «Новостях» начинает играть с первого готового батча и досыпает остальные.
    /// В режиме шаффла новые треки перемешиваются между собой и встают в хвост порядка:
    /// уже проигранное не переставляется.
    /// </summary>
    public void AppendToQueue(IReadOnlyList<TrackItem> tracks)
    {
        if (tracks.Count == 0) return;
        var firstIndex = _tracks.Count;
        foreach (var track in tracks)
        {
            _tracks.Add(track);
            Queue.Add(track);
        }
        SyncQueueLikes();

        var added = Enumerable.Range(firstIndex, tracks.Count).ToList();
        if (_settings.Shuffle && added.Count > 1)
        {
            var rnd = new Random();
            added = added.OrderBy(_ => rnd.Next()).ToList();
        }
        _order.AddRange(added);
        OnPropertyChanged(nameof(HasQueue));
    }

    public Task PlaySingle(TrackItem track) => PlayQueue(new[] { track }, 0);

    /// <summary>Остановить всё и забыть очередь — при выходе из аккаунта (порт stopAndClear).</summary>
    public void StopAndClear()
    {
        StopRadio();
        QueueGeneration++;
        _player.Pause();
        _player.Source = null;
        _positionTimer.Stop();
        _tracks = new List<TrackItem>();
        _order = new List<int>();
        _orderPos = 0;
        _waveParams = null;
        Queue.Clear();
        CurrentTrack = null;
        LyricsText = null;
        PositionSeconds = 0;
        DurationSeconds = 0;
        PositionText = "0:00";
        DurationText = "0:00";
        OnPropertyChanged(nameof(HasQueue));
        OnPropertyChanged(nameof(CurrentQueueIndex));
    }

    /// <summary>Настройки для биндингов (качество потока).</summary>
    public SettingsService Settings => _settings;

    /// <summary>Last.fm для биндингов: индикатор скробблинга в плеер-баре.</summary>
    public LastFmService LastFm => _lastFm;

    /// <summary>Переход к треку внутри текущей очереди (клик в флайауте очереди).</summary>
    public async Task PlayFromQueue(TrackItem track)
    {
        var queueIndex = _tracks.IndexOf(track);
        if (queueIndex < 0) return;
        var pos = _order.IndexOf(queueIndex);
        if (pos < 0) return;
        _orderPos = pos;
        await PlayCurrentAsync();
    }

    private void BuildOrder(int startIndex)
    {
        _order = Enumerable.Range(0, _tracks.Count).ToList();
        if (_settings.Shuffle && _order.Count > 1)
        {
            _order.Remove(startIndex);
            var rnd = new Random();
            _order = _order.OrderBy(_ => rnd.Next()).ToList();
            _order.Insert(0, startIndex);
        }
        // В оригинале: shuffle — стартовый трек первым (queueIndex=0), иначе queueIndex=startIndex.
        _orderPos = Math.Max(0, _order.IndexOf(startIndex));
        OnPropertyChanged(nameof(HasQueue));
        OnPropertyChanged(nameof(CurrentQueueIndex));
    }

    private async Task PlayCurrentAsync()
    {
        if (_order.Count == 0) return;
        var track = _tracks[_order[_orderPos]];
        CurrentTrack = track;
        LyricsText = null;
        IsLoading = true;
        try
        {
            var url = await _cache.ResolveStreamUrlAsync(track.Id, _settings.Quality);
            if (string.IsNullOrEmpty(url))
                throw new InvalidOperationException("Пустой URL потока");

            _player.Source = MediaSource.CreateFromUri(new Uri(url));
            UpdateSmtcDisplay(track);
            _positionTimer.Start();
            _player.Play();
            _history.Record(track.ToSimpleTrack());
            _lastFm.TrackStarted(track);
        }
        catch (Exception ex)
        {
            if (ZvukService.FriendlyError(ex) is { } message) ErrorOccurred?.Invoke(this, message);
            await TrySkipAfterError();
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task TrySkipAfterError()
    {
        if (_advancing) return;
        _advancing = true;
        try { if (CanMove(1)) { Move(1); await PlayCurrentAsync(); } }
        finally { _advancing = false; }
    }

    private bool CanMove(int delta)
    {
        var next = _orderPos + delta;
        return next >= 0 && next < _order.Count;
    }

    private void Move(int delta) => _orderPos += delta;

    // --- Команды ---

    [RelayCommand]
    private void TogglePlayPause()
    {
        if (CurrentTrack == null) return;
        if (IsPlaying) _player.Pause(); else _player.Play();
    }

    [RelayCommand]
    private async Task Next()
    {
        if (IsRadio) return;
        if (CanMove(1)) { Move(1); await PlayCurrentAsync(); }
        else if (_settings.Repeat == RepeatMode.All && _order.Count > 0) { _orderPos = 0; await PlayCurrentAsync(); }
        else if (_waveParams != null) await LoadMoreWaveAsync();
    }

    /// <summary>Автопродолжение волны: догрузить 25 треков с теми же параметрами и играть дальше.</summary>
    private async Task LoadMoreWaveAsync()
    {
        var p = _waveParams;
        if (p == null || IsLoading) return;
        IsLoading = true;
        try
        {
            var tracks = await _zvuk.Client.GetPersonalWaveAsync(25, p.Energy, p.Fun, p.Genres, p.Language, p.Instrumental, p.Popularity);
            var items = TrackItem.FromTracks(tracks.Where(t => t.Id.Length > 0));
            if (items.Count == 0)
            {
                IsPlaying = false;
                return;
            }
            var start = _tracks.Count;
            _tracks.AddRange(items);
            for (var i = 0; i < items.Count; i++)
            {
                Queue.Add(items[i]);
                _order.Add(start + i);
            }
            Move(1);
            await PlayCurrentAsync();
        }
        catch (Exception ex)
        {
            IsPlaying = false;
            if (ZvukService.FriendlyError(ex) is { } message) ErrorOccurred?.Invoke(this, message);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task Previous()
    {
        if (IsRadio) return;
        if (_player.PlaybackSession.Position > TimeSpan.FromSeconds(3))
        {
            _player.PlaybackSession.Position = TimeSpan.Zero;
            return;
        }
        if (CanMove(-1)) { Move(-1); await PlayCurrentAsync(); }
        else _player.PlaybackSession.Position = TimeSpan.Zero;
    }

    [RelayCommand]
    private void ToggleShuffle()
    {
        _settings.Shuffle = !_settings.Shuffle;
        _settings.Save();
        OnPropertyChanged(nameof(Shuffle));
        if (_tracks.Count > 0) BuildOrder(CurrentQueueIndex is >= 0 ? CurrentQueueIndex : 0);
    }

    [RelayCommand]
    private void CycleRepeat()
    {
        _settings.Repeat = _settings.Repeat switch
        {
            RepeatMode.Off => RepeatMode.All,
            RepeatMode.All => RepeatMode.One,
            _ => RepeatMode.Off
        };
        _settings.Save();
        OnPropertyChanged(nameof(Repeat));
    }

    [RelayCommand]
    private async Task ToggleLikeCurrent()
    {
        var track = CurrentTrack;
        if (track == null || IsRadio) return;
        await _collection.ToggleTrackLikeAsync(track);
    }

    /// <summary>
    /// «Не нравится»: трек уходит в чёрный список и вылетает из очереди, дальше играет следующий
    /// (порт dislikeCurrentAndAdvance). Ошибку API показываем, но из очереди трек убираем в любом
    /// случае — как в оригинале: пользователь уже сказал, что слушать это не хочет.
    /// </summary>
    [RelayCommand]
    private async Task DislikeCurrent()
    {
        var track = CurrentTrack;
        if (track == null || IsRadio) return;
        try
        {
            await _zvuk.Client.HideTrackAsync(track.Id);
            _cache.InvalidateHiddenCollection();
        }
        catch (Exception ex)
        {
            _log.LogLocal($"hideTrack {track.Id}", ex.ToString());
            if (ZvukService.FriendlyError(ex) is { } message) ErrorOccurred?.Invoke(this, message);
        }
        await RemoveFromQueueAndAdvanceAsync(track.Id);
    }

    /// <summary>
    /// Убирает трек из очереди и продолжает со следующего. Порядок держим списком самих треков,
    /// а не индексов: после удаления индексы в _order стали бы указывать не туда.
    /// </summary>
    private async Task RemoveFromQueueAndAdvanceAsync(string trackId)
    {
        if (_tracks.All(t => t.Id != trackId)) return;

        var current = CurrentTrack;
        var wasCurrent = current?.Id == trackId;
        var ordered = _order.Select(i => _tracks[i]).ToList();
        // Сколько удаляемых треков стояло перед текущей позицией — на столько она сдвинется влево.
        var removedBefore = ordered.Take(_orderPos).Count(t => t.Id == trackId);
        ordered.RemoveAll(t => t.Id == trackId);

        _tracks = _tracks.Where(t => t.Id != trackId).ToList();
        Queue.Clear();
        foreach (var t in _tracks) Queue.Add(t);

        if (ordered.Count == 0)
        {
            StopAndClear();
            return;
        }

        _order = ordered.Select(t => _tracks.IndexOf(t)).ToList();
        // Позиция удалённого трека теперь занята следующим — именно его и играем.
        _orderPos = wasCurrent ? _orderPos - removedBefore : Math.Max(0, ordered.IndexOf(current!));
        OnPropertyChanged(nameof(HasQueue));
        OnPropertyChanged(nameof(CurrentQueueIndex));

        if (!wasCurrent) return;

        if (_orderPos >= _order.Count)
        {
            if (_settings.Repeat != RepeatMode.All)
            {
                // Был последним — останавливаемся в конце, как оригинал.
                _orderPos = _order.Count - 1;
                _player.Pause();
                PositionSeconds = 0;
                return;
            }
            _orderPos = 0;
        }
        await PlayCurrentAsync();
    }

    /// <summary>Перечитать состояние лайков для очереди и текущего трека.</summary>
    private void SyncQueueLikes()
    {
        _collection.SyncLikes(Queue);
        if (CurrentTrack != null) _collection.SyncLikes(new[] { CurrentTrack });
    }

    [RelayCommand]
    private async Task LoadLyrics()
    {
        if (LyricsLoading) return;
        var track = CurrentTrack;
        if (track == null)
        {
            LyricsText = "Ничего не играет.";
            return;
        }
        if (LyricsText != null) return;
        LyricsLoading = true;
        try
        {
            var lyrics = await _cache.GetLyricsAsync(track.Id);
            LyricsText = lyrics?.LyricsText is { Length: > 0 } text
                ? PlainLyrics(text, lyrics.IsSynced)
                : "Текст не найден.";
        }
        catch (Exception ex) { if (ZvukService.FriendlyError(ex) is { } message) LyricsText = message; }
        finally { LyricsLoading = false; }
    }

    /// <summary>
    /// Zvuk отдаёт синхронизированный текст в формате LRC — «[00:18.72] строка». Показывать
    /// метки времени незачем, поэтому срезаем их (порт parseLRC, но без караоке-подсветки:
    /// оригинал ведёт по строкам текущее место, у нас текст статичный).
    /// </summary>
    private static string PlainLyrics(string text, bool synced)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n')
            .Select(line => synced ? LrcTimestamp().Replace(line, "").Trim() : line.Trim())
            .Where(line => line.Length > 0);
        return string.Join(Environment.NewLine, lines);
    }

    [GeneratedRegex(@"^\s*(?:\[\d{2}:\d{2}(?:[.:]\d{2,3})?\]\s*)+")]
    private static partial Regex LrcTimestamp();

    public void SeekTo(TimeSpan position)
    {
        if (IsRadio) return;
        if (_player.PlaybackSession.CanSeek)
            _player.PlaybackSession.Position = position;
        UpdatePosition();
    }

    // --- Обработчики MediaPlayer ---

    private void OnMediaEnded()
    {
        // Живой поток «закончиться» не может: значит, эфир оборвался.
        if (IsRadio) { _log.LogLocal($"radio {CurrentStation?.Id}", "Поток станции прервался"); StopRadio(); return; }
        if (_settings.Repeat == RepeatMode.One)
        {
            _player.PlaybackSession.Position = TimeSpan.Zero;
            _player.Play();
            return;
        }
        _ = Next();
    }

    private void OnMediaFailed(string? message)
    {
        ErrorOccurred?.Invoke(this, $"Ошибка воспроизведения: {message ?? "неизвестная"}");
        // В эфире перескакивать некуда — выходим из режима радио, очередь музыки не трогаем.
        if (IsRadio) { _log.LogLocal($"radio {CurrentStation?.Id}", message ?? "неизвестная ошибка"); StopRadio(); return; }
        _ = TrySkipAfterError();
    }

    private void OnPlaybackStateChanged()
    {
        var session = _player.PlaybackSession;
        IsPlaying = session.PlaybackState == MediaPlaybackState.Playing;
        var smtc = _player.SystemMediaTransportControls;
        smtc.PlaybackStatus = session.PlaybackState switch
        {
            MediaPlaybackState.Playing => MediaPlaybackStatus.Playing,
            MediaPlaybackState.Paused => MediaPlaybackStatus.Paused,
            _ => MediaPlaybackStatus.Stopped
        };
        UpdatePosition();
    }

    private void OnSmtcButton(SystemMediaTransportControlsButton button)
    {
        switch (button)
        {
            case SystemMediaTransportControlsButton.Play: _player.Play(); break;
            case SystemMediaTransportControlsButton.Pause: _player.Pause(); break;
            case SystemMediaTransportControlsButton.Next: _ = Next(); break;
            case SystemMediaTransportControlsButton.Previous: _ = Previous(); break;
        }
    }

    private void UpdateSmtcDisplay(TrackItem track)
    {
        var updater = _player.SystemMediaTransportControls.DisplayUpdater;
        updater.Type = MediaPlaybackType.Music;
        updater.MusicProperties.Title = track.Title;
        updater.MusicProperties.Artist = track.ArtistsString;
        updater.Thumbnail = track.CoverUrl != null
            ? RandomAccessStreamReference.CreateFromUri(new Uri(track.CoverUrl))
            : null;
        updater.Update();
    }

    private void UpdatePosition()
    {
        var session = _player.PlaybackSession;
        PositionSeconds = session.Position.TotalSeconds;
        DurationSeconds = session.NaturalDuration.TotalSeconds;
        PositionText = Format(session.Position);
        DurationText = Format(session.NaturalDuration);
        if (CurrentTrack is { } track && !IsRadio) _lastFm.UpdateProgress(track, PositionSeconds, DurationSeconds);
    }

    private static string Format(TimeSpan t) => t.TotalHours >= 1
        ? t.ToString(@"h\:mm\:ss")
        : t.ToString(@"m\:ss");

    private void Enqueue(Action action) => _dispatcher.TryEnqueue(() => action());
}
