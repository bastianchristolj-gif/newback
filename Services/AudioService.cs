using System;
using System.Runtime.InteropServices;

namespace LightStart;

/// <summary>Volume et sourdine de la sortie audio par défaut (API Core Audio de Windows).</summary>
internal static class AudioService
{
    private static IAudioEndpointVolume? _endpoint;

    /// <summary>Récupère la sortie audio actuelle (à appeler à chaque ouverture du panneau).</summary>
    public static void Refresh()
    {
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            Marshal.ThrowExceptionForHR(enumerator.GetDefaultAudioEndpoint(0 /* eRender */, 1 /* eMultimedia */, out var device));
            var iid = typeof(IAudioEndpointVolume).GUID;
            Marshal.ThrowExceptionForHR(device.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out var obj));
            _endpoint = (IAudioEndpointVolume)obj;
        }
        catch
        {
            _endpoint = null; // aucune sortie audio
        }
    }

    public static bool Available => _endpoint != null;

    /// <summary>Volume entre 0 et 100, ou null si indisponible.</summary>
    public static int? GetVolume()
    {
        try
        {
            if (_endpoint == null || _endpoint.GetMasterVolumeLevelScalar(out float v) != 0) return null;
            return (int)Math.Round(v * 100);
        }
        catch { return null; }
    }

    public static void SetVolume(int percent)
    {
        try
        {
            var ctx = Guid.Empty;
            _endpoint?.SetMasterVolumeLevelScalar(Math.Clamp(percent, 0, 100) / 100f, ref ctx);
        }
        catch { }
    }

    public static bool GetMute()
    {
        try { return _endpoint != null && _endpoint.GetMute(out bool m) == 0 && m; }
        catch { return false; }
    }

    public static void SetMute(bool mute)
    {
        try
        {
            var ctx = Guid.Empty;
            _endpoint?.SetMute(mute, ref ctx);
        }
        catch { }
    }

    // ---- Interop COM -------------------------------------------------------------------

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorCom { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
            [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float levelDb, ref Guid context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
        [PreserveSig] int GetMasterVolumeLevel(out float levelDb);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float levelDb, ref Guid context);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float levelDb);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
