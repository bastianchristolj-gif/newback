using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace LightStart;

/// <summary>
/// Aperçus des fenêtres d'une appli, au survol de son icône dans la barre (comme Windows) :
/// une carte par fenêtre avec son titre, un bouton fermer et une miniature EN DIRECT (dessinée par Windows/DWM).
/// Clic sur une carte = cette fenêtre au premier plan.
/// </summary>
internal sealed class WindowPreview : Window
{
    // ---- miniatures DWM ----
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE { public int cx, cy; }

    [StructLayout(LayoutKind.Sequential)]
    private struct THUMBPROPS
    {
        public int dwFlags;
        public RECT rcDestination;
        public RECT rcSource;
        public byte opacity;
        public int fVisible;
        public int fSourceClientAreaOnly;
    }

    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref THUMBPROPS props);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out SIZE size);

    private const double ThumbW = 224, ThumbH = 132, MinW = 128;

    /// <summary>
    /// Toutes les cartes ont la même hauteur ; la largeur suit la forme de la fenêtre, une fenêtre verticale donne
    /// donc une carte plus étroite. La miniature entière tient dedans, centrée.
    /// </summary>
    internal static (double W, double H) SlotFor(double aspect) =>
        aspect > 0 && !double.IsInfinity(aspect) ? (Math.Round(Math.Clamp(ThumbH * aspect, MinW, ThumbW)), ThumbH) : (ThumbW, ThumbH);

    private static double AspectOf(IntPtr hwnd)
    {
        if (WinApi.IsIconic(hwnd) || !Native.GetWindowRect(hwnd, out var r)) return 0;
        int w = r.Right - r.Left, h = r.Bottom - r.Top;
        return w > 0 && h > 0 ? (double)w / h : 0;
    }

    private static void ApplySlot(Card c, double w, double h)
    {
        c.W = w;
        c.H = h;
        c.Slot.Width = w;
        c.Slot.Height = h;
        c.Root.Width = w + 18;
    }

    private sealed class Card
    {
        public IntPtr Hwnd;
        public Border Root = null!;
        public Border Slot = null!;  // emplacement de la miniature
        public double W = ThumbW, H = ThumbH; // taille de l'emplacement (suit la forme de la fenêtre)
        public IntPtr Thumb;
        public RECT Dest;       // emplacement final de la miniature (pixels)
        public bool HasDest;
        public int Order;       // ordre d'apparition (cascade)
    }

    // ---- animation d'apparition ----
    private const double StaggerMs = 35, CardMs = 280, ThumbDelayMs = 30;
    private long _animStart;
    private bool _animating;

    private readonly List<Card> _cards = new();
    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 8, 10, 10) };
    private readonly TextBlock _title = new() { FontWeight = FontWeights.SemiBold, FontSize = 14 };
    private readonly TextBlock _sub = new() { FontSize = 11, Margin = new Thickness(8, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _content;
    private readonly Image _glass = new() { Stretch = Stretch.Fill };
    private readonly Border _tint = new();
    private Point _glassAt; // coin de la bande d'écran photographiée (DIP)
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private FrameworkElement? _anchor;
    private long _outsideSince;
    private IntPtr _hwnd;

    public object? Owner2 { get; private set; } // l'élément de la barre pour lequel l'aperçu est affiché

    public WindowPreview()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 12;
        UseLayoutRounding = true;
        SetResourceReference(BackgroundProperty, "MenuBg");
        SetResourceReference(ForegroundProperty, "Fg");

        // en-tête comme l'info-bulle : nom de l'appli + nombre de fenêtres
        _sub.SetResourceReference(TextBlock.ForegroundProperty, "SubFg");
        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 14, 18, 0) };
        header.Children.Add(_title);
        header.Children.Add(_sub);
        var body = new StackPanel();
        body.Children.Add(header);
        body.Children.Add(_row);
        _content = new Border { Child = body, RenderTransform = new TranslateTransform() };

        // verre : une bande de l'écran au-dessus de la barre, photographiée une seule fois à l'ouverture.
        // L'aperçu peut ensuite changer de place et de taille, le verre reste aligné sans rien recalculer.
        RenderOptions.SetBitmapScalingMode(_glass, BitmapScalingMode.LowQuality);
        var behind = new Canvas { ClipToBounds = true, IsHitTestVisible = false };
        behind.Children.Add(_glass);
        var sheen = new Border { IsHitTestVisible = false };
        sheen.SetResourceReference(Border.BackgroundProperty, "BarSheen");
        var edge = new Border { BorderThickness = new Thickness(1), IsHitTestVisible = false, CornerRadius = new CornerRadius(Environment.OSVersion.Version.Build >= 22000 ? 8 : 0) };
        edge.SetResourceReference(Border.BorderBrushProperty, "GlassPanelEdge");
        var layers = new Grid();
        foreach (var layer in new UIElement[] { behind, _tint, sheen, _content, edge }) layers.Children.Add(layer);
        Content = layers;

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            long ex = WinApi.GetWindowLong(_hwnd, WinApi.GWL_EXSTYLE);
            WinApi.SetWindowLong(_hwnd, WinApi.GWL_EXSTYLE, ex | 0x08000000L /* NOACTIVATE */ | 0x80L /* TOOLWINDOW */);
        };
        IsVisibleChanged += (_, _) => { if (IsVisible) Glass.PrepareWindow(_hwnd, Theme.StyleIsLight); }; // coins arrondis de Windows 11, clair ou sombre
        _watch.Tick += (_, _) => Watch();
    }

    private double _centerX, _barTop;
    private Rect _screen;

    private void Place()
    {
        // beaucoup de fenêtres sur un écran étroit : on garde le début visible
        Left = Math.Max(_screen.Left + 8, Math.Min(_centerX - ActualWidth / 2, _screen.Right - ActualWidth - 8));
        Top = _barTop - ActualHeight - 10;
        Canvas.SetLeft(_glass, _glassAt.X - Left);
        Canvas.SetTop(_glass, _glassAt.Y - Top);
    }

    private const double StripHeight = 320; // plus haut que l'aperçu et sa marge

    /// <summary>Photographie l'écran au-dessus de la barre ; à appeler avant que l'aperçu n'y soit.</summary>
    private void TakeGlass(ScreenInfo screen)
    {
        double k = screen.Scale;
        double top = Math.Max(_screen.Top, _barTop - StripHeight);
        bool glass = App.Settings.Transparency != "Aucune" &&
                     Glass.Capture((int)Math.Round(_screen.Left * k), (int)Math.Round(top * k), (int)Math.Round(_screen.Width * k),
                         (int)Math.Round((_barTop - top) * k), k, k, _glass, blurRadius: App.Settings.BlurRadius);
        if (glass) _glassAt = new Point(_screen.Left + Canvas.GetLeft(_glass), top + Canvas.GetTop(_glass));
        else _glass.Source = null;
        UpdateTint();
    }

    internal void UpdateTint()
    {
        if (_glass.Source is System.Windows.Media.Imaging.BitmapSource behind && Application.Current.Resources["Bg"] is SolidColorBrush bg)
            _tint.Background = new SolidColorBrush(Glass.ReadableTint(bg.Color, Glass.Brightness(behind), Theme.StyleIsLight));
        else
            _tint.SetResourceReference(Border.BackgroundProperty, "SolidBg");
    }

    /// <summary>Pour les tests : un faux fond, et les cartes sans rien afficher.</summary>
    internal void Fill(string appName, IReadOnlyList<AppWindow> windows, System.Windows.Media.Imaging.BitmapSource behind)
    {
        SetHeader(appName, windows.Count);
        foreach (var w in windows) _row.Children.Add(MakeCard(w));
        _glass.Source = behind;
        UpdateTint();
    }

    private int _count; // fenêtres de l'appli, même celles qui n'ont pas la place d'être montrées

    private void SetHeader(string appName, int count)
    {
        _count = count;
        _title.Text = appName;
        _sub.Text = count > 1 ? $"{count} fenêtres ouvertes" : "1 fenêtre ouverte";
    }

    /// <summary>Affiche les aperçus des fenêtres, centrés au-dessus de l'icône (en DIP), juste au-dessus de la barre.</summary>
    public void ShowFor(FrameworkElement anchor, object owner, string appName, IReadOnlyList<AppWindow> windows, double barTop, ScreenInfo screen)
    {
        _screen = screen.BoundsDip;
        Screens.MoveTo(new WindowInteropHelper(this).EnsureHandle(), screen);
        _anchor = anchor;
        Owner2 = owner;
        _barTop = barTop;
        if (!IsVisible) TakeGlass(screen);
        SetHeader(appName, windows.Count);
        ClearCards();
        foreach (var w in windows.Take(Math.Clamp((int)((_screen.Width - 40) / (ThumbW + 20)), 1, 6))) _row.Children.Add(MakeCard(w));

        // d'une icône à l'autre (aperçus déjà ouverts) : le contenu change sur place, sans rejouer l'arrivée
        bool animate = !IsVisible && !Motion.Reduced;
        if (!IsVisible)
        {
            Left = -10000; // mesurée hors écran avant d'être placée
            Show();
        }
        UpdateLayout();

        var tl = anchor.PointToScreen(new Point(0, 0));
        var dpi = VisualTreeHelper.GetDpi(anchor);
        _centerX = (tl.X / dpi.DpiScaleX) + anchor.ActualWidth / 2;
        Place();

        // Apparition fluide : le panneau monte légèrement, puis chaque carte arrive l'une après l'autre
        // (glissement + fondu) ; les miniatures suivent le même mouvement (voir AnimateThumbnails).
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var shift = (TranslateTransform)_content.RenderTransform;
        if (animate)
        {
            Motion.To(shift, TranslateTransform.YProperty, 0, from: 10);
            Motion.Fade(_content, 1, from: 0);
        }
        for (int i = 0; i < _cards.Count; i++)
        {
            var c = _cards[i];
            c.Order = i;
            if (!animate) continue;
            var begin = TimeSpan.FromMilliseconds(i * StaggerMs);
            var t = new TranslateTransform(0, 12);
            c.Root.RenderTransform = t;
            c.Root.Opacity = 0;
            t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(CardMs)) { BeginTime = begin, EasingFunction = ease });
            c.Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(CardMs * 0.8)) { BeginTime = begin });
        }
        _animStart = Environment.TickCount64 - (animate ? 0 : 10_000);
        Dispatcher.BeginInvoke(RegisterThumbnails, DispatcherPriority.Loaded);

        _outsideSince = 0;
        _watch.Start();
    }

    public void HidePreview()
    {
        _watch.Stop();
        ClearCards();
        Owner2 = null;
        _anchor = null;
        if (IsVisible) Hide();
        _glass.Source = null;
    }

    /// <summary>
    /// Se ferme dès que la souris n'est plus ni sur l'icône, ni sur les aperçus, ni dans le petit passage entre
    /// les deux (vérifié toutes les 30 ms, fermeture après 60 ms dehors : pas de délai visible).
    /// </summary>
    private void Watch()
    {
        if (!IsVisible) { _watch.Stop(); return; }
        WinApi.GetCursorPos(out var p);
        bool over = Contains(this, p.X, p.Y, 0) || (_anchor != null && _anchor.IsVisible && Contains(_anchor, p.X, p.Y, 0)) ||
                    InBridge(p.X, p.Y);
        if (over) { _outsideSince = 0; return; }
        if (_outsideSince == 0) { _outsideSince = Environment.TickCount64; return; }
        if (Environment.TickCount64 - _outsideSince >= 60) HidePreview();
    }

    /// <summary>Le passage vertical entre le haut de l'icône et le bas des aperçus (largeur de l'icône).</summary>
    private bool InBridge(int x, int y)
    {
        try
        {
            if (_anchor == null || PresentationSource.FromVisual(_anchor) == null || PresentationSource.FromVisual(this) == null) return false;
            var a = _anchor.PointToScreen(new Point(0, 0));
            var ab = _anchor.PointToScreen(new Point(_anchor.ActualWidth, 0));
            var bottom = PointToScreen(new Point(0, ActualHeight)).Y;
            return x >= a.X && x <= ab.X && y >= bottom - 2 && y <= a.Y + 2;
        }
        catch
        {
            return false;
        }
    }

    private static bool Contains(FrameworkElement el, int x, int y, int margin)
    {
        try
        {
            if (PresentationSource.FromVisual(el) == null) return false;
            var tl = el.PointToScreen(new Point(0, 0));
            var br = el.PointToScreen(new Point(el.ActualWidth, el.ActualHeight));
            return x >= tl.X - margin && x <= br.X + margin && y >= tl.Y - margin && y <= br.Y + margin;
        }
        catch
        {
            return false;
        }
    }

    // ---- cartes ----
    private Border MakeCard(AppWindow w)
    {
        var card = new Card { Hwnd = w.Hwnd };

        var title = new TextBlock
        {
            Text = w.Title, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 4, 0), FontWeight = FontWeights.SemiBold,
        };
        var icon = new Image { Source = WindowService.IconFor(w), Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);

        var close = new Button
        {
            Content = "", Width = 24, Height = 24, FontSize = 10, Focusable = false,
            FontFamily = (FontFamily)Application.Current.Resources["IconFont"], ToolTip = "Fermer la fenêtre",
            Style = (Style)Application.Current.Resources["IconButton"], Opacity = 0,
        };
        close.Click += (_, e) =>
        {
            e.Handled = true;
            WindowService.Close(card.Hwnd);
            RemoveCard(card);
        };

        var header = new DockPanel { Height = 26, Margin = new Thickness(4, 0, 0, 4) };
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(icon);
        header.Children.Add(title);

        // emplacement de la miniature (l'icône en grand en attendant / si la fenêtre est réduite)
        card.Slot = new Border
        {
            CornerRadius = new CornerRadius(4),
            Child = new Image { Source = WindowService.IconFor(w), Width = 32, Height = 32, Opacity = 0.5 },
        };
        card.Slot.SetResourceReference(Border.BackgroundProperty, "SliderTrack");

        var stack = new StackPanel();
        stack.Children.Add(header);
        stack.Children.Add(card.Slot);

        card.Root = new Border
        {
            Child = stack, Padding = new Thickness(8, 6, 8, 8), Margin = new Thickness(4), CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1), Cursor = Cursors.Hand,
        };
        card.Root.SetResourceReference(Border.BackgroundProperty, "GlassCardBg");
        card.Root.SetResourceReference(Border.BorderBrushProperty, "GlassCardEdge");
        var (sw, sh) = SlotFor(AspectOf(w.Hwnd));
        ApplySlot(card, sw, sh);
        card.Root.MouseEnter += (_, _) => { card.Root.SetResourceReference(Border.BackgroundProperty, "Selected"); card.Root.SetResourceReference(Border.BorderBrushProperty, "GlassPanelEdge"); close.Opacity = 1; };
        card.Root.MouseLeave += (_, _) => { card.Root.SetResourceReference(Border.BackgroundProperty, "GlassCardBg"); card.Root.SetResourceReference(Border.BorderBrushProperty, "GlassCardEdge"); close.Opacity = 0; };
        card.Root.MouseLeftButtonUp += (_, _) =>
        {
            WindowService.Activate(card.Hwnd);
            HidePreview();
        };
        _cards.Add(card);
        return card.Root;
    }

    private void RemoveCard(Card c)
    {
        if (c.Thumb != IntPtr.Zero) DwmUnregisterThumbnail(c.Thumb);
        c.Thumb = IntPtr.Zero;
        _cards.Remove(c);
        _row.Children.Remove(c.Root);
        if (_cards.Count == 0) { HidePreview(); return; }
        SetHeader(_title.Text, --_count);
        UpdateLayout();
        Place(); // moins large : toujours centré au-dessus de l'icône
        _animStart = Environment.TickCount64 - 10_000; // pas de nouvelle animation : directement à leur place
        Dispatcher.BeginInvoke(RegisterThumbnails, DispatcherPriority.Loaded); // les emplacements ont bougé
    }

    private void ClearCards()
    {
        foreach (var c in _cards)
            if (c.Thumb != IntPtr.Zero) DwmUnregisterThumbnail(c.Thumb);
        _cards.Clear();
        _row.Children.Clear();
    }

    /// <summary>Miniatures en direct, dessinées par Windows dans les emplacements (taille ajustée, centrées).</summary>
    private void RegisterThumbnails()
    {
        if (_hwnd == IntPtr.Zero || !IsVisible) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        // 1. emplacements à la forme exacte des miniatures (fenêtre réduite au départ, etc.)
        bool resized = false;
        foreach (var c in _cards)
        {
            if (c.Thumb == IntPtr.Zero && DwmRegisterThumbnail(_hwnd, c.Hwnd, out var t) == 0) c.Thumb = t;
            if (c.Thumb == IntPtr.Zero) continue;
            DwmQueryThumbnailSourceSize(c.Thumb, out var sz);
            if (sz.cx <= 0 || sz.cy <= 0) continue;
            var (sw, sh) = SlotFor((double)sz.cx / sz.cy);
            if (Math.Abs(sw - c.W) > 2 || Math.Abs(sh - c.H) > 2) { ApplySlot(c, sw, sh); resized = true; }
        }
        if (resized)
        {
            UpdateLayout();
            Place(); // le panneau a changé de taille : toujours centré au-dessus de l'icône
        }

        // 2. position de chaque miniature dans son emplacement
        foreach (var c in _cards)
        {
            if (c.Thumb == IntPtr.Zero) continue;
            double sW = c.W, sH = c.H;

            DwmQueryThumbnailSourceSize(c.Thumb, out var src);
            if (src.cx <= 0 || src.cy <= 0) continue;
            double k = Math.Min(sW / src.cx, sH / src.cy);
            double w = src.cx * k, h = src.cy * k;
            // emplacement final : sans les glissements d'apparition en cours (carte ET panneau entier),
            // sinon la miniature resterait décalée vers le bas une fois l'animation finie
            var pos = c.Slot.TransformToAncestor(this).Transform(new Point((sW - w) / 2, (sH - h) / 2));
            if (c.Root.RenderTransform is TranslateTransform tr) pos.Y -= tr.Y;
            if (_content.RenderTransform is TranslateTransform panel) pos.Y -= panel.Y;
            // jamais en dehors du cadre (arrondis compris)
            var slot = c.Slot.TransformToAncestor(this).Transform(new Point(0, 0));
            if (c.Root.RenderTransform is TranslateTransform tr2) slot.Y -= tr2.Y;
            if (_content.RenderTransform is TranslateTransform panel2) slot.Y -= panel2.Y;
            pos.X = Math.Max(pos.X, slot.X);
            pos.Y = Math.Max(pos.Y, slot.Y);
            w = Math.Min(w, slot.X + sW - pos.X);
            h = Math.Min(h, slot.Y + sH - pos.Y);
            c.Dest = new RECT
            {
                Left = (int)Math.Round(pos.X * dpi.DpiScaleX),
                Top = (int)Math.Round(pos.Y * dpi.DpiScaleY),
                Right = (int)Math.Round((pos.X + w) * dpi.DpiScaleX),
                Bottom = (int)Math.Round((pos.Y + h) * dpi.DpiScaleY),
            };
            c.HasDest = true;
        }
        DrawThumbnails();
        if (!_animating)
        {
            _animating = true;
            CompositionTarget.Rendering += AnimateThumbnails;
        }
    }

    /// <summary>
    /// Les miniatures sont dessinées par Windows (pas par WPF) : on les anime nous-mêmes, image par image,
    /// pour qu'elles suivent leur carte (fondu + léger zoom + glissement vers le haut, en cascade).
    /// </summary>
    private void AnimateThumbnails(object? sender, EventArgs e)
    {
        bool done = DrawThumbnails();
        if (done || !IsVisible)
        {
            CompositionTarget.Rendering -= AnimateThumbnails;
            _animating = false;
        }
    }

    /// <summary>Dessine chaque miniature à son état d'animation actuel ; renvoie true quand tout est arrivé.</summary>
    private bool DrawThumbnails()
    {
        bool done = true;
        double elapsed = Environment.TickCount64 - _animStart;
        var dpi = VisualTreeHelper.GetDpi(this);
        foreach (var c in _cards)
        {
            if (c.Thumb == IntPtr.Zero || !c.HasDest) continue;
            double p = Math.Clamp((elapsed - c.Order * StaggerMs - ThumbDelayMs) / CardMs, 0, 1);
            if (p < 1) done = false;
            double k = 1 - Math.Pow(1 - p, 3);              // même courbe que les cartes (ralentit à l'arrivée)
            double scale = 0.94 + 0.06 * k;
            double dy = 12 * (1 - k) * dpi.DpiScaleY;
            double cx = (c.Dest.Left + c.Dest.Right) / 2.0, cy = (c.Dest.Top + c.Dest.Bottom) / 2.0;
            double hw = (c.Dest.Right - c.Dest.Left) / 2.0 * scale, hh = (c.Dest.Bottom - c.Dest.Top) / 2.0 * scale;
            var props = new THUMBPROPS
            {
                dwFlags = 0x1 | 0x4 | 0x8 | 0x10, // destination, opacité, visible, zone cliente seule
                rcDestination = new RECT
                {
                    Left = (int)Math.Round(cx - hw), Right = (int)Math.Round(cx + hw),
                    Top = (int)Math.Round(cy - hh + dy), Bottom = (int)Math.Round(cy + hh + dy),
                },
                opacity = (byte)Math.Round(255 * k),
                fVisible = 1,
                fSourceClientAreaOnly = 0,
            };
            DwmUpdateThumbnailProperties(c.Thumb, ref props);
        }
        return done;
    }
}
