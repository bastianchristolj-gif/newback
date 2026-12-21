using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using SD = System.Drawing;
using WF = System.Windows.Forms;

namespace LightStart;

/// <summary>Icône dans la zone de notification.</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly WF.NotifyIcon _notify;
    private readonly SD.Icon _icon;

    public TrayIcon(Action toggle, Action controlCenter, Action settings, Action reload, Action quit)
    {
        _icon = CreateIcon();
        _notify = new WF.NotifyIcon
        {
            Icon = _icon,
            Text = "newback",
            Visible = true,
        };
        _notify.MouseClick += (_, e) =>
        {
            if (e.Button == WF.MouseButtons.Left) toggle();
            else if (e.Button == WF.MouseButtons.Right) Open(Menu(toggle, controlCenter, settings, reload, quit));
        };
    }

    /// <summary>Le même menu en verre que partout ailleurs.</summary>
    internal static ContextMenu Menu(Action toggle, Action controlCenter, Action settings, Action reload, Action quit)
    {
        var menu = new ContextMenu { Placement = PlacementMode.MousePoint };
        menu.Items.Add(GlassMenu.Entry("Ouvrir le menu Démarrer", "\uE80F", toggle));
        menu.Items.Add(GlassMenu.Entry("Centre de contrôle", "\uE9E9", controlCenter));
        menu.Items.Add(GlassMenu.Entry("Paramètres", "\uE713", settings));
        menu.Items.Add(GlassMenu.Entry("Recharger les applications", "\uE72C", reload));
        menu.Items.Add(new Separator());
        menu.Items.Add(GlassMenu.Entry("Quitter newback", "\uE7E8", quit));
        return menu;
    }

    private static void Open(ContextMenu menu)
    {
        menu.Opened += (_, _) =>
        {
            // au premier plan : Échap et les flèches fonctionnent
            if (PresentationSource.FromVisual(menu) is HwndSource source) Native.ForceForeground(source.Handle);
            menu.Focus();
        };
        menu.IsOpen = true;
    }

    /// <summary>Petit logo « 4 carrés » dessiné à la couleur d'accent.</summary>
    private static SD.Icon CreateIcon()
    {
        // Le logo de l'appli (intégré au .exe), sinon un dessin de secours
        try
        {
            // l'icône est déjà dans le .exe (ApplicationIcon) : pas besoin d'une seconde copie
            if (Environment.ProcessPath is { } exe && SD.Icon.ExtractAssociatedIcon(exe) is { } exeIcon)
                return exeIcon;
        }
        catch
        {
            // secours ci-dessous
        }

        using var bmp = new SD.Bitmap(32, 32);
        using (var g = SD.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SD.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(SD.Color.Transparent);
            var c = Theme.Accent();
            using var brush = new SD.SolidBrush(SD.Color.FromArgb(c.R, c.G, c.B));
            foreach (var (x, y) in new[] { (3, 3), (17, 3), (3, 17), (17, 17) })
                g.FillRectangle(brush, x, y, 12, 12);
        }
        IntPtr h = bmp.GetHicon();
        var icon = (SD.Icon)SD.Icon.FromHandle(h).Clone();
        Native.DestroyIcon(h);
        return icon;
    }

    /// <summary>Bulle de notification Windows.</summary>
    public void ShowBalloon(string title, string text)
    {
        _notify.BalloonTipTitle = title;
        _notify.BalloonTipText = text;
        _notify.BalloonTipIcon = WF.ToolTipIcon.Info;
        _notify.ShowBalloonTip(5000);
    }

    public void Dispose()
    {
        _notify.Visible = false;
        _notify.Dispose();
        _icon.Dispose();
    }
}
