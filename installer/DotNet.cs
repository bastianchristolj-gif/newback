using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace Newback.Setup;

/// <summary>Détecte et installe « .NET 11 Desktop Runtime » (x64), dont newback a besoin.</summary>
internal static class DotNet
{
    public const int Major = 11;
    public const string DownloadPage = "https://dotnet.microsoft.com/download/dotnet/11.0";

    /// <summary>Version installée la plus récente (« 11.0.1 »), null si .NET 11 Desktop manque.</summary>
    public static string? Installed() => Find(Roots());

    /// <summary>
    /// On regarde les fichiers eux-mêmes, là où newback les cherchera au démarrage. (L'ancien installateur lisait le
    /// registre 64 bits, alors que Microsoft écrit cette liste dans la partie 32 bits : il croyait toujours .NET absent.)
    /// </summary>
    internal static string? Find(IEnumerable<string> roots)
    {
        Version? best = null;
        foreach (var root in roots)
        {
            var dir = Path.Combine(root, "shared", "Microsoft.WindowsDesktop.App");
            if (!Directory.Exists(dir)) continue;
            foreach (var d in Directory.GetDirectories(dir))
            {
                // « 11.0.0-preview.3 » n'est pas lu comme une version : une préversion ne suffit pas à newback
                if (!Version.TryParse(Path.GetFileName(d), out var v) || v.Major != Major) continue;
                if (!File.Exists(Path.Combine(d, "PresentationFramework.dll"))) continue; // dossier vide laissé par une désinstallation
                if (best == null || v > best) best = v;
            }
        }
        return best?.ToString();
    }

    private static IEnumerable<string> Roots()
    {
        var roots = new List<string>();
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
            using var k = hklm.OpenSubKey(@"SOFTWARE\dotnet\Setup\InstalledVersions\x64");
            if (k?.GetValue("InstallLocation") is string { Length: > 0 } location) roots.Add(location);
        }
        catch
        {
            // registre illisible : l'emplacement habituel suffit
        }
        roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet"));
        return roots.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Installe .NET 11 avec winget (fourni par Windows, il vérifie le fichier de Microsoft). Vrai si .NET est là ensuite.</summary>
    public static bool Install()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("winget.exe",
                $"install -e --id Microsoft.DotNet.DesktopRuntime.{Major} --silent --accept-package-agreements --accept-source-agreements")
            { UseShellExecute = false, CreateNoWindow = true });
            p?.WaitForExit();
        }
        catch
        {
            // winget absent : la page de téléchargement sera proposée
        }
        return Installed() != null;
    }
}
