using System;
using System.Threading;

namespace LightStart;

/// <summary>
/// Luminosité de l'écran intégré (portables) via WMI.
/// Les écrans externes ne la gèrent généralement pas : le curseur est alors masqué.
/// </summary>
internal static class BrightnessService
{
    private static readonly object Gate = new();
    private static int _pending = -1;
    private static bool _working;

    /// <summary>Luminosité 0-100, ou null si l'écran ne la gère pas. Lent (WMI) : à appeler hors du thread UI.</summary>
    public static int? Get()
    {
        try
        {
            dynamic svc = Connect();
            dynamic set = svc.ExecQuery("SELECT CurrentBrightness FROM WmiMonitorBrightness");
            if ((int)set.Count == 0) return null;
            dynamic item = set.ItemIndex(0);
            return Convert.ToInt32((object)item.CurrentBrightness);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Demande une luminosité ; les demandes rapprochées (glisser le curseur) sont regroupées.</summary>
    public static void Set(int percent)
    {
        lock (Gate)
        {
            _pending = Math.Clamp(percent, 0, 100);
            if (_working) return;
            _working = true;
        }
        var t = new Thread(Worker) { IsBackground = true, Name = "LightStart.Brightness" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    private static void Worker()
    {
        try
        {
            dynamic svc = Connect();
            while (true)
            {
                int value;
                lock (Gate)
                {
                    value = _pending;
                    _pending = -1;
                    if (value < 0) { _working = false; return; }
                }
                dynamic obj = svc.ExecQuery("SELECT * FROM WmiMonitorBrightnessMethods").ItemIndex(0);
                dynamic inParams = obj.Methods_.Item("WmiSetBrightness").InParameters.SpawnInstance_();
                inParams.Properties_.Item("Timeout").Value = 1;
                inParams.Properties_.Item("Brightness").Value = (byte)value;
                obj.ExecMethod_("WmiSetBrightness", inParams);
            }
        }
        catch
        {
            lock (Gate) _working = false;
        }
    }

    private static dynamic Connect()
    {
        var type = Type.GetTypeFromProgID("WbemScripting.SWbemLocator")
                   ?? throw new InvalidOperationException("WMI indisponible");
        dynamic locator = Activator.CreateInstance(type)!;
        return locator.ConnectServer(".", "root\\wmi");
    }
}
