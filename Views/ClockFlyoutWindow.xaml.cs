using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace LightStart;

/// <summary>
/// Fenêtre de l'horloge de la barre newback : grande horloge, date, calendrier du mois
/// et minuteur « Concentration ». (Les notifications de Windows ne sont pas lisibles par une appli :
/// un bouton ouvre leur centre.)
/// </summary>
public partial class ClockFlyoutWindow : GlassPanel
{
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private DateTime _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    public ClockFlyoutWindow()
    {
        InitializeComponent();
        InitGlass(GlassLayer, GlassImage, GlassTint, GlassSheen, GlassEdge, Root, RootTranslate);
        SourceInitialized += (_, _) => ApplyTheme();
        _clock.Tick += (_, _) => UpdateClock();
        FocusTimer.Changed += UpdateFocus;

        foreach (var d in new[] { "lu", "ma", "me", "je", "ve", "sa", "di" })
            WeekDays.Children.Add(new TextBlock
            {
                Text = d, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = (Brush)FindResource("SubFg"), Margin = new Thickness(0, 2, 0, 4),
            });
    }

    public void ApplyTheme() => ApplyGlassTheme();

    protected override void OnPreparing()
    {
        _month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        UpdateClock();
        BuildMonth();
        UpdateFocus();
        PlaceWindow();
    }

    protected override void OnShown() => _clock.Start();
    protected override void OnHidden() => _clock.Stop();

    /// <summary>Alignée sur le bord droit de la barre newback, juste au-dessus.</summary>
    protected override void OnRelayout() => PlaceWindow();

    private void PlaceWindow()
    {
        WindowState = WindowState.Normal;
        var wa = FreeArea;
        Root.Measure(new Size(Width, double.PositiveInfinity));
        MinHeight = MaxHeight = Height = Math.Min(Root.DesiredSize.Height, wa.Height - 24);
        var bar = CurrentApp.ActiveBar?.VisibleBounds;
        double right = bar?.Right ?? wa.Right - 12;
        Left = Math.Clamp(right - Width, wa.Left + 8, wa.Right - Width - 8);
        Top = (bar?.Top ?? wa.Bottom) - Height - 8;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        HideMenu();
        e.Handled = true;
    }

    // ------------------------------------------------------------ Horloge
    private void UpdateClock()
    {
        var now = DateTime.Now;
        BigTime.Text = now.ToString("HH:mm");
        BigSeconds.Text = now.ToString("ss");
        var day = now.ToString("dddd", Fr);
        DayName.Text = char.ToUpper(day[0]) + day[1..];
        LongDate.Text = now.ToString("d MMMM yyyy", Fr);
    }

    // ------------------------------------------------------------ Calendrier
    private void BuildMonth()
    {
        var title = _month.ToString("MMMM yyyy", Fr);
        MonthText.Text = char.ToUpper(title[0]) + title[1..];
        DaysGrid.Children.Clear();

        int offset = ((int)_month.DayOfWeek + 6) % 7; // lundi = 0
        var first = _month.AddDays(-offset);
        for (int i = 0; i < 42; i++)
        {
            var day = first.AddDays(i);
            bool today = day == DateTime.Today;
            bool inMonth = day.Month == _month.Month;
            var cell = new Grid { Height = 34 };
            if (today)
                cell.Children.Add(new Ellipse { Width = 30, Height = 30, Fill = (Brush)FindResource("Accent") });
            cell.Children.Add(new TextBlock
            {
                Text = day.Day.ToString(),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                FontWeight = today ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = today ? Brushes.White : (Brush)FindResource(inMonth ? "Fg" : "SubFg"),
                Opacity = inMonth || today ? 1 : 0.45,
            });
            DaysGrid.Children.Add(cell);
        }
    }

    private void PrevMonth_Click(object sender, RoutedEventArgs e) { _month = _month.AddMonths(-1); BuildMonth(); }
    private void NextMonth_Click(object sender, RoutedEventArgs e) { _month = _month.AddMonths(1); BuildMonth(); }
    private void Today_Click(object sender, RoutedEventArgs e) { _month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1); BuildMonth(); }

    // ------------------------------------------------------------ Concentration
    private void UpdateFocus()
    {
        bool running = FocusTimer.Running;
        FocusValue.Text = running ? FocusTimer.Format(FocusTimer.Remaining) : $"{FocusTimer.Minutes} min";
        FocusGlyph.Text = running ? "" : "";
        FocusLabel.Text = running ? "Arrêter" : "Démarrer";
        MinusButton.IsEnabled = PlusButton.IsEnabled = !running;
    }

    private void Minus_Click(object sender, RoutedEventArgs e)
    {
        FocusTimer.Minutes = Math.Max(5, FocusTimer.Minutes - 5);
        UpdateFocus();
    }

    private void Plus_Click(object sender, RoutedEventArgs e)
    {
        FocusTimer.Minutes = Math.Min(240, FocusTimer.Minutes + 5);
        UpdateFocus();
    }

    private void Notifications_Click(object sender, RoutedEventArgs e)
    {
        HideMenu();
        App.OpenWindowsNotifications();
    }

    private void Focus_Click(object sender, RoutedEventArgs e)
    {
        if (FocusTimer.Running) FocusTimer.Stop();
        else FocusTimer.Start();
    }

}
