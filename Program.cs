using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace LightStart;

/// <summary>
/// Point d'entrée. Les petits modes (--quit, --guardian) sont traités ici, avant de charger l'interface :
/// le gardien reste ainsi très léger.
/// </summary>
internal static class Program
{
    internal const string MutexName = @"Local\LightStart.SingleInstance", QuitName = @"Local\LightStart.Quit";

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 0 && args[0].Equals("--quit", StringComparison.OrdinalIgnoreCase)) return QuitRunning();
        if (args.Length == 2 && args[0] == "--guardian" && uint.TryParse(args[1], out uint pid)) return Guard(pid);
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }

    /// <summary>
    /// « newback.exe --quit » (utilisé par l'installateur) : ferme proprement l'instance en cours et attend
    /// qu'elle soit partie. La barre de Windows est réaffichée dans tous les cas.
    /// </summary>
    private static int QuitRunning()
    {
        try
        {
            using (var ev = EventWaitHandle.OpenExisting(QuitName)) ev.Set();
            for (int i = 0; i < 50 && Mutex.TryOpenExisting(MutexName, out var m); i++)
            {
                m.Dispose();
                Thread.Sleep(100);
            }
        }
        catch
        {
            // aucune instance en cours
        }
        NativeTaskbar.Show();
        return 0;
    }

    // ------------------------------------------------------------------ Gardien
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr handle, uint ms);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(IntPtr process, out uint code);
    [DllImport("kernel32.dll")] private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);

    /// <summary>Lance le gardien de ce processus.</summary>
    public static void StartGuardian()
    {
        try
        {
            if (Environment.ProcessPath is { } exe)
                Process.Start(new ProcessStartInfo(exe, $"--guardian {Environment.ProcessId}") { UseShellExecute = false })?.Dispose();
        }
        catch
        {
            // sans gardien, newback marche quand même
        }
    }

    /// <summary>
    /// Attend la fin de newback. Fermé de force ou planté, il n'a pas pu remettre la barre de Windows : on le fait ici.
    /// Après un plantage (pas après un arrêt voulu), newback est relancé, sauf s'il plante dès le démarrage.
    /// </summary>
    internal static int Guard(uint pid)
    {
        var p = OpenProcess(0x00100000 /* SYNCHRONIZE */ | 0x1000 /* QUERY_LIMITED */, false, pid);
        long started = Environment.TickCount64;
        uint code = 1;
        if (p != IntPtr.Zero)
        {
            SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, new IntPtr(-1), new IntPtr(-1));
            WaitForSingleObject(p, 0xFFFFFFFF);
            GetExitCodeProcess(p, out code);
        }
        // Une autre instance a peut-être déjà pris le relais : elle gère elle-même la barre
        if (Mutex.TryOpenExisting(MutexName, out var other)) { other.Dispose(); return 0; }
        NativeTaskbar.Show();
        if (!ShouldRestart(code, Environment.TickCount64 - started)) return 0;
        InputHooks.Log($"newback s'est arrêté tout seul (0x{code:X8}) : relancé");
        try { Process.Start(Environment.ProcessPath!)?.Dispose(); } catch { }
        return 0;
    }

    /// <summary>0 = quitté normalement, 1 = arrêté par le Gestionnaire des tâches, le reste = plantage.</summary>
    internal static bool ShouldRestart(uint exitCode, long livedMs) => exitCode is not (0 or 1) && livedMs > 60_000;
}