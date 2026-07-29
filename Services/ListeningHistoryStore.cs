using System.Text.Json;
using ZvukApiSharp.Models;

namespace ZvukPlayer.Services;

/// <summary>
/// Локальная история прослушиваний (порт ListeningHistoryStore из yamp-zvuk-com):
/// макс. 250 записей, новые в начале, JSON в %LOCALAPPDATA%/ZvukPlayer/listening_history.json.
/// </summary>
public sealed class ListeningHistoryStore
{
    private const int MaxEntries = 250;
    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZvukPlayer");
    private static readonly string FilePath = Path.Combine(Dir, "listening_history.json");

    private readonly List<HistoryEntry> _entries = new();

    public IReadOnlyList<HistoryEntry> Entries => _entries;

    /// <summary>Срабатывает после Record/Clear — страницы должны перечитать Entries.</summary>
    public event EventHandler? Changed;

    public ListeningHistoryStore()
    {
        Load();
    }

    public void Record(SimpleTrack track)
    {
        var entry = new HistoryEntry(track, DateTimeOffset.Now.ToString("O"));
        _entries.Insert(0, entry);
        if (_entries.Count > MaxEntries)
            _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);
        Save();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        _entries.Clear();
        Save();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return;
            // Декодируем элементы по одному — одна повреждённая запись не губит весь массив.
            foreach (var element in doc.RootElement.EnumerateArray())
            {
                try
                {
                    var entry = element.Deserialize<HistoryEntry>(JsonDefaults.Options);
                    if (entry != null && entry.Track.Id.Length > 0)
                        _entries.Add(entry);
                }
                catch { /* пропускаем битую запись */ }
            }
        }
        catch { /* не удалось прочитать файл истории — начинаем с пустой */ }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(_entries, JsonDefaults.Options));
        }
        catch { /* не критично */ }
    }
}
