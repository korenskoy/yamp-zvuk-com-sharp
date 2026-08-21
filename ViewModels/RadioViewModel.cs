using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using ZvukPlayer.Models;
using ZvukPlayer.Services;

namespace ZvukPlayer.ViewModels;

/// <summary>
/// Каталог интернет-радио: сетка логотипов с локальным поиском по названию.
/// Каталог невелик и грузится целиком одним запросом, поэтому фильтрация идёт по
/// загруженному списку и в сеть не ходит.
/// </summary>
public partial class RadioViewModel : ObservableObject
{
    private readonly CacheService _cache;
    private readonly PlayerService _player;

    private IReadOnlyList<RadioItem> _all = Array.Empty<RadioItem>();

    public RadioViewModel(CacheService cache, PlayerService player)
    {
        _cache = cache;
        _player = player;
    }

    public ObservableCollection<RadioItem> Stations { get; } = new();

    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial string? Error { get; private set; }
    [ObservableProperty] public partial bool IsEmpty { get; private set; }
    [ObservableProperty] public partial string Query { get; set; } = "";

    partial void OnQueryChanged(string value) => ApplyFilter();

    public async Task LoadAsync()
    {
        if (IsLoading || _all.Count > 0) return;
        IsLoading = true;
        Error = null;
        try
        {
            var stations = await _cache.GetRadioStationsAsync();
            _all = stations.Select(s => new RadioItem { Station = s }).ToArray();
            ApplyFilter();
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

    /// <summary>Нажатие на карточку: включить эфир, а для уже играющей станции — пауза/продолжение.</summary>
    public async Task ToggleAsync(RadioItem item)
    {
        if (_player.CurrentStation?.Id == item.Id) _player.TogglePlayPauseCommand.Execute(null);
        else await _player.PlayStationAsync(item.Station);
        SyncCurrent();
    }

    /// <summary>Перечитать, какая станция сейчас в эфире (плеер могли переключить и не отсюда).</summary>
    public void SyncCurrent()
    {
        var currentId = _player.CurrentStation?.Id;
        foreach (var item in _all) item.IsCurrent = item.Id == currentId;
    }

    private void ApplyFilter()
    {
        var query = Query.Trim();
        var filtered = string.IsNullOrEmpty(query)
            ? _all
            : _all.Where(s => s.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToArray();

        Stations.Clear();
        foreach (var station in filtered) Stations.Add(station);
        IsEmpty = Stations.Count == 0 && _all.Count > 0;
        SyncCurrent();
    }
}
