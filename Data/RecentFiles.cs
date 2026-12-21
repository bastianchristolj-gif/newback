using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Media;
using System.Windows.Threading;

namespace LightStart;

/// <summary>Un fichier récemment ouvert.</summary>
public sealed class RecentItem : INotifyPropertyChanged
{
    private ImageSource? _icon;

    public RecentItem(string name, string path, string when)
    {
        Name = name;
        Path = path;
        When = when;
    }

    /// <summary>Recommandation d'application (souvent utilisée, récemment ajoutée).</summary>
    public RecentItem(AppEntry app, string when)
    {
        Name = app.Name;
        Path = "";
        When = when;
        App = app;
        _icon = app.Icon;
        if (_icon == null)
            app.PropertyChanged += (_, _) => Icon = app.Icon;
    }

    public string Name { get; }
    public string Path { get; }
    public string When { get; }
    public AppEntry? App { get; }

    public ImageSource? Icon
    {
        get => _icon;
        set { _icon = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon))); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>Lit le dossier « Récent » de Windows.</summary>
internal static class RecentFiles
{
    public static void LoadAsync(Dispatcher dispatcher, int count, Action<List<RecentItem>> done)
    {
        var t = new Thread(() =>
        {
            var items = new List<RecentItem>();
            try
            {
                var dir = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
                var files = new DirectoryInfo(dir).EnumerateFiles("*.lnk")
                    .OrderByDescending(f => f.LastWriteTimeUtc)
                    .Take(count);
                foreach (var f in files)
                    items.Add(new RecentItem(System.IO.Path.GetFileNameWithoutExtension(f.Name), f.FullName, Relative(f.LastWriteTime)));
            }
            catch
            {
                // dossier indisponible
            }

            dispatcher.InvokeAsync(() => done(items));
            foreach (var i in items) i.Icon = IconLoader.Get(i.Path);
        })
        {
            IsBackground = true,
            Name = "LightStart.Recent"
        };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    private static string Relative(DateTime when)
    {
        var d = DateTime.Now - when;
        if (d.TotalMinutes < 1) return "À l'instant";
        if (d.TotalMinutes < 60) return $"Il y a {(int)d.TotalMinutes} min";
        if (d.TotalHours < 24 && when.Date == DateTime.Today) return $"Il y a {(int)d.TotalHours} h";
        if (when.Date == DateTime.Today.AddDays(-1)) return $"Hier à {when:HH:mm}";
        if (d.TotalDays < 7) return when.ToString("dddd HH:mm");
        return when.ToString("d MMMM");
    }
}
