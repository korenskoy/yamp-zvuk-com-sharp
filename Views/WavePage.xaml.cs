using Microsoft.UI.Xaml.Controls;
using ZvukPlayer.Services;
using ZvukPlayer.ViewModels;

namespace ZvukPlayer.Views;

public sealed partial class WavePage : Page
{
    public WaveViewModel ViewModel { get; }

    public WavePage()
    {
        InitializeComponent();
        ViewModel = new WaveViewModel(AppServices.Get<ZvukService>(), AppServices.Get<PlayerService>());
        DataContext = ViewModel;
    }
}
