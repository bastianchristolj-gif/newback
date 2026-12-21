using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace LightStart;

/// <summary>Une icône de la zone de notification (appli qui tourne en arrière-plan).</summary>
public sealed class TrayApp
{
    public string Name { get; init; } = "";
    public string ExePath { get; init; } = "";
    public ImageSource? Icon { get; init; }
}

/// <summary>
/// Icônes de la zone de notification, sans passer par la barre de Windows :
/// Windows 11 enregistre chaque icône dans HKCU\Control Panel\NotifyIconSettings
/// (programme, info-bulle et une image de l'icône). On garde celles dont le programme tourne.
/// </summary>
internal static class TrayIconsService
{
    // Dossiers connus utilisés dans ExecutablePath (« {GUID}\chemin »)
    private static readonly Dictionary<string, Environment.SpecialFolder> KnownFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        ["{6D809377-6AF0-444B-8957-A3773F02200E}"] = Environment.SpecialFolder.ProgramFiles,
        ["{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}"] = Environment.SpecialFolder.ProgramFilesX86,
        ["{F38BF404-1D43-42F2-9305-67DE0B28FC23}"] = Environment.SpecialFolder.Windows,
        ["{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}"] = Environment.SpecialFolder.System,
        ["{D65231B0-B2F1-4857-A4CE-A8E7C6EA7D27}"] = Environment.SpecialFolder.SystemX86,
    };

    public static List<TrayApp> RunningApps()
    {
        var running = RunningExecutables();
        var result = new List<TrayApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings");
            if (root == null) return result;
            foreach (var id in root.GetSubKeyNames())
            {
                using var k = root.OpenSubKey(id);
                if (k?.GetValue("ExecutablePath") is not string raw) continue;
                var exe = ExpandPath(raw);
                if (exe.Length == 0 || !running.Contains(exe) || !seen.Add(exe)) continue;
                if (Path.GetFileName(exe).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)) continue;
                if (exe.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) continue;

                string tooltip = (k.GetValue("InitialTooltip") as string ?? "").Split('\n')[0].Trim();
                string name = tooltip.Length > 0 ? tooltip : WindowService.AppName(exe, Path.GetFileNameWithoutExtension(exe));
                // l'image gardée par Windows fait souvent 16 px : floue une fois agrandie. L'icône du programme est nette.
                var snapshot = Snapshot(k.GetValue("IconSnapshot") as byte[]);
                var icon = snapshot is { PixelWidth: >= 32 } ? snapshot : IconLoader.Get(exe) ?? snapshot;
                result.Add(new TrayApp { Name = name, ExePath = exe, Icon = icon });
            }
        }
        catch
        {
            // registre illisible : liste vide
        }
        return result.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static string ExpandPath(string raw)
    {
        foreach (var (guid, folder) in KnownFolders)
            if (raw.StartsWith(guid, StringComparison.OrdinalIgnoreCase))
                return Environment.GetFolderPath(folder) + raw[guid.Length..];
        return Environment.ExpandEnvironmentVariables(raw);
    }

    private static HashSet<string> RunningExecutables()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in System.Diagnostics.Process.GetProcesses())
        {
            try
            {
                var path = WinApi.ProcessPath((uint)p.Id);
                if (path.Length > 0) set.Add(path);
            }
            catch
            {
                // processus protégé
            }
            finally
            {
                p.Dispose();
            }
        }
        return set;
    }

    private static BitmapSource? Snapshot(byte[]? png)
    {
        if (png == null || png.Length < 8) return null;
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.StreamSource = new MemoryStream(png);
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Ferme l'appli : demande polie d'abord (fermeture de ses fenêtres), puis arrêt forcé
    /// des processus de ce programme encore là après 1,5 s.
    /// </summary>
    public static void Close(TrayApp app)
    {
        var procs = new List<System.Diagnostics.Process>();
        foreach (var p in System.Diagnostics.Process.GetProcesses())
        {
            bool match = false;
            try { match = WinApi.ProcessPath((uint)p.Id).Equals(app.ExePath, StringComparison.OrdinalIgnoreCase); }
            catch { /* processus protégé */ }
            if (match) procs.Add(p); else p.Dispose();
        }
        foreach (var p in procs)
        {
            try { p.CloseMainWindow(); } catch { }
        }
        long until = Environment.TickCount64 + 1500; // pour tous ensemble : Discord en a six, l'attente ne s'additionne pas
        foreach (var p in procs)
        {
            try
            {
                if (!p.WaitForExit((int)Math.Max(0, until - Environment.TickCount64))) p.Kill();
            }
            catch
            {
                // déjà fermé, ou droits insuffisants (appli lancée en administrateur)
            }
            finally
            {
                p.Dispose();
            }
        }
    }

    /// <summary>Ramène la fenêtre de l'appli, ou relance son programme (la plupart réaffichent alors leur fenêtre).</summary>
    public static void Open(TrayApp app)
    {
        var win = WindowService.List().FirstOrDefault(w => w.ExePath.Equals(app.ExePath, StringComparison.OrdinalIgnoreCase));
        if (win != null)
        {
            WindowService.Activate(win.Hwnd);
            return;
        }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(app.ExePath)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(app.ExePath) ?? "",
            });
        }
        catch
        {
            // ignoré
        }
    }
}
