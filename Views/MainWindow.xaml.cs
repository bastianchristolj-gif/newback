using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace LightStart;

public partial class MainWindow : GlassPanel
{
    private enum View { Pinned, All, Search }

    private readonly ObservableCollection<AppEntry> _pinned = new();
    private readonly ObservableCollection<object> _results = new(); // AppEntry ou SearchResult
    private readonly ObservableCollection<RecentItem> _recent = new();
    private List<AppEntry> _apps = new();
    private View _view = View.Pinned;
    private View _lastBrowseView = View.Pinned;

    public MainWindow()
    {
        InitializeComponent();
        PinnedList.ItemsSource = _pinned;
        ResultsList.ItemsSource = _results;

        RecentList.ItemsSource = _recent;
        InitGlass(GlassLayer, GlassImage, GlassTint, GlassSheen, GlassEdge, Root, RootTranslate);
        LoadUser();

        SourceInitialized += (_, _) => ApplyTheme();
    }

    public IReadOnlyList<AppEntry> Apps => _apps;

    /// <summary>Met à jour épinglées, recommandations et accueil (appelé par les paramètres).</summary>
    public void RefreshContent()
    {
        RefreshPinned();
        LoadRecent();
        UpdateGreeting();
    }

    private void UpdateGreeting()
    {
        Greeting.Visibility = App.Settings.ShowGreeting ? Visibility.Visible : Visibility.Collapsed;
        SearchArea.Margin = new Thickness(24, App.Settings.ShowGreeting ? 14 : 24, 24, 14);
        var now = DateTime.Now;
        string hello = now.Hour >= 18 || now.Hour < 5 ? "Bonsoir" : "Bonjour";
        var first = UserName.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        GreetingText.Text = first.Length > 0 ? $"{hello}, {first}" : hello;
        var date = now.ToString("dddd d MMMM");
        DateText.Text = date.Length > 0 ? char.ToUpper(date[0]) + date[1..] : date;
    }

    // ============================================================ Compte
    private void LoadUser()
    {
        var name = UserInfo.DisplayName();
        UserName.Text = name;
        Initials.Text = UserInfo.Initials(name);
        var pic = UserInfo.Picture();
        AvatarBrush.ImageSource = pic;
        AvatarImage.Visibility = pic != null ? Visibility.Visible : Visibility.Collapsed;
    }

    // ============================================================ Recommandées
    /// <summary>Fichiers récents, puis applis souvent utilisées, puis applis récemment installées.</summary>
    private void LoadRecent()
    {
        if (!App.Settings.ShowRecent)
        {
            _recent.Clear();
            FitContent();
            return;
        }
        const int max = 6;
        RecentFiles.LoadAsync(Dispatcher, max, files =>
        {
            var items = new List<RecentItem>(files);
            var used = new HashSet<AppEntry>();
            var pinned = new HashSet<string>(App.Settings.Pinned, StringComparer.OrdinalIgnoreCase);
            var byId = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in _apps) byId.TryAdd(a.ParsingName, a);

            foreach (var kv in App.Settings.LaunchCounts.OrderByDescending(k => k.Value))
            {
                if (items.Count >= max) break;
                if (pinned.Contains(kv.Key) || !byId.TryGetValue(kv.Key, out var app) || !used.Add(app)) continue;
                items.Add(new RecentItem(app, kv.Value > 1 ? $"Ouverte {kv.Value} fois" : "Utilisée récemment"));
            }

            // Complète avec les dernières applis installées : la section n'est jamais vide
            foreach (var app in _apps.Where(a => a.Added > DateTime.MinValue).OrderByDescending(a => a.Added))
            {
                if (items.Count >= max) break;
                if (pinned.Contains(app.ParsingName) || !used.Add(app)) continue;
                var days = (DateTime.Now - app.Added).TotalDays;
                string when = days < 1 ? "Installée aujourd'hui"
                    : days < 2 ? "Installée hier"
                    : days < 30 ? $"Installée il y a {(int)days} jours"
                    : $"Installée le {app.Added:d MMM yyyy}";
                items.Add(new RecentItem(app, when));
            }

            // Pas de changement → on ne touche à rien (aucun clignotement)
            bool same = items.Count == _recent.Count &&
                        items.Zip(_recent, (a, b) => a.Name == b.Name && a.When == b.When).All(x => x);
            if (!same)
            {
                _recent.Clear();
                foreach (var i in items) _recent.Add(i);
            }
            FitContent();
        });
    }

    /// <summary>Petit écran : deux rangées d'épinglées au lieu de trois, puis sans les recommandées. Rien n'est coupé.</summary>
    private void FitContent()
    {
        double h = Math.Min(FullHeight, Height);
        bool recent = _recent.Count > 0 && h >= 668;
        RecentCard.Visibility = recent ? Visibility.Visible : Visibility.Collapsed;
        double room = h - (App.Settings.ShowGreeting ? 0 : -20) - (recent ? 476 : 276); // tout sauf les épinglées
        PinnedScroll.MaxHeight = Math.Clamp(Math.Floor(room / 92) * 92, 92, 276);
    }

    private const double FullHeight = 760;

    private void Recent_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: RecentItem item }) return;
        if (item.App != null)
        {
            Launch(item.App);
        }
        else
        {
            HideMenu();
            Shell.Open(item.Path);
        }
    }

    // ============================================================ Saut alphabétique
    private void Letter_Click(object sender, RoutedEventArgs e)
    {
        var present = new HashSet<string>(_allItems.Select(GroupOf));
        LetterGrid.Children.Clear();
        foreach (var l in "#ABCDEFGHIJKLMNOPQRSTUVWXYZ")
        {
            var letter = l.ToString();
            var b = new Button
            {
                Content = letter,
                Style = (Style)FindResource("Flat"),
                Height = 54,
                Margin = new Thickness(3),
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                IsEnabled = present.Contains(letter),
                Opacity = present.Contains(letter) ? 1 : 0.3,
            };
            b.Click += (_, _) => JumpTo(letter);
            LetterGrid.Children.Add(b);
        }
        AllList.Visibility = Visibility.Collapsed;
        LetterGrid.Visibility = Visibility.Visible;
        for (int i = 0; i < LetterGrid.Children.Count; i++)
            Enter(LetterGrid.Children[i], i * 8, dy: 0, durationMs: 260);
    }

    private static string GroupOf(object item) => item switch
    {
        AppEntry a => a.Group,
        AppFolder f => f.Group,
        AppFolderItem fi => fi.Group,
        _ => "#",
    };

    private void CloseLetters()
    {
        LetterGrid.Visibility = Visibility.Collapsed;
        AllList.Visibility = Visibility.Visible;
    }

    private void JumpTo(string letter)
    {
        CloseLetters();
        var target = _allItems.FirstOrDefault(i => GroupOf(i) == letter);
        if (target == null || AllList.Items.Count == 0) return;
        AllList.UpdateLayout();
        // Défile jusqu'en bas puis remonte : l'élément visé se retrouve en haut de la liste.
        AllList.ScrollIntoView(AllList.Items[AllList.Items.Count - 1]);
        AllList.UpdateLayout();
        AllList.ScrollIntoView(target);
        AllList.SelectedItem = target;
        SearchBox.Focus();
    }

    // ============================================================ Thème
    public void ApplyTheme()
    {
        string mode = App.Settings.Transparency;
        ApplyGlassTheme();
        Theme.Apply(Theme.StyleIsLight, mode != "Aucune", mode);
    }

    // ============================================================ Données
    // Liste « Toutes les applications » : applis + dossiers (les applis d'un même dossier du menu Démarrer,
    // comme dans Windows 11 : Visual Studio 2022, Outils Windows, Accessibilité…)
    private readonly ObservableCollection<object> _allItems = new();

    public void SetApps(List<AppEntry> apps)
    {
        _apps = apps;
        BuildAllItems();
        var view = new ListCollectionView(_allItems);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(AppEntry.Group)));
        AllList.ItemsSource = view;
        RefreshPinned();
        if (_view == View.Search) RunSearch();
        if (!IsVisible) LoadRecent();
    }

    private void BuildAllItems()
    {
        _allItems.Clear();
        // un dossier n'est créé qu'à partir de 2 applis (sinon l'appli reste seule, comme dans Windows)
        var folders = _apps.Where(a => a.Folder != null)
            .GroupBy(a => a.Folder!, StringComparer.CurrentCultureIgnoreCase)
            .Where(g => g.Count() >= 2)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.CurrentCultureIgnoreCase);

        var entries = new List<(string sortName, string group, object item)>();
        foreach (var a in _apps)
            if (a.Folder == null || !folders.ContainsKey(a.Folder)) entries.Add((a.Name, a.Group, a));
        foreach (var (name, list) in folders)
        {
            var key = AppEntry.Normalize(name);
            char c = key.Length > 0 ? char.ToUpperInvariant(key[0]) : '#';
            string group = c is >= 'A' and <= 'Z' ? c.ToString() : "#";
            var path = list[0].FolderPath;
            var folder = new AppFolder
            {
                Name = name, Group = group,
                Icon = path != null ? IconLoader.Get(path) : null,
                Apps = list.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList(),
            };
            entries.Add((name, group, folder));
        }
        // « # » d'abord, puis A → Z, puis par nom (dossiers et applis mélangés, comme dans Windows)
        foreach (var e in entries
                     .OrderBy(e => e.group == "#" ? 0 : 1)
                     .ThenBy(e => e.group, StringComparer.Ordinal)
                     .ThenBy(e => e.sortName, StringComparer.CurrentCultureIgnoreCase))
            _allItems.Add(e.item);
    }

    /// <summary>Ouvre / ferme un dossier : ses applis apparaissent (en cascade) juste en dessous.</summary>
    private void ToggleFolder(AppFolder f)
    {
        int at = _allItems.IndexOf(f);
        if (at < 0) return;
        if (f.IsExpanded)
        {
            while (at + 1 < _allItems.Count && _allItems[at + 1] is AppFolderItem fi && fi.Folder == f) _allItems.RemoveAt(at + 1);
            f.IsExpanded = false;
            return;
        }
        f.IsExpanded = true;
        int i = at;
        foreach (var a in f.Apps) _allItems.Insert(++i, new AppFolderItem(a, f));
        // petite entrée en cascade des applis du dossier
        AllList.UpdateLayout();
        for (int k = 1; k <= f.Apps.Count; k++)
            if (AllList.ItemContainerGenerator.ContainerFromItem(_allItems[at + k]) is UIElement el)
                Enter(el, (k - 1) * 25, dx: 0, dy: -6, durationMs: 240);
    }

    private void RefreshPinned()
    {
        var map = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in _apps) map.TryAdd(a.ParsingName, a);
        var wanted = new List<AppEntry>();
        foreach (var id in App.Settings.Pinned)
            if (map.TryGetValue(id, out var a)) wanted.Add(a);
        if (!wanted.Select(a => a.ParsingName).SequenceEqual(_pinned.Select(a => a.ParsingName)))
        {
            _pinned.Clear();
            foreach (var a in wanted) _pinned.Add(a);
        }
        PinnedEmpty.Visibility = _pinned.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ============================================================ Ouverture / fermeture
    // (la logique commune est dans GlassPanel ; ici seulement ce qui est propre au menu)


    protected override void OnPreparing()
    {
        PlaceWindow();
        ResetState();
        UpdateGreeting();
    }

    protected override void OnShown()
    {
        SearchBox.Focus();
        Keyboard.Focus(SearchBox);
    }

    protected override void OnHidden()
    {
        // Prépare la prochaine ouverture pendant que le menu est caché
        ResetState();
        if (CurrentApp.NeedsReload) CurrentApp.Reload();
        LoadRecent();
    }

    private bool _resetting;

    /// <summary>Remet le menu à son état d'accueil, sans aucune animation.</summary>
    private void ResetState()
    {
        _resetting = true;
        try
        {
            if (SearchBox.Text.Length > 0) SearchBox.Text = "";
            ShowView(View.Pinned, animate: false);
            foreach (var v in new UIElement[] { PinnedView, AllView, SearchView })
            {
                v.BeginAnimation(OpacityProperty, null);
                v.Opacity = 1;
                if (v.RenderTransform is TranslateTransform t && !t.IsFrozen)
                {
                    t.BeginAnimation(TranslateTransform.XProperty, null);
                    t.BeginAnimation(TranslateTransform.YProperty, null);
                    t.X = t.Y = 0;
                }
            }
            AllList.SelectedIndex = -1;
            // dossiers refermés à la prochaine ouverture du menu
            foreach (var f in _allItems.OfType<AppFolder>().Where(f => f.IsExpanded).ToList()) ToggleFolder(f);
        }
        finally
        {
            _resetting = false;
        }
    }

    // ============================================================ Animations


    /// <summary>Fondu + glissement d'un élément, avec un délai.</summary>
    private static void Enter(UIElement el, double delayMs, double dx = 0, double dy = 14, double durationMs = 380)
    {
        if (el.RenderTransform is not TranslateTransform tt || tt.IsFrozen)
        {
            tt = new TranslateTransform();
            el.RenderTransform = tt;
        }
        delayMs = Math.Min(delayMs, 160); // une longue liste ne fait pas attendre
        Motion.Fade(el, 1, durationMs * 0.6, delayMs, from: 0);
        Motion.To(tt, TranslateTransform.XProperty, 0, durationMs / 1000, delayMs: delayMs, from: dx);
        Motion.To(tt, TranslateTransform.YProperty, 0, durationMs / 1000, delayMs: delayMs, from: dy);
    }

    private void PlaceWindow()
    {
        WindowState = WindowState.Normal; // au cas où Win + ↑ l'aurait agrandie
        var wa = FreeArea;
        double h = Math.Min(FullHeight, wa.Height - 24);
        MinHeight = MaxHeight = Height = h;
        FitContent();

        var pos = App.Settings.Position;
        bool center = pos == "Center" || (pos == "Auto" && Theme.TaskbarCentered());
        Left = center ? wa.Left + (wa.Width - Width) / 2 : wa.Left + 12;
        if (!center && CurrentApp.ActiveBar?.VisibleBounds is { } bar) Left = Math.Max(wa.Left + 12, bar.Left);

        bool taskbarOnTop = BarOnTop;
        Top = taskbarOnTop ? wa.Top + 12 : wa.Bottom - Height - 12;
    }

    // ============================================================ Vues
    private void ShowView(View v, bool animate = true)
    {
        var previous = _view;
        _view = v;
        if (v != View.Search) _lastBrowseView = v;
        CloseLetters();
        PinnedView.Visibility = v == View.Pinned ? Visibility.Visible : Visibility.Collapsed;
        AllView.Visibility = v == View.All ? Visibility.Visible : Visibility.Collapsed;
        SearchView.Visibility = v == View.Search ? Visibility.Visible : Visibility.Collapsed;

        if (!animate || previous == v) return;
        switch (v)
        {
            case View.All:
                Enter(AllView, 0, dx: 40, dy: 0, durationMs: 340);
                break;
            case View.Pinned:
                Enter(PinnedView, 0, dx: previous == View.All ? -40 : 0, dy: previous == View.All ? 0 : 10, durationMs: 340);
                break;
            case View.Search:
                Enter(SearchView, 0, dy: 10, durationMs: 260);
                break;
        }
    }

    private void ShowAll_Click(object sender, RoutedEventArgs e)
    {
        ShowView(View.All);
        AllList.SelectedIndex = -1;
        if (AllList.Items.Count > 0) AllList.ScrollIntoView(AllList.Items[0]);
        SearchBox.Focus();
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        ShowView(View.Pinned);
        SearchBox.Focus();
    }

    // ============================================================ Recherche
    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        Placeholder.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (SearchBox.Text.Trim().Length == 0)
        {
            ShowView(_resetting ? View.Pinned : _lastBrowseView, animate: !_resetting);
            return;
        }
        ShowView(View.Search);
        RunSearch();
    }

    private System.Threading.CancellationTokenSource? _fileSearch;

    /// <summary>
    /// Recherche « tout » : calcul, applis et paramètres tout de suite ; fichiers et dossiers (index de Windows)
    /// juste après, en arrière-plan ; recherche sur le web en dernier.
    /// </summary>
    private async void RunSearch()
    {
        var raw = SearchBox.Text.Trim();
        var q = AppEntry.Normalize(raw);
        var apps = _apps
            .Select(a => (app: a, score: a.Score(q)))
            .Where(x => x.score >= 0)
            .OrderBy(x => x.score)
            .ThenBy(x => x.app.Name.Length)
            .Take(12)
            .Select(x => x.app)
            .ToList();

        _results.Clear();
        if (SearchService.Calculate(raw) is { } calc) _results.Add(calc);
        foreach (var a in apps) _results.Add(a);
        // outils de Windows absents de la liste des applis (registre, services, panneau de configuration…)
        var shown = new HashSet<string>(apps.Select(a => a.SearchKey));
        var tools = SearchService.SearchTools(q, shown, 6);
        foreach (var t in tools) { _results.Add(t); shown.Add(AppEntry.Normalize(t.Name)); }
        foreach (var s in SearchService.SearchSettings(q, 5)) _results.Add(s);
        // tout le Panneau de configuration : pages et tâches (« Régler l'apparence et les performances… »)
        foreach (var c in ControlPanelService.Search(q, shown, 6)) _results.Add(c);
        var web = SearchService.Web(raw);
        _results.Add(web);
        ResultsList.SelectedIndex = 0;
        ResultsList.ScrollIntoView(ResultsList.SelectedItem);
        NoResult.Visibility = Visibility.Collapsed;

        // Fichiers : petite pause (on tape encore ?), puis l'index de Windows, sans bloquer le menu
        _fileSearch?.Cancel();
        var cts = _fileSearch = new System.Threading.CancellationTokenSource();
        try
        {
            await System.Threading.Tasks.Task.Delay(180, cts.Token);
            var files = await System.Threading.Tasks.Task.Run(() => SearchService.SearchFiles(raw, 10, cts.Token), cts.Token);
            if (cts.IsCancellationRequested || files.Count == 0) return;
            int at = _results.IndexOf(web); // avant la recherche web
            foreach (var f in files) _results.Insert(at++, f);
            if (ResultsList.SelectedIndex < 0) ResultsList.SelectedIndex = 0;
        }
        catch (OperationCanceledException)
        {
            // une nouvelle recherche a commencé
        }
    }

    private ListBox? ActiveList => _view switch
    {
        View.Search => ResultsList,
        View.All => AllList,
        _ => null
    };

    private void MoveSelection(int delta)
    {
        var list = ActiveList;
        if (list == null || list.Items.Count == 0) return;
        int i = Math.Clamp(list.SelectedIndex + delta, 0, list.Items.Count - 1);
        list.SelectedIndex = i;
        list.ScrollIntoView(list.SelectedItem);
    }

    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down:
                if (_view == View.Pinned) ShowView(View.All);
                MoveSelection(1);
                e.Handled = true;
                break;
            case Key.Up:
                MoveSelection(-1);
                e.Handled = true;
                break;
            case Key.PageDown:
                MoveSelection(10);
                e.Handled = true;
                break;
            case Key.PageUp:
                MoveSelection(-10);
                e.Handled = true;
                break;
            case Key.Enter:
                bool admin = Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
                if (ActiveList?.SelectedItem is AppEntry app) Launch(app, admin);
                else if (ActiveList?.SelectedItem is AppFolderItem fi) Launch(fi.App, admin);
                else if (ActiveList?.SelectedItem is AppFolder folder) ToggleFolder(folder);
                else if (ActiveList?.SelectedItem is SearchResult r) OpenResult(r);
                else if (_view == View.Search) RunCommand(SearchBox.Text.Trim());
                e.Handled = true;
                break;
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (LetterGrid.Visibility == Visibility.Visible) CloseLetters();
        else if (SearchBox.Text.Length > 0) SearchBox.Text = "";
        else if (_view == View.All) ShowView(View.Pinned);
        else HideMenu();
        e.Handled = true;
    }

    private void Window_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (SearchBox.IsKeyboardFocusWithin || string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0])) return;
        SearchBox.Focus();
        SearchBox.Text += e.Text;
        SearchBox.CaretIndex = SearchBox.Text.Length;
        e.Handled = true;
    }

    private void RunCommand(string cmd)
    {
        if (cmd.Length == 0) return;
        HideMenu();
        try
        {
            try
            {
                Process.Start(new ProcessStartInfo(cmd) { UseShellExecute = true });
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 2 && cmd.Contains(' ') && !File.Exists(cmd))
            {
                // « notepad fichier.txt » : programme + arguments
                int sp = cmd.IndexOf(' ');
                Process.Start(new ProcessStartInfo(cmd[..sp], cmd[(sp + 1)..]) { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            if (ex is not Win32Exception { NativeErrorCode: 1223 }) // 1223 = annulé par l'utilisateur
                MessageBox.Show($"Impossible d'exécuter « {cmd} ».\n{ex.Message}", "newback",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ============================================================ Lancement
    private void Launch(AppEntry app, bool admin = false)
    {
        var counts = App.Settings.LaunchCounts;
        counts[app.ParsingName] = counts.TryGetValue(app.ParsingName, out var n) ? n + 1 : 1;
        App.Settings.Save();
        HideMenu();
        AppCatalog.Launch(app, admin);
    }

    private void Tile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: AppEntry app }) Launch(app);
    }

    private void Row_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: AppEntry app })
        {
            e.Handled = true;
            Launch(app);
        }
        else if (sender is ListBoxItem { DataContext: SearchResult r })
        {
            e.Handled = true;
            OpenResult(r);
        }
        else if (sender is ListBoxItem { DataContext: AppFolder f })
        {
            e.Handled = true;
            ToggleFolder(f);
        }
        else if (sender is ListBoxItem { DataContext: AppFolderItem fi })
        {
            e.Handled = true;
            Launch(fi.App);
        }
    }

    private void OpenResult(SearchResult r)
    {
        HideMenu();
        r.Open();
    }

    // ============================================================ Menu contextuel d'une appli
    private static MenuItem Item(string header, string glyph, Action action) => GlassMenu.Entry(header, glyph, action);

    private static void Open(ContextMenu menu, UIElement target, PlacementMode placement)
    {
        menu.PlacementTarget = target;
        menu.Placement = placement;
        menu.IsOpen = true;
    }

    private void App_RightClick(object sender, MouseButtonEventArgs e)
    {
        // appli seule, ou appli d'un dossier ouvert
        if (sender is not FrameworkElement fe) return;
        var app = fe.DataContext as AppEntry ?? (fe.DataContext as AppFolderItem)?.App;
        if (app == null) return;
        e.Handled = true;

        var pinnedIdx = App.Settings.Pinned.FindIndex(x => string.Equals(x, app.ParsingName, StringComparison.OrdinalIgnoreCase));
        bool pinned = pinnedIdx >= 0;

        var menu = new ContextMenu();
        menu.Items.Add(Item("Ouvrir", "", () => Launch(app)));
        if (app.ShortcutPath != null)
            menu.Items.Add(Item("Exécuter en tant qu'administrateur", "", () => Launch(app, true)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(pinned ? "Désépingler" : "Épingler au menu", pinned ? "" : "", () => TogglePin(app)));
        if (pinned && pinnedIdx > 0)
            menu.Items.Add(Item("Déplacer en premier", "", () => MoveFirst(app)));
        if (app.ShortcutPath != null)
            menu.Items.Add(Item("Ouvrir l'emplacement du fichier", "", () => { HideMenu(); AppCatalog.OpenLocation(app); }));
        // Pas de « Désinstaller » pour les applis de Windows (Paramètres, Explorateur…)
        if (!app.IsSystem)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Désinstaller…", "", () => { HideMenu(); Shell.Open("ms-settings:appsfeatures"); }));
        }

        Open(menu, fe, PlacementMode.MousePoint);
    }

    private void TogglePin(AppEntry app)
    {
        var list = App.Settings.Pinned;
        int idx = list.FindIndex(x => string.Equals(x, app.ParsingName, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) list.RemoveAt(idx);
        else list.Add(app.ParsingName);
        App.Settings.Save();
        RefreshPinned();
    }

    private void MoveFirst(AppEntry app)
    {
        var list = App.Settings.Pinned;
        int idx = list.FindIndex(x => string.Equals(x, app.ParsingName, StringComparison.OrdinalIgnoreCase));
        if (idx <= 0) return;
        var id = list[idx];
        list.RemoveAt(idx);
        list.Insert(0, id);
        App.Settings.Save();
        RefreshPinned();
    }

    // ============================================================ Raccourcis / compte
    private void Place_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string target })
        {
            HideMenu();
            Shell.Open(target);
        }
    }

    private void Account_Click(object sender, RoutedEventArgs e)
    {
        HideMenu();
        Shell.Open("ms-settings:yourinfo");
    }

    // ============================================================ Alimentation
    private void Power_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        menu.Items.Add(Item("Verrouiller", "", () => { HideMenu(); Native.LockWorkStation(); }));
        menu.Items.Add(Item("Se déconnecter", "", () => Shell.Run("shutdown.exe", "/l")));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Mettre en veille", "", () => { HideMenu(); Native.Sleep(); }));
        menu.Items.Add(Item("Redémarrer", "", () => Shell.Run("shutdown.exe", "/r /t 0")));
        menu.Items.Add(Item("Arrêter", "", () => Shell.Run("shutdown.exe", "/s /t 0")));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Paramètres de newback", "\uE713", () => { HideMenu(); CurrentApp.OpenSettings(); }));
        Open(menu, (UIElement)sender, PlacementMode.Top);
    }
}

/// <summary>Petits utilitaires de lancement.</summary>
internal static class Shell
{
    public static void Open(string target)
    {
        try
        {
            if (target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
                Process.Start(SystemPaths.Explorer, $"\"{target}\"");
            else
                Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch
        {
            // ignoré
        }
    }

    public static void Run(string exe, string args)
    {
        try
        {
            Process.Start(new ProcessStartInfo(SystemPaths.Of(exe), args) { UseShellExecute = false, CreateNoWindow = true });
        }
        catch
        {
            // ignoré
        }
    }
}
