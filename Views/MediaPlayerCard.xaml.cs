using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace LightStart;

/// <summary>
/// Lecteur multimédia (pochette, titre, vague de progression, commandes, changement de lecteur).
/// Partagé par le centre de contrôle et la fenêtre du widget de la barre des tâches.
/// Start() / Stop() : la mise à jour ne tourne que quand le lecteur est affiché.
/// </summary>
public partial class MediaPlayerCard : UserControl
{
    private readonly DispatcherTimer _mediaTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private bool _seeking, _mediaBusy;

    private static App CurrentApp => (App)Application.Current;
    private static Duration Ms(double ms) => new(TimeSpan.FromMilliseconds(ms));

    public MediaPlayerCard()
    {
        InitializeComponent();
        Wave.Dragging += f =>
        {
            _seeking = true;
            PositionText.Text = Format(TimeSpan.FromSeconds(f * Wave.DurationSeconds));
        };
        Wave.SeekRequested += async f =>
        {
            await MediaService.SeekAsync(TimeSpan.FromSeconds(f * Wave.DurationSeconds));
            await Task.Delay(250);
            _seeking = false;
            await RefreshMediaAsync();
        };
        _mediaTimer.Tick += async (_, _) => await RefreshMediaAsync();
        CardRoot.SizeChanged += (_, _) =>
            CardRoot.Clip = new RectangleGeometry(new Rect(0, 0, CardRoot.ActualWidth, CardRoot.ActualHeight), 16, 16);
    }

    /// <summary>Cache la carte quand rien ne joue (centre de contrôle).</summary>
    public bool HideWhenEmpty { get; set; }

    /// <summary>Version agrandie (fenêtre du widget) : pochette et titre plus grands.</summary>
    public void UseLargeLayout()
    {
        CoverHost.Width = CoverHost.Height = 96;
        MediaTitle.FontSize = 16;
        MediaTitle.MaxHeight = 44;
        MediaTitle.LineHeight = 22;
        MediaArtist.FontSize = 13;
    }

    /// <summary>
    /// Charge le morceau en cours AVANT l'affichage du panneau (au plus <paramref name="timeoutMs"/> ms) :
    /// la première ouverture montre directement le bon contenu, à la bonne taille, sans saut.
    /// </summary>
    public async Task PreloadAsync(int timeoutMs)
    {
        try
        {
            var get = MediaService.GetAsync();
            if (await Task.WhenAny(get, Task.Delay(timeoutMs)) == get) ShowMedia(await get);
        }
        catch
        {
            // le minuteur s'en chargera après l'ouverture
        }
    }

    public void Start()
    {
        _ = RefreshMediaAsync();
        _mediaTimer.Start();
    }

    public void Stop()
    {
        _mediaTimer.Stop();
        _seeking = false;
    }

    // ============================================================ Lecteur multimédia
    private async Task RefreshMediaAsync()
    {
        if (_mediaBusy) return; // évite les appels qui se chevauchent
        _mediaBusy = true;
        try
        {
            var m = await MediaService.GetAsync();
            ShowMedia(m);
        }
        finally
        {
            _mediaBusy = false;
        }
    }

    internal void ShowMedia(MediaInfo? m)
    {
        Visibility = m == null && HideWhenEmpty ? Visibility.Collapsed : Visibility.Visible;
        MediaArtist.Visibility = m != null && string.IsNullOrWhiteSpace(m.Artist) ? Visibility.Collapsed : Visibility.Visible;
        if (m == null)
        {
            MediaApp.Text = "Lecteur multimédia";
            MediaAppIcon.Source = null;
            MediaAppIcon.Visibility = Visibility.Collapsed;
            MediaTitle.Text = "Aucune lecture en cours";
            MediaArtist.Text = "Lancez une musique ou une vidéo";
            CoverBox.Visibility = Visibility.Collapsed;
            CoverBrush.ImageSource = ArtBackdropBrush.ImageSource = null;
            ArtBackdrop.BeginAnimation(OpacityProperty, null);
            ArtTint.BeginAnimation(OpacityProperty, null);
            ArtBackdrop.Opacity = ArtTint.Opacity = 0;
            TimelinePanel.Visibility = Visibility.Collapsed;
            Wave.IsPlaying = false;
            SessionNav.Visibility = Visibility.Collapsed;
            PlayGlyph.Text = "";
            PrevButton.IsEnabled = NextButton.IsEnabled = PlayButton.IsEnabled = false;
            ShuffleButton.Visibility = RepeatButton.Visibility = Visibility.Hidden;
            return;
        }

        var app = FindApp(m.SourceApp);
        MediaApp.Text = app?.Name ?? FallbackAppName(m.SourceApp);
        MediaAppIcon.Source = app?.Icon;
        MediaAppIcon.Visibility = app?.Icon != null ? Visibility.Visible : Visibility.Collapsed;

        MediaTitle.Text = string.IsNullOrWhiteSpace(m.Title) ? "Lecture en cours" : m.Title;
        MediaArtist.Text = m.Artist;

        if (!ReferenceEquals(CoverBrush.ImageSource, m.Cover))
        {
            CoverBrush.ImageSource = m.Cover;
            ArtBackdropBrush.ImageSource = BlurredCover(m.Cover);
            CoverBox.Visibility = m.Cover != null ? Visibility.Visible : Visibility.Collapsed;
            Motion.Fade(ArtBackdrop, m.Cover != null ? 0.6 : 0, 400);
            ApplyCoverTint(m.CoverColor);
        }

        // Plusieurs lecteurs : flèches pour passer de l'un à l'autre
        SessionNav.Visibility = m.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        SessionCounter.Text = $"{m.Index + 1}/{m.Count}";

        // Progression
        bool hasTimeline = m.Duration > TimeSpan.Zero;
        TimelinePanel.Visibility = hasTimeline ? Visibility.Visible : Visibility.Collapsed;
        Wave.IsPlaying = m.Playing;
        if (hasTimeline && !_seeking)
        {
            Wave.DurationSeconds = m.Duration.TotalSeconds;
            Wave.Value = m.Position.TotalSeconds / m.Duration.TotalSeconds;
            Wave.IsHitTestVisible = m.CanSeek;
            PositionText.Text = Format(m.Position);
            DurationText.Text = Format(m.Duration);
        }

        PlayGlyph.Text = m.Playing ? "" : "";
        PlayButton.IsEnabled = true;

        // Aléatoire / répétition : affichés seulement si le lecteur les gère ; actifs = couleur d'accent
        bool spotify = MediaService.IsSpotify(m.SourceApp); // Spotify : raccourcis clavier en secours
        ShuffleButton.Visibility = m.Shuffle == null && !spotify ? Visibility.Hidden : Visibility.Visible;
        ShuffleGlyph.SetResourceReference(TextBlock.ForegroundProperty, m.Shuffle == true ? "AccentText" : "SubFg");
        RepeatButton.Visibility = m.Repeat == null && !spotify ? Visibility.Hidden : Visibility.Visible;
        RepeatGlyph.Text = m.Repeat == 1 ? "\uE8ED" : "\uE8EE";
        RepeatGlyph.SetResourceReference(TextBlock.ForegroundProperty, m.Repeat is 1 or 2 ? "AccentText" : "SubFg");
        RepeatButton.ToolTip = m.Repeat switch { 1 => "Répéter le morceau", 2 => "Répéter la liste", _ => "Répétition désactivée" };
        PrevButton.IsEnabled = m.CanPrevious;
        NextButton.IsEnabled = m.CanNext;
    }

    private static string Format(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    internal static AppEntry? FindApp(string aumid)
    {
        if (string.IsNullOrEmpty(aumid)) return null;
        var apps = CurrentApp.Apps;
        return apps.FirstOrDefault(a => string.Equals(a.ParsingName, aumid, StringComparison.OrdinalIgnoreCase))
               ?? apps.FirstOrDefault(a => a.ParsingName.EndsWith("\\" + aumid, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Nom lisible à partir de l'identifiant de l'appli (« Spotify.exe » → « Spotify »).</summary>
    internal static string FallbackAppName(string aumid)
    {
        if (string.IsNullOrEmpty(aumid)) return "Lecteur multimédia";
        var name = aumid.Split('!')[0];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        int us = name.IndexOf('_');
        if (us > 0) name = name[..us];
        int dot = name.LastIndexOf('.');
        if (dot > 0 && dot < name.Length - 1) name = name[(dot + 1)..];
        return name.Length > 0 ? char.ToUpper(name[0]) + name[1..] : "Lecteur multimédia";
    }

    private async void Prev_Click(object sender, RoutedEventArgs e) { await MediaService.PreviousAsync(); await Task.Delay(250); await RefreshMediaAsync(); }
    private async void Next_Click(object sender, RoutedEventArgs e) { await MediaService.NextAsync(); await Task.Delay(250); await RefreshMediaAsync(); }

    private async void Play_Click(object sender, RoutedEventArgs e)
    {
        // Retour visuel immédiat, puis état réel
        PlayGlyph.Text = PlayGlyph.Text == "" ? "" : "";
        await MediaService.PlayPauseAsync();
        await Task.Delay(250);
        await RefreshMediaAsync();
    }

    private async void Shuffle_Click(object sender, RoutedEventArgs e) { await MediaService.ToggleShuffleAsync(); await Task.Delay(150); await RefreshMediaAsync(); }
    private async void Repeat_Click(object sender, RoutedEventArgs e) { await MediaService.CycleRepeatAsync(); await Task.Delay(150); await RefreshMediaAsync(); }

    private async void PrevSession_Click(object sender, RoutedEventArgs e) => await SlideToSessionAsync(-1);
    private async void NextSession_Click(object sender, RoutedEventArgs e) => await SlideToSessionAsync(+1);

    private bool _switching;

    /// <summary>Changement de lecteur avec un glissement (même animation que la Dynamic Island).</summary>
    private async Task SlideToSessionAsync(int dir)
    {
        if (_switching) return;
        _switching = true;
        try
        {
            const double dist = 32;
            if (!Motion.Reduced) Motion.To(CardShift, TranslateTransform.XProperty, -dir * dist, Motion.Fast);
            Motion.Fade(CardContent, 0, 130);

            await Task.WhenAll(MediaService.SwitchAsync(dir), Task.Delay(140));
            MediaService.Invalidate();
            for (int i = 0; i < 15 && _mediaBusy; i++) await Task.Delay(20);
            await RefreshMediaAsync();

            Motion.To(CardShift, TranslateTransform.XProperty, 0, from: dir * dist);
            Motion.Fade(CardContent, 1, 200);
        }
        finally
        {
            _switching = false;
        }
    }

    /// <summary>
    /// Teinte le lecteur avec la couleur de la pochette : assombrie en thème sombre, éclaircie en thème clair,
    /// pour que le texte reste lisible.
    /// </summary>
    private void ApplyCoverTint(Color? color)
    {
        if (color is not { } c)
        {
            Motion.Fade(ArtTint, 0, 400);
            return;
        }
        bool light = Theme.StyleIsLight;
        Color Mix(Color a, Color b, double t) => Color.FromRgb(
            (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        var baseColor = light ? Mix(c, Colors.White, 0.55) : Mix(c, Colors.Black, 0.45);
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1), // de haut en bas : même couleur à gauche et à droite
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0xC0, baseColor.R, baseColor.G, baseColor.B), 0),
                new GradientStop(Color.FromArgb(0x70, baseColor.R, baseColor.G, baseColor.B), 0.6),
                new GradientStop(Color.FromArgb(0x30, baseColor.R, baseColor.G, baseColor.B), 1),
            },
        };
        brush.Freeze();
        ArtTint.Background = brush;
        Motion.Fade(ArtTint, 1, 400);
    }

    private ImageSource? _blurSource, _blurResult;

    /// <summary>Pochette réduite (48 px) et floutée une seule fois : le fond de la carte ne coûte plus rien à afficher.</summary>
    private ImageSource? BlurredCover(ImageSource? cover)
    {
        if (cover == null) return null;
        if (ReferenceEquals(cover, _blurSource)) return _blurResult;
        _blurSource = cover;
        try
        {
            if (cover is not System.Windows.Media.Imaging.BitmapSource bmp || bmp.PixelWidth == 0) return _blurResult = cover;
            double k = 48.0 / Math.Max(bmp.PixelWidth, bmp.PixelHeight);
            var small = new System.Windows.Media.Imaging.TransformedBitmap(bmp, new ScaleTransform(k, k));
            return _blurResult = MemoryTrimmer.Blur(small, radius: 5);
        }
        catch
        {
            return _blurResult = cover;
        }
    }
}
