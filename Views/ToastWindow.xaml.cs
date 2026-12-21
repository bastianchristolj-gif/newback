using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace LightStart;

/// <summary>
/// Notification de newback, en verre, au-dessus de la barre. Elle ne prend jamais le focus, attend tant que la souris
/// est dessus, puis repart par où elle est venue. Créée à la demande et détruite ensuite : rien ne reste en mémoire.
/// </summary>
public partial class ToastWindow : Window
{
    private const double Shadow = 18, Slide = 28;
    private static ToastWindow? _current;
    private readonly DispatcherTimer _life = new() { Interval = TimeSpan.FromSeconds(6) };
    private bool _leaving;

    public ToastWindow()
    {
        InitializeComponent();
        _life.Tick += (_, _) => Leave();
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            WinApi.SetWindowLong(h, WinApi.GWL_EXSTYLE, WinApi.GetWindowLong(h, WinApi.GWL_EXSTYLE) | WinApi.WS_EX_NOACTIVATE | WinApi.WS_EX_TOOLWINDOW);
            if (HwndSource.FromHwnd(h)?.CompositionTarget is { } target) target.RenderMode = RenderMode.SoftwareOnly; // petite et brève : pas de mémoire graphique
        };
        Closed += (_, _) =>
        {
            _life.Stop();
            if (_current == this) _current = null;
        };
    }

    /// <summary>Affiche une notification ; une nouvelle remplace celle qui est à l'écran.</summary>
    /// <param name="bottomRight">Coin en bas à droite de la zone libre, en unités WPF.</param>
    public static void Pop(string title, string text, Point bottomRight)
    {
        _current?.Close();
        _current = new ToastWindow();
        _current.Enter(title, text, bottomRight);
    }

    internal void SetText(string title, string text)
    {
        TitleText.Text = title;
        BodyText.Text = text;
        Root.Measure(new Size(Width, double.PositiveInfinity));
        Height = Math.Ceiling(Root.DesiredSize.Height);
    }

    /// <summary>Teinte lisible selon ce qu'il y a derrière (fond uni si le verre est coupé).</summary>
    internal void UpdateTint()
    {
        if (GlassImage.Source is BitmapSource behind && Application.Current.Resources["Bg"] is SolidColorBrush bg)
            Tint.Background = new SolidColorBrush(Glass.ReadableTint(bg.Color, Glass.Brightness(behind), Theme.StyleIsLight));
    }

    internal void Enter(string title, string text, Point bottomRight)
    {
        SetText(title, text);
        Left = bottomRight.X - Width + Shadow - 12;
        Top = bottomRight.Y - Height + Shadow - 12;
        new WindowInteropHelper(this).EnsureHandle();
        if (App.Settings.Transparency == "Aucune" || !Glass.Capture(this, GlassImage, blurRadius: App.Settings.BlurRadius)) GlassImage.Source = null;
        UpdateTint();
        Show();
        Motion.Fade(Root, 1, 200, from: 0);
        if (!Motion.Reduced) Motion.To(RootShift, TranslateTransform.XProperty, 0, from: Slide);
        _life.Start();
    }

    private void Leave()
    {
        if (_leaving) return;
        _leaving = true;
        _life.Stop();
        if (!Motion.Reduced) Motion.To(RootShift, TranslateTransform.XProperty, Slide);
        Motion.Fade(Root, 0, 160, done: Close);
    }

    /// <summary>Le verre suit l'arrondi de la carte.</summary>
    private void Card_SizeChanged(object sender, SizeChangedEventArgs e) =>
        Card.Clip = new RectangleGeometry(new Rect(e.NewSize), 20, 20);

    private void Card_Click(object sender, MouseButtonEventArgs e) => Leave();
    private void Close_Click(object sender, RoutedEventArgs e) => Leave();
    private void Card_MouseEnter(object sender, MouseEventArgs e) => _life.Stop();
    private void Card_MouseLeave(object sender, MouseEventArgs e) { if (!_leaving) _life.Start(); }
}
