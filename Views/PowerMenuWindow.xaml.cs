using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace LightStart;

/// <summary>
/// Clic droit sur le bouton Démarrer (ou Win + X) : outils système, terminal et alimentation,
/// à la façon du menu « Win + X » de Windows mais dans le style newback.
/// </summary>
public partial class PowerMenuWindow : GlassPanel
{
    public PowerMenuWindow()
    {
        InitializeComponent();
        InitGlass(GlassLayer, GlassImage, GlassTint, GlassSheen, GlassEdge, Root, RootTranslate);
        SourceInitialized += (_, _) => ApplyTheme();
    }

    public void ApplyTheme() => ApplyGlassTheme();

    protected override void OnPreparing() => PlaceWindow();

    /// <summary>Juste au-dessus du bouton Démarrer de la barre (sinon en bas à gauche de l'écran).</summary>
    protected override void OnRelayout() => PlaceWindow();

    private void PlaceWindow()
    {
        WindowState = WindowState.Normal;
        var wa = FreeArea;
        Root.Measure(new Size(Width, double.PositiveInfinity));
        double full = Root.DesiredSize.Height;
        MinHeight = MaxHeight = Height = Math.Min(full, wa.Height - 24);
        Scroller.VerticalScrollBarVisibility = full > wa.Height - 24 ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden;
        var anchor = CurrentApp.ActiveBar?.StartButtonBounds;
        double left = anchor is { } a ? a.Left - 6 : wa.Left + 12;
        Left = Math.Clamp(left, wa.Left + 8, wa.Right - Width - 8);
        Top = (anchor?.Top ?? wa.Bottom) - Height - 8;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        HideMenu();
        e.Handled = true;
    }

    private void Item_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string cmd) return;
        HideMenu();
        Run(cmd);
    }

    private static void Run(string cmd)
    {
        switch (cmd)
        {
            case "apps": Shell.Open("ms-settings:appsfeatures"); break;
            case "power": Shell.Open("ms-settings:powersleep"); break;
            case "system": Shell.Open("ms-settings:about"); break;
            case "network": Shell.Open("ms-settings:network"); break;
            case "settings": Shell.Open("ms-settings:"); break;
            case "taskmgr": Shell.Open(SystemPaths.Of("taskmgr.exe")); break;
            case "devmgmt": Shell.Open("devmgmt.msc"); break;
            case "disk": Shell.Open("diskmgmt.msc"); break;
            case "compmgmt": Shell.Open("compmgmt.msc"); break;
            case "events": Shell.Open("eventvwr.msc"); break;
            case "terminal": StartTerminal(admin: false); break;
            case "terminal-admin": StartTerminal(admin: true); break;
            case "explorer": Shell.Open(SystemPaths.Explorer); break;
            case "search": CurrentApp.Menu?.Open(); break;   // notre menu Démarrer a la recherche
            case "run": WinApi.SendWinShortcut(0x52); break;  // Win + R
            case "desktop": WinApi.SendWinShortcut(0x44); break; // Win + D
            case "lock": Native.LockWorkStation(); break;
            case "signout": Shell.Run("shutdown.exe", "/l"); break;
            case "sleep": Native.Sleep(); break;
            case "restart": Shell.Run("shutdown.exe", "/r /t 0"); break;
            case "shutdown": Shell.Run("shutdown.exe", "/s /t 0"); break;
        }
    }

    /// <summary>Windows Terminal s'il est installé, sinon PowerShell.</summary>
    private static void StartTerminal(bool admin)
    {
        foreach (var exe in new[] { "wt.exe", SystemPaths.Of("powershell.exe") })
        {
            try
            {
                var psi = new ProcessStartInfo(exe) { UseShellExecute = true };
                if (admin) psi.Verb = "runas";
                Process.Start(psi);
                return;
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                return; // l'utilisateur a refusé l'élévation
            }
            catch
            {
                // essaie le suivant
            }
        }
    }
}
