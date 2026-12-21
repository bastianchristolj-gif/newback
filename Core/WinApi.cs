using System;
using System.Runtime.InteropServices;
using System.Text;

namespace LightStart;

/// <summary>Fonctions Windows pour la barre des tâches : fenêtres, processus, fond d'écran.</summary>
internal static class WinApi
{
    // ---- Fenêtres ------------------------------------------------------------------------
    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
    [DllImport("user32.dll")] public static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] public static extern int GetWindowTextLength(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hWnd, StringBuilder text, int max);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out Native.POINT pt);
    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int index);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong32(IntPtr hWnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int index, IntPtr value);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong32(IntPtr hWnd, int index, int value);
    [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")] private static extern IntPtr GetClassLongPtr64(IntPtr hWnd, int index);
    [DllImport("user32.dll", EntryPoint = "GetClassLongW")] private static extern uint GetClassLong32(IntPtr hWnd, int index);

    public static long GetWindowLong(IntPtr h, int index) =>
        IntPtr.Size == 8 ? GetWindowLongPtr64(h, index).ToInt64() : GetWindowLong32(h, index);

    public static void SetWindowLong(IntPtr h, int index, long value)
    {
        if (IntPtr.Size == 8) SetWindowLongPtr64(h, index, new IntPtr(value));
        else SetWindowLong32(h, index, (int)value);
    }

    public static IntPtr GetClassLong(IntPtr h, int index) =>
        IntPtr.Size == 8 ? GetClassLongPtr64(h, index) : new IntPtr(GetClassLong32(h, index));

    [DllImport("user32.dll")]
    public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam,
        uint flags, uint timeout, out IntPtr result);

    [DllImport("dwmapi.dll")]
    public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);

    public const int GWL_EXSTYLE = -20;
    public const long WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_EX_NOACTIVATE = 0x08000000;
    public const uint GW_OWNER = 4;
    public const int SW_HIDE = 0, SW_SHOWNA = 8, SW_RESTORE = 9, SW_MINIMIZE = 6;
    public const uint WM_CLOSE = 0x0010, WM_GETICON = 0x007F;

    /// <summary>Fenêtre « masquée » par Windows (bureaux virtuels, applis UWP suspendues…).</summary>
    public static bool IsCloaked(IntPtr h) =>
        DwmGetWindowAttribute(h, 14 /* DWMWA_CLOAKED */, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    public static string ClassName(IntPtr h)
    {
        var sb = new StringBuilder(128);
        GetClassName(h, sb, sb.Capacity);
        return sb.ToString();
    }

    public static string Title(IntPtr h)
    {
        int len = GetWindowTextLength(h);
        if (len <= 0) return "";
        var sb = new StringBuilder(len + 1);
        GetWindowText(h, sb, sb.Capacity);
        return sb.ToString();
    }

    // ---- Processus -----------------------------------------------------------------------
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref uint size);

    public static string ProcessPath(uint pid)
    {
        var h = OpenProcess(0x1000 /* QUERY_LIMITED_INFORMATION */, false, pid);
        if (h == IntPtr.Zero) return "";
        try
        {
            var sb = new StringBuilder(1024);
            uint size = (uint)sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : "";
        }
        finally
        {
            CloseHandle(h);
        }
    }

    // ---- Fond d'écran ----------------------------------------------------------------------
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SystemParametersInfo(uint action, uint param, StringBuilder value, uint winIni);

    public static string WallpaperPath()
    {
        var sb = new StringBuilder(520);
        return SystemParametersInfo(0x0073 /* SPI_GETDESKWALLPAPER */, (uint)sb.Capacity, sb, 0) ? sb.ToString() : "";
    }

    /// <summary>Fond d'écran de l'écran donné (Windows permet une image par écran), sinon le fond commun.</summary>
    public static string WallpaperPath(Native.RECT monitor)
    {
        try
        {
            var dw = (IDesktopWallpaper)new DesktopWallpaperClass();
            try
            {
                for (uint i = 0, n = dw.GetMonitorDevicePathCount(); i < n; i++)
                {
                    var id = dw.GetMonitorDevicePathAt(i);
                    Native.RECT r;
                    try { r = dw.GetMonitorRECT(id); }
                    catch { continue; } // écran débranché, encore connu de Windows
                    if (r.Left != monitor.Left || r.Top != monitor.Top) continue;
                    var path = dw.GetWallpaper(id);
                    if (!string.IsNullOrEmpty(path)) return path;
                }
            }
            finally { Marshal.ReleaseComObject(dw); }
        }
        catch
        {
            // interface absente : fond commun
        }
        return WallpaperPath();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SystemParametersInfoW")]
    private static extern bool SystemParametersInfoSet(uint action, uint param, string value, uint winIni);

    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWallpaper
    {
        // seulement les premiers éléments de l'interface, dans leur ordre
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorId, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorId);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetMonitorDevicePathAt(uint index);
        uint GetMonitorDevicePathCount();
        Native.RECT GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorId);
    }

    [ComImport, Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD")]
    private class DesktopWallpaperClass
    {
    }

    /// <summary>
    /// Change le fond d'écran. Par l'interface de Windows 10/11 (celle des Paramètres) : Windows passe
    /// d'un fond à l'autre en fondu. En secours, l'ancienne méthode (changement immédiat).
    /// </summary>
    public static bool SetWallpaper(string path)
    {
        if (!System.IO.File.Exists(path)) return false;
        try
        {
            var dw = (IDesktopWallpaper)new DesktopWallpaperClass();
            try { dw.SetWallpaper(null, path); }
            finally { Marshal.ReleaseComObject(dw); }
            return true;
        }
        catch
        {
            return SystemParametersInfoSet(0x0014 /* SPI_SETDESKWALLPAPER */, 0, path, 0x01 | 0x02 /* UPDATEINIFILE | SENDCHANGE */);
        }
    }

    // ---- Raccourcis clavier Windows (Win + lettre), ignorés par nos hooks ------------------
    public static void SendWinShortcut(ushort vk)
    {
        var m = InputHooks.Marker;
        var inputs = new[]
        {
            Native.Key(Native.VK_LWIN, false, m, extended: true), Native.Key(vk, false, m),
            Native.Key(vk, true, m), Native.Key(Native.VK_LWIN, true, m, extended: true),
        };
        Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Native.INPUT>());
    }
}
