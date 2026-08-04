using Microsoft.UI.Xaml.Controls;

namespace ZvukPlayer.Services;

/// <summary>Навигация по корневому Frame оболочки.</summary>
public sealed class NavigationService
{
    private Frame? _frame;

    public event EventHandler? Navigated;

    public void Initialize(Frame frame)
    {
        _frame = frame;
        _frame.Navigated += (_, _) => Navigated?.Invoke(this, EventArgs.Empty);
    }

    public bool CanGoBack => _frame?.CanGoBack ?? false;

    public bool CanGoForward => _frame?.CanGoForward ?? false;

    public void Navigate(Type pageType, object? parameter = null) => _frame?.Navigate(pageType, parameter);

    public void Navigate<T>(object? parameter = null) => Navigate(typeof(T), parameter);

    public void GoBack()
    {
        if (_frame?.CanGoBack == true) _frame.GoBack();
    }

    public void GoForward()
    {
        if (_frame?.CanGoForward == true) _frame.GoForward();
    }
}
