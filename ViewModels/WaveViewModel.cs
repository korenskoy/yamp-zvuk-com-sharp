using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZvukApiSharp;
using ZvukPlayer.Models;
using ZvukPlayer.Services;

namespace ZvukPlayer.ViewModels;

/// <summary>Жанр волны с флагом выбора (для чекбоксов на странице).</summary>
public partial class GenreItem : ObservableObject
{
    public required WaveGenre Genre { get; init; }
    public required string Name { get; init; }
    [ObservableProperty] public partial bool IsSelected { get; set; }
}

/// <summary>«Волна»: фильтры персональной волны + запуск. Порт YAMP WaveViewModel.</summary>
public partial class WaveViewModel : ObservableObject
{
    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZvukPlayer");
    private static readonly string FilePath = Path.Combine(Dir, "wave_filters.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly (WaveGenre Genre, string Name)[] AllGenres =
    {
        (WaveGenre.Classical, "Классика"), (WaveGenre.Ambient, "Эмбиент"),
        (WaveGenre.Electronic, "Электроника"), (WaveGenre.Folk, "Фолк"),
        (WaveGenre.HipHop, "Хип-хоп"), (WaveGenre.Indie, "Инди"),
        (WaveGenre.Instrumental, "Инструментал"), (WaveGenre.Metal, "Метал"),
        (WaveGenre.Pop, "Поп"), (WaveGenre.Rock, "Рок"),
        (WaveGenre.Soundtrack, "Саундтреки")
    };

    private readonly ZvukService _zvuk;
    private readonly PlayerService _player;
    private CancellationTokenSource? _saveCts;

    public WaveViewModel(ZvukService zvuk, PlayerService player)
    {
        _zvuk = zvuk;
        _player = player;
        foreach (var (genre, name) in AllGenres)
        {
            var item = new GenreItem { Genre = genre, Name = name };
            item.PropertyChanged += (_, _) => ScheduleSave();
            Genres.Add(item);
        }
        RestoreFilters();
    }

    public ObservableCollection<GenreItem> Genres { get; } = new();

    // Частичные свойства (не поля) — требование CsWinRT-генераторов (MVVMTK0045).
    [ObservableProperty] public partial double Energy { get; set; } = 0.5;
    [ObservableProperty] public partial double Fun { get; set; } = 0.5;
    [ObservableProperty] public partial bool Instrumental { get; set; }
    /// <summary>0 — любой, 1 — русское, 2 — зарубежное.</summary>
    [ObservableProperty] public partial int LanguageIndex { get; set; }
    /// <summary>0 — все, 1 — редкое, 2 — популярное.</summary>
    [ObservableProperty] public partial int PopularityIndex { get; set; }
    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial string? Error { get; private set; }
    [ObservableProperty] public partial string? StatusMessage { get; private set; }

    partial void OnEnergyChanged(double value) => ScheduleSave();
    partial void OnFunChanged(double value) => ScheduleSave();
    partial void OnInstrumentalChanged(bool value) => ScheduleSave();
    partial void OnLanguageIndexChanged(int value) => ScheduleSave();
    partial void OnPopularityIndexChanged(int value) => ScheduleSave();

    private WaveParams CurrentParams() => new(
        Math.Round(Energy, 2), Math.Round(Fun, 2),
        Genres.Where(g => g.IsSelected).Select(g => g.Genre).ToArray(),
        LanguageIndex switch { 1 => WaveLanguage.Russian, 2 => WaveLanguage.Foreign, _ => (WaveLanguage?)null },
        Instrumental,
        PopularityIndex switch { 1 => WavePopularity.Rare, 2 => WavePopularity.Popular, _ => (WavePopularity?)null });

    [RelayCommand]
    private async Task Launch()
    {
        IsLoading = true;
        Error = null;
        StatusMessage = null;
        try
        {
            var p = CurrentParams();
            var tracks = await _zvuk.Client.GetPersonalWaveAsync(25, p.Energy, p.Fun, p.Genres, p.Language, p.Instrumental, p.Popularity);
            var items = TrackItem.FromTracks(tracks.Where(t => t.Id.Length > 0));
            if (items.Count == 0)
            {
                StatusMessage = "Треки не найдены";
                return;
            }
            await _player.PlayWaveQueue(items, p);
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
    private void Reset()
    {
        Energy = 0.5;
        Fun = 0.5;
        PopularityIndex = 0;
        LanguageIndex = 0;
        Instrumental = false;
        foreach (var g in Genres) g.IsSelected = false;
    }

    // --- Персистентность фильтров (как SavedFilters в UserDefaults у оригинала) ---

    private void ScheduleSave()
    {
        _saveCts?.Cancel();
        var cts = _saveCts = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(300, cts.Token);
                var dto = new SavedFilters(Energy, Fun,
                    PopularityIndex switch { 1 => WavePopularity.Rare, 2 => WavePopularity.Popular, _ => (WavePopularity?)null },
                    Genres.Where(g => g.IsSelected).Select(g => g.Genre).ToArray(),
                    LanguageIndex switch { 1 => WaveLanguage.Russian, 2 => WaveLanguage.Foreign, _ => (WaveLanguage?)null },
                    Instrumental);
                Directory.CreateDirectory(Dir);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(dto, JsonOptions));
            }
            catch (OperationCanceledException) { }
            catch { /* не критично */ }
        });
    }

    private void RestoreFilters()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            var saved = JsonSerializer.Deserialize<SavedFilters>(File.ReadAllText(FilePath), JsonOptions);
            if (saved == null) return;
            Energy = saved.Energy;
            Fun = saved.Fun;
            PopularityIndex = saved.Popularity switch { WavePopularity.Rare => 1, WavePopularity.Popular => 2, _ => 0 };
            LanguageIndex = saved.Language switch { WaveLanguage.Russian => 1, WaveLanguage.Foreign => 2, _ => 0 };
            Instrumental = saved.Instrumental;
            var selected = saved.SelectedGenres.ToHashSet();
            foreach (var g in Genres) g.IsSelected = selected.Contains(g.Genre);
        }
        catch { /* повреждённые фильтры — работаем с дефолтными */ }
    }

    private sealed record SavedFilters(double Energy, double Fun, WavePopularity? Popularity,
        WaveGenre[] SelectedGenres, WaveLanguage? Language, bool Instrumental);
}
