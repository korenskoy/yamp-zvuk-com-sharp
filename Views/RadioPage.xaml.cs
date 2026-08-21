using System.ComponentModel;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using ZvukPlayer.Models;
using ZvukPlayer.Services;
using ZvukPlayer.ViewModels;

namespace ZvukPlayer.Views;

public sealed partial class RadioPage : Page
{
    private readonly PlayerService _player;

    public RadioViewModel ViewModel { get; }

    public RadioPage()
    {
        _player = AppServices.Get<PlayerService>();
        ViewModel = new RadioViewModel(AppServices.Get<CacheService>(), _player);
        InitializeComponent();
        DataContext = ViewModel;
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        // Подписка снимается при уходе со страницы: PlayerService — синглтон, иначе он
        // удержит эту страницу вместе со всеми её карточками.
        _player.PropertyChanged += OnPlayerPropertyChanged;
        await ViewModel.LoadAsync();
        if (ViewModel.Error != null)
        {
            ErrorBar.Message = ViewModel.Error;
            ErrorBar.IsOpen = true;
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _player.PropertyChanged -= OnPlayerPropertyChanged;
    }

    private void OnPlayerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlayerService.CurrentStation)) ViewModel.SyncCurrent();
    }

    private async void StationGrid_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is RadioItem station) await ViewModel.ToggleAsync(station);
    }
}
