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
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace LightStart;

/// <summary>Une appli de la barre : épinglée, ouverte, ou les deux.</summary>
public sealed class TaskItem : INotifyPropertyChanged
{
    private bool _running, _active;
    private string _tooltip = "";
    private ImageSource? _icon;

    public string Key { get; init; } = "";
    public string Name { get; set; } = "";
    public string? LnkPath { get; set; }
    public string ExePath { get; set; } = "";
    internal List<AppWindow> Windows { get; set; } = new();
    public bool IsPinned => LnkPath != null;

    public ImageSource? Icon { get => _icon; set { _icon = value; Raise(nameof(Icon)); } }
    public bool IsRunning { get => _running; set { if (_running != value) { _running = value; Raise(nameof(IsRunning)); } } }
    public bool IsActive { get => _active; set { if (_active != value) { _active = value; Raise(nameof(IsActive)); } } }
    public string Tooltip { get => _tooltip; set { if (_tooltip != value) { _tooltip = value; Raise(nameof(Tooltip)); } } }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>
/// Barre des tâches newback : remplace celle de Windows (cachée) à la même place.
/// Lecteur de musique à gauche, applis au centre, zone système à droite.
/// </summary>
public partial class TaskbarWindow : Window
{
    private readonly ObservableCollection<TaskItem> _items = new();

    // Changement de fenêtre au premier plan : signalé instantanément par Windows (pas d'attente du minuteur)
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private Native.WinEventDelegate? _fgProc;
    private IntPtr _fgHook;

    private void HookForeground()
    {
        if (_fgHook != IntPtr.Zero) return;
        _fgProc = (_, _, _, _, _, _, _) => SetForegroundItem(Native.GetForegroundWindow());
        // hors contexte : rappelé sur ce thread (celui de l'interface), sans rien injecter dans les autres processus
        _fgHook = Native.SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _fgProc, 0, 0, 0);
        FullscreenWatcher.Changed += CheckFullscreen; // plein écran : sans délai, sans boucle
    }

    /// <summary>Plein écran (jeu, vidéo) sur l'écran de la barre : elle disparaît ; à la sortie, elle revient.</summary>
    private void CheckFullscreen()
    {
        if (!_running) return;
        bool full = WindowService.FullscreenOn(_screen);
        if (full && !_fullscreenHidden)
        {
            _fullscreenHidden = true;
            HideTip();
            _preview?.HidePreview();
            EndDrag();
            Hide();
        }
        else if (!full && _fullscreenHidden)
        {
            _fullscreenHidden = false;
            Show();
            RefreshItems();
        }
    }

    private void UnhookForeground()
    {
        if (_fgHook != IntPtr.Zero) Native.UnhookWinEvent(_fgHook);
        _fgHook = IntPtr.Zero;
        _fgProc = null;
        FullscreenWatcher.Changed -= CheckFullscreen;
    }

    /// <summary>Met à jour tout de suite le trait bleu sous l'appli au premier plan.</summary>
    private void SetForegroundItem(IntPtr fg)
    {
        if (fg == IntPtr.Zero || fg == _hwnd) return;
        Native.GetWindowThreadProcessId(fg, out uint pid);
        if (pid == (uint)Environment.ProcessId) return; // nos propres panneaux ne comptent pas
        _lastForeground = fg;
        foreach (var item in _items) item.IsActive = item.Windows.Any(w => w.Hwnd == fg);
        if (!_tracked.Contains(fg)) { _refreshSoon?.Stop(); _refreshSoon?.Start(); } // fenêtre encore inconnue (appli du Store…)
    }
    private readonly DispatcherTimer _fast = new() { Interval = TimeSpan.FromSeconds(5) }; // filet de sécurité : les événements de Windows font l'essentiel
    private long _windowsSignature;
    private readonly DispatcherTimer _slow = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };

    private IntPtr _hwnd, _lastForeground;
    private List<TaskbarPin> _pins = new();
    private bool _running, _fullscreenHidden, _mediaBusy, _floating;
    private Native.RECT _lastBounds;
    private long _audioRefreshedAt;
    private int _shownMinute = -1;

    private static App CurrentApp => (App)Application.Current;

    /// <summary>La barre de Windows que celle-ci remplace (zéro : celle de l'écran principal).</summary>
    public IntPtr NativeBar { get; }
    /// <summary>Barre d'un autre écran : ni lecteur ni applis en arrière-plan, comme sous Windows.</summary>
    private bool Secondary => NativeBar != IntPtr.Zero;
    private IntPtr CoveredBar => Secondary ? NativeBar : NativeTaskbar.Main;
    private ScreenInfo _screen = Screens.Primary;

    public TaskbarWindow() : this(IntPtr.Zero) { }

    internal TaskbarWindow(IntPtr nativeBar)
    {
        NativeBar = nativeBar;
        InitializeComponent();
        if (Secondary) TrayButton.Visibility = Visibility.Collapsed;
        ApplyStyle();
        SystemPanel.SizeChanged += (_, _) => FitLayout();
        MediaWidget.SizeChanged += (_, _) => FitLayout();
        _items.CollectionChanged += (_, _) => FitLayout();
        TaskList.ItemsSource = _items;
        TaskList.PreviewMouseLeftButtonDown += Drag_Down;
        TaskList.PreviewMouseMove += Drag_Move;
        TaskList.PreviewMouseLeftButtonUp += Drag_Up;
        TaskList.LostMouseCapture += (_, e) => { if (e.OriginalSource == TaskList) EndDrag(); }; // pas celle du bouton

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            // Jamais au premier plan : cliquer sur la barre ne retire pas le focus à l'appli en cours
            long ex = WinApi.GetWindowLong(_hwnd, WinApi.GWL_EXSTYLE);
            WinApi.SetWindowLong(_hwnd, WinApi.GWL_EXSTYLE, ex | WinApi.WS_EX_TOOLWINDOW | WinApi.WS_EX_NOACTIVATE);
            HwndSource.FromHwnd(_hwnd)!.CompositionTarget.RenderMode = RenderMode.SoftwareOnly; // presque toujours immobile : moins de mémoire que par la carte graphique
            ApplyTheme();
        };

        // Info-bulles : on remplace celles de WPF (posées sur l'icône) par notre étiquette au-dessus
        // Survol géré par nous : délai, puis étiquette au-dessus de l'élément ; les info-bulles WPF sont coupées
        PreviewMouseMove += (_, e) => OnHover(e.OriginalSource as DependencyObject);
        PreviewMouseDown += (_, _) => { _tipDelay.Stop(); _tipCandidate = null; HideTip(); _preview?.HidePreview(); };
        _tipDelay.Tick += (_, _) =>
        {
            _tipDelay.Stop();
            if (_tipCandidate != null && CursorOver(_tipCandidate)) ShowTip(_tipCandidate);
            _tipCandidate = null;
        };
        // Tant que l'étiquette est affichée : on vérifie où est vraiment le curseur (pas d'événements trompeurs)
        _tipWatch.Tick += (_, _) =>
        {
            if (_tipTarget == null) { _tipWatch.Stop(); return; }
            if (!CursorOver(_tipTarget)) HideTip();
        };

        _fast.Tick += (_, _) => FastTick();
        _slow.Tick += async (_, _) => await SlowTickAsync();
        _clock.Tick += (_, _) => UpdateClock();
    }

    // ============================================================ Cycle de vie
    public void Start()
    {
        if (_running) return;
        _running = true;
        new WindowInteropHelper(this).EnsureHandle();
        FocusTimer.Changed += UpdateClock;
        _lastBounds = NativeTaskbar.BoundsOf(CoveredBar);
        NativeTaskbar.Hide(App.Settings.BarAllScreens);
        PlaceBar();
        if (!Secondary) NativeTaskbar.RepairWorkArea(); // retire l'espace laissé par la version précédente
        ReloadPins();
        ApplyWidgetSettings();
        UpdateClock();
        FastTick();
        if (!_fullscreenHidden) Show();
        HookForeground();
        HookWindows();
        if (!Secondary) MediaService.Changed += OnMediaChanged;
        _fast.Start();
        _slow.Start();
        _clock.Start();
        _ = SlowTickAsync();
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;
        FocusTimer.Changed -= UpdateClock;
        MediaService.Changed -= OnMediaChanged;
        UnhookForeground();
        UnhookWindows();
        _fast.Stop();
        _slow.Stop();
        _clock.Stop();
        _fullscreenHidden = false;
        HideTip();
        _preview?.HidePreview();
        EndDrag();
        Hide(); // la barre de Windows est réaffichée par l'appli (App.SetTaskbarReplaced, Quit)
    }

    protected override void OnClosed(EventArgs e)
    {
        _preview?.Close();
        base.OnClosed(e);
    }

    // ============================================================ Position et apparence
    /// <summary>Se place exactement sur la barre de Windows (cachée), quelle que soit la mise à l'échelle.</summary>
    public void PlaceBar()
    {
        _screen = Screens.Of(CoveredBar);
        Screens.MoveTo(_hwnd, _screen);
        var r = BarPlacement.Strip(NativeTaskbar.BoundsOf(CoveredBar), _screen.Bounds, _screen.Scale);
        double scale = _screen.Scale;
        double left = r.Left / scale, top = r.Top / scale, width = (r.Right - r.Left) / scale, height = (r.Bottom - r.Top) / scale;

        // Barre flottante : plus étroite, centrée, décollée des bords, coins arrondis
        // (sur un écran étroit ou vertical, elle prend toute la largeur : les applis en ont besoin)
        int pct = width < 1200 ? 100 : Math.Clamp(App.Settings.TaskbarWidth, 40, 100);
        _floating = pct < 100;
        if (_floating)
        {
            double w = Math.Round(width * pct / 100.0);
            left += (width - w) / 2;
            width = w;
            // un peu plus haute qu'avant (44 px pour une barre Windows de 48) : place pour le trait sous les icônes
            top += 1;
            height -= 4;
        }
        Left = left;
        Top = top;
        Width = width;
        Height = height;
        if (_hwnd != IntPtr.Zero)
            WinApi.SetWindowPos(_hwnd, IntPtr.Zero, (int)Math.Round(left * scale), (int)Math.Round(top * scale),
                (int)Math.Round(width * scale), (int)Math.Round(height * scale), 0x0004 /* NOZORDER */ | 0x0010 /* NOACTIVATE */);
        ApplyCorners();
        LoadWallpaper();
        FitLayout();
    }

    public void ApplyTheme()
    {
        if (_hwnd != IntPtr.Zero)
        {
            int dark = Theme.StyleIsLight ? 0 : 1;
            Native.DwmSetWindowAttribute(_hwnd, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            int noTransition = 1;
            Native.DwmSetWindowAttribute(_hwnd, Native.DWMWA_TRANSITIONS_FORCEDISABLED, ref noTransition, sizeof(int));
        }
        ApplyCorners();
        LoadWallpaper();
    }

    /// <summary>Coins arrondis (Windows 11) quand la barre flotte, droits en pleine largeur.</summary>
    private void ApplyCorners()
    {
        // Liseré : tout autour quand la barre flotte, seulement en haut en pleine largeur
        BarEdge.BorderThickness = _floating ? new Thickness(1) : new Thickness(0, 1, 0, 0);
        BarEdge.CornerRadius = new CornerRadius(_floating ? 8 : 0);
        if (_hwnd == IntPtr.Zero || Environment.OSVersion.Version.Build < 22000) return;
        int pref = _floating ? 2 /* arrondi */ : 1 /* pas d'arrondi */;
        Native.DwmSetWindowAttribute(_hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
    }

    /// <summary>
    /// Fond « verre » : la bande du fond d'écran qui se trouve sous la barre, floutée.
    /// (Les fenêtres agrandies s'arrêtent au-dessus de la barre : derrière elle, il y a toujours le fond d'écran.)
    /// </summary>
    private void LoadWallpaper()
    {
        if (double.IsNaN(Left) || double.IsNaN(Top)) return; // pas encore placée
        var area = new Rect(Left, Top, Width, Height);
        if (WallpaperGlass.Key(_screen, area) is var key && key != _wallKey)
        {
            _wallKey = key;
            ShowGlass(WallpaperGlass.Under(_screen, area, decodeWidth: 640, radius: 4));
        }
        else SetTint();
    }

    private string _wallKey = "";
    private double _behind = -1;

    internal void ShowGlass(WallpaperGlass.Piece? glass)
    {
        WallImage.Source = glass?.Image;
        _behind = glass?.Brightness ?? -1;
        if (glass != null)
        {
            (WallImage.Width, WallImage.Height) = (glass.Place.Width, glass.Place.Height);
            Canvas.SetLeft(WallImage, glass.Place.X);
            Canvas.SetTop(WallImage, glass.Place.Y);
        }
        SetTint();
    }

    /// <summary>Teinte du verre, épaissie si le fond d'écran gênerait la lecture.</summary>
    private void SetTint()
    {
        if (_behind >= 0 && Application.Current.Resources["BarTint"] is SolidColorBrush b)
            Tint.Background = new SolidColorBrush(Glass.ReadableTint(b.Color, _behind, Theme.StyleIsLight));
        else
            Tint.SetResourceReference(Border.BackgroundProperty, "BarTint");
    }

    /// <summary>Position de la barre newback (en DIP) si elle est affichée, pour aligner les panneaux dessus.</summary>
    public Rect? VisibleBounds => _running && IsVisible ? new Rect(Left, Top, Width, Height) : null;

    public void ApplyWidgetSettings()
    {
        WidgetsPanel.Visibility = Secondary ? Visibility.Collapsed : Visibility.Visible;
        if (!App.Settings.WidgetMedia) MediaWidget.Visibility = Visibility.Collapsed;
        FitLayout();
    }

    /// <summary>Applique les réglages d'apparence de la barre : taille des icônes, logo, alignement, secondes.</summary>
    public void ApplyStyle()
    {
        var s = App.Settings;
        Resources["TaskIconSize"] = (double)s.BarIconSize;
        Resources["TaskIconMargin"] = new Thickness(0, (32 - s.BarIconSize) / 2.0, 0, 0); // garde l'espace avec le trait du dessous
        StartLogo.Content = StartLogos.Create(s.StartLogo);
        UpdateClock();
        FitLayout();
    }

    /// <summary>Partage la largeur entre widgets, applis et zone système (voir BarLayout).</summary>
    private void FitLayout()
    {
        const double button = 46; // une icône et ses marges
        var any = new Size(double.PositiveInfinity, double.PositiveInfinity);
        SystemPanel.Measure(any);
        double Wanted(FrameworkElement w)
        {
            if (Secondary || w.Visibility != Visibility.Visible) return 0;
            w.Measure(any);
            return w.DesiredSize.Width;
        }
        bool left = App.Settings.BarAlign == "Gauche";
        var fit = BarLayout.Compute(Width - 16, button * (_items.Count + 1), SystemPanel.DesiredSize.Width,
            new[] { Wanted(MediaWidget) }, left);

        MediaSlot.Visibility = fit.Widgets > 0 ? Visibility.Visible : Visibility.Collapsed;
        AppsScroll.MaxWidth = Math.Max(0, fit.Apps - button);
        Grid.SetColumn(AppsPanel, left ? 0 : 1);
        Grid.SetColumn(WidgetsPanel, left ? 1 : 0);
        WidgetsPanel.HorizontalAlignment = left ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        var star = new GridLength(1, GridUnitType.Star);
        LeftCol.Width = left ? GridLength.Auto : star;
        MidCol.Width = left ? star : GridLength.Auto;
        RightCol.Width = fit.Centered ? star : GridLength.Auto;
    }

    private void Apps_Wheel(object sender, MouseWheelEventArgs e)
    {
        if (AppsScroll.ScrollableWidth <= 0) return;
        HideTip();
        AppsScroll.ScrollToHorizontalOffset(AppsScroll.HorizontalOffset - Math.Sign(e.Delta) * 46);
        e.Handled = true;
    }

    /// <summary>Molette sur les icônes réseau et son : règle le volume.</summary>
    private void Volume_Wheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (AudioService.GetVolume() is not { } v) return;
        AudioService.SetVolume(v + Math.Sign(e.Delta) * 2);
        if (e.Delta > 0) AudioService.SetMute(false);
        UpdateSystemIcons();
    }

    // ============================================================ Mises à jour
    private void FastTick()
    {
        var fg = Native.GetForegroundWindow();
        if (fg != IntPtr.Zero && fg != _hwnd)
        {
            Native.GetWindowThreadProcessId(fg, out uint pid);
            if (pid != (uint)Environment.ProcessId) _lastForeground = fg;
        }

        if (!Secondary) CurrentApp.SyncBars(); // écran branché ou débranché, barre réaffichée par Windows…
        CheckFullscreen(); // filet de sécurité (les événements font l'essentiel, sans délai)

        if (_fullscreenHidden) return; // barre cachée (jeu, vidéo) : rien à mettre à jour

        RefreshItems();
    }

    /// <summary>Reconstruit la liste des applis, seulement si les fenêtres ou le premier plan ont changé.</summary>
    private void RefreshItems()
    {
        if (_dragging) return; // icône en cours de déplacement : on ne réordonne pas sous la souris
        var windows = WindowService.List();
        long sig = _lastForeground.ToInt64();
        foreach (var w in windows) sig = sig * 31 + w.Hwnd.ToInt64() * 17 + w.Title.GetHashCode();
        if (sig == _windowsSignature) return;
        _windowsSignature = sig;
        _tracked.Clear();
        foreach (var w in windows) _tracked.Add(w.Hwnd);
        UpdateItems(windows);
    }

    // ---- Fenêtres qui apparaissent / disparaissent : signalé tout de suite par Windows ----
    private const uint EVENT_OBJECT_DESTROY = 0x8001, EVENT_OBJECT_SHOW = 0x8002, EVENT_OBJECT_HIDE = 0x8003;
    private readonly HashSet<IntPtr> _tracked = new();
    private Native.WinEventDelegate? _winProc;
    private IntPtr _winHook;
    private DispatcherTimer? _refreshSoon;

    private void HookWindows()
    {
        if (_winHook != IntPtr.Zero) return;
        _refreshSoon ??= new DispatcherTimer(TimeSpan.FromMilliseconds(60), DispatcherPriority.Normal, (_, _) =>
        {
            _refreshSoon!.Stop();
            if (_running && !_fullscreenHidden) RefreshItems();
        }, Dispatcher);
        _refreshSoon.Stop();
        _winProc = (_, ev, hwnd, idObject, idChild, _, _) =>
        {
            if (idObject != 0 || idChild != 0 || hwnd == IntPtr.Zero) return; // seulement les fenêtres elles-mêmes
            // fermeture / masquage : seulement nos fenêtres suivies ; apparition : seulement les fenêtres principales
            if (ev == EVENT_OBJECT_SHOW ? !Native.IsTopLevel(hwnd) : !_tracked.Contains(hwnd)) return;
            _refreshSoon?.Stop();
            _refreshSoon?.Start(); // regroupe les événements rapprochés
        };
        _winHook = Native.SetWinEventHook(EVENT_OBJECT_DESTROY, EVENT_OBJECT_HIDE, IntPtr.Zero, _winProc, 0, 0, 0);
    }

    private void UnhookWindows()
    {
        if (_winHook != IntPtr.Zero) Native.UnhookWinEvent(_winHook);
        _winHook = IntPtr.Zero;
        _winProc = null;
        _refreshSoon?.Stop();
    }

    private async System.Threading.Tasks.Task SlowTickAsync()
    {
        // La barre de Windows a bougé (Explorer redémarré, résolution changée…)
        var b = NativeTaskbar.BoundsOf(CoveredBar);
        if (!b.IsEmpty && (b.Left != _lastBounds.Left || b.Top != _lastBounds.Top || b.Right != _lastBounds.Right || b.Bottom != _lastBounds.Bottom))
        {
            _lastBounds = b;
            PlaceBar();
        }

        if (_fullscreenHidden || !IsVisible) return; // barre cachée : rien à rafraîchir
        if (DateTime.Now.Minute != _shownMinute) UpdateClock(); // sortie de veille, heure changée
        UpdateSystemIcons();
        if (Secondary) return;
        // Windows prévient des changements ; on ne vérifie que de loin en loin
        if (App.Settings.WidgetMedia && Environment.TickCount64 - _mediaAt > MediaService.SafetyRate.TotalMilliseconds) await UpdateMediaAsync();
    }

    private void UpdateClock()
    {
        var now = DateTime.Now;
        bool seconds = App.Settings.ClockSeconds;
        // prochain réveil juste après le changement de minute (au lieu de chaque seconde), sauf si les secondes sont affichées
        _clock.Interval = TimeSpan.FromMilliseconds(seconds ? 1_010 - now.Millisecond : 60_050 - (now.Second * 1000 + now.Millisecond));
        _shownMinute = now.Minute;
        TimeText.Text = now.ToString(seconds ? "HH:mm:ss" : "HH:mm");
        DateText.Text = FocusTimer.Running ? "\u23F1 " + FocusTimer.Format(FocusTimer.Remaining) : now.ToString("dd/MM/yyyy");
    }

    private void UpdateSystemIcons()
    {
        var c = SystemToggles.ActiveConnection();
        NetGlyph.Text = c == "Wi-Fi" ? "" : c == "Ethernet" ? "" : "";

        if (!AudioService.Available || Environment.TickCount64 - _audioRefreshedAt > 30_000)
        {
            AudioService.Refresh();
            _audioRefreshedAt = Environment.TickCount64;
        }
        var v = AudioService.GetVolume() ?? 0;
        bool muted = AudioService.GetMute();
        VolumeGlyph.Text = muted || v == 0 ? "" : v < 34 ? "" : v < 67 ? "" : "";

        var bat = SystemToggles.Battery();
        BatteryGlyph.Visibility = bat == null ? Visibility.Collapsed : Visibility.Visible;
        if (bat is { } x)
            BatteryGlyph.Text = x.charging ? "" : x.percent switch
            {
                < 10 => "", < 30 => "", < 50 => "", < 70 => "", < 90 => "", _ => ""
            };
    }

    private long _mediaAt = long.MinValue / 2;

    private void OnMediaChanged()
    {
        if (!App.Settings.WidgetMedia) return;
        if (IsVisible) _ = UpdateMediaAsync();
        else _mediaAt = long.MinValue / 2; // barre cachée : à relire dès qu'elle revient
    }

    private async System.Threading.Tasks.Task UpdateMediaAsync()
    {
        if (_mediaBusy) return;
        _mediaBusy = true;
        _mediaAt = Environment.TickCount64;
        try
        {
            var m = await MediaService.GetAsync();
            if (m == null || !App.Settings.WidgetMedia)
            {
                MediaWidget.Visibility = Visibility.Collapsed;
                return;
            }
            MediaWidget.Visibility = Visibility.Visible;
            MediaTitle.Text = string.IsNullOrWhiteSpace(m.Title) ? "Lecture en cours" : m.Title;
            MediaArtist.Text = m.Artist;
            MediaCoverBrush.ImageSource = m.Cover;
            MediaCover.Visibility = m.Cover != null ? Visibility.Visible : Visibility.Collapsed;
            MediaPlayGlyph.Text = m.Playing ? "" : "";
        }
        finally
        {
            _mediaBusy = false;
        }
    }

    // ============================================================ Applis de la barre
    public void ReloadPins()
    {
        _pins = TaskbarPins.Load();
        _windowsSignature = 0;
        if (IsLoaded) UpdateItems(WindowService.List());
    }

    /// <summary>Nom de l'appli : celui du menu Démarrer pour les applis du Store, sinon la description du programme.</summary>
    private static string NameOf(AppWindow w) =>
        (w.AppId.Length > 0 ? CurrentApp.Apps.FirstOrDefault(a => a.ParsingName.Equals(w.AppId, StringComparison.OrdinalIgnoreCase))?.Name : null)
        ?? WindowService.AppName(w.ExePath, w.Title);

    internal void UpdateItems(List<AppWindow> windows)
    {
        var existing = _items.ToDictionary(i => i.Key);
        var shown = _items.Where(i => !i.IsPinned || !_pins.Any(p => p.LnkPath == i.LnkPath)).Select(i => i.Key).ToList();
        var desired = new List<TaskItem>();
        foreach (var g in TaskGroups.Build(_pins, windows, shown, NameOf))
        {
            existing.TryGetValue(g.Key, out var item);
            if (g.Pin is { } pin)
            {
                item ??= new TaskItem { Key = g.Key, ExePath = pin.Target, Icon = IconLoader.Get(pin.LnkPath) };
                item.LnkPath = pin.LnkPath;
                item.Name = pin.Name;
            }
            else
            {
                var first = g.Windows[0];
                if (item == null || item.IsPinned) // nouvelle, ou tout juste détachée de la barre
                    item = new TaskItem { Key = g.Key, ExePath = first.ExePath, Name = NameOf(first), Icon = WindowService.IconFor(first) };
                item.LnkPath = null;
            }
            item.Windows = g.Windows;
            desired.Add(item);
        }
        // États
        foreach (var item in desired)
        {
            item.IsRunning = item.Windows.Count > 0;
            item.IsActive = item.Windows.Any(w => w.Hwnd == _lastForeground);
            item.Tooltip = item.Windows.Count switch
            {
                0 => item.Name,
                1 => item.Windows[0].Title,
                _ => $"{item.Name} — {item.Windows.Count} fenêtres",
            };
        }

        // Ordre choisi à la souris (épinglées et ouvertes mélangées) ; les nouvelles applis arrivent à la fin
        if (_userOrder.Count > 0)
        {
            _userOrder.RemoveAll(k => !desired.Any(d => d.Key == k));
            desired = desired.Select((d, i) => (d, i))
                .OrderBy(x => { int u = _userOrder.IndexOf(x.d.Key); return u < 0 ? int.MaxValue : u; })
                .ThenBy(x => x.i)
                .Select(x => x.d).ToList();
        }

        // Mise à jour minimale de la liste affichée (pas de clignotement)
        for (int i = 0; i < desired.Count; i++)
        {
            if (i < _items.Count && ReferenceEquals(_items[i], desired[i])) continue;
            int old = _items.IndexOf(desired[i]);
            if (old >= 0) _items.Move(old, i);
            else _items.Insert(i, desired[i]);
        }
        while (_items.Count > desired.Count) _items.RemoveAt(_items.Count - 1);
    }

    private static void Launch(TaskItem item)
    {
        try
        {
            if (item.LnkPath != null && File.Exists(item.LnkPath))
                Shell.Open(item.LnkPath);
            else if (item.Windows.FirstOrDefault(w => w.AppId.Contains('!')) is { } store) // appli du Store
                Shell.Open(@"shell:AppsFolder\" + store.AppId);
            else if (File.Exists(item.ExePath))
                Process.Start(new ProcessStartInfo(item.ExePath) { UseShellExecute = true });
        }
        catch
        {
            // ignoré
        }
    }

    private void Task_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not TaskItem item) return;
        var ws = item.Windows.Where(w => WinApi.IsWindow(w.Hwnd)).ToList();
        if (ws.Count == 0)
        {
            Launch(item);
            return;
        }
        int current = ws.FindIndex(w => w.Hwnd == _lastForeground && !WinApi.IsIconic(w.Hwnd));
        if (current < 0)
        {
            WindowService.Activate(ws[0].Hwnd);               // ramène l'appli
        }
        else if (ws.Count == 1)
        {
            WindowService.Minimize(ws[0].Hwnd);               // déjà au premier plan : réduit
            _lastForeground = IntPtr.Zero;
        }
        else
        {
            WindowService.Activate(ws[(current + 1) % ws.Count].Hwnd); // plusieurs fenêtres : on passe à la suivante
        }
    }

    private void Task_MouseDown(object sender, MouseButtonEventArgs e)
    {
        // Clic molette : nouvelle fenêtre
        if (e.ChangedButton != MouseButton.Middle || (sender as FrameworkElement)?.DataContext is not TaskItem item) return;
        Launch(item);
        e.Handled = true;
    }

    // ============================================================ Glisser-déposer des icônes
    // On attrape une icône à la souris et on la déplace : elle suit le curseur, les voisines s'écartent
    // en glissant. N'importe quelle icône peut aller n'importe où ; l'ordre des épinglées est enregistré.
    private TaskItem? _dragItem;
    private readonly List<string> _userOrder = new(); // ordre choisi à la souris (clés des icônes)
    private bool _dragging;
    private Point _dragStart;
    private double _grab; // où l'icône a été attrapée, par rapport à son milieu

    private FrameworkElement? ContainerOf(TaskItem item) => TaskList.ItemContainerGenerator.ContainerFromItem(item) as FrameworkElement;

    private static TranslateTransform ShiftOf(FrameworkElement c)
    {
        if (c.RenderTransform is TranslateTransform t && !t.IsFrozen) return t;
        t = new TranslateTransform();
        c.RenderTransform = t;
        return t;
    }

    private void Drag_Down(object sender, MouseButtonEventArgs e)
    {
        if (_dragging) EndDrag(); // relâchement précédent perdu (fenêtre activée entre-temps…)
        _dragItem = (e.OriginalSource as FrameworkElement)?.DataContext as TaskItem;
        _dragging = false;
        _dragStart = e.GetPosition(TaskList);
    }

    private void Drag_Move(object sender, MouseEventArgs e)
    {
        if (_dragItem == null) return;
        if (e.LeftButton != MouseButtonState.Pressed) { EndDrag(); return; }
        var pos = e.GetPosition(TaskList);
        bool starting = !_dragging;
        if (starting)
        {
            if (Math.Abs(pos.X - _dragStart.X) < 8) return; // petit seuil : un simple clic reste un clic
            _dragging = true;
            HideTip();
            _tipDelay.Stop();
            _preview?.HidePreview();
            TaskList.CaptureMouse(); // le bouton perd la souris : pas de « clic » au relâchement
            if (ContainerOf(_dragItem) is { } c0) Panel.SetZIndex(c0, 1);
        }
        if (ContainerOf(_dragItem) is not { } c) return;
        double slot = c.ActualWidth + c.Margin.Left + c.Margin.Right;
        if (slot <= 0) return;
        if (starting) _grab = _dragStart.X - (_items.IndexOf(_dragItem) + 0.5) * slot;
        double middle = pos.X - _grab; // l'icône reste sous le curseur là où on l'a prise

        // emplacement visé : n'importe où dans la barre
        int lo = 0, hi = _items.Count - 1;
        int from = _items.IndexOf(_dragItem);
        int to = Math.Clamp((int)Math.Floor(middle / slot), lo, hi);
        if (to != from && from >= 0)
        {
            _items.Move(from, to);
            // les icônes poussées glissent jusqu'à leur nouvelle place
            int step = to > from ? 1 : -1;
            for (int i = from; i != to; i += step)
                if (ContainerOf(_items[i]) is { } n)
                {
                    var shift = ShiftOf(n);
                    Motion.To(shift, TranslateTransform.XProperty, 0, Motion.Fast, from: shift.X + step * slot); // même encore en mouvement
                }
            from = to;
        }
        // l'icône déplacée suit le curseur (décalage par rapport à sa place dans la barre)
        var t = ShiftOf(c);
        t.BeginAnimation(TranslateTransform.XProperty, null);
        t.X = Math.Clamp(middle - (from + 0.5) * slot, (lo - from) * slot - slot / 2, (hi - from) * slot + slot / 2);
    }

    private void Drag_Up(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) { _dragItem = null; return; }
        e.Handled = true;
        EndDrag();
    }

    private void EndDrag()
    {
        var item = _dragItem;
        bool moved = _dragging;
        _dragItem = null;
        _dragging = false;
        if (TaskList.IsMouseCaptured) TaskList.ReleaseMouseCapture();
        if (item == null || !moved) return;

        if (ContainerOf(item) is { } c)
        {
            Panel.SetZIndex(c, 0);
            var t = ShiftOf(c);
            Motion.To(t, TranslateTransform.XProperty, 0, Motion.Fast);
        }
        // ordre affiché retenu ; celui des épinglées entre elles est enregistré pour les prochains démarrages
        _userOrder.Clear();
        _userOrder.AddRange(_items.Select(i => i.Key));
        {
            App.Settings.TaskbarPinOrder = _items.Where(i => i.LnkPath != null).Select(i => Path.GetFileName(i.LnkPath!)).ToList();
            App.Settings.Save();
            _pins = TaskbarPins.Load();
        }
        foreach (var b in CurrentApp.Bars)
            if (b != this) { b._userOrder.Clear(); b.ReloadPins(); }
        _windowsSignature = 0; // prochaine mise à jour complète
    }

    private void Task_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TaskItem item } fe) return;
        e.Handled = true;
        var menu = new ContextMenu();

        foreach (var w in item.Windows.Take(10))
        {
            var hwnd = w.Hwnd;
            var title = w.Title.Length > 48 ? w.Title[..47] + "…" : w.Title;
            menu.Items.Add(MenuEntry(title, "", () => WindowService.Activate(hwnd)));
        }
        if (item.Windows.Count > 0) menu.Items.Add(new Separator());

        menu.Items.Add(MenuEntry(item.Windows.Count > 0 ? "Nouvelle fenêtre" : "Ouvrir", "", () => Launch(item)));

        // Pas les applis du Store : leur programme (parfois ApplicationFrameHost.exe) ne se lance pas directement
        bool pinnable = File.Exists(item.ExePath) && !item.ExePath.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase)
                        && !item.Key.StartsWith("app:") && !item.Windows.Any(w => w.AppId.Contains('!'));
        if (item.IsPinned)
        {
            var lnk = item.LnkPath!;
            menu.Items.Add(MenuEntry("Déplacer à gauche", "", () => { TaskbarPins.Move(lnk, -1); PinsChanged(true); }));
            menu.Items.Add(MenuEntry("Déplacer à droite", "", () => { TaskbarPins.Move(lnk, +1); PinsChanged(true); }));
            menu.Items.Add(MenuEntry("Détacher de la barre des tâches", "", () => { TaskbarPins.Unpin(lnk); PinsChanged(false); }));
        }
        else if (pinnable)
        {
            menu.Items.Add(MenuEntry("Épingler à la barre des tâches", "", () => { TaskbarPins.Pin(item.ExePath, item.Name); PinsChanged(false); }));
        }

        if (item.Windows.Count > 0)
        {
            menu.Items.Add(new Separator());
            var ws = item.Windows.ToList();
            menu.Items.Add(MenuEntry(ws.Count > 1 ? $"Fermer toutes les fenêtres ({ws.Count})" : "Fermer la fenêtre", "",
                () => { foreach (var w in ws) WindowService.Close(w.Hwnd); }));
        }

        menu.PlacementTarget = fe;
        menu.Placement = PlacementMode.Top;
        menu.IsOpen = true;
    }

    /// <summary>Les épingles sont communes à toutes les barres : chacune relit la liste.</summary>
    /// <param name="moved">L'ordre a été changé par le menu : il remplace celui choisi à la souris.</param>
    private static void PinsChanged(bool moved)
    {
        foreach (var b in CurrentApp.Bars)
        {
            if (moved) b._userOrder.Clear();
            b.ReloadPins();
        }
    }

    private static MenuItem MenuEntry(string header, string glyph, Action action) => GlassMenu.Entry(header, glyph, action);

    // ============================================================ Étiquette au survol
    private FrameworkElement? _tipTarget, _tipCandidate;
    private readonly DispatcherTimer _tipDelay = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private readonly DispatcherTimer _tipWatch = new() { Interval = TimeSpan.FromMilliseconds(120) };

    /// <summary>Le curseur est-il réellement au-dessus de l'élément ? (position écran, pas d'événement WPF)</summary>
    private static bool CursorOver(FrameworkElement el)
    {
        if (!el.IsVisible || PresentationSource.FromVisual(el) == null) return false;
        WinApi.GetCursorPos(out var p);
        var tl = el.PointToScreen(new Point(0, 0));
        var br = el.PointToScreen(new Point(el.ActualWidth, el.ActualHeight));
        return p.X >= tl.X - 1 && p.X <= br.X + 1 && p.Y >= tl.Y - 1 && p.Y <= br.Y + 1;
    }

    private WindowPreview? _preview;

    private void OnHover(DependencyObject? source)
    {
        if (_dragging) return;
        var owner = FindTipOwner(source);
        if (owner != null) ToolTipService.SetIsEnabled(owner, false); // jamais l'info-bulle WPF (posée sur l'icône)

        // Aperçus des fenêtres déjà affichés : on reste dessus, ou on passe tout de suite à une autre appli ouverte
        if (_preview?.IsVisible == true)
        {
            if (owner?.ToolTip is TaskItem ti && ti.Windows.Count > 0)
            {
                if (!ReferenceEquals(_preview.Owner2, ti)) ShowTip(owner);
                return;
            }
            if (owner == null) return; // entre l'icône et les aperçus
            _preview.HidePreview();
        }
        if (owner == _tipTarget || owner == _tipCandidate) return;
        if (owner == null && _tipTarget != null && CursorOver(_tipTarget)) return; // événement parasite
        HideTip();
        _tipDelay.Stop();
        _tipCandidate = owner;
        if (owner != null) _tipDelay.Start();
    }

    private void ShowTip(FrameworkElement target)
    {
        // Appli ouverte : aperçus de ses fenêtres (miniatures en direct) au lieu de la simple étiquette
        if (target.ToolTip is TaskItem open && open.Windows.Count > 0)
        {
            HideTip();
            _tipCandidate = null;
            (_preview ??= new WindowPreview()).ShowFor(target, open, open.Name, open.Windows, Top, _screen);
            return;
        }

        string title, sub = "";
        if (target.ToolTip is TaskItem item)
        {
            title = item.Name;
            sub = item.Windows.Count switch
            {
                0 => "Épinglée",
                1 => item.Windows[0].Title != item.Name ? item.Windows[0].Title : "",
                _ => $"{item.Windows.Count} fenêtres ouvertes",
            };
        }
        else
        {
            title = target.ToolTip?.ToString() ?? "";
        }
        if (title.Length == 0) return;

        TipTitle.Text = title;
        TipSub.Text = sub;
        TipSub.Visibility = sub.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        _tipTarget = target;
        HoverTip.IsOpen = false;          // force le recalcul de la position

        // Position calculée nous-mêmes (en DIP, relative à la barre) : centrée sur l'élément,
        // le bas de l'étiquette 6 px au-dessus du bord supérieur de la barre (la marge de 10 sert à l'ombre).
        // La taille n'est fiable qu'une fois l'étiquette ouverte (police et styles alors appliqués) :
        // on l'ouvre invisible, on mesure sa vraie largeur, puis on la place.
        TipBorder.BeginAnimation(OpacityProperty, null); // sinon l'ancien fondu la garde visible pendant la mesure
        TipBorder.Opacity = 0;
        HoverTip.PlacementTarget = this;
        HoverTip.IsOpen = true;
        TipBorder.UpdateLayout();
        double w = TipBorder.ActualWidth + TipBorder.Margin.Left + TipBorder.Margin.Right;
        double h = TipBorder.ActualHeight + TipBorder.Margin.Top + TipBorder.Margin.Bottom;
        var origin = target.TranslatePoint(new Point(0, 0), this);
        HoverTip.HorizontalOffset = origin.X + target.ActualWidth / 2 - w / 2; // milieu de l'étiquette = milieu de l'icône
        HoverTip.VerticalOffset = -h + 10 - 6;
        AlignTip(target);
        // une fois la fenêtre de l'étiquette réellement déplacée, on vérifie encore
        Dispatcher.BeginInvoke(() =>
        {
            if (_tipTarget != target) return;
            AlignTip(target);
            TipGlass.Capture(); // en place et encore invisible : le verre ne se voit pas lui-même
            Motion.Fade(TipBorder, 1, 140, from: 0);
            Motion.To(TipShift, TranslateTransform.YProperty, 0, Motion.Fast, from: 6);
        }, DispatcherPriority.Loaded);
        _tipWatch.Start();
    }

    /// <summary>
    /// Corrige la position à partir des positions réelles à l'écran :
    /// le milieu de l'étiquette est ramené exactement au milieu de l'élément survolé.
    /// </summary>
    private void AlignTip(FrameworkElement target)
    {
        try
        {
            var src = PresentationSource.FromVisual(TipBorder);
            if (src?.CompositionTarget == null || PresentationSource.FromVisual(target) == null) return;
            TipBorder.UpdateLayout();
            double tipMid = (TipBorder.PointToScreen(new Point(0, 0)).X + TipBorder.PointToScreen(new Point(TipBorder.ActualWidth, 0)).X) / 2;
            double targetMid = (target.PointToScreen(new Point(0, 0)).X + target.PointToScreen(new Point(target.ActualWidth, 0)).X) / 2;
            double delta = (targetMid - tipMid) / src.CompositionTarget.TransformToDevice.M11; // pixels → DIP
            if (Math.Abs(delta) > 0.5) HoverTip.HorizontalOffset += delta;
        }
        catch
        {
            // position approximative conservée
        }
    }

    /// <summary>Remonte jusqu'à l'élément qui porte l'info-bulle.</summary>
    private static FrameworkElement? FindTipOwner(DependencyObject? d)
    {
        while (d != null)
        {
            if (d is FrameworkElement f && f.ToolTip != null) return f;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d)
                : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }

    private void HideTip()
    {
        _tipWatch.Stop();
        _tipTarget = null;
        if (HoverTip.IsOpen) HoverTip.IsOpen = false;
    }

    // ============================================================ Boutons
    private void Start_Click(object sender, RoutedEventArgs e) { CurrentApp.ActiveBar = this; CurrentApp.Menu?.Toggle(); }

    private void Start_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        CurrentApp.ActiveBar = this;
        CurrentApp.PowerMenu.Toggle();
    }

    public Rect? StartButtonBounds
    {
        get
        {
            if (!IsVisible) return null;
            var p = StartButton.TranslatePoint(new Point(0, 0), this);
            return new Rect(Left + p.X, Top, StartButton.ActualWidth, Height);
        }
    }
    private void System_Click(object sender, RoutedEventArgs e) { CurrentApp.ActiveBar = this; CurrentApp.ControlCenter.Toggle(); }
    private void Media_Click(object sender, RoutedEventArgs e) { CurrentApp.ActiveBar = this; CurrentApp.MediaFlyout.Toggle(); }

    /// <summary>Position du widget « Lecture en cours » (en DIP), pour ouvrir sa fenêtre juste au-dessus.</summary>
    public Rect? MediaWidgetBounds
    {
        get
        {
            if (!IsVisible || MediaWidget.Visibility != Visibility.Visible) return null;
            var p = MediaWidget.TranslatePoint(new Point(0, 0), this);
            return new Rect(Left + p.X, Top, MediaWidget.ActualWidth, Height);
        }
    }
    private void Clock_Click(object sender, RoutedEventArgs e) { CurrentApp.ActiveBar = this; CurrentApp.ClockFlyout.Toggle(); }

    private void Desktop_Click(object sender, MouseButtonEventArgs e) => WinApi.SendWinShortcut(0x44); // Win + D

    private async void MediaPlay_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        MediaPlayGlyph.Text = MediaPlayGlyph.Text == "" ? "" : "";
        await MediaService.PlayPauseAsync();
        await System.Threading.Tasks.Task.Delay(300);
        await UpdateMediaAsync();
    }

    // ============================================================ Icônes de la zone de notification
    private void Tray_Click(object sender, RoutedEventArgs e) { CurrentApp.ActiveBar = this; CurrentApp.TrayFlyout.Toggle(); }

    /// <summary>Position de la flèche ^ (en DIP), pour ouvrir la fenêtre des applis juste au-dessus.</summary>
    public Rect? TrayButtonBounds
    {
        get
        {
            if (!IsVisible) return null;
            var p = TrayButton.TranslatePoint(new Point(0, 0), this);
            return new Rect(Left + p.X, Top, TrayButton.ActualWidth, Height);
        }
    }
}
