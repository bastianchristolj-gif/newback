using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32;
using WDR = global::Windows.Devices.Radios;
using WF = System.Windows.Forms;

namespace LightStart;

/// <summary>Interrupteurs système : Wi-Fi, Bluetooth, thème sombre, batterie.</summary>
internal static class SystemToggles
{
    // ---- Wi-Fi / Bluetooth ------------------------------------------------------------

    private static async Task<WDR.Radio?> FindRadioAsync(WDR.RadioKind kind)
    {
        try
        {
            if (await WDR.Radio.RequestAccessAsync() != WDR.RadioAccessStatus.Allowed) return null;
            var radios = await WDR.Radio.GetRadiosAsync();
            return radios.FirstOrDefault(r => r.Kind == kind);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>true/false = allumé/éteint, null = pas de radio de ce type.</summary>
    public static async Task<bool?> GetRadioAsync(WDR.RadioKind kind)
    {
        var r = await FindRadioAsync(kind);
        return r == null ? null : r.State == WDR.RadioState.On;
    }

    public static async Task<bool> SetRadioAsync(WDR.RadioKind kind, bool on)
    {
        try
        {
            var r = await FindRadioAsync(kind);
            if (r == null) return false;
            return await r.SetStateAsync(on ? WDR.RadioState.On : WDR.RadioState.Off) == WDR.RadioAccessStatus.Allowed;
        }
        catch
        {
            return false;
        }
    }

    // ---- Thème sombre -------------------------------------------------------------------

    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    public static bool IsDarkMode() => !Theme.IsLight();

    public static void SetDarkMode(bool dark)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(PersonalizeKey);
            k.SetValue("AppsUseLightTheme", dark ? 0 : 1, RegistryValueKind.DWord);
            k.SetValue("SystemUsesLightTheme", dark ? 0 : 1, RegistryValueKind.DWord);
            // Prévient Windows et les applis que le thème a changé
            SendMessageTimeout(new IntPtr(0xFFFF), 0x001A, IntPtr.Zero, "ImmersiveColorSet", 0x0002, 200, out _);
        }
        catch
        {
            // ignoré
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, string lParam,
        uint flags, uint timeout, out IntPtr result);

    // ---- Réseau --------------------------------------------------------------------------

    /// <summary>Type de connexion active : "Ethernet", "Wi-Fi" ou null (hors ligne).</summary>
    private static string? _connection;
    private static bool _connectionDirty = true;
    private static long _connectionAt;
    private static bool _watching;

    /// <summary>Type de connexion, mis en cache : recalculé quand le réseau change (ou toutes les 2 min).</summary>
    public static string? ActiveConnection()
    {
        if (!_watching)
        {
            _watching = true;
            System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += (_, _) => _connectionDirty = true;
            System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged += (_, _) => _connectionDirty = true;
        }
        if (_connectionDirty || Environment.TickCount64 - _connectionAt > 120_000)
        {
            _connection = DetectConnection();
            _connectionDirty = false;
            _connectionAt = Environment.TickCount64;
        }
        return _connection;
    }

    private static string? DetectConnection()
    {
        try
        {
            string? best = null;
            foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                var t = ni.NetworkInterfaceType;
                if (t is System.Net.NetworkInformation.NetworkInterfaceType.Loopback
                      or System.Net.NetworkInformation.NetworkInterfaceType.Tunnel) continue;
                var d = (ni.Description + " " + ni.Name).ToLowerInvariant();
                if (d.Contains("virtual") || d.Contains("vmware") || d.Contains("hyper-v") || d.Contains("vpn") ||
                    d.Contains("bluetooth") || d.Contains("loopback")) continue;
                if (ni.GetIPProperties().GatewayAddresses.Count == 0) continue; // pas d'accès au réseau
                if (t == System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211) return "Wi-Fi";
                best ??= "Ethernet";
            }
            return best;
        }
        catch
        {
            return null;
        }
    }

    // ---- Économiseur d'énergie -------------------------------------------------------

    /// <summary>true = activé, false = désactivé, null = indisponible.</summary>
    public static bool? EnergySaver()
    {
        try
        {
            return global::Windows.System.Power.PowerManager.EnergySaverStatus switch
            {
                global::Windows.System.Power.EnergySaverStatus.On => true,
                global::Windows.System.Power.EnergySaverStatus.Off => false,
                _ => null,
            };
        }
        catch
        {
            return null;
        }
    }

    // ---- Batterie -------------------------------------------------------------------------

    /// <summary>(pourcentage, en charge) ou null sur un PC fixe.</summary>
    public static (int percent, bool charging)? Battery()
    {
        var p = WF.SystemInformation.PowerStatus;
        if (p.BatteryChargeStatus.HasFlag(WF.BatteryChargeStatus.NoSystemBattery) ||
            p.BatteryChargeStatus == WF.BatteryChargeStatus.Unknown)
            return null;
        return ((int)Math.Round(p.BatteryLifePercent * 100), p.PowerLineStatus == WF.PowerLineStatus.Online);
    }
}
