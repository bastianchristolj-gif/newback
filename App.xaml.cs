using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using Microsoft.Win32;

[assembly: System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]

namespace LightStart;

public partial class App : Application
{
    public static AppSettings Settings { get; internal set; } = new();

    private Mutex? _mutex;
    /// <summary>newback tournait déjà : cette instance se ferme sans toucher à la barre de Windows.</summary>
    private bool _second;
    private InputHooks? _hooks;
    private TrayIcon? _tray;
    private MainWindow? _window;
    private SettingsWindow? _settings;
    private ControlCenterWindow? _controlCenter;
    private TaskbarWindow? _taskbar;
    private MediaFlyoutWindow? _mediaFlyout;
    private TrayFlyoutWindow? _trayFlyout;
    private ClockFlyoutWindow? _clockFlyout;
    private PowerMenuWindow? _powerMenu;
    private DesktopMenuWindow? _desktopMenu;
    private IslandWindow? _island;

    public MainWindow? Menu => _window;
    // Panneaux secondaires : créés au premier usage (le menu Démarrer et la barre restent prêts)
    public ControlCenterWindow ControlCenter => _controlCenter ??= Prepare(new ControlCenterWindow());
    /// <summary>Barre de l'écran principal (la seule qui porte les widgets).</summary>
    public TaskbarWindow? Taskbar => _taskbar;
    private readonly List<TaskbarWindow> _otherBars = new();
    private TaskbarWindow? _usedBar;

    /// <summary>Barre d'où vient le dernier clic : les panneaux s'ouvrent sur son écran.</summary>
    public TaskbarWindow? ActiveBar
    {
        get => _usedBar is { IsVisible: true } ? _usedBar : _taskbar;
        set => _usedBar = value;
    }

    public IEnumerable<TaskbarWindow> Bars
    {
        get
        {
            if (_taskbar != null) yield return _taskbar;
            foreach (var b in _otherBars) yield return b;
        }
    }
    public MediaFlyoutWindow MediaFlyout => _mediaFlyout ??= Prepare(new MediaFlyoutWindow());
    public TrayFlyoutWindow TrayFlyout => _trayFlyout ??= Prepare(new TrayFlyoutWindow());
    public ClockFlyoutWindow ClockFlyout => _clockFlyout ??= Prepare(new ClockFlyoutWindow());
    public PowerMenuWindow PowerMenu => _powerMenu ??= Prepare(new PowerMenuWindow());
    public DesktopMenuWindow DesktopMenu => _desktopMenu ??= Prepare(new DesktopMenuWindow());

    private static T Prepare<T>(T window) where T : Window
    {
        new WindowInteropHelper(window).EnsureHandle();
        return window;
    }

    /// <summary>Réapplique le thème aux fenêtres déjà créées (sans créer les autres).</summary>
    public void ApplyThemeAll()
    {
        _window?.ApplyTheme();
        _controlCenter?.ApplyTheme();
        _mediaFlyout?.ApplyTheme();
        _trayFlyout?.ApplyTheme();
        _clockFlyout?.ApplyTheme();
        _powerMenu?.ApplyTheme();
        _desktopMenu?.ApplyTheme();
        foreach (var b in Bars) b.ApplyTheme();
    }

    /// <summary>Notification de newback. Pendant un jeu ou une vidéo en plein écran, Windows s'en charge et choisit le bon moment.</summary>
    public void Notify(string title, string text)
    {
        var screen = Screens.Primary;
        if (WindowService.FullscreenOn(screen))
        {
            _tray?.ShowBalloon(title, text);
            return;
        }
        var free = screen.WorkDip;
        double bottom = _taskbar?.VisibleBounds is { } bar && screen.Work.Top <= screen.Bounds.Top ? Math.Min(free.Bottom, bar.Top) : free.Bottom;
        ToastWindow.Pop(title, text, new Point(free.Right, bottom));
    }

    /// <summary>Le centre de notifications de Windows (Win + N).</summary>
    internal static void OpenWindowsNotifications()
    {
        var m = InputHooks.Marker; // nos hooks ignorent ces touches
        Send(Native.Key(Native.VK_LWIN, false, m, true), Native.Key(0x4E, false, m),
             Native.Key(0x4E, true, m), Native.Key(Native.VK_LWIN, true, m, true));
    }
    public IReadOnlyList<AppEntry> Apps => _window?.Apps ?? (IReadOnlyList<AppEntry>)Array.Empty<AppEntry>();
    private DateTime _lastLoad = DateTime.MinValue;
    private bool _loading;

    /// <summary>Rafraîchit la liste au plus toutes les 10 minutes (nouvelles applis installées).</summary>
    public bool NeedsReload => !_loading && DateTime.Now - _lastLoad > TimeSpan.FromMinutes(10);

    private EventWaitHandle? _quitEvent;

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool SetDllDirectory(string lpPathName);

    /// <summary>
    /// Mis par les tests : WPF appelle OnStartup dès que l'objet App existe et que des messages circulent, même sans Run().
    /// Sans ça, dessiner une image lancerait vraiment newback (barre de Windows cachée, touches interceptées).
    /// </summary>
    internal static bool ResourcesOnly { get; set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        if (ResourcesOnly) return;
        // Sécurité : aucune DLL ni programme pris dans le dossier courant (on se place dans System32)
        try
        {
            SetDllDirectory("");
            Environment.CurrentDirectory = Environment.SystemDirectory;
        }
        catch
        {
            // sans importance
        }

        _mutex = new Mutex(true, Program.MutexName, out bool created);
        if (!created)
        {
            _second = true;
            Shutdown();
            return;
        }

        base.OnStartup(e);
        AppSettings.MigrateOldNames(); // ancien nom LightStart → newback (réglages, démarrage automatique)
        Settings = AppSettings.Load();

        _quitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.QuitName);
        ThreadPool.RegisterWaitForSingleObject(_quitEvent, (_, _) => Dispatcher.InvokeAsync(Quit), null, -1, true);

        NativeTaskbar.RepairAppearance();

        // Quoi qu'il arrive (fermeture, plantage), la barre de Windows doit revenir
        AppDomain.CurrentDomain.ProcessExit += (_, _) => NativeTaskbar.Show();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => NativeTaskbar.Show();
        DispatcherUnhandledException += OnUnhandled;

        GlassMenu.Watch();
        _window = new MainWindow();
        new WindowInteropHelper(_window).EnsureHandle(); // fenêtre prête, ouverture instantanée



        _hooks = new InputHooks { LearnedQuickButton = Settings.LearnedQuickButton, LearnedZone = ParseZone(Settings.LearnedQuickZone) };
        _hooks.ZoneLearned += (near, far) => Dispatcher.InvokeAsync(() =>
        {
            Settings.LearnedQuickZone = $"{near},{far}";
            Settings.Save();
        });
        ApplyHookSettings();
        _hooks.QuickButtonLearned += key => Dispatcher.InvokeAsync(() =>
        {
            Settings.LearnedQuickButton = key;
            Settings.Save();
        });
        // au clavier : écran principal ; au clic : l'écran de la barre cliquée (voir TaskbarWindow)
        _hooks.StartRequested += () => Dispatcher.InvokeAsync(() => { ActiveBar = null; _window.Toggle(); });
        _hooks.QuickSettingsRequested += () => Dispatcher.InvokeAsync(() => { ActiveBar = null; ControlCenter.Toggle(); });
        _hooks.PowerMenuRequested += () => Dispatcher.InvokeAsync(() => { ActiveBar = null; PowerMenu.Toggle(); });
        _hooks.DesktopRightClick += (x, y, list) => Dispatcher.InvokeAsync(() => OnDesktopRightClick(x, y, list));
        _hooks.MouseDownAnywhere += (x, y) => Dispatcher.InvokeAsync(() =>
        {
            GlassMenu.OnClick(x, y);
            _window?.OnOutsideClick(x, y);
            _controlCenter?.OnOutsideClick(x, y);
            _mediaFlyout?.OnOutsideClick(x, y);
            _trayFlyout?.OnOutsideClick(x, y);
            _clockFlyout?.OnOutsideClick(x, y);
            _powerMenu?.OnOutsideClick(x, y);
            _desktopMenu?.OnOutsideClick(x, y);
            _island?.OnOutsideClick(x, y);
        });
        // Filet de sécurité : un menu de Windows est apparu malgré tout → on affiche le nôtre,
        // ce qui lui fait perdre le focus et le referme. Si le nôtre était en train de se fermer,
        // on rend simplement le focus à la barre des tâches pour refermer celui de Windows.
        _hooks.NativeMenuOpened += (kind, hwnd) => Dispatcher.InvokeAsync(async () =>
        {
            // 1. On ferme activement celui de Windows…
            await CloseNativeMenuAsync(kind, hwnd);
            // 2. … puis on affiche le nôtre (après sa disparition, pour ne pas le capturer dans l'effet verre).
            if (kind == InputHooks.NativeMenu.Start) _window.ShowFromNative();
            else ControlCenter.ShowFromNative();
        });
        _hooks.Start();
        SystemEvents.SessionSwitch += (_, _) => _hooks?.ResetKeys();

        _tray = new TrayIcon(() => _window.Toggle(), () => ControlCenter.Toggle(), OpenSettings, Reload, Quit);

        // Windows envoie ces messages par rafales, et souvent pour des réglages qui ne changent rien à l'affichage
        var lookChanged = Later(300, () =>
        {
            ApplyThemeAll();
            _island?.PlaceIsland();
            _settings?.ApplyBackdrop();
        });
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.Desktop or
                UserPreferenceCategory.VisualStyle or UserPreferenceCategory.Accessibility) lookChanged();
        };

        var screensChanged = Later(400, PlaceAll);
        SystemEvents.DisplaySettingsChanged += (_, _) =>
        {
            Dispatcher.InvokeAsync(PlaceAll);
            screensChanged(); // une 2e fois : les écrans finissent souvent de s'installer juste après
        };

        ListenBarHotKey();
        SetTaskbarReplaced(Settings.ReplaceTaskbar);
        SetIsland(Settings.DynamicIsland);
        Reload();
        MemoryTrimmer.StartPeriodic();
        ControlPanelService.Start(); // pages et tâches du Panneau de configuration, pour la recherche

    }

    private void PlaceAll()
    {
        if (Settings.ReplaceTaskbar) SyncBars();
        foreach (var b in Bars) b.PlaceBar();
        _island?.PlaceIsland();
        _settings?.ApplyBackdrop();
    }

    /// <summary>Regroupe des appels rapprochés (de n'importe quel fil) en un seul, sur le fil de l'interface.</summary>
    private Action Later(int ms, Action action)
    {
        var timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Normal, Dispatcher)
            { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); action(); };
        return () => Dispatcher.InvokeAsync(() => { timer.Stop(); timer.Start(); });
    }

    // ---- Une erreur isolée ne doit pas emporter la barre et le menu Démarrer ----
    private readonly Queue<long> _errors = new();

    private void OnUnhandled(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        InputHooks.Log("Erreur : " + e.Exception);
        long now = Environment.TickCount64;
        _errors.Enqueue(now);
        while (_errors.Count > 0 && now - _errors.Peek() > 30_000) _errors.Dequeue();
        // erreurs en boucle : mieux vaut s'arrêter (le gardien remet la barre de Windows et relance newback)
        if (_errors.Count >= 5) NativeTaskbar.Show();
        else e.Handled = true;
    }

    // ---- Ctrl + Alt + B : revenir à la barre de Windows, ou reprendre celle de newback ----
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);

    private void ListenBarHotKey()
    {
        var hwnd = new WindowInteropHelper(_window!).Handle;
        RegisterHotKey(hwnd, 1, 0x0001 | 0x0002 | 0x4000 /* ALT | CTRL | NOREPEAT */, 0x42);
        HwndSource.FromHwnd(hwnd)?.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool handled) =>
        {
            if (msg != 0x0312 /* WM_HOTKEY */) return IntPtr.Zero;
            handled = true;
            Settings.ReplaceTaskbar = !Settings.ReplaceTaskbar;
            Settings.Save();
            SetTaskbarReplaced(Settings.ReplaceTaskbar);
            _settings?.ShowBarState();
            return IntPtr.Zero;
        });
    }

    /// <summary>Une barre par écran : suit les écrans branchés ou débranchés et le redémarrage d'Explorer.</summary>
    public void SyncBars()
    {
        var wanted = Settings.ReplaceTaskbar && Settings.BarAllScreens ? NativeTaskbar.Secondaries() : new List<IntPtr>();
        foreach (var gone in _otherBars.FindAll(b => !wanted.Contains(b.NativeBar)))
        {
            _otherBars.Remove(gone);
            if (_usedBar == gone) _usedBar = null;
            gone.Stop();
            gone.Close();
        }
        foreach (var h in wanted)
        {
            if (_otherBars.Exists(b => b.NativeBar == h)) continue;
            var bar = new TaskbarWindow(h);
            _otherBars.Add(bar);
            bar.Start();
        }
        if (Settings.ReplaceTaskbar) NativeTaskbar.Hide(Settings.BarAllScreens);
    }

    private bool _guarded;

    /// <summary>Active / désactive la barre des tâches newback (celle de Windows est cachée / réaffichée).</summary>
    public void SetTaskbarReplaced(bool on)
    {
        if (on)
        {
            if (!_guarded) { _guarded = true; Program.StartGuardian(); }
            _taskbar ??= new TaskbarWindow();
            _taskbar.Start();
            SyncBars();
        }
        else
        {
            foreach (var b in Bars) b.Stop();
            SyncBars();
            NativeTaskbar.Show();
        }
        if (_hooks != null) _hooks.BlockTaskbarClicks = !on;
    }

    /// <summary>
    /// Clic droit sur le bureau : sur une icône (fichier, dossier) → le menu de Windows, comme d'habitude ;
    /// à un endroit vide → le menu newback.
    /// </summary>
    private void OnDesktopRightClick(int x, int y, IntPtr list)
    {
        // Maj + clic droit : le menu de Windows (toutes ses options)
        if ((Native.GetAsyncKeyState(0x10) & 0x8000) != 0)
        {
            ReplayRightClick();
            return;
        }
        var item = DesktopIconAt(x, y);
        if (item == null)
        {
            DesktopMenu.ShowAt(x, y, list);
            return;
        }
        var paths = DesktopSelection(item);
        if (paths.Length == 0)
        {
            ReplayRightClick(); // Ce PC, Corbeille… : menu de Windows
            return;
        }
        DesktopMenu.ShowForItems(x, y, list, paths);
    }

    /// <summary>Clic droit rejoué (marqué : le crochet le laisse passer) → menu de Windows.</summary>
    private static void ReplayRightClick()
    {
        var m = InputHooks.Marker;
        var inputs = new[]
        {
            new Native.INPUT { type = 0, U = new Native.InputUnion { mi = new Native.MOUSEINPUT { dwFlags = 0x0008, dwExtraInfo = m } } },
            new Native.INPUT { type = 0, U = new Native.InputUnion { mi = new Native.MOUSEINPUT { dwFlags = 0x0010, dwExtraInfo = m } } },
        };
        Native.SendInput((uint)inputs.Length, inputs, System.Runtime.InteropServices.Marshal.SizeOf<Native.INPUT>());
    }

    /// <summary>L'icône du bureau sous le point (élément de la liste, ou son nom), sinon null.</summary>
    private static AutomationElement? DesktopIconAt(int x, int y)
    {
        try
        {
            var el = AutomationElement.FromPoint(new Point(x, y));
            for (int i = 0; i < 3 && el != null; i++)
            {
                if (el.Current.ControlType == ControlType.ListItem) return el;
                if (el.Current.ControlType == ControlType.List) return null;
                el = TreeWalker.ControlViewWalker.GetParent(el);
            }
        }
        catch
        {
            // UI Automation indisponible : on considère que c'est le fond
        }
        return null;
    }

    /// <summary>
    /// Comme Windows : si l'icône cliquée fait partie de la sélection, le menu vaut pour toute la sélection,
    /// sinon elle devient la seule sélectionnée. Renvoie les chemins des fichiers (vide si un élément n'en a pas).
    /// </summary>
    private static string[] DesktopSelection(AutomationElement item)
    {
        try
        {
            var names = new List<string>();
            bool selected = item.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var sp) &&
                            ((SelectionItemPattern)sp).Current.IsSelected;
            if (selected && TreeWalker.ControlViewWalker.GetParent(item) is { } listEl &&
                listEl.TryGetCurrentPattern(SelectionPattern.Pattern, out var lp))
                foreach (var e in ((SelectionPattern)lp).Current.GetSelection()) names.Add(e.Current.Name);
            else
            {
                (sp as SelectionItemPattern)?.Select();
                names.Add(item.Current.Name);
            }

            // fichiers du bureau de l'utilisateur et du bureau public, par nom affiché
            var byName = new Dictionary<string, string>(StringComparer.CurrentCultureIgnoreCase);
            foreach (var dir in new[]
                     {
                         Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                         Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                     })
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var f in Directory.EnumerateFileSystemEntries(dir))
                {
                    var n = Path.GetFileName(f);
                    if (n.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    byName.TryAdd(DesktopMenuWindow.DisplayName(f), f);
                }
            }
            var paths = new List<string>();
            foreach (var n in names)
            {
                if (!byName.TryGetValue(n, out var p)) return Array.Empty<string>();
                paths.Add(p);
            }
            return paths.ToArray();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>Affiche / retire la « Dynamic Island » en haut de l'écran.</summary>
    public void SetIsland(bool on)
    {
        if (on)
        {
            _island ??= new IslandWindow();
            _island.Start();
        }
        else
        {
            _island?.Stop();
        }
    }

    private static void Send(params Native.INPUT[] inputs) =>
        Native.SendInput((uint)inputs.Length, inputs, System.Runtime.InteropServices.Marshal.SizeOf<Native.INPUT>());

    /// <summary>
    /// Ferme le menu Démarrer ou les paramètres rapides de Windows :
    /// Échap d'abord, puis (s'il est toujours là) le raccourci qui l'ouvre/ferme, puis on donne le focus à la barre des tâches.
    /// </summary>
    private static async System.Threading.Tasks.Task CloseNativeMenuAsync(InputHooks.NativeMenu kind, IntPtr hwnd)
    {
        var m = InputHooks.Marker; // nos hooks ignorent ces touches
        if (Native.GetForegroundWindow() == hwnd)
            Send(Native.Key(Native.VK_ESCAPE, false, m), Native.Key(Native.VK_ESCAPE, true, m));
        await System.Threading.Tasks.Task.Delay(140);

        if (Native.GetForegroundWindow() == hwnd)
        {
            if (kind == InputHooks.NativeMenu.QuickSettings) // Win + A referme les paramètres rapides
                Send(Native.Key(Native.VK_LWIN, false, m, true), Native.Key(0x41, false, m),
                     Native.Key(0x41, true, m), Native.Key(Native.VK_LWIN, true, m, true));
            else                                              // Ctrl + Échap referme le menu Démarrer
                Send(Native.Key(0x11, false, m), Native.Key(Native.VK_ESCAPE, false, m),
                     Native.Key(Native.VK_ESCAPE, true, m), Native.Key(0x11, true, m));
            await System.Threading.Tasks.Task.Delay(140);
        }

        if (Native.GetForegroundWindow() == hwnd)
            Native.ForceForeground(Native.FindWindow("Shell_TrayWnd", null));
        await System.Threading.Tasks.Task.Delay(60);
    }

    /// <summary>Oublie l'icône réseau/son apprise (elle sera réapprise au prochain clic).</summary>
    public void ResetQuickLearning()
    {
        _hooks?.ResetLearning();
        Settings.LearnedQuickZone = null;
        Settings.LearnedQuickButton = null;
        Settings.Save();
    }

    private static (int, int)? ParseZone(string? text)
    {
        var parts = text?.Split(',');
        return parts is { Length: 2 } && int.TryParse(parts[0], out int a) && int.TryParse(parts[1], out int b) && b > a
            ? (a, b)
            : null;
    }

    /// <summary>Un seul panneau newback à la fois : cache immédiatement les autres. Renvoie true si l'un était visible.</summary>
    public bool HideOtherPanels(GlassPanel except)
    {
        bool any = false;
        foreach (GlassPanel? p in new GlassPanel?[] { _window, _controlCenter, _mediaFlyout, _trayFlyout, _clockFlyout, _powerMenu, _desktopMenu })
        {
            if (p == null || p == except || !(p.IsVisible || p.IsClosing)) continue;
            p.HideImmediately();
            any = true;
        }
        return any;
    }

    /// <summary>Ouvre (ou ramène au premier plan) la fenêtre de paramètres.</summary>
    public void OpenSettings()
    {
        if (_settings == null)
        {
            _settings = new SettingsWindow();
            _settings.Closed += (_, _) => _settings = null;
            _settings.Show();
        }
        else
        {
            if (_settings.WindowState == WindowState.Minimized) _settings.WindowState = WindowState.Normal;
            _settings.RefreshPinned();
        }
        _settings.Activate();
    }


    public void ApplyHookSettings()
    {
        if (_hooks == null) return;
        _hooks.InterceptWinKey = Settings.InterceptWinKey;
        _hooks.InterceptStartButton = Settings.InterceptStartButton;
        _hooks.InterceptQuickSettings = Settings.InterceptQuickSettings;
        _hooks.InterceptDesktopMenu = Settings.CustomDesktopMenu;
    }

    public void Reload()
    {
        if (_loading) return;
        _loading = true;
        AppCatalog.LoadAsync(Dispatcher, apps =>
        {
            _loading = false;
            _lastLoad = DateTime.Now;
            _window?.SetApps(apps);
            _settings?.RefreshPinned();
        });
    }

    public void Quit()
    {
        foreach (var b in Bars) b.Stop();
        NativeTaskbar.Show();
        _hooks?.Dispose();
        _hooks = null;
        _tray?.Dispose();
        _tray = null;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        foreach (var b in Bars) b.Stop();
        if (!_second) NativeTaskbar.Show();
        _hooks?.Dispose();
        _tray?.Dispose();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
