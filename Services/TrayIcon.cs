using System.Runtime.InteropServices;

namespace ZvukPlayer.Services;

/// <summary>Иконка в системном трее на чистом Win32 (Shell_NotifyIcon + message-only окно):
/// левый клик — показать окно, правый клик — контекстное меню «Выход».</summary>
public sealed class TrayIcon : IDisposable
{
    public event EventHandler? ShowRequested;
    public event EventHandler? ExitRequested;

    private const uint WmTrayIcon = 0x0400 + 1; // WM_APP + 1
    private const uint WmLButtonUp = 0x0202;
    private const uint WmLButtonDblClk = 0x0203;
    private const uint WmRButtonUp = 0x0205;
    private const int ExitCommandId = 1;

    private const uint NimAdd = 0;
    private const uint NimDelete = 2;
    private const uint NifMessage = 0x1;
    private const uint NifIcon = 0x2;
    private const uint NifTip = 0x4;
    private const uint TpmReturnCmd = 0x0100;
    private const uint TpmNoNotify = 0x0080;

    private static readonly nint HwndMessage = new(-3);
    private static TrayIcon? _current; // WndProc статический — ссылка на единственный экземпляр

    private readonly nint _hwnd;
    private readonly nint _icon;
    private readonly WndProcDelegate _wndProc; // держим делегат, чтобы не собрал GC
    private bool _disposed;

    public TrayIcon(string tooltip)
    {
        _current = this;
        _wndProc = WndProc;

        const string className = "ZvukPlayerTrayWindow";
        var wc = new WNDCLASSW
        {
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            lpszClassName = className
        };
        RegisterClassW(ref wc); // 1410 (уже зарегистрирован) — не страшно

        _hwnd = CreateWindowExW(0, className, className, 0, 0, 0, 0, 0, HwndMessage, 0, 0, 0);
        if (_hwnd == 0) throw new InvalidOperationException("Не удалось создать окно для трей-иконки");

        // Иконка — та же, что у exe (Assets/app.ico через <ApplicationIcon>).
        ExtractIconExW(Environment.ProcessPath!, 0, out var large, out _, 1);
        _icon = large != 0 ? large : LoadIconW(0, 32512); // IDI_APPLICATION на крайний случай

        var data = new NOTIFYICONDATAW
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = 1,
            uFlags = NifMessage | NifIcon | NifTip,
            uCallbackMessage = WmTrayIcon,
            hIcon = _icon,
            szTip = tooltip,
            szInfo = "",
            szInfoTitle = ""
        };
        Shell_NotifyIconW(NimAdd, ref data);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        var data = new NOTIFYICONDATAW { cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(), hWnd = _hwnd, uID = 1, szTip = "", szInfo = "", szInfoTitle = "" };
        Shell_NotifyIconW(NimDelete, ref data);
        if (_icon != 0) DestroyIcon(_icon);
        DestroyWindow(_hwnd);
        _current = null;
    }

    private nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        if (msg == WmTrayIcon)
        {
            var mouse = (uint)(lParam & 0xFFFF);
            if (mouse is WmLButtonUp or WmLButtonDblClk)
                ShowRequested?.Invoke(this, EventArgs.Empty);
            else if (mouse == WmRButtonUp)
                ShowMenu();
            return 0;
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private void ShowMenu()
    {
        var menu = CreatePopupMenu();
        if (menu == 0) return;
        AppendMenuW(menu, 0, ExitCommandId, "Выход");
        GetCursorPos(out var pt);
        SetForegroundWindow(_hwnd); // ритуал: иначе меню не закрывается по клику мимо
        var cmd = TrackPopupMenu(menu, TpmReturnCmd | TpmNoNotify, pt.X, pt.Y, 0, _hwnd, 0);
        PostMessageW(_hwnd, 0, 0, 0);
        DestroyMenu(menu);
        if (cmd == ExitCommandId)
            ExitRequested?.Invoke(this, EventArgs.Empty);
    }

    private delegate nint WndProcDelegate(nint hwnd, uint msg, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSW
    {
        public uint style;
        public nint lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public int cbSize;
        public nint hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public nint hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public nint hBalloonIcon;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassW(ref WNDCLASSW lpWndClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowExW(uint dwExStyle, string lpClassName, string lpWindowName,
        uint dwStyle, int x, int y, int nWidth, int nHeight, nint hWndParent, nint hMenu, nint hInstance, nint lpParam);

    [DllImport("user32.dll")]
    private static extern nint DefWindowProcW(nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(nint hWnd);

    [DllImport("user32.dll")]
    private static extern nint CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(nint hMenu, uint uFlags, nint uIDNewItem, string lpNewItem);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenu(nint hMenu, uint uFlags, int x, int y, int nReserved, nint hWnd, nint prcRect);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(nint hMenu);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern nint LoadIconW(nint hInstance, nint lpIconName);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint hIcon);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconExW(string lpszFile, int nIconIndex, out nint phiconLarge, out nint phiconSmall, uint nIcons);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);
}
