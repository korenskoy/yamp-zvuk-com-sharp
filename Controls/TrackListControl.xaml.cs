using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using ZvukPlayer.Models;
using ZvukPlayer.Services;

namespace ZvukPlayer.Controls;

/// <summary>Нумерованный двухколоночный список треков (порт popularTracksSection у артиста
/// и trackListSection в «Популярном» из yamp-zvuk-com). Показывает первые DisplayCount треков,
/// клик отдаёт абсолютный индекс в полном ItemsSource (очередь строится из полного списка).</summary>
public sealed partial class TrackListControl : UserControl
{
    public event EventHandler<int>? TrackClicked;
    public event EventHandler<TrackItem>? LikeClicked;

    private readonly PlayerService _player;
    private readonly List<NumberedTrack> _wrappers = new();
    private INotifyCollectionChanged? _observableSource;
    private NotifyCollectionChangedEventHandler? _collectionChanged;

    public TrackListControl()
    {
        InitializeComponent();
        _player = AppServices.Get<PlayerService>();
        _player.PropertyChanged += OnPlayerPropertyChanged;
        Unloaded += (_, _) =>
        {
            _player.PropertyChanged -= OnPlayerPropertyChanged;
            UnsubscribeSource();
        };
    }

    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource), typeof(IEnumerable), typeof(TrackListControl),
        new PropertyMetadata(null, (d, _) => ((TrackListControl)d).Rebuild()));

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public static readonly DependencyProperty DisplayCountProperty = DependencyProperty.Register(
        nameof(DisplayCount), typeof(int), typeof(TrackListControl),
        new PropertyMetadata(12, (d, _) => ((TrackListControl)d).Rebuild()));

    public int DisplayCount
    {
        get => (int)GetValue(DisplayCountProperty);
        set => SetValue(DisplayCountProperty, value);
    }

    public static readonly DependencyProperty ShowLikeProperty = DependencyProperty.Register(
        nameof(ShowLike), typeof(bool), typeof(TrackListControl), new PropertyMetadata(false));

    public bool ShowLike
    {
        get => (bool)GetValue(ShowLikeProperty);
        set => SetValue(ShowLikeProperty, value);
    }

    private void Rebuild()
    {
        UnsubscribeSource();
        if (ItemsSource is INotifyCollectionChanged observable)
        {
            _observableSource = observable;
            _collectionChanged = (_, _) => Rebuild();
            observable.CollectionChanged += _collectionChanged;
        }

        var items = ItemsSource?.Cast<TrackItem>().ToList() ?? new List<TrackItem>();
        _wrappers.Clear();
        foreach (var (track, index) in items.Take(DisplayCount).Select((t, i) => (t, i)))
            _wrappers.Add(new NumberedTrack(track, index));

        var midpoint = (_wrappers.Count + 1) / 2;
        LeftList.ItemsSource = _wrappers.Take(midpoint).ToList();
        RightList.ItemsSource = _wrappers.Skip(midpoint).ToList();
        RefreshHighlight();
    }

    private void UnsubscribeSource()
    {
        if (_observableSource != null && _collectionChanged != null)
            _observableSource.CollectionChanged -= _collectionChanged;
        _observableSource = null;
        _collectionChanged = null;
    }

    private void OnPlayerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlayerService.CurrentTrack) or nameof(PlayerService.IsPlaying))
            RefreshHighlight();
    }

    private void RefreshHighlight()
    {
        foreach (var w in _wrappers)
        {
            w.IsCurrent = ReferenceEquals(_player.CurrentTrack, w.Track);
            w.IsPlaying = _player.IsPlaying;
        }
    }

    private void Row_Tapped(object sender, TappedRoutedEventArgs e)
    {
        // Tapped всплывает даже от Button (см. AGENTS.md, грабля 12) — клик по лайку не должен играть трек.
        for (var d = e.OriginalSource as DependencyObject; d != null && !ReferenceEquals(d, sender); d = VisualTreeHelper.GetParent(d))
            if (d is Button) return;

        if (sender is FrameworkElement { DataContext: NumberedTrack wrapper })
            TrackClicked?.Invoke(this, wrapper.Index);
    }

    private void Like_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: NumberedTrack wrapper })
            LikeClicked?.Invoke(this, wrapper.Track);
    }

    /// <summary>Строка списка: трек + абсолютный индекс + состояние подсветки.</summary>
    public partial class NumberedTrack : ObservableObject
    {
        public NumberedTrack(TrackItem track, int index)
        {
            Track = track;
            Index = index;
        }

        public TrackItem Track { get; }
        /// <summary>Абсолютный индекс в полном ItemsSource (для очереди воспроизведения).</summary>
        public int Index { get; }
        public int Number => Index + 1;

        [ObservableProperty] public partial bool IsCurrent { get; set; }
        [ObservableProperty] public partial bool IsPlaying { get; set; }
    }
}
