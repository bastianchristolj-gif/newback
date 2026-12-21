using System;
using System.Windows;
using System.Windows.Input;

namespace LightStart;

/// <summary>
/// Fenêtre du widget « Lecture en cours » de la barre des tâches : s'ouvre juste au-dessus du widget.
/// Même effet verre et même logique d'ouverture/fermeture que les autres panneaux (GlassPanel).
/// </summary>
public partial class MediaFlyoutWindow : GlassPanel
{
    private bool _updating;

    public MediaFlyoutWindow()
    {
        InitializeComponent();
        InitGlass(GlassLayer, GlassImage, GlassTint, GlassSheen, GlassEdge, Root, RootTranslate);
        // Le lecteur change de taille une fois le morceau chargé (dans une pile : sa taille réelle n'est pas tronquée)
        Player.SizeChanged += (_, e) =>
        {
            if (e.HeightChanged && IsVisible && !IsClosing) PlaceWindow();
        };
        Player.UseLargeLayout();
        SourceInitialized += (_, _) => ApplyTheme();
    }

    public void ApplyTheme() => ApplyGlassTheme();

    // Le morceau en cours est chargé avant l'ouverture : pas de saut de taille à la première ouverture
    protected override System.Threading.Tasks.Task OnPreparingAsync() => Player.PreloadAsync(350);

    protected override void OnPreparing()
    {
        AudioService.Refresh();
        UpdateVolume();
        PlaceWindow();
    }

    protected override void OnShown() => Player.Start();
    protected override void OnClosing() => Player.Stop();
    protected override void OnHidden() => Player.Stop();

    /// <summary>Juste au-dessus du widget de la barre, aligné sur son bord gauche.</summary>
    protected override void OnRelayout() => PlaceWindow();

    private void PlaceWindow()
    {
        WindowState = WindowState.Normal;
        var wa = FreeArea;
        Root.Measure(new Size(Width, double.PositiveInfinity));
        MinHeight = MaxHeight = Height = Math.Min(Root.DesiredSize.Height, wa.Height - 24);

        var anchor = CurrentApp.ActiveBar?.MediaWidgetBounds;
        double left = anchor?.Left ?? wa.Left + 12;
        Left = Math.Clamp(left, wa.Left + 8, wa.Right - Width - 8);
        Top = (anchor?.Top ?? wa.Bottom) - Height - 8;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        HideMenu();
        e.Handled = true;
    }

    // ------------------------------------------------------------ Volume
    private void UpdateVolume()
    {
        var v = AudioService.GetVolume();
        VolumeSlider.IsEnabled = v != null;
        _updating = true;
        VolumeSlider.Value = v ?? 0;
        _updating = false;
        UpdateVolumeGlyph();
    }

    private void UpdateVolumeGlyph()
    {
        bool muted = AudioService.GetMute();
        int v = (int)VolumeSlider.Value;
        VolumeGlyph.Text = muted || v == 0 ? "" : v < 34 ? "" : v < 67 ? "" : "";
        VolumeValue.Text = muted ? "Muet" : $"{v} %";
    }

    private void Volume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (VolumeValue == null || _updating) return;
        AudioService.SetVolume((int)e.NewValue);
        if (AudioService.GetMute() && e.NewValue > 0) AudioService.SetMute(false);
        UpdateVolumeGlyph();
    }

    private void Mute_Click(object sender, RoutedEventArgs e)
    {
        AudioService.SetMute(!AudioService.GetMute());
        UpdateVolumeGlyph();
    }
}
