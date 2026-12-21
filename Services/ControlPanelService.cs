using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace LightStart;

/// <summary>
/// Tout le Panneau de configuration dans la recherche du menu Démarrer : ses pages (« Options d'alimentation »,
/// « Programmes et fonctionnalités »…) et toutes ses tâches (« Régler l'apparence et les performances de Windows »…),
/// avec les vrais noms de Windows, dans la langue de Windows.
/// Lus une fois au démarrage depuis les dossiers spéciaux de Windows, sur un fil dédié (COM « STA ») qui sert
/// aussi à les ouvrir ensuite (« InvokeVerb »).
/// </summary>
internal static class ControlPanelService
{
    private const string AllItems = "shell:::{21EC2020-3AEA-1069-A2DD-08002B30309D}"; // tous les éléments
    private const string AllTasks = "shell:::{ED7BA470-8E54-465E-825C-99712043E01C}"; // toutes les tâches

    private sealed record Entry(string Name, string Key, string[] Words, string Path, bool IsTask, int Index);

    private static volatile List<Entry> _entries = new();
    private static readonly List<object> _items = new();          // objets Windows (utilisés sur le fil COM)
    private static readonly BlockingCollection<Action> _queue = new();
    private static Thread? _thread;

    /// <summary>Démarre le fil COM et lit le Panneau de configuration (quelques centaines de ms, en arrière-plan).</summary>
    public static void Start()
    {
        if (_thread != null) return;
        _thread = new Thread(() =>
        {
            Load();
            foreach (var job in _queue.GetConsumingEnumerable())
            {
                try { job(); } catch { /* élément indisponible */ }
            }
        })
        {
            IsBackground = true,
            Name = "newback.ControlPanel",
            Priority = ThreadPriority.BelowNormal,
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    private static void Load()
    {
        var list = new List<Entry>();
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type == null) return;
            dynamic shell = Activator.CreateInstance(type)!;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (ns, isTask) in new[] { (AllItems, false), (AllTasks, true) })
            {
                try
                {
                    dynamic folder = shell.NameSpace(ns);
                    if (folder == null) continue;
                    dynamic items = folder.Items();
                    int count = items.Count;
                    for (int i = 0; i < count; i++)
                    {
                        dynamic item = items.Item(i);
                        string? name = item.Name;
                        string? path = item.Path;
                        if (string.IsNullOrWhiteSpace(name) || !seen.Add(name)) continue;
                        var key = AppEntry.Normalize(name);
                        var words = key.Split(new[] { ' ', '-', '\'', '’', '(', ')', ',', '/' }, StringSplitOptions.RemoveEmptyEntries);
                        _items.Add(item);
                        list.Add(new Entry(name, key, words, path ?? "", isTask, _items.Count - 1));
                    }
                }
                catch
                {
                    // dossier indisponible sur ce Windows
                }
            }
        }
        catch
        {
            // Shell indisponible
        }
        _entries = list;
    }

    /// <summary>Pages et tâches dont les mots commencent par ceux tapés (les pages d'abord, puis les tâches).</summary>
    public static List<SearchResult> Search(string normalizedQuery, ICollection<string> alreadyShown, int max)
    {
        var q = normalizedQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var result = new List<SearchResult>();
        if (q.Length == 0) return result;
        var matches = _entries
            .Where(e => !alreadyShown.Contains(e.Key) && q.All(w => e.Words.Any(x => x.StartsWith(w, StringComparison.Ordinal))))
            .OrderBy(e => e.Key.StartsWith(normalizedQuery, StringComparison.Ordinal) ? 0 : 1) // nom qui commence par la recherche d'abord
            .ThenBy(e => e.IsTask ? 1 : 0)
            .ThenBy(e => e.Name.Length)
            .Take(max);
        foreach (var e in matches)
        {
            int index = e.Index;
            var icon = e.Path.Length > 0 ? IconLoader.Get(e.Path) : null;
            result.Add(new SearchResult
            {
                Name = e.Name,
                Sub = "Panneau de configuration",
                Icon = icon,
                Glyph = icon != null ? "" : "",
                // ouvert sur le fil COM qui a lu l'élément (comme un double-clic dans le Panneau de configuration)
                Open = () => _queue.Add(() => ((dynamic)_items[index]).InvokeVerb()),
            });
        }
        return result;
    }
}
