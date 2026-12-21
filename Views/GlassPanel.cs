using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace LightStart;

/// <summary>
/// Base commune du menu Démarrer et du centre de contrôle : effet verre, animations,
/// et toute la logique d'ouverture / fermeture (une seule fois, au même endroit).
///
/// Règles :
///  • Touche / clic de déclenchement  → ouvre si fermé, ferme si ouvert.
///  • Pendant le fondu de fermeture    → un nouvel appui rouvre aussitôt (sauf si c'est ce même clic qui a fermé).
///  • Clic à l'extérieur, perte de focus, Échap → ferme.
///  • Un seul panneau newback à la fois ; l'autre est caché AVANT la capture de l'effet verre.
///  • Une fermeture ne peut jamais rester « coincée » (minuterie de sécurité).
/// </summary>
public class GlassPanel : Window
{


    private readonly DispatcherTimer _closeGuard = new() { Interval = TimeSpan.FromMilliseconds(450) };

    private UIElement? _glassLayer;
    private Image? _glassImage;
    private Border? _tint, _sheen, _edge;
    private FrameworkElement? _content;
    private TranslateTransform? _contentShift;

    private long _lastShow, _lastClosedByClick;
    private bool _opening, _closing, _hiding;
    private int _closeId;

    protected IntPtr Hwnd { get; private set; }
    protected static App CurrentApp => (App)Application.Current;

    public bool IsClosing => _closing;
    public bool IsOpenOrOpening => (IsVisible && !_closing) || _opening;

    public GlassPanel()
    {
        SourceInitialized += (_, _) => Hwnd = new WindowInteropHelper(this).Handle;
        Deactivated += (_, _) => OnFocusLost();
        _closeGuard.Tick += (_, _) =>
        {
            _closeGuard.Stop();
            if (_closing) HideNow(); // l'animation n'a pas signalé sa fin : on ferme quand même
        };
    }


    private static long Now => Environment.TickCount64;

    /// <summary>À appeler dans le constructeur de la fenêtre, après InitializeComponent.</summary>
    protected void InitGlass(UIElement glassLayer, Image glassImage, Border tint, Border sheen, Border edge,
        FrameworkElement content, TranslateTransform contentShift)
    {
        _glassLayer = glassLayer;
        _glassImage = glassImage;
        _tint = tint;
        _sheen = sheen;
        _edge = edge;
        _content = content;
        _contentShift = contentShift;
        glassImage.Effect = null; // flou déjà dans l'image (voir Glass.Capture) : rien à recalculer à l'affichage
    }

    /// <summary>Réglages DWM (coins, thème, pas d'animation Windows) ; à appeler depuis ApplyTheme.</summary>
    protected void ApplyGlassTheme()
    {
        Glass.PrepareWindow(Hwnd, Theme.StyleIsLight);
        if (_edge != null) _edge.CornerRadius = new CornerRadius(Environment.OSVersion.Version.Build >= 22000 ? 8 : 0);
        if (IsVisible) UpdateTint(); // thème changé panneau ouvert
    }

    /// <summary>Teinte du verre selon le thème et la clarté de ce qu'il y a derrière.</summary>
    internal void UpdateTint()
    {
        if (_tint == null) return;
        if (_glassLayer?.Visibility == Visibility.Visible && _glassImage?.Source is BitmapSource behind &&
            Application.Current.Resources["Bg"] is SolidColorBrush bg)
            _tint.Background = new SolidColorBrush(Glass.ReadableTint(bg.Color, Glass.Brightness(behind), Theme.StyleIsLight));
        else
            _tint.SetResourceReference(Border.BackgroundProperty, "SolidBg");
    }

    // ------------------------------------------------------------------ À personnaliser
    /// <summary>Écran où ouvrir le panneau : celui de la barre utilisée.</summary>
    private protected virtual ScreenInfo TargetScreen =>
        CurrentApp.ActiveBar is { } bar ? Screens.Of(new WindowInteropHelper(bar).Handle) : Screens.Primary;
    private ScreenInfo? _screen;
    /// <summary>La barre des tâches est-elle en haut de cet écran ?</summary>
    protected bool BarOnTop => (_screen ??= Screens.Primary) is var s && s.Work.Top > s.Bounds.Top;
    /// <summary>Zone libre de cet écran (sans la barre des tâches), en unités WPF.</summary>
    protected Rect FreeArea => (_screen ??= Screens.Primary).WorkDip;

    /// <summary>Avant l'affichage, pour ce qui doit être chargé (court délai max, la fenêtre est encore cachée).</summary>
    protected virtual Task OnPreparingAsync() => Task.CompletedTask;
    /// <summary>Avant l'affichage : position, contenu (la fenêtre est encore cachée).</summary>
    protected virtual void OnPreparing() { }
    /// <summary>Juste après l'affichage (focus, mises à jour asynchrones…).</summary>
    protected virtual void OnShown() { }
    /// <summary>Au début de la fermeture.</summary>
    protected virtual void OnClosing() { }
    /// <summary>Une fois caché (remise à zéro, préparation de la prochaine ouverture).</summary>
    protected virtual void OnHidden() { }
    /// <summary>
    /// Recalcule taille et position une fois la fenêtre réellement mise en page
    /// (avant ça, la mesure peut être fausse — surtout à la toute première ouverture).
    /// </summary>
    protected virtual void OnRelayout() { }
    /// <summary>Fond capturé en plus au-dessus / en dessous (DIP), pour un panneau qui peut s'agrandir une fois ouvert.</summary>
    protected virtual (double Top, double Bottom) GlassExtra => (0, 0);

    private void Relayout(bool stillHidden = true)
    {
        if (!IsVisible || _closing) return;
        var before = new Rect(Left, Top, Width, Height);
        UpdateLayout();
        OnRelayout();
        SyncNativeBounds();
        // La fenêtre a bougé alors qu'elle est encore invisible : on refait la capture du fond (effet verre aligné)
        if (stillHidden && before != new Rect(Left, Top, Width, Height) &&
            _glassImage != null && _glassLayer?.Visibility == Visibility.Visible)
            Glass.Capture(this, _glassImage, GlassExtra.Top, GlassExtra.Bottom, App.Settings.BlurRadius);
    }

    // ------------------------------------------------------------------ Déclencheurs
    /// <summary>Touche Windows, bouton Démarrer, Win + A, icône réseau, icône de notification…</summary>
    public void Toggle()
    {
        if (_opening) return;
        long now = Now;
        if (_closing)
        {
            if (now - _lastClosedByClick < 350) return; // c'est ce même clic qui vient de fermer
            Reopen();
            return;
        }
        if (IsVisible)
        {
            if (now - _lastShow > 200) HideMenu();      // ignore un déclenchement en double (clavier + souris)
            return;
        }
        if (now - _lastClosedByClick < 350) return;     // ce clic nous a déjà fermés
        RequestShow(waitForScreen: false);
    }

    public void Open()
    {
        if (_closing) Reopen();
        else if (!IsOpenOrOpening) RequestShow(waitForScreen: false);
    }

    /// <summary>
    /// Le menu équivalent de Windows s'est ouvert malgré tout (il a déjà été refermé).
    /// Renvoie false si le nôtre ne doit pas s'ouvrir : l'utilisateur venait justement de le fermer par ce clic.
    /// </summary>
    public bool ShowFromNative()
    {
        if (_closing || Now - _lastClosedByClick < 900) return false;
        if (IsVisible)
        {
            Activate();
            Native.ForceForeground(Hwnd);
            return true;
        }
        RequestShow(waitForScreen: false);
        return true;
    }

    /// <summary>Clic n'importe où sur l'écran (hook souris) : ferme si c'est hors de newback.</summary>
    public void OnOutsideClick(int x, int y)
    {
        if (!IsVisible || _closing || _opening || Now - _lastShow < 120) return;
        if (Native.IsOwnWindowAt(x, y)) return; // dans un de nos menus, info-bulles…
        _lastClosedByClick = Now;
        HideMenu();
    }

    private void OnFocusLost()
    {
        if (!IsVisible || _closing || _hiding || _opening) return;
        if (Now - _lastShow < 300)
        {
            // Windows vole parfois le focus juste après l'ouverture : on le reprend.
            Dispatcher.InvokeAsync(() =>
            {
                if (IsVisible && !_closing && !IsActive) { Activate(); Native.ForceForeground(Hwnd); }
            }, DispatcherPriority.Input);
            return;
        }
        _lastClosedByClick = Now;
        HideMenu();
    }

    // ------------------------------------------------------------------ Ouverture
    private async void RequestShow(bool waitForScreen)
    {
        if (_opening || (IsVisible && !_closing)) return;
        _opening = true;
        try
        {
            // Un seul panneau à la fois : l'autre disparaît avant la capture de l'effet verre
            if (CurrentApp.HideOtherPanels(this)) waitForScreen = true;
            if (waitForScreen) await Task.Delay(90);
            if (IsVisible) return;

            await OnPreparingAsync();
            if (IsVisible) return;

            _lastShow = Now;
            _screen = TargetScreen;
            Screens.MoveTo(Hwnd, _screen);
            OnPreparing();
            ShowWithAnimation();
        }
        finally
        {
            _opening = false;
        }
        OnShown();
        EnsureActive();
    }

    /// <summary>Rappelé pendant qu'il se fermait : le panneau fait demi-tour là où il en est, sans disparaître.</summary>
    private void Reopen()
    {
        _closeId++;
        _closeGuard.Stop();
        _closing = false;
        _lastShow = Now;
        Activate();
        Native.ForceForeground(Hwnd);
        StartOpenAnimation(_glassLayer?.Visibility == Visibility.Visible);
        OnShown();
        EnsureActive();
    }

    /// <summary>Le panneau glisse depuis le côté de la barre, et repart par le même chemin.</summary>
    private double Slide => BarOnTop ? -14 : 14;

    private void ShowWithAnimation()
    {
        if (_glassImage == null || _tint == null || _sheen == null || _edge == null || _content == null ||
            _contentShift == null || _glassLayer == null)
        {
            Show();
            Activate();
            return;
        }

        bool glass = App.Settings.Transparency != "Aucune" && Glass.Capture(this, _glassImage, GlassExtra.Top, GlassExtra.Bottom, App.Settings.BlurRadius);
        _glassLayer.Visibility = glass ? Visibility.Visible : Visibility.Collapsed;
        UpdateTint();

        // État de départ : identique à l'écran derrière (flou 0, teinte 0) → apparition sans « saut »
        foreach (var el in new UIElement[] { _content, _tint, _sheen, _edge })
        {
            el.BeginAnimation(OpacityProperty, null);
            el.Opacity = glass || el == _content ? 0 : 1;
        }
        _contentShift.BeginAnimation(TranslateTransform.YProperty, null);
        _contentShift.Y = Motion.Reduced ? 0 : Slide;
        _glassImage.BeginAnimation(OpacityProperty, null);
        _glassImage.Opacity = glass ? 0 : 1;

        // La fenêtre reste invisible (« masquée » par DWM) jusqu'à ce que sa première image soit prête :
        // sinon Windows montre brièvement l'ancienne image, ou le fondu démarre puis saute → impression de double animation.
        Cloak(true);
        Show();
        SyncNativeBounds();
        Relayout();
        Activate();
        Native.ForceForeground(Hwnd);
        int id = ++_showId;
        int frames = 0;
        EventHandler? onFrame = null;
        onFrame = (_, _) =>
        {
            if (++frames < 2) return; // une image complète a été dessinée
            CompositionTarget.Rendering -= onFrame;
            if (id != _showId || !IsVisible || _closing) { Cloak(false); return; }
            Relayout(); // dernière vérification de la taille, encore invisible
            Cloak(false);
            StartOpenAnimation(glass);
        };
        CompositionTarget.Rendering += onFrame;
    }

    private int _showId;

    /// <summary>
    /// Force la vraie fenêtre Windows à la taille/position WPF. Sans ça, une fenêtre jamais affichée
    /// peut garder sa hauteur d'origine : une bande noire apparaît sous le panneau.
    /// </summary>
    protected void SyncNativeBounds()
    {
        if (Hwnd == IntPtr.Zero) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        int x = (int)Math.Round(Left * dpi.DpiScaleX), y = (int)Math.Round(Top * dpi.DpiScaleY);
        int w = (int)Math.Round(Width * dpi.DpiScaleX), h = (int)Math.Round(Height * dpi.DpiScaleY);
        WinApi.SetWindowPos(Hwnd, IntPtr.Zero, x, y, w, h, 0x0004 /* NOZORDER */ | 0x0010 /* NOACTIVATE */);
    }

    private void Cloak(bool on)
    {
        if (Hwnd == IntPtr.Zero) return;
        int v = on ? 1 : 0;
        Native.DwmSetWindowAttribute(Hwnd, 13 /* DWMWA_CLOAK */, ref v, sizeof(int));
    }

    private void StartOpenAnimation(bool glass)
    {
        if (_content == null || _contentShift == null || _tint == null || _sheen == null || _edge == null) return;
        // Un seul mouvement : l'écran se floute pendant que le contenu monte en fondu
        if (glass)
        {
            // l'écran flouté apparaît en fondu par-dessus l'écran net (même effet qu'un flou qui monte)
            if (_glassImage != null) Motion.Fade(_glassImage, 1, 260);
            foreach (var el in new UIElement[] { _tint, _sheen, _edge }) Motion.Fade(el, 1, 220);
        }
        Motion.Fade(_content, 1, 200);
        Motion.To(_contentShift, TranslateTransform.YProperty, 0);
    }

    /// <summary>Si Windows a refusé le premier plan, on réessaie quelques fois.</summary>
    private async void EnsureActive()
    {
        for (int i = 0; i < 4; i++)
        {
            await Task.Delay(60);
            if (!IsVisible || _closing || IsActive) return;
            Activate();
            Native.ForceForeground(Hwnd);
        }
    }

    // ------------------------------------------------------------------ Fermeture
    public void HideMenu()
    {
        if (_hiding || _closing || !IsVisible) return;
        GlassMenu.CloseOpen(); // un menu du clic droit ne survit pas à son panneau
        _closing = true;
        _showId++;
        int id = ++_closeId;
        OnClosing();
        _closeGuard.Stop();
        _closeGuard.Start();

        if (_content == null || _contentShift == null || _tint == null || _sheen == null || _edge == null)
        {
            HideNow();
            return;
        }

        void Done()
        {
            if (id == _closeId && _closing) HideNow();
        }

        if (!Motion.Reduced) Motion.To(_contentShift, TranslateTransform.YProperty, Slide);
        if (_glassLayer?.Visibility == Visibility.Visible)
        {
            Motion.Fade(_content, 0, 120);
            if (_glassImage != null) Motion.Fade(_glassImage, 0, 170);
            Motion.Fade(_sheen, 0, 170);
            Motion.Fade(_edge, 0, 170);
            Motion.Fade(_tint, 0, 170, done: Done);
        }
        else
        {
            Motion.Fade(_content, 0, 120, done: Done);
        }
    }

    /// <summary>Cache tout de suite, sans animation (ex. : l'autre panneau s'ouvre).</summary>
    public void HideImmediately()
    {
        if (!IsVisible && !_closing) return;
        GlassMenu.CloseOpen();
        _closeId++;
        if (!_closing) OnClosing();
        HideNow();
    }

    private void HideNow()
    {
        _showId++;
        Cloak(false);
        _closeGuard.Stop();
        _closing = false;
        if (IsVisible)
        {
            _hiding = true;
            try { Hide(); }
            finally { _hiding = false; }
        }
        if (_glassImage != null) _glassImage.Source = null; // libère la capture d'écran
        OnHidden();
        MemoryTrimmer.Schedule(); // rend la mémoire du panneau à Windows quelques secondes plus tard
    }
}
