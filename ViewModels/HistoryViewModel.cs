using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZvukPlayer.Models;
using ZvukPlayer.Services;

namespace ZvukPlayer.ViewModels;

/// <summary>Элемент истории: трек + относительное время прослушивания.</summary>
public sealed class HistoryItem : ITrackRowItem
{
    public required TrackItem Track { get; init; }
    public required string When { get; init; }
    /// <summary>Приписка справа в строке трека — когда его слушали.</summary>
    public string? Note => When;
}

/// <summary>«История»: локальный журнал прослушиваний. Порт YAMP HistoryView.</summary>
public partial class HistoryViewModel : ObservableObject
{
    private readonly ListeningHistoryStore _history;
    private readonly PlayerService _player;

    public HistoryViewModel(ListeningHistoryStore history, PlayerService player)
    {
        _history = history;
        _player = player;
        _history.Changed += (_, _) => Refresh();
    }

    public ObservableCollection<HistoryItem> Items { get; } = new();

    [ObservableProperty] public partial bool IsEmpty { get; private set; } = true;

    public void Refresh()
    {
        Items.Clear();
        foreach (var entry in _history.Entries)
            Items.Add(new HistoryItem { Track = TrackItem.FromSimple(entry.Track), When = FormatWhen(entry.LastListeningDttm) });
        IsEmpty = Items.Count == 0;
    }

    [RelayCommand]
    private void Clear() => _history.Clear();

    public Task PlayAt(int index) => _player.PlayQueue(Items.Select(i => i.Track).ToArray(), index);

    private static string FormatWhen(string? dttm)
    {
        if (dttm == null || !DateTimeOffset.TryParse(dttm, out var at)) return "";
        var ago = DateTimeOffset.Now - at;
        if (ago.TotalMinutes < 1) return "только что";
        if (ago.TotalHours < 1) return $"{(int)ago.TotalMinutes} мин";
        if (ago.TotalDays < 1) return $"{(int)ago.TotalHours} ч";
        return $"{(int)ago.TotalDays} д";
    }
}
