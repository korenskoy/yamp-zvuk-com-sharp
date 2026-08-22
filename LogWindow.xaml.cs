using System.Collections.Specialized;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using ZvukPlayer.Models;
using ZvukPlayer.Services;

namespace ZvukPlayer;

/// <summary>
/// Отдельное окно сетевого журнала (по образцу LogPanelView из yamp-zvuk-com):
/// консольный список запросов + детальный просмотр с pretty-JSON и копированием.
/// </summary>
public sealed partial class LogWindow : Window
{
    private static LogWindow? _instance;

    private readonly LogService _log;
    private LogEntry? _selected;

    public LogWindow()
    {
        InitializeComponent();

        SystemBackdrop = new MicaBackdrop();
        Title = "Журнал запросов — Звук [unofficial]";
        AppWindow.Resize(new SizeInt32(960, 560));

        _log = AppServices.Get<LogService>();
        LogList.ItemsSource = _log.Entries;
        _log.Entries.CollectionChanged += OnEntriesChanged;
        UpdateCount();

        Closed += (_, _) => _instance = null;
    }

    /// <summary>Показать единственный экземпляр окна (или поднять существующий).</summary>
    public static void ShowSingleton()
    {
        if (_instance == null)
        {
            _instance = new LogWindow();
            _instance.Activate();
        }
        else
        {
            _instance.AppWindow.Show();
            _instance.Activate();
        }
    }

    private void OnEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        UpdateCount();
        // Автоскролл к последней записи, как в оригинале.
        if (DetailPane.Visibility == Visibility.Collapsed && LogList.Items.Count > 0)
            LogList.ScrollIntoView(LogList.Items[^1]);
    }

    private void UpdateCount() => CountText.Text = $"({_log.Entries.Count})";

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        _log.Clear();
        HideDetail();
    }

    private void LogList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selected = LogList.SelectedItem as LogEntry;
        if (_selected is not { HasDetails: true })
        {
            HideDetail();
            return;
        }
        DetailPane.DataContext = _selected;
        // У локальной ошибки тел нет — вкладки прячем и показываем сам текст ошибки.
        DetailTabs.Visibility = _selected.HasBodies ? Visibility.Visible : Visibility.Collapsed;
        TabRequest.Visibility = _selected.RequestBody != null ? Visibility.Visible : Visibility.Collapsed;
        TabResponse.IsChecked = _selected.ResponseBody != null;
        TabRequest.IsChecked = _selected.ResponseBody == null && _selected.RequestBody != null;
        DetailPane.Visibility = Visibility.Visible;
        UpdateDetailText();
    }

    private void Tab_Checked(object sender, RoutedEventArgs e) => UpdateDetailText();

    private void UpdateDetailText()
    {
        if (_selected == null) return;
        if (!_selected.HasBodies)
        {
            DetailText.Text = _selected.Error ?? "";
            return;
        }
        var raw = TabRequest.IsChecked == true ? _selected.RequestBody : _selected.ResponseBody;
        DetailText.Text = PrettyJson(raw);
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(DetailText.Text);
            Clipboard.SetContent(package);
            // Clipboard.Flush() намеренно не вызываем: в unpackaged WinUI 3 он падает,
            // а SetContent достаточно, пока приложение запущено.
        }
        catch (Exception ex)
        {
            _log.LogLocal("clipboard", $"Не удалось скопировать: {ex.Message}");
        }
    }

    private void CloseDetail_Click(object sender, RoutedEventArgs e) => HideDetail();

    private void HideDetail()
    {
        DetailPane.Visibility = Visibility.Collapsed;
        LogList.SelectedItem = null;
        _selected = null;
    }

    /// <summary>Pretty-print JSON; не-JSON возвращается как есть.</summary>
    private static string PrettyJson(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "(пусто)";
        try
        {
            using var doc = JsonDocument.Parse(raw);
            return JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = true });
        }
        catch { return raw; }
    }
}
