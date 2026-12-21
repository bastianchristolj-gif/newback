using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;

namespace LightStart;

/// <summary>
/// Effet verre « maison » : juste avant d'afficher une fenêtre, on capture ce qu'il y a derrière,
/// puis l'image est floutée et teintée. Marche partout, même si la transparence de Windows est coupée.
/// </summary>
internal static class Glass
{
    /// <summary>Capture la zone de l'écran sous <paramref name="window"/> (encore cachée) dans <paramref name="target"/>.</summary>
    /// <remarks>L'image doit être dans un Canvas : elle déborde de la fenêtre pour que le flou ne « bave » pas sur les bords.</remarks>
    public static bool Capture(Window window, Image target, double extraTop = 0, double extraBottom = 0, int blurRadius = 46)
    {
        var dpi = VisualTreeHelper.GetDpi(window);
        double sx = dpi.DpiScaleX, sy = dpi.DpiScaleY;
        return Capture((int)Math.Round(window.Left * sx), (int)Math.Round(window.Top * sy),
            (int)Math.Ceiling(window.Width * sx), (int)Math.Ceiling(window.Height * sy), sx, sy, target, extraTop, extraBottom, blurRadius);
    }

    /// <summary>Capture une zone de l'écran (pixels) ; <paramref name="target"/> est placée par rapport à son coin haut gauche.</summary>
    public static bool Capture(int wl, int wt, int ww, int wh, double sx, double sy, Image target,
        double extraTop = 0, double extraBottom = 0, int blurRadius = 46)
    {
        try
        {
            int m = (int)(64 * sx);

            int vx = Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN);
            int vy = Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN);
            int vw = Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN);
            int vh = Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN);
            int cl = Math.Max(vx, wl - m), ct = Math.Max(vy, wt - m - (int)(extraTop * sy));
            int cr = Math.Min(vx + vw, wl + ww + m), cb = Math.Min(vy + vh, wt + wh + m + (int)(extraBottom * sy));
            if (cr - cl <= 0 || cb - ct <= 0) return false;

            using var bmp = new SD.Bitmap(cr - cl, cb - ct, SDI.PixelFormat.Format32bppRgb);
            using (var g = SD.Graphics.FromImage(bmp))
                g.CopyFromScreen(cl, ct, 0, 0, bmp.Size, SD.CopyPixelOperation.SourceCopy);

            target.Source = Frost(bmp, sx, blurRadius);
            target.Width = (cr - cl) / sx;
            target.Height = (cb - ct) / sy;
            Canvas.SetLeft(target, (cl - wl) / sx);
            Canvas.SetTop(target, (ct - wt) / sy);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Floute une capture d'écran.</summary>
    /// <remarks>
    /// Légèreté : image réduite au quart puis floutée UNE fois (au lieu d'un flou recalculé à chaque image
    /// affichée) ; agrandie à l'écran, elle reste douce. 16 fois moins de mémoire, presque pas de calcul ensuite.
    /// </remarks>
    public static BitmapSource Frost(SD.Bitmap bmp, double scale, int blurRadius)
    {
        const int Down = 4;
        int sw = Math.Max(1, (bmp.Width + Down - 1) / Down), sh = Math.Max(1, (bmp.Height + Down - 1) / Down);
        using var small = new SD.Bitmap(sw, sh, SDI.PixelFormat.Format32bppRgb);
        using (var g = SD.Graphics.FromImage(small))
        {
            g.InterpolationMode = SD.Drawing2D.InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = SD.Drawing2D.PixelOffsetMode.HighQuality;
            using var edges = new SDI.ImageAttributes();
            edges.SetWrapMode(SD.Drawing2D.WrapMode.TileFlipXY); // sinon les bords de l'image s'assombrissent
            g.DrawImage(bmp, new SD.Rectangle(0, 0, sw, sh), 0, 0, bmp.Width, bmp.Height, SD.GraphicsUnit.Pixel, edges);
        }

        IntPtr h = small.GetHbitmap();
        BitmapSource src;
        try
        {
            src = Imaging.CreateBitmapSourceFromHBitmap(h, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        }
        finally
        {
            Native.DeleteObject(h);
        }
        // rayon du flou de l'écran (pixels) → pixels de la petite image (3 passes en boîte ≈ gaussien)
        int r = Math.Max(1, (int)Math.Round(Math.Clamp(blurRadius, 10, 90) * scale / (3.0 * Down)));
        return Vivid(MemoryTrimmer.Blur(src, r));
    }

    /// <summary>
    /// Teinte du verre, épaissie juste ce qu'il faut selon ce qu'il y a derrière : du texte clair sur une page blanche
    /// (ou l'inverse) reste lisible, et le verre reste transparent partout ailleurs.
    /// </summary>
    internal static Color ReadableTint(Color tint, double behind, bool light)
    {
        double own = (0.299 * tint.R + 0.587 * tint.G + 0.114 * tint.B) / 255;
        double limit = light ? 0.74 : 0.2;
        bool wrong = light ? behind < limit : behind > limit;
        double alpha = wrong ? Math.Clamp((behind - limit) / (behind - own), 0, 1) : 0;
        return Color.FromArgb((byte)Math.Max(tint.A, Math.Round(alpha * 255)), tint.R, tint.G, tint.B);
    }

    /// <summary>Clarté moyenne d'une image : 0 = noir, 1 = blanc.</summary>
    internal static double Brightness(BitmapSource image)
    {
        var small = new FormatConvertedBitmap(new TransformedBitmap(image,
            new ScaleTransform(Math.Min(1, 32.0 / image.PixelWidth), Math.Min(1, 32.0 / image.PixelHeight))), PixelFormats.Bgr32, null, 0);
        int stride = small.PixelWidth * 4;
        var px = new byte[stride * small.PixelHeight];
        small.CopyPixels(px, stride, 0);
        double sum = 0;
        for (int i = 0; i < px.Length; i += 4) sum += 0.114 * px[i] + 0.587 * px[i + 1] + 0.299 * px[i + 2];
        return sum / (px.Length / 4) / 255;
    }

    /// <summary>Couleurs renforcées : un flou ternit, alors qu'un vrai verre laisse passer la lumière colorée.</summary>
    internal static BitmapSource Vivid(BitmapSource image)
    {
        const double Strength = 1.5;
        int w = image.PixelWidth, h = image.PixelHeight, stride = w * 4;
        var px = new byte[stride * h];
        image.CopyPixels(px, stride, 0);
        for (int i = 0; i < px.Length; i += 4)
        {
            double l = 0.114 * px[i] + 0.587 * px[i + 1] + 0.299 * px[i + 2];
            for (int c = 0; c < 3; c++) px[i + c] = (byte)Math.Clamp(l + (px[i + c] - l) * Strength, 0, 255);
        }
        var result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, stride);
        result.Freeze();
        return result;
    }

    /// <summary>Réglages DWM communs aux fenêtres vitrées (sans fond système, coins arrondis, sans animation Windows).</summary>
    public static void PrepareWindow(IntPtr hwnd, bool light)
    {
        if (hwnd == IntPtr.Zero) return;
        int build = Environment.OSVersion.Version.Build;
        var src = HwndSource.FromHwnd(hwnd);
        if (src?.CompositionTarget != null) src.CompositionTarget.BackgroundColor = Colors.Transparent;

        int dark = light ? 0 : 1;
        Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        int noTransition = 1; // sinon Windows ajoute son propre zoom/fondu → animation « double »
        Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_TRANSITIONS_FORCEDISABLED, ref noTransition, sizeof(int));
        if (build >= 22000)
        {
            int round = 2; // coins arrondis Windows 11
            Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        }
        if (build >= 22621)
        {
            int none = 1; // pas de Mica/acrylique système : le verre est dessiné par newback
            Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_SYSTEMBACKDROP_TYPE, ref none, sizeof(int));
        }
        if (build >= 17134) Native.SetAcrylic(hwnd, false, 0, 0, 0, 0);
    }
}
