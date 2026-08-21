using System.Security.Cryptography;
using System.Text;
using Microsoft.UI.Xaml.Media.Imaging;

namespace ZvukPlayer.Services;

/// <summary>Дисковый + памятный кэш обложек (порт ImageCacheService из yamp-zvuk-com, TTL увеличен до 30 дней).
/// Файлы: %LOCALAPPDATA%/ZvukPlayer/images/&lt;sha256(url)&gt;, лимит 200 МБ, старые вытесняются.</summary>
public sealed class ImageCacheService
{
    public static ImageCacheService Shared { get; } = new();

    private static readonly TimeSpan Ttl = TimeSpan.FromDays(30);
    private const long MaxDiskBytes = 200L * 1024 * 1024;
    private const long MaxImageBytes = 20L * 1024 * 1024;
    private const int MaxMemoryCount = 300;

    private readonly string _dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZvukPlayer", "images");
    private readonly HttpClient _http = new();
    private readonly Dictionary<string, Task<BitmapImage?>> _inflight = new();
    private readonly LinkedList<(string Key, BitmapImage Image)> _lru = new();
    private readonly Dictionary<string, LinkedListNode<(string Key, BitmapImage Image)>> _memory = new();
    private bool _evictedThisRun;

    private ImageCacheService()
    {
        // Браузерный UA обязателен: обложки плейлистов лежат на zvuk.com/static/...,
        // а zvuk.com отдаёт 418 на не-браузерные User-Agent (CDN cdn-image.zvuk.com — нет).
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgentHelper.GetEdgeUserAgent());
        Directory.CreateDirectory(_dir);
    }

    /// <summary>Сколько занимают файлы обложек на диске (для экрана настроек).</summary>
    public long DiskUsageBytes
    {
        get
        {
            try { return new DirectoryInfo(_dir).EnumerateFiles().Sum(f => f.Length); }
            catch { return 0; }
        }
    }

    /// <summary>Очистить кэш обложек — и на диске, и в памяти.</summary>
    public void Clear()
    {
        lock (_memory)
        {
            _memory.Clear();
            _lru.Clear();
        }
        try
        {
            foreach (var file in new DirectoryInfo(_dir).EnumerateFiles())
            {
                try { file.Delete(); } catch { /* файл занят — попадёт под вытеснение позже */ }
            }
        }
        catch { /* каталога может не быть — очищать нечего */ }
    }

    /// <summary>Вызывать с UI-потока: BitmapImage привязан к диспетчеру, на котором создан.</summary>
    public Task<BitmapImage?> GetImageAsync(string url)
    {
        var key = Key(url);

        lock (_memory)
        {
            if (_memory.TryGetValue(key, out var node))
            {
                _lru.Remove(node);
                _lru.AddFirst(node);
                return Task.FromResult<BitmapImage?>(node.Value.Image);
            }
        }

        // Дедупликация одновременных запросов одного URL (одна и та же обложка в разных списках).
        lock (_inflight)
        {
            if (_inflight.TryGetValue(key, out var existing)) return existing;
            var task = LoadAsync(url, key);
            _inflight[key] = task;
            _ = task.ContinueWith(t => { lock (_inflight) _inflight.Remove(key); }, TaskScheduler.Default);
            return task;
        }
    }

    private async Task<BitmapImage?> LoadAsync(string url, string key)
    {
        var data = await ReadDiskAsync(key) ?? await ReadNetworkAsync(url, key);
        if (data == null) return null;

        var bitmap = new BitmapImage();
        using var ms = new MemoryStream(data);
        try
        {
            await bitmap.SetSourceAsync(ms.AsRandomAccessStream());
        }
        catch
        {
            return null; // не картинка / битые данные
        }

        lock (_memory)
        {
            var node = _lru.AddFirst((key, bitmap));
            _memory[key] = node;
            while (_memory.Count > MaxMemoryCount && _lru.Last != null)
            {
                _memory.Remove(_lru.Last.Value.Key);
                _lru.RemoveLast();
            }
        }
        return bitmap;
    }

    private async Task<byte[]?> ReadDiskAsync(string key)
    {
        var path = Path.Combine(_dir, key);
        try
        {
            if (!File.Exists(path)) return null;
            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > Ttl) return null;
            return await File.ReadAllBytesAsync(path).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    private async Task<byte[]?> ReadNetworkAsync(string url, string key)
    {
        try
        {
            using var response = await _http.GetAsync(url).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            var data = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            if (data.LongLength > MaxImageBytes) return null;

            try
            {
                await File.WriteAllBytesAsync(Path.Combine(_dir, key), data).ConfigureAwait(false);
                EvictIfNeeded();
            }
            catch { /* диск недоступен — просто не кэшируем */ }

            return data;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Раз на запуск приложения: удалить протухшие файлы и при превышении лимита — самые старые.</summary>
    private void EvictIfNeeded()
    {
        if (_evictedThisRun) return;
        _evictedThisRun = true;
        Task.Run(() =>
        {
            try
            {
                var files = new DirectoryInfo(_dir).GetFiles();
                long total = 0;
                var fresh = new List<(FileInfo File, long Size)>();
                foreach (var f in files)
                {
                    if (DateTime.UtcNow - f.LastWriteTimeUtc > Ttl) { TryDelete(f); continue; }
                    total += f.Length;
                    fresh.Add((f, f.Length));
                }
                if (total <= MaxDiskBytes) return;
                foreach (var (file, size) in fresh.OrderBy(e => e.File.LastWriteTimeUtc))
                {
                    TryDelete(file);
                    total -= size;
                    if (total <= MaxDiskBytes / 2) break;
                }
            }
            catch { /* фоновая уборка не должна ронять приложение */ }
        });
    }

    private static void TryDelete(FileInfo file)
    {
        try { file.Delete(); } catch { }
    }

    private static string Key(string url) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)));
}
