using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace LightStart;

/// <summary>Fenêtre de paramètres (verre sombre dessiné par newback).</summary>
public partial class SettingsWindow : Window
{
    private readonly ObservableCollection<AppEntry> _pinned = new();
    private bool _loading = true;

    private static App CurrentApp => (App)Application.Current;
    private static AppSettings S => App.Settings;

    public SettingsWindow()
    {
        InitializeComponent();
        PinnedItems.ItemsSource = _pinned;

        var v = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = $"newback V{v?.Major ?? 1}";
        AboutVersion.Text = $"Version V{v?.Major ?? 1} ({v?.ToString(3)}) · .NET {Environment.Version.ToString(2)}";

        SourceInitialized += (_, _) => ApplyBackdrop();
        LoadValues();
        LoadHome();
        _homeClock.Tick += (_, _) => UpdateHomeClock();
        _homeClock.Start();
        Closed += (_, _) => _homeClock.Stop();
        if (Motion.Reduced) foreach (var star in new[] { Star0, Star1, Star2, Star3 }) star.Visibility = Visibility.Collapsed;
        Loaded += (_, _) => ShowPage("Home"); // animation d'entrée de l'accueil
        _loading = false;
    }

    // ------------------------------------------------------------ Accueil
    private readonly System.Windows.Threading.DispatcherTimer _homeClock = new() { Interval = TimeSpan.FromSeconds(20) };
    private static readonly System.Globalization.CultureInfo Fr = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");

    private static readonly (string title, string text)[] Tips =
    {
        ("Ctrl + Alt + B", "Revient à la barre de Windows, ou reprend celle de newback, à tout moment."),
        ("Win + X", "Le clic droit sur Démarrer (ou Win + X) ouvre le menu rapide : outils système, terminal, alimentation."),
        ("Recherche par initiales", "Dans le menu Démarrer, « vsc » trouve Visual Studio Code. Entrée lance la première appli."),
        ("Concentration", "Clique sur l'horloge de la barre : un minuteur de concentration t'attend sous le calendrier."),
        ("Plusieurs lecteurs", "Les flèches ‹ › du lecteur passent de Spotify au navigateur, et inversement."),
        ("Applis en arrière-plan", "La flèche ^ de la barre liste les applis cachées ; clic droit pour les fermer."),
        ("Lancer en administrateur", "Ctrl + Maj + Entrée dans la recherche lance l'appli en administrateur."),
    };

    private void LoadHome()
    {
        string name = UserInfo.DisplayName();
        string first = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? name;
        SideName.Text = name;
        SideInitials.Text = HomeInitials.Text = UserInfo.Initials(name);
        var pic = UserInfo.Picture();
        if (pic != null)
        {
            SideAvatar.Fill = new ImageBrush(pic) { Stretch = Stretch.UniformToFill };
            HomeAvatar.Fill = new ImageBrush(pic) { Stretch = Stretch.UniformToFill };
        }
        var build = Environment.OSVersion.Version.Build;
        SideOs.Text = build >= 22000 ? "Windows 11" : "Windows 10";
        ChipOs.Text = $"{SideOs.Text} · {build}";
        _firstName = first;
        var tip = Tips[new Random().Next(Tips.Length)];
        TipTitle.Text = tip.title;
        TipText.Text = tip.text;
        UpdateHomeClock();
    }

    private string _firstName = "";

    private void UpdateHomeClock()
    {
        var now = DateTime.Now;
        string hello = now.Hour >= 18 || now.Hour < 5 ? "Bonsoir" : "Bonjour";
        HomeGreeting.Text = $"{hello}, {_firstName}";
        var date = now.ToString("dddd d MMMM", Fr);
        HomeDate.Text = $"{char.ToUpper(date[0])}{date[1..]} · {now:HH:mm}";
        var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
        ChipUptime.Text = up.TotalHours >= 24
            ? $"Allumé depuis {(int)up.TotalDays} j {up.Hours} h"
            : $"Allumé depuis {(int)up.TotalHours} h {up.Minutes:00}";
    }

    // ------------------------------------------------------------ Navigation
    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { CommandParameter: string page } || Pages == null) return;
        ShowPage(page);
    }

    private void Tile_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string page) return;
        foreach (var rb in FindNavItems())
            if (rb.CommandParameter as string == page) { rb.IsChecked = true; return; }
    }

    private IEnumerable<RadioButton> FindNavItems() =>
        ((Panel)NavHome.Parent).Children.OfType<RadioButton>();

    private void ShowPage(string page)
    {
        foreach (var child in Pages.Children.OfType<FrameworkElement>())
            child.Visibility = child.Name == "Page" + page ? Visibility.Visible : Visibility.Collapsed;
        PageScroll.ScrollToVerticalOffset(0);
        if (page == "Home") UpdateHomeClock();

        // entrée en cascade : chaque bloc (et chaque tuile) monte en fondu, l'un après l'autre
        if (Pages.Children.OfType<FrameworkElement>().FirstOrDefault(c => c.Name == "Page" + page) is not Panel current) return;
        int i = 0;
        foreach (UIElement el in current.Children)
        {
            if (el is System.Windows.Controls.Primitives.UniformGrid grid)
                foreach (UIElement tile in grid.Children) Enter(tile, i++ * 16);
            else
                Enter(el, i++ * 16);
        }
    }



    private void Enter(UIElement el, double delayMs)
    {
        if (el is Canvas) return; // décor
        if (el.RenderTransform is not TranslateTransform tt || tt.IsFrozen)
        {
            tt = new TranslateTransform();
            el.RenderTransform = tt;
        }
        delayMs = Math.Min(delayMs, 120); // la page est utilisable tout de suite
        // Pendant l'animation, l'élément est dessiné une fois puis déplacé comme une image : beaucoup plus fluide
        // sur une fenêtre transparente (sinon tout le contenu est redessiné à chaque image).
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        el.CacheMode = new BitmapCache(dpi) { SnapsToDevicePixels = true };
        Motion.Fade(el, 1, 220, delayMs, from: 0);
        Motion.To(tt, TranslateTransform.YProperty, 0, delayMs: delayMs, from: 10, done: () => el.CacheMode = null); // texte net une fois arrivé
    }

    // ------------------------------------------------------------ Fond verre
    private string _wallKey = "";
    private IntPtr _wallScreen;

    /// <summary>
    /// Verre sombre : le fond d'écran flouté, calculé une seule fois. La fenêtre glisse dessus (voir AlignGlass),
    /// donc la déplacer ou l'agrandir ne recalcule rien.
    /// </summary>
    public void ApplyBackdrop()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        int dark = 1; // cette fenêtre est toujours en verre sombre
        Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        Background = new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x18));

        var screen = Screens.Of(hwnd);
        _wallScreen = screen.Handle;
        if (S.Transparency == "Aucune") ShowGlass(null);
        else if (WallpaperGlass.Key(screen, screen.BoundsDip) is var key && key != _wallKey)
        {
            _wallKey = key;
            ShowGlass(WallpaperGlass.Under(screen, screen.BoundsDip, decodeWidth: 480, radius: 9));
        }
        else SetVeil();
        AlignGlass();
    }

    private double _behind = -1;

    internal void ShowGlass(WallpaperGlass.Piece? glass)
    {
        if (glass == null) _wallKey = "";
        WallImage.Source = glass?.Image;
        (WallImage.Width, WallImage.Height) = (glass?.Place.Width ?? 0, glass?.Place.Height ?? 0);
        _wallAt = glass?.Place.TopLeft ?? default;
        _behind = glass?.Brightness ?? -1;
        SetVeil();
    }

    private void SetVeil()
    {
        var tint = Color.FromArgb(S.Transparency == "Forte" ? (byte)0x80 : (byte)0xA6, 0x10, 0x10, 0x16);
        GlassVeil.Background = _behind < 0 ? Brushes.Transparent : new SolidColorBrush(Glass.ReadableTint(tint, _behind, light: false));
    }

    private Point _wallAt;

    /// <summary>L'image reste immobile par rapport à l'écran pendant que la fenêtre bouge, comme à travers une vraie vitre.</summary>
    private void AlignGlass()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !Native.GetWindowRect(hwnd, out var r)) return;
        var screen = Screens.Of(hwnd);
        if (screen.Handle != _wallScreen && WindowState != WindowState.Minimized) { ApplyBackdrop(); return; } // passée sur un autre écran
        Canvas.SetLeft(WallImage, _wallAt.X - (r.Left - screen.Bounds.Left) / screen.Scale - Frame.Margin.Left);
        Canvas.SetTop(WallImage, _wallAt.Y - (r.Top - screen.Bounds.Top) / screen.Scale - Frame.Margin.Top);
    }

    protected override void OnLocationChanged(EventArgs e)
    {
        base.OnLocationChanged(e);
        AlignGlass();
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        bool max = WindowState == WindowState.Maximized;
        // agrandie, Windows fait dépasser la fenêtre de l'épaisseur de son bord
        Frame.Margin = new Thickness(max ? 8 : 0);
        GlassRim.Visibility = max ? Visibility.Collapsed : Visibility.Visible;
        MaximizeButton.Content = max ? "\uE923" : "\uE922";
        MaximizeButton.ToolTip = max ? "Restaurer" : "Agrandir";
        AlignGlass();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    // ------------------------------------------------------------ Valeurs
    private void LoadValues()
    {
        WinKeySwitch.IsChecked = S.InterceptWinKey;
        StartButtonSwitch.IsChecked = S.InterceptStartButton;
        QuickSwitch.IsChecked = S.InterceptQuickSettings;
        AutoStartSwitch.IsChecked = AppSettings.StartWithWindows;
        RecoSwitch.IsChecked = S.ShowRecent;
        GreetingSwitch.IsChecked = S.ShowGreeting;
        BarSwitch.IsChecked = S.ReplaceTaskbar;
        IslandSwitch.IsChecked = S.DynamicIsland;
        DesktopMenuSwitch.IsChecked = S.CustomDesktopMenu;
        (S.ThemeMode switch { "Sombre" => ModeDark, "Clair" => ModeLight, _ => ModeAuto }).IsChecked = true;
        AnimationsSwitch.IsChecked = S.Animations;
        MediaSwitch.IsChecked = S.WidgetMedia;
        BarWidthSlider.Value = Math.Clamp(S.TaskbarWidth, 50, 100);
        BarWidthValue.Text = $"{(int)BarWidthSlider.Value} %";
        AllScreensSwitch.IsChecked = S.BarAllScreens;
        SecondsSwitch.IsChecked = S.ClockSeconds;
        BarOpacitySlider.Value = S.BarOpacity;
        BarOpacityValue.Text = $"{S.BarOpacity} %";
        BarIconSlider.Value = S.BarIconSize;
        BarIconValue.Text = $"{S.BarIconSize} px";
        Choose(AlignChoice, S.BarAlign);
        Choose(LogoChoice, S.StartLogo);

        (S.Transparency switch { "Forte" => TrStrong, "Aucune" => TrNone, _ => TrMedium }).IsChecked = true;
        (S.Position switch { "Left" => PosLeft, "Center" => PosCenter, _ => PosAuto }).IsChecked = true;

        BlurSlider.Value = Math.Clamp(S.BlurRadius, 10, 90);
        BlurValue.Text = ((int)BlurSlider.Value).ToString();
        BlurSlider.IsEnabled = S.Transparency != "Aucune";

        RefreshPinned();
    }

    private static void Choose(Panel group, string value)
    {
        var items = group.Children.OfType<RadioButton>().ToList();
        (items.Find(r => r.Tag as string == value) ?? items[0]).IsChecked = true;
    }

    public void RefreshPinned()
    {
        var map = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in CurrentApp.Apps) map.TryAdd(a.ParsingName, a);
        _pinned.Clear();
        foreach (var id in S.Pinned)
            if (map.TryGetValue(id, out var a)) _pinned.Add(a);
        PinnedNone.Visibility = _pinned.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Saved(string message = "Enregistré")
    {
        S.Save();
        StatusText.Text = message;
    }

    // ------------------------------------------------------------ Comportement
    private void WinKey_Click(object sender, RoutedEventArgs e)
    {
        S.InterceptWinKey = WinKeySwitch.IsChecked == true;
        CurrentApp.ApplyHookSettings();
        Saved();
    }

    private void StartButton_Click(object sender, RoutedEventArgs e)
    {
        S.InterceptStartButton = StartButtonSwitch.IsChecked == true;
        CurrentApp.ApplyHookSettings();
        Saved();
    }

    private void Quick_Click(object sender, RoutedEventArgs e)
    {
        S.InterceptQuickSettings = QuickSwitch.IsChecked == true;
        CurrentApp.ApplyHookSettings();
        Saved();
    }

    private void AutoStart_Click(object sender, RoutedEventArgs e)
    {
        AppSettings.StartWithWindows = AutoStartSwitch.IsChecked == true;
        StatusText.Text = AppSettings.StartWithWindows ? "newback démarrera avec Windows" : "Démarrage automatique désactivé";
    }

    // ------------------------------------------------------------ Apparence
    private void Transparency_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string mode }) return;
        S.Transparency = mode;
        BlurSlider.IsEnabled = mode != "Aucune";
        CurrentApp.ApplyThemeAll();
        ApplyBackdrop();
        Saved();
    }

    private void Blur_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (BlurValue == null) return;
        BlurValue.Text = ((int)e.NewValue).ToString();
        if (_loading) return;
        S.BlurRadius = (int)e.NewValue;
        Saved();
    }

    private void Position_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string pos }) return;
        S.Position = pos;
        Saved();
    }

    private void Reco_Click(object sender, RoutedEventArgs e)
    {
        S.ShowRecent = RecoSwitch.IsChecked == true;
        Saved();
        CurrentApp.Menu?.RefreshContent();
    }

    private void Greeting_Click(object sender, RoutedEventArgs e)
    {
        S.ShowGreeting = GreetingSwitch.IsChecked == true;
        Saved();
        CurrentApp.Menu?.RefreshContent();
    }

    // ------------------------------------------------------------ Barre des tâches
    private void Bar_Click(object sender, RoutedEventArgs e)
    {
        S.ReplaceTaskbar = BarSwitch.IsChecked == true;
        Saved(S.ReplaceTaskbar ? "Barre des tâches newback activée" : "Barre des tâches de Windows rétablie");
        CurrentApp.SetTaskbarReplaced(S.ReplaceTaskbar);
    }

    /// <summary>La barre a été changée ailleurs (Ctrl + Alt + B).</summary>
    public void ShowBarState() => BarSwitch.IsChecked = S.ReplaceTaskbar;

    // ------------------------------------------------------------ Mode et animations
    private void ThemeMode_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string mode }) return;
        S.ThemeMode = mode;
        Saved(mode == "Auto" ? "Mode : comme Windows" : $"Mode {mode.ToLowerInvariant()}");
        CurrentApp.ApplyThemeAll();
    }

    private void Animations_Click(object sender, RoutedEventArgs e)
    {
        S.Animations = AnimationsSwitch.IsChecked == true;
        Saved(S.Animations ? "Animations activées" : "Animations coupées");
    }

    // ------------------------------------------------------------ Windows Terminal
    private void TerminalApply_Click(object sender, RoutedEventArgs e) => Saved(TerminalTheme.Apply());
    private void TerminalRestore_Click(object sender, RoutedEventArgs e) => Saved(TerminalTheme.Restore());

    private void DesktopMenu_Click(object sender, RoutedEventArgs e)
    {
        S.CustomDesktopMenu = DesktopMenuSwitch.IsChecked == true;
        Saved(S.CustomDesktopMenu ? "Menu du bureau newback activé" : "Menu du bureau de Windows");
        CurrentApp.ApplyHookSettings();
    }

    private void Island_Click(object sender, RoutedEventArgs e)
    {
        S.DynamicIsland = IslandSwitch.IsChecked == true;
        Saved(S.DynamicIsland ? "Dynamic Island activée" : "Dynamic Island désactivée");
        CurrentApp.SetIsland(S.DynamicIsland);
    }

    private void BarWidth_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (BarWidthValue == null) return;
        BarWidthValue.Text = $"{(int)e.NewValue} %";
        if (_loading) return;
        S.TaskbarWidth = (int)e.NewValue;
        Saved();
        foreach (var b in CurrentApp.Bars) b.PlaceBar();
    }

    // ---- Forme de la barre ----
    private void StyleBars(string message = "Enregistré")
    {
        Saved(message);
        foreach (var b in CurrentApp.Bars) b.ApplyStyle();
    }

    private void AllScreens_Click(object sender, RoutedEventArgs e)
    {
        S.BarAllScreens = AllScreensSwitch.IsChecked == true;
        Saved(S.BarAllScreens ? "newback sur tous les écrans" : "newback sur l'écran principal");
        if (S.ReplaceTaskbar) CurrentApp.SetTaskbarReplaced(true);
    }

    private void Seconds_Click(object sender, RoutedEventArgs e)
    {
        S.ClockSeconds = SecondsSwitch.IsChecked == true;
        StyleBars();
    }

    private void Align_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string align }) return;
        S.BarAlign = align;
        StyleBars();
    }

    private void Logo_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string logo }) return;
        S.StartLogo = logo;
        StyleBars();
    }

    private void BarIcon_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (BarIconValue == null) return;
        BarIconValue.Text = $"{(int)e.NewValue} px";
        if (_loading) return;
        S.BarIconSize = (int)e.NewValue;
        StyleBars();
    }

    private void BarOpacity_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (BarOpacityValue == null) return;
        BarOpacityValue.Text = $"{(int)e.NewValue} %";
        if (_loading) return;
        S.BarOpacity = (int)e.NewValue;
        Saved();
        CurrentApp.ApplyThemeAll();
    }

    private void Widget_Click(object sender, RoutedEventArgs e)
    {
        S.WidgetMedia = MediaSwitch.IsChecked == true;
        Saved();
        CurrentApp.Taskbar?.ApplyWidgetSettings();
    }

    // ------------------------------------------------------------ Épinglées
    private void MovePinned(object sender, int delta)
    {
        if (sender is not FrameworkElement { DataContext: AppEntry app }) return;
        var list = S.Pinned;
        int i = list.FindIndex(x => string.Equals(x, app.ParsingName, StringComparison.OrdinalIgnoreCase));
        if (i < 0) return;
        if (delta == 0)
        {
            list.RemoveAt(i);
        }
        else
        {
            int j = i + delta;
            if (j < 0 || j >= list.Count) return;
            (list[i], list[j]) = (list[j], list[i]);
        }
        Saved();
        RefreshPinned();
        FillPinCandidates();
        CurrentApp.Menu?.RefreshContent();
    }

    /// <summary>Ouvre / ferme la liste des applis à épingler.</summary>
    private void PinAdd_Click(object sender, RoutedEventArgs e)
    {
        bool open = PinPicker.Visibility != Visibility.Visible;
        PinPicker.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        PinAddText.Text = open ? "Terminer" : "Ajouter des applications";
        if (!open) return;
        PinSearch.Text = "";
        FillPinCandidates();
        Motion.Fade(PinPicker, 1, from: 0);
        PinSearch.Focus();
    }

    private void PinSearch_Changed(object sender, TextChangedEventArgs e) => FillPinCandidates();

    /// <summary>Toutes les applis pas encore épinglées, filtrées par la recherche (mots qui commencent pareil).</summary>
    private void FillPinCandidates()
    {
        if (PinPicker.Visibility != Visibility.Visible) return;
        var pinned = new HashSet<string>(S.Pinned, StringComparer.OrdinalIgnoreCase);
        var q = AppEntry.Normalize(PinSearch.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        PinCandidates.ItemsSource = CurrentApp.Apps
            .Where(a => !pinned.Contains(a.ParsingName))
            .Where(a =>
            {
                if (q.Length == 0) return true;
                var words = AppEntry.Normalize(a.Name).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                return q.All(w => words.Any(x => x.StartsWith(w, StringComparison.Ordinal)));
            })
            .GroupBy(a => a.ParsingName, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private void PinCandidate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: AppEntry app }) return;
        if (!S.Pinned.Contains(app.ParsingName, StringComparer.OrdinalIgnoreCase)) S.Pinned.Add(app.ParsingName);
        Saved("Épinglée : " + app.Name);
        RefreshPinned();
        FillPinCandidates();
        CurrentApp.Menu?.RefreshContent();
    }

    private void PinUp_Click(object sender, RoutedEventArgs e) => MovePinned(sender, -1);
    private void PinDown_Click(object sender, RoutedEventArgs e) => MovePinned(sender, +1);
    private void PinRemove_Click(object sender, RoutedEventArgs e) => MovePinned(sender, 0);

    // ------------------------------------------------------------ Maintenance
    private void Reload_Click(object sender, RoutedEventArgs e)
    {
        CurrentApp.Reload();
        StatusText.Text = "Liste des applications rechargée";
    }

    private void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        S.LaunchCounts.Clear();
        Saved("Historique effacé");
        CurrentApp.Menu?.RefreshContent();
    }

    private void ResetIcon_Click(object sender, RoutedEventArgs e)
    {
        CurrentApp.ResetQuickLearning();
        StatusText.Text = "Cliquez une fois sur l'icône réseau/son de la barre des tâches pour la réapprendre";
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var dir = AppSettings.Dir;
        Directory.CreateDirectory(dir);
        try { Process.Start(SystemPaths.Explorer, $"\"{dir}\""); } catch { }
    }

    private void Quit_Click(object sender, RoutedEventArgs e) => CurrentApp.Quit();
}
