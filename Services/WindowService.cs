using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LightStart;

/// <summary>Une fenêtre d'application ouverte.</summary>
internal sealed class AppWindow
{
    public IntPtr Hwnd { get; init; }
    public string Title { get; init; } = "";
    /// <summary>Exécutable de l'appli (pour les applis du Store : l'appli réelle, pas ApplicationFrameHost).</summary>
    public string ExePath { get; init; } = "";
    /// <summary>Identifiant d'appli Windows (applis empaquetées : Paramètres, Store, Photos…), sinon vide.</summary>
    public string AppId { get; init; } = "";
}

/// <summary>Liste, active, réduit et ferme les fenêtres des autres applications.</summary>
internal static class WindowService
{
    private static readonly Dictionary<uint, string> PathCache = new();
    private static readonly Dictionary<string, ImageSource?> IconCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Fenêtres qui apparaîtraient dans la barre des tâches de Windows.</summary>
    public static List<AppWindow> List()
    {
        var result = new List<AppWindow>();
        var shell = WinApi.GetShellWindow();
        uint me = (uint)Environment.ProcessId;

        WinApi.EnumWindows((h, _) =>
        {
            if (h == shell || !WinApi.IsWindowVisible(h)) return true;
            if (WinApi.GetWindow(h, WinApi.GW_OWNER) != IntPtr.Zero) return true;
            long ex = WinApi.GetWindowLong(h, WinApi.GWL_EXSTYLE);
            bool appWindow = (ex & WinApi.WS_EX_APPWINDOW) != 0;
            if (!appWindow && (ex & (WinApi.WS_EX_TOOLWINDOW | WinApi.WS_EX_NOACTIVATE)) != 0) return true;
            if (WinApi.IsCloaked(h)) return true;
            var title = WinApi.Title(h);
            if (title.Length == 0) return true;

            Native.GetWindowThreadProcessId(h, out uint pid);
            if (pid == me) return true;

            string path = ExeOf(pid);
            uint appPid = pid;
            // Applis du Store : la fenêtre appartient à ApplicationFrameHost, l'appli est dans une fenêtre enfant
            if (path.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
            {
                string inner = "";
                uint innerPid = 0;
                WinApi.EnumChildWindows(h, (c, _) =>
                {
                    Native.GetWindowThreadProcessId(c, out uint cpid);
                    if (cpid != pid) { inner = ExeOf(cpid); innerPid = cpid; return false; }
                    return true;
                }, IntPtr.Zero);
                if (inner.Length > 0) { path = inner; appPid = innerPid; }
                else
                {
                    // Cadre vide : l'appli a été fermée (Windows garde parfois le cadre un instant) → ignoré,
                    // comme le fait la barre de Windows. Exception : une appli du Store RÉDUITE perd aussi sa
                    // fenêtre intérieure ; on la garde, avec son identifiant lu sur la fenêtre elle-même.
                    if (!WinApi.IsIconic(h)) return true;
                    var frameId = WindowAppId(h);
                    if (frameId.Length == 0) return true;
                    result.Add(new AppWindow { Hwnd = h, Title = title, ExePath = path, AppId = frameId });
                    return true;
                }
            }

            result.Add(new AppWindow { Hwnd = h, Title = title, ExePath = path, AppId = AppIdOf(appPid) });
            return true;
        }, IntPtr.Zero);

        if (PathCache.Count > 500) PathCache.Clear();
        return result;
    }

    private static string ExeOf(uint pid)
    {
        if (PathCache.TryGetValue(pid, out var p)) return p;
        p = WinApi.ProcessPath(pid);
        PathCache[pid] = p;
        return p;
    }

    // ---- identifiant d'appli (applis empaquetées) ----
    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr h);
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int GetApplicationUserModelId(IntPtr process, ref uint length, System.Text.StringBuilder? id);

    private static readonly Dictionary<uint, string> AppIdCache = new();

    // ---- identifiant d'appli posé sur la fenêtre (propriété « System.AppUserModel.ID ») ----
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct PROPERTYKEY { public Guid fmtid; public uint pid; }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)]
    private struct PROPVARIANT
    {
        [System.Runtime.InteropServices.FieldOffset(0)] public ushort vt;
        [System.Runtime.InteropServices.FieldOffset(8)] public IntPtr ptr;
        [System.Runtime.InteropServices.FieldOffset(16)] public IntPtr pad;
    }

    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),
     System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PROPERTYKEY key);
        void GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid iid,
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Interface)] out IPropertyStore store);
    [System.Runtime.InteropServices.DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PROPVARIANT pv);

    private static string WindowAppId(IntPtr h)
    {
        try
        {
            var iid = new Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
            if (SHGetPropertyStoreForWindow(h, ref iid, out var store) != 0 || store == null) return "";
            try
            {
                var key = new PROPERTYKEY { fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), pid = 5 };
                store.GetValue(ref key, out var pv);
                string id = pv.vt == 31 /* VT_LPWSTR */ ? System.Runtime.InteropServices.Marshal.PtrToStringUni(pv.ptr) ?? "" : "";
                PropVariantClear(ref pv);
                return id;
            }
            finally
            {
                System.Runtime.InteropServices.Marshal.ReleaseComObject(store);
            }
        }
        catch
        {
            return "";
        }
    }

    /// <summary>« windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel » pour Paramètres, etc.</summary>
    private static string AppIdOf(uint pid)
    {
        if (AppIdCache.TryGetValue(pid, out var cached)) return cached;
        string id = "";
        var h = OpenProcess(0x1000 /* QUERY_LIMITED_INFORMATION */, false, pid);
        if (h != IntPtr.Zero)
        {
            try
            {
                uint len = 256;
                var sb = new System.Text.StringBuilder((int)len);
                if (GetApplicationUserModelId(h, ref len, sb) == 0) id = sb.ToString(); // 0 = succès (appli empaquetée)
            }
            finally
            {
                CloseHandle(h);
            }
        }
        if (AppIdCache.Count > 500) AppIdCache.Clear();
        AppIdCache[pid] = id;
        return id;
    }

    /// <summary>
    /// Icône de l'appli. Applis empaquetées (Paramètres, Store, Photos…) : le logo actuel de leur paquet,
    /// comme Windows 11 (l'exécutable garde parfois l'ancienne icône de Windows 10). Sinon celle de l'exécutable,
    /// sinon celle de la fenêtre.
    /// </summary>
    public static ImageSource? IconFor(AppWindow w)
    {
        if (w.AppId.Length > 0)
        {
            if (!IconCache.TryGetValue("app:" + w.AppId, out var logo))
            {
                var entry = ((App)Application.Current).Apps.FirstOrDefault(a => string.Equals(a.ParsingName, w.AppId, StringComparison.OrdinalIgnoreCase));
                logo = entry?.Icon ?? IconLoader.Get("shell:AppsFolder\\" + w.AppId);
                if (logo != null) IconCache["app:" + w.AppId] = logo;
            }
            if (logo != null) return logo;
        }
        if (w.ExePath.Length > 0 && !w.ExePath.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase))
        {
            if (!IconCache.TryGetValue(w.ExePath, out var cached))
            {
                cached = IconLoader.Get(w.ExePath);
                IconCache[w.ExePath] = cached;
            }
            if (cached != null) return cached;
        }
        return WindowIcon(w.Hwnd);
    }

    private static ImageSource? WindowIcon(IntPtr h)
    {
        try
        {
            WinApi.SendMessageTimeout(h, WinApi.WM_GETICON, new IntPtr(1) /* ICON_BIG */, IntPtr.Zero, 0x2, 60, out var icon);
            if (icon == IntPtr.Zero) WinApi.SendMessageTimeout(h, WinApi.WM_GETICON, new IntPtr(2), IntPtr.Zero, 0x2, 60, out icon);
            if (icon == IntPtr.Zero) icon = WinApi.GetClassLong(h, -14 /* GCLP_HICON */);
            if (icon == IntPtr.Zero) return null;
            var src = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Nom lisible de l'appli (description du .exe, sinon son nom).</summary>
    private static readonly Dictionary<string, string> NameCache = new(StringComparer.OrdinalIgnoreCase);

    public static string AppName(string exePath, string fallback)
    {
        if (exePath.Length == 0) return fallback;
        if (NameCache.TryGetValue(exePath, out var cached)) return cached;
        var name = ReadAppName(exePath, fallback);
        NameCache[exePath] = name;
        return name;
    }

    private static string ReadAppName(string exePath, string fallback)
    {
        try
        {
            if (File.Exists(exePath))
            {
                var d = System.Diagnostics.FileVersionInfo.GetVersionInfo(exePath).FileDescription;
                if (!string.IsNullOrWhiteSpace(d)) return d.Trim();
                return Path.GetFileNameWithoutExtension(exePath);
            }
        }
        catch { }
        return fallback;
    }

    public static void Activate(IntPtr h)
    {
        if (WinApi.IsIconic(h)) WinApi.ShowWindow(h, WinApi.SW_RESTORE);
        Native.ForceForeground(h);
    }

    public static void Minimize(IntPtr h) => WinApi.ShowWindow(h, WinApi.SW_MINIMIZE);

    public static void Close(IntPtr h) => WinApi.PostMessage(h, WinApi.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);

    /// <summary>Programmes qui affichent des calques plein écran sans être des jeux ou des vidéos.</summary>
    private static readonly string[] OverlayProcesses =
    {
        "ScreenClippingHost", "SnippingTool", "ScreenSketch", "ShellExperienceHost", "ShellHost",
        "StartMenuExperienceHost", "SearchHost", "SearchApp", "LockApp", "ShareX", "Greenshot", "Lightshot",
        "explorer", "LightStart", "newback",
    };

    /// <summary>Une fenêtre vue d'en haut : sa place, et si elle reste toujours au premier plan.</summary>
    internal readonly record struct Seen(Native.RECT Rect, bool Topmost, bool Framed);

    /// <summary>
    /// Un jeu ou une vidéo occupe-t-il cet écran ? Regarde la pile des fenêtres de cet écran, pas seulement celle au
    /// premier plan : une vidéo en plein écran sur le 2e écran garde sa place pendant qu'on travaille sur le premier.
    /// </summary>
    public static bool FullscreenOn(ScreenInfo screen)
    {
        var stack = new List<Seen>();
        var shell = WinApi.GetShellWindow();
        uint me = (uint)Environment.ProcessId;
        WinApi.EnumWindows((h, _) => // du dessus vers le dessous
        {
            if (h == shell || !WinApi.IsWindowVisible(h) || WinApi.IsIconic(h) || !Native.GetWindowRect(h, out var r)) return true;
            if (r.IsEmpty || !Overlaps(r, screen.Bounds)) return true;
            long ex = WinApi.GetWindowLong(h, WinApi.GWL_EXSTYLE);
            if ((ex & (WinApi.WS_EX_TOOLWINDOW | 0x20 /* TRANSPARENT */ | WinApi.WS_EX_NOACTIVATE)) != 0) return true;
            // bureau, barres, calques système (capture d'écran, menus du shell, écran de verrouillage…)
            if (WinApi.ClassName(h) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow"
                or "XamlExplorerHostIslandWindow" or "ForegroundStaging" or "MultitaskingViewFrame" or "TaskSwitcherWnd") return true;
            if (WinApi.IsCloaked(h)) return true;
            Native.GetWindowThreadProcessId(h, out uint pid);
            if (pid == me) return true;
            var exe = Path.GetFileNameWithoutExtension(ExeOf(pid));
            bool explorer = exe.Equals("explorer", StringComparison.OrdinalIgnoreCase); // ses fenêtres comptent, mais jamais en plein écran
            if (!explorer && Array.Exists(OverlayProcesses, p => p.Equals(exe, StringComparison.OrdinalIgnoreCase))) return true;
            bool framed = explorer || (WinApi.GetWindowLong(h, -16 /* GWL_STYLE */) & 0x00C00000) == 0x00C00000; // barre de titre
            stack.Add(new Seen(r, (ex & 0x8 /* TOPMOST */) != 0, framed));
            return stack.Count < 40;
        }, IntPtr.Zero);
        return IsCovered(stack, screen.Bounds);
    }

    private static bool Overlaps(Native.RECT a, Native.RECT b) =>
        a.Left < b.Right && a.Right > b.Left && a.Top < b.Bottom && a.Bottom > b.Top;

    /// <summary>
    /// La première fenêtre « normale » en partant du dessus couvre-t-elle tout l'écran ? Les petites fenêtres toujours
    /// au premier plan (image dans l'image, micro…) ne comptent pas. Une fenêtre agrandie avec sa barre de titre
    /// n'est pas du plein écran, même si la barre de Windows se masque toute seule.
    /// </summary>
    internal static bool IsCovered(IEnumerable<Seen> stack, Native.RECT screen)
    {
        foreach (var w in stack)
        {
            bool covers = w.Rect.Left <= screen.Left && w.Rect.Top <= screen.Top && w.Rect.Right >= screen.Right && w.Rect.Bottom >= screen.Bottom;
            if (covers && !w.Framed) return true;
            if (!w.Topmost) return false;
        }
        return false;
    }
}