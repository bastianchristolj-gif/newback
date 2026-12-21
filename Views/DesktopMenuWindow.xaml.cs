using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace LightStart;

/// <summary>
/// Clic droit sur le bureau (à un endroit vide) : menu newback à la place de celui de Windows.
/// Affichage (taille des icônes, afficher/masquer), Actualiser, Coller, Annuler, Copier, Terminal, Nouveau (dossier,
/// document texte, .bat, .ps1), Paramètres d'affichage, Personnaliser.
/// Sur une icône : Ouvrir, administrateur, emplacement, Couper, Copier, chemin, raccourci, Renommer, Supprimer,
/// Propriétés. Maj + clic droit : le menu de Windows.
/// </summary>
public partial class DesktopMenuWindow : GlassPanel
{
    [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);

    [DllImport("shell32.dll", EntryPoint = "SHGetFileInfoW", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attributes, ref Native.SHFILEINFO info, uint size, uint flags);

    private int _x, _y;           // position du clic (pixels écran)
    private IntPtr _desktopList;  // liste des icônes du bureau (SysListView32)
    private string[] _paths = Array.Empty<string>(); // icônes visées (clic droit sur une icône)

    public DesktopMenuWindow()
    {
        InitializeComponent();
        InitGlass(GlassLayer, GlassImage, GlassTint, GlassSheen, GlassEdge, Root, RootTranslate);
        SourceInitialized += (_, _) => ApplyTheme();
    }

    public void ApplyTheme() => ApplyGlassTheme();

    /// <summary>Ouvre le menu au point du clic droit.</summary>
    public void ShowAt(int x, int y, IntPtr desktopList)
    {
        _x = x;
        _y = y;
        _desktopList = desktopList;
        _paths = Array.Empty<string>();
        BgMenu.Visibility = Visibility.Visible;
        ItemMenu.Visibility = Visibility.Collapsed;
        if (IsOpenOrOpening) HideImmediately();
        Open();
    }

    /// <summary>Ouvre le menu d'une ou plusieurs icônes du bureau (chemins complets).</summary>
    public void ShowForItems(int x, int y, IntPtr desktopList, string[] paths)
    {
        _x = x;
        _y = y;
        _desktopList = desktopList;
        _paths = paths;
        BgMenu.Visibility = Visibility.Collapsed;
        ItemMenu.Visibility = Visibility.Visible;

        var first = paths[0];
        bool folder = Directory.Exists(first);
        var ext = folder ? "" : Path.GetExtension(first).ToLowerInvariant();
        ItemIcon.Source = IconLoader.Get(first);
        ItemName.Text = paths.Length == 1 ? DisplayName(first) : $"{paths.Length} éléments";
        ItemType.Text = paths.Length == 1 ? TypeName(first) : "Sélection";
        bool single = paths.Length == 1;
        AdminRow.Visibility = single && ext is ".exe" or ".lnk" or ".bat" or ".cmd" or ".msi" ? Visibility.Visible : Visibility.Collapsed;
        LocationRow.Visibility = single && ext == ".lnk" ? Visibility.Visible : Visibility.Collapsed;
        TerminalRow.Visibility = single && folder ? Visibility.Visible : Visibility.Collapsed;

        if (IsOpenOrOpening) HideImmediately();
        Open();
    }

    /// <summary>Nom affiché par l'Explorateur (sans extension si elle est masquée, nom traduit…).</summary>
    public static string DisplayName(string path)
    {
        var info = new Native.SHFILEINFO();
        SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<Native.SHFILEINFO>(), 0x200 /* SHGFI_DISPLAYNAME */);
        return string.IsNullOrEmpty(info.szDisplayName) ? Path.GetFileName(path) : info.szDisplayName;
    }

    private static string TypeName(string path)
    {
        var info = new Native.SHFILEINFO();
        SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<Native.SHFILEINFO>(), 0x400 /* SHGFI_TYPENAME */);
        return info.szTypeName ?? "";
    }

    protected override void OnPreparing()
    {
        // sous-menus refermés à chaque ouverture
        ViewSub.Visibility = NewSub.Visibility = Visibility.Collapsed;
        ViewChevron.Angle = NewChevron.Angle = 0;
        PlaceWindow();
    }

    /// <summary>L'écran où l'on a cliqué, pas toujours le principal.</summary>
    private protected override ScreenInfo TargetScreen => Screens.At((int)_x, (int)_y);

    protected override void OnRelayout() => PlaceWindow();

    private bool _up;      // menu ouvert vers le haut (pas la place en dessous)
    private double _full;  // hauteur avec les sous-menus dépliés

    protected override (double Top, double Bottom) GlassExtra =>
        _up ? (Math.Max(0, _full - Height), 0) : (0, Math.Max(0, _full - Height));

    private double MeasureHeight()
    {
        Root.Measure(new Size(Width, double.PositiveInfinity));
        return Root.DesiredSize.Height;
    }

    /// <summary>
    /// Le coin haut-gauche au point cliqué (comme Windows), sans sortir de l'écran. Le sens (vers le bas ou
    /// vers le haut) est choisi à l'ouverture pour la hauteur maximale : déplier un sous-menu ne le change pas.
    /// </summary>
    private void PlaceWindow(bool keepDirection = false)
    {
        WindowState = WindowState.Normal;
        var wa = FreeArea;
        var dpi = VisualTreeHelper.GetDpi(this);
        double x = _x / dpi.DpiScaleX, y = _y / dpi.DpiScaleY;
        double h = Math.Min(MeasureHeight(), wa.Height - 16);
        if (!keepDirection)
        {
            _full = h;
            if (BgMenu.Visibility == Visibility.Visible)
            {
                var (v, n) = (ViewSub.Visibility, NewSub.Visibility);
                ViewSub.Visibility = NewSub.Visibility = Visibility.Visible;
                Root.UpdateLayout();
                _full = Math.Min(MeasureHeight(), wa.Height - 16);
                ViewSub.Visibility = v;
                NewSub.Visibility = n;
                MeasureHeight();
            }
            _up = y + _full > wa.Bottom - 4;
        }
        // bornes d'abord, sinon l'ancienne hauteur max bloque l'agrandissement
        MinHeight = 0;
        MaxHeight = double.PositiveInfinity;
        Height = h;
        MinHeight = MaxHeight = h;
        Left = x + Width > wa.Right - 4 ? Math.Max(wa.Left + 4, x - Width) : x;
        Top = _up ? Math.Max(wa.Top + 4, y - h) : Math.Min(y, wa.Bottom - 4 - h);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        HideMenu();
        e.Handled = true;
    }

    /// <summary>Sous-menu (Affichage, Nouveau) déplié dans le menu, avec la flèche qui tourne.</summary>
    private void Toggle_Click(object sender, RoutedEventArgs e)
    {
        bool view = (sender as FrameworkElement)?.Tag as string == "view";
        var panel = view ? ViewSub : NewSub;
        var chev = view ? ViewChevron : NewChevron;
        bool open = panel.Visibility != Visibility.Visible;
        panel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        Motion.To(chev, RotateTransform.AngleProperty, open ? 90 : 0, Motion.Fast);
        if (open)
        {
            Motion.Fade(panel, 1, from: 0);
        }
        // la hauteur change : même sens d'ouverture ; vers le haut, le fond capturé suit le déplacement
        Resize();
        // à la première ouverture d'un sous-menu, ses lignes ne sont mises en page qu'ensuite : on remesure après
        Dispatcher.InvokeAsync(Resize, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void Resize()
    {
        if (!IsVisible) return;
        UpdateLayout();
        double oldTop = Top;
        PlaceWindow(keepDirection: true);
        if (Top != oldTop) Canvas.SetTop(GlassImage, Canvas.GetTop(GlassImage) + (oldTop - Top));
        SyncNativeBounds(); // la vraie fenêtre suit tout de suite la nouvelle taille
    }

    private async void Item_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string cmd) return;
        HideMenu();
        await Task.Delay(120); // le menu disparaît avant que le bureau reçoive la commande
        try
        {
            await RunAsync(cmd);
        }
        catch
        {
            // commande indisponible
        }
    }

    private async Task RunAsync(string cmd)
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        switch (cmd)
        {
            // raccourcis clavier de l'Explorateur, envoyés au bureau
            case "icons-large": await DesktopKeysAsync(0x11, 0x10, 0x32); break;   // Ctrl + Maj + 2
            case "icons-medium": await DesktopKeysAsync(0x11, 0x10, 0x33); break;  // Ctrl + Maj + 3
            case "icons-small": await DesktopKeysAsync(0x11, 0x10, 0x34); break;   // Ctrl + Maj + 4
            case "refresh": await DesktopKeysAsync(0x74); break;                   // F5
            case "copy": await DesktopKeysAsync(0x11, 0x43); break;                // Ctrl + C (icônes sélectionnées)
            case "paste": await DesktopKeysAsync(0x11, 0x56); break;               // Ctrl + V
            case "undo": await DesktopKeysAsync(0x11, 0x5A); break;                // Ctrl + Z
            case "new-folder": await DesktopKeysAsync(0x11, 0x10, 0x4E); break;    // Ctrl + Maj + N (avec renommage)
            case "icons-toggle":
                // commande « Afficher les icônes du bureau » de la vue du bureau
                var view = GetParent(_desktopList);
                if (view != IntPtr.Zero) PostMessage(view, 0x0111 /* WM_COMMAND */, new IntPtr(0x7402), IntPtr.Zero);
                break;
            case "new-text":
                File.WriteAllText(UniqueName(desktop, "Nouveau document texte", ".txt"), "");
                break;
            case "new-bat":
                File.WriteAllText(UniqueName(desktop, "Nouveau script", ".bat"), "@echo off\r\n\r\npause\r\n");
                break;
            case "new-ps1":
                // UTF-8 avec BOM : PowerShell 5 lit alors correctement les accents
                File.WriteAllText(UniqueName(desktop, "Nouveau script", ".ps1"), "\r\n", new System.Text.UTF8Encoding(true));
                break;
            case "terminal":
                OpenTerminal(desktop);
                break;
            case "item-open":
                foreach (var p in _paths) Shell.Open(p);
                break;
            case "item-admin":
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_paths[0]) { UseShellExecute = true, Verb = "runas" });
                break;
            case "item-location":
                var target = ShortcutTarget(_paths[0]);
                if (!string.IsNullOrEmpty(target))
                    System.Diagnostics.Process.Start(SystemPaths.Explorer, $"/select,\"{target}\"");
                break;
            case "item-terminal": OpenTerminal(_paths[0]); break;
            case "item-cut": SetFileClipboard(cut: true); break;
            case "item-copy": SetFileClipboard(cut: false); break;
            case "item-path":
                System.Windows.Clipboard.SetText(string.Join("\r\n", Array.ConvertAll(_paths, p => $"\"{p}\"")));
                break;
            case "item-shortcut":
                foreach (var p in _paths) CreateShortcut(p, desktop);
                break;
            // l'icône est sélectionnée dans le bureau : touches de l'Explorateur sur la sélection
            case "item-rename": await DesktopKeysAsync(0x71); break;        // F2
            case "item-delete": await DesktopKeysAsync(0x2E); break;        // Suppr (corbeille)
            case "item-props": await DesktopKeysAsync(0x12, 0x0D); break;   // Alt + Entrée
            case "display": Shell.Open("ms-settings:display"); break;
            case "personalize": Shell.Open("ms-settings:personalization"); break;
        }
    }

    /// <summary>Fichiers dans le presse-papiers, comme Couper / Copier de l'Explorateur.</summary>
    private void SetFileClipboard(bool cut)
    {
        var files = new System.Collections.Specialized.StringCollection();
        files.AddRange(_paths);
        var data = new System.Windows.DataObject();
        data.SetFileDropList(files);
        // 2 = déplacer (couper), 5 = copier
        data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(cut ? 2 : 5)));
        System.Windows.Clipboard.SetDataObject(data, true);
    }

    private static string? ShortcutTarget(string lnk)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell");
        if (type == null) return null;
        dynamic sh = Activator.CreateInstance(type)!;
        return (string?)sh.CreateShortcut(lnk).TargetPath;
    }

    /// <summary>« Nom - Raccourci.lnk » sur le bureau (comme Windows).</summary>
    private static void CreateShortcut(string path, string desktop)
    {
        var name = Path.GetFileNameWithoutExtension(path) + " - Raccourci";
        var dest = UniqueName(desktop, name, ".lnk");
        if (string.Equals(Path.GetExtension(path), ".lnk", StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(path, dest); // raccourci d'un raccourci : une copie
            return;
        }
        var type = Type.GetTypeFromProgID("WScript.Shell");
        if (type == null) return;
        dynamic sh = Activator.CreateInstance(type)!;
        dynamic link = sh.CreateShortcut(dest);
        link.TargetPath = path;
        link.WorkingDirectory = Path.GetDirectoryName(path) ?? "";
        link.Save();
    }

    private static string UniqueName(string dir, string name, string ext)
    {
        var path = Path.Combine(dir, name + ext);
        for (int i = 2; File.Exists(path) || Directory.Exists(path); i++) path = Path.Combine(dir, $"{name} ({i}){ext}");
        return path;
    }

    private static void OpenTerminal(string dir)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("wt.exe") { UseShellExecute = true, ArgumentList = { "-d", dir } });
        }
        catch
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(SystemPaths.Of("powershell.exe"))
                { UseShellExecute = true, WorkingDirectory = dir });
            }
            catch
            {
                // ignoré
            }
        }
    }

    /// <summary>Met le bureau au premier plan puis envoie la combinaison de touches (marquée : nos crochets l'ignorent).</summary>
    private async Task DesktopKeysAsync(params ushort[] keys)
    {
        if (_desktopList == IntPtr.Zero) return;
        var top = GetAncestor(_desktopList, 2 /* GA_ROOT */);
        Native.ForceForeground(top != IntPtr.Zero ? top : _desktopList);
        await Task.Delay(90);
        var m = InputHooks.Marker;
        var inputs = new Native.INPUT[keys.Length * 2];
        for (int i = 0; i < keys.Length; i++)
        {
            inputs[i] = Native.Key(keys[i], false, m);
            inputs[keys.Length * 2 - 1 - i] = Native.Key(keys[i], true, m);
        }
        Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Native.INPUT>());
    }
}
