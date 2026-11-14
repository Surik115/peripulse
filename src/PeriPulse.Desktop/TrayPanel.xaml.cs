using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace PeriPulse.Desktop;

public partial class TrayPanel : Window
{
    private readonly System.Drawing.Size _preferredSize;

    internal TrayPanel()
    {
        InitializeComponent();
        _preferredSize = new System.Drawing.Size((int)Width, (int)Height);
    }

    internal void Render(IReadOnlyList<DeviceCard> cards) => Cards.ItemsSource = cards;

    internal void ShowBy(Rectangle icon)
    {
        var center = new NativePoint { X = icon.Left + icon.Width / 2, Y = icon.Top + icon.Height / 2 };
        var monitor = MonitorFromPoint(center, 2); // nearest monitor
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info))
            return;

        ShowWithin(icon, Rectangle.FromLTRB(info.Work.Left, info.Work.Top, info.Work.Right, info.Work.Bottom));
    }

    internal void ShowWithin(Rectangle icon, Rectangle work)
    {
        if (work.Width <= 0 || work.Height <= 0)
            return;

        nint handle = new WindowInteropHelper(this).EnsureHandle();
        // Move the hidden HWND onto the target monitor before asking Windows for its DPI.
        const uint noActivate = 0x0010, keepSize = 0x0001, keepZOrder = 0x0004;
        if (!IsVisible && !SetWindowPos(handle, 0, work.Left, work.Top, 0, 0, noActivate | keepSize | keepZOrder))
            return;

        int dpi = (int)GetDpiForWindow(handle);
        if (dpi == 0)
            return;

        var bounds = TrayPlacement.Place(icon, work, _preferredSize, dpi);
        // Keep WPF layout and the native window in sync. The Shell uses physical pixels.
        Width = bounds.Width * 96.0 / dpi;
        Height = bounds.Height * 96.0 / dpi;
        if (!SetWindowPos(handle, 0, bounds.X, bounds.Y, bounds.Width, bounds.Height, noActivate | keepZOrder))
            return;
        if (!IsVisible)
            Show();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(DoNotActivate);
    }

    private static nint DoNotActivate(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x0021) // WM_MOUSEACTIVATE
        {
            handled = true;
            return 4; // MA_NOACTIVATEANDEAT
        }
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public uint Flags; }

    [DllImport("user32")]
    private static extern nint MonitorFromPoint(NativePoint point, uint flags);
    [DllImport("user32", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32")]
    private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
