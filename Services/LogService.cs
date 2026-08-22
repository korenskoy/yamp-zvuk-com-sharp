using System.Collections.ObjectModel;
using Microsoft.UI.Dispatching;
using ZvukApiSharp.Networking;
using ZvukPlayer.Models;

namespace ZvukPlayer.Services;

/// <summary>
/// Журнал сетевых запросов (отдельное окно «Журнал»).
/// Токен в телах маскируется — это полный доступ к аккаунту.
/// </summary>
public sealed class LogService
{
    private const int MaxEntries = 500;

    /// <summary>Порог ротации errors.log; предыдущий файл сохраняется целиком, так что на диске
    /// в худшем случае лежит вдвое больше.</summary>
    private const long MaxFileBytes = 2 * 1024 * 1024;

    private static readonly string ErrorFileDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZvukPlayer");
    private static readonly string ErrorFilePath = Path.Combine(ErrorFileDirectory, "errors.log");
    private static readonly string PreviousErrorFilePath = Path.Combine(ErrorFileDirectory, "errors.1.log");

    // Ошибки прилетают с любого потока (таймеры радио, фоновые задачи ViewModel'ей),
    // а ротация переименовывает файл — без блокировки соседний поток пишет в никуда.
    private static readonly Lock FileLock = new();

    // Создаётся на UI-потоке (через DI при первом запросе ZvukService в App.OnLaunched).
    private readonly DispatcherQueue? _uiQueue = DispatcherQueue.GetForCurrentThread();

    public ObservableCollection<LogEntry> Entries { get; } = new();

    /// <summary>Секрет, маскируемый в логах (текущий токен).</summary>
    public string? Secret { get; set; }

    public void Log(NetworkLogEntry e) => Enqueue(() => LogEntry.FromNetwork(e, Secret));

    /// <summary>Локальная (не сетевая) ошибка сервиса — чтобы не терялась молча.
    /// Дублируется в %LOCALAPPDATA%/ZvukPlayer/errors.log (сетевые логи туда не пишем — там тела ответов).</summary>
    public void LogLocal(string operation, string error)
    {
        Enqueue(() => LogEntry.Local(operation, error));
        AppendToErrorFile(operation, error);
    }

    /// <summary>Запрос к Last.fm. В errors.log уходят только неудачи — успехи живут в окне журнала.</summary>
    public void LogLastFm(string method, TimeSpan duration, string? error, string? detail = null)
    {
        Enqueue(() => LogEntry.LastFm(method, duration, error, detail));
        if (error != null) AppendToErrorFile($"last.fm/{method}", detail == null ? error : $"{error}\n{detail}");
    }

    private static void AppendToErrorFile(string operation, string error)
    {
        try
        {
            var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {operation}\n{error}\n\n";
            lock (FileLock)
            {
                Directory.CreateDirectory(ErrorFileDirectory);
                Rotate();
                File.AppendAllText(ErrorFilePath, line);
            }
        }
        catch { /* лог не должен ронять приложение */ }
    }

    /// <summary>Держим два файла: свежий errors.log и предыдущий errors.1.log. Прошлый
    /// errors.1.log при этом теряется — двух поколений хватает, чтобы разобрать падение,
    /// а расти без предела журнал не должен.</summary>
    private static void Rotate()
    {
        var current = new FileInfo(ErrorFilePath);
        if (!current.Exists || current.Length < MaxFileBytes) return;
        File.Move(ErrorFilePath, PreviousErrorFilePath, overwrite: true);
    }

    public void Clear() => Entries.Clear();

    private void Enqueue(Func<LogEntry> create)
    {
        if (_uiQueue is { HasThreadAccess: false }) _uiQueue.TryEnqueue(() => Add(create()));
        else Add(create());
    }

    private void Add(LogEntry entry)
    {
        Entries.Add(entry);
        while (Entries.Count > MaxEntries) Entries.RemoveAt(0);
    }
}
