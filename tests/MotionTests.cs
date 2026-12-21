using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace LightStart.Tests;

internal static partial class Program
{
    /// <summary>Laisse tourner les animations pendant <paramref name="ms"/> millisecondes.</summary>
    internal static void Wait(int ms)
    {
        var frame = new DispatcherFrame();
        var t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) => { t.Stop(); frame.Continue = false; };
        t.Start();
        Dispatcher.PushFrame(frame);
    }

    private static void Movement()
    {
        Motion.ReducedForTests = false;

        var calm = new SpringEase(0.35, 1, 0);
        var steps = Enumerable.Range(0, 200).Select(i => calm.At(i * calm.Seconds / 200)).ToArray();
        Check("ressort : part de 0 et arrive à 1", steps[0] == 0 && calm.At(calm.Seconds) == 1);
        Check("ressort sans rebond : ne dépasse jamais", steps.All(v => v <= 1) && steps.Zip(steps.Skip(1)).All(p => p.Second >= p.First));
        Check("ressort : l'arrivée ne saute pas", 1 - calm.At(calm.Seconds - 0.001) < 0.001);
        var lively = new SpringEase(0.4, 0.82, 0);
        double top = Enumerable.Range(0, 400).Max(i => lively.At(i * lively.Seconds / 400));
        Check("ressort de l'île : rebond léger (moins de 3 %)", top is > 1.001 and < 1.03, top);

        // un vrai rendu, hors écran : sans lui WPF n'avance pas les animations
        var x = new TranslateTransform();
        var box = new System.Windows.Controls.Border { Width = 10, Height = 10, Background = Brushes.Red, RenderTransform = x };
        using var host = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("newback-test", 20, 20)
            { ParentWindow = new IntPtr(-3) /* fenêtre de messages, jamais visible */, WindowStyle = 0 }) { RootVisual = box };
        Motion.To(x, TranslateTransform.XProperty, 100, done: () => { }); // un objet hors fenêtre n'est animé que s'il est écouté
        for (int i = 0; i < 100 && x.X < 2; i++) Wait(10); // sans fenêtre, la première image tarde
        double before = x.X;
        bool oldDone = false, newDone = false;
        Motion.To(x, TranslateTransform.XProperty, 100, done: () => oldDone = true);
        double speed = Motion.VelocityOf(x, TranslateTransform.XProperty);
        Motion.To(x, TranslateTransform.XProperty, 0, done: () => newDone = true);
        Wait(1);
        Check("animation coupée : repart de la position affichée", before > 2 && Math.Abs(x.X - before) < 30, $"{before} -> {x.X}");
        Check("animation coupée : garde sa vitesse", speed > 10 || before > 95, speed);
        Wait(900);
        Check("retour à la bonne place", Math.Abs(x.X) < 0.01, x.X);
        Check("la fin de l'animation remplacée est ignorée", !oldDone && newDone);

        Motion.ReducedForTests = true;
        Motion.To(x, TranslateTransform.XProperty, 50);
        Check("animations coupées dans newback : aucun déplacement animé", x.X == 50 && !x.HasAnimatedProperties);
        Motion.ReducedForTests = null;
        App.Settings = new AppSettings();
        Check("les animations ne dépendent pas de Windows" + (System.Windows.SystemParameters.ClientAreaAnimation ? "" : " (coupées dans Windows sur ce PC)"), !Motion.Reduced);
        App.Settings.Animations = false;
        Check("le réglage « Animations » de newback les coupe", Motion.Reduced);
        App.Settings = new AppSettings();
    }

    private static void PanelGlass()
    {
        // clarté finale = ce qu'on voit à travers la teinte
        static double Seen(Color t, double behind) => behind * (1 - t.A / 255.0) + (0.299 * t.R + 0.587 * t.G + 0.114 * t.B) / 255 * (t.A / 255.0);
        var dark = Color.FromArgb(0x55, 0x12, 0x12, 0x18);
        var light = Color.FromArgb(0x66, 0xF7, 0xF7, 0xFA);
        Check("verre sombre sur fond sombre : reste transparent", Glass.ReadableTint(dark, 0.1, false) == dark);
        Check("verre sombre sur page blanche : assez foncé pour du texte blanc", Seen(Glass.ReadableTint(dark, 1, false), 1) < 0.21);
        Check("verre clair sur fond clair : reste transparent", Glass.ReadableTint(light, 0.9, true) == light);
        Check("verre clair sur fond noir : assez clair pour du texte noir", Seen(Glass.ReadableTint(light, 0, true), 0) > 0.73);
    }

    private static void IslandGlassTests()
    {
        using var bmp = new System.Drawing.Bitmap(600, 200, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        var self = new System.Drawing.Rectangle(200, 0, 200, 34);
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
            g.Clear(System.Drawing.Color.White);
            g.FillRectangle(System.Drawing.Brushes.Black, self);
        }
        IslandGlass.Erase(bmp, self);
        Check("verre : l'île ne se voit pas elle-même", bmp.GetPixel(300, 10).R > 250 && bmp.GetPixel(300, 32).R > 250);
        var white = IslandGlass.From(bmp, 1, 46);
        Check("verre : fond blanc = luminosité maximale", white.Brightness > 0.99, white.Brightness);
        Check("verre : écran inchangé reconnu", IslandGlass.From(bmp, 1, 46).SameAs(white));
        using (var g = System.Drawing.Graphics.FromImage(bmp)) g.Clear(System.Drawing.Color.Navy);
        Check("verre : écran changé reconnu", !IslandGlass.From(bmp, 1, 46).SameAs(white));
    }
}