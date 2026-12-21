using System;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;

namespace LightStart;

/// <summary>
/// Verre des fenêtres qui restent affichées (barre des tâches, réglages) : le fond d'écran, flouté et ravivé.
/// Il est calculé une fois ; ensuite ce n'est plus qu'une petite image fixe, sans effet permanent.
/// </summary>
internal static class WallpaperGlass
{
    /// <param name="Place">Où poser l'image, par rapport au coin de la zone demandée.</param>
    internal sealed record Piece(BitmapSource Image, Rect Place, double Brightness);

    /// <summary>Identifie ce que <see cref="Under"/> donnerait : même clé, rien à recalculer.</summary>
    public static string Key(ScreenInfo screen, Rect area)
    {
        var path = WinApi.WallpaperPath(screen.Bounds);
        long time = File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks : 0;
        return $"{path}|{time}|{screen.BoundsDip}|{area}";
    }

    /// <summary>Le fond d'écran situé sous <paramref name="area"/> (unités WPF), null s'il n'y a pas d'image.</summary>
    public static Piece? Under(ScreenInfo screen, Rect area, int decodeWidth, int radius)
    {
        try
        {
            var path = WinApi.WallpaperPath(screen.Bounds);
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            var bi = new BitmapImage(); // basse résolution : il est flouté de toute façon
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bi.UriSource = new Uri(path);
            bi.DecodePixelWidth = decodeWidth;
            bi.EndInit();
            bi.Freeze();
            return Crop(bi, screen.BoundsDip, area, radius);
        }
        catch
        {
            return null;
        }
    }

    internal static Piece Crop(BitmapSource wall, Rect screen, Rect area, int radius)
    {
        // Même cadrage que Windows (« Remplir ») sur cet écran
        double x = area.Left - screen.Left, y = area.Top - screen.Top;
        double iw = wall.PixelWidth, ih = wall.PixelHeight;
        double k = Math.Max(screen.Width / iw, screen.Height / ih); // unités WPF par pixel de l'image
        double ox = (screen.Width - iw * k) / 2, oy = (screen.Height - ih * k) / 2;

        const double margin = 32; // le flou a besoin de ce qui déborde un peu
        int x0 = (int)Math.Clamp(Math.Floor((x - margin - ox) / k), 0, iw - 1);
        int y0 = (int)Math.Clamp(Math.Floor((y - margin - oy) / k), 0, ih - 1);
        int x1 = (int)Math.Clamp(Math.Ceiling((x + area.Width + margin - ox) / k), x0 + 1, iw);
        int y1 = (int)Math.Clamp(Math.Ceiling((y + area.Height + margin - oy) / k), y0 + 1, ih);
        var image = Glass.Vivid(MemoryTrimmer.Blur(new CroppedBitmap(wall, new Int32Rect(x0, y0, x1 - x0, y1 - y0)), radius));
        return new Piece(image, new Rect(ox + x0 * k - x, oy + y0 * k - y, (x1 - x0) * k, (y1 - y0) * k), Glass.Brightness(image));
    }
}