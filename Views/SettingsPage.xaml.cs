using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using ZvukApiSharp;
using ZvukPlayer.Services;
using ZvukPlayer.ViewModels;

namespace ZvukPlayer.Views;

public sealed partial class SettingsPage : Page
{
    public SettingsViewModel ViewModel { get; }

    public SettingsPage()
    {
        ViewModel = new SettingsViewModel(
            AppServices.Get<ZvukService>(), AppServices.Get<SettingsService>(), AppServices.Get<LogService>());
        InitializeComponent();
        DataContext = ViewModel;
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await ViewModel.LoadAsync();
        if (ViewModel.Error == null) return;
        ErrorBar.Message = ViewModel.Error;
        ErrorBar.IsOpen = true;
    }

    // Выбор качества — тем же способом, что во всплывающих настройках PlayerBar:
    // Tag хранит имя StreamQuality, ComboBox синхронизируется руками.
    private void QualityBox_Loaded(object sender, RoutedEventArgs e)
    {
        var tag = ViewModel.Settings.Quality.ToString();
        foreach (var item in QualityBox.Items.OfType<ComboBoxItem>())
            if (item.Tag as string == tag) { QualityBox.SelectedItem = item; break; }
    }

    private void QualityBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (QualityBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        if (!Enum.TryParse<StreamQuality>(tag, out var quality) || quality == ViewModel.Settings.Quality) return;
        ViewModel.Settings.Quality = quality;
        ViewModel.Settings.Save();
    }
}
