using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace LightStart;

/// <summary>Une application affichée dans le menu.</summary>
public sealed class AppEntry : INotifyPropertyChanged
{
    private static readonly char[] Separators = { ' ', '-', '_', '.', '(', ')', '&' };
    private readonly string[] _words;
    private readonly string _initials;
    private ImageSource? _icon;

    public AppEntry(string name, string parsingName, string? shortcutPath)
    {
        Name = name;
        ParsingName = parsingName;
        ShortcutPath = shortcutPath;
        SearchKey = Normalize(name);
        _words = SearchKey.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
        _initials = string.Concat(_words.Select(w => w[0]));
        char c = SearchKey.Length > 0 ? char.ToUpperInvariant(SearchKey[0]) : '#';
        Group = c is >= 'A' and <= 'Z' ? c.ToString() : "#";
        _programKey = ProgramKey(parsingName);
    }

    /// <summary>Nom du programme (« chrome », « mspaint », « windowscalculator »…) : on peut aussi chercher par lui.</summary>
    private readonly string _programKey;

    private static string ProgramKey(string parsingName)
    {
        try
        {
            if (parsingName.Contains('!')) // appli du Store : « Microsoft.WindowsCalculator_8wekyb3d8bbwe!App »
            {
                var pkg = parsingName.Split('!')[0].Split('_')[0];
                return Normalize(pkg[(pkg.LastIndexOf('.') + 1)..]);
            }
            if (parsingName.Contains('\\') || parsingName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                return Normalize(System.IO.Path.GetFileNameWithoutExtension(parsingName));
        }
        catch
        {
            // identifiant inattendu
        }
        return "";
    }

    public string Name { get; }
    /// <summary>Identifiant dans shell:AppsFolder (AUMID ou chemin).</summary>
    public string ParsingName { get; }
    /// <summary>Raccourci .lnk correspondant dans le menu Démarrer, s'il existe.</summary>
    public string? ShortcutPath { get; }
    public string Group { get; }
    /// <summary>Dossier du menu Démarrer qui contient le raccourci (« Visual Studio 2022 », « Outils Windows »…), sinon null.</summary>
    public string? Folder { get; set; }
    /// <summary>Chemin de ce dossier (pour son icône).</summary>
    public string? FolderPath { get; set; }

    /// <summary>Seconde ligne dans les résultats de recherche.</summary>
    public string Sub => "Application";
    public string Glyph => "";

    /// <summary>
    /// Appli de Windows lui-même (Paramètres, Explorateur, Terminal, Store, Bloc-notes, outils système…) :
    /// on ne propose pas de la désinstaller.
    /// </summary>
    public bool IsSystem => _isSystem ??= DetectSystem();
    private bool? _isSystem;

    private static readonly string[] SystemIds =
    {
        "windows.", "Microsoft.Windows", "MicrosoftWindows.", "Microsoft.WindowsStore", "Microsoft.WindowsTerminal",
        "Microsoft.WindowsNotepad", "Microsoft.SecHealthUI", "Microsoft.MicrosoftEdge", "MSEdge",
        "Microsoft.AAD.", "Microsoft.LockApp", "Microsoft.ECApp", "Microsoft.XboxGameCallableUI",
    };

    private static readonly string[] SystemFolders =
    {
        "{F38BF404-1D43-42F2-9305-67DE0B28FC23}", // Windows
        "{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}", // System32
        "{D65231B0-B2F1-4857-A4CE-A8E7C6EA7D27}", // SysWOW64
    };

    private bool DetectSystem()
    {
        var id = ParsingName;
        foreach (var p in SystemIds)
            if (id.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var g in SystemFolders)
            if (id.StartsWith(g, StringComparison.OrdinalIgnoreCase)) return true;
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (win.Length > 0 && id.StartsWith(win, StringComparison.OrdinalIgnoreCase)) return true;
        // raccourcis des dossiers « Outils Windows », « Accessibilité », « Outils d'administration »…
        if (ShortcutPath is { } lnk)
            foreach (var part in new[] { @"\Administrative Tools\", @"\System Tools\", @"\Accessibility\", @"\Windows Tools\",
                                         @"\Windows PowerShell\", @"\Accessories\" })
                if (lnk.Contains(part, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
    public string SearchKey { get; }
    /// <summary>Date de création du raccourci (≈ date d'installation).</summary>
    public DateTime Added { get; set; }

    public ImageSource? Icon
    {
        get => _icon;
        set { _icon = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon))); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>0 = meilleur résultat, -1 = aucune correspondance.</summary>
    public int Score(string q)
    {
        if (q.Length == 0) return -1;
        if (SearchKey.StartsWith(q, StringComparison.Ordinal)) return 0;
        foreach (var w in _words)
            if (w.StartsWith(q, StringComparison.Ordinal)) return 1;
        if (q.Length >= 2 && _initials.StartsWith(q, StringComparison.Ordinal)) return 2;
        if (q.Length >= 2 && _programKey.StartsWith(q, StringComparison.Ordinal)) return 2; // « regedit », « mspaint »…
        if (SearchKey.Contains(q, StringComparison.Ordinal)) return 3;
        return -1;
    }

    /// <summary>Minuscules, sans accents.</summary>
    public static string Normalize(string s)
    {
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }
}

/// <summary>Énumère toutes les applications (classiques + Microsoft Store) via shell:AppsFolder.</summary>
internal static class AppCatalog
{
    private const string AppsFolder = "shell:::{4234d49b-0245-4df3-b780-3893943456e1}";
    private static readonly ConcurrentDictionary<string, ImageSource?> IconCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] Noise =
    {
        "uninstall", "desinstall", "désinstall", "deinstall", "readme", "lisez-moi", "release notes"
    };

    public static void LoadAsync(Dispatcher dispatcher, Action<List<AppEntry>> done)
    {
        var t = new Thread(() =>
        {
            List<AppEntry> apps;
            try { apps = Enumerate(); }
            catch { apps = new List<AppEntry>(); }

            foreach (var a in apps)
                if (IconCache.TryGetValue(a.ParsingName, out var cached)) a.Icon = cached;

            dispatcher.InvokeAsync(() => done(apps)); // pas Invoke : une erreur d'affichage reviendrait dans ce fil et fermerait newback

            // Icônes chargées en arrière-plan : le menu est utilisable immédiatement.
            foreach (var a in apps)
            {
                if (a.Icon != null) continue;
                var icon = IconLoader.Get("shell:AppsFolder\\" + a.ParsingName);
                IconCache[a.ParsingName] = icon;
                a.Icon = icon;
            }
        })
        {
            IsBackground = true,
            Name = "LightStart.Catalog",
            Priority = ThreadPriority.BelowNormal
        };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    private static List<AppEntry> Enumerate()
    {
        var shortcuts = BuildShortcutMap();
        var result = new List<AppEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var shellType = Type.GetTypeFromProgID("Shell.Application")
                        ?? throw new InvalidOperationException("Shell.Application indisponible");
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic folder = shell.NameSpace(AppsFolder);
            dynamic items = folder.Items();
            int count = items.Count;
            for (int i = 0; i < count; i++)
            {
                dynamic item = items.Item(i);
                string? name = item.Name;
                string? path = item.Path;
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(path)) continue;
                var lower = name.ToLowerInvariant();
                if (Noise.Any(n => lower.Contains(n))) continue;
                if (!seen.Add(path)) continue;
                shortcuts.TryGetValue(name, out var lnk);
                var entry = new AppEntry(name, path, lnk);
                if (lnk != null)
                {
                    try { entry.Added = File.GetCreationTime(lnk); } catch { }
                    (entry.Folder, entry.FolderPath) = StartFolder(lnk);
                }
                result.Add(entry);
            }
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }

        result.Sort((a, b) =>
        {
            int ga = a.Group == "#" ? 0 : 1, gb = b.Group == "#" ? 0 : 1;
            if (ga != gb) return ga - gb;
            int g = string.CompareOrdinal(a.Group, b.Group);
            return g != 0 ? g : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
        });
        return result;
    }

    private static readonly string[] ProgramRoots =
    {
        Environment.GetFolderPath(Environment.SpecialFolder.Programs),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
    };

    /// <summary>Noms des dossiers de Windows tels qu'il les affiche (les vrais dossiers portent des noms anglais).</summary>
    private static readonly Dictionary<string, string> FolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Administrative Tools"] = "Outils Windows",
        ["Windows Tools"] = "Outils Windows",
        ["System Tools"] = "Outils Windows",
        ["Accessibility"] = "Accessibilité",
        ["Accessories"] = "Accessoires",
        ["Maintenance"] = "Maintenance",
        ["Windows PowerShell"] = "Windows PowerShell",
    };

    /// <summary>Premier sous-dossier du menu Démarrer qui contient le raccourci (null s'il est à la racine ou dans « Démarrage »).</summary>
    private static (string? name, string? path) StartFolder(string lnk)
    {
        foreach (var root in ProgramRoots)
        {
            if (string.IsNullOrEmpty(root) || !lnk.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
            var rel = lnk[(root.Length + 1)..];
            int sep = rel.IndexOf(Path.DirectorySeparatorChar);
            if (sep <= 0) return (null, null); // à la racine
            var first = rel[..sep];
            if (first.Equals("Startup", StringComparison.OrdinalIgnoreCase) || first.Equals("Démarrage", StringComparison.OrdinalIgnoreCase))
                return (null, null);
            return (FolderNames.TryGetValue(first, out var fr) ? fr : first, Path.Combine(root, first));
        }
        return (null, null);
    }

    private static Dictionary<string, string> BuildShortcutMap()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var dir in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                     Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)
                 })
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir, "*.lnk", opts))
                    map.TryAdd(Path.GetFileNameWithoutExtension(f), f);
            }
            catch
            {
                // dossier illisible : ignoré
            }
        }
        return map;
    }

    public static void Launch(AppEntry app, bool admin = false)
    {
        try
        {
            if (admin && app.ShortcutPath != null)
                Process.Start(new ProcessStartInfo(app.ShortcutPath) { UseShellExecute = true, Verb = "runas" });
            else
                Process.Start(new ProcessStartInfo(SystemPaths.Explorer, $"\"shell:AppsFolder\\{app.ParsingName}\"") { UseShellExecute = true });
        }
        catch (Win32Exception)
        {
            // UAC annulé, etc.
        }
    }

    public static void OpenLocation(AppEntry app)
    {
        if (app.ShortcutPath == null) return;
        try { Process.Start(SystemPaths.Explorer, $"/select,\"{app.ShortcutPath}\""); } catch { }
    }
}

/// <summary>Icônes 48 px de la liste d'images système (gère la transparence correctement).</summary>
internal static class IconLoader
{
    private static IntPtr _imageList;

    public static ImageSource? Get(string parsingName)
    {
        if (Native.SHParseDisplayName(parsingName, IntPtr.Zero, out var pidl, 0, out _) != 0 || pidl == IntPtr.Zero)
            return null;
        try
        {
            var info = new Native.SHFILEINFO();
            var res = Native.SHGetFileInfo(pidl, 0, ref info, (uint)Marshal.SizeOf<Native.SHFILEINFO>(),
                Native.SHGFI_PIDL | Native.SHGFI_SYSICONINDEX);
            if (res == IntPtr.Zero) return null;

            if (_imageList == IntPtr.Zero)
            {
                var iid = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950"); // IID_IImageList
                if (Native.SHGetImageList(Native.SHIL_EXTRALARGE, ref iid, out _imageList) != 0) return null;
            }

            var hIcon = Native.ImageList_GetIcon(_imageList, info.iIcon, Native.ILD_TRANSPARENT);
            if (hIcon == IntPtr.Zero) return null;
            try
            {
                var src = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally
            {
                Native.DestroyIcon(hIcon);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            Marshal.FreeCoTaskMem(pidl);
        }
    }
}
