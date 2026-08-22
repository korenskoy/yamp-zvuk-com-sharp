using System.Diagnostics;
using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using ZvukApiSharp;
using ZvukPlayer.Models;
using ZvukPlayer.Services;
using ZvukPlayer.Views;

namespace ZvukPlayer.Controls;

public sealed partial class PlayerBar : UserControl
{
    private bool _scrubbing;
    private PlayerService? _player;

    /// <summary>Тап по обложке текущего трека — показать CoverSheet.</summary>
    public event EventHandler? CoverClicked;

    public PlayerBar()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void Cover_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (_player?.CurrentTrack?.CoverUrlLarge != null)
        {
            CoverClicked?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
    }

    /// <summary>Клик по названию трека — страница релиза (как в оригинале).</summary>
    private void Title_Click(object sender, RoutedEventArgs e)
    {
        var id = _player?.CurrentTrack?.ReleaseId;
        if (!string.IsNullOrEmpty(id))
            AppServices.Get<NavigationService>().Navigate<ReleasePage>(id);
    }

    /// <summary>Клик по артисту — его страница (как в оригинале).</summary>
    private void Artist_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id } && !string.IsNullOrEmpty(id))
            AppServices.Get<NavigationService>().Navigate<ArtistPage>(id);
    }

    private void OnDataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (_player != null) _player.PropertyChanged -= OnPlayerPropertyChanged;
        _player = args.NewValue as PlayerService;
        if (_player != null)
        {
            _player.PropertyChanged += OnPlayerPropertyChanged;
            SyncSeekSlider();
            SyncTitleLink();
        }
    }

    private void OnPlayerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlayerService.PositionSeconds) or nameof(PlayerService.DurationSeconds))
            SyncSeekSlider();
        else if (e.PropertyName is nameof(PlayerService.CurrentTrack))
            SyncTitleLink();
    }

    /// <summary>Название кликабельно только когда у трека есть релиз.</summary>
    private void SyncTitleLink() => TitleLink.IsEnabled = _player?.CurrentTrack?.ReleaseId != null;

    private void SyncSeekSlider()
    {
        if (_player == null || _scrubbing) return;
        SeekSlider.Maximum = Math.Max(1, _player.DurationSeconds);
        SeekSlider.Value = Math.Min(_player.PositionSeconds, SeekSlider.Maximum);
    }

    private void SeekSlider_PointerPressed(object sender, PointerRoutedEventArgs e) => _scrubbing = true;

    private void SeekSlider_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (_player == null) return;
        _player.SeekTo(TimeSpan.FromSeconds(SeekSlider.Value));
        _scrubbing = false;
    }

    private async void QueueList_TrackClicked(object sender, int index)
    {
        if (_player is { } player && index >= 0 && index < player.Queue.Count)
            await player.PlayFromQueue(player.Queue[index]);
    }

    /// <summary>Текст песни грузится при открытии всплывающего окна: до этого он не нужен,
    /// а держать его для каждого трека заранее — лишний запрос на каждую смену трека.</summary>
    private async void Lyrics_Opening(object? sender, object e)
    {
        if (_player == null) return;
        await _player.LoadLyricsCommand.ExecuteAsync(null);
    }

    /// <summary>Клик по индикатору открывает профиль Last.fm — как в оригинале.</summary>
    private void LastFm_Click(object sender, RoutedEventArgs e)
    {
        if (_player?.LastFm.ProfileUrl is not { } url) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { AppServices.Get<LogService>().LogLocal("lastfm profile", ex.ToString()); }
    }

    private void QualityBox_Loaded(object sender, RoutedEventArgs e)
    {
        if (_player == null) return;
        var tag = _player.Settings.Quality.ToString();
        foreach (var item in QualityBox.Items.OfType<ComboBoxItem>())
            if (item.Tag as string == tag) { QualityBox.SelectedItem = item; break; }
    }

    private void QualityBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_player == null) return;
        if (QualityBox.SelectedItem is ComboBoxItem { Tag: string tag } &&
            Enum.TryParse<StreamQuality>(tag, out var quality) &&
            quality != _player.Settings.Quality)
        {
            _player.Settings.Quality = quality;
            _player.Settings.Save();
        }
    }
}
