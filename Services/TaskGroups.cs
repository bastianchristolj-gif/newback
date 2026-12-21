using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace LightStart;

/// <summary>Une icône à afficher dans la barre : une épingle, des fenêtres, ou les deux.</summary>
internal sealed record TaskGroup(string Key, TaskbarPin? Pin, List<AppWindow> Windows);

/// <summary>Compose la barre : épingles dans leur ordre, puis applis ouvertes non épinglées. Sans appel à Windows.</summary>
internal static class TaskGroups
{
    /// <summary>
    /// Applis du Store : leur identifiant. Leur programme ne suffit pas : réduites, elles appartiennent toutes à
    /// ApplicationFrameHost.exe et se retrouveraient sous une seule icône.
    /// </summary>
    public static string KeyOf(AppWindow w) =>
        w.AppId.Length > 0 ? "app:" + w.AppId.ToLowerInvariant()
        : w.ExePath.Length > 0 ? w.ExePath.ToLowerInvariant() : "hwnd:" + w.Hwnd;

    /// <param name="shown">Clés déjà affichées sans épingle : elles gardent leur place.</param>
    /// <param name="nameOf">Nom lisible de l'appli d'une fenêtre.</param>
    public static List<TaskGroup> Build(IReadOnlyList<TaskbarPin> pins, IReadOnlyList<AppWindow> windows,
        IReadOnlyList<string> shown, Func<AppWindow, string> nameOf)
    {
        var groups = new Dictionary<string, List<AppWindow>>();
        var order = new List<string>();
        foreach (var w in windows)
        {
            var key = KeyOf(w);
            if (!groups.TryGetValue(key, out var list)) { groups[key] = list = new List<AppWindow>(); order.Add(key); }
            list.Add(w);
        }

        var result = new List<TaskGroup>();
        var used = new HashSet<string>();
        foreach (var pin in pins)
        {
            var key = pin.Target.Length > 0 ? pin.Target : "lnk:" + pin.LnkPath.ToLowerInvariant();
            var match = Match(pin, groups, nameOf);
            // deux raccourcis vers le même programme (deux profils Chrome…) : chacun garde sa propre clé
            if (!used.Add(key)) used.Add(key = "lnk:" + pin.LnkPath.ToLowerInvariant());
            result.Add(new TaskGroup(key, pin, match != null ? groups[match] : new List<AppWindow>()));
            if (match != null) groups.Remove(match);
        }
        foreach (var key in shown.Where(groups.ContainsKey).Concat(order.Where(groups.ContainsKey)).Distinct())
            if (used.Add(key)) result.Add(new TaskGroup(key, null, groups[key]));
        return result;
    }

    /// <summary>
    /// Retrouve les fenêtres d'une appli épinglée. L'épingle ne vise pas toujours l'exécutable qui tourne :
    /// lanceurs (Opera GX : launcher.exe → opera.exe, Discord : Update.exe → Discord.exe), Explorateur (dossier spécial),
    /// applis du Store (pas de cible) : on essaie plusieurs correspondances, de la plus sûre à la plus souple.
    /// </summary>
    private static string? Match(TaskbarPin pin, Dictionary<string, List<AppWindow>> groups, Func<AppWindow, string> nameOf)
    {
        string target = pin.Target;
        if (target.Length == 0 && pin.Name.Contains("xplor", StringComparison.OrdinalIgnoreCase))
            target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe").ToLowerInvariant();

        // 1. même exécutable
        string? FirstKey(Func<string, bool> exe) => groups.FirstOrDefault(g => g.Value.Any(w => exe(w.ExePath))).Key;
        if (target.Length > 0 && FirstKey(e => e.Equals(target, StringComparison.OrdinalIgnoreCase)) is { } same) return same;

        // 2. lanceur : une appli du même dossier d'installation
        if (target.Length > 0)
        {
            var file = Path.GetFileNameWithoutExtension(target);
            if (file.Contains("launcher", StringComparison.OrdinalIgnoreCase) || file.Contains("update", StringComparison.OrdinalIgnoreCase))
            {
                var dir = (Path.GetDirectoryName(target) ?? "") + "\\";
                if (FirstKey(e => e.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) is { } sibling) return sibling;
            }
        }

        // 3. même nom d'appli (applis du Store…)
        foreach (var (k, ws) in groups)
            if (string.Equals(nameOf(ws[0]), pin.Name, StringComparison.OrdinalIgnoreCase)) return k;
        return null;
    }
}