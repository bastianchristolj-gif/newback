using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace LightStart;

/// <summary>
/// « Dynamic Island » accrochée au bord haut de l'écran :
/// - compacte : l'heure (+ pochette et égaliseur pendant la lecture) ;
/// - au clic (jamais au survol) : des « pages » choisies par la barre de points à gauche (ou la molette) :
///   1. le lecteur (pochette, titre, vague, commandes, flèches pour changer de lecteur) ;
///   2. les fonds d'écran d'un dossier : un clic sur une vignette change le fond d'écran.
/// La fenêtre est transparente (les clics passent à travers en dehors de l'île).
/// </summary>
public partial class IslandWindow : Window
{
    private enum State { Compact, Media }

    private const double CompactW = 140, CompactMediaW = 232, CompactH = 34;
    private const double MediaW = 464, MediaH = 164;
    private const double WinW = MediaW + 120, WinH = MediaH + 56; // place pour les coins évasés et l'ombre
    private const int PageCount = 2;

    private static App CurrentApp => (App)Application.Current;

    private State _state = State.Compact;
    private MediaInfo? _media;
    private bool _busy, _running, _hiddenForFullscreen, _seeking;

    private readonly DispatcherTimer _clock = new();
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(2) };


    public IslandWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            // ne prend jamais le focus, absente d'Alt+Tab
            var h = new WindowInteropHelper(this).Handle;
            long ex = WinApi.GetWindowLong(h, WinApi.GWL_EXSTYLE);
            WinApi.SetWindowLong(h, WinApi.GWL_EXSTYLE, ex | 0x08000000L /* NOACTIVATE */ | 0x80L /* TOOLWINDOW */);
            var source = HwndSource.FromHwnd(h)!;
            source.CompositionTarget.RenderMode = RenderMode.SoftwareOnly; // fenêtre transparente : plus léger que par la carte graphique
            source.AddHook(OnWindowMessage);
        };
        _fitSoon.Tick += (_, _) => { _fitSoon.Stop(); if (_running) FitWindow(); };
        Pill.SizeChanged += (_, _) => DrawShape(Pill.ActualWidth, Pill.ActualHeight);

        _clock.Tick += (_, _) => UpdateClock();
        _poll.Tick += async (_, _) => await RefreshMediaAsync();
        foreach (var key in new[] { "IslandAccent", "IslandBadgeBg", "IslandBadgeFg", "IslandPlayBg", "IslandPlayFg" }) _neutral[key] = Resources[key];
        ApplyTint();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { SetState(State.Compact); e.Handled = true; } };
        BuildDots();

        Wave.Dragging += f =>
        {
            _seeking = true;
            if (_media != null) ShowTime(_media.Duration * f, _media.Duration);
        };
        Wave.SeekRequested += async f =>
        {
            if (_media != null) await MediaService.SeekAsync(TimeSpan.FromSeconds(f * _media.Duration.TotalSeconds));
            await Task.Delay(250);
            _seeking = false;
            await RefreshMediaAsync();
        };
    }

    // ============================================================ Forme
    /// <summary>
    /// Dessin de l'île : elle sort du bord de l'écran. En haut, les coins sont inversés (ils s'évasent vers le bord,
    /// en dehors du contenu) ; en bas, ils sont arrondis normalement. Suit la taille pendant l'animation.
    /// Toutes les couches du verre partagent cette forme.
    /// </summary>
    private void DrawShape(double w, double h)
    {
        double bottom = Math.Min(h / 2, 30), flare = Flare(h), x = (WinW - w) / 2 - flare;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            Size round = new(bottom, bottom), inverted = new(flare, flare);
            c.BeginFigure(new Point(x, 0), isFilled: true, isClosed: false); // pas de trait le long du bord de l'écran
            c.ArcTo(new Point(x + flare, flare), inverted, 0, false, SweepDirection.Clockwise, true, false);
            c.LineTo(new Point(x + flare, h - bottom), true, false);
            c.ArcTo(new Point(x + flare + bottom, h), round, 0, false, SweepDirection.Counterclockwise, true, false);
            c.LineTo(new Point(x + flare + w - bottom, h), true, false);
            c.ArcTo(new Point(x + flare + w, h - bottom), round, 0, false, SweepDirection.Counterclockwise, true, false);
            c.LineTo(new Point(x + flare + w, flare), true, false);
            c.ArcTo(new Point(x + w + 2 * flare, 0), inverted, 0, false, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        GlassLayer.Clip = g; // chaque couche s'arrête net au bord du verre
        foreach (var layer in new[] { ShadowShape, TintShape, Glow, SheenShape, Edge0, Edge1, Edge2, Edge3, Edge4, Edge5, Rim }) layer.Data = g;
        // le contenu ne dépasse pas des coins du bas ; en haut il va jusqu'au bord
        Pill.Clip = new RectangleGeometry(new Rect(0, -bottom, w, h + bottom), bottom, bottom);
    }

    private static double Flare(double h) => Math.Min(h * 0.35, 22);

    // ============================================================ Verre
    private readonly System.Collections.Generic.Dictionary<string, object> _neutral = new(); // couleurs sans pochette
    private IslandGlass? _glass;
    private bool _capturing;

    private static bool GlassWanted => App.Settings.Transparency != "Aucune" && !SystemParameters.HighContrast;

    /// <summary>Zone d'écran à flouter (toute la place que l'île peut prendre, avec une marge) et place de l'île fermée dedans, en pixels.</summary>
    private (System.Drawing.Rectangle Area, System.Drawing.Rectangle Self, double Scale) GlassArea()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        double s = dpi.DpiScaleX;
        int Px(double v) => (int)Math.Round(v * s);
        var at = WantedBounds();
        var area = new System.Drawing.Rectangle(at.Left, at.Top, at.Right - at.Left, at.Bottom - at.Top);
        double w = Pill.ActualWidth + 2 * Flare(Pill.ActualHeight) + 4;
        return (area, new System.Drawing.Rectangle(Px((WinW - w) / 2), 0, Px(w), Px(Pill.ActualHeight + 2)), s);
    }

    /// <summary>
    /// Met le verre à jour. Seulement île fermée : ouverte, elle cache ce qu'il faudrait capturer,
    /// et elle garde l'image prise juste avant de s'ouvrir.
    /// </summary>
    private async Task RefreshGlassAsync()
    {
        if (!GlassWanted) { ShowGlass(null, false); return; }
        if (_capturing || !_running || _hiddenForFullscreen || _state != State.Compact || Pill.ActualHeight > CompactH + 1) return;
        _capturing = true;
        try
        {
            var (area, self, scale) = GlassArea();
            int blur = App.Settings.BlurRadius;
            var g = await Task.Run(() => IslandGlass.Capture(area, self, scale, blur));
            if (g != null && _state == State.Compact) ShowGlass(g, true);
        }
        finally
        {
            _capturing = false;
        }
    }

    /// <summary>Juste avant de s'ouvrir : image toute fraîche.</summary>
    private void RefreshGlassNow()
    {
        if (!GlassWanted) { ShowGlass(null, false); return; }
        if (!_running || Pill.ActualHeight > CompactH + 1) return; // rouverte pendant qu'elle se fermait
        var (area, self, scale) = GlassArea();
        if (IslandGlass.Capture(area, self, scale, App.Settings.BlurRadius) is { } g) ShowGlass(g, false);
    }

    private void ShowGlass(IslandGlass? g, bool fade)
    {
        if (g != null && g.SameAs(_glass)) return;
        if (g == null && _glass == null) return;
        _glass = g;
        BackOld.Source = fade ? BackNew.Source : null;
        BackNew.Source = g?.Image;
        foreach (var i in new[] { BackOld, BackNew }) (i.Width, i.Height) = (WinW, WinH);
        Motion.Fade(BackNew, 1, fade ? 300 : 1, from: fade ? 0 : 1, done: () => BackOld.Source = null);
        ApplyTint();
    }

    /// <summary>
    /// Teinte sombre du verre : légère sur un fond sombre, plus forte sur un fond clair (le texte blanc reste lisible),
    /// et toujours plus dense en haut, pour que l'île ait l'air de sortir du cadre de l'écran.
    /// </summary>
    private void ApplyTint()
    {
        double a = _glass == null ? 1 : 0.34 + 0.32 * Math.Clamp(_glass.Brightness * 1.25, 0, 1);
        Color At(double alpha) => Color.FromArgb((byte)(255 * Math.Clamp(alpha, 0, 1)), 0x0A, 0x0A, 0x0D);
        var tint = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        tint.GradientStops.Add(new GradientStop(At(a + 0.26), 0));
        tint.GradientStops.Add(new GradientStop(At(a + 0.04), 0.45));
        tint.GradientStops.Add(new GradientStop(At(_glass == null ? 1 : a), 1));
        tint.Freeze();
        TintShape.Fill = tint;
    }

    // ============================================================ Cycle de vie
    public void Start()
    {
        if (_running) return;
        _running = true;
        UpdateClock();
        new WindowInteropHelper(this).EnsureHandle();
        FitWindow();
        Show();
        FitWindow();
        _clock.Start();
        _poll.Start();
        FullscreenWatcher.Changed += CheckFullscreen; // plein écran : prévenu par Windows, sans boucle
        MediaService.Changed += OnMediaChanged;
        CheckFullscreen();
        _ = RefreshMediaAsync();
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;
        _clock.Stop();
        _poll.Stop();
        _fitSoon.Stop();
        MediaService.Changed -= OnMediaChanged;
        FullscreenWatcher.Changed -= CheckFullscreen;
        SetEq(false);
        Hide();
    }

    /// <summary>Résolution ou écran principal changé : l'île se recentre.</summary>
    public void PlaceIsland()
    {
        if (!_running) return;
        FitWindow();
        _ = RefreshGlassAsync();
    }

    /// <summary>
    /// La fenêtre garde toujours la taille de l'île ouverte, centrée en haut : redimensionner une fenêtre
    /// transparente coûte une image et fait « sauter » l'île. La partie vide laisse passer les clics.
    /// </summary>
    private void FitWindow()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero || InPlace(h)) return;
        Screens.MoveTo(h, Screens.Primary); // WPF prend d'abord l'échelle de cet écran
        var r = WantedBounds();
        WinApi.SetWindowPos(h, IntPtr.Zero, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, 0x0004 /* NOZORDER */ | 0x0010 /* NOACTIVATE */);
    }

    /// <summary>
    /// Place exacte de la fenêtre, en pixels, demandée à Windows à chaque fois : les tailles d'écran gardées par WPF
    /// sont parfois encore celles d'avant quand un écran se rallume ou change de résolution.
    /// </summary>
    private static Native.RECT WantedBounds()
    {
        var s = Screens.Primary;
        int w = (int)Math.Round(WinW * s.Scale), h = (int)Math.Round(WinH * s.Scale);
        int left = s.Bounds.Left + (s.Bounds.Right - s.Bounds.Left - w) / 2;
        return new Native.RECT { Left = left, Top = s.Bounds.Top, Right = left + w, Bottom = s.Bounds.Top + h };
    }

    private static bool InPlace(IntPtr h)
    {
        var want = WantedBounds();
        return Native.GetWindowRect(h, out var now) && now.Left == want.Left && now.Top == want.Top && now.Right == want.Right && now.Bottom == want.Bottom;
    }

    private readonly DispatcherTimer _fitSoon = new() { Interval = TimeSpan.FromMilliseconds(150) };

    /// <summary>Windows a déplacé la fenêtre (écran éteint, rebranché, autre résolution) : elle revient au milieu.</summary>
    private IntPtr OnWindowMessage(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        const int WM_WINDOWPOSCHANGED = 0x0047, WM_DISPLAYCHANGE = 0x007E, WM_DPICHANGED = 0x02E0;
        if (_running && (msg is WM_DISPLAYCHANGE or WM_DPICHANGED || (msg == WM_WINDOWPOSCHANGED && !InPlace(h))))
        {
            _fitSoon.Stop();
            _fitSoon.Start();
        }
        return IntPtr.Zero;
    }

    /// <summary>Plein écran (jeu, vidéo) : l'île s'efface.</summary>
    private void CheckFullscreen()
    {
        if (!_running) return;
        FitWindow();
        bool full = WindowService.FullscreenOn(Screens.Primary);
        if (full && !_hiddenForFullscreen && _state == State.Compact) { _hiddenForFullscreen = true; Hide(); SetEq(false); }
        else if (!full && _hiddenForFullscreen) { _hiddenForFullscreen = false; Show(); SetEq(_media?.Playing == true); }
        _ = RefreshGlassAsync(); // autre fenêtre au premier plan : ce qu'il y a derrière l'île a changé
    }

    // ============================================================ États
    private void SetState(State s)
    {
        if (s == _state) return;
        bool open = s == State.Media;
        if (open) RefreshGlassNow();
        var old = _state;
        _state = s;

        // Ouverture vive avec un très léger rebond, fermeture plus rapide et sans rebond.
        // Un clic pendant le mouvement fait demi-tour en gardant la vitesse.
        var (w, h) = TargetSize(s);
        double response = open ? 0.42 : 0.34, damping = open ? 0.82 : 1;
        Motion.To(Pill, WidthProperty, w, response, damping);
        Motion.To(Pill, HeightProperty, h, response, damping, done: () => { if (_state == State.Compact) _ = RefreshGlassAsync(); });
        Motion.Fade(ShadowShape, open ? 1 : 0, open ? 300 : 160);
        Motion.Fade(Glow, open ? 1 : 0, 260);

        // Contenus : l'ancien s'efface tout de suite, le nouveau arrive quand l'île a pris l'essentiel de sa taille
        Swap(View(old), false, 0);
        Swap(View(s), true, open ? 90 : 110);
        SetEq(_media?.Playing == true);

        SetPollRate();
        if (!open) Dispatcher.InvokeAsync(CheckFullscreen, DispatcherPriority.Background); // plein écran arrivé pendant qu'elle était ouverte
        else if (_page == 1) LoadWallpapers();
    }

    private (double w, double h) TargetSize(State s) => s switch
    {
        State.Media => (MediaW, MediaH),
        _ => (_media != null ? CompactMediaW : CompactW, CompactH),
    };

    private FrameworkElement View(State s) => s switch
    {
        State.Media => MediaView,
        _ => CompactView,
    };

    /// <summary>Fondu d'un contenu de l'île, depuis son état affiché ; il se pose en grandissant et repart en rapetissant.</summary>
    private static void Swap(FrameworkElement el, bool show, double delayMs)
    {
        if (el.RenderTransform is not ScaleTransform st || st.IsFrozen)
        {
            st = new ScaleTransform(1, 1);
            el.RenderTransform = st;
            el.RenderTransformOrigin = new Point(0.5, 0);
        }
        if (show)
        {
            if (el.Visibility != Visibility.Visible && !Motion.Reduced) st.ScaleX = st.ScaleY = Small;
            el.Visibility = Visibility.Visible;
        }
        Motion.Fade(el, show ? 1 : 0, show ? 200 : 110, delayMs, done: () => { if (!show) el.Visibility = Visibility.Collapsed; });
        if (Motion.Reduced) return;
        foreach (var axis in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
            Motion.To(st, axis, show ? 1 : Small, delayMs: delayMs);
    }

    private const double Small = 0.92;

    // ============================================================ Souris
    private bool _pressed;

    /// <summary>Appui : l'île fermée s'enfonce un peu, tout de suite.</summary>
    private void Pill_Down(object sender, MouseButtonEventArgs e)
    {
        _pressed = true;
        if (_state == State.Compact) Press(0.96);
    }

    private void Pill_Leave(object sender, MouseEventArgs e)
    {
        _pressed = false; // glisser en dehors annule le clic
        Press(1);
    }

    private void Press(double scale)
    {
        Motion.To(IslandScale, ScaleTransform.ScaleXProperty, scale, Motion.Fast);
        Motion.To(IslandScale, ScaleTransform.ScaleYProperty, scale, Motion.Fast);
    }

    private void Pill_Click(object sender, MouseButtonEventArgs e)
    {
        if (!_pressed) return;
        _pressed = false;
        Press(1);
        // clic : le lecteur s'ouvre (même sans lecture) et reste ouvert jusqu'à un clic ailleurs
        SetState(_state == State.Compact ? State.Media : State.Compact);
    }

    /// <summary>Clic ailleurs sur l'écran (hook souris) : l'île se referme.</summary>
    public void OnOutsideClick(int x, int y)
    {
        if (_state != State.Media || !IsVisible) return;
        if (IsInsidePill(x, y) || _dialogOpen) return; // choix d'un dossier ouvert
        SetState(State.Compact);
    }

    private bool IsInsidePill(int x, int y)
    {
        try
        {
            var tl = Pill.PointToScreen(new Point(0, 0));
            var br = Pill.PointToScreen(new Point(Pill.ActualWidth, Pill.ActualHeight));
            return x >= tl.X && x <= br.X && y >= tl.Y && y <= br.Y;
        }
        catch
        {
            return false;
        }
    }

    // ============================================================ Horloge
    private void UpdateClock()
    {
        var now = DateTime.Now;
        CompactTime.Text = now.ToString("HH:mm");
        // prochain réveil juste après le changement de minute
        _clock.Interval = TimeSpan.FromMilliseconds(60_050 - (now.Second * 1000 + now.Millisecond));
    }

    // ============================================================ Lecture en cours
    private async Task RefreshMediaAsync()
    {
        if (_busy || !_running) return;
        _busy = true;
        try
        {
            var m = await MediaService.GetAsync();
            bool hadMedia = _media != null;
            _media = m;
            ShowMedia(m);

            // Compacte : plus large quand il y a une lecture (pochette + égaliseur)
            if (_state == State.Compact && hadMedia != (m != null))
            {
                Motion.To(Pill, WidthProperty, TargetSize(State.Compact).w);
            }
            SetPollRate();
        }
        catch
        {
            // lecteur indisponible : on réessaiera
        }
        finally
        {
            _busy = false;
        }
    }

    private void OnMediaChanged() => _ = RefreshMediaAsync();

    /// <summary>
    /// Ouverte : deux fois par seconde (temps écoulé). Fermée : Windows prévient des changements, on ne vérifie
    /// que de loin en loin, un peu plus souvent tant qu'une pochette se fait attendre.
    /// </summary>
    private void SetPollRate()
    {
        var rate = _state == State.Media ? TimeSpan.FromMilliseconds(500) : MediaService.SafetyRate;
        if (_poll.Interval != rate) _poll.Interval = rate;
    }

    private void ShowMedia(MediaInfo? m)
    {
        bool has = m != null;
        MiniCover.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        EqBars.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        SetEq(has && m!.Playing);
        MediaContent.Visibility = CoverHost.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        NoMedia.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        if (m == null)
        {
            CoverBrush.ImageSource = MiniCoverBrush.ImageSource = null;
            ApplyCoverColors(null); // la couleur de l'ancienne pochette s'en va aussi
            return;
        }

        // Miniature de la vidéo / pochette ; sinon le logo de l'appli (navigateur…) au centre d'une tuile
        var app = MediaPlayerCard.FindApp(m.SourceApp);
        var image = m.Cover ?? app?.Icon;
        if (!ReferenceEquals(CoverBrush.ImageSource, image))
        {
            bool logo = m.Cover == null;
            foreach (var b in new[] { CoverBrush, MiniCoverBrush })
            {
                b.ImageSource = image;
                b.Stretch = logo ? Stretch.Uniform : Stretch.UniformToFill;
                b.Viewport = logo ? new Rect(0.2, 0.2, 0.6, 0.6) : new Rect(0, 0, 1, 1);
            }
            var c = m.CoverColor ?? Theme.Accent(); // couleur de la miniature (sinon le rouge de newback)
            ApplyCoverColors(c);
            Motion.Fade(CoverBox, 1, 260, from: 0);
            Motion.Fade(MiniCover, 1, 260, from: 0);
        }

        TitleText.Text = string.IsNullOrWhiteSpace(m.Title) ? "Lecture en cours" : m.Title;
        ArtistText.Text = m.Artist;
        AppName.Text = app?.Name ?? MediaPlayerCard.FallbackAppName(m.SourceApp);
        SessionNav.Visibility = m.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        SessionCounter.Text = $"{m.Index + 1}/{m.Count}";

        string glyph = m.Playing ? "" : "";
        PlayButton.Content = glyph;
        // Aléatoire / répéter : par Windows si le lecteur le permet, sinon raccourcis de Spotify ; sinon grisés
        bool spotify = MediaService.IsSpotify(m.SourceApp);
        bool canShuffle = m.Shuffle != null || spotify, canRepeat = m.Repeat != null || spotify;
        ShuffleButton.IsEnabled = canShuffle;
        RepeatButton.IsEnabled = canRepeat;
        ShuffleButton.Opacity = !canShuffle ? 0.25 : m.Shuffle == true ? 1 : 0.65;
        RepeatButton.Opacity = !canRepeat ? 0.25 : m.Repeat is > 0 ? 1 : 0.65;
        ShuffleButton.ToolTip = canShuffle ? "Aléatoire" : "Ce lecteur ne permet pas de changer l'aléatoire";
        RepeatButton.ToolTip = canRepeat ? "Répéter" : "Ce lecteur ne permet pas de changer la répétition";
        RepeatButton.Content = m.Repeat == 1 ? "" : "";

        bool timeline = m.Duration > TimeSpan.Zero;
        double v = timeline ? m.Position.TotalSeconds / m.Duration.TotalSeconds : 0;
        TimelinePanel.Visibility = timeline ? Visibility.Visible : Visibility.Hidden;
        Wave.IsPlaying = m.Playing;
        if (timeline && !_seeking)
        {
            ShowTime(m.Position, m.Duration);
            Wave.DurationSeconds = m.Duration.TotalSeconds;
            Wave.Value = v;
            Wave.IsHitTestVisible = m.CanSeek;
        }
    }

    private void ShowTime(TimeSpan at, TimeSpan total)
    {
        static string Text(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
        ElapsedText.Text = Text(at);
        TotalText.Text = Text(total);
    }

    // ---- Couleurs tirées de la miniature ----
    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    /// <summary>
    /// Couleurs de la miniature : vague et bouton lecture dans la couleur vive, pastille d'appli translucide,
    /// lueur douce dans le verre, derrière la pochette.
    /// </summary>
    private void ApplyCoverColors(Color? cover)
    {
        if (cover is not { } c)
        {
            if (Glow.Fill == null) return;
            foreach (var key in new[] { "IslandAccent", "IslandBadgeBg", "IslandBadgeFg", "IslandPlayBg", "IslandPlayFg" }) Resources[key] = _neutral[key];
            Glow.Fill = null;
            BuildDots();
            return;
        }
        var vivid = Lighten(c);
        Resources["IslandAccent"] = new SolidColorBrush(vivid);
        Resources["IslandBadgeBg"] = new SolidColorBrush(Color.FromArgb(0x38, vivid.R, vivid.G, vivid.B));
        Resources["IslandBadgeFg"] = new SolidColorBrush(Mix(vivid, Colors.White, 0.35));
        Resources["IslandPlayBg"] = new SolidColorBrush(vivid);
        Resources["IslandPlayFg"] = new SolidColorBrush(Mix(c, Colors.Black, 0.75));
        // Teinte de la couleur de la miniature : identique sur toute la largeur, pour que les deux coins soient pareils ;
        // elle s'éteint vers le bord de l'écran
        var glow = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        glow.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, vivid.R, vivid.G, vivid.B), 0));
        glow.GradientStops.Add(new GradientStop(Color.FromArgb(0x1E, vivid.R, vivid.G, vivid.B), 0.5));
        glow.GradientStops.Add(new GradientStop(Color.FromArgb(0x3C, vivid.R, vivid.G, vivid.B), 1));
        glow.Freeze();
        Glow.Fill = glow;

        BuildDots(); // le point actif prend la nouvelle couleur
    }

    /// <summary>Couleur de pochette éclaircie si elle est trop sombre (lisible sur l'île noire).</summary>
    private static Color Lighten(Color c)
    {
        double lum = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;
        if (lum >= 0.45) return c;
        double k = (0.45 - lum) / (1 - lum);
        return Color.FromRgb((byte)(c.R + (255 - c.R) * k), (byte)(c.G + (255 - c.G) * k), (byte)(c.B + (255 - c.B) * k));
    }

    private bool _eqOn;
    private readonly System.Collections.Generic.List<AnimationClock> _eqClocks = new();

    /// <summary>Petit égaliseur : tourne seulement pendant la lecture, île fermée ; en pause, les barres redescendent.</summary>
    private void SetEq(bool playing)
    {
        bool on = playing && _state == State.Compact && !_hiddenForFullscreen && !Motion.Reduced;
        if (on == _eqOn) return;
        _eqOn = on;
        double[][] seq = { new[] { 0.35, 1, 0.5 }, new[] { 0.9, 0.4, 1 }, new[] { 0.55, 0.95, 0.35 }, new[] { 0.8, 0.45, 0.9 } };
        var bars = new[] { Eq0, Eq1, Eq2, Eq3 };
        var old = _eqClocks.ToArray();
        _eqClocks.Clear();
        for (int i = 0; i < bars.Length; i++)
        {
            var bar = (ScaleTransform)bars[i].RenderTransform;
            if (!on) { Motion.To(bar, ScaleTransform.ScaleYProperty, 0.3); continue; }

            // la boucle finit exactement là où elle commence : aucun saut quand elle repart
            var a = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(960 + i * 90), RepeatBehavior = RepeatBehavior.Forever };
            Timeline.SetDesiredFrameRate(a, 15); // assez pour quatre petites barres
            for (int k = 0; k <= 3; k++)
                a.KeyFrames.Add(new EasingDoubleKeyFrame(seq[i][k % 3], KeyTime.FromPercent(k / 3.0)) { EasingFunction = EqEase });
            Motion.To(bar, ScaleTransform.ScaleYProperty, seq[i][0], Motion.Fast, done: () =>
            {
                if (!_eqOn) return;
                var clock = a.CreateClock();
                _eqClocks.Add(clock);
                bar.ApplyAnimationClock(ScaleTransform.ScaleYProperty, clock);
            });
        }
        // une boucle sans fin remplacée continue de tourner cachée : il faut l'arrêter elle-même
        foreach (var clock in old) clock.Controller?.Stop();
    }

    private static readonly SineEase EqEase = new() { EasingMode = EasingMode.EaseInOut };

    private async void Play_Click(object sender, RoutedEventArgs e) { await MediaService.PlayPauseAsync(); await AfterCommand(); }
    private async void Prev_Click(object sender, RoutedEventArgs e) { await MediaService.PreviousAsync(); await AfterCommand(); }
    private async void Next_Click(object sender, RoutedEventArgs e) { await MediaService.NextAsync(); await AfterCommand(); }
    private async void Shuffle_Click(object sender, RoutedEventArgs e) { await MediaService.ToggleShuffleAsync(); await AfterCommand(); }
    private async void Repeat_Click(object sender, RoutedEventArgs e) { await MediaService.CycleRepeatAsync(); await AfterCommand(); }

    private async Task AfterCommand()
    {
        MediaService.Invalidate();
        await Task.Delay(220);
        await RefreshMediaAsync();
    }

    // ============================================================ Changer de lecteur
    private async void PrevSession_Click(object sender, RoutedEventArgs e) => await SlideToSessionAsync(-1);
    private async void NextSession_Click(object sender, RoutedEventArgs e) => await SlideToSessionAsync(+1);

    private bool _switching;

    /// <summary>
    /// Changement de lecteur avec un glissement : le lecteur actuel part sur le côté en s'effaçant,
    /// le suivant arrive de l'autre côté (› = vers la gauche, ‹ = vers la droite).
    /// </summary>
    private async Task SlideToSessionAsync(int dir)
    {
        if (_switching) return;
        _switching = true;
        try
        {
            const double dist = 36;
            if (!Motion.Reduced) Motion.To(MediaShift, TranslateTransform.XProperty, -dir * dist, Motion.Fast);
            Motion.Fade(MediaInner, 0, 130);

            var sw = MediaService.SwitchAsync(dir);
            await Task.WhenAll(sw, Task.Delay(140));
            MediaService.Invalidate();
            for (int i = 0; i < 15 && _busy; i++) await Task.Delay(20); // attend une mise à jour en cours
            await RefreshMediaAsync(); // nouveau lecteur affiché pendant qu'il est invisible

            Motion.To(MediaShift, TranslateTransform.XProperty, 0, from: dir * dist);
            Motion.Fade(MediaInner, 1, 200);
        }
        finally
        {
            _switching = false;
        }
    }

    // ============================================================ Pages (barre de points)
    private int _page;

    private readonly System.Collections.Generic.List<Border> _dots = new();
    private static readonly Color DotOff = Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF);

    /// <summary>Points en bas (créés une fois) : celui de la page affichée s'allonge et prend la couleur d'accent.</summary>
    private void BuildDots()
    {
        if (_dots.Count == 0)
        {
            for (int i = 0; i < PageCount; i++)
            {
                var dot = new Border
                {
                    Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0),
                    Background = new SolidColorBrush(DotOff), RenderTransformOrigin = new Point(0.5, 0.5),
                    RenderTransform = new ScaleTransform(1, 1),
                };
                int target = i;
                // grande zone de clic autour du petit point ; il grossit un peu au survol
                var hit = new Border
                {
                    Background = Brushes.Transparent, Padding = new Thickness(3, 6, 3, 6), Child = dot, Cursor = Cursors.Hand,
                    ToolTip = i == 0 ? "Lecteur" : "Fonds d'écran",
                };
                hit.MouseLeftButtonUp += (_, e) => { GoToPage(target); e.Handled = true; };
                hit.MouseEnter += (_, _) => ScaleDot(dot, 1.35);
                hit.MouseLeave += (_, _) => ScaleDot(dot, 1);
                _dots.Add(dot);
                PageDots.Children.Add(hit);
            }
        }

        var accent = Resources["IslandAccent"] is SolidColorBrush a ? a.Color : Color.FromRgb(0xE5, 0x2B, 0x3A);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        for (int i = 0; i < _dots.Count; i++)
        {
            bool on = i == _page;
            var dot = _dots[i];
            Motion.To(dot, WidthProperty, on ? 18 : 6);
            if (dot.Background is SolidColorBrush b)
            {
                if (b.IsFrozen) dot.Background = b = b.Clone();
                b.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(on ? accent : DotOff, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
            }
        }
    }

    private static void ScaleDot(Border dot, double to)
    {
        if (dot.RenderTransform is not ScaleTransform st) return;
        Motion.To(st, ScaleTransform.ScaleYProperty, to, Motion.Fast);
    }

    private void Pages_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (WallScroll.IsMouseOver && _page == 1) return; // la molette fait défiler les vignettes
        GoToPage(Math.Clamp(_page + (e.Delta < 0 ? 1 : -1), 0, PageCount - 1));
        e.Handled = true;
    }

    private FrameworkElement PageElement(int p) => p == 0 ? MediaPage : WallPage;

    /// <summary>Changement de page : glissement sur le côté (vers la gauche pour la suivante) et fondu.</summary>
    private void GoToPage(int p)
    {
        if (p == _page) return;
        int dir = p > _page ? 1 : -1;
        var oldEl = PageElement(_page);
        var newEl = PageElement(p);
        _page = p;
        BuildDots();

        const double dist = 40;
        bool hidden = newEl.Visibility != Visibility.Visible; // sinon elle était en train de partir : elle revient de là où elle est
        newEl.Visibility = Visibility.Visible;
        Motion.Fade(oldEl, 0, 120, done: () => oldEl.Visibility = Visibility.Collapsed);
        Motion.Fade(newEl, 1, 200, from: hidden ? 0 : null);
        if (!Motion.Reduced) Motion.To(ShiftOf(oldEl), TranslateTransform.XProperty, -dir * dist);
        Motion.To(ShiftOf(newEl), TranslateTransform.XProperty, 0, from: hidden ? dir * dist : null);

        if (p == 1) LoadWallpapers();
    }

    private TranslateTransform ShiftOf(FrameworkElement el) => el == MediaPage ? MediaPageShift : WallShift;



    // ============================================================ Fonds d'écran
    private bool _dialogOpen;
    private string _wallLoadedFolder = "";
    private static readonly string[] ImageExts = { ".jpg", ".jpeg", ".png", ".bmp", ".webp", ".jfif", ".gif" };

    /// <summary>Dossier des fonds d'écran (réglage ; par défaut « wallpaper » sur le Bureau).</summary>
    private static string WallFolder =>
        string.IsNullOrWhiteSpace(App.Settings.WallpaperFolder)
            ? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "wallpaper")
            : App.Settings.WallpaperFolder;

    /// <summary>Vignettes des images du dossier (chargées en arrière-plan, en petite taille).</summary>
    private async void LoadWallpapers(bool force = false)
    {
        var folder = WallFolder;
        WallFolderName.Text = System.IO.Path.GetFileName(folder.TrimEnd('\\', '/'));
        WallFolderButton.ToolTip = folder + "\nClic : changer de dossier";
        if (!force && folder == _wallLoadedFolder && WallStrip.Children.Count > 0) { MarkCurrentWallpaper(); return; }
        _wallLoadedFolder = folder;
        WallStrip.Children.Clear();

        string[] files = await Task.Run(() =>
        {
            try
            {
                return System.IO.Directory.Exists(folder)
                    ? System.IO.Directory.EnumerateFiles(folder)
                        .Where(f => ImageExts.Contains(System.IO.Path.GetExtension(f).ToLowerInvariant()))
                        .OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase).ToArray()
                    : Array.Empty<string>();
            }
            catch
            {
                return Array.Empty<string>();
            }
        });

        WallCount.Text = files.Length > 0 ? $"{files.Length}" : "";
        WallEmpty.Visibility = files.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        WallEmpty.Text = System.IO.Directory.Exists(folder)
            ? "Aucune image dans ce dossier."
            : "Dossier introuvable :\n" + folder;
        foreach (var f in files) WallStrip.Children.Add(MakeThumb(f));
        MarkCurrentWallpaper();

        // images décodées une par une, en petite taille, sans bloquer l'interface
        foreach (Border thumb in WallStrip.Children.OfType<Border>().ToList())
        {
            if (thumb.Tag is not string path || folder != _wallLoadedFolder) break;
            var img = await Task.Run(() => LoadThumb(path));
            if (img != null && thumb.Child is Border inner) inner.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill };
        }
    }

    private static ImageSource? LoadThumb(string path)
    {
        try
        {
            var bi = new System.Windows.Media.Imaging.BitmapImage();
            bi.BeginInit();
            bi.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bi.CreateOptions = System.Windows.Media.Imaging.BitmapCreateOptions.IgnoreColorProfile;
            bi.UriSource = new Uri(path);
            bi.DecodePixelWidth = 200; // vignette : légère
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Vignette : image arrondie, liseré de couleur si c'est le fond actuel, petit zoom au survol.</summary>
    private Border MakeThumb(string path)
    {
        var inner = new Border { CornerRadius = new CornerRadius(10), Background = (Brush)FindResource("IslandCard") };
        var frame = new Border
        {
            Width = 124, Height = 72, Margin = new Thickness(0, 0, 8, 0), CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(2), Padding = new Thickness(2), BorderBrush = Brushes.Transparent,
            Child = inner, Tag = path, Cursor = Cursors.Hand, ToolTip = System.IO.Path.GetFileNameWithoutExtension(path),
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1),
        };
        frame.MouseEnter += (_, _) => ZoomThumb(frame, 1.05);
        frame.MouseLeave += (_, _) => ZoomThumb(frame, 1);
        frame.MouseLeftButtonUp += async (_, e) =>
        {
            e.Handled = true;
            Pulse(frame);
            await SetWallpaperAsync(path);
        };
        return frame;
    }

    /// <summary>Petit « clic » : la vignette se creuse puis reprend sa taille.</summary>
    private static void Pulse(Border b)
    {
        if (b.RenderTransform is not ScaleTransform st) return;
        foreach (var axis in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
            Motion.To(st, axis, 0.94, 0.12, done: () => Motion.To(st, axis, b.IsMouseOver ? 1.05 : 1, Motion.Fast));
    }

    private static void ZoomThumb(Border b, double to)
    {
        if (b.RenderTransform is not ScaleTransform st) return;
        Motion.To(st, ScaleTransform.ScaleXProperty, to, Motion.Fast);
        Motion.To(st, ScaleTransform.ScaleYProperty, to, Motion.Fast);
    }

    /// <summary>
    /// Entoure la vignette du fond d'écran actuel. On retient nous-mêmes l'image choisie : après un changement,
    /// Windows renvoie souvent le chemin d'une copie (« TranscodedWallpaper ») et non celui de l'image d'origine.
    /// </summary>
    private void MarkCurrentWallpaper()
    {
        var current = string.IsNullOrEmpty(App.Settings.CurrentWallpaper) ? WinApi.WallpaperPath() : App.Settings.CurrentWallpaper;
        foreach (var b in WallStrip.Children.OfType<Border>())
        {
            bool on = b.Tag is string p && string.Equals(p, current, StringComparison.OrdinalIgnoreCase);
            if (on) b.SetResourceReference(Border.BorderBrushProperty, "IslandAccent");
            else b.BorderBrush = Brushes.Transparent;
        }
    }

    private bool _changingWall;

    private async Task SetWallpaperAsync(string path)
    {
        if (_changingWall) return; // un changement à la fois
        _changingWall = true;
        try
        {
            App.Settings.CurrentWallpaper = path;
            App.Settings.Save();
            MarkCurrentWallpaper(); // le contour passe tout de suite sur la vignette choisie
            await Task.Run(() => WinApi.SetWallpaper(path)); // changement direct, sans animation
        }
        finally
        {
            _changingWall = false;
        }
    }

    // ---- défilement doux : la molette fixe une cible, la rangée glisse jusqu'à elle ----
    private double _scrollTarget;
    private bool _scrolling;
    private TimeSpan _scrollFrame;

    private void WallScroll_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (!_scrolling) _scrollTarget = WallScroll.HorizontalOffset;
        _scrollTarget = Math.Clamp(_scrollTarget - e.Delta * 0.9, 0, WallScroll.ScrollableWidth);
        if (_scrolling) return;
        _scrolling = true;
        _scrollFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += SmoothScroll;
    }

    private void SmoothScroll(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e!).RenderingTime;
        if (now == _scrollFrame) return;
        double dt = _scrollFrame == TimeSpan.Zero ? 1 / 60.0 : Math.Min(0.1, (now - _scrollFrame).TotalSeconds);
        _scrollFrame = now;
        double cur = WallScroll.HorizontalOffset, diff = _scrollTarget - cur;
        if (Math.Abs(diff) < 0.5 || !WallScroll.IsVisible)
        {
            WallScroll.ScrollToHorizontalOffset(_scrollTarget);
            CompositionTarget.Rendering -= SmoothScroll;
            _scrolling = false;
            return;
        }
        // selon le temps écoulé et non par image : même vitesse à 60, 120 ou 144 Hz
        WallScroll.ScrollToHorizontalOffset(cur + diff * (1 - Math.Exp(-dt * 12)));
    }

    private void WallFolder_Click(object sender, RoutedEventArgs e)
    {
        _dialogOpen = true;
        try
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Dossier des fonds d'écran", InitialDirectory = WallFolder };
            if (dlg.ShowDialog(this) != true) return;
            App.Settings.WallpaperFolder = dlg.FolderName;
            App.Settings.Save();
            LoadWallpapers(force: true);
        }
        finally
        {
            Dispatcher.BeginInvoke(() => _dialogOpen = false, DispatcherPriority.Background);
        }
    }
}
