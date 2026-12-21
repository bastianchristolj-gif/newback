using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media.Animation;

namespace LightStart;

/// <summary>
/// Tous les mouvements de newback passent par ici, pour qu'ils se ressemblent :
///  • un ressort plutôt qu'une durée fixe : départ net, arrivée douce ;
///  • toujours depuis la position affichée : une animation coupée en route ne saute jamais ;
///  • la vitesse en cours est gardée quand la cible change ;
///  • la fin d'une animation remplacée est ignorée (elle ne peut plus cacher ce qui vient de réapparaître) ;
///  • réglage « Animations » coupé dans newback : plus de déplacements, seulement des fondus.
/// </summary>
internal static class Motion
{
    /// <summary>Petits éléments (points, vignettes, étiquettes), en secondes.</summary>
    public const double Fast = 0.25;
    /// <summary>Panneaux, pages, cartes.</summary>
    public const double Normal = 0.35;

    internal static bool? ReducedForTests;
    /// <summary>Suit le réglage de newback, pas celui de Windows : beaucoup de PC ont les effets de Windows coupés.</summary>
    public static bool Reduced => ReducedForTests ?? !App.Settings.Animations;

    private sealed class Track
    {
        public long Start;
        public double From, To, Delay, Seconds;
        public SpringEase? Spring;
    }

    private static readonly ConditionalWeakTable<DependencyObject, Dictionary<DependencyProperty, Track>> Tracks = new();

    private static readonly IEasingFunction FadeEase = Freeze(new CubicEase { EasingMode = EasingMode.EaseOut });

    private static IEasingFunction Freeze(EasingFunctionBase e)
    {
        e.Freeze();
        return e;
    }

    /// <summary>Déplace, agrandit ou tourne avec un ressort. <paramref name="damping"/> : 1 = aucun rebond.</summary>
    public static void To(IAnimatable target, DependencyProperty property, double to, double response = Normal,
        double damping = 1, double delayMs = 0, double? from = null, Action? done = null)
    {
        var d = (DependencyObject)target;
        double start = from ?? (double)d.GetValue(property);
        if (Reduced || double.IsNaN(start) || (from == null && Math.Abs(to - start) < 0.0001))
        {
            Tracks.GetOrCreateValue(d).Remove(property);
            target.BeginAnimation(property, null);
            d.SetValue(property, to);
            done?.Invoke();
            return;
        }

        double omega = 2 * Math.PI / response;
        double velocity = from == null ? VelocityOf(d, property) : 0;
        double relative = Math.Abs(to - start) < 0.0001 ? 0 : Math.Clamp(velocity / (to - start), -2 * omega, 2 * omega);
        var spring = new SpringEase(response, damping, relative);
        spring.Freeze();
        Run(target, property, start, to, spring.Seconds, delayMs, spring, spring, done);
    }

    /// <summary>Fondu, depuis l'opacité affichée. Gardé même quand les animations sont coupées.</summary>
    public static void Fade(IAnimatable target, double to, double ms = 180, double delayMs = 0, double? from = null, Action? done = null)
    {
        double start = from ?? (double)((DependencyObject)target).GetValue(UIElement.OpacityProperty);
        Run(target, UIElement.OpacityProperty, start, to, ms / 1000, delayMs, FadeEase, null, done);
    }

    private static void Run(IAnimatable target, DependencyProperty property, double from, double to, double seconds,
        double delayMs, IEasingFunction ease, SpringEase? spring, Action? done)
    {
        var d = (DependencyObject)target;
        var track = new Track
        {
            Start = Stopwatch.GetTimestamp(), From = from, To = to, Delay = delayMs / 1000, Seconds = seconds, Spring = spring,
        };
        var tracks = Tracks.GetOrCreateValue(d);
        tracks[property] = track;
        d.SetValue(property, from); // valeur montrée pendant le délai
        var a = new DoubleAnimation(from, to, TimeSpan.FromSeconds(seconds))
        {
            BeginTime = TimeSpan.FromMilliseconds(delayMs), EasingFunction = ease,
        };
        if (done != null)
            a.Completed += (_, _) => { if (tracks.TryGetValue(property, out var now) && now == track) done(); };
        target.BeginAnimation(property, a);
    }

    /// <summary>Vitesse actuelle (unités par seconde) du ressort en cours, 0 s'il n'y en a pas.</summary>
    internal static double VelocityOf(DependencyObject d, DependencyProperty property)
    {
        if (!Tracks.TryGetValue(d, out var tracks) || !tracks.TryGetValue(property, out var t) || t.Spring == null) return 0;
        double elapsed = Stopwatch.GetElapsedTime(t.Start).TotalSeconds - t.Delay;
        if (elapsed <= 0 || elapsed >= t.Seconds) return 0;
        const double dt = 0.001;
        return (t.Spring.At(elapsed + dt) - t.Spring.At(elapsed)) / dt * (t.To - t.From);
    }
}

/// <summary>Ressort amorti, réglé comme chez Apple : « réponse » (secondes) et « amortissement » (1 = sans rebond).</summary>
internal sealed class SpringEase : EasingFunctionBase
{
    private double _omega, _damping, _velocity;

    public SpringEase() : this(Motion.Normal, 1, 0) { }

    /// <param name="response">Rapidité, en secondes.</param>
    /// <param name="damping">1 = sans rebond.</param>
    /// <param name="velocity">Vitesse de départ, en trajets par seconde.</param>
    public SpringEase(double response, double damping, double velocity)
    {
        EasingMode = EasingMode.EaseIn; // la courbe est utilisée telle quelle
        _omega = 2 * Math.PI / response;
        _damping = Math.Clamp(damping, 0.2, 1);
        _velocity = velocity;
        Seconds = 12 / (_omega * _damping); // l'écart restant est alors invisible
    }

    public double Seconds { get; private set; }

    /// <summary>Part du trajet faite après <paramref name="t"/> secondes (0 → 1).</summary>
    public double At(double t)
    {
        if (t <= 0) return 0;
        if (t >= Seconds) return 1;
        double decay = Math.Exp(-_damping * _omega * t);
        if (_damping > 0.999) return 1 - (1 + (_omega - _velocity) * t) * decay;
        double wd = _omega * Math.Sqrt(1 - _damping * _damping);
        return 1 - decay * (Math.Cos(wd * t) + (_damping * _omega - _velocity) / wd * Math.Sin(wd * t));
    }

    protected override double EaseInCore(double normalizedTime) => At(normalizedTime * Seconds);

    protected override Freezable CreateInstanceCore() => new SpringEase();

    protected override void CloneCore(Freezable source) { base.CloneCore(source); Copy(source); }
    protected override void CloneCurrentValueCore(Freezable source) { base.CloneCurrentValueCore(source); Copy(source); }
    protected override void GetAsFrozenCore(Freezable source) { base.GetAsFrozenCore(source); Copy(source); }
    protected override void GetCurrentValueAsFrozenCore(Freezable source) { base.GetCurrentValueAsFrozenCore(source); Copy(source); }

    private void Copy(Freezable source)
    {
        var s = (SpringEase)source;
        (_omega, _damping, _velocity, Seconds) = (s._omega, s._damping, s._velocity, s.Seconds);
    }
}
