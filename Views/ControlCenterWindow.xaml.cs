using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using WDR = global::Windows.Devices.Radios;

namespace LightStart;

/// <summary>
/// Centre de contrôle vitré qui remplace les paramètres rapides de Windows (Win + A, bouton réseau/son) :
/// lecteur (si quelque chose joue), réglages que le PC possède, luminosité, volume et quatre actions.
/// </summary>
public partial class ControlCenterWindow : GlassPanel
{
    private bool _updating;
    private bool? _brightnessSupported;
    private bool _wifiAvailable, _bluetoothAvailable;

    public ControlCenterWindow()
    {
        InitializeComponent();
        InitGlass(GlassLayer, GlassImage, GlassTint, GlassSheen, GlassEdge, Root, RootTranslate);
        // Le lecteur change de taille, apparaît ou disparaît : le panneau s'ajuste
        Player.SizeChanged += (_, e) => { if (e.HeightChanged) Refit(); };
        Player.IsVisibleChanged += (_, _) => Dispatcher.InvokeAsync(Refit, DispatcherPriority.Loaded);
        ArrangeTiles();

        SourceInitialized += (_, _) => ApplyTheme();
        // Luminosité : seulement sur un portable (écran intégré). Un PC fixe (sans batterie) n'en a pas :
        // la ligne est cachée d'office, sans interroger WMI.
        if (SystemToggles.Battery() == null)
        {
            _brightnessSupported = false;
        }
        else
        {
            // Portable : WMI est lent, on vérifie une fois en arrière-plan ; la ligne reste cachée en attendant
            Task.Run(() =>
            {
                var b = BrightnessService.Get();
                Dispatcher.InvokeAsync(() =>
                {
                    _brightnessSupported = b != null;
                    if (b == null) return;
                    SetSlider(BrightnessSlider, BrightnessValue, b.Value);
                    BrightnessRow.Visibility = Visibility.Visible;
                    Refit();
                });
            });
        }
    }



    // ============================================================ Thème
    public void ApplyTheme()
    {
        ApplyGlassTheme();
        UpdateDark();
    }

    // ============================================================ Ouverture / fermeture
    // (la logique commune est dans GlassPanel ; ici seulement ce qui est propre au centre de contrôle)
    // Le morceau en cours est chargé avant l'ouverture : pas de saut de taille à la première ouverture
    // (même chose pour les tuiles Wi-Fi et Bluetooth, absentes sur certains PC)
    protected override Task OnPreparingAsync() =>
        Task.WhenAll(Player.PreloadAsync(350), Task.WhenAny(RefreshRadiosAsync(), Task.Delay(350)));

    protected override void OnPreparing()
    {
        // États immédiats (rapides) ; le reste se met à jour juste après l'affichage
        AudioService.Refresh();
        UpdateVolume();
        UpdateBattery();
        UpdateDark();
        UpdateNetwork();
        BrightnessRow.Visibility = _brightnessSupported == true ? Visibility.Visible : Visibility.Collapsed;
        PlaceWindow();
    }

    protected override void OnShown()
    {
        Player.Start();
        _ = RefreshSlowPartsAsync();
    }

    protected override void OnClosing() => Player.Stop();

    protected override void OnHidden() => Player.Stop();

    /// <summary>Hauteur ajustée au contenu, en bas à droite au-dessus de la barre des tâches.</summary>
    protected override void OnRelayout() => PlaceWindow();

    /// <summary>Le contenu a changé de hauteur alors que le panneau est ouvert.</summary>
    private void Refit()
    {
        if (!IsVisible || IsClosing) return;
        double top = Top;
        PlaceWindow();
        // le fond capturé reste en face de ce qu'il y a derrière
        if (Top != top && GlassImage.Source != null) Canvas.SetTop(GlassImage, Canvas.GetTop(GlassImage) + top - Top);
    }

    /// <summary>De quoi couvrir le lecteur s'il apparaît une fois le panneau ouvert.</summary>
    protected override (double Top, double Bottom) GlassExtra => BarOnTop ? (0, 240) : (240, 0);

    private void PlaceWindow()
    {
        WindowState = WindowState.Normal;
        var wa = FreeArea;
        Root.Measure(new Size(Width, double.PositiveInfinity));
        double h = Math.Min(Root.DesiredSize.Height, wa.Height - 24);
        MinHeight = MaxHeight = Height = h;
        // Aligné sur le bord droit de la barre newback (flottante), sinon sur celui de l'écran
        var bar = CurrentApp.ActiveBar?.VisibleBounds;
        double right = Math.Min(wa.Right - 12, bar?.Right ?? double.MaxValue);
        Left = right - Width;
        Top = bar is { } b ? b.Top - Height - 8 : BarOnTop ? wa.Top + 12 : wa.Bottom - Height - 12;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            HideMenu();
            e.Handled = true;
        }
    }

    // ============================================================ États des tuiles
    /// <summary>Range les tuiles visibles deux par deux ; la dernière prend toute la largeur si elle est seule.</summary>
    private void ArrangeTiles()
    {
        bool ethernet = NetState.Text != "Wi-Fi";
        Show(WifiTile, _wifiAvailable);
        Show(BluetoothTile, _bluetoothAvailable);
        Show(NetTile, ethernet || !_wifiAvailable); // en Wi-Fi, la tuile Wi-Fi suffit
        var tiles = Tiles.Children.OfType<ToggleButton>().Where(t => t.Visibility == Visibility.Visible).ToList();
        for (int i = 0; i < tiles.Count; i++)
        {
            Grid.SetRow(tiles[i], i / 2);
            Grid.SetColumn(tiles[i], i % 2);
            Grid.SetColumnSpan(tiles[i], i == tiles.Count - 1 && i % 2 == 0 ? 2 : 1);
        }

        static void Show(UIElement tile, bool on) => tile.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task RefreshRadiosAsync()
    {
        var wifi = await SystemToggles.GetRadioAsync(WDR.RadioKind.WiFi);
        _wifiAvailable = wifi != null;
        WifiTile.IsChecked = wifi == true;
        WifiState.Text = wifi == true ? "Activé" : "Désactivé";

        var bt = await SystemToggles.GetRadioAsync(WDR.RadioKind.Bluetooth);
        _bluetoothAvailable = bt != null;
        BluetoothTile.IsChecked = bt == true;
        BluetoothState.Text = bt == true ? "Activé" : "Désactivé";
        ArrangeTiles();
        Refit();
    }

    private async Task RefreshSlowPartsAsync()
    {
        await RefreshRadiosAsync();

        if (_brightnessSupported == true)
        {
            var b = await Task.Run(() => BrightnessService.Get());
            if (b != null) SetSlider(BrightnessSlider, BrightnessValue, b.Value);
        }
    }

    private void UpdateDark()
    {
        bool dark = SystemToggles.IsDarkMode();
        DarkTile.IsChecked = dark;
        DarkState.Text = dark ? "Activé" : "Désactivé";
    }

    private void UpdateNetwork()
    {
        var c = SystemToggles.ActiveConnection();
        NetTile.IsChecked = c != null;
        NetState.Text = c ?? "Hors ligne";
        ArrangeTiles();
        NetGlyph.Text = c == "Wi-Fi" ? "" : c == "Ethernet" ? "" : "";
    }



    // ============================================================ Tuiles
    private void Net_Click(object sender, RoutedEventArgs e)
    {
        UpdateNetwork(); // garde l'état réel (le clic ouvre seulement les paramètres)
        OpenAndClose(NetTile.Tag as string);
    }

    private async void Wifi_Click(object sender, RoutedEventArgs e) =>
        await SetRadio(WifiTile, WifiState, WDR.RadioKind.WiFi, _wifiAvailable);

    private async void Bluetooth_Click(object sender, RoutedEventArgs e) =>
        await SetRadio(BluetoothTile, BluetoothState, WDR.RadioKind.Bluetooth, _bluetoothAvailable);

    private async Task SetRadio(ToggleButton tile, TextBlock state, WDR.RadioKind kind, bool available)
    {
        bool wanted = tile.IsChecked == true;
        if (!available)
        {
            // Pas de carte (PC en Ethernet, par ex.) : on ouvre les paramètres correspondants
            tile.IsChecked = false;
            OpenAndClose(tile.Tag as string);
            return;
        }
        state.Text = wanted ? "Activation…" : "Désactivation…";
        if (await SystemToggles.SetRadioAsync(kind, wanted))
        {
            state.Text = wanted ? "Activé" : "Désactivé";
        }
        else
        {
            tile.IsChecked = !wanted;
            state.Text = !wanted ? "Activé" : "Désactivé";
            OpenAndClose(tile.Tag as string);
        }
    }

    private void Dark_Click(object sender, RoutedEventArgs e)
    {
        bool dark = DarkTile.IsChecked == true;
        DarkState.Text = dark ? "Activé" : "Désactivé";
        SystemToggles.SetDarkMode(dark);
        // Les couleurs de newback suivent via l'événement de changement de thème de Windows.
    }

    private void Battery_Click(object sender, RoutedEventArgs e)
    {
        UpdateBattery(); // pas d'API publique pour l'économiseur : on ouvre la page
        OpenAndClose(BatteryTile.Tag as string);
    }

    private void Link_Click(object sender, RoutedEventArgs e) => OpenAndClose((sender as FrameworkElement)?.Tag as string);

    private void Tile_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        OpenAndClose((sender as FrameworkElement)?.Tag as string);
    }

    private void Project_Click(object sender, RoutedEventArgs e)
    {
        HideMenu();
        // Win + P : volet « Projeter » de Windows (marqué pour que nos hooks l'ignorent)
        var inputs = new[]
        {
            Native.Key(Native.VK_LWIN, false, InputHooks.Marker, extended: true), Native.Key(0x50, false, InputHooks.Marker),
            Native.Key(0x50, true, InputHooks.Marker), Native.Key(Native.VK_LWIN, true, InputHooks.Marker, extended: true),
        };
        Dispatcher.InvokeAsync(() => Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Native.INPUT>()),
            DispatcherPriority.Background);
    }

    private void LightStartSettings_Click(object sender, RoutedEventArgs e)
    {
        HideMenu();
        CurrentApp.OpenSettings();
    }

    private void OpenAndClose(string? target)
    {
        if (string.IsNullOrEmpty(target)) return;
        HideMenu();
        Shell.Open(target);
    }

    // ============================================================ Curseurs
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
        Motion.Fade(VolumeSlider, muted ? 0.45 : 1); // coupé : la barre s'éteint
    }

    private void UpdateBattery()
    {
        var b = SystemToggles.Battery();
        BatteryTile.Visibility = b == null ? Visibility.Collapsed : Visibility.Visible;
        BatteryTile.IsChecked = SystemToggles.EnergySaver() == true; // allumée = économiseur actif
        ArrangeTiles();
        if (b == null) return;
        var (p, charging) = b.Value;
        BatteryState.Text = charging ? $"{p} %, en charge" : $"{p} %";
        BatteryGlyph.Text = charging ? "" : p switch
        {
            < 10 => "", < 30 => "", < 50 => "", < 70 => "", < 90 => "", _ => ""
        };
    }

    private void SetSlider(Slider slider, TextBlock label, int value)
    {
        _updating = true;
        slider.Value = value;
        label.Text = $"{value} %";
        _updating = false;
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

    private void Brightness_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (BrightnessValue == null) return;
        BrightnessValue.Text = $"{(int)e.NewValue} %";
        if (_updating) return;
        BrightnessService.Set((int)e.NewValue);
    }
}
