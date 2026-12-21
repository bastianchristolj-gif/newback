using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LightStart.Tests;

/// <summary>Dessine la barre et les paramètres dans des PNG, sans jamais les afficher à l'écran.</summary>
internal static class Images
{
    public static int Draw(string folder)
    {
        Directory.CreateDirectory(folder);
        AppSettings.DirForTests = Path.Combine(folder, "reglages");
        var app = new App();
        app.InitializeComponent();
        System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(app.Dispatcher));
        var part = Environment.GetEnvironmentVariable("NEWBACK_PARTIE"); // une seule partie, plus rapide
        if (part == "ile") return Island(folder) ? 0 : 1;
        if (part == "place") return Place();
        if (part == "reglages") return SettingsLive(folder);
        if (part == "mesure") return Measure();
        if (part == "centre") return ControlCenter(folder) ? 0 : 1;
        if (part == "panneaux") return Panels(folder) ? 0 : 1;
        if (part == "menus") return Menus(folder) ? 0 : 1;
        if (part == "barres" || part == null)
        {
            foreach (var (mode, paper) in new[] { ("Sombre", "couleur"), ("Sombre", "clair"), ("Clair", "couleur"), ("Clair", "sombre") })
            {
                App.Settings.ThemeMode = mode;
                Refresh();
                Bar(folder, $"{mode}-{paper}", 1440, 8, paper);
            }
            App.Settings.ThemeMode = "Sombre";
            Refresh();
            Bar(folder, "etroit", 1080, 34, "couleur");
            App.Settings.ClockSeconds = true;
            Bar(folder, "secondes", 1440, 14, "couleur");
            foreach (var (page, height, paper) in new[] { ("Home", 780.0, "couleur"), ("Appearance", 860, "couleur"), ("Taskbar", 1000, "clair"), ("About", 560, "sombre") })
                Page(folder, page, height, paper);
            if (part != null) return 0;
        }
        bool island = Island(folder) & ControlCenter(folder) & Panels(folder) & Menus(folder);        return island ? 0 : 1;
    }

    private static void Refresh() => Theme.Apply(Theme.StyleIsLight, true, App.Settings.Transparency);

    private static WallpaperGlass.Piece Behind(string paper, Rect screen, Rect area, int radius)
    {
        using var art = Wallpaper(paper);
        return WallpaperGlass.Crop(ToWpf(art), screen, area, radius);
    }

    private static void Bar(string folder, string name, double width, int apps, string paper)
    {
        var w = new TaskbarWindow();
        w.ApplyTheme();
        w.Width = width;
        w.Height = 48;
        var windows = new List<AppWindow>();
        var exes = Directory.GetFiles(Environment.SystemDirectory, "*.exe").Where(f => new FileInfo(f).Length > 150_000).Take(apps).ToArray();
        for (int i = 0; i < exes.Length; i++) windows.Add(new AppWindow { Hwnd = i + 1, ExePath = exes[i], Title = "Fenêtre " + i });
        w.UpdateItems(windows);
        w.ApplyWidgetSettings();
        w.ApplyStyle();
        w.ShowGlass(Behind(paper, new Rect(0, 0, width, 900), new Rect(0, 852, width, 48), 2));
        ((System.Collections.ObjectModel.ObservableCollection<TaskItem>)((ItemsControl)w.FindName("TaskList")).ItemsSource)[1].IsActive = true;
        var view = (FrameworkElement)w.Content;
        System.Windows.Documents.TextElement.SetForeground(view, (Brush)Application.Current.Resources["Fg"]);
        w.Content = null; // dans une fenêtre invisible à elle, pour que les animations tournent vraiment
        using var host = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("test") { ParentWindow = new IntPtr(-3), Width = (int)width, Height = 48 });
        host.RootVisual = view;
        Program.Wait(300);
        Save(view, width, 48, Path.Combine(folder, $"barre-{name}.png"));
        w.Close();
    }

    private static void Page(string folder, string page, double height, string paper)
    {
        var w = new SettingsWindow { Width = 1020, Height = height };
        typeof(SettingsWindow).GetMethod("ShowPage", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, new object[] { page });
        w.ShowGlass(Behind(paper, new Rect(0, 0, 1020, height), new Rect(0, 0, 1020, height), 5));
        var pages = (Panel)w.FindName("Pages");
        foreach (var c in pages.Children.OfType<Panel>().Where(c => c.Visibility == Visibility.Visible))
            foreach (UIElement el in c.Children) { el.BeginAnimation(UIElement.OpacityProperty, null); el.Opacity = 1; el.RenderTransform = null; el.CacheMode = null; }
        Save((FrameworkElement)w.Content, 1020, height, Path.Combine(folder, $"page-{page}.png"));
        w.Close();
    }

    /// <summary>Le centre de contrôle sur trois fonds, en sombre et en clair, sur un PC fixe puis sur un portable.</summary>
    private static bool ControlCenter(string folder)
    {
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        bool ok = true;
        void Say(bool good, string what) { ok &= good; Console.WriteLine($"{(good ? "OK    " : "ECHEC ")} {what}"); }
        var mode = App.Settings.ThemeMode;
        using var art = Wallpaper("couleur");
        var media = new MediaInfo
        {
            Title = "Morceau d'essai avec un titre plutôt long", Artist = "Artiste", SourceApp = "Lecteur", Playing = true, Count = 2,
            Position = TimeSpan.FromSeconds(83), Duration = TimeSpan.FromSeconds(227), CanSeek = true, CanNext = true, CanPrevious = true,
            Cover = ToWpf(art), CoverColor = Color.FromRgb(0xFF, 0x7A, 0x3D),
        };
        foreach (var (name, paper, light, laptop, playing) in new[]
                 { ("fixe", "couleur", false, false, true), ("vide", "sombre", false, false, false), ("portable", "clair", true, true, true), ("nuit", "clair", false, true, false) })
        {
            App.Settings.ThemeMode = light ? "Clair" : "Sombre";
            Theme.Apply(light, true, "Moyenne");
            var w = new ControlCenterWindow();
            T Get<T>(string n) => (T)w.FindName(n);
            void Set(string field, object v) => typeof(ControlCenterWindow).GetField(field, Hidden)!.SetValue(w, v);
            Get<TextBlock>("NetState").Text = laptop ? "Wi-Fi" : "Ethernet";
            Get<System.Windows.Controls.Primitives.ToggleButton>("NetTile").IsChecked = true;
            Get<System.Windows.Controls.Primitives.ToggleButton>("DarkTile").IsChecked = !light;
            Get<TextBlock>("DarkState").Text = light ? "Désactivé" : "Activé";
            Set("_wifiAvailable", laptop);
            Set("_bluetoothAvailable", laptop);
            Get<System.Windows.Controls.Primitives.ToggleButton>("WifiTile").IsChecked = true;
            Get<TextBlock>("WifiState").Text = "Activé";
            Get<TextBlock>("BluetoothState").Text = "Désactivé";
            Get<UIElement>("BatteryTile").Visibility = laptop ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("BatteryState").Text = "82 %, en charge";
            Get<UIElement>("BrightnessRow").Visibility = laptop ? Visibility.Visible : Visibility.Collapsed;
            Set("_updating", true); // jamais le vrai volume ni la vraie luminosité
            Get<Slider>("VolumeSlider").Value = name == "vide" ? 0 : 46;
            Get<TextBlock>("VolumeValue").Text = name == "vide" ? "0 %" : "46 %";
            Get<Slider>("BrightnessSlider").Value = 80;
            typeof(ControlCenterWindow).GetMethod("ArrangeTiles", Hidden)!.Invoke(w, null);
            Get<MediaPlayerCard>("Player").ShowMedia(playing ? media : null);

            var root = Get<FrameworkElement>("Root");
            root.Measure(new Size(w.Width, double.PositiveInfinity));
            double h = Math.Ceiling(root.DesiredSize.Height);
            using var small = Wallpaper(paper);
            using var back = new System.Drawing.Bitmap(small, (int)w.Width, (int)h);
            using var rgb = back.Clone(new System.Drawing.Rectangle(0, 0, back.Width, back.Height), System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            var glass = Get<Image>("GlassImage");
            glass.Source = Glass.Frost(rgb, 1, 46);
            (glass.Width, glass.Height) = (w.Width, h);
            Get<UIElement>("GlassLayer").Visibility = Visibility.Visible;
            w.UpdateTint();
            var view = (FrameworkElement)w.Content;
            System.Windows.Documents.TextElement.SetForeground(view, (Brush)Application.Current.Resources["Fg"]);
            System.Windows.Documents.TextElement.SetFontSize(view, w.FontSize);
            System.Windows.Documents.TextElement.SetFontFamily(view, w.FontFamily);
            w.Content = null; // dans une fenêtre invisible à elle, pour que les animations tournent vraiment
            using var host = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("test") { ParentWindow = new IntPtr(-3), Width = (int)w.Width, Height = (int)h });
            host.RootVisual = view;
            Program.Wait(500);
            Save(view, w.Width, h, Path.Combine(folder, $"centre-{name}.png"), ToWpf(rgb));
            bool lit = Get<Panel>("Tiles").Children.OfType<System.Windows.Controls.Primitives.ToggleButton>()
                .Where(t => t.Visibility == Visibility.Visible)
                .All(t => Math.Abs(((UIElement)t.Template.FindName("On", t)).Opacity - (t.IsChecked == true ? 1 : 0)) < 0.01);
            Say(lit, $"{name} : la couleur des pastilles suit l'état");

            int shown = Get<Panel>("Tiles").Children.OfType<UIElement>().Count(t => t.Visibility == Visibility.Visible);
            Say(shown == (laptop ? 4 : 2), $"{name} : seules les tuiles utiles sont là ({shown})");
            Say(Get<UIElement>("Player").Visibility == (playing ? Visibility.Visible : Visibility.Collapsed), $"{name} : le lecteur suit la lecture");
            w.Close();
        }
        App.Settings.ThemeMode = mode;
        Refresh();
        // la même carte dans la fenêtre du widget musique
        var fly = new MediaFlyoutWindow();
        ((MediaPlayerCard)fly.FindName("Player")).ShowMedia(media);
        var flyRoot = (FrameworkElement)fly.FindName("Root");
        flyRoot.Measure(new Size(fly.Width, double.PositiveInfinity));
        Save((FrameworkElement)fly.Content, fly.Width, Math.Ceiling(flyRoot.DesiredSize.Height), Path.Combine(folder, "widget-musique.png"));
        fly.Close();
        return ok;
    }

    /// <summary>Menu Démarrer, applis en arrière-plan, horloge et notification, sur fonds coloré, clair et sombre.</summary>
    private static bool Panels(string folder)
    {
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        bool ok = true;
        void Say(bool good, string what) { ok &= good; Console.WriteLine($"{(good ? "OK    " : "ECHEC ")} {what}"); }
        var mode = App.Settings.ThemeMode;
        var exes = Directory.GetFiles(Environment.SystemDirectory, "*.exe").Where(f => new FileInfo(f).Length > 150_000).Take(24).ToArray();
        var names = new[] { "Explorateur", "Discord", "Visual Studio Code", "Spotify", "Opera GX", "Steam", "Paramètres", "Un nom vraiment très long pour voir" };
        AppEntry Fake(int k) => new(names[k % names.Length], exes[k % exes.Length], exes[k % exes.Length]) { Icon = IconLoader.Get(exes[k % exes.Length]) };

        void Draw(GlassPanel w, string name, string paper, double h, Action? settle = null)
        {
            using var small = Wallpaper(paper);
            using var back = new System.Drawing.Bitmap(small, (int)w.Width, (int)h);
            using var rgb = back.Clone(new System.Drawing.Rectangle(0, 0, back.Width, back.Height), System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            var glass = (Image)w.FindName("GlassImage");
            glass.Source = Glass.Frost(rgb, 1, 46);
            (glass.Width, glass.Height) = (w.Width, h);
            ((UIElement)w.FindName("GlassLayer")).Visibility = Visibility.Visible;
            w.UpdateTint();
            var view = (FrameworkElement)w.Content;
            System.Windows.Documents.TextElement.SetForeground(view, (Brush)Application.Current.Resources["Fg"]);
            System.Windows.Documents.TextElement.SetFontSize(view, w.FontSize);
            System.Windows.Documents.TextElement.SetFontFamily(view, w.FontFamily);
            w.Content = null;
            using var host = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("test") { ParentWindow = new IntPtr(-3), Width = (int)w.Width, Height = (int)h });
            host.RootVisual = view;
            Program.Wait(name.StartsWith("demarrer") ? 700 : 400); // les icônes arrivent en arrière-plan
            settle?.Invoke();
            Save(view, w.Width, h, Path.Combine(folder, $"{name}.png"), ToWpf(rgb));
        }

        void Look(bool light) { App.Settings.ThemeMode = light ? "Clair" : "Sombre"; Theme.Apply(light, true, "Moyenne"); }

        foreach (var (name, paper, light, height, view) in new[]
                 {
                     ("demarrer", "couleur", false, 760.0, "Pinned"), ("demarrer-clair", "couleur", true, 760, "Pinned"), ("demarrer-blanc", "clair", false, 760, "Pinned"),
                     ("demarrer-petit", "sombre", false, 696, "Pinned"), ("demarrer-mini", "sombre", false, 552, "Pinned"),
                     ("demarrer-toutes", "couleur", false, 760, "All"), ("demarrer-recherche", "couleur", false, 760, "Search"),
                 })
        {
            Look(light);
            var w = new MainWindow { MinHeight = 0, Height = height };
            var type = typeof(MainWindow);
            w.SetApps(Enumerable.Range(0, 24).Select(k => new AppEntry($"{(char)(65 + k)}ppli {names[k % names.Length]}", exes[k % exes.Length], exes[k % exes.Length])).ToList());
            var pinned = (System.Collections.ObjectModel.ObservableCollection<AppEntry>)type.GetField("_pinned", Hidden)!.GetValue(w)!;
            var recent = (System.Collections.ObjectModel.ObservableCollection<RecentItem>)type.GetField("_recent", Hidden)!.GetValue(w)!;
            Program.Wait(300); // le vrai chargement des fichiers récents, remplacé juste après
            pinned.Clear(); recent.Clear();
            for (int k = 0; k < 18; k++) pinned.Add(Fake(k));
            for (int k = 0; k < 6; k++) recent.Add(new RecentItem(Fake(k + 3), k % 2 == 0 ? "Utilisée récemment" : "Installée il y a 3 jours"));
            ((TextBlock)w.FindName("PinnedEmpty")).Visibility = Visibility.Collapsed;
            ((TextBlock)w.FindName("UserName")).Text = "Camille";
            ((TextBlock)w.FindName("Initials")).Text = "C";
            ((UIElement)w.FindName("AvatarImage")).Visibility = Visibility.Collapsed;
            type.GetMethod("UpdateGreeting", Hidden)!.Invoke(w, null);
            type.GetMethod("FitContent", Hidden)!.Invoke(w, null);
            var show = type.GetMethod("ShowView", Hidden)!;
            show.Invoke(w, new[] { Enum.Parse(show.GetParameters()[0].ParameterType, view), false });
            if (view == "Search")
            {
                var results = (System.Collections.ObjectModel.ObservableCollection<object>)type.GetField("_results", Hidden)!.GetValue(w)!;
                for (int k = 0; k < 5; k++) results.Add(Fake(k));
                results.Add(new SearchResult { Name = "Barre des tâches", Sub = "Paramètres", Glyph = "\uE713" });
                ((ListBox)w.FindName("ResultsList")).SelectedIndex = 0;
            }
            Draw(w, name, paper, height, () =>
            {
                if (view != "Pinned") return;
                var zone = (FrameworkElement)w.FindName("PinnedView");
                var all = (FrameworkElement)VisualTreeHelper.GetParent(w.FindName("Root") as DependencyObject);
                all.Measure(new Size(w.Width, height));
                all.Arrange(new Rect(0, 0, w.Width, height));
                all.UpdateLayout();
                bool shown = ((UIElement)w.FindName("RecentCard")).Visibility == Visibility.Visible;
                // le bas du dernier élément lui-même : sa carte, elle, serait raccourcie sans prévenir
                var last = shown
                    ? (FrameworkElement)((ItemsControl)w.FindName("RecentList")).ItemContainerGenerator.ContainerFromIndex(5)
                    : (FrameworkElement)w.FindName("PinnedScroll");
                double bottom = last.TranslatePoint(new Point(0, last.ActualHeight), zone).Y + 9;
                Say(bottom <= zone.ActualHeight + 0.5, $"{name} : rien n'est coupé (contenu {bottom:0}, place {zone.ActualHeight:0}, recommandées {(shown ? "oui" : "non")})");
            });
            w.Close();
        }

        foreach (var (count, paper, light) in new[] { (3, "sombre", false), (7, "couleur", false), (28, "clair", true), (0, "couleur", false) })
        {
            Look(light);
            var w = new TrayFlyoutWindow();
            w.ShowApps(Enumerable.Range(0, count).Select(k => new TrayApp { Name = names[(k + 1) % names.Length], ExePath = exes[k % exes.Length], Icon = IconLoader.Get(exes[k % exes.Length]) }).ToList());
            var root = (FrameworkElement)w.FindName("Root");
            root.Measure(new Size(w.Width, double.PositiveInfinity));
            double h = Math.Ceiling(root.DesiredSize.Height);
            Draw(w, $"arriere-plan-{count}", paper, h);
            int rows = (int)Math.Ceiling(count / (count <= 3 ? 3.0 : count <= 12 ? 4 : 5));
            Say(h < 100 + 68 * Math.Clamp(rows, 1, 4), $"applis en arrière-plan ({count}) : {w.Width:0} x {h:0}");
            var list = (ItemsControl)w.FindName("AppsList");
            bool named = false;
            void Look2(DependencyObject d)
            {
                named |= d is TextBlock { Text.Length: > 0 };
                for (int k = 0; k < VisualTreeHelper.GetChildrenCount(d); k++) Look2(VisualTreeHelper.GetChild(d, k));
            }
            Look2(list);
            Say(!named, $"applis en arrière-plan ({count}) : aucun nom sous les icônes");
            w.Close();
        }

        foreach (bool light in new[] { false, true })
        {
            Look(light);
            var w = new ClockFlyoutWindow();
            foreach (var m in new[] { "UpdateClock", "BuildMonth", "UpdateFocus" }) typeof(ClockFlyoutWindow).GetMethod(m, Hidden)!.Invoke(w, null);
            var root = (FrameworkElement)w.FindName("Root");
            root.Measure(new Size(w.Width, double.PositiveInfinity));
            Draw(w, light ? "horloge-clair" : "horloge", "couleur", Math.Ceiling(root.DesiredSize.Height));
            w.Close();
        }

        foreach (var (paper, light) in new[] { ("couleur", false), ("clair", false), ("couleur", true) })
        {
            Look(light);
            var w = new ToastWindow();
            w.SetText("Session de concentration terminée", "30 minutes de concentration : bravo ! Faites une pause.");
            using var small = Wallpaper(paper);
            using var back = new System.Drawing.Bitmap(small, (int)w.Width, (int)w.Height);
            using var rgb = back.Clone(new System.Drawing.Rectangle(0, 0, back.Width, back.Height), System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            var glass = (Image)w.FindName("GlassImage");
            glass.Source = Glass.Frost(rgb, 1, 46);
            (glass.Width, glass.Height) = (w.Width, w.Height);
            w.UpdateTint();
            var view = (FrameworkElement)w.Content;
            view.Opacity = 1;
            System.Windows.Documents.TextElement.SetForeground(view, (Brush)Application.Current.Resources["Fg"]);
            System.Windows.Documents.TextElement.SetFontSize(view, 13);
            System.Windows.Documents.TextElement.SetFontFamily(view, w.FontFamily);
            w.Content = null;
            Save(view, w.Width, w.Height, Path.Combine(folder, $"notification-{paper}{(light ? "-clair" : "")}.png"), ToWpf(rgb));
            w.Close();
        }

        // La vraie notification, affichée par Windows mais masquée : pas de focus, bonne place, puis elle disparaît
        {
            Motion.ReducedForTests = false;
            var before = Native.GetForegroundWindow();
            var w = new ToastWindow();
            var h = new System.Windows.Interop.WindowInteropHelper(w).EnsureHandle();
            int cloak = 1;
            Native.DwmSetWindowAttribute(h, 13, ref cloak, sizeof(int));
            bool closed = false;
            w.Closed += (_, _) => closed = true;
            var free = Screens.Primary.WorkDip;
            w.Enter("Essai", "Un texte.", new Point(free.Right, free.Bottom));
            Program.Wait(700);
            Say(w.IsVisible && ((UIElement)w.FindName("Root")).Opacity > 0.99, "notification : affichée");
            Say(Native.GetForegroundWindow() != h && !w.IsActive, "notification : ne prend pas le focus");
            var card = (FrameworkElement)w.FindName("Card");
            var corner = card.PointToScreen(new Point(card.ActualWidth, card.ActualHeight));
            var work = Screens.Primary.Work;
            Say(Math.Abs(work.Right - corner.X - 12 * Screens.Primary.Scale) < 2 && Math.Abs(work.Bottom - corner.Y - 12 * Screens.Primary.Scale) < 2, $"notification : dans le coin (à {work.Right - corner.X:0} et {work.Bottom - corner.Y:0} px)");
            Say(!Ticking(w.Dispatcher), "notification : immobile, plus aucune animation");
            Program.Wait(6200);
            Say(closed, "notification : repart toute seule");
            Motion.ReducedForTests = null;
        }
        App.Settings.ThemeMode = mode;
        Refresh();
        return ok;
    }

    /// <summary>Aperçu des fenêtres, menus du clic droit, info-bulles : en verre, sans se photographier eux-mêmes.</summary>
    private static bool Menus(string folder)
    {
        bool ok = true;
        void Say(bool good, string what) { ok &= good; Console.WriteLine($"{(good ? "OK    " : "ECHEC ")} {what}"); }
        var mode = App.Settings.ThemeMode;
        void Look(bool light) { App.Settings.ThemeMode = light ? "Clair" : "Sombre"; Theme.Apply(light, true, "Moyenne"); }
        static void Hide(IntPtr h) { int cloak = 1; Native.DwmSetWindowAttribute(h, 13, ref cloak, sizeof(int)); }
        static BitmapSource Paper(string paper, double w, double h, out BitmapSource sharp)
        {
            using var small = Wallpaper(paper);
            using var back = new System.Drawing.Bitmap(small, (int)Math.Ceiling(w), (int)Math.Ceiling(h));
            using var rgb = back.Clone(new System.Drawing.Rectangle(0, 0, back.Width, back.Height), System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            sharp = ToWpf(rgb);
            return Glass.Frost(rgb, 1, 46);
        }
        void Draw(Window w, double h, string name, BitmapSource sharp)
        {
            var view = (FrameworkElement)w.Content;
            System.Windows.Documents.TextElement.SetForeground(view, (Brush)Application.Current.Resources["Fg"]);
            System.Windows.Documents.TextElement.SetFontSize(view, w.FontSize);
            System.Windows.Documents.TextElement.SetFontFamily(view, w.FontFamily);
            w.Content = null;
            Save(view, w.Width, h, Path.Combine(folder, name + ".png"), sharp);
        }
        var exes = Directory.GetFiles(Environment.SystemDirectory, "*.exe").Where(f => new FileInfo(f).Length > 150_000).Take(8).ToArray();

        foreach (var (name, paper, light) in new[] { ("apercu", "couleur", false), ("apercu-blanc", "clair", false), ("apercu-clair", "couleur", true) })
        {
            Look(light);
            var w = new WindowPreview();
            w.Fill("Navigateur Opera GX", new[]
            {
                new AppWindow { Hwnd = 1, ExePath = exes[0], Title = "Une page web avec un long titre" },
                new AppWindow { Hwnd = 2, ExePath = exes[1], Title = "Documents" },
            }, Paper(paper, 520, 240, out var sharp));
            var view = (FrameworkElement)w.Content;
            view.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            (w.Width, double h) = (view.DesiredSize.Width, view.DesiredSize.Height);
            var glass = (Image)typeof(WindowPreview).GetField("_glass", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
            (glass.Width, glass.Height) = (520, 240);
            Draw(w, h, name, sharp);
            Say(h < 300, $"{name} : {w.Width:0} x {h:0}, tient dans la bande photographiée");
            w.Close();
        }
        var tall = WindowPreview.SlotFor(0.5);
        var wide = WindowPreview.SlotFor(3);
        Say(tall.H == wide.H && tall.W < wide.W, $"aperçu : cartes de même hauteur ({tall.W:0} et {wide.W:0} de large)");

        foreach (var (name, light, item, make) in new (string, bool, bool, Func<GlassPanel>)[]
                 {
                     ("menu-bureau", false, false, () => new DesktopMenuWindow()), ("menu-bureau-clair", true, false, () => new DesktopMenuWindow()),
                     ("menu-fichier", false, true, () => new DesktopMenuWindow()), ("menu-winx", false, false, () => new PowerMenuWindow()),
                 })
        {
            Look(light);
            var w = make();
            if (item)
            {
                ((UIElement)w.FindName("BgMenu")).Visibility = Visibility.Collapsed;
                ((UIElement)w.FindName("ItemMenu")).Visibility = Visibility.Visible;
                ((TextBlock)w.FindName("ItemName")).Text = "Mon projet";
                ((TextBlock)w.FindName("ItemType")).Text = "Raccourci";
                ((Image)w.FindName("ItemIcon")).Source = IconLoader.Get(exes[0]);
            }
            var root = (FrameworkElement)w.FindName("Root");
            root.Measure(new Size(w.Width, double.PositiveInfinity));
            double h = Math.Ceiling(root.DesiredSize.Height);
            var glass = (Image)w.FindName("GlassImage");
            glass.Source = Paper("couleur", w.Width, h, out var sharp);
            (glass.Width, glass.Height) = (w.Width, h);
            w.UpdateTint();
            Draw(w, h, name, sharp);
            if (w.FindName("Scroller") is ScrollViewer scroller)
            {
                // comme PlaceWindow : le contenu est mesuré sans limite, puis la fenêtre est limitée à l'écran
                var whole = (FrameworkElement)VisualTreeHelper.GetParent(root);
                root.Measure(new Size(w.Width, double.PositiveInfinity));
                whole.Measure(new Size(w.Width, 600));
                whole.Arrange(new Rect(0, 0, w.Width, 600));
                whole.UpdateLayout();
                Say(scroller.ScrollableHeight >= h - 602 && scroller.ViewportHeight <= 600, $"{name} : {w.Width:0} x {h:0}, défile sur un petit écran (visible {scroller.ViewportHeight:0}, à défiler {scroller.ScrollableHeight:0})");
            }
            else Say(h < 690, $"{name} : {w.Width:0} x {h:0}");
            w.Close();
        }

        // Un vrai menu et une vraie info-bulle, ouverts par Windows mais masqués
        foreach (bool light in new[] { false, true })
        {
            Look(light);
            var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.Absolute, HorizontalOffset = 300, VerticalOffset = 200 };
            menu.Items.Add(GlassMenu.Entry("Une page web avec un long titre", "\uE737", () => { }));
            menu.Items.Add(new Separator());
            menu.Items.Add(GlassMenu.Entry("Nouvelle fenêtre", "\uE8A7", () => { }));
            menu.Items.Add(GlassMenu.Entry("Détacher de la barre des tâches", "\uE77A", () => { }));
            menu.Items.Add(new Separator());
            menu.Items.Add(GlassMenu.Entry("Fermer la fenêtre", "\uE711", () => { }));
            var tip = new ToolTip { Content = "Aujourd'hui", Placement = System.Windows.Controls.Primitives.PlacementMode.Absolute, HorizontalOffset = 300, VerticalOffset = 200 };
            foreach (var (name, control) in new (string, Control)[] { ("menu-barre", menu), ("info-bulle", tip) })
            {
                double early = -1;
                RoutedEventHandler opened = (_, _) =>
                {
                    Hide(((System.Windows.Interop.HwndSource)PresentationSource.FromVisual(control)).Handle);
                    early = ((UIElement)VisualTreeHelper.GetChild(control, 0)).Opacity;
                };
                menu.Opened += opened;
                tip.Opened += opened;
                if (control == menu) menu.IsOpen = true; else tip.IsOpen = true;
                Program.Wait(500);
                var surface = (Grid)VisualTreeHelper.GetChild(control, 0);
                var back = surface.Children.OfType<GlassBack>().Single();
                Say(early == 0 && back.HasGlass, $"{name} : photographié avant d'apparaître");
                Say(surface.Opacity > 0.99, $"{name} : apparaît bien");
                back.Show(Paper("couleur", surface.ActualWidth, surface.ActualHeight, out var sharp));
                Shot(surface, surface.ActualWidth, surface.ActualHeight, Path.Combine(folder, name + (light ? "-clair" : "") + ".png"), sharp);
                if (control == menu) menu.IsOpen = false; else tip.IsOpen = false;
                Program.Wait(300);
                Say(!back.HasGlass, $"{name} : l'image est libérée à la fermeture");
                menu.Opened -= opened;
                tip.Opened -= opened;
            }
        }

        // Clic ailleurs, titres avec « _ », menu de l'icône newback, icônes nettes
        {
            GlassMenu.Watch();
            var menu = TrayIcon.Menu(() => { }, () => { }, () => { }, () => { }, () => { });
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Absolute;
            (menu.HorizontalOffset, menu.VerticalOffset) = (300, 200);
            menu.Items.Add(GlassMenu.Entry("mon_fichier_final.txt", "\uE8A5", () => { }));
            menu.Opened += (_, _) => Hide(((System.Windows.Interop.HwndSource)PresentationSource.FromVisual(menu)).Handle);
            menu.IsOpen = true;
            Program.Wait(400);
            string shown = "";
            void Read(DependencyObject d)
            {
                if (d is TextBlock t) shown += t.Text + "|";
                for (int k = 0; k < VisualTreeHelper.GetChildrenCount(d); k++) Read(VisualTreeHelper.GetChild(d, k));
            }
            Read(menu);
            Say(shown.Contains("mon_fichier_final.txt"), "menu : les titres avec « _ » restent entiers");
            var surface = (Grid)VisualTreeHelper.GetChild(menu, 0);
            surface.Children.OfType<GlassBack>().Single().Show(Paper("couleur", surface.ActualWidth, surface.ActualHeight, out var sharp));
            Shot(surface, surface.ActualWidth, surface.ActualHeight, Path.Combine(folder, "menu-newback.png"), sharp);
            var middle = menu.PointToScreen(new Point(menu.ActualWidth / 2, menu.ActualHeight / 2));
            GlassMenu.OnClick((int)middle.X, (int)middle.Y);
            Say(menu.IsOpen, "menu : un clic dedans ne le ferme pas");
            GlassMenu.OnClick((int)middle.X + 2000, (int)middle.Y);
            Say(!menu.IsOpen, "menu : un clic dans un autre programme le ferme");

            var apps = TrayIconsService.RunningApps();
            Say(apps.All(a => a.Icon is BitmapSource { PixelWidth: >= 32 }), $"arrière-plan : {apps.Count} icônes réelles, toutes nettes ({string.Join(", ", apps.Select(a => (a.Icon as BitmapSource)?.PixelWidth ?? 0))} px)");
        }

        // Fermer une fenêtre depuis l'aperçu : le compte suit
        {
            var w = new WindowPreview();
            w.Fill("Essai", new[] { new AppWindow { Hwnd = 1, ExePath = exes[0], Title = "a" }, new AppWindow { Hwnd = 2, ExePath = exes[0], Title = "b" } }, Paper("couleur", 520, 240, out _));
            const BindingFlags Inside = BindingFlags.NonPublic | BindingFlags.Instance;
            var cards = (System.Collections.IList)typeof(WindowPreview).GetField("_cards", Inside)!.GetValue(w)!;
            typeof(WindowPreview).GetMethod("RemoveCard", Inside)!.Invoke(w, new[] { cards[0] });
            var sub = (TextBlock)typeof(WindowPreview).GetField("_sub", Inside)!.GetValue(w)!;
            Say(sub.Text == "1 fenêtre ouverte", $"aperçu : après une fermeture, « {sub.Text} »");
            w.Close();
        }

        // Le vrai aperçu au-dessus d'une fausse icône
        {
            var icon = new Border { Width = 48, Height = 48 };
            var bar = new Window { WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = 600, Top = 700, Width = 200, Height = 48, Content = icon };
            var barHwnd = new System.Windows.Interop.WindowInteropHelper(bar).EnsureHandle();
            Hide(barHwnd);
            bar.Show();
            var w = new WindowPreview();
            Hide(new System.Windows.Interop.WindowInteropHelper(w).EnsureHandle());
            var glass = (Image)typeof(WindowPreview).GetField("_glass", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
            Point Origin() => new(w.Left + Canvas.GetLeft(glass), w.Top + Canvas.GetTop(glass));
            var one = new[] { new AppWindow { Hwnd = barHwnd, ExePath = exes[0], Title = "Essai" } };
            w.ShowFor(icon, "a", "Essai", one, 700, Screens.Primary);
            var (at, image) = (Origin(), glass.Source);
            w.ShowFor(icon, "b", "Essai", one.Concat(one).ToArray(), 700, Screens.Primary);
            Say(image != null && ReferenceEquals(image, glass.Source) && (Origin() - at).Length < 0.5, "aperçu : d'une icône à l'autre, le verre reste en place sans recalcul");
            Say(Math.Abs(w.Top + w.ActualHeight + 10 - 700) < 1, "aperçu : juste au-dessus de la barre");
            Program.Wait(500);
            WinApi.GetCursorPos(out _);
            w.HidePreview();
            Say(glass.Source == null && !w.IsVisible, "aperçu : l'image est libérée à la fermeture");
            w.Close();
            bar.Close();
        }
        App.Settings.ThemeMode = mode;
        Refresh();
        return ok;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out Native.RECT r);

    /// <summary>L'île vraiment affichée par Windows, mais masquée par DWM (rien ne se voit) : est-elle au milieu de l'écran ?</summary>
    private static int Place()
    {
        bool ok = true;
        foreach (bool reduced in new[] { true, false })
        {
            Motion.ReducedForTests = reduced;
            var w = new IslandWindow();
            var h = new System.Windows.Interop.WindowInteropHelper(w).EnsureHandle();
            int cloak = 1;
            Native.DwmSetWindowAttribute(h, 13, ref cloak, sizeof(int));
            w.Start();
            Program.Wait(700);
            var pill = (FrameworkElement)w.FindName("Pill");
            var screen = Screens.Primary.Bounds;
            double middle = (screen.Left + screen.Right) / 2.0;
            void Check(string when)
            {
                GetWindowRect(h, out var r);
                double a = pill.PointToScreen(new Point(0, 0)).X, z = pill.PointToScreen(new Point(pill.ActualWidth, 0)).X;
                var shape = ((System.Windows.Shapes.Path)w.FindName("TintShape")).Data.Bounds;
                double glass = ((UIElement)w.FindName("GlassLayer")).PointToScreen(new Point(shape.Left + shape.Width / 2, 0)).X;
                bool good = Math.Abs((a + z) / 2 - middle) < 1 && Math.Abs(glass - middle) < 1;
                ok &= good;
                Console.WriteLine($"{(good ? "OK    " : "ECHEC ")} {when} (réduit {reduced}) : milieu {middle}, contenu {(a + z) / 2:0.0}, verre {glass:0.0}, fenêtre {r.Left}..{r.Right}, île {pill.ActualWidth:0}x{pill.ActualHeight:0}");
            }
            Check("fermée");
            var state = typeof(IslandWindow).GetMethod("SetState", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var kinds = typeof(IslandWindow).GetNestedType("State", BindingFlags.NonPublic)!;
            state.Invoke(w, new[] { Enum.Parse(kinds, "Media") });
            Program.Wait(1200);
            Check("ouverte");
            state.Invoke(w, new[] { Enum.Parse(kinds, "Compact") });
            Program.Wait(1200);
            Check("refermée");
            // Windows déplace la fenêtre (écran éteint, rebranché…) : elle doit revenir toute seule au milieu
            WinApi.SetWindowPos(h, IntPtr.Zero, 248, 0, 0, 0, 0x0001 | 0x0004 | 0x0010);
            Program.Wait(500);
            Check("déplacée par Windows");
            w.Stop();
            w.Close();
        }
        return ok ? 0 : 1;
    }
    /// <summary>La fenêtre de réglages, vraiment ouverte par Windows mais invisible : verre immobile, agrandissement, repos.</summary>
    private static int SettingsLive(string folder)
    {
        bool ok = true;
        void Say(bool good, string what) { ok &= good; Console.WriteLine($"{(good ? "OK    " : "ECHEC ")} {what}"); }
        var w = new SettingsWindow { ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = 200, Top = 120 };
        var h = new System.Windows.Interop.WindowInteropHelper(w).EnsureHandle();
        int cloak = 1;
        Native.DwmSetWindowAttribute(h, 13, ref cloak, sizeof(int));
        w.Show();
        Program.Wait(6500);
        var wall = (Image)w.FindName("WallImage");
        Point At() => new(Canvas.GetLeft(wall) + w.Left, Canvas.GetTop(wall) + w.Top);
        var before = At();
        var image = wall.Source;
        Say(image != null, "le verre montre le fond d'écran, transparence de Windows coupée ou non");
        w.Left = 420; w.Top = 60;
        Program.Wait(200);
        Say((At() - before).Length < 1 && ReferenceEquals(image, wall.Source), $"fenêtre déplacée : le verre reste en place, sans recalcul ({(At() - before).Length:0.0} px)");
        Say(!Ticking(w.Dispatcher), "au repos, plus aucune animation ne tourne");
        Save((FrameworkElement)w.Content, w.ActualWidth, w.ActualHeight, Path.Combine(folder, "reglages-reels.png"));
        w.WindowState = WindowState.Maximized;
        Program.Wait(500);
        Native.GetWindowRect(h, out var r);
        var screen = Screens.Of(h);
        var rim = ((FrameworkElement)w.FindName("MaximizeButton")).PointToScreen(new Point(0, 0));
        Say(rim.Y >= screen.Bounds.Top && rim.Y < screen.Bounds.Top + 4, $"agrandie : les boutons ne dépassent pas de l'écran (haut {rim.Y - screen.Bounds.Top:0} px, fenêtre {r.Left},{r.Top})");
        w.WindowState = WindowState.Normal;
        Program.Wait(300);
        Say((At() - before).Length < 1, "retour à la taille normale : le verre est aligné");
        w.Close();
        return ok ? 0 : 1;
    }

    /// <summary>WPF a-t-il encore une animation à faire avancer ? (elle redessinerait sans arrêt, même cachée)</summary>
    private static bool Ticking(System.Windows.Threading.Dispatcher dispatcher)
    {
        const BindingFlags All = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
        var context = typeof(Visual).Assembly.GetType("System.Windows.Media.MediaContext")!;
        var manager = context.GetProperty("TimeManager", All)!.GetValue(context.GetMethod("From", All)!.Invoke(null, new object[] { dispatcher }))!;
        return ((TimeSpan)manager.GetType().GetMethod("GetNextTickNeeded", All)!.Invoke(manager, null)!) >= TimeSpan.Zero;
    }

    /// <summary>Processeur et mémoire de l'île (invisible), au repos puis avec l'égaliseur.</summary>
    private static int Measure()
    {
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        if (Environment.GetEnvironmentVariable("NEWBACK_RENDU") == "logiciel") RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        Motion.ReducedForTests = false;
        var me = System.Diagnostics.Process.GetCurrentProcess();
        double Cpu(int ms)
        {
            me.Refresh();
            var before = me.TotalProcessorTime;
            Program.Wait(ms);
            me.Refresh();
            return (me.TotalProcessorTime - before).TotalMilliseconds / ms * 100;
        }
        Program.Wait(3000);
        Console.WriteLine($"outil seul : {Cpu(5000):0.00} % d'un coeur");
        var w = new IslandWindow();
        var h = new System.Windows.Interop.WindowInteropHelper(w).EnsureHandle();
        int cloak = 1;
        Native.DwmSetWindowAttribute(h, 13, ref cloak, sizeof(int));
        w.Start();
        var eq = typeof(IslandWindow).GetMethod("SetEq", Hidden)!;
        // l'égaliseur (si une musique joue sur ce PC) est mesuré à part
        eq.Invoke(w, new object[] { false });
        Motion.ReducedForTests = true;
        Program.Wait(8000); // démarrage fini
        int events = 0, songs = 0;
        FullscreenWatcher.Changed += () => events++;
        MediaService.Changed += () => songs++;
        long a0 = GC.GetTotalAllocatedBytes();
        Console.WriteLine($"repos      : {Cpu(12000):0.00} % d'un coeur, {(GC.GetTotalAllocatedBytes() - a0) / 1024.0 / 12:0} Ko alloués/s");
        Console.WriteLine($"événements : fenêtres {events}, musique {songs} en 12 s");
        double t0 = me.TotalProcessorTime.TotalMilliseconds;
        for (int i = 0; i < 20; i++) IslandGlass.Capture(new System.Drawing.Rectangle(668, 0, 584, 220), new System.Drawing.Rectangle(200, 0, 180, 36), 1, 46);
        me.Refresh();
        Console.WriteLine($"une capture : {(me.TotalProcessorTime.TotalMilliseconds - t0) / 20:0.0} ms de processeur");
        w.Stop();
        Program.Wait(1500); // les barres redescendent
        bool quiet = !Ticking(w.Dispatcher);
        Console.WriteLine($"{(quiet ? "OK    " : "ECHEC ")} île arrêtée : plus aucune animation ne tourne");
        Console.WriteLine($"île arrêtée : {Cpu(4000):0.00} % d'un coeur");
        Motion.ReducedForTests = false;
        w.Start();
        ((System.Windows.Threading.DispatcherTimer)typeof(IslandWindow).GetField("_poll", Hidden)!.GetValue(w)!).Stop();
        var heard = typeof(IslandWindow).GetMethod("OnMediaChanged", Hidden)!.CreateDelegate<Action>(w);
        MediaService.Changed -= heard; // seulement le dessin
        Program.Wait(3000);
        eq.Invoke(w, new object[] { false });
        eq.Invoke(w, new object[] { true });
        Program.Wait(1000);
        Console.WriteLine($"égaliseur  : {Cpu(6000):0.00} puis {Cpu(6000):0.00} % d'un coeur");
        eq.Invoke(w, new object[] { false });
        Program.Wait(1200);
        me.Refresh();
        double m0 = me.TotalProcessorTime.TotalMilliseconds;
        for (int i = 0; i < 20; i++) { MediaService.Invalidate(); heard(); Program.Wait(100); }
        me.Refresh();
        Console.WriteLine($"infos musique : {(me.TotalProcessorTime.TotalMilliseconds - m0) / 20:0.0} ms par lecture");
        eq.Invoke(w, new object[] { false });
        me.Refresh();
        Console.WriteLine($"mémoire    : {me.PrivateMemorySize64 / 1048576.0:0} Mo privés, {me.WorkingSet64 / 1048576.0:0} Mo en RAM");
        w.Stop();
        w.Close();
        return 0;
    }
    private const int IslandW = 584, IslandH = 220;

    /// <summary>Faux fonds d'écran : le verre doit rester lisible sur chacun.</summary>
    private static System.Drawing.Bitmap Wallpaper(string kind)
    {
        var bmp = new System.Drawing.Bitmap(IslandW, IslandH, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        using var g = System.Drawing.Graphics.FromImage(bmp);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        static System.Drawing.Color C(int rgb) => System.Drawing.Color.FromArgb(255, System.Drawing.Color.FromArgb(rgb));
        var (a, b, shapes) = kind switch
        {
            "sombre" => (C(0x10131C), C(0x1E2A44), new[] { C(0x34508C), C(0x5B2E6E), C(0x174A4A) }),
            "clair" => (C(0xFFFFFF), C(0xF1F3F6), new[] { C(0xE3E8EF), C(0xFFFFFF), C(0xD5DEEA) }),
            _ => (C(0xFF7A3D), C(0x5B3BE0), new[] { C(0xFFD23F), C(0x12C2A9), C(0xF0397B) }),
        };
        using var back = new System.Drawing.Drawing2D.LinearGradientBrush(new System.Drawing.Point(0, 0), new System.Drawing.Point(IslandW, IslandH), a, b);
        g.FillRectangle(back, 0, 0, IslandW, IslandH);
        for (int k = 0; k < 3; k++)
        {
            using var br = new System.Drawing.SolidBrush(shapes[k]);
            g.FillEllipse(br, 60 + k * 170, 10 + (k % 2) * 60, 150, 150);
        }
        using var pen = new System.Drawing.Pen(kind == "clair" ? C(0x222222) : C(0xF0F0F0), 2);
        for (int k = 0; k < 9; k++) g.DrawLine(pen, 40, 14 + k * 24, 340 + (k * 53) % 200, 14 + k * 24); // du « texte » derrière
        return bmp;
    }

    private static BitmapSource ToWpf(System.Drawing.Bitmap bmp)
    {
        using var ms = new MemoryStream();
        bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
        ms.Position = 0;
        return BitmapFrame.Create(ms, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
    }

    /// <summary>L'île fermée, puis ouverte, sur plusieurs fonds. Vérifie aussi qu'elle ne s'ouvre qu'au clic et sait faire demi-tour.</summary>
    private static bool Island(string folder)
    {
        Motion.ReducedForTests = false;
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        var w = new IslandWindow { Width = IslandW, Height = IslandH };
        var root = (FrameworkElement)w.Content;
        var pill = (FrameworkElement)w.FindName("Pill");
        void Call(string method, params object?[] args) => typeof(IslandWindow).GetMethod(method, Hidden)!.Invoke(w, args);
        BitmapSource back = null!;
        void On(string kind)
        {
            using var paper = Wallpaper(kind);
            back = ToWpf(paper);
            Call("ShowGlass", IslandGlass.From(paper, 1, 46), false);
        }
        void Draw(string name) => Save(root, IslandW, IslandH, Path.Combine(folder, $"ile-{name}.png"), back: back);
        void Mouse(RoutedEvent what) => pill.RaiseEvent(
            new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = what });
        void Click() { Mouse(UIElement.MouseLeftButtonDownEvent); Mouse(UIElement.MouseLeftButtonUpEvent); }

        using var art = Wallpaper("couleur");
        var media = new MediaInfo
        {
            Title = "Morceau d'essai avec un titre plutôt long", Artist = "Artiste", SourceApp = "Lecteur", Playing = true, Count = 1,
            Position = TimeSpan.FromSeconds(83), Duration = TimeSpan.FromSeconds(227), CanSeek = true,
            Cover = ToWpf(art), CoverColor = Color.FromRgb(0xFF, 0x7A, 0x3D),
        };
        ((TextBlock)w.FindName("CompactTime")).Text = "12:34";

        On("couleur");
        Draw("fermee");
        typeof(IslandWindow).GetField("_media", Hidden)!.SetValue(w, media);
        Call("ShowMedia", media);
        pill.Width = 232;
        foreach (var kind in new[] { "couleur", "sombre", "clair" }) { On(kind); Draw("fermee-" + kind); }

        pill.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = System.Windows.Input.Mouse.MouseEnterEvent });
        Program.Wait(400);
        root.UpdateLayout();
        bool hoverKeepsClosed = pill.ActualHeight < 60 && !Watches("Pill_MouseEnter", w);

        // demi-tour : un clic pendant l'ouverture referme depuis la taille affichée
        On("couleur");
        Click();
        for (int i = 0; i < 100 && pill.Height < 80; i++) Program.Wait(5);
        double cut = pill.Height;
        Shot(root, IslandW, IslandH, Path.Combine(folder, "ile-pendant.png"), back);
        cut = pill.Height;
        Click();
        double after = pill.Height;
        bool turnsBack = cut > 60 && Math.Abs(after - cut) < 25;
        Program.Wait(1000);
        root.UpdateLayout();
        bool closedAgain = Math.Abs(pill.Height - 34) < 0.5 && ((UIElement)w.FindName("MediaView")).Visibility == Visibility.Collapsed;

        Click();
        foreach (var kind in new[] { "couleur", "sombre", "clair" }) { On(kind); Program.Wait(300); Draw("ouverte-" + kind); }
        bool clickOpens = pill.ActualHeight > 100;
        using (var plain = new System.Drawing.Bitmap(IslandW, IslandH, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
        {
            using (var g = System.Drawing.Graphics.FromImage(plain)) g.Clear(System.Drawing.Color.FromArgb(30, 30, 32));
            back = ToWpf(plain);
            Call("ShowGlass", IslandGlass.From(plain, 1, 46), false);
        }
        Draw("symetrie");
        bool sameCorners;
        using (var shot = new System.Drawing.Bitmap(Path.Combine(folder, "ile-symetrie.png")))
        {
            int gap = 0;
            foreach (int y in new[] { 3, 25, 50, 75, 100, 125 })
                for (int x = 40; x < 70; x++) // coin évasé, bord et marge, avant l'ombre de la pochette
                {
                    var (l, r) = (shot.GetPixel(x, y), shot.GetPixel(IslandW - 1 - x, y));
                    gap = Math.Max(gap, Math.Max(Math.Abs(l.R - r.R), Math.Max(Math.Abs(l.G - r.G), Math.Abs(l.B - r.B))));
                }
            sameCorners = gap <= 3;
            Console.WriteLine($"{(sameCorners ? "OK    " : "ECHEC ")} l'île a la même couleur à gauche et à droite (écart {gap})");
        }
        var papers = Directory.CreateDirectory(Path.Combine(folder, "fonds")).FullName; // jamais les vraies images de l'utilisateur
        foreach (var kind in new[] { "couleur", "sombre", "clair" }) { using var b = Wallpaper(kind); b.Save(Path.Combine(papers, kind + ".png")); }
        App.Settings.WallpaperFolder = papers;
        App.Settings.CurrentWallpaper = Path.Combine(papers, "couleur.png");
        Call("GoToPage", 1);
        Program.Wait(500);
        Draw("page2");
        Call("GoToPage", 0);
        Call("ShowMedia", new object?[] { null });
        Program.Wait(500);
        Draw("sans-lecture");

        void Say(bool ok, string what) => Console.WriteLine($"{(ok ? "OK    " : "ECHEC ")} {what}");
        Say(hoverKeepsClosed, "le survol n'ouvre pas l'île");
        Say(clickOpens, "un clic ouvre l'île");
        Say(turnsBack, $"un clic pendant l'ouverture fait demi-tour sans saut ({cut:0} -> {after:0})");
        Say(closedAgain, "l'île se referme complètement");
        w.Close();
        Motion.ReducedForTests = null;
        return sameCorners && hoverKeepsClosed && clickOpens && turnsBack && closedAgain;
    }
    /// <summary>L'île écoute-t-elle encore le survol ? (l'ancien code vérifiait la vraie souris, absente d'un test)</summary>
    private static bool Watches(string handler, object owner) =>
        owner.GetType().GetMethod(handler, BindingFlags.NonPublic | BindingFlags.Instance) != null;

    private static void Save(FrameworkElement el, double w, double h, string file, BitmapSource? back = null)
    {
        for (int i = 0; i < 2; i++)
        {
            el.Measure(new Size(w, h));
            el.Arrange(new Rect(0, 0, w, h));
            el.UpdateLayout();
            System.Threading.Thread.Sleep(300); // laisse finir les animations des interrupteurs
            el.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        Shot(el, w, h, file, back);
        Console.WriteLine(Path.GetFileName(file));
    }

    /// <summary>Photo immédiate, même en plein mouvement.</summary>
    private static void Shot(FrameworkElement el, double w, double h, string file, BitmapSource? back)
    {
        el.UpdateLayout();
        var rtb = new RenderTargetBitmap((int)w, (int)h, 96, 96, PixelFormats.Pbgra32);
        var paper = new DrawingVisual();
        using (var dc = paper.RenderOpen())
        {
            if (back != null) dc.DrawImage(back, new Rect(0, 0, w, h));
            else dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x18)), null, new Rect(0, 0, w, h));
        }
        rtb.Render(paper);
        rtb.Render(el);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(rtb));
        using var f = File.Create(file);
        png.Save(f);
    }
}