using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Newback.Setup;

/// <summary>La fenêtre du setup : choix, avancement, résultat. La même sert à désinstaller.</summary>
public partial class SetupWindow : Window
{
    private enum Step { Form, Licence, Running, Done, NeedsDotNet, Failed }

    private readonly Installer _installer;
    private readonly bool _uninstall;
    private readonly Func<string?> _dotNet;
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromSeconds(2) };
    private Step _step;
    /// <summary>.NET sera installé après newback : la copie ne compte que pour la moitié de la barre.</summary>
    private bool _dotNetToo;

    /// <param name="dotNet">Version de .NET 11 installée, null s'il manque.</param>
    internal SetupWindow(Target target, bool uninstall, Func<string?> dotNet)
    {
        _uninstall = uninstall;
        _dotNet = dotNet;
        InitializeComponent();
        _installer = new Installer(target, (p, text) => Dispatcher.Invoke(() => SetProgress(_dotNetToo ? p / 2 : p, text)));
        // .NET installé à la main pendant que la fenêtre attend : on le voit tout seul
        _watch.Tick += (_, _) => { if (_dotNet() != null) Finished(); };
        Closed += (_, _) => _watch.Stop();
        SourceInitialized += (_, _) =>
        {
            int dark = 1; // barre de titre sombre
            DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref dark, 4);
        };

        Sub.Text = "Version " + Installer.Version;
        Folder.Text = target.Dir;
        Folder.ToolTip = target.Dir;
        AutoStart.IsChecked = _installer.AutoStart;
        DesktopIcon.IsChecked = !_installer.IsInstalled || _installer.HasDesktopIcon;
        ShowForm();
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    // ------------------------------------------------------------ Écrans
    private void Show(UIElement view)
    {
        foreach (var v in new UIElement[] { FormView, LicenceView, ProgressView, MessageView })
            v.Visibility = v == view ? Visibility.Visible : Visibility.Collapsed;
    }

    private static Visibility When(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

    private void ShowForm()
    {
        _step = Step.Form;
        Show(FormView);
        AutoRow.Visibility = DesktopRow.Visibility = LicenceLine.Visibility = When(!_uninstall);
        SettingsRow.Visibility = When(_uninstall);
        DotNetRow.Visibility = When(!_uninstall && _dotNet() == null);
        Cancel.Content = "Annuler";
        Go.Visibility = Visibility.Visible;
        if (_uninstall)
        {
            Title = "Désinstallation de newback";
            Heading.Text = "Désinstaller newback";
            Go.Content = "Désinstaller";
        }
        else if (_installer.IsInstalled)
        {
            Heading.Text = "Mettre à jour newback";
            Go.Content = "Mettre à jour";
        }
    }

    private void SetProgress(int percent, string text)
    {
        StepText.Text = text;
        Percent.Text = percent + " %";
        Bar.Foreground = (Brush)FindResource(percent == 100 ? "Green" : "Red");
        Bar.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty,
            new DoubleAnimation(percent, TimeSpan.FromMilliseconds(percent == 0 ? 0 : 300)));
    }

    private void Message(Step step, bool good, string title, string text, string? go, string close)
    {
        _step = step;
        Show(MessageView);
        var color = ((SolidColorBrush)FindResource(good ? "Green" : "RedHover")).Color;
        Badge.Background = new SolidColorBrush(Color.FromArgb(0x26, color.R, color.G, color.B));
        BadgeIcon.Stroke = new SolidColorBrush(color);
        BadgeIcon.Data = Geometry.Parse(good ? "M0,7 L5,12 L14,2" : "M0,0 L12,12 M12,0 L0,12");
        MessageTitle.Text = title;
        MessageText.Text = text;
        Go.Visibility = When(go != null);
        Go.Content = go;
        Go.IsEnabled = Cancel.IsEnabled = true;
        Cancel.Visibility = Visibility.Visible;
        Cancel.Content = close;
        Activate();
    }

    private void Finished()
    {
        _watch.Stop();
        if (_uninstall)
            Message(Step.Done, true, "newback est désinstallé", "La barre des tâches de Windows est de retour.", null, "Fermer");
        else
            Message(Step.Done, true, "newback est installé",
                "La touche Windows ouvre le menu Démarrer, Win + A le centre de contrôle. Ctrl + Alt + B revient à la barre de Windows.",
                "Lancer newback", "Fermer");
    }

    // ------------------------------------------------------------ Boutons
    private void ShowLicence_Click(object sender, RoutedEventArgs e)
    {
        using var reader = new System.IO.StreamReader(Installer.Resource("LICENCE.txt"));
        LicenceText.Text = reader.ReadToEnd();
        _step = Step.Licence;
        Show(LicenceView);
        Go.Visibility = Visibility.Collapsed;
        Cancel.Content = "Retour";
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_step == Step.Licence) ShowForm();
        else Close();
    }

    private async void Go_Click(object sender, RoutedEventArgs e)
    {
        switch (_step)
        {
            case Step.Form or Step.Failed:
                await Run();
                break;
            case Step.NeedsDotNet:
                Open(DotNet.DownloadPage);
                break;
            case Step.Done:
                if (Open(_installer.Target.Exe)) Close();
                break;
        }
    }

    private async Task Run()
    {
        bool auto = AutoStart.IsChecked == true, desktop = DesktopIcon.IsChecked == true, settings = SettingsToo.IsChecked == true;
        _step = Step.Running;
        _dotNetToo = !_uninstall && _dotNet() == null;
        Go.IsEnabled = false;
        Cancel.Visibility = Visibility.Collapsed;
        SetProgress(0, "Préparation…");
        Show(ProgressView);
        try
        {
            if (_uninstall)
            {
                await Task.Run(() => _installer.Uninstall(settings));
                Closed += (_, _) => _installer.DeleteUninstallerOnExit();
            }
            else
            {
                await Task.Run(() => _installer.Install(auto, desktop));
                if (_dotNetToo)
                {
                    SetProgress(50, "Installation de .NET 11 de Microsoft… (quelques minutes)");
                    if (!await Task.Run(DotNet.Install))
                    {
                        Message(Step.NeedsDotNet, false, "Il manque encore .NET 11",
                            "newback est installé, mais .NET 11 n'a pas pu l'être. Télécharge « .NET Desktop Runtime 11 » (x64) et installe-le : cette fenêtre continuera toute seule.",
                            "Télécharger .NET 11", "Fermer");
                        _watch.Start();
                        return;
                    }
                }
                SetProgress(100, "Installation terminée");
            }
            await Task.Delay(500); // laisse voir la barre pleine
            Finished();
        }
        catch (Exception ex)
        {
            Message(Step.Failed, false, _uninstall ? "Désinstallation impossible" : "Installation impossible", ex.Message, "Réessayer", "Fermer");
        }
    }

    private bool Open(string what)
    {
        try
        {
            Process.Start(new ProcessStartInfo(what) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception ex)
        {
            MessageText.Text = $"Impossible d'ouvrir {what} : {ex.Message}";
            return false;
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = _step == Step.Running; // jamais à moitié installé
        base.OnClosing(e);
    }

    // ------------------------------------------------------------ Images de contrôle (tests)
    internal void Preview(string screen)
    {
        switch (screen)
        {
            case "contrat": ShowLicence_Click(this, new RoutedEventArgs()); break;
            case "avancement":
                Show(ProgressView);
                Go.IsEnabled = false;
                Cancel.Visibility = Visibility.Collapsed;
                SetProgress(60, "Création du programme de désinstallation…");
                Bar.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, null);
                Bar.Value = 60;
                break;
            case "fini": Finished(); break;
            case "erreur":
                Message(Step.Failed, false, "Installation impossible", "newback.exe est utilisé. Ferme newback, puis recommence.", "Réessayer", "Fermer");
                break;
        }
    }
}
