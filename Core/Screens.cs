using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;

namespace LightStart;

/// <summary>Un écran : tailles en pixels, et en unités WPF pour y placer une fenêtre.</summary>
internal sealed record ScreenInfo(IntPtr Handle, Native.RECT Bounds, Native.RECT Work, double Scale, bool Primary)
{
    public Rect BoundsDip => Dip(Bounds);
    public Rect WorkDip => Dip(Work);
    private Rect Dip(Native.RECT r) => new(r.Left / Scale, r.Top / Scale, (r.Right - r.Left) / Scale, (r.Bottom - r.Top) / Scale);
}

/// <summary>Écrans branchés à l'ordinateur.</summary>
internal static class Screens
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO { public int cbSize; public Native.RECT rcMonitor, rcWork; public uint dwFlags; }

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Native.POINT pt, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

    public static ScreenInfo Primary => Describe(MonitorFromPoint(default, 1 /* DEFAULTTOPRIMARY */));
    public static ScreenInfo Of(IntPtr hwnd) => hwnd == IntPtr.Zero ? Primary : Describe(MonitorFromWindow(hwnd, 2 /* DEFAULTTONEAREST */));
    public static ScreenInfo At(int x, int y) => Describe(MonitorFromPoint(new Native.POINT { X = x, Y = y }, 2));

    private static ScreenInfo Describe(IntPtr monitor)
    {
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(monitor, ref mi);
        double scale = GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 && dpi > 0 ? dpi / 96.0 : 1;
        return new ScreenInfo(monitor, mi.rcMonitor, mi.rcWork, scale, (mi.dwFlags & 1) != 0);
    }

    /// <summary>Amène une fenêtre (encore cachée) sur un écran : WPF prend alors l'échelle de cet écran.</summary>
    public static void MoveTo(IntPtr hwnd, ScreenInfo screen)
    {
        if (hwnd == IntPtr.Zero || MonitorFromWindow(hwnd, 2) == screen.Handle) return;
        WinApi.SetWindowPos(hwnd, IntPtr.Zero, screen.Work.Left + 8, screen.Work.Top + 8, 0, 0,
            0x0001 /* NOSIZE */ | 0x0004 /* NOZORDER */ | 0x0010 /* NOACTIVATE */);
    }
}