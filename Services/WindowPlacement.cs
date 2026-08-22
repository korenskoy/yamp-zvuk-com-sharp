using Microsoft.UI.Windowing;
using Windows.Graphics;

namespace ZvukPlayer.Services;

/// <summary>Сохранённая геометрия окна. Развёрнутое окно хранит размеры, к которым нужно вернуться.</summary>
public sealed record WindowPlacementInfo(int Left, int Top, int Width, int Height, bool Maximized);

/// <summary>
/// Помнит положение и размер окна между запусками. В оригинале это делает сама macOS
/// (state restoration), у SwiftUI там только `.defaultSize`; Windows ничего подобного
/// не предоставляет, поэтому храним геометрию в settings.json сами.
/// </summary>
public static class WindowPlacement
{
    private static readonly SizeInt32 DefaultSize = new(1280, 800);
    private const int MinWidth = 900;
    private const int MinHeight = 600;

    public static void Restore(AppWindow window, SettingsService settings)
    {
        if (settings.Window is not { } saved)
        {
            window.Resize(DefaultSize);
            return;
        }

        var width = Math.Max(MinWidth, saved.Width);
        var height = Math.Max(MinHeight, saved.Height);

        // Монитор, на котором окно стояло, мог отключиться или сменить разрешение —
        // берём ближайший существующий и вписываем окно в его рабочую область.
        var work = DisplayArea.GetFromRect(new RectInt32(saved.Left, saved.Top, width, height),
            DisplayAreaFallback.Nearest).WorkArea;
        width = Math.Min(width, work.Width);
        height = Math.Min(height, work.Height);
        window.MoveAndResize(new RectInt32(
            Math.Clamp(saved.Left, work.X, work.X + work.Width - width),
            Math.Clamp(saved.Top, work.Y, work.Y + work.Height - height),
            width, height));

        if (saved.Maximized && window.Presenter is OverlappedPresenter presenter) presenter.Maximize();
    }

    public static void Capture(AppWindow window, SettingsService settings)
    {
        if (window.Presenter is not OverlappedPresenter presenter) return;

        switch (presenter.State)
        {
            // У свёрнутого окна геометрии нет, у развёрнутого она равна экрану — а вернуться
            // при восстановлении нужно к прежнему размеру. В обоих случаях храним только флаг.
            case OverlappedPresenterState.Minimized:
                return;
            case OverlappedPresenterState.Maximized:
                settings.Window = (settings.Window ?? Fallback(window)) with { Maximized = true };
                break;
            default:
                settings.Window = new WindowPlacementInfo(
                    window.Position.X, window.Position.Y, window.Size.Width, window.Size.Height, false);
                break;
        }
        settings.Save();
    }

    /// <summary>Окно развернули, ни разу не подвинув: запоминать нечего, кладём размер по умолчанию.</summary>
    private static WindowPlacementInfo Fallback(AppWindow window) => new(
        window.Position.X, window.Position.Y, DefaultSize.Width, DefaultSize.Height, false);
}
