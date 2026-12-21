using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows.Media;

namespace LightStart;

/// <summary>Dossier de la liste « Toutes les applications » (comme dans le menu de Windows 11) : s'ouvre au clic.</summary>
public sealed class AppFolder : INotifyPropertyChanged
{
    private bool _expanded;

    public string Name { get; init; } = "";
    /// <summary>Lettre de la liste (le dossier est rangé par son nom).</summary>
    public string Group { get; init; } = "#";
    public ImageSource? Icon { get; init; }
    public List<AppEntry> Apps { get; init; } = new();
    public string Count => $"{Apps.Count} applis";

    public bool IsExpanded
    {
        get => _expanded;
        set
        {
            if (_expanded == value) return;
            _expanded = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ChevronAngle)));
        }
    }

    /// <summary>Flèche : vers la droite fermé, vers le bas ouvert.</summary>
    public double ChevronAngle => _expanded ? 90 : 0;

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>Appli affichée sous son dossier ouvert (décalée vers la droite).</summary>
public sealed class AppFolderItem
{
    public AppFolderItem(AppEntry app, AppFolder folder)
    {
        App = app;
        Folder = folder;
    }

    public AppEntry App { get; }
    public AppFolder Folder { get; }
    /// <summary>Même lettre que le dossier : reste juste en dessous de lui dans la liste.</summary>
    public string Group => Folder.Group;
}
