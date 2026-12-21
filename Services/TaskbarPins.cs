using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace LightStart;

/// <summary>Appli épinglée à la barre des tâches newback (un raccourci .lnk).</summary>
internal sealed class TaskbarPin
{
    public string LnkPath { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>Exécutable visé (en minuscules), vide pour les applis du Store.</summary>
    public string Target { get; init; } = "";
}

/// <summary>
/// Épingles de la barre newback : %AppData%\newback\TaskbarPins\*.lnk.
/// Au premier lancement, on reprend celles de la barre des tâches de Windows.
/// </summary>
internal static class TaskbarPins
{
    public static string Folder => Path.Combine(AppSettings.Dir, "TaskbarPins");

    private static string WindowsPinsFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");

    public static List<TaskbarPin> Load()
    {
        try
        {
            if (!Directory.Exists(Folder))
            {
                Directory.CreateDirectory(Folder);
                if (Directory.Exists(WindowsPinsFolder))
                    foreach (var f in new DirectoryInfo(WindowsPinsFolder).GetFiles("*.lnk").OrderBy(f => f.CreationTimeUtc))
                        f.CopyTo(Path.Combine(Folder, f.Name), true);
            }

            var order = App.Settings.TaskbarPinOrder;
            return new DirectoryInfo(Folder).GetFiles("*.lnk")
                .OrderBy(f => { int i = order.IndexOf(f.Name); return i < 0 ? int.MaxValue : i; })
                .ThenBy(f => f.CreationTimeUtc)
                .Select(f => new TaskbarPin
                {
                    LnkPath = f.FullName,
                    Name = Path.GetFileNameWithoutExtension(f.Name),
                    Target = ResolveTarget(f.FullName).ToLowerInvariant(),
                })
                .ToList();
        }
        catch
        {
            return new List<TaskbarPin>();
        }
    }

    private static string ResolveTarget(string lnk)
    {
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type == null) return "";
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic sc = shell.CreateShortcut(lnk);
            string target = sc.TargetPath ?? "";
            return File.Exists(target) ? target : "";
        }
        catch
        {
            return "";
        }
    }

    public static void Pin(string exePath, string name)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            var lnk = FreePath(name, exePath);
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type == null) return;
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic sc = shell.CreateShortcut(lnk);
            sc.TargetPath = exePath;
            sc.WorkingDirectory = Path.GetDirectoryName(exePath) ?? "";
            sc.Save();
            var order = App.Settings.TaskbarPinOrder;
            order.Remove(Path.GetFileName(lnk));
            order.Add(Path.GetFileName(lnk));
            App.Settings.Save();
        }
        catch
        {
            // ignoré
        }
    }

    /// <summary>
    /// Fichier où écrire l'épingle : deux applis peuvent porter le même nom (« Setup », « Launcher »…),
    /// la deuxième ne doit pas remplacer la première.
    /// </summary>
    private static string FreePath(string name, string exePath)
    {
        for (int i = 1; ; i++)
        {
            var lnk = Path.Combine(Folder, i == 1 ? name + ".lnk" : $"{name} ({i}).lnk");
            if (!File.Exists(lnk) || ResolveTarget(lnk).Equals(exePath, StringComparison.OrdinalIgnoreCase)) return lnk;
        }
    }

    public static void Unpin(string lnkPath)
    {
        try { File.Delete(lnkPath); } catch { }
        App.Settings.TaskbarPinOrder.Remove(Path.GetFileName(lnkPath));
        App.Settings.Save();
    }

    /// <summary>Déplace une épingle d'un cran (-1 à gauche, +1 à droite).</summary>
    public static void Move(string lnkPath, int delta)
    {
        var names = Load().Select(p => Path.GetFileName(p.LnkPath)).ToList();
        var name = Path.GetFileName(lnkPath);
        int i = names.IndexOf(name), j = i + delta;
        if (i < 0 || j < 0 || j >= names.Count) return;
        (names[i], names[j]) = (names[j], names[i]);
        App.Settings.TaskbarPinOrder = names;
        App.Settings.Save();
    }
}
