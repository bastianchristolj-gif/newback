using System;
using System.Windows.Threading;

namespace LightStart;

/// <summary>
/// Minuteur « Concentration » de newback : compte à rebours affiché dans la fenêtre de l'horloge
/// et dans la barre ; à la fin, un son et une notification.
/// </summary>
internal static class FocusTimer
{
    private static readonly DispatcherTimer Tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private static DateTime _end;

    /// <summary>Durée choisie (minutes).</summary>
    public static int Minutes { get; set; } = 30;
    public static bool Running { get; private set; }
    public static TimeSpan Remaining => Running ? (_end - DateTime.Now) : TimeSpan.FromMinutes(Minutes);

    /// <summary>Chaque seconde pendant la session, et au début / à la fin.</summary>
    public static event Action? Changed;

    static FocusTimer()
    {
        Tick.Tick += (_, _) =>
        {
            if (DateTime.Now >= _end)
            {
                Stop();
                System.Media.SystemSounds.Asterisk.Play();
                ((App)System.Windows.Application.Current).Notify("Session de concentration terminée",
                    $"{Minutes} minutes de concentration : bravo ! Faites une pause.");
                return;
            }
            Changed?.Invoke();
        };
    }

    public static void Start()
    {
        _end = DateTime.Now.AddMinutes(Minutes);
        Running = true;
        Tick.Start();
        Changed?.Invoke();
    }

    public static void Stop()
    {
        Running = false;
        Tick.Stop();
        Changed?.Invoke();
    }

    public static string Format(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"mm\:ss");
}
