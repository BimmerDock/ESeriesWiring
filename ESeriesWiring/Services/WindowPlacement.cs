using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ESeriesWiring.Services;

/// <summary>
/// Restores and saves the size and position of the main window, and makes sure it always fits the screen it is on:
/// never larger than the monitor's work area, never out of reach after a monitor was unplugged or the scaling changed.
/// </summary>
public static class WindowPlacement
{
    const double PreferredWidth = 1280;
    const double PreferredHeight = 840;

    /// <summary>Call before the window is shown.</summary>
    public static void Apply(Window window, WindowPlacementData? saved)
    {
        Rect work = SystemParameters.WorkArea;

        // Small screens (e.g. 1366×768 at 150 %) must never need more space than they have
        window.MinWidth = Math.Min(window.MinWidth, work.Width);
        window.MinHeight = Math.Min(window.MinHeight, work.Height);
        window.WindowStartupLocation = WindowStartupLocation.Manual;

        if (saved is { Width: > 0, Height: > 0 } && double.IsFinite(saved.Left) && double.IsFinite(saved.Top))
        {
            window.Left = saved.Left;
            window.Top = saved.Top;
            window.Width = Math.Max(window.MinWidth, saved.Width);
            window.Height = Math.Max(window.MinHeight, saved.Height);
        }
        else
        {
            CenterOnPrimary(window);
        }

        if (saved?.Maximized == true)
            window.WindowState = WindowState.Maximized;
    }

    /// <summary>Call from SourceInitialized: fixes a position or size that does not fit the monitor it ends up on.</summary>
    public static void EnsureOnScreen(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var rect))
            return;

        // The upper part of the window (the title bar) must be on a monitor, so the window can always be grabbed
        var grab = new RECT { Left = rect.Left + 40, Top = rect.Top, Right = Math.Max(rect.Left + 41, rect.Right - 40), Bottom = rect.Top + 32 };
        IntPtr monitor = MonitorFromRect(ref grab, MonitorDefaultToNull);
        if (monitor == IntPtr.Zero)
        {
            window.WindowState = WindowState.Normal;
            CenterOnPrimary(window);
            return;
        }

        var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info))
            return;
        var work = info.Work;

        int width = Math.Min(rect.Right - rect.Left, work.Right - work.Left);
        int height = Math.Min(rect.Bottom - rect.Top, work.Bottom - work.Top);
        int left = Math.Clamp(rect.Left, work.Left, work.Right - width);
        int top = Math.Clamp(rect.Top, work.Top, work.Bottom - height);

        if (width != rect.Right - rect.Left || height != rect.Bottom - rect.Top || left != rect.Left || top != rect.Top)
            SetWindowPos(hwnd, IntPtr.Zero, left, top, width, height, SwpNoZOrder | SwpNoActivate);
    }

    /// <summary>The placement to save: the normal (restored) bounds, plus whether the window is maximized.</summary>
    public static WindowPlacementData Capture(Window window)
    {
        Rect bounds = window.WindowState == WindowState.Normal
            ? new Rect(window.Left, window.Top, window.ActualWidth, window.ActualHeight)
            : window.RestoreBounds;
        return new WindowPlacementData
        {
            Left = bounds.Left,
            Top = bounds.Top,
            Width = bounds.Width,
            Height = bounds.Height,
            Maximized = window.WindowState == WindowState.Maximized,
        };
    }

    static void CenterOnPrimary(Window window)
    {
        Rect work = SystemParameters.WorkArea;
        window.Width = Math.Max(window.MinWidth, Math.Min(PreferredWidth, work.Width * 0.92));
        window.Height = Math.Max(window.MinHeight, Math.Min(PreferredHeight, work.Height * 0.92));
        window.Left = work.Left + (work.Width - window.Width) / 2;
        window.Top = work.Top + (work.Height - window.Height) / 2;
    }

    const uint MonitorDefaultToNull = 0;
    const uint SwpNoZOrder = 0x0004;
    const uint SwpNoActivate = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO
    {
        public int Size;
        public RECT Monitor;
        public RECT Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromRect(ref RECT rect, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
}
