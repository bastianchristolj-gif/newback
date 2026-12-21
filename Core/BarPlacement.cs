namespace LightStart;

/// <summary>Calcule la place de la barre newback, en pixels, à partir de celle de Windows. Sans appel à Windows.</summary>
internal static class BarPlacement
{
    /// <param name="native">Barre de Windows (peut être vide si Explorer redémarre).</param>
    /// <param name="monitor">Écran complet.</param>
    /// <param name="scale">Pixels par unité (1,5 pour un écran à 150 %).</param>
    public static Native.RECT Strip(Native.RECT native, Native.RECT monitor, double scale)
    {
        int w = native.Right - native.Left, h = native.Bottom - native.Top;
        if (!native.IsEmpty && w > h)
        {
            // Masquage automatique : Windows range sa barre hors de l'écran, il ne faut pas l'y suivre
            if (native.Bottom > monitor.Bottom) { native.Bottom = monitor.Bottom; native.Top = monitor.Bottom - h; }
            if (native.Top < monitor.Top) { native.Top = monitor.Top; native.Bottom = monitor.Top + h; }
            return native;
        }
        return new Native.RECT { Left = monitor.Left, Right = monitor.Right, Bottom = monitor.Bottom, Top = monitor.Bottom - (int)(48 * scale) };
    }
}