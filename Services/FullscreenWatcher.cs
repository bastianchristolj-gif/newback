using System;
using System.Windows.Threading;

namespace LightStart;

/// <summary>
/// Prévient (sur le fil de l'interface) quand une fenêtre peut être passée en plein écran ou en être sortie :
/// changement de fenêtre au premier plan, ou fenêtre au premier plan redimensionnée (vidéo, F11, jeu).
/// Basé sur les événements de Windows : rien ne tourne en boucle. Partagé par la barre et l'île.
/// </summary>
internal static class FullscreenWatcher
{
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003, EVENT_OBJECT_LOCATIONCHANGE = 0x800B;

    private static Action? _changed;
    private static IntPtr _fgHook, _sizeHook;
    private static Native.WinEventDelegate? _fgProc, _sizeProc;
    private static DispatcherTimer? _soon;

    /// <summary>Abonnement : les crochets Windows ne sont posés que tant que quelqu'un écoute.</summary>
    public static event Action Changed
    {
        add
        {
            _changed += value;
            Hook();
        }
        remove
        {
            _changed -= value;
            if (_changed == null) Unhook();
        }
    }

    private static void Hook()
    {
        if (_fgHook != IntPtr.Zero) return;
        // 80 ms : regroupe les redimensionnements successifs et ignore les calques qui ne font que passer
        _soon ??= new DispatcherTimer(TimeSpan.FromMilliseconds(80), DispatcherPriority.Send, (_, _) =>
        {
            _soon!.Stop();
            _changed?.Invoke();
        }, Dispatcher.CurrentDispatcher);
        _fgProc = (_, _, _, _, _, _, _) => Soon();
        _sizeProc = (_, _, hwnd, idObject, idChild, _, _) =>
        {
            if (idObject != 0 || idChild != 0 || hwnd != Native.GetForegroundWindow()) return;
            Soon();
        };
        // hors contexte : rappelés sur ce fil (celui de l'interface), sans rien injecter dans les autres processus
        _fgHook = Native.SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _fgProc, 0, 0, 0);
        _sizeHook = Native.SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero, _sizeProc, 0, 0, 0);
    }

    private static void Soon()
    {
        _soon?.Stop();
        _soon?.Start();
    }

    private static void Unhook()
    {
        if (_fgHook != IntPtr.Zero) Native.UnhookWinEvent(_fgHook);
        if (_sizeHook != IntPtr.Zero) Native.UnhookWinEvent(_sizeHook);
        _fgHook = _sizeHook = IntPtr.Zero;
        _fgProc = _sizeProc = null;
        _soon?.Stop();
    }
}
