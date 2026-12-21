using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace LightStart.Tests;

internal static partial class Program
{
    private static int _pass, _fail;

    private static void Check(string what, bool ok, object? got = null)
    {
        if (ok) _pass++; else _fail++;
        Console.WriteLine($"{(ok ? "OK    " : "ECHEC ")} {what}{(ok || got == null ? "" : $"   -> obtenu : {got}")}");
    }

    private static void Section(string name, Action tests)
    {
        Console.WriteLine($"\n[{name}]");
        try { tests(); }
        catch (Exception ex) { Check($"{name} : exception {ex.GetType().Name} : {ex.Message}", false); }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var dir = Path.Combine(AppContext.BaseDirectory, "donnees-de-test");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        AppSettings.DirForTests = dir;
        App.ResourcesOnly = true; // jamais de vrai démarrage pendant les tests
        if (args.Contains("images")) return Images.Draw(args[^1]);
        Section("Clavier", Keyboard);
        Section("Icônes de la barre", Groups);
        Section("Position de la barre", Placement);
        Section("Partage de la largeur", Layout);
        Section("Plein écran", Fullscreen);
        Section("Réglages", SettingsFile);
        Section("Thèmes", Themes);
        Section("Épingles", Pins);
        Section("Calculatrice", Calculator);
        Section("Mouvements", Movement);
        Section("Verre de l'île", IslandGlassTests);
        Section("Verre des panneaux", PanelGlass);
        Console.WriteLine($"\n{_pass} réussis, {_fail} échoués");
        return _fail == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------ Clavier
    private const uint Win = 0x5B, A = 0x41, E = 0x45, L = 0x4C, X = 0x58, Esc = 0x1B;

    private static KeyGate.Act On(KeyGate g, uint vk, bool down, long t, bool ctrl = false, bool shift = false, bool win = false) =>
        g.On(vk, down, t, ctrl, shift, false, win);

    private static void Keyboard()
    {
        var k = new KeyGate();
        On(k, Win, true, 0);
        Check("Win seule ouvre le menu Démarrer", On(k, Win, false, 100).Open == KeyGate.Panel.Start);

        k = new KeyGate();
        On(k, Win, true, 0); On(k, E, true, 100, win: true); On(k, E, false, 150, win: true);
        Check("Win + E reste à Windows", On(k, Win, false, 200) == default);

        k = new KeyGate();
        On(k, Win, true, 0);
        Check("Win + A ouvre le centre de contrôle", On(k, A, true, 100, win: true).Open == KeyGate.Panel.QuickSettings);

        // Win + L : l'écran se verrouille, le relâchement de Win n'arrive jamais
        k = new KeyGate();
        On(k, Win, true, 0); On(k, L, true, 100, win: true);
        Check("après Win + L, la lettre « a » se tape normalement", !On(k, A, true, 60_000).Swallow);
        k = new KeyGate();
        On(k, Win, true, 0); On(k, L, true, 100, win: true);
        Check("après Win + L, la lettre « x » se tape normalement", !On(k, X, true, 60_000).Swallow);
        k = new KeyGate();
        On(k, Win, true, 0); On(k, L, true, 100, win: true); On(k, Win, true, 60_000);
        Check("après Win + L, Win seule ouvre de nouveau le menu", On(k, Win, false, 60_100).Open == KeyGate.Panel.Start);

        k = new KeyGate();
        On(k, Win, true, 0); On(k, E, true, 100, win: true); On(k, E, false, 150, win: true);
        Check("Win gardée enfoncée 3 s puis A : toujours Win + A", On(k, A, true, 3000, win: true).Open == KeyGate.Panel.QuickSettings);

        k = new KeyGate();
        On(k, Win, true, 0);
        for (int t = 500; t < 4000; t += 30) On(k, Win, true, t, win: true); // répétition automatique
        Check("Win gardée longtemps puis relâchée : le menu s'ouvre", On(k, Win, false, 4000, win: true).Open == KeyGate.Panel.Start);

        k = new KeyGate();
        Check("Ctrl + Échap ouvre le menu Démarrer", On(k, Esc, true, 0, ctrl: true).Open == KeyGate.Panel.Start);
        k = new KeyGate();
        Check("Ctrl + Maj + Échap reste le Gestionnaire des tâches", On(k, Esc, true, 0, ctrl: true, shift: true) == default);
        k = new KeyGate();
        On(k, Win, true, 0);
        Check("Win + Maj + A n'est pas Win + A", On(k, A, true, 50, shift: true, win: true).Open == KeyGate.Panel.None);
    }

    // ------------------------------------------------------------ Icônes de la barre
    private static AppWindow W(int h, string exe, string title = "t", string id = "") => new() { Hwnd = h, ExePath = exe, Title = title, AppId = id };
    private static TaskbarPin P(string name, string target) => new() { Name = name, LnkPath = @"C:\pins\" + name + ".lnk", Target = target };

    private static string NameOf(AppWindow w) =>
        w.AppId.Contains("Calculator") ? "Calculatrice" : w.AppId.Contains("Photos") ? "Photos" : Path.GetFileNameWithoutExtension(w.ExePath);

    private static List<TaskGroup> Build(TaskbarPin[] pins, params AppWindow[] ws) => TaskGroups.Build(pins, ws, Array.Empty<string>(), NameOf);

    private static void Groups()
    {
        const string chrome = @"c:\chrome\chrome.exe";
        var none = Array.Empty<TaskbarPin>();
        var g = Build(new[] { P("Chrome perso", chrome), P("Chrome travail", chrome) }, W(1, @"C:\Chrome\chrome.exe"));
        Check("deux épingles vers le même programme : pas de clé en double", g.Select(x => x.Key).Distinct().Count() == g.Count, string.Join(" ; ", g.Select(x => x.Key)));
        Check("… et les deux icônes sont affichées", g.Count == 2, g.Count);

        const string frame = @"C:\Windows\System32\ApplicationFrameHost.exe";
        const string calc = "Microsoft.WindowsCalculator!App", photos = "Microsoft.Windows.Photos!App";
        g = Build(none, W(1, frame, "Calculatrice", calc), W(2, frame, "Photos", photos));
        Check("deux applis du Store réduites : deux icônes", g.Count == 2, g.Count);

        var open = Build(none, W(1, @"C:\Program Files\WindowsApps\Calc\Calculator.exe", "Calculatrice", calc));
        var mini = Build(none, W(1, frame, "Calculatrice", calc));
        Check("une appli du Store garde son icône quand on la réduit", open[0].Key == mini[0].Key, open[0].Key + " / " + mini[0].Key);

        g = Build(new[] { P("Calculatrice", "") }, W(1, frame, "x", calc));
        Check("appli du Store épinglée : une seule icône", g.Count == 1 && g[0].Windows.Count == 1, g.Count);

        g = Build(new[] { P("Opera GX", @"c:\opera\launcher.exe") }, W(1, @"C:\Opera\112\opera.exe"));
        Check("lanceur (Opera GX) relié à sa fenêtre", g.Count == 1 && g[0].Windows.Count == 1, g.Count);
    }

    // ------------------------------------------------------------ Position
    private static Native.RECT R(int l, int t, int r, int b) => new() { Left = l, Top = t, Right = r, Bottom = b };
    private static string S(Native.RECT r) => $"{r.Left},{r.Top} - {r.Right},{r.Bottom}";

    private static void Placement()
    {
        var screen = R(0, 0, 1920, 1080);
        var s = BarPlacement.Strip(R(0, 1032, 1920, 1080), screen, 1);
        Check("barre de Windows visible : même place", S(s) == "0,1032 - 1920,1080", S(s));
        s = BarPlacement.Strip(R(0, 1078, 1920, 1126), screen, 1);
        Check("barre de Windows en masquage automatique : newback reste à l'écran", S(s) == "0,1032 - 1920,1080", S(s));
        s = BarPlacement.Strip(default, R(1920, 0, 3000, 1920), 1.5);
        Check("sans barre de Windows, sur un 2e écran à 150 %", S(s) == "1920,1848 - 3000,1920", S(s));
    }

    // ------------------------------------------------------------ Largeur
    private static void Layout()
    {
        var widgets = new double[] { 110, 220, 120 };
        var f = BarLayout.Compute(1424, 400, 220, widgets, false);
        Check("écran normal : tout est affiché, applis au centre", f is { Apps: 400, Widgets: 3, Centered: true }, f);
        f = BarLayout.Compute(1424, 900, 220, widgets, false);
        Check("beaucoup d'applis : des widgets se cachent, l'heure reste", f is { Apps: 900, Widgets: 1, Centered: true }, f);
        f = BarLayout.Compute(1064, 1500, 220, widgets, false);
        Check("trop d'applis sur un écran vertical : la liste défile", f is { Apps: 844, Widgets: 0 }, f);
        f = BarLayout.Compute(1424, 1000, 220, widgets, false);
        Check("rien ne dépasse jamais", f.Apps + 220 + widgets.Take(f.Widgets).Sum() <= 1424, f);
        f = BarLayout.Compute(1424, 400, 220, widgets, true);
        Check("applis à gauche : jamais centrées", !f.Centered && f.Widgets == 3, f);
    }

    // ------------------------------------------------------------ Plein écran
    private static void Fullscreen()
    {
        var screen = R(0, 0, 1920, 1080);
        var game = new WindowService.Seen(screen, false, false);
        var maximized = new WindowService.Seen(R(-8, -8, 1928, 1088), false, true);
        var normal = new WindowService.Seen(R(100, 100, 900, 700), false, true);
        var pip = new WindowService.Seen(R(1500, 800, 1900, 1050), true, false);
        Check("jeu en plein écran", WindowService.IsCovered(new[] { game, normal }, screen));
        Check("vidéo en plein écran sous une petite fenêtre toujours visible", WindowService.IsCovered(new[] { pip, game }, screen));
        Check("fenêtre agrandie : la barre reste", !WindowService.IsCovered(new[] { maximized }, screen));
        Check("fenêtre normale devant un jeu : la barre revient", !WindowService.IsCovered(new[] { normal, game }, screen));
        Check("bureau vide", !WindowService.IsCovered(Array.Empty<WindowService.Seen>(), screen));
        Check("arrêt voulu ou tué : pas de relance", !Program_ShouldRestart(0, 999_999) && !Program_ShouldRestart(1, 999_999));
        Check("plantage : newback est relancé", Program_ShouldRestart(0xE0434352, 999_999));
        Check("plantage dès le démarrage : pas de relance en boucle", !Program_ShouldRestart(0xE0434352, 5_000));
    }

    private static bool Program_ShouldRestart(uint code, long lived) => LightStart.Program.ShouldRestart(code, lived);

    // ------------------------------------------------------------ Thème
    private static void Themes()
    {
        var file = Path.Combine(AppSettings.Dir, "settings.json");
        Directory.CreateDirectory(AppSettings.Dir);
        // réglages d'une version précédente, avec un autre thème
        File.WriteAllText(file, "{ \"AccentTheme\": \"Perso\", \"CustomAccent\": \"#5B7CFA\", \"BarOpacity\": 94, \"BarAlign\": \"Gauche\" }");
        App.Settings = AppSettings.Load();
        Check("ancien thème bleu : le rouge newback revient, le reste est gardé",
            Theme.Accent() == System.Windows.Media.Color.FromRgb(0xE5, 0x2B, 0x3A) && App.Settings.BarAlign == "Gauche", Theme.Accent());
        Check("la barre presque opaque passe au verre", App.Settings.BarOpacity == 55, App.Settings.BarOpacity);
        App.Settings.BarOpacity = 90;
        App.Settings.Save();
        Check("ensuite, l'opacité choisie est respectée", AppSettings.Load().BarOpacity == 90);

        var wall = System.Windows.Media.Imaging.BitmapSource.Create(64, 36, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, new byte[64 * 36 * 4], 64 * 4);
        var piece = WallpaperGlass.Crop(wall, new System.Windows.Rect(0, 0, 1920, 1080), new System.Windows.Rect(240, 1033, 1440, 44), 4);
        Check("le verre couvre toute la barre", piece.Place.Left <= 0 && piece.Place.Top <= 0 && piece.Place.Right >= 1440 && piece.Place.Bottom >= 44, piece.Place);
        App.Settings = new AppSettings();
    }
    // ------------------------------------------------------------ Épingles
    private static void Pins()
    {
        App.Settings = new AppSettings();
        Directory.CreateDirectory(TaskbarPins.Folder);
        var sys = Environment.SystemDirectory;
        TaskbarPins.Pin(Path.Combine(sys, "cmd.exe"), "Outil");
        TaskbarPins.Pin(Path.Combine(sys, "where.exe"), "Outil");
        TaskbarPins.Pin(Path.Combine(sys, "cmd.exe"), "Outil");
        var pins = TaskbarPins.Load();
        Check("deux applis du même nom : deux épingles, pas trois", pins.Count == 2, string.Join(" ; ", pins.Select(p => p.Name)));
    }

    // ------------------------------------------------------------ Réglages
    private static void SettingsFile()
    {
        var file = Path.Combine(AppSettings.Dir, "settings.json");
        var s = new AppSettings { StartLogo = "Cercle", BarAlign = "Gauche" };
        s.Save();
        Check("réglages relus", AppSettings.Load() is { StartLogo: "Cercle", BarAlign: "Gauche" });
        s.Save();

        File.WriteAllText(file, "{ \"StartLogo\": \"Cer"); // coupure de courant pendant l'écriture
        s = AppSettings.Load();
        Check("fichier abîmé : les derniers bons réglages reviennent", s.StartLogo == "Cercle", s.StartLogo);

        File.WriteAllText(file, "{ \"Pinned\": null, \"LaunchCounts\": null, \"TaskbarPinOrder\": null, \"TaskbarWidth\": 900, \"ThemeMode\": null }");
        s = AppSettings.Load();
        Check("valeurs vides ou absurdes corrigées",
            s.Pinned != null && s.LaunchCounts != null && s.TaskbarPinOrder != null && s.TaskbarWidth == 100 && s.ThemeMode == "Auto",
            $"Pinned {(s.Pinned == null ? "vide" : "ok")}, largeur {s.TaskbarWidth}");
    }

    // ------------------------------------------------------------ Calculatrice
    private static void Calculator()
    {
        foreach (var (q, expected) in new[]
                 {
                     ("12*3+4", "= 40"), ("(2+3)^2", "= 25"), ("1,5*4", "= 6"), ("2^-1", "= 0,5"), ("-2^2", "= -4"), ("10-2-3", "= 5"),
                 })
            Check($"{q} {expected}", SearchService.Calculate(q)?.Name == expected, SearchService.Calculate(q)?.Name);
        Check("« 1/0 » ne donne rien", SearchService.Calculate("1/0") == null);
        // un très long texte collé ne doit pas faire planter l'appli (débordement de pile)
        Check("collage énorme ignoré", SearchService.TooLong(new string('(', 100_000) + "1+1"));
    }
}
