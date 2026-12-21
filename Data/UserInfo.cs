using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace LightStart;

/// <summary>Nom affiché et photo du compte Windows.</summary>
internal static class UserInfo
{
    public static string DisplayName()
    {
        try
        {
            if (Native.NetUserGetInfo(null, Environment.UserName, 10, out var buf) == 0 && buf != IntPtr.Zero)
            {
                try
                {
                    var info = Marshal.PtrToStructure<Native.USER_INFO_10>(buf);
                    if (!string.IsNullOrWhiteSpace(info.usri10_full_name)) return info.usri10_full_name.Trim();
                }
                finally
                {
                    Native.NetApiBufferFree(buf);
                }
            }
        }
        catch
        {
            // ignoré
        }
        return Environment.UserName;
    }

    public static string Initials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "?";
        if (parts.Length == 1) return char.ToUpperInvariant(parts[0][0]).ToString();
        return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[^1][0])}";
    }

    /// <summary>Photo du compte (compte Microsoft ou local), ou null si aucune.</summary>
    public static ImageSource? Picture()
    {
        // 1. Images déclarées par Windows pour ce compte (plusieurs tailles).
        try
        {
            var sid = WindowsIdentity.GetCurrent().User?.Value;
            if (sid != null)
            {
                using var k = Registry.LocalMachine.OpenSubKey(
                    $@"SOFTWARE\Microsoft\Windows\CurrentVersion\AccountPicture\Users\{sid}");
                if (k != null)
                {
                    foreach (var size in new[] { "Image192", "Image208", "Image240", "Image424", "Image448", "Image96", "Image64" })
                    {
                        if (k.GetValue(size) is string path && File.Exists(path))
                        {
                            var img = Load(path);
                            if (img != null) return img;
                        }
                    }
                }
            }
        }
        catch
        {
            // ignoré
        }

        // 2. API (non documentée mais stable) du shell.
        try
        {
            var sb = new StringBuilder(260);
            if (Native.SHGetUserPicturePath(null, 0x80000000, sb, sb.Capacity) == 0 && File.Exists(sb.ToString()))
                return Load(sb.ToString());
        }
        catch
        {
            // ignoré
        }
        return null;
    }

    private static ImageSource? Load(string path)
    {
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bi.UriSource = new Uri(path);
            bi.DecodePixelWidth = 128;
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch
        {
            return null;
        }
    }
}
