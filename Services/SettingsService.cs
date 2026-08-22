using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using ZvukApiSharp;

namespace ZvukPlayer.Services;

public enum RepeatMode { Off, All, One }

/// <summary>Настройки приложения, хранятся в %LOCALAPPDATA%/ZvukPlayer/settings.json.</summary>
public partial class SettingsService : ObservableObject
{
    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZvukPlayer");
    private static readonly string FilePath = Path.Combine(Dir, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    // Частичные свойства (не поля) — требование CsWinRT-генераторов в WinUI 3 (MVVMTK0045).
    [ObservableProperty] public partial StreamQuality Quality { get; set; } = StreamQuality.High;
    [ObservableProperty] public partial double Volume { get; set; } = 0.8;
    [ObservableProperty] public partial bool Shuffle { get; set; }
    [ObservableProperty] public partial RepeatMode Repeat { get; set; } = RepeatMode.Off;
    /// <summary>Отправлять ли прослушивания в Last.fm (сам ключ сессии лежит в PasswordVault).</summary>
    [ObservableProperty] public partial bool ScrobblingEnabled { get; set; } = true;
    /// <summary>Имя подключённого аккаунта Last.fm — не секрет, показывается в настройках.</summary>
    [ObservableProperty] public partial string? LastFmUsername { get; set; }

    /// <summary>Геометрия окна с прошлого запуска. Обычное свойство, а не ObservableProperty:
    /// в интерфейс оно не привязано, его читает и пишет только WindowPlacement.</summary>
    public WindowPlacementInfo? Window { get; set; }

    public SettingsService()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var dto = JsonSerializer.Deserialize<SettingsDto>(File.ReadAllText(FilePath), JsonOptions);
                if (dto != null)
                {
                    Quality = dto.Quality;
                    Volume = dto.Volume is >= 0 and <= 1 ? dto.Volume : 0.8;
                    Shuffle = dto.Shuffle;
                    Repeat = dto.Repeat;
                    ScrobblingEnabled = dto.ScrobblingEnabled;
                    LastFmUsername = dto.LastFmUsername;
                    Window = dto.Window;
                }
            }
        }
        catch { /* повреждённые настройки — работаем с дефолтными */ }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var dto = new SettingsDto(Quality, Volume, Shuffle, Repeat, ScrobblingEnabled, LastFmUsername, Window);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(dto, JsonOptions));
        }
        catch { /* не критично */ }
    }

    private sealed record SettingsDto(StreamQuality Quality, double Volume, bool Shuffle, RepeatMode Repeat,
        bool ScrobblingEnabled = true, string? LastFmUsername = null, WindowPlacementInfo? Window = null);
}
