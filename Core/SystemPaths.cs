using System;
using System.IO;

namespace LightStart;

/// <summary>
/// Sécurité : les programmes de Windows sont lancés par leur chemin complet (System32 ou dossier Windows).
/// Lancés par leur seul nom, Windows pourrait d'abord prendre un faux programme du même nom placé
/// à côté de newback ou dans le dossier courant.
/// </summary>
internal static class SystemPaths
{
    /// <summary>Chemin complet d'un programme de Windows (« shutdown.exe » → C:\Windows\System32\shutdown.exe).</summary>
    public static string Of(string exe)
    {
        if (Path.IsPathRooted(exe)) return exe;
        foreach (var dir in new[]
        {
            Environment.SystemDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0"),
        })
        {
            var p = Path.Combine(dir, exe);
            if (File.Exists(p)) return p;
        }
        return exe; // pas un programme de Windows (wt.exe…) : résolu normalement
    }

    public static string Explorer => Of("explorer.exe");
}
