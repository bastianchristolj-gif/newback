using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace LightStart;

/// <summary>Réglages persistés dans %AppData%\newback\settings.json.</summary>
public sealed class AppSettings
{
    public bool InterceptWinKey { get; set; } = true;
    public bool InterceptStartButton { get; set; } = true;

    /// <summary>Win + A et le bouton réseau/son ouvrent le centre de contrôle de newback.</summary>
    public bool InterceptQuickSettings { get; set; } = true;

    /// <summary>Bouton réseau/son appris automatiquement (classe|id UI Automation).</summary>
    public string? LearnedQuickButton { get; set; }

    /// <summary>Zone de l'icône réseau/son apprise par les clics : "proche,loin" (px depuis le bord droit de la barre).</summary>
    public string? LearnedQuickZone { get; set; }

    /// <summary>"Auto", "Left" ou "Center".</summary>
    public string Position { get; set; } = "Auto";

    /// <summary>Affiche la section « Récents » sous les applis épinglées.</summary>
    public bool ShowRecent { get; set; } = true;

    /// <summary>"Forte", "Moyenne" ou "Aucune".</summary>
    public string Transparency { get; set; } = "Moyenne";

    /// <summary>Rayon du flou de l'effet verre.</summary>
    public int BlurRadius { get; set; } = 46;

    /// <summary>Affiche « Bonjour » et la date en haut du menu.</summary>
    public bool ShowGreeting { get; set; } = true;

    /// <summary>Animations de newback (indépendantes des « Effets d'animation » de Windows).</summary>
    public bool Animations { get; set; } = true;

    // ---- Barre des tâches newback -------------------------------------------------
    /// <summary>Remplace la barre des tâches de Windows par celle de newback.</summary>
    public bool ReplaceTaskbar { get; set; } = true;
    /// <summary>Largeur de la barre en % de l'écran (100 = pleine largeur, sinon barre flottante arrondie).</summary>
    public int TaskbarWidth { get; set; } = 75;
    /// <summary>« Dynamic Island » en haut de l'écran (heure et lecture en cours, s'ouvre au clic).</summary>
    public bool DynamicIsland { get; set; } = true;
    /// <summary>Clic droit sur le bureau : menu newback à la place de celui de Windows.</summary>
    public bool CustomDesktopMenu { get; set; } = true;
    /// <summary>« Auto » (comme Windows), « Sombre » ou « Clair ».</summary>
    public string ThemeMode { get; set; } = "Auto";
    /// <summary>Dossier des fonds d'écran de la Dynamic Island (vide = « wallpaper » sur le Bureau).</summary>
    public string WallpaperFolder { get; set; } = "";
    /// <summary>Dernier fond d'écran choisi depuis l'île (pour l'entourer dans les vignettes).</summary>
    public string CurrentWallpaper { get; set; } = "";
    /// <summary>Une barre newback sur chaque écran où Windows en affiche une.</summary>
    public bool BarAllScreens { get; set; } = true;
    /// <summary>Taille des icônes de la barre (18 à 28).</summary>
    public int BarIconSize { get; set; } = 24;
    /// <summary>Opacité du fond de la barre, en % (20 à 100).</summary>
    public int BarOpacity { get; set; } = GlassOpacity;
    private const int GlassOpacity = 55;
    /// <summary>Le passage de la barre au verre (1.7) a déjà été fait : ensuite l'opacité choisie n'est plus touchée.</summary>
    public bool GlassBar { get; set; }
    /// <summary>« Centre » ou « Gauche ».</summary>
    public string BarAlign { get; set; } = "Centre";
    /// <summary>Dessin du bouton Démarrer : « Carrés », « Points », « Cercle » ou « Loupe ».</summary>
    public string StartLogo { get; set; } = "Carrés";
    public bool ClockSeconds { get; set; }
    public bool WidgetMedia { get; set; } = true;
    /// <summary>Ordre des applis épinglées à la barre (noms des .lnk).</summary>
    public List<string> TaskbarPinOrder { get; set; } = new();

    /// <summary>Nombre de lancements par appli (pour « Souvent utilisée »).</summary>
    public Dictionary<string, int> LaunchCounts { get; set; } = new();

    /// <summary>Identifiants shell:AppsFolder des applications épinglées (dans l'ordre).</summary>
    public List<string> Pinned { get; set; } = new()
    {
        "Microsoft.Windows.Explorer",
        "MSEdge",
        "Chrome",
        "windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel",
        "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App",
        "Microsoft.WindowsNotepad_8wekyb3d8bbwe!App",
        "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App",
        "Microsoft.Paint_8wekyb3d8bbwe!App",
        "Microsoft.Windows.Photos_8wekyb3d8bbwe!App",
        "Microsoft.WindowsStore_8wekyb3d8bbwe!App",
    };

    /// <summary>Dossier des données : %AppData%\newback.</summary>
    public static string Dir => DirForTests ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "newback");

    /// <summary>Les tests écrivent dans leur propre dossier, jamais dans les vrais réglages.</summary>
    internal static string? DirForTests { get; set; }

    private static string OldDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LightStart");

    /// <summary>
    /// Ancien nom (newback) → newback : le dossier des réglages est déplacé et le lancement au démarrage
    /// est réenregistré sous le nouveau nom. Sans effet si c'est déjà fait.
    /// </summary>
    public static void MigrateOldNames()
    {
        try
        {
            if (!Directory.Exists(Dir) && Directory.Exists(OldDir)) Directory.Move(OldDir, Dir);
        }
        catch
        {
            // dossier verrouillé : on garde les valeurs par défaut cette fois-ci
        }
        // anciens raccourcis « LightStart » du menu Démarrer et du Bureau, quand « newback » existe déjà
        foreach (var folder in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.DesktopDirectory })
        {
            try
            {
                var dir = Environment.GetFolderPath(folder);
                var old = Path.Combine(dir, "LightStart.lnk");
                if (File.Exists(old) && File.Exists(Path.Combine(dir, "newback.lnk"))) File.Delete(old);
            }
            catch
            {
                // ignoré
            }
        }
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (k?.GetValue(OldRunName) != null)
            {
                k.DeleteValue(OldRunName, false);
                k.SetValue(RunName, $"\"{Environment.ProcessPath}\"");
            }
        }
        catch
        {
            // ignoré
        }
    }

    private static string FilePath => Path.Combine(Dir, "settings.json");

    public static AppSettings Load()
    {
        // fichier abîmé (coupure de courant…) : la version précédente, sinon les valeurs par défaut
        var s = Read(FilePath) ?? Read(FilePath + ".bak") ?? new AppSettings();
        s.Clean();
        return s;
    }

    private static AppSettings? Read(string file)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file)) : null; }
        catch { return null; }
    }

    /// <summary>Remet d'aplomb ce qu'un fichier modifié à la main ou d'une autre version peut contenir.</summary>
    internal void Clean()
    {
        var good = new AppSettings();
        foreach (var p in typeof(AppSettings).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            if (p.CanWrite && p.GetValue(this) == null) p.SetValue(this, p.GetValue(good));
        TaskbarWidth = Math.Clamp(TaskbarWidth, 50, 100);
        BlurRadius = Math.Clamp(BlurRadius, 10, 90);
        BarIconSize = Math.Clamp(BarIconSize, 18, 28);
        BarOpacity = Math.Clamp(BarOpacity, 20, 100);
        if (!GlassBar)
        {
            GlassBar = true;
            BarOpacity = Math.Min(BarOpacity, GlassOpacity); // l'ancien fond, presque opaque, cacherait le verre
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            // écrit à côté puis échangé : jamais de fichier à moitié écrit, et la version d'avant reste en .bak
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, FilePath + ".bak");
            else File.Move(tmp, FilePath);
        }
        catch
        {
            // ignoré
        }
    }

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "newback", OldRunName = "LightStart";

    public static bool StartWithWindows
    {
        get
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(RunKey);
                return k?.GetValue(RunName) != null;
            }
            catch { return false; }
        }
        set
        {
            try
            {
                using var k = Registry.CurrentUser.CreateSubKey(RunKey);
                if (value) k.SetValue(RunName, $"\"{Environment.ProcessPath}\"");
                else k.DeleteValue(RunName, false);
            }
            catch { }
        }
    }
}
