using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Media;

namespace LightStart;

/// <summary>Un résultat de recherche du menu Démarrer qui n'est pas une appli (fichier, paramètre, calcul, web).</summary>
public sealed class SearchResult
{
    public string Name { get; init; } = "";
    /// <summary>Seconde ligne : « Paramètres », dossier du fichier, « Rechercher sur le web »…</summary>
    public string Sub { get; init; } = "";
    public ImageSource? Icon { get; init; }
    /// <summary>Icône Segoe Fluent quand il n'y a pas d'image.</summary>
    public string Glyph { get; init; } = "";
    public Action Open { get; init; } = () => { };
    /// <summary>Chemin du fichier (pour « ouvrir l'emplacement »).</summary>
    public string? Path { get; init; }
}

/// <summary>
/// Recherche « tout » pour le menu Démarrer : paramètres de Windows, calculatrice, fichiers et dossiers
/// (index de recherche de Windows : rapide, sans parcourir le disque), recherche sur le web.
/// </summary>
internal static class SearchService
{
    // ------------------------------------------------------------ Paramètres de Windows
    private static readonly (string Name, string Uri, string Glyph, string Keywords)[] Settings =
    {
        ("Wi-Fi", "ms-settings:network-wifi", "", "wifi sans fil reseau internet"),
        ("Bluetooth et appareils", "ms-settings:bluetooth", "", "bluetooth appareils casque souris"),
        ("Réseau et Internet", "ms-settings:network", "", "reseau internet ethernet connexion"),
        ("Mode avion", "ms-settings:network-airplanemode", "", "avion"),
        ("VPN", "ms-settings:network-vpn", "", "vpn"),
        ("Proxy", "ms-settings:network-proxy", "", "proxy"),
        ("Affichage", "ms-settings:display", "", "ecran affichage resolution luminosite echelle hdr"),
        ("Son", "ms-settings:sound", "", "son audio volume micro haut-parleur"),
        ("Notifications", "ms-settings:notifications", "", "notifications ne pas deranger"),
        ("Alimentation et batterie", "ms-settings:powersleep", "", "alimentation batterie veille energie"),
        ("Stockage", "ms-settings:storagesense", "", "stockage disque espace nettoyage"),
        ("Multitâche", "ms-settings:multitasking", "", "multitache ancrage fenetres"),
        ("À propos de ce PC", "ms-settings:about", "", "a propos systeme pc nom specifications"),
        ("Arrière-plan / Fond d'écran", "ms-settings:personalization-background", "", "fond ecran arriere plan wallpaper"),
        ("Couleurs", "ms-settings:personalization-colors", "", "couleurs mode sombre clair accent"),
        ("Thèmes", "ms-settings:themes", "", "themes"),
        ("Écran de verrouillage", "ms-settings:lockscreen", "", "verrouillage ecran"),
        ("Barre des tâches", "ms-settings:taskbar", "", "barre des taches"),
        ("Polices", "ms-settings:fonts", "", "polices fonts"),
        ("Applications installées", "ms-settings:appsfeatures", "", "applications desinstaller programmes apps"),
        ("Applications par défaut", "ms-settings:defaultapps", "", "applications par defaut navigateur"),
        ("Applications au démarrage", "ms-settings:startupapps", "", "demarrage startup lancement"),
        ("Comptes", "ms-settings:yourinfo", "", "compte utilisateur profil photo"),
        ("Options de connexion", "ms-settings:signinoptions", "", "connexion mot de passe pin hello"),
        ("Date et heure", "ms-settings:dateandtime", "", "date heure fuseau horaire"),
        ("Langue et région", "ms-settings:regionlanguage", "", "langue region clavier"),
        ("Clavier", "ms-settings:typing", "", "clavier saisie"),
        ("Souris", "ms-settings:mousetouchpad", "", "souris pointeur"),
        ("Pavé tactile", "ms-settings:devices-touchpad", "", "pave tactile touchpad"),
        ("Imprimantes et scanners", "ms-settings:printers", "", "imprimante scanner"),
        ("Jeux / Mode jeu", "ms-settings:gaming-gamemode", "", "jeu gaming mode jeu xbox"),
        ("Accessibilité", "ms-settings:easeofaccess", "", "accessibilite loupe narrateur contraste"),
        ("Confidentialité et sécurité", "ms-settings:privacy", "", "confidentialite securite permissions"),
        ("Sécurité Windows", "windowsdefender:", "", "securite antivirus defender pare-feu"),
        ("Windows Update", "ms-settings:windowsupdate", "", "mise a jour update windows"),
        ("Activation", "ms-settings:activation", "", "activation licence cle"),
        ("Récupération", "ms-settings:recovery", "", "recuperation reinitialiser restaurer"),
        ("Éclairage nocturne", "ms-settings:nightlight", "", "eclairage nocturne lumiere bleue"),
        ("Projeter", "ms-settings:project", "", "projeter second ecran"),
        ("Presse-papiers", "ms-settings:clipboard", "", "presse papiers historique"),
    };

    public static List<SearchResult> SearchSettings(string normalizedQuery, int max)
    {
        var words = normalizedQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return new();
        return Settings
            .Select(s => (s, hay: AppEntry.Normalize(s.Name) + " " + s.Keywords))
            .Where(x => words.All(w => x.hay.Split(' ', '-', '/', '\'').Any(t => t.StartsWith(w, StringComparison.Ordinal))))
            .Take(max)
            .Select(x => new SearchResult
            {
                Name = x.s.Name, Sub = "Paramètres", Glyph = x.s.Glyph,
                Open = () => Shell.Open(x.s.Uri),
            })
            .ToList();
    }

    // ------------------------------------------------------------ Outils de Windows
    /// <summary>
    /// Outils intégrés à Windows, même absents de la liste des applis (Éditeur du Registre, Services, Panneau de
    /// configuration…), trouvables par leur nom, des mots-clés ou le nom du programme (« regedit », « cmd »…).
    /// </summary>
    private static readonly (string Name, string File, string Args, string Keywords)[] Tools =
    {
        ("Invite de commandes", "cmd.exe", "", "cmd invite commandes console terminal dos"),
        ("Windows PowerShell", "powershell.exe", "", "powershell terminal console"),
        ("Éditeur du Registre", "regedit.exe", "", "regedit registre"),
        ("Panneau de configuration", "control.exe", "", "control panneau configuration"),
        ("Gestionnaire des tâches", "taskmgr.exe", "", "taskmgr gestionnaire taches processus"),
        ("Gestionnaire de périphériques", "devmgmt.msc", "", "devmgmt peripheriques pilotes drivers"),
        ("Gestion des disques", "diskmgmt.msc", "", "diskmgmt disques partitions"),
        ("Gestion de l'ordinateur", "compmgmt.msc", "", "compmgmt gestion ordinateur"),
        ("Services", "services.msc", "", "services"),
        ("Observateur d'événements", "eventvwr.msc", "", "eventvwr evenements journaux logs"),
        ("Planificateur de tâches", "taskschd.msc", "", "taskschd planificateur taches"),
        ("Pare-feu Windows avancé", "wf.msc", "", "wf pare feu firewall"),
        ("Utilisateurs et groupes locaux", "lusrmgr.msc", "", "lusrmgr utilisateurs groupes"),
        ("Éditeur de stratégie de groupe", "gpedit.msc", "", "gpedit strategie groupe"),
        ("Configuration du système", "msconfig.exe", "", "msconfig configuration systeme demarrage"),
        ("Informations système", "msinfo32.exe", "", "msinfo32 informations systeme"),
        ("Moniteur de ressources", "resmon.exe", "", "resmon moniteur ressources"),
        ("Analyseur de performances", "perfmon.exe", "", "perfmon performances"),
        ("Nettoyage de disque", "cleanmgr.exe", "", "cleanmgr nettoyage disque"),
        ("Défragmenter et optimiser", "dfrgui.exe", "", "dfrgui defragmenter optimiser"),
        ("Connexion Bureau à distance", "mstsc.exe", "", "mstsc bureau distance rdp"),
        ("Outil Capture d'écran", "SnippingTool.exe", "", "snippingtool capture"),
        ("Paint", "mspaint.exe", "", "mspaint paint dessin"),
        ("Bloc-notes", "notepad.exe", "", "notepad bloc notes texte"),
        ("Calculatrice", "calc.exe", "", "calc calculatrice"),
        ("Table des caractères", "charmap.exe", "", "charmap caracteres"),
        ("Clavier visuel", "osk.exe", "", "osk clavier visuel"),
        ("Loupe", "magnify.exe", "", "magnify loupe zoom"),
        ("Outil de diagnostic DirectX", "dxdiag.exe", "", "dxdiag directx diagnostic"),
        ("Diagnostic de la mémoire", "mdsched.exe", "", "mdsched memoire ram diagnostic"),
        ("Restauration du système", "rstrui.exe", "", "rstrui restauration systeme"),
        ("Programmes et fonctionnalités", "appwiz.cpl", "", "appwiz programmes fonctionnalites desinstaller"),
        ("Connexions réseau", "ncpa.cpl", "", "ncpa connexions reseau carte"),
        ("Options d'alimentation", "powercfg.cpl", "", "powercfg alimentation"),
        ("Périphériques audio", "mmsys.cpl", "", "mmsys son audio"),
        ("Propriétés de la souris", "main.cpl", "", "main souris"),
        ("Propriétés système", "sysdm.cpl", "", "sysdm proprietes systeme nom ordinateur"),
        ("Variables d'environnement", "rundll32.exe", "sysdm.cpl,EditEnvironmentVariables", "variables environnement path"),
    };

    public static List<SearchResult> SearchTools(string normalizedQuery, ICollection<string> alreadyShown, int max)
    {
        var words = normalizedQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var result = new List<SearchResult>();
        if (words.Length == 0) return result;
        foreach (var t in Tools)
        {
            if (result.Count >= max) break;
            var key = AppEntry.Normalize(t.Name);
            var hay = (key + " " + t.Keywords).Split(' ', '-', '\'');
            if (!words.All(w => hay.Any(h => h.StartsWith(w, StringComparison.Ordinal)))) continue;
            if (alreadyShown.Contains(key)) continue; // déjà trouvé parmi les applis
            var path = SystemPaths.Of(t.File);
            if (!System.IO.Path.IsPathRooted(path)) continue; // absent de ce Windows (ex. gpedit sur l'édition Famille)
            string args = t.Args;
            result.Add(new SearchResult
            {
                Name = t.Name, Sub = "Outil Windows", Icon = IconLoader.Get(path),
                Glyph = "",
                Open = () =>
                {
                    try
                    {
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path, args) { UseShellExecute = true });
                    }
                    catch
                    {
                        // annulé (droits administrateur) ou indisponible
                    }
                },
            });
        }
        return result;
    }

    // ------------------------------------------------------------ Calculatrice
    /// <summary>« 12*3+4 », « (2+3)^2 », « 10 % 3 », « 1,5*4 » → résultat ; null si ce n'est pas un calcul.</summary>
    /// <summary>Un texte énorme collé dans la recherche n'est pas un calcul (et ferait déborder la pile).</summary>
    internal static bool TooLong(string raw) => raw.Length > 200;

    public static SearchResult? Calculate(string raw)
    {
        if (TooLong(raw)) return null;
        var s = raw.Replace(" ", "").Replace(',', '.').Replace('×', '*').Replace('÷', '/');
        if (s.Length < 3 || !s.Any(c => "+-*/^%".Contains(c)) || !s.All(c => char.IsDigit(c) || "+-*/^%().".Contains(c))) return null;
        try
        {
            int i = 0;
            double v = Expr(s, ref i);
            if (i != s.Length || double.IsNaN(v) || double.IsInfinity(v)) return null;
            string result = Math.Round(v, 10).ToString("0.##########", CultureInfo.GetCultureInfo("fr-FR"));
            return new SearchResult
            {
                Name = "= " + result, Sub = "Calcul · Entrée pour copier le résultat", Glyph = "",
                Open = () => { try { System.Windows.Clipboard.SetText(result); } catch { } },
            };
        }
        catch
        {
            return null;
        }
    }

    private static double Expr(string s, ref int i)
    {
        double v = Term(s, ref i);
        while (i < s.Length && (s[i] == '+' || s[i] == '-'))
        {
            char op = s[i++];
            double r = Term(s, ref i);
            v = op == '+' ? v + r : v - r;
        }
        return v;
    }

    private static double Term(string s, ref int i)
    {
        double v = Power(s, ref i);
        while (i < s.Length && (s[i] == '*' || s[i] == '/' || s[i] == '%'))
        {
            char op = s[i++];
            double r = Power(s, ref i);
            v = op == '*' ? v * r : op == '/' ? v / r : v % r;
        }
        return v;
    }

    private static double Power(string s, ref int i)
    {
        double b = Unary(s, ref i);
        if (i < s.Length && s[i] == '^') { i++; return Math.Pow(b, Power(s, ref i)); }
        return b;
    }

    private static double Unary(string s, ref int i)
    {
        if (i < s.Length && s[i] == '-') { i++; return -Power(s, ref i); } // −2^2 = −4
        if (i < s.Length && s[i] == '+') { i++; return Unary(s, ref i); }
        if (i < s.Length && s[i] == '(')
        {
            i++;
            double v = Expr(s, ref i);
            if (i >= s.Length || s[i] != ')') throw new FormatException();
            i++;
            return v;
        }
        int start = i;
        while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.')) i++;
        if (start == i) throw new FormatException();
        return double.Parse(s[start..i], CultureInfo.InvariantCulture);
    }

    // ------------------------------------------------------------ Fichiers et dossiers (index de Windows)
    /// <summary>
    /// Fichiers et dossiers dont le nom contient les mots tapés, les plus récents d'abord.
    /// Interroge l'index de recherche de Windows (aucune lecture du disque). À appeler hors du thread de l'interface.
    /// </summary>
    public static List<SearchResult> SearchFiles(string raw, int max, CancellationToken cancel)
    {
        var result = new List<SearchResult>();
        // mots nettoyés : pas de caractères qui pourraient casser la requête
        var words = new string(raw.Select(c => char.IsLetterOrDigit(c) || c == ' ' || c == '-' || c == '_' || c == '.' ? c : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length > 0)
            .Take(5)
            .ToList();
        if (words.Count == 0 || words.All(w => w.Length < 2)) return result;

        string contains = string.Join(" AND ", words.Select(w => $"\"{w}*\""));
        string sql =
            $"SELECT TOP {max} System.ItemPathDisplay, System.ItemNameDisplay, System.ItemFolderPathDisplay " +
            $"FROM SYSTEMINDEX WHERE SCOPE='file:' AND CONTAINS(System.ItemNameDisplay, '{contains.Replace("'", "''")}') " +
            "ORDER BY System.DateModified DESC";
        try
        {
            using var conn = new OleDbConnection("Provider=Search.CollatorDSO;Extended Properties='Application=Windows';");
            conn.Open();
            using var cmd = new OleDbCommand(sql, conn);
            using var reader = cmd.ExecuteReader();
            while (reader.Read() && !cancel.IsCancellationRequested)
            {
                string path = reader[0] as string ?? "";
                if (path.Length == 0) continue;
                string name = reader[1] as string ?? System.IO.Path.GetFileName(path);
                string folder = reader[2] as string ?? System.IO.Path.GetDirectoryName(path) ?? "";
                string p = path;
                result.Add(new SearchResult
                {
                    Name = name, Sub = folder, Path = path, Icon = IconLoader.Get(path),
                    Open = () => Shell.Open(p),
                });
            }
        }
        catch
        {
            // index de recherche indisponible (service désactivé) : pas de fichiers
        }
        return result;
    }

    // ------------------------------------------------------------ Web
    public static SearchResult Web(string raw) => new()
    {
        Name = $"Rechercher « {raw} » sur le web", Sub = "Navigateur par défaut", Glyph = "",
        Open = () => Shell.Open("https://www.google.com/search?q=" + Uri.EscapeDataString(raw)),
    };
}
