using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Shoegaze.LastFM;
using Shoegaze.LastFM.Track;
using ZvukPlayer.Models;

namespace ZvukPlayer.Services;

public enum LastFmState { Disconnected, Connecting, Connected }

/// <summary>
/// Скробблинг в Last.fm: «сейчас играет», отправка прослушивания, love/unlove и эфир радио.
/// Порт LastFMService из yamp-zvuk-com.
///
/// Авторизация — браузерная, как в оригинале: пароль пользователя приложение не видит.
/// Пакет умеет свой вариант через локальный HttpListener и callback, но он требует
/// зарегистрированного на last.fm адреса возврата и права слушать порт, поэтому здесь
/// оставлен десктопный флоу оригинала: auth.getToken, страница подтверждения, опрос
/// auth.getSession. Готовая сессия отдаётся пакету через SetSessionKey — дальше все
/// запросы ведёт он.
///
/// Ключи приходят из Secrets.props на этапе сборки; без них сервис остаётся выключенным.
/// </summary>
public sealed partial class LastFmService : ObservableObject
{
    private const string ApiRoot = "https://ws.audioscrobbler.com/2.0/";

    /// <summary>Столько запись должна продержаться в эфире, чтобы уйти в Last.fm.
    /// Это же и фильтр рекламы: ролики и джинглы короче минуты до порога не доживают.</summary>
    private static readonly TimeSpan RadioScrobbleThreshold = TimeSpan.FromSeconds(60);

    /// <summary>Не скробблим треки короче 30 секунд — правило самого Last.fm.</summary>
    private const int MinScrobbleSeconds = 30;

    /// <summary>Порог: половина трека, но не больше четырёх минут.</summary>
    private const int MaxScrobbleThresholdSeconds = 240;

    private static readonly string PendingFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ZvukPlayer", "lastfm_pending.json");

    private readonly LogService _log;
    private readonly SettingsService _settings;
    private readonly AuthService _vault;
    private readonly CollectionService _collection;
    private readonly HttpClient _http;
    private readonly string _apiKey;
    private readonly string _apiSecret;
    private readonly List<PendingScrobble> _pending = new();

    private LastfmClient? _client;
    private string? _currentTrackId;
    private bool _thresholdReached;
    private CancellationTokenSource? _radioScrobbleCts;

    public LastFmService(LogService log, SettingsService settings, AuthService vault, CollectionService collection)
    {
        _log = log;
        _settings = settings;
        _vault = vault;
        _collection = collection;
        // Тот же HttpClient отдаётся пакету: обработчик переводит не-JSON отказы Last.fm
        // в читаемое исключение, иначе от пакета приходит «'<' is an invalid start of a value».
        _http = new HttpClient(new LastFmErrorHandler(new HttpClientHandler()));
        // Лайк трека в Zvuk переносится в Loved Tracks — как CollectionService в оригинале.
        _collection.TrackLoveChanged += (_, e) => _ = SetLovedAsync(e.Track, e.IsLoved);
        // Выключатель скробблинга живёт в настройках, а индикатор — здесь.
        _settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsService.ScrobblingEnabled)) OnPropertyChanged(nameof(ShowScrobbleIndicator));
        };
        _apiKey = Metadata("LastFmApiKey");
        _apiSecret = Metadata("LastFmApiSecret");
        LoadPending();
        RestoreSession();
    }

    /// <summary>Ключи подставлены при сборке — без них раздел в настройках просто выключен.</summary>
    public bool IsConfigured => _apiKey.Length > 0 && _apiSecret.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowScrobbleIndicator))]
    public partial LastFmState State { get; private set; } = LastFmState.Disconnected;

    [ObservableProperty] public partial string? Username { get; private set; }

    /// <summary>Текущий трек уже принят Last.fm — индикатор в плеере горит красным (порт scrobbleState).</summary>
    [ObservableProperty] public partial bool Scrobbled { get; private set; }

    /// <summary>Условие показа индикатора из PlayerBarView: подключены и скробблинг не выключен.</summary>
    public bool ShowScrobbleIndicator => IsConnected && _settings.ScrobblingEnabled;

    /// <summary>Сколько прослушиваний ждут отправки — копятся, пока Last.fm недоступен.</summary>
    public int PendingCount => _pending.Count;

    /// <summary>Страница профиля: по клику на индикаторе открывается она, как в оригинале.</summary>
    public string? ProfileUrl => Username is { Length: > 0 } name
        ? $"https://www.last.fm/user/{Uri.EscapeDataString(name)}"
        : null;

    public bool IsConnected => State == LastFmState.Connected && _client != null;

    private bool ScrobblingOn => IsConnected && _settings.ScrobblingEnabled;

    // --- Авторизация ---

    /// <summary>
    /// Открывает страницу подтверждения в браузере и ждёт, пока пользователь разрешит доступ.
    /// Опрашиваем auth.getSession 20 раз с шагом 3 секунды, как оригинал.
    /// </summary>
    public async Task ConnectAsync()
    {
        if (!IsConfigured || State == LastFmState.Connecting) return;
        State = LastFmState.Connecting;
        try
        {
            var token = await SignedCallAsync("auth.getToken", new Dictionary<string, string>()) is { } tokenJson
                ? tokenJson.RootElement.TryGetProperty("token", out var t) ? t.GetString() : null
                : null;
            if (string.IsNullOrEmpty(token))
            {
                State = LastFmState.Disconnected;
                return;
            }

            Process.Start(new ProcessStartInfo($"https://www.last.fm/api/auth/?api_key={_apiKey}&token={token}")
            { UseShellExecute = true });

            await Task.Delay(TimeSpan.FromSeconds(3));
            for (var attempt = 0; attempt < 20; attempt++)
            {
                // Токен в журнал не пишем — по нему выдаётся сессия.
                var session = await SignedCallAsync("auth.getSession", new Dictionary<string, string> { ["token"] = token });
                if (session != null
                    && session.RootElement.TryGetProperty("session", out var node)
                    && node.TryGetProperty("key", out var keyNode) && keyNode.GetString() is { Length: > 0 } key)
                {
                    var name = node.TryGetProperty("name", out var nameNode) ? nameNode.GetString() ?? "" : "";
                    ApplySession(key, name);
                    SaveSession(key, name);
                    await FlushPendingAsync();
                    return;
                }
                await Task.Delay(TimeSpan.FromSeconds(3));
            }
            State = LastFmState.Disconnected;
        }
        catch (Exception ex)
        {
            _log.LogLocal("lastfm auth", ex.ToString());
            State = LastFmState.Disconnected;
        }
    }

    public void Disconnect()
    {
        _client = null;
        Username = null;
        State = LastFmState.Disconnected;
        Scrobbled = false;
        _currentTrackId = null;
        CancelRadioScrobble();
        SaveSession(null, null);
    }

    private void RestoreSession()
    {
        if (!IsConfigured) return;
        var key = _vault.LoadLastFmSession();
        if (string.IsNullOrEmpty(key)) return;
        ApplySession(key, _settings.LastFmUsername ?? "");
        _ = FlushPendingAsync();
    }

    private void ApplySession(string sessionKey, string username)
    {
        _client = new LastfmClient(_apiKey, _apiSecret, _http);
        _client.SetSessionKey(sessionKey);
        Username = string.IsNullOrEmpty(username) ? null : username;
        State = LastFmState.Connected;
    }

    private void SaveSession(string? sessionKey, string? username)
    {
        if (sessionKey == null) _vault.ClearLastFmSession();
        else _vault.SaveLastFmSession(sessionKey);
        _settings.LastFmUsername = username;
        _settings.Save();
    }

    // --- Прослушивание ---

    /// <summary>Начался новый трек: сбрасываем порог и сообщаем «сейчас играет».</summary>
    public void TrackStarted(TrackItem track)
    {
        CancelRadioScrobble();
        _currentTrackId = track.Id;
        _thresholdReached = false;
        Scrobbled = false;
        if (!ScrobblingOn) return;
        _ = NowPlayingAsync(track.ArtistsString, track.Title, track.ReleaseTitle, track.DurationSeconds);
    }

    /// <summary>
    /// Вызывается по тику прогресса. Скроббл уходит один раз за трек, когда доиграна
    /// половина, но не позже четвёртой минуты; треки короче 30 секунд игнорируются.
    /// </summary>
    public void UpdateProgress(TrackItem track, double positionSeconds, double durationSeconds)
    {
        if (!ScrobblingOn || _thresholdReached || track.Id != _currentTrackId) return;
        if (durationSeconds < MinScrobbleSeconds) return;
        var threshold = Math.Min(durationSeconds * 0.5, MaxScrobbleThresholdSeconds);
        if (positionSeconds < threshold) return;
        _thresholdReached = true;
        _ = ScrobbleAsync(track.ArtistsString, track.Title, track.ReleaseTitle, track.DurationSeconds);
    }

    /// <summary>В эфире сменилась запись: у радио нет ни ID трека, ни надёжной длительности.</summary>
    public void RadioTrackChanged(RadioNowPlaying nowPlaying, string stationName)
    {
        CancelRadioScrobble();
        Scrobbled = false;
        if (!ScrobblingOn) return;

        var artist = nowPlaying.Artist?.Trim();
        var title = nowPlaying.Title?.Trim();
        if (string.IsNullOrEmpty(artist) || string.IsNullOrEmpty(title)) return;
        // Станция, назвавшая исполнителем саму себя, объявляет эфир, а не играет музыку.
        if (string.Equals(artist, stationName, StringComparison.CurrentCultureIgnoreCase)) return;

        var duration = nowPlaying.Runtime ?? 0;
        _ = NowPlayingAsync(artist, title, nowPlaying.Album, duration);

        var cts = _radioScrobbleCts = new CancellationTokenSource();
        _ = DelayedRadioScrobbleAsync(artist, title, nowPlaying.Album, duration, cts.Token);
    }

    /// <summary>Эфир прекратился — отложенный скроббл больше не актуален.</summary>
    public void CancelRadioScrobble()
    {
        _radioScrobbleCts?.Cancel();
        _radioScrobbleCts = null;
    }

    private async Task DelayedRadioScrobbleAsync(string artist, string title, string? album, int duration, CancellationToken ct)
    {
        try { await Task.Delay(RadioScrobbleThreshold, ct); }
        catch (OperationCanceledException) { return; }
        if (!ct.IsCancellationRequested) await ScrobbleAsync(artist, title, album, duration);
    }

    /// <summary>Лайк трека в Zvuk переносится в Loved Tracks — на это подписан CollectionService.</summary>
    public async Task SetLovedAsync(TrackItem track, bool loved)
    {
        if (!ScrobblingOn || _client == null) return;
        var method = loved ? "track.love" : "track.unlove";
        var detail = $"{track.ArtistsString} — {track.Title}";
        var started = DateTimeOffset.UtcNow;
        try
        {
            var result = await _client.Track.SetLoveState(track.Title, track.ArtistsString, loved);
            LogCall(method, started, Failure(result), detail);
        }
        catch (Exception ex)
        {
            LogCall(method, started, ex.Message, detail);
        }
    }

    private async Task NowPlayingAsync(string artist, string title, string? album, int duration)
    {
        if (_client == null) return;
        var started = DateTimeOffset.UtcNow;
        try
        {
            var result = await _client.Track.UpdateNowPlayingAsync(title, artist, album);
            LogCall("track.updateNowPlaying", started, Failure(result), $"{artist} — {title}");
        }
        catch (Exception ex)
        {
            LogCall("track.updateNowPlaying", started, ex.Message, $"{artist} — {title}");
        }
    }

    private async Task ScrobbleAsync(string artist, string title, string? album, int duration)
    {
        var entry = new PendingScrobble(artist, title, album, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), duration);
        if (!await SendAsync(entry))
        {
            // Сеть отвалилась — прослушивание не теряем, отправим при следующей возможности.
            _pending.Add(entry);
            SavePending();
            return;
        }
        await FlushPendingAsync();
    }

    private async Task<bool> SendAsync(PendingScrobble entry)
    {
        if (_client == null) return false;
        var started = DateTimeOffset.UtcNow;
        var detail = $"{entry.Artist} — {entry.Track}";
        try
        {
            var scrobble = new ScrobbleData(entry.Artist, entry.Track,
                DateTimeOffset.FromUnixTimeSeconds(entry.PlayedAt), entry.Album,
                duration: entry.Duration > 0 ? TimeSpan.FromSeconds(entry.Duration) : null);
            var result = await _client.Track.ScrobbleAsync(scrobble);
            var error = Failure(result);
            LogCall("track.scrobble", started, error, detail);
            if (error == null) Scrobbled = true;
            return error == null;
        }
        catch (Exception ex)
        {
            LogCall("track.scrobble", started, ex.Message, detail);
            return false;
        }
    }

    private static string? Failure(ApiResult result) =>
        result.IsSuccess ? null : result.ErrorMessage ?? result.LastFmStatus?.ToString() ?? "ошибка API";

    // --- Отложенные скроблы ---

    /// <summary>Разгрести накопленное — при подключении и после каждой удачной отправки.</summary>
    private async Task FlushPendingAsync()
    {
        if (_client == null || _pending.Count == 0) return;
        foreach (var entry in _pending.ToArray())
        {
            if (!await SendAsync(entry)) break;
            _pending.Remove(entry);
        }
        SavePending();
    }

    private sealed record PendingScrobble(string Artist, string Track, string? Album, long PlayedAt, int Duration);

    private void LoadPending()
    {
        try
        {
            if (!File.Exists(PendingFile)) return;
            _pending.AddRange(JsonSerializer.Deserialize<List<PendingScrobble>>(File.ReadAllText(PendingFile)) ?? new());
        }
        catch { /* повреждённый файл — начинаем с пустого списка */ }
    }

    private void SavePending()
    {
        OnPropertyChanged(nameof(PendingCount));
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PendingFile)!);
            File.WriteAllText(PendingFile, JsonSerializer.Serialize(_pending));
        }
        catch { /* не смогли сохранить — не критично */ }
    }

    // --- Подписанные вызовы (то, чего нет в пакете) ---

    private async Task<JsonDocument?> SignedCallAsync(string method, Dictionary<string, string> parameters)
    {
        var started = DateTimeOffset.UtcNow;
        parameters["method"] = method;
        parameters["api_key"] = _apiKey;
        parameters["api_sig"] = Signature(parameters);
        parameters["format"] = "json";
        var url = ApiRoot + "?" + string.Join("&", parameters.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}"));
        try
        {
            var json = await _http.GetStringAsync(url);
            var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("error", out _))
            {
                LogCall(method, started, doc.RootElement.TryGetProperty("message", out var m) ? m.GetString() : "ошибка API", null);
                return null;
            }
            LogCall(method, started, null, null);
            return doc;
        }
        catch (Exception ex)
        {
            LogCall(method, started, ex.Message, null);
            return null;
        }
    }

    /// <summary>md5 от отсортированных пар «ключ+значение» плюс secret — как требует Last.fm.</summary>
    private string Signature(Dictionary<string, string> parameters)
    {
        var payload = new StringBuilder();
        foreach (var pair in parameters.OrderBy(p => p.Key, StringComparer.Ordinal))
            payload.Append(pair.Key).Append(pair.Value);
        payload.Append(_apiSecret);
        return System.Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(payload.ToString()))).ToLowerInvariant();
    }

    /// <summary>Все обращения к Last.fm попадают в «Журнал» — как LogStore.appendLastFM в оригинале.</summary>
    private void LogCall(string method, DateTimeOffset started, string? error, string? detail) =>
        _log.LogLastFm(method, DateTimeOffset.UtcNow - started, error, detail);

    private static string Metadata(string key) =>
        Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == key)?.Value ?? "";
}
