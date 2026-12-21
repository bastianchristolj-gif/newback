using System;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;

namespace LightStart;

/// <summary>
/// Le verre de l'île : ce qu'il y a derrière elle, flouté et un peu plus coloré (la lumière traverse le verre),
/// avec sa luminosité pour choisir une teinte qui garde le texte lisible.
/// </summary>
internal sealed class IslandGlass
{
    public BitmapSource Image { get; }
    /// <summary>Luminosité moyenne, de 0 (noir) à 1 (blanc).</summary>
    public double Brightness { get; }
    private readonly int _hash;

    private IslandGlass(BitmapSource image, double brightness, int hash) => (Image, Brightness, _hash) = (image, brightness, hash);

    public bool SameAs(IslandGlass? other) => other != null && other._hash == _hash;

    /// <summary>
    /// Capture une zone de l'écran (pixels). L'île y est déjà affichée : sa place (<paramref name="self"/>, relative
    /// à la zone) est remplacée par le reflet de ce qui est juste en dessous, pour qu'elle ne se voie pas elle-même.
    /// </summary>
    public static IslandGlass? Capture(SD.Rectangle area, SD.Rectangle self, double scale, int blurRadius)
    {
        try
        {
            using var bmp = new SD.Bitmap(area.Width, area.Height, SDI.PixelFormat.Format32bppRgb);
            using (var g = SD.Graphics.FromImage(bmp))
                g.CopyFromScreen(area.X, area.Y, 0, 0, bmp.Size, SD.CopyPixelOperation.SourceCopy);
            Erase(bmp, self);
            return From(bmp, scale, blurRadius);
        }
        catch
        {
            return null; // écran verrouillé, session distante… : l'île garde son verre précédent
        }
    }

    internal static void Erase(SD.Bitmap bmp, SD.Rectangle self)
    {
        self.Intersect(new SD.Rectangle(0, 0, bmp.Width, bmp.Height));
        var below = new SD.Rectangle(self.X, self.Bottom, self.Width, Math.Min(self.Height, bmp.Height - self.Bottom));
        if (self.Width <= 0 || self.Height <= 0 || below.Height <= 0) return;
        using var strip = bmp.Clone(below, bmp.PixelFormat);
        strip.RotateFlip(SD.RotateFlipType.RotateNoneFlipY);
        using var g = SD.Graphics.FromImage(bmp);
        g.InterpolationMode = SD.Drawing2D.InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = SD.Drawing2D.PixelOffsetMode.Half;
        g.InterpolationMode = SD.Drawing2D.InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = SD.Drawing2D.PixelOffsetMode.Half;
        g.DrawImage(strip, self);
    }

    internal static IslandGlass From(SD.Bitmap bmp, double scale, int blurRadius)
    {
        var frosted = Glass.Frost(bmp, scale, blurRadius);
        int w = frosted.PixelWidth, h = frosted.PixelHeight, stride = w * 4;
        var px = new byte[stride * h];
        frosted.CopyPixels(px, stride, 0);

        double sum = 0;
        for (int i = 0; i < px.Length; i += 4) sum += 0.114 * px[i] + 0.587 * px[i + 1] + 0.299 * px[i + 2];
        var hash = new HashCode();
        hash.AddBytes(px);
        return new IslandGlass(frosted, sum / (w * h) / 255, hash.ToHashCode());
    }
}