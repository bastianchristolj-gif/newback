using System;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace LightStart;

/// <summary>
/// Légèreté : rend la mémoire inutilisée à Windows (après la fermeture d'un panneau, et régulièrement),
/// et petit flou logiciel pour les images de fond (au lieu d'un effet GPU permanent).
/// </summary>
internal static class MemoryTrimmer
{
    private static readonly DispatcherTimer Pending = new() { Interval = TimeSpan.FromSeconds(4) };
    private static readonly DispatcherTimer Periodic = new() { Interval = TimeSpan.FromMinutes(10) };
    private static long _afterTrim;

    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);

    static MemoryTrimmer()
    {
        Pending.Tick += (_, _) => { Pending.Stop(); TrimNow(releaseWorkingSet: true); }; // panneau fermé : mémoire rendue à Windows
        // rien de neuf en mémoire : la nettoyer coûterait plus que ça ne rapporte
        Periodic.Tick += (_, _) => { if (GC.GetTotalMemory(false) > _afterTrim + 6_000_000) TrimNow(releaseWorkingSet: true); };
    }

    public static void StartPeriodic()
    {
        Periodic.Start();
        Schedule(); // une fois le démarrage terminé
    }

    /// <summary>Demande un nettoyage dans quelques secondes (regroupe les demandes rapprochées).</summary>
    public static void Schedule()
    {
        Pending.Stop();
        Pending.Start();
    }

    private static void TrimNow(bool releaseWorkingSet)
    {
        try
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            _afterTrim = GC.GetTotalMemory(false);
            // Mémoire active rendue à Windows (elle revient à la demande, page par page)
            if (releaseWorkingSet) SetProcessWorkingSetSize(GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1));
        }
        catch
        {
            // sans importance
        }
    }

    /// <summary>Flou rapide (3 passes de flou en boîte ≈ gaussien) sur une petite image BGRA.</summary>
    public static BitmapSource Blur(BitmapSource source, int radius)
    {
        var bgra = new FormatConvertedBitmap(source, System.Windows.Media.PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4;
        var px = new byte[stride * h];
        bgra.CopyPixels(px, stride, 0);
        var tmp = new byte[px.Length];
        for (int pass = 0; pass < 3; pass++)
        {
            BoxPass(px, tmp, w, h, radius, horizontal: true);
            BoxPass(tmp, px, w, h, radius, horizontal: false);
        }
        var result = BitmapSource.Create(w, h, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, stride);
        result.Freeze();
        return result;
    }

    private static void BoxPass(byte[] src, byte[] dst, int w, int h, int r, bool horizontal)
    {
        int lines = horizontal ? h : w, len = horizontal ? w : h;
        int n = 2 * r + 1;
        for (int line = 0; line < lines; line++)
        {
            int start = (horizontal ? line * w : line) * 4, step = (horizontal ? 1 : w) * 4, last = (len - 1) * step;
            int Index(int i) => start + (i <= 0 ? 0 : Math.Min(i * step, last));
            int b = 0, g = 0, rr = 0;
            for (int i = -r; i <= r; i++) { int k = Index(i); b += src[k]; g += src[k + 1]; rr += src[k + 2]; }
            for (int i = 0; i < len; i++)
            {
                int o = start + i * step;
                dst[o] = (byte)(b / n); dst[o + 1] = (byte)(g / n); dst[o + 2] = (byte)(rr / n); dst[o + 3] = 255;
                int add = Index(i + r + 1), sub = Index(i - r);
                b += src[add] - src[sub]; g += src[add + 1] - src[sub + 1]; rr += src[add + 2] - src[sub + 2];
            }
        }
    }
}
