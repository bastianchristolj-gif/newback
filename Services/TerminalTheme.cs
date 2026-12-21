using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Media;

namespace LightStart;

/// <summary>
/// Style newback pour Windows Terminal : modifie son fichier settings.json (que le Terminal relit tout seul).
/// Une copie de sauvegarde est faite avant la première modification ; « Restaurer » la remet en place.
/// </summary>
internal static class TerminalTheme
{
    private const string Name = "newback";

    /// <summary>Fichiers de réglages des versions installées (Store, Preview, version sans Store).</summary>
    private static IEnumerable<string> SettingsFiles()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var p in new[]
        {
            Path.Combine(local, "Packages", "Microsoft.WindowsTerminal_8wekyb3d8bbwe", "LocalState", "settings.json"),
            Path.Combine(local, "Packages", "Microsoft.WindowsTerminalPreview_8wekyb3d8bbwe", "LocalState", "settings.json"),
            Path.Combine(local, "Microsoft", "Windows Terminal", "settings.json"),
        })
            if (File.Exists(p)) yield return p;
    }

    public static bool IsInstalled => SettingsFiles().Any();

    /// <summary>Le style newback est-il en place (une sauvegarde existe) ?</summary>
    public static bool IsApplied => SettingsFiles().Any(f => File.Exists(f + ".avant-newback"));

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    /// <summary>Applique le style ; renvoie un message pour l'utilisateur.</summary>
    public static string Apply()
    {
        var files = SettingsFiles().ToList();
        if (files.Count == 0) return "Windows Terminal n'est pas installé (ou ne s'est jamais ouvert).";
        var accent = Theme.Accent();
        int done = 0;
        foreach (var file in files)
        {
            try
            {
                var backup = file + ".avant-newback";
                if (!File.Exists(backup)) File.Copy(file, backup); // sauvegarde de l'original, une seule fois

                var root = JsonNode.Parse(File.ReadAllText(file), null,
                    new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject;
                if (root == null) continue;

                // 1. jeu de couleurs : fond sombre, accent de newback pour le curseur, la sélection et le rouge
                var schemes = root["schemes"] as JsonArray ?? new JsonArray();
                root["schemes"] = schemes;
                foreach (var old in schemes.Where(s => s?["name"]?.GetValue<string>() == Name).ToList()) schemes.Remove(old);
                schemes.Add(new JsonObject
                {
                    ["name"] = Name,
                    ["background"] = "#0E0E12",
                    ["foreground"] = "#E6E6EB",
                    ["cursorColor"] = Hex(accent),
                    ["selectionBackground"] = Hex(Mix(accent, Color.FromRgb(0x0E, 0x0E, 0x12), 0.45)),
                    ["black"] = "#1C1C22", ["brightBlack"] = "#5A5A66",
                    ["red"] = Hex(accent), ["brightRed"] = Hex(Mix(accent, Colors.White, 0.3)),
                    ["green"] = "#5BD68B", ["brightGreen"] = "#86E8AC",
                    ["yellow"] = "#F2C55C", ["brightYellow"] = "#F7DA8E",
                    ["blue"] = "#5B9DF5", ["brightBlue"] = "#8CBCFA",
                    ["purple"] = "#B48CF2", ["brightPurple"] = "#CDB2F7",
                    ["cyan"] = "#4FD1D9", ["brightCyan"] = "#84E3E8",
                    ["white"] = "#D8D8DE", ["brightWhite"] = "#FFFFFF",
                });

                // 2. thème de la fenêtre : sombre, onglets en verre Mica
                var themes = root["themes"] as JsonArray ?? new JsonArray();
                root["themes"] = themes;
                foreach (var old in themes.Where(t => t?["name"]?.GetValue<string>() == Name).ToList()) themes.Remove(old);
                themes.Add(new JsonObject
                {
                    ["name"] = Name,
                    ["window"] = new JsonObject { ["applicationTheme"] = "dark", ["useMica"] = true },
                    ["tabRow"] = new JsonObject { ["background"] = "#0E0E12CC", ["unfocusedBackground"] = "#0E0E1299" },
                    ["tab"] = new JsonObject
                    {
                        ["background"] = Hex(Mix(accent, Color.FromRgb(0x0E, 0x0E, 0x12), 0.75)) + "FF",
                        ["unfocusedBackground"] = "#00000000",
                        ["showCloseButton"] = "hover",
                    },
                });
                root["theme"] = Name;

                // 3. tous les profils : couleurs newback, transparence, police, marges, curseur fin
                var profiles = root["profiles"] as JsonObject;
                if (profiles == null)
                {
                    // ancien format : « profiles » est directement une liste
                    var list = root["profiles"] as JsonArray;
                    profiles = new JsonObject { ["defaults"] = new JsonObject() };
                    if (list != null) { root.Remove("profiles"); profiles["list"] = list; }
                    root["profiles"] = profiles;
                }
                var defaults = profiles["defaults"] as JsonObject ?? new JsonObject();
                profiles["defaults"] = defaults;
                defaults["colorScheme"] = Name;
                // transparence simple (on voit le fond d'écran) : contrairement à l'acrylique, elle marche aussi
                // dans un Terminal lancé en administrateur et quand la fenêtre n'est pas au premier plan
                defaults["opacity"] = 78;
                defaults["useAcrylic"] = false;
                defaults["font"] = new JsonObject { ["face"] = "Cascadia Code", ["size"] = 11 };
                defaults["padding"] = "14, 12";
                defaults["cursorShape"] = "bar";
                defaults["intenseTextStyle"] = "bright";
                // les profils qui imposent leurs propres couleurs / opacité prennent celles de newback
                if (profiles["list"] is JsonArray profileList)
                    foreach (var p in profileList.OfType<JsonObject>())
                    {
                        if (p.ContainsKey("colorScheme")) p["colorScheme"] = Name;
                        p.Remove("opacity");
                        p.Remove("useAcrylic");
                        p.Remove("backgroundImage"); // une image de fond cacherait la transparence
                    }
                // ancien réglage global qui désactivait la transparence
                root.Remove("useAcrylicInTabRow");

                File.WriteAllText(file, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                done++;
            }
            catch
            {
                // fichier illisible ou verrouillé : on passe au suivant
            }
        }
        return done > 0
            ? "Style newback appliqué à Windows Terminal (il se met à jour tout seul)."
            : "Impossible de modifier les réglages de Windows Terminal.";
    }

    /// <summary>Remet les réglages d'origine (sauvegardés avant la première modification).</summary>
    public static string Restore()
    {
        int done = 0;
        foreach (var file in SettingsFiles())
        {
            var backup = file + ".avant-newback";
            if (!File.Exists(backup)) continue;
            try
            {
                File.Copy(backup, file, overwrite: true);
                File.Delete(backup);
                done++;
            }
            catch
            {
                // ignoré
            }
        }
        return done > 0 ? "Réglages d'origine de Windows Terminal remis." : "Aucune sauvegarde à restaurer.";
    }
}
