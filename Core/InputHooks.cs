using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;

namespace LightStart;

/// <summary>
/// Hooks clavier/souris globaux (sur un thread dédié pour ne jamais ralentir la saisie).
/// - Touche Windows seule  : on masque le menu natif et on ouvre le nôtre.
/// - Clic sur le bouton Démarrer de la barre des tâches : idem.
/// Les raccourcis Win+X (Win+E, Win+R, Win+D…) continuent de fonctionner normalement.
/// </summary>
internal sealed class InputHooks : IDisposable
{
    internal static readonly IntPtr Marker = new(0x4C53_5452); // "LSTR" : identifie nos propres injections

    public event Action? StartRequested;
    public event Action? QuickSettingsRequested;
    /// <summary>Win + X : notre menu rapide remplace celui de Windows.</summary>
    public event Action? PowerMenuRequested;

    public enum NativeMenu { None, Start, QuickSettings }

    /// <summary>Un menu de Windows est passé au premier plan malgré tout (filet de sécurité).</summary>
    public event Action<NativeMenu, IntPtr>? NativeMenuOpened;

    /// <summary>Le bouton réseau/son a été identifié (classe|id UI Automation) : à mémoriser dans les réglages.</summary>
    public event Action<string>? QuickButtonLearned;

    /// <summary>Clic (gauche, droit ou milieu) n'importe où, non intercepté : sert à fermer les panneaux au clic extérieur.</summary>
    public event Action<int, int>? MouseDownAnywhere;
    /// <summary>Clic droit sur le bureau (x, y, liste des icônes) : le menu newback décide (icône → menu de Windows).</summary>
    public event Action<int, int, IntPtr>? DesktopRightClick;
    /// <summary>Remplacer le menu du clic droit sur le bureau.</summary>
    public bool InterceptDesktopMenu { get; set; }
    private bool _swallowRightUp;

    /// <summary>Identifiant appris précédemment (classe|id), fourni au démarrage depuis les réglages.</summary>
    public string? LearnedQuickButton { get; set; }

    /// <summary>
    /// Zone apprise par la position des clics (sans UI Automation) : distances en pixels depuis le bord droit
    /// de la barre des tâches (les icônes réseau/son y sont ancrées). Null = pas encore apprise.
    /// </summary>
    public (int Near, int Far)? LearnedZone { get; set; }

    /// <summary>La zone a changé : à mémoriser dans les réglages.</summary>
    public event Action<int, int>? ZoneLearned;

    private Native.POINT _lastDownPt;
    private long _lastDownTime;

    public volatile bool InterceptQuickSettings = true;

    /// <summary>false quand la barre newback remplace celle de Windows : plus de clics à intercepter dessus.</summary>
    public volatile bool BlockTaskbarClicks = true;
    private Native.RECT _quickRect;
    private AutomationElement? _quickElement;

    public volatile bool InterceptWinKey = true;
    public volatile bool InterceptStartButton = true;

    private readonly Native.LowLevelProc _kbProc;
    private readonly Native.LowLevelProc _msProc;
    private readonly Native.WinEventDelegate _winEventProc;
    private IntPtr _kbHook, _msHook, _winEventHook;
    private Thread? _thread;
    private uint _threadId;
    private Timer? _timer;
    private int _updating;

    private readonly KeyGate _keys = new();
    private bool _swallowMouseUp;

    private readonly object _rectLock = new();
    private Native.RECT _startRect;
    private AutomationElement? _startElement;

    /// <summary>Session verrouillée / déverrouillée : aucune touche n'est plus considérée comme enfoncée.</summary>
    public void ResetKeys() => _keys.Reset();

    public InputHooks()
    {
        _kbProc = KeyboardProc;
        _msProc = MouseProc;
        _winEventProc = WinEventProc;
    }

    public void Start()
    {
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _threadId = Native.GetCurrentThreadId();
            InstallHooks();

            // Filet de sécurité : si le menu natif arrive quand même au premier plan, on le referme.
            _winEventHook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero, _winEventProc, 0, 0, Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS);

            // Windows retire silencieusement un hook qui a été trop lent (pause GC, PC chargé…) :
            // on le réinstalle régulièrement.
            Native.SetTimer(IntPtr.Zero, IntPtr.Zero, 30_000, IntPtr.Zero);
            ready.Set();

            while (Native.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.message == Native.WM_TIMER && msg.hwnd == IntPtr.Zero)
                {
                    if (!_keys.WinDown) InstallHooks();
                    continue;
                }
                Native.TranslateMessage(ref msg);
                Native.DispatchMessage(ref msg);
            }

            if (_kbHook != IntPtr.Zero) Native.UnhookWindowsHookEx(_kbHook);
            if (_msHook != IntPtr.Zero) Native.UnhookWindowsHookEx(_msHook);
            if (_winEventHook != IntPtr.Zero) Native.UnhookWinEvent(_winEventHook);
        })
        {
            IsBackground = true,
            Name = "LightStart.Hooks",
            Priority = ThreadPriority.AboveNormal
        };
        _thread.Start();
        ready.Wait(2000);

        // La position du bouton Démarrer change (taskbar centrée, DPI, écran…) : on la rafraîchit.
        _timer = new Timer(_ => UpdateStartButtonRect(), null, 0, 3000);
    }

    /// <summary>(Ré)installe les hooks : le nouveau est posé avant de retirer l'ancien, sans trou.</summary>
    private void InstallHooks()
    {
        var hMod = Native.GetModuleHandle(null);
        var kb = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _kbProc, hMod, 0);
        var ms = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _msProc, hMod, 0);
        if (kb != IntPtr.Zero)
        {
            if (_kbHook != IntPtr.Zero) Native.UnhookWindowsHookEx(_kbHook);
            _kbHook = kb;
        }
        if (ms != IntPtr.Zero)
        {
            if (_msHook != IntPtr.Zero) Native.UnhookWindowsHookEx(_msHook);
            _msHook = ms;
        }
    }

    // ------------------------------------------------- Filet de sécurité
    private void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == IntPtr.Zero || idObject != 0) return;

        var kind = Classify(hwnd);
        if (kind == NativeMenu.Start && (InterceptWinKey || InterceptStartButton))
            NativeMenuOpened?.Invoke(NativeMenu.Start, hwnd);
        else if (kind == NativeMenu.QuickSettings && InterceptQuickSettings)
        {
            NativeMenuOpened?.Invoke(NativeMenu.QuickSettings, hwnd);
            Log("Paramètres rapides de Windows détectés → refermés");
            // Le clic qui l'a ouvert n'a pas été bloqué : on apprend quel élément de la barre des tâches c'était.
            if (Environment.TickCount64 - _lastDownTime < 2000)
            {
                var pt = _lastDownPt;
                LearnZone(pt);
                System.Threading.Tasks.Task.Run(() => LearnQuickButton(pt));
            }
        }
    }

    /// <summary>Reconnaît le menu Démarrer et les paramètres rapides de Windows (Windows 10/11, toutes langues courantes).</summary>
    private NativeMenu Classify(IntPtr hwnd)
    {
        var cls = new StringBuilder(128);
        Native.GetClassName(hwnd, cls, cls.Capacity);
        string c = cls.ToString();
        if (c != "Windows.UI.Core.CoreWindow" && c != "ControlCenterWindow" && c != "Xaml_WindowedPopupClass")
            return NativeMenu.None;

        Native.GetWindowThreadProcessId(hwnd, out uint pid);
        string proc = ProcessName(pid);

        if (proc.Equals("StartMenuExperienceHost", StringComparison.OrdinalIgnoreCase))
            return NativeMenu.Start;

        if (proc.Equals("ShellExperienceHost", StringComparison.OrdinalIgnoreCase) ||
            proc.Equals("ShellHost", StringComparison.OrdinalIgnoreCase))
        {
            if (c == "ControlCenterWindow") return NativeMenu.QuickSettings;
            var title = new StringBuilder(256);
            Native.GetWindowText(hwnd, title, title.Capacity);
            var t = title.ToString();
            foreach (var key in QuickSettingsTitles)
                if (t.Contains(key, StringComparison.OrdinalIgnoreCase)) return NativeMenu.QuickSettings;
        }
        return NativeMenu.None;
    }

    private static readonly string[] QuickSettingsTitles =
    {
        "Paramètres rapides", "Quick settings", "Control Center", "Centre de contrôle", "Schnelleinstellungen",
        "Configuración rápida", "Impostazioni rapide", "Configurações rápidas", "Snelle instellingen", "Action center",
    };

    private readonly System.Collections.Generic.Dictionary<uint, string> _procNames = new();

    private string ProcessName(uint pid)
    {
        if (pid == 0) return "";
        if (_procNames.TryGetValue(pid, out var n)) return n;
        try
        {
            using var p = Process.GetProcessById((int)pid);
            n = p.ProcessName;
        }
        catch
        {
            n = "";
        }
        if (_procNames.Count > 200) _procNames.Clear();
        _procNames[pid] = n;
        return n;
    }

    // ---------------------------------------------------------------- Clavier
    private IntPtr KeyboardProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (InterceptWinKey || InterceptQuickSettings))
        {
            var k = Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(lParam);
            if (k.dwExtraInfo != Marker)
            {
                bool down = (int)wParam is Native.WM_KEYDOWN or Native.WM_SYSKEYDOWN;
                static bool Held(int vk) => (Native.GetAsyncKeyState(vk) & 0x8000) != 0;
                _keys.WinKey = InterceptWinKey;
                _keys.QuickSettings = InterceptQuickSettings;
                var act = _keys.On(k.vkCode, down, Environment.TickCount64, Held(0x11), Held(0x10), Held(0x12),
                    Held(Native.VK_LWIN) || Held(Native.VK_RWIN));
                if (act.MaskWin)
                {
                    // Win ↓ … [masque ↓↑] … Win ↑  => Windows croit à un raccourci :
                    // le menu Démarrer natif ne s'ouvre pas.
                    var inputs = new[]
                    {
                        Native.Key(Native.VK_MASK, false, Marker),
                        Native.Key(Native.VK_MASK, true, Marker),
                        Native.Key((ushort)k.vkCode, true, Marker, extended: true),
                    };
                    Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Native.INPUT>());
                }
                switch (act.Open)
                {
                    case KeyGate.Panel.Start: StartRequested?.Invoke(); break;
                    case KeyGate.Panel.QuickSettings: QuickSettingsRequested?.Invoke(); break;
                    case KeyGate.Panel.PowerMenu: PowerMenuRequested?.Invoke(); break;
                }
                if (act.Swallow) return (IntPtr)1;
            }
        }
        return Native.CallNextHookEx(_kbHook, nCode, wParam, lParam);
    }

    // ----------------------------------------------------------------- Souris
    private IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = (int)wParam;
            if (msg == Native.WM_LBUTTONDOWN && BlockTaskbarClicks && (InterceptStartButton || InterceptQuickSettings))
            {
                var m = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam);
                _lastDownPt = m.pt;
                _lastDownTime = Environment.TickCount64;
                if ((m.flags & Native.LLMHF_INJECTED) == 0)
                {
                    Native.RECT start, qs;
                    lock (_rectLock) { start = _startRect; qs = _quickRect; }
                    if (InterceptStartButton && !start.IsEmpty && start.Contains(m.pt.X, m.pt.Y))
                    {
                        _swallowMouseUp = true;
                        StartRequested?.Invoke();
                        return (IntPtr)1;
                    }
                    if (InterceptQuickSettings && !qs.IsEmpty && qs.Contains(m.pt.X, m.pt.Y))
                    {
                        _swallowMouseUp = true;
                        QuickSettingsRequested?.Invoke();
                        return (IntPtr)1;
                    }
                }
            }
            else if (msg == Native.WM_LBUTTONUP && _swallowMouseUp)
            {
                _swallowMouseUp = false;
                return (IntPtr)1;
            }

            // Clic droit sur le bureau : le menu de Windows ne s'ouvre pas, newback affiche le sien
            if (msg == 0x0204 /* WM_RBUTTONDOWN */ && InterceptDesktopMenu)
            {
                var m = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam);
                if ((m.flags & Native.LLMHF_INJECTED) == 0)
                {
                    var list = Native.DesktopListAt(m.pt.X, m.pt.Y);
                    if (list != IntPtr.Zero)
                    {
                        _swallowRightUp = true;
                        MouseDownAnywhere?.Invoke(m.pt.X, m.pt.Y);
                        return (IntPtr)1;
                    }
                }
            }
            else if (msg == 0x0205 /* WM_RBUTTONUP */ && _swallowRightUp)
            {
                _swallowRightUp = false;
                var m = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam);
                var list = Native.DesktopListAt(m.pt.X, m.pt.Y);
                DesktopRightClick?.Invoke(m.pt.X, m.pt.Y, list);
                return (IntPtr)1;
            }

            // Clic non intercepté → les panneaux ouverts se ferment s'il est en dehors d'eux
            if (msg is Native.WM_LBUTTONDOWN or 0x0204 /* WM_RBUTTONDOWN */ or 0x0207 /* WM_MBUTTONDOWN */)
            {
                var m = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam);
                if ((m.flags & Native.LLMHF_INJECTED) == 0) MouseDownAnywhere?.Invoke(m.pt.X, m.pt.Y);
            }
        }
        return Native.CallNextHookEx(_msHook, nCode, wParam, lParam);
    }

    // ------------------------------------------------- Bouton Démarrer natif
    private void UpdateStartButtonRect()
    {
        if (!InterceptStartButton && !InterceptQuickSettings) return;
        if (Interlocked.Exchange(ref _updating, 1) == 1) return;
        try
        {
            var start = new Native.RECT();
            var quick = new Native.RECT();
            var tray = Native.FindWindow("Shell_TrayWnd", null);
            // barre de Windows cachée (remplacée par celle de newback) : rien à suivre, pas de UI Automation
            if (tray != IntPtr.Zero && !Native.IsWindowVisible(tray)) return;
            if (tray != IntPtr.Zero)
            {
                if (Environment.OSVersion.Version.Build >= 22000)
                {
                    // Windows 11 : boutons XAML, trouvés via UI Automation (élément mis en cache).
                    start = Bounds(ref _startElement, tray, AutomationElement.AutomationIdProperty, "StartButton");
                    // Bouton réseau / son / batterie qui ouvre les paramètres rapides
                    // 1. zone apprise par de vrais clics qui ont ouvert le panneau de Windows (le plus fiable)
                    quick = ZoneRect(tray);
                    // 2. sinon, recherche par UI Automation
                    if (quick.IsEmpty) quick = QuickSettingsBounds(tray);
                }
                else
                {
                    // Windows 10 : vraie fenêtre "Start" enfant de la barre des tâches.
                    var s = Native.FindWindowEx(tray, IntPtr.Zero, "Start", null);
                    if (s != IntPtr.Zero && Native.IsWindowVisible(s))
                        Native.GetWindowRect(s, out start);
                }
            }
            else
            {
                _startElement = _quickElement = null;
            }
            lock (_rectLock)
            {
                _startRect = start;
                _quickRect = quick;
            }
        }
        catch
        {
            // jamais bloquant
        }
        finally
        {
            Interlocked.Exchange(ref _updating, 0);
        }
    }

    /// <summary>
    /// Bouton réseau / son / batterie. Son nom interne change selon les versions de Windows 11 :
    /// on essaie plusieurs identifiants connus.
    /// </summary>
    private long _nextQuickSearch;

    private Native.RECT QuickSettingsBounds(IntPtr tray)
    {
        // La recherche complète est coûteuse : si rien n'a été trouvé, on ne réessaie que toutes les 10 s.
        if (_quickElement == null && Environment.TickCount64 < _nextQuickSearch) return default;
        _nextQuickSearch = Environment.TickCount64 + 10_000;

        // 1. Élément appris lors d'un clic précédent (le plus fiable)
        var learned = LearnedQuickButton?.Split('|');
        if (learned is { Length: 2 } && (learned[0].Length > 0 || learned[1].Length > 0))
        {
            Condition cond = learned[1].Length > 0
                ? new AndCondition(new PropertyCondition(AutomationElement.ClassNameProperty, learned[0]),
                                   new PropertyCondition(AutomationElement.AutomationIdProperty, learned[1]))
                : new PropertyCondition(AutomationElement.ClassNameProperty, learned[0]);
            try
            {
                _quickElement ??= AutomationElement.FromHandle(tray).FindFirst(TreeScope.Descendants, cond);
            }
            catch
            {
                _quickElement = null;
            }
            var lr = Bounds(ref _quickElement, tray, AutomationElement.ClassNameProperty, learned[0]);
            if (!lr.IsEmpty) return lr;
        }

        // 2. Noms connus selon les versions de Windows 11

        var r = Bounds(ref _quickElement, tray, AutomationElement.AutomationIdProperty, "ControlCenterButton");
        if (!r.IsEmpty) return r;
        r = Bounds(ref _quickElement, tray, AutomationElement.ClassNameProperty, "ControlCenterButton");
        if (!r.IsEmpty) return r;

        // « SystemTray.OmniButton » regroupe réseau/son/batterie… mais aussi l'horloge : on écarte celle-ci.
        try
        {
            var all = AutomationElement.FromHandle(tray).FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ClassNameProperty, "SystemTray.OmniButton"));
            foreach (AutomationElement el in all)
            {
                var id = el.Current.AutomationId ?? "";
                if (id.Contains("Notification", StringComparison.OrdinalIgnoreCase) ||
                    id.Contains("Clock", StringComparison.OrdinalIgnoreCase)) continue;
                _quickElement = el;
                var b = el.Current.BoundingRectangle;
                if (!b.IsEmpty && b.Width > 0)
                    return new Native.RECT { Left = (int)b.Left, Top = (int)b.Top, Right = (int)b.Right, Bottom = (int)b.Bottom };
            }
        }
        catch
        {
            _quickElement = null;
        }
        return default;
    }

    /// <summary>
    /// Retrouve l'élément de la barre des tâches sous le clic qui a ouvert les paramètres rapides de Windows,
    /// pour bloquer directement les clics suivants.
    /// </summary>
    /// <summary>
    /// Mémorise la zone cliquée qui a ouvert les paramètres rapides de Windows (±20 px autour du clic),
    /// en l'agrandissant à chaque nouveau clic (icône réseau, puis icône son…), sans dépasser 180 px.
    /// </summary>
    private void LearnZone(Native.POINT pt)
    {
        var tray = Native.FindWindow("Shell_TrayWnd", null);
        if (tray == IntPtr.Zero || !Native.GetWindowRect(tray, out var r) || !r.Contains(pt.X, pt.Y)) return;
        if (r.Right - r.Left < r.Bottom - r.Top) return; // barre des tâches verticale : non géré

        int d = r.Right - pt.X;          // distance au bord droit
        int near = Math.Max(0, d - 16), far = d + 16;
        if (LearnedZone is { } z)
        {
            int un = Math.Min(near, z.Near), uf = Math.Max(far, z.Far);
            if (uf - un <= 180) { near = un; far = uf; } // sinon : la barre a changé, on repart de ce clic
        }
        LearnedZone = (near, far);
        lock (_rectLock)
            _quickRect = new Native.RECT { Left = r.Right - far, Right = r.Right - near, Top = r.Top, Bottom = r.Bottom };
        Log($"Zone apprise : de {near} à {far} px du bord droit de la barre des tâches");
        ZoneLearned?.Invoke(near, far);
    }

    /// <summary>Oublie ce qui a été appris (si la zone bloque la mauvaise icône).</summary>
    public void ResetLearning()
    {
        LearnedZone = null;
        LearnedQuickButton = null;
        _quickElement = null;
        _nextQuickSearch = 0;
        lock (_rectLock) _quickRect = default;
    }

    private Native.RECT ZoneRect(IntPtr tray)
    {
        if (LearnedZone is not { } z || !Native.GetWindowRect(tray, out var r)) return default;
        if (r.Right - r.Left < r.Bottom - r.Top) return default;
        return new Native.RECT { Left = r.Right - z.Far, Right = r.Right - z.Near, Top = r.Top, Bottom = r.Bottom };
    }

    private void LearnQuickButton(Native.POINT pt)
    {
        try
        {
            var tray = Native.FindWindow("Shell_TrayWnd", null);
            if (tray == IntPtr.Zero || !Native.GetWindowRect(tray, out var trayRect) || !trayRect.Contains(pt.X, pt.Y))
            {
                Log($"Apprentissage ignoré : clic ({pt.X},{pt.Y}) hors de la barre des tâches");
                return;
            }

            var start = AutomationElement.FromPoint(new System.Windows.Point(pt.X, pt.Y));
            var walker = TreeWalker.RawViewWalker;
            AutomationElement? best = null;
            var chain = new StringBuilder();
            var el = start;
            for (int i = 0; el != null && i < 8; i++)
            {
                var c = el.Current;
                chain.Append($" > [{c.ControlType.ProgrammaticName}] class='{c.ClassName}' id='{c.AutomationId}' w={c.BoundingRectangle.Width:0}");
                bool isButton = c.ControlType == ControlType.Button ||
                                (c.ClassName ?? "").Contains("Button", StringComparison.OrdinalIgnoreCase);
                // le bouton « réseau/son/batterie » : un bouton de taille raisonnable dans la barre des tâches
                if (isButton && c.BoundingRectangle.Width is > 0 and < 400) { best = el; break; }
                el = walker.GetParent(el);
            }
            Log("Clic sur la barre des tâches :" + chain);

            best ??= start != null && start.Current.BoundingRectangle.Width is > 0 and < 400 ? start : null;
            if (best == null) return;

            var cls = best.Current.ClassName ?? "";
            var id = best.Current.AutomationId ?? "";
            _quickElement = best;
            var r = best.Current.BoundingRectangle;
            if (!r.IsEmpty && r.Width > 0)
                lock (_rectLock)
                    _quickRect = new Native.RECT { Left = (int)r.Left, Top = (int)r.Top, Right = (int)r.Right, Bottom = (int)r.Bottom };
            Log($"Bouton appris : class='{cls}' id='{id}' zone={r}");

            var key = cls + "|" + id;
            if ((cls.Length > 0 || id.Length > 0) && key != LearnedQuickButton)
            {
                LearnedQuickButton = key;
                QuickButtonLearned?.Invoke(key);
            }
        }
        catch (Exception ex)
        {
            Log("Apprentissage impossible : " + ex.Message);
        }
    }

    /// <summary>Petit journal de diagnostic : %AppData%\newback\debug.log (limité à 64 Ko).</summary>
    internal static void Log(string message)
    {
        try
        {
            var dir = AppSettings.Dir;
            System.IO.Directory.CreateDirectory(dir);
            var file = System.IO.Path.Combine(dir, "debug.log");
            if (System.IO.File.Exists(file) && new System.IO.FileInfo(file).Length > 64 * 1024) System.IO.File.Delete(file);
            System.IO.File.AppendAllText(file, $"{DateTime.Now:HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch
        {
            // ignoré
        }
    }

    private static Native.RECT Bounds(ref AutomationElement? cache, IntPtr tray, AutomationProperty prop, string value)
    {
        try
        {
            cache ??= AutomationElement.FromHandle(tray).FindFirst(TreeScope.Descendants, new PropertyCondition(prop, value));
            if (cache == null) return default;
            var b = cache.Current.BoundingRectangle;
            if (b.IsEmpty || b.Width <= 0) return default;
            return new Native.RECT { Left = (int)b.Left, Top = (int)b.Top, Right = (int)b.Right, Bottom = (int)b.Bottom };
        }
        catch
        {
            cache = null; // explorer redémarré : on cherchera à nouveau
            return default;
        }
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _timer = null;
        if (_threadId != 0)
        {
            Native.PostThreadMessage(_threadId, Native.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            _threadId = 0;
        }
    }
}
