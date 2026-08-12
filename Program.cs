using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace ZvukPlayer;

/// <summary>
/// Точка входа (сгенерированный Main отключён через DISABLE_XAML_GENERATED_MAIN в csproj).
/// Второй экземпляр запрещён именованным мьютексом: повторный запуск активирует окно
/// уже работающей копии (в т.ч. спрятанное в трей) и завершается.
/// </summary>
public static class Program
{
    private const string MutexName = @"Local\ZvukPlayer.SingleInstance";
    private const string MainWindowTitle = "Звук [unofficial]";
    private static Mutex? _instanceMutex;

    [STAThread]
    private static int Main(string[] args)
    {
        _instanceMutex = new Mutex(true, MutexName, out var createdNew);
        if (!createdNew)
        {
            ActivateRunningInstance();
            return 0;
        }

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(p =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App();
        });
        GC.KeepAlive(_instanceMutex);
        return 0;
    }

    /// <summary>Показывает окно уже запущенной копии и выводит его на передний план.</summary>
    private static void ActivateRunningInstance()
    {
        var current = Process.GetCurrentProcess();
        foreach (var other in Process.GetProcessesByName(current.ProcessName))
        {
            try
            {
                if (other.Id == current.Id) continue;
                var hwnd = FindMainWindow(other.Id);
                if (hwnd == IntPtr.Zero) continue;
                ShowWindow(hwnd, IsIconic(hwnd) ? SwRestore : SwShow);
                SetForegroundWindow(hwnd);
                return;
            }
            finally
            {
                other.Dispose();
            }
        }
    }

    /// <summary>Top-level окно процесса с заголовком главного окна; запасной вариант — первое окно с любым заголовком.</summary>
    private static IntPtr FindMainWindow(int processId)
    {
        IntPtr found = IntPtr.Zero, fallback = IntPtr.Zero;
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid != processId) return true;
            var title = GetWindowTitle(hwnd);
            if (title.Length == 0) return true;
            if (fallback == IntPtr.Zero) fallback = hwnd;
            if (title == MainWindowTitle) { found = hwnd; return false; }
            return true;
        }, IntPtr.Zero);
        return found != IntPtr.Zero ? found : fallback;
    }

    private static string GetWindowTitle(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        return GetWindowText(hwnd, sb, sb.Capacity) > 0 ? sb.ToString() : "";
    }

    private const int SwShow = 5;
    private const int SwRestore = 9;

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int maxCount);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
}
