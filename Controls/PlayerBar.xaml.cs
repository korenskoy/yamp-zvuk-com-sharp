using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using ZvukApiSharp;
using ZvukPlayer.Models;
using ZvukPlayer.Services;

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

    private void OnDataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (_player != null) _player.PropertyChanged -= OnPlayerPropertyChanged;
        _player = args.NewValue as PlayerService;
        if (_player != null)
        {
            _player.PropertyChanged += OnPlayerPropertyChanged;
            SyncSeekSlider();
        }
    }

    private void OnPlayerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlayerService.PositionSeconds) or nameof(PlayerService.DurationSeconds))
            SyncSeekSlider();
    }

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

    private async void QueueList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (_player != null && e.ClickedItem is TrackItem track)
            await _player.PlayFromQueue(track);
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
