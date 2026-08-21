using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using IF.Lastfm.Core.Api;
using IF.Lastfm.Core.Objects;
using IF.Lastfm.Core.Scrobblers;
using ZvukPlayer.Models;

namespace ZvukPlayer.Services;

public enum LastFmState { Disconnected, Connecting, Connected }

/// <summary>
/// Скробблинг в Last.fm: «сейчас играет», отправка прослушивания, love/unlove и эфир радио.
/// Порт LastFMService из yamp-zvuk-com.
///
/// Авторизация — браузерная, как в оригинале: пароль пользователя приложение не видит.
/// Пакет Inflatable.Lastfm этот флоу не умеет (у него только auth.getMobileSession),
/// поэтому auth.getToken/auth.getSession вызываются напрямую, а полученная сессия
/// отдаётся пакету через LoadSession — дальше он ведёт все остальные запросы.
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
    private readonly HttpClient _http = new();
    private readonly string _apiKey;
    private readonly string _apiSecret;
    private readonly List<Scrobble> _pending = new();

    private LastAuth? _auth;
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
        // Лайк трека в Zvuk переносится в Loved Tracks — как CollectionService в оригинале.
        _collection.TrackLoveChanged += (_, e) => _ = SetLovedAsync(e.Track, e.IsLoved);
        _apiKey = Metadata("LastFmApiKey");
        _apiSecret = Metadata("LastFmApiSecret");
        LoadPending();
        RestoreSession();
    }

    /// <summary>Ключи подставлены при сборке — без них раздел в настройках просто выключен.</summary>
    public bool IsConfigured => _apiKey.Length > 0 && _apiSecret.Length > 0;

    [ObservableProperty] public partial LastFmState State { get; private set; } = LastFmState.Disconnected;
    [ObservableProperty] public partial string? Username { get; private set; }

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
        _auth = null;
        Username = null;
        State = LastFmState.Disconnected;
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
        _auth = new LastAuth(_apiKey, _apiSecret, _http);
        _auth.LoadSession(new LastUserSession { Token = sessionKey, Username = username });
        _client = new LastfmClient(_auth, _http, new MemoryScrobbler(_auth, _http));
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
        var started = DateTimeOffset.UtcNow;
        try
        {
            var response = loved
                ? await _client.Track.LoveAsync(track.Title, track.ArtistsString)
                : await _client.Track.UnloveAsync(track.Title, track.ArtistsString);
            LogCall(loved ? "track.love" : "track.unlove", started, response.Success ? null : response.Status.ToString(),
                $"{track.ArtistsString} — {track.Title}");
        }
        catch (Exception ex)
        {
            LogCall(loved ? "track.love" : "track.unlove", started, ex.Message, $"{track.ArtistsString} — {track.Title}");
        }
    }

    private async Task NowPlayingAsync(string artist, string title, string? album, int duration)
    {
        if (_client == null) return;
        var started = DateTimeOffset.UtcNow;
        var scrobble = BuildScrobble(artist, title, album, duration, DateTimeOffset.UtcNow);
        try
        {
            var response = await _client.Track.UpdateNowPlayingAsync(scrobble);
            LogCall("track.updateNowPlaying", started, response.Success ? null : response.Status.ToString(), $"{artist} — {title}");
        }
        catch (Exception ex)
        {
            LogCall("track.updateNowPlaying", started, ex.Message, $"{artist} — {title}");
        }
    }

    private async Task ScrobbleAsync(string artist, string title, string? album, int duration)
    {
        if (_client == null) return;
        var scrobble = BuildScrobble(artist, title, album, duration, DateTimeOffset.UtcNow);
        var started = DateTimeOffset.UtcNow;
        try
        {
            var response = await _client.Scrobbler.ScrobbleAsync(scrobble);
            if (response.Success)
            {
                LogCall("track.scrobble", started, null, $"{artist} — {title}");
                await FlushPendingAsync();
                return;
            }
            LogCall("track.scrobble", started, response.Status.ToString(), $"{artist} — {title}");
            Remember(scrobble);
        }
        catch (Exception ex)
        {
            // Сеть отвалилась — прослушивание не теряем, отправим при следующей возможности.
            LogCall("track.scrobble", started, ex.Message, $"{artist} — {title}");
            Remember(scrobble);
        }
    }

    private static Scrobble BuildScrobble(string artist, string title, string? album, int duration, DateTimeOffset playedAt) =>
        new(artist, album ?? "", title, playedAt) { Duration = duration > 0 ? TimeSpan.FromSeconds(duration) : null };

    // --- Отложенные скроблы ---

    private void Remember(Scrobble scrobble)
    {
        _pending.Add(scrobble);
        SavePending();
    }

    /// <summary>Разгрести накопленное — при подключении и после каждого удачного скробла.</summary>
    private async Task FlushPendingAsync()
    {
        if (_client == null || _pending.Count == 0) return;
        foreach (var scrobble in _pending.ToArray())
        {
            var started = DateTimeOffset.UtcNow;
            try
            {
                var response = await _client.Scrobbler.ScrobbleAsync(scrobble);
                if (!response.Success)
                {
                    LogCall("track.scrobble (отложенный)", started, response.Status.ToString(), scrobble.Track);
                    break;
                }
                LogCall("track.scrobble (отложенный)", started, null, $"{scrobble.Artist} — {scrobble.Track}");
                _pending.Remove(scrobble);
            }
            catch (Exception ex)
            {
                LogCall("track.scrobble (отложенный)", started, ex.Message, scrobble.Track);
                break;
            }
        }
        SavePending();
    }

    private sealed record PendingScrobble(string Artist, string Track, string? Album, long PlayedAt, int Duration);

    private void LoadPending()
    {
        try
        {
            if (!File.Exists(PendingFile)) return;
            var items = JsonSerializer.Deserialize<List<PendingScrobble>>(File.ReadAllText(PendingFile)) ?? new();
            foreach (var item in items)
                _pending.Add(BuildScrobble(item.Artist, item.Track, item.Album, item.Duration,
                    DateTimeOffset.FromUnixTimeSeconds(item.PlayedAt)));
        }
        catch { /* повреждённый файл — начинаем с пустого списка */ }
    }

    private void SavePending()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PendingFile)!);
            var items = _pending.Select(s => new PendingScrobble(s.Artist, s.Track,
                string.IsNullOrEmpty(s.Album) ? null : s.Album, s.TimePlayed.ToUnixTimeSeconds(),
                (int)(s.Duration?.TotalSeconds ?? 0))).ToArray();
            File.WriteAllText(PendingFile, JsonSerializer.Serialize(items));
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
