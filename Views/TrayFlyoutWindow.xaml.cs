using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace LightStart;

/// <summary>
/// Fenêtre de la flèche ^ de la barre newback : les applis qui tournent en arrière-plan
/// (icônes de la zone de notification), affichées par newback lui-même.
/// </summary>
public partial class TrayFlyoutWindow : GlassPanel
{
    public TrayFlyoutWindow()
    {
        InitializeComponent();
        InitGlass(GlassLayer, GlassImage, GlassTint, GlassSheen, GlassEdge, Root, RootTranslate);
        SourceInitialized += (_, _) => ApplyTheme();
    }

    public void ApplyTheme() => ApplyGlassTheme();

    protected override void OnPreparing()
    {
        RefreshList();
        PlaceWindow();
    }

    private void RefreshList()
    {
        ShowApps(TrayIconsService.RunningApps());
        if (IsVisible) PlaceWindow(); // la taille peut changer
    }

    private int _columns;

    /// <summary>Trois applis par rangée, quatre quand il y en a plus, cinq pour les longues listes.</summary>
    internal void ShowApps(System.Collections.Generic.IReadOnlyList<TrayApp> apps)
    {
        AppsList.ItemsSource = apps;
        CountText.Text = apps.Count.ToString();
        bool none = apps.Count == 0;
        EmptyText.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
        CountPill.Visibility = HintText.Visibility = none ? Visibility.Collapsed : Visibility.Visible;
        int columns = apps.Count <= 3 ? 3 : apps.Count <= 12 ? 4 : 5;
        bool scrolls = apps.Count > columns * 4;
        if (columns != _columns)
        {
            _columns = columns;
            var grid = new FrameworkElementFactory(typeof(UniformGrid));
            grid.SetValue(UniformGrid.ColumnsProperty, columns);
            grid.SetValue(VerticalAlignmentProperty, VerticalAlignment.Top);
            AppsList.ItemsPanel = new ItemsPanelTemplate(grid);
        }
        // les icônes seules tiennent dans des cases étroites ; à trois, elles se partagent la largeur du titre
        MinWidth = MaxWidth = Width = 28 + (columns == 3 ? 3 * 80 : columns * 68) + (scrolls ? 6 : 0);
    }

    /// <summary>Centrée au-dessus de la flèche ^, sans sortir de l'écran.</summary>
    protected override void OnRelayout() => PlaceWindow();

    private void PlaceWindow()
    {
        WindowState = WindowState.Normal;
        var wa = FreeArea;
        Root.Measure(new Size(Width, double.PositiveInfinity));
        MinHeight = MaxHeight = Height = Math.Min(Root.DesiredSize.Height, wa.Height - 24);
        var anchor = CurrentApp.ActiveBar?.TrayButtonBounds;
        double center = anchor is { } a ? a.Left + a.Width / 2 : wa.Right - 120;
        Left = Math.Clamp(center - Width / 2, wa.Left + 8, wa.Right - Width - 8);
        Top = (anchor?.Top ?? wa.Bottom) - Height - 8;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        HideMenu();
        e.Handled = true;
    }

    private void App_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not TrayApp app) return;
        HideMenu();
        TrayIconsService.Open(app);
    }

    private void App_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TrayApp app } fe) return;
        e.Handled = true;
        var menu = new ContextMenu();
        menu.Items.Add(Entry("Ouvrir " + app.Name, "", () => { HideMenu(); TrayIconsService.Open(app); }));
        menu.Items.Add(Entry("Ouvrir l'emplacement du fichier", "", () =>
        {
            HideMenu();
            try { System.Diagnostics.Process.Start(SystemPaths.Explorer, $"/select,\"{app.ExePath}\""); } catch { }
        }));
        menu.Items.Add(new Separator());
        menu.Items.Add(Entry("Fermer " + app.Name, "\uE711", async () =>
        {
            await System.Threading.Tasks.Task.Run(() => TrayIconsService.Close(app));
            RefreshList(); // l'icône disparaît de la liste
        }));
        menu.PlacementTarget = fe;
        menu.Placement = PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    private static MenuItem Entry(string header, string glyph, Action action) => GlassMenu.Entry(header, glyph, action);
}
