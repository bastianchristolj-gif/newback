using System;
using System.Linq;
using System.Windows;

namespace Newback.Setup;

internal static class Program
{
    /// <summary>Sans argument : installe ou met à jour. « /uninstall » : désinstalle (Paramètres Windows > Applications).</summary>
    [STAThread]
    private static int Main(string[] args)
    {
        var uninstall = args.Contains("/uninstall", StringComparer.OrdinalIgnoreCase);
        return new Application().Run(new SetupWindow(new Target(), uninstall, DotNet.Installed));
    }
}
