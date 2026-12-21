using System;
using System.Collections.Generic;

namespace LightStart;

/// <summary>
/// Cache / réaffiche les barres des tâches de Windows (une par écran).
/// L'espace qu'elles réservent en bas de l'écran reste réservé : la barre newback s'y place,
/// et les fenêtres agrandies ne passent pas dessous.
/// </summary>
internal static class NativeTaskbar
{
    public static IntPtr Main => Native.FindWindow("Shell_TrayWnd", null);

    /// <summary>Barres des autres écrans (il n'y en a que si l'option de Windows est activée).</summary>
    public static List<IntPtr> Secondaries()
    {
        var list = new List<IntPtr>();
        var h = IntPtr.Zero;
        while ((h = Native.FindWindowEx(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero) list.Add(h);
        return list;
    }

    /// <summary>Position d'une barre de Windows (pixels écran), même cachée.</summary>
    public static Native.RECT BoundsOf(IntPtr h) => h != IntPtr.Zero && Native.GetWindowRect(h, out var r) ? r : default;

    /// <param name="everywhere">Aussi sur les autres écrans ; sinon celles-ci restent à Windows.</param>
    public static void Hide(bool everywhere)
    {
        Set(Main, false);
        foreach (var h in Secondaries()) Set(h, !everywhere);
    }

    public static void Show()
    {
        Set(Main, true);
        foreach (var h in Secondaries()) Set(h, true);
    }

    private static void Set(IntPtr h, bool visible)
    {
        if (h != IntPtr.Zero && WinApi.IsWindowVisible(h) != visible)
            WinApi.ShowWindow(h, visible ? WinApi.SW_SHOWNA : WinApi.SW_HIDE);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool SystemParametersInfo(uint action, uint param, ref Native.RECT rect, uint winIni);

    private const uint SPI_SETWORKAREA = 0x002F, SPI_GETWORKAREA = 0x0030, SPIF_SENDCHANGE = 0x2;

    /// <summary>
    /// Une fois au démarrage : si la zone de travail s'arrête juste au-dessus de la barre (espace de quelques
    /// pixels laissé par une version précédente), on la remet collée à la barre, comme Windows.
    /// </summary>
    public static void RepairWorkArea()
    {
        var bar = BoundsOf(Main);
        int screenH = Native.GetSystemMetrics(1);
        if (bar.Bottom - bar.Top <= 0 || bar.Top < screenH / 2) return;
        var wa = new Native.RECT();
        if (!SystemParametersInfo(SPI_GETWORKAREA, 0, ref wa, 0)) return;
        int gap = bar.Top - wa.Bottom;
        if (gap <= 0 || gap > 16) return; // déjà normale, ou réglée par autre chose
        wa.Bottom = bar.Top;
        SystemParametersInfo(SPI_SETWORKAREA, 0, ref wa, SPIF_SENDCHANGE);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);

    /// <summary>
    /// Au démarrage : si une ancienne version de LightStart a laissé la barre de Windows transparente,
    /// on lui rend son opacité et ses clics.
    /// </summary>
    public static void RepairAppearance()
    {
        var h = Main;
        if (h == IntPtr.Zero) return;
        long ex = WinApi.GetWindowLong(h, WinApi.GWL_EXSTYLE);
        if ((ex & 0x80000) == 0) return; // pas transparente
        SetLayeredWindowAttributes(h, 0, 255, 2);
        WinApi.SetWindowLong(h, WinApi.GWL_EXSTYLE, ex & ~0x80000L & ~0x20L);
    }
}