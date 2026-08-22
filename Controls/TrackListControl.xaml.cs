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

/// <summary>
/// Единственный список треков в приложении — порт TrackRowView из yamp-zvuk-com, где он тоже
/// один на все экраны. Сам следит за тем, какой трек играет, и подсвечивает его.
/// TwoColumns даёт нумерованные колонки (артист, «Популярное»), иначе — обычный
/// виртуализованный список. Клик отдаёт абсолютный индекс в полном ItemsSource.
/// </summary>
public sealed partial class TrackListControl : UserControl
{
    public event EventHandler<int>? TrackClicked;
    public event EventHandler<TrackItem>? LikeClicked;
    public event EventHandler<TrackItem>? RemoveClicked;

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
        new PropertyMetadata(int.MaxValue, (d, _) => ((TrackListControl)d).Rebuild()));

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

    /// <summary>Две нумерованные колонки вместо обычного списка (короткие подборки).</summary>
    public static readonly DependencyProperty TwoColumnsProperty = DependencyProperty.Register(
        nameof(TwoColumns), typeof(bool), typeof(TrackListControl),
        new PropertyMetadata(false, (d, _) => ((TrackListControl)d).Rebuild()));

    public bool TwoColumns
    {
        get => (bool)GetValue(TwoColumnsProperty);
        set => SetValue(TwoColumnsProperty, value);
    }

    /// <summary>Крестик справа — только в чёрном списке, где строку можно убрать.</summary>
    public static readonly DependencyProperty ShowRemoveProperty = DependencyProperty.Register(
        nameof(ShowRemove), typeof(bool), typeof(TrackListControl), new PropertyMetadata(false));

    public bool ShowRemove
    {
        get => (bool)GetValue(ShowRemoveProperty);
        set => SetValue(ShowRemoveProperty, value);
    }

    public static readonly DependencyProperty ShowNumbersProperty = DependencyProperty.Register(
        nameof(ShowNumbers), typeof(bool), typeof(TrackListControl), new PropertyMetadata(false));

    public bool ShowNumbers
    {
        get => (bool)GetValue(ShowNumbersProperty);
        set => SetValue(ShowNumbersProperty, value);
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

        _wrappers.Clear();
        var index = 0;
        foreach (var item in ItemsSource ?? Array.Empty<object>())
        {
            if (index >= DisplayCount) break;
            // Список принимает как сами треки, так и обёртки с припиской справа (история).
            var wrapper = item switch
            {
                TrackItem track => new NumberedTrack(track, index, null),
                ITrackRowItem row => new NumberedTrack(row.Track, index, row.Note),
                _ => null
            };
            if (wrapper == null) continue;
            _wrappers.Add(wrapper);
            index++;
        }

        TwoColumnHost.Visibility = TwoColumns ? Visibility.Visible : Visibility.Collapsed;
        SingleColumnHost.Visibility = TwoColumns ? Visibility.Collapsed : Visibility.Visible;
        if (TwoColumns)
        {
            var midpoint = (_wrappers.Count + 1) / 2;
            LeftList.ItemsSource = _wrappers.Take(midpoint).ToList();
            RightList.ItemsSource = _wrappers.Skip(midpoint).ToList();
            SingleColumnHost.ItemsSource = null;
        }
        else
        {
            SingleColumnHost.ItemsSource = _wrappers.ToList();
            LeftList.ItemsSource = null;
            RightList.ItemsSource = null;
        }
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

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: NumberedTrack wrapper })
            RemoveClicked?.Invoke(this, wrapper.Track);
    }

    /// <summary>Строка списка: трек + абсолютный индекс + состояние подсветки.</summary>
    public partial class NumberedTrack : ObservableObject
    {
        public NumberedTrack(TrackItem track, int index, string? note)
        {
            Track = track;
            Index = index;
            Note = note;
        }

        public TrackItem Track { get; }
        /// <summary>Приписка справа от строки — например, когда трек слушали (история).</summary>
        public string? Note { get; }
        /// <summary>Абсолютный индекс в полном ItemsSource (для очереди воспроизведения).</summary>
        public int Index { get; }
        public int Number => Index + 1;

        [ObservableProperty] public partial bool IsCurrent { get; set; }
        [ObservableProperty] public partial bool IsPlaying { get; set; }
    }
}
