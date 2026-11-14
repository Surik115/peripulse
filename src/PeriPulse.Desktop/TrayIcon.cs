using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace PeriPulse.Desktop;

// Owns one Shell icon. Use a hidden top-level window to receive TaskbarCreated after Explorer restarts.
internal sealed class TrayIcon : IDisposable
{
    private const int Callback = 0x8001;
    private const uint Add = 0, Modify = 1, Delete = 2, SetFocus = 3, SetVersion = 4;
    private const uint IconFlags = 0x01 | 0x02 | 0x04; // Message, icon and accessible name; no system tooltip.
    private const uint OpenCommand = 1, RefreshCommand = 2, ExitCommand = 3;
    private const int SmallIconWidthMetric = 49;
    private readonly HwndSource _source;
    private readonly int _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly DispatcherTimer _hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly nint _applicationIcon;
    private long _hoverSince;
    private bool _hovering;
    private bool _menuOpen;
    private bool _disposed;

    public TrayIcon()
    {
        // The managed entry assembly carries the same icon as the apphost, even under dotnet run.
        _ = SHDefExtractIcon(typeof(TrayIcon).Assembly.Location, 0, 0, out _applicationIcon, 0,
            (uint)GetSystemMetrics(SmallIconWidthMetric));
        _source = new HwndSource(new HwndSourceParameters("PeriPulse.Tray") { WindowStyle = unchecked((int)0x80000000) });
        _source.AddHook(WndProc);
        _hoverTimer.Tick += (_, _) => CheckHover();
        IsAvailable = RegisterIcon();
    }

    public bool IsAvailable { get; private set; }
    public bool CanRefresh { get; set; } = true;
    public event Action? OpenRequested;
    public event Action? RefreshRequested;
    public event Action? ExitRequested;
    public event Action<Rectangle>? HoverStarted;
    public event Action? HoverEnded;
    public event Action? AvailabilityChanged;

    private Rectangle? GetBounds()
    {
        var identifier = new IconIdentifier
        {
            Size = Marshal.SizeOf<IconIdentifier>(), Window = _source.Handle, Id = 1
        };
        return Shell_NotifyIconGetRect(in identifier, out var rect) == 0 && rect.Right > rect.Left && rect.Bottom > rect.Top
            ? Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom)
            : null;
    }

    public void NotifyLowBattery(string message) => Send(Modify, new IconData
    {
        Flags = 0x10, InfoTitle = "Низкий заряд PeriPulse", Info = message, InfoFlags = 2
    });

    private bool RegisterIcon()
    {
        nint icon = _applicationIcon != 0 ? _applicationIcon : LoadIcon(0, 32512);
        if (!Send(Add, new IconData { Flags = IconFlags, Icon = icon, Tip = "PeriPulse" }))
            return false;

        if (Send(SetVersion, new IconData { Version = 4 }))
            return true;

        Send(Delete);
        return false;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _hoverTimer.Stop();
        Send(Delete);
        IsAvailable = false;
        _source.Dispose();
        if (_applicationIcon != 0)
            _ = DestroyIcon(_applicationIcon);
    }

    private nint WndProc(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == _taskbarCreated)
        {
            EndHover();
            Send(Delete);
            IsAvailable = RegisterIcon();
            AvailabilityChanged?.Invoke();
        }
        if (message != Callback || ((long)lParam >> 16 & 0xffff) != 1)
            return 0;

        handled = true;
        switch ((int)lParam & 0xffff)
        {
            case 0x0202: // WM_LBUTTONUP
            case 0x0400: // NIN_SELECT
            case 0x0401: // NIN_KEYSELECT
                EndHover();
                OpenRequested?.Invoke();
                break;
            case 0x007B: // WM_CONTEXTMENU
                EndHover();
                ShowMenu();
                break;
            case 0x0200 when !_menuOpen: // WM_MOUSEMOVE; some Windows 11 shells omit NIN_POPUPOPEN.
                if (!_hoverTimer.IsEnabled)
                {
                    _hoverSince = Environment.TickCount64;
                    _hoverTimer.Start();
                }
                break;
            case 0x0406 when !_menuOpen: // NIN_POPUPOPEN
                CheckHover(shellReady: true);
                break;
            case 0x0407: // NIN_POPUPCLOSE
                EndHover();
                break;
        }
        return 0;
    }

    private void CheckHover(bool shellReady = false)
    {
        if (!GetCursorPos(out var cursor) || GetBounds() is not { } icon || !icon.Contains(cursor.X, cursor.Y))
        {
            EndHover();
            return;
        }

        if (!_hovering && (shellReady || Environment.TickCount64 - _hoverSince >= 350))
        {
            _hovering = true;
            _hoverTimer.Start(); // Detect leaving even if Windows omits NIN_POPUPCLOSE.
            HoverStarted?.Invoke(icon);
        }
    }

    private void EndHover()
    {
        _hoverTimer.Stop();
        if (!_hovering)
            return;
        _hovering = false;
        HoverEnded?.Invoke();
    }

    private void ShowMenu()
    {
        if (_menuOpen)
            return;
        nint menu = CreatePopupMenu();
        if (menu == 0)
            return;

        uint command;
        _menuOpen = true;
        try
        {
            _ = AppendMenu(menu, 0, OpenCommand, "Открыть PeriPulse");
            _ = AppendMenu(menu, CanRefresh ? 0u : 0x01u, RefreshCommand, "Обновить заряд");
            _ = AppendMenu(menu, 0x0800, 0, null);
            _ = AppendMenu(menu, 0, ExitCommand, "Выход");
            _ = GetCursorPos(out var cursor);
            if (GetBounds() is { } icon && !icon.Contains(cursor.X, cursor.Y))
                cursor = new NativePoint { X = icon.Left + icon.Width / 2, Y = icon.Top + icon.Height / 2 };

            // The Shell requires a foreground owner and a posted message to dismiss the menu on outside clicks.
            _ = SetForegroundWindow(_source.Handle);
            command = TrackPopupMenuEx(menu, 0x0100 | 0x0080 | 0x0002, cursor.X, cursor.Y, _source.Handle, 0);
            _ = PostMessage(_source.Handle, 0, 0, 0);
        }
        finally
        {
            _ = DestroyMenu(menu);
            _menuOpen = false;
        }

        switch (command)
        {
            case OpenCommand: OpenRequested?.Invoke(); break;
            case RefreshCommand: Send(SetFocus); RefreshRequested?.Invoke(); break;
            case ExitCommand: ExitRequested?.Invoke(); break;
            default: Send(SetFocus); break;
        }
    }

    private bool Send(uint command, IconData data = default)
    {
        data.Size = Marshal.SizeOf<IconData>();
        data.Window = _source.Handle;
        data.Id = 1;
        data.CallbackMessage = Callback;
        return Shell_NotifyIcon(command, ref data);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct IconData
    {
        public int Size;
        public nint Window;
        public uint Id, Flags, CallbackMessage;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string? Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string? Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string? InfoTitle;
        public uint InfoFlags;
        public Guid Item;
        public nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconIdentifier { public int Size; public nint Window; public uint Id; public Guid Item; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [DllImport("shell32", EntryPoint = "Shell_NotifyIconW")]
    private static extern bool Shell_NotifyIcon(uint command, ref IconData data);
    [DllImport("shell32")]
    private static extern int Shell_NotifyIconGetRect(in IconIdentifier identifier, out NativeRect rect);
    [DllImport("shell32", EntryPoint = "SHDefExtractIconW", CharSet = CharSet.Unicode)]
    private static extern int SHDefExtractIcon(string path, int index, uint flags, out nint largeIcon, nint smallIcon, uint size);
    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string name);
    [DllImport("user32", EntryPoint = "LoadIconW")]
    private static extern nint LoadIcon(nint instance, nint resource);
    [DllImport("user32")]
    private static extern bool DestroyIcon(nint icon);
    [DllImport("user32")]
    private static extern int GetSystemMetrics(int index);
    [DllImport("user32")]
    private static extern nint CreatePopupMenu();
    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenu(nint menu, uint flags, nuint id, string? text);
    [DllImport("user32")]
    private static extern bool DestroyMenu(nint menu);
    [DllImport("user32")]
    private static extern uint TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint parameters);
    [DllImport("user32")]
    private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(nint window, int message, nint wParam, nint lParam);
    [DllImport("user32")]
    private static extern bool GetCursorPos(out NativePoint point);
}
