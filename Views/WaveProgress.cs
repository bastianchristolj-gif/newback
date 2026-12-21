using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace LightStart;

/// <summary>
/// Barre de progression « vague » : la partie lue ondule et défile pendant la lecture,
/// s'aplatit en douceur à la pause, et la partie restante est une ligne fine.
/// Cliquer / glisser pour avancer ou reculer. L'animation ne tourne que si la barre est visible.
/// </summary>
public sealed class WaveProgress : FrameworkElement
{
    // ---------------------------------------------------------------- Propriétés
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(WaveProgress),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender,
            (d, e) => ((WaveProgress)d).OnValueChanged((double)e.NewValue)));

    public static readonly DependencyProperty IsPlayingProperty = DependencyProperty.Register(
        nameof(IsPlaying), typeof(bool), typeof(WaveProgress),
        new PropertyMetadata(false, (d, _) => ((WaveProgress)d).UpdateLoop()));

    public static readonly DependencyProperty DurationSecondsProperty = DependencyProperty.Register(
        nameof(DurationSeconds), typeof(double), typeof(WaveProgress), new PropertyMetadata(0.0));

    public static readonly DependencyProperty WaveBrushProperty = DependencyProperty.Register(
        nameof(WaveBrush), typeof(Brush), typeof(WaveProgress),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(WaveProgress),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)),
            FrameworkPropertyMetadataOptions.AffectsRender));

    // Apparence réglable (valeurs par défaut = lecteur du centre de contrôle)
    public static readonly DependencyProperty StrokeWidthProperty = DependencyProperty.Register(
        nameof(StrokeWidth), typeof(double), typeof(WaveProgress), new FrameworkPropertyMetadata(3.2, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty WaveLengthProperty = DependencyProperty.Register(
        nameof(WaveLength), typeof(double), typeof(WaveProgress), new FrameworkPropertyMetadata(22.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty AmplitudeProperty = DependencyProperty.Register(
        nameof(Amplitude), typeof(double), typeof(WaveProgress), new FrameworkPropertyMetadata(3.4, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ShowThumbProperty = DependencyProperty.Register(
        nameof(ShowThumb), typeof(bool), typeof(WaveProgress), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public double StrokeWidth { get => (double)GetValue(StrokeWidthProperty); set => SetValue(StrokeWidthProperty, value); }
    public double WaveLength { get => (double)GetValue(WaveLengthProperty); set => SetValue(WaveLengthProperty, value); }
    public double Amplitude { get => (double)GetValue(AmplitudeProperty); set => SetValue(AmplitudeProperty, value); }
    /// <summary>Petite barre verticale au point de lecture (sinon : simple espace entre vague et reste).</summary>
    public bool ShowThumb { get => (bool)GetValue(ShowThumbProperty); set => SetValue(ShowThumbProperty, value); }

    /// <summary>Progression entre 0 et 1.</summary>
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public bool IsPlaying { get => (bool)GetValue(IsPlayingProperty); set => SetValue(IsPlayingProperty, value); }
    /// <summary>Durée du morceau, pour faire avancer la barre en continu entre deux mises à jour.</summary>
    public double DurationSeconds { get => (double)GetValue(DurationSecondsProperty); set => SetValue(DurationSecondsProperty, value); }
    public Brush WaveBrush { get => (Brush)GetValue(WaveBrushProperty); set => SetValue(WaveBrushProperty, value); }
    public Brush TrackBrush { get => (Brush)GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }

    /// <summary>Relâchement après un clic/glisser : nouvelle position (0-1).</summary>
    public event Action<double>? SeekRequested;
    /// <summary>Pendant le glisser : position survolée (0-1), pour afficher le temps.</summary>
    public event Action<double>? Dragging;

    // ---------------------------------------------------------------- État
    private double Stroke => StrokeWidth;

    private double _display;    // position affichée (avance en continu)
    private double _behind;     // écart avec la vraie position, rattrapé en douceur
    private double _phase;      // défilement de la vague
    private double _amp;        // 0 = ligne droite, 1 = vague complète
    private bool _dragging, _hover, _hooked;
    private TimeSpan _lastFrame;

    public WaveProgress()
    {
        Cursor = Cursors.Hand;
        Focusable = false;
        SnapsToDevicePixels = false;
        IsVisibleChanged += (_, _) => UpdateLoop();
        Unloaded += (_, _) => Unhook();
    }

    protected override Size MeasureOverride(Size available) =>
        new(double.IsInfinity(available.Width) ? 100 : available.Width, 24);

    private void OnValueChanged(double v)
    {
        if (_dragging) return;
        v = Math.Clamp(v, 0, 1);
        // En lecture, l'écart est rattrapé en glissant ; à l'arrêt ou caché, on se cale tout de suite
        if (_hooked && IsPlaying) _behind = v - _display;
        else { _display = v; _behind = 0; InvalidateVisual(); }
    }

    // ---------------------------------------------------------------- Animation
    private void UpdateLoop()
    {
        bool needed = IsVisible && (IsPlaying || _amp > 0.01);
        if (needed && !_hooked)
        {
            _hooked = true;
            _lastFrame = TimeSpan.Zero;
            CompositionTarget.Rendering += OnFrame;
        }
        else if (!needed) Unhook();
    }

    private void Unhook()
    {
        if (!_hooked) return;
        _hooked = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _lastFrame) return;
        // 30 images par seconde suffisent pour une vague lente : deux fois moins de dessin
        if (_lastFrame != TimeSpan.Zero && (now - _lastFrame).TotalMilliseconds < 30) return;
        double dt = _lastFrame == TimeSpan.Zero ? 0 : Math.Min(0.1, (now - _lastFrame).TotalSeconds);
        _lastFrame = now;

        double target = IsPlaying ? 1 : 0;
        _amp += (target - _amp) * Math.Min(1, dt * 5);   // la vague apparaît / s'aplatit en douceur
        if (IsPlaying)
        {
            _phase += dt * Math.PI * 2 * 0.9;              // ~0,9 ondulation par seconde
            if (!_dragging && DurationSeconds > 0)
            {
                double catchUp = _behind * (1 - Math.Exp(-dt * 10));
                _behind -= catchUp;
                _display = Math.Clamp(_display + dt / DurationSeconds + catchUp, 0, 1);
            }
        }

        InvalidateVisual();
        if (!IsPlaying && _amp < 0.01)
        {
            _amp = 0;
            Unhook();
        }
    }

    // ---------------------------------------------------------------- Dessin
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 8) return;
        double cy = h / 2;
        double left = Stroke, right = w - Stroke;
        double px = left + (right - left) * Math.Clamp(_display, 0, 1);

        // Zone de clic sur toute la hauteur
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));

        // Reste : ligne droite (après un petit espace)
        double gap = ShowThumb ? 6 : Stroke + 4;
        var trackPen = new Pen(TrackBrush, Stroke * 0.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (right - (px + gap) > 0)
            dc.DrawLine(trackPen, new Point(px + gap, cy), new Point(right, cy));

        // Partie lue : vague
        var wavePen = new Pen(WaveBrush, Stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        if (px - left > 1)
        {
            double amp = Amplitude * _amp, wl = Math.Max(4, WaveLength);
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(new Point(left, cy + amp * Math.Sin(_phase)), false, false);
                for (double x = left + 1.5; x < px; x += 1.5)
                {
                    // la vague s'atténue juste avant le curseur pour s'y raccorder proprement
                    double fade = Math.Min(1, (px - x) / 8);
                    ctx.LineTo(new Point(x, cy + amp * fade * Math.Sin((x - left) / wl * Math.PI * 2 + _phase)), true, true);
                }
                ctx.LineTo(new Point(px, cy), true, true);
            }
            geo.Freeze();
            dc.DrawGeometry(null, wavePen, geo);
        }

        // Curseur : petite barre verticale arrondie
        if (!ShowThumb && !_hover && !_dragging) return;
        double th = _hover || _dragging ? 18 : 14, tw = _hover || _dragging ? 5 : 4;
        dc.DrawRoundedRectangle(WaveBrush, null, new Rect(px - tw / 2, cy - th / 2, tw, th), tw / 2, tw / 2);
    }

    // ---------------------------------------------------------------- Souris
    private double Fraction(MouseEventArgs e)
    {
        double w = ActualWidth - Stroke * 2;
        return w <= 0 ? 0 : Math.Clamp((e.GetPosition(this).X - Stroke) / w, 0, 1);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (DurationSeconds <= 0) return;
        CaptureMouse();
        _dragging = true;
        _behind = 0;
        _display = Fraction(e);
        Dragging?.Invoke(_display);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!_dragging) return;
        _display = Fraction(e);
        Dragging?.Invoke(_display);
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ReleaseMouseCapture();
        SeekRequested?.Invoke(_display);
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        _dragging = false;
        base.OnLostMouseCapture(e);
    }

    protected override void OnMouseEnter(MouseEventArgs e) { _hover = true; InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { _hover = false; InvalidateVisual(); }
}
