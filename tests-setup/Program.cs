using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Newback.Setup.Tests;

/// <summary>
/// newback.SetupTests.exe [newback.exe attendu] : lance les tests.
/// newback.SetupTests.exe images [dossier] : dessine chaque écran du setup, sans ouvrir de fenêtre.
/// </summary>
internal static class Program
{
    private const string Key = @"Software\newback-setup-tests";
    private static readonly string Box = Path.Combine(Path.GetTempPath(), "newback-setup-tests");
    private static int _pass, _fail;

    private static void Check(string what, bool ok, object? got = null)
    {
        if (ok) _pass++; else _fail++;
        Console.WriteLine($"{(ok ? "OK    " : "ECHEC ")} {what}{(ok || got == null ? "" : $"   -> obtenu : {got}")}");
    }

    private static Target NewTarget() => new()
    {
        Dir = Path.Combine(Box, @"Programs\newback"), StartMenu = Path.Combine(Box, "Demarrer"), Desktop = Path.Combine(Box, "Bureau"),
        AppData = Path.Combine(Box, "AppData"), Windows = Key,
    };

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        if (Directory.Exists(Box)) Directory.Delete(Box, true);
        Registry.CurrentUser.DeleteSubKeyTree(Key, false);
        try
        {
            if (args.FirstOrDefault() == "images") return Images(args[1]);
            DotNetDetection();
            InstallAndUninstall(args.FirstOrDefault());
            UpgradeFromOldSetup();
        }
        catch (Exception ex) { Check(ex.ToString(), false); }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(Key, false);
            if (Directory.Exists(Box)) Directory.Delete(Box, true);
        }
        Console.WriteLine($"\n{_pass} réussis, {_fail} échoués");
        return _fail == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------ .NET
    private static string DotNetFolder(string name, params string[] versions)
    {
        var root = Path.Combine(Box, name);
        foreach (var v in versions)
        {
            var d = Path.Combine(root, "shared", "Microsoft.WindowsDesktop.App", v);
            Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, "PresentationFramework.dll"), "");
        }
        return root;
    }

    private static void DotNetDetection()
    {
        Check(".NET 8, 10 et 11 installés : 11 trouvé", DotNet.Find(new[] { DotNetFolder("a", "8.0.34", "10.0.15", "11.0.1") }) == "11.0.1");
        Check("11.0.10 est plus récent que 11.0.9", DotNet.Find(new[] { DotNetFolder("b", "11.0.9", "11.0.10") }) == "11.0.10");
        Check(".NET 8 et 10 seulement : 11 manque", DotNet.Find(new[] { DotNetFolder("c", "8.0.34", "10.0.15") }) == null);
        Check("une préversion ne suffit pas", DotNet.Find(new[] { DotNetFolder("d", "11.0.0-preview.3") }) == null);
        Check("aucun .NET : 11 manque", DotNet.Find(new[] { Path.Combine(Box, "rien") }) == null);
        var empty = DotNetFolder("e", "11.0.1");
        File.Delete(Path.Combine(empty, @"shared\Microsoft.WindowsDesktop.App\11.0.1\PresentationFramework.dll"));
        Check("un dossier 11 vide ne compte pas", DotNet.Find(new[] { empty }) == null);
        Console.WriteLine($"       sur ce PC : {DotNet.Installed() ?? "absent"}");
    }

    // ------------------------------------------------------------ Installation
    private static object? Value(string sub, string name)
    {
        using var k = Registry.CurrentUser.OpenSubKey($@"{Key}\{sub}");
        return k?.GetValue(name);
    }

    private static string Hash(string file)
    {
        using var sha = SHA256.Create();
        using var f = File.OpenRead(file);
        return BitConverter.ToString(sha.ComputeHash(f));
    }

    private static void InstallAndUninstall(string? expectedExe)
    {
        var t = NewTarget();
        var link = Path.Combine(t.StartMenu, "newback.lnk");
        var icon = Path.Combine(t.Desktop, "newback.lnk");
        var last = 0;
        var steady = true;
        var i = new Installer(t, (p, _) => { steady &= p >= last; last = p; });
        Check("première installation : démarrage avec Windows proposé", !i.IsInstalled && i.AutoStart);

        i.Install(autoStart: true, desktopIcon: true);
        Check("newback.exe est installé", File.Exists(t.Exe));
        if (expectedExe != null) Check("… et identique à celui compilé", Hash(t.Exe) == Hash(expectedExe));
        Check("raccourcis dans le menu Démarrer et sur le Bureau", File.Exists(link) && File.Exists(icon));
        Check("lancé avec Windows", Value("Run", "newback") as string == $"\"{t.Exe}\"", Value("Run", "newback"));
        Check("visible dans Applications", Value(@"Uninstall\newback", "DisplayVersion") as string == Installer.Version);
        Check("la barre avance jusqu'à 100", steady && last == 100, last);
        Check("pas de fichier temporaire", !Directory.GetFiles(t.Dir, "*.new").Any());

        i.Install(autoStart: false, desktopIcon: false);
        Check("mise à jour sans démarrage automatique ni icône", Value("Run", "newback") == null && !File.Exists(icon));
        Check("le choix est gardé pour la fois suivante", new Installer(NewTarget()) is { IsInstalled: true, AutoStart: false });

        using (File.Open(t.Exe, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            string? error = null;
            try { i.Install(false, false); } catch (IOException ex) { error = ex.Message; }
            Check("fichier utilisé : message clair", error?.Contains("Ferme newback") == true, error);
        }

        var settings = Path.Combine(t.AppData, @"newback\settings.json");
        Directory.CreateDirectory(Path.GetDirectoryName(settings)!);
        File.WriteAllText(settings, "{}");
        var mine = Path.Combine(t.Dir, "a-moi.txt");
        File.WriteAllText(mine, "");
        i.Uninstall(settingsToo: false);
        Check("désinstallé : exe, raccourci et entrée Windows partis",
            !File.Exists(t.Exe) && !File.Exists(link) && Value(@"Uninstall\newback", "DisplayName") == null);
        Check("réglages gardés par défaut", File.Exists(settings));
        Check("les autres fichiers du dossier ne sont pas touchés", File.Exists(mine));

        i.Install(false, false);
        i.Uninstall(settingsToo: true);
        Check("réglages supprimés sur demande", !File.Exists(settings));
        File.Delete(mine);
        i.DeleteUninstallerOnExit();
        for (int n = 0; n < 80 && Directory.Exists(t.Dir); n++) Thread.Sleep(100);
        Check("le dossier disparaît après la fermeture", !Directory.Exists(t.Dir));
    }

    private static void UpgradeFromOldSetup()
    {
        var elsewhere = Path.Combine(Box, @"Ailleurs\newback");
        Directory.CreateDirectory(elsewhere);
        foreach (var f in new[] { "newback.exe", "unins000.exe", "unins000.dat" }) File.WriteAllText(Path.Combine(elsewhere, f), "ancien");
        using (var k = Registry.CurrentUser.CreateSubKey($@"{Key}\Uninstall\{Installer.OldKey}")) k.SetValue("InstallLocation", elsewhere + "\\");

        var i = new Installer(NewTarget());
        Check("ancien setup : même dossier gardé", i.Target.Dir == elsewhere, i.Target.Dir);
        i.Install(false, false);
        Check("… mis à jour", new FileInfo(i.Target.Exe).Length > 1_000_000);
        Check("… sans doublon dans Applications", Value($@"Uninstall\{Installer.OldKey}", "InstallLocation") == null
            && !File.Exists(Path.Combine(elsewhere, "unins000.exe")));
    }

    // ------------------------------------------------------------ Images
    private static int Images(string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var (name, uninstall, dotNet) in new[]
                 {
                     ("choix", false, "11.0.1"), ("choix-sans-net", false, null), ("contrat", false, "11.0.1"), ("avancement", false, "11.0.1"),
                     ("fini", false, "11.0.1"), ("erreur", false, "11.0.1"), ("desinstaller", true, (string?)"11.0.1"),
                 })
        {
            var w = new SetupWindow(NewTarget(), uninstall, () => dotNet);
            w.Preview(name);
            var root = (FrameworkElement)w.Content;
            var size = new Size(544, 391); // l'intérieur d'une fenêtre de 560 x 430
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            var bmp = new RenderTargetBitmap((int)size.Width * 2, (int)size.Height * 2, 192, 192, PixelFormats.Pbgra32);
            bmp.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using var f = File.Create(Path.Combine(folder, $"setup-{name}.png"));
            png.Save(f);
        }
        return 0;
    }
}
