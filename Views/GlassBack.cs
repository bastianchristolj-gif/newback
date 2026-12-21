using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LightStart;

/// <summary>
/// Fond en verre des petites surfaces (menus du clic droit, info-bulles, étiquettes) : l'écran derrière, flouté, une teinte
/// lisible, la lumière en haut et le liseré. Placé en premier dans une grille transparente au départ : l'écran est
/// capturé pendant que rien n'est encore dessiné, puis la grille apparaît.
/// </summary>
public sealed class GlassBack : Grid
{
    public double Radius { get; set; } = 12;
    /// <summary>Capture tout seul à l'ouverture ; sinon c'est au code d'appeler <see cref="Capture"/> une fois en place.</summary>
    public bool Auto { get; set; } = true;

    private readonly Image _image = new() { Stretch = Stretch.Fill };
    private readonly Border _tint = new(), _sheen = new(), _edge = new() { BorderThickness = new Thickness(1) };

    public GlassBack()
    {
        IsHitTestVisible = false;
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.LowQuality);
        var behind = new Canvas();
        behind.Children.Add(_image);
        _tint.SetResourceReference(Border.BackgroundProperty, "SolidBg");
        _sheen.SetResourceReference(Border.BackgroundProperty, "BarSheen");
        _edge.SetResourceReference(Border.BorderBrushProperty, "GlassPanelEdge");
        foreach (var layer in new UIElement[] { behind, _tint, _sheen, _edge }) Children.Add(layer);
        SizeChanged += (_, e) => (Clip, _edge.CornerRadius) = (new RectangleGeometry(new Rect(e.NewSize), Radius, Radius), new CornerRadius(Radius));
        Loaded += (_, _) =>
        {
            if (!Auto) return;
            Capture();
            if (Parent is UIElement surface || (surface = (VisualTreeHelper.GetParent(this) as UIElement)!) != null) Motion.Fade(surface, 1, 130, from: 0);
        };
        Unloaded += (_, _) =>
        {
            _image.Source = null; // rien ne reste en mémoire une fois le menu fermé
            if (Auto && VisualTreeHelper.GetParent(this) is UIElement surface)
            {
                surface.BeginAnimation(OpacityProperty, null);
                surface.Opacity = 0;
            }
        };
    }

    public void Capture()
    {
        if (ActualWidth < 1 || PresentationSource.FromVisual(this) is not { CompositionTarget: { } screen }) return;
        double sx = screen.TransformToDevice.M11, sy = screen.TransformToDevice.M22;
        var corner = PointToScreen(new Point(0, 0));
        bool glass = App.Settings.Transparency != "Aucune" &&
                     Glass.Capture((int)Math.Round(corner.X), (int)Math.Round(corner.Y), (int)Math.Ceiling(ActualWidth * sx),
                         (int)Math.Ceiling(ActualHeight * sy), sx, sy, _image, blurRadius: App.Settings.BlurRadius);
        if (!glass) _image.Source = null;
        UpdateTint();
    }

    /// <summary>Montre une image donnée au lieu de l'écran (tests).</summary>
    internal void Show(BitmapSource behind)
    {
        _image.Source = behind;
        (_image.Width, _image.Height) = (ActualWidth, ActualHeight);
        UpdateTint();
    }

    internal bool HasGlass => _image.Source != null;

    private void UpdateTint()
    {
        if (_image.Source is BitmapSource behind && Application.Current.Resources["Bg"] is SolidColorBrush bg)
            _tint.Background = new SolidColorBrush(Glass.ReadableTint(bg.Color, Glass.Brightness(behind), Theme.StyleIsLight));
        else
            _tint.SetResourceReference(Border.BackgroundProperty, "SolidBg");
    }
}

/// <summary>Lignes des menus du clic droit, identiques partout.</summary>
internal static class GlassMenu
{
    private static ContextMenu? _open;

    /// <summary>
    /// La barre ne prend jamais le focus : WPF ne voit donc pas les clics faits dans les autres programmes, et un menu
    /// ouvert depuis la barre resterait affiché. On retient le menu ouvert pour le fermer nous-mêmes.
    /// </summary>
    public static void Watch()
    {
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((s, _) => _open = (ContextMenu)s));
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.ClosedEvent, new RoutedEventHandler((s, _) => { if (_open == s) _open = null; }));
    }

    /// <summary>Clic n'importe où (pixels écran) : ferme le menu s'il est en dehors.</summary>
    public static void OnClick(int x, int y)
    {
        if (_open is not { IsOpen: true } menu || PresentationSource.FromVisual(menu) == null) return;
        var a = menu.PointToScreen(new Point(0, 0));
        var b = menu.PointToScreen(new Point(menu.ActualWidth, menu.ActualHeight));
        if (x < a.X || y < a.Y || x > b.X || y > b.Y) menu.IsOpen = false;
    }

    public static void CloseOpen()
    {
        if (_open is { IsOpen: true } menu) menu.IsOpen = false;
    }

    public static MenuItem Entry(string header, string glyph, Action action)
    {
        var icon = new TextBlock { Text = glyph, FontFamily = (FontFamily)Application.Current.Resources["IconFont"], FontSize = 14 };
        icon.SetResourceReference(TextBlock.ForegroundProperty, "AccentText");
        var row = new MenuItem { Header = header, Icon = icon };
        row.Click += (_, _) => action();
        return row;
    }
}
