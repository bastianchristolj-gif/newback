using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace Newback.Setup;

/// <summary>Où newback s'installe. Les tests en donnent un autre : ils ne touchent jamais à la vraie installation.</summary>
internal sealed class Target
{
    private static string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);

    public string Dir = Path.Combine(Folder(Environment.SpecialFolder.LocalApplicationData), @"Programs\newback");
    public string StartMenu = Folder(Environment.SpecialFolder.Programs);
    public string Desktop = Folder(Environment.SpecialFolder.DesktopDirectory);
    public string AppData = Folder(Environment.SpecialFolder.ApplicationData);
    /// <summary>Partie du registre (HKCU) qui contient « Run » et « Uninstall ».</summary>
    public string Windows = @"Software\Microsoft\Windows\CurrentVersion";

    public string Exe => Path.Combine(Dir, Installer.ExeName);
}

/// <summary>Installe, met à jour et désinstalle newback pour le compte courant.</summary>
internal sealed class Installer
{
    public const string ExeName = "newback.exe", Uninstaller = "uninstall.exe";
    private const string AppKey = "newback";
    /// <summary>Entrée de l'ancien installateur (Inno Setup, jusqu'à newback 1.1).</summary>
    internal const string OldKey = "{6F1C2B7A-3D54-4E8B-9A21-4C7E5B0D9F31}_is1";

    private readonly Target _t;
    private readonly Action<int, string> _progress;

    public Installer(Target target, Action<int, string>? progress = null)
    {
        _t = target;
        _progress = progress ?? ((_, _) => { });
        // déjà installé ailleurs (l'ancien installateur laissait choisir le dossier) : on y reste
        foreach (var name in new[] { AppKey, OldKey })
            if (Read($@"Uninstall\{name}", "InstallLocation") is { Length: > 3 } dir && File.Exists(Path.Combine(dir, ExeName)))
            {
                _t.Dir = dir.TrimEnd('\\');
                break;
            }
    }

    public static string Version => Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
    public Target Target => _t;
    public bool IsInstalled => File.Exists(_t.Exe);
    /// <summary>« Lancer avec Windows » : le choix actuel est gardé lors d'une mise à jour.</summary>
    public bool AutoStart => !IsInstalled || Read("Run", AppKey) != null;
    public bool HasDesktopIcon => File.Exists(Path.Combine(_t.Desktop, "newback.lnk"));

    // ------------------------------------------------------------ Installation
    public void Install(bool autoStart, bool desktopIcon)
    {
        _progress(5, "Fermeture de newback…");
        StopRunning();

        _progress(20, "Copie des fichiers…");
        Directory.CreateDirectory(_t.Dir);
        using (var packed = Resource("newback.exe.gz"))
        using (var exe = new GZipStream(packed, CompressionMode.Decompress))
            WriteFile(_t.Exe, exe);
        foreach (var name in new[] { "README.md", "LICENCE.txt" })
            using (var s = Resource(name)) WriteFile(Path.Combine(_t.Dir, name), s);

        _progress(60, "Création du programme de désinstallation…");
        using (var self = File.OpenRead(Assembly.GetExecutingAssembly().Location))
            WriteFile(Path.Combine(_t.Dir, Uninstaller), self);

        _progress(75, "Création des raccourcis…");
        Shortcut(_t.StartMenu);
        if (desktopIcon) Shortcut(_t.Desktop);
        else Delete(Path.Combine(_t.Desktop, "newback.lnk"));

        _progress(90, "Enregistrement dans Windows…");
        using (var run = Open("Run"))
        {
            if (autoStart) run.SetValue(AppKey, $"\"{_t.Exe}\"");
            else run.DeleteValue(AppKey, false);
        }
        using (var k = Open($@"Uninstall\{AppKey}"))
        {
            k.SetValue("DisplayName", "newback");
            k.SetValue("DisplayVersion", Version);
            k.SetValue("DisplayIcon", _t.Exe);
            k.SetValue("Publisher", "newback");
            k.SetValue("InstallLocation", _t.Dir);
            k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            k.SetValue("UninstallString", $"\"{Path.Combine(_t.Dir, Uninstaller)}\" /uninstall");
            k.SetValue("NoModify", 1);
            k.SetValue("NoRepair", 1);
            k.SetValue("EstimatedSize", (int)(new DirectoryInfo(_t.Dir).GetFiles().Sum(f => f.Length) / 1024));
        }
        RemoveOldVersions();
        SHChangeNotify(0x08000000 /* ASSOCCHANGED */, 0, IntPtr.Zero, IntPtr.Zero); // Windows relit la nouvelle icône
        _progress(100, "Installation terminée");
    }

    /// <summary>Restes de l'ancien installateur et de l'ancien nom (LightStart).</summary>
    private void RemoveOldVersions()
    {
        foreach (var name in new[] { "unins000.exe", "unins000.dat", "unins000.msg", "LightStart.exe" }) Delete(Path.Combine(_t.Dir, name));
        foreach (var folder in new[] { _t.StartMenu, _t.Desktop }) Delete(Path.Combine(folder, "LightStart.lnk"));
        using var un = Open("Uninstall");
        un.DeleteSubKeyTree(OldKey, false);
        using var run = Open("Run");
        run.DeleteValue("LightStart", false);
    }

    // ------------------------------------------------------------ Désinstallation
    /// <param name="settingsToo">Efface aussi les réglages.</param>
    public void Uninstall(bool settingsToo)
    {
        _progress(10, "Fermeture de newback…");
        StopRunning();

        _progress(35, "Suppression des raccourcis…");
        foreach (var folder in new[] { _t.StartMenu, _t.Desktop }) Delete(Path.Combine(folder, "newback.lnk"));

        _progress(55, "Suppression des fichiers…");
        // seulement nos fichiers : le dossier peut contenir autre chose
        Delete(_t.Exe, required: true);
        foreach (var name in new[] { "README.md", "LICENCE.txt" }) Delete(Path.Combine(_t.Dir, name));

        if (settingsToo)
        {
            _progress(75, "Suppression des réglages…");
            foreach (var name in new[] { "newback", "LightStart" })
            {
                var dir = Path.Combine(_t.AppData, name);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        _progress(90, "Suppression de l'enregistrement Windows…");
        using (var run = Open("Run")) run.DeleteValue(AppKey, false);
        using (var un = Open("Uninstall")) un.DeleteSubKeyTree(AppKey, false);
        RemoveOldVersions();
        _progress(100, "Désinstallation terminée");
    }

    /// <summary>Un programme ne peut pas s'effacer lui-même : une commande le fait juste après sa fermeture.</summary>
    public void DeleteUninstallerOnExit()
    {
        var self = Path.Combine(_t.Dir, Uninstaller);
        if (!File.Exists(self)) return;
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            "/d /c ping 127.0.0.1 -n 3 >nul & del /f /q \"%NB_FILE%\" & rmdir \"%NB_DIR%\"") // rmdir sans /s : seulement s'il est vide
        { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory };
        psi.EnvironmentVariables["NB_FILE"] = self;
        psi.EnvironmentVariables["NB_DIR"] = _t.Dir;
        Process.Start(psi)?.Dispose();
    }

    // ------------------------------------------------------------ newback en cours
    /// <summary>
    /// Ferme le newback de ce dossier (ou son ancienne version LightStart), proprement puis de force, et remet la barre de Windows.
    /// Rien ne se passe s'il ne tourne pas.
    /// </summary>
    private void StopRunning()
    {
        var running = Running();
        if (running.Count == 0) return;
        try
        {
            using var quit = Process.Start(new ProcessStartInfo(running[0].MainModule.FileName, "--quit") { UseShellExecute = false });
            quit?.WaitForExit(8000);
        }
        catch
        {
            // fermé de force juste après
        }
        for (int i = 0; i < 40 && Running().Count > 0; i++) Thread.Sleep(100);
        foreach (var p in Running())
            try { p.Kill(); p.WaitForExit(3000); } catch { }
        if (Running().Count > 0) throw new IOException("newback est encore ouvert. Ferme-le, puis recommence.");
        ShowWindowsBars();
    }

    private List<Process> Running() => new[] { "newback", "LightStart" }.SelectMany(Process.GetProcessesByName).Where(p =>
    {
        try { return string.Equals(p.MainModule.FileName, Path.Combine(_t.Dir, p.ProcessName + ".exe"), StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }).ToList();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? title);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("shell32.dll")] private static extern void SHChangeNotify(int ev, uint flags, IntPtr a, IntPtr b);

    private static void ShowWindowsBars()
    {
        foreach (var cls in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
            for (var h = IntPtr.Zero; (h = FindWindowEx(IntPtr.Zero, h, cls, null)) != IntPtr.Zero;)
                ShowWindow(h, 8 /* SHOWNA */);
    }

    // ------------------------------------------------------------ Outils
    internal static Stream Resource(string name) =>
        Assembly.GetExecutingAssembly().GetManifestResourceStream(name) ?? throw new IOException($"Le setup est incomplet ({name}). Télécharge-le de nouveau.");

    /// <summary>Écrit à côté puis échange : une copie interrompue ne laisse jamais un programme à moitié écrit.</summary>
    private static void WriteFile(string path, Stream content)
    {
        var tmp = path + ".new";
        using (var f = File.Create(tmp)) content.CopyTo(f);
        Delete(path, required: true);
        File.Move(tmp, path);
    }

    /// <param name="required">Insiste (antivirus, fermeture en cours), puis échoue clairement.</param>
    private static void Delete(string path, bool required = false)
    {
        for (int i = 0; File.Exists(path); i++)
        {
            try { File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (!required) return;
                if (i >= 20) throw new IOException($"{Path.GetFileName(path)} est utilisé. Ferme newback, puis recommence.");
                Thread.Sleep(150);
            }
        }
    }

    private void Shortcut(string folder)
    {
        Directory.CreateDirectory(folder);
        var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        object Call(object o, string name, BindingFlags kind, params object[] args) => o.GetType().InvokeMember(name, kind, null, o, args);
        var link = Call(shell, "CreateShortcut", BindingFlags.InvokeMethod, Path.Combine(folder, "newback.lnk"));
        Call(link, "TargetPath", BindingFlags.SetProperty, _t.Exe);
        Call(link, "WorkingDirectory", BindingFlags.SetProperty, _t.Dir);
        Call(link, "Description", BindingFlags.SetProperty, "newback");
        Call(link, "Save", BindingFlags.InvokeMethod);
    }

    private RegistryKey Open(string sub) => Registry.CurrentUser.CreateSubKey($@"{_t.Windows}\{sub}");

    private string? Read(string sub, string value)
    {
        using var k = Registry.CurrentUser.OpenSubKey($@"{_t.Windows}\{sub}");
        return k?.GetValue(value) as string;
    }
}
