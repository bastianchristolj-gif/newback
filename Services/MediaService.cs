using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WMC = global::Windows.Media.Control;

namespace LightStart;

/// <summary>Ce qui est en cours de lecture dans un lecteur (navigateur, Spotify, lecteur vidéo…).</summary>
internal sealed class MediaInfo
{
    public string Title { get; init; } = "";
    public string Artist { get; init; } = "";
    public string SourceApp { get; init; } = "";
    public bool Playing { get; init; }
    public bool CanPrevious { get; init; }
    public bool CanNext { get; init; }
    public bool CanSeek { get; init; }
    public TimeSpan Position { get; init; }
    public TimeSpan Duration { get; init; }
    public ImageSource? Cover { get; init; }
    /// <summary>Couleur dominante de la pochette (pour teinter le lecteur).</summary>
    public Color? CoverColor { get; init; }
    /// <summary>Aléatoire : null = non géré par le lecteur.</summary>
    public bool? Shuffle { get; init; }
    /// <summary>Répétition : null = non gérée, 0 = aucune, 1 = morceau, 2 = liste.</summary>
    public int? Repeat { get; init; }
    /// <summary>Numéro du lecteur affiché (0…) et nombre de lecteurs actifs.</summary>
    public int Index { get; init; }
    public int Count { get; init; }
}

/// <summary>
/// Contrôle la lecture multimédia de Windows (même source que les paramètres rapides).
/// Plusieurs lecteurs peuvent être actifs : on peut passer de l'un à l'autre.
/// </summary>
internal static class MediaService
{
    private static WMC.GlobalSystemMediaTransportControlsSessionManager? _manager;
    private static string? _selectedApp;    // lecteur choisi avec les flèches (null = celui de Windows)
    private static string _lastCoverKey = "";
    private static ImageSource? _lastCover;
    private static Color? _lastCoverColor;
    private static int _coverTries;
    private static long _coverTriedAt;
    private static readonly System.Threading.SemaphoreSlim Gate = new(1, 1);
    private static MediaInfo? _lastInfo;
    private static long _lastInfoAt;

    private static async Task<WMC.GlobalSystemMediaTransportControlsSessionManager> ManagerAsync()
    {
        if (_manager != null) return _manager;
        var m = await WMC.GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        if (_manager != null) return _manager; // demandé deux fois en même temps
        _manager = m;
        m.CurrentSessionChanged += (_, _) => Signal();
        m.SessionsChanged += (_, _) => { WatchSessions(); Signal(); };
        WatchSessions();
        return m;
    }

    // ---- Windows prévient (morceau, lecture, pause, lecteur ouvert ou fermé) : pas besoin de demander sans arrêt ----
    /// <summary>Quelque chose a changé dans la lecture (appelé sur le fil de l'interface, changements rapprochés regroupés).</summary>
    public static event Action? Changed;

    private static readonly object WatchLock = new();
    private static WMC.GlobalSystemMediaTransportControlsSession[] _watched = Array.Empty<WMC.GlobalSystemMediaTransportControlsSession>();
    private static int _signaled;

    private static void OnProperties(WMC.GlobalSystemMediaTransportControlsSession s, WMC.MediaPropertiesChangedEventArgs e) => Signal();
    private static void OnPlayback(WMC.GlobalSystemMediaTransportControlsSession s, WMC.PlaybackInfoChangedEventArgs e) => Signal();

    private static void WatchSessions()
    {
        lock (WatchLock)
        {
            foreach (var s in _watched)
            {
                try { s.MediaPropertiesChanged -= OnProperties; s.PlaybackInfoChanged -= OnPlayback; }
                catch { /* lecteur déjà fermé */ }
            }
            try { _watched = _manager?.GetSessions().ToArray() ?? Array.Empty<WMC.GlobalSystemMediaTransportControlsSession>(); }
            catch { _watched = Array.Empty<WMC.GlobalSystemMediaTransportControlsSession>(); }
            foreach (var s in _watched)
            {
                try { s.MediaPropertiesChanged += OnProperties; s.PlaybackInfoChanged += OnPlayback; }
                catch { /* idem */ }
            }
        }
    }

    private static async void Signal()
    {
        if (System.Threading.Interlocked.Exchange(ref _signaled, 1) == 1) return;
        await Task.Delay(300).ConfigureAwait(false);
        _signaled = 0;
        System.Windows.Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            Invalidate();
            Changed?.Invoke();
        });
    }

    /// <summary>Rythme de vérification quand rien n'est ouvert : rare, sauf si une pochette se fait attendre.</summary>
    public static TimeSpan SafetyRate =>
        TimeSpan.FromSeconds(_lastInfo != null && _lastCover == null && _coverTries < 15 ? 3 : 20);

    /// <summary>Lecteur affiché + liste de tous les lecteurs.</summary>
    private static async Task<(WMC.GlobalSystemMediaTransportControlsSession? session, int index, int count)> PickAsync()
    {
        var m = await ManagerAsync();
        var sessions = m.GetSessions().ToList();
        if (sessions.Count == 0) return (null, 0, 0);

        int index = -1;
        if (_selectedApp != null)
            index = sessions.FindIndex(s => s.SourceAppUserModelId == _selectedApp);
        if (index < 0)
        {
            _selectedApp = null;
            var current = m.GetCurrentSession();
            index = current == null ? 0 : Math.Max(0, sessions.FindIndex(s => s.SourceAppUserModelId == current.SourceAppUserModelId));
        }
        return (sessions[index], index, sessions.Count);
    }

    /// <summary>Passe au lecteur suivant (+1) ou précédent (-1).</summary>
    public static async Task SwitchAsync(int delta)
    {
        try
        {
            var m = await ManagerAsync();
            var sessions = m.GetSessions().ToList();
            if (sessions.Count < 2) return;
            var (_, index, _) = await PickAsync();
            int next = ((index + delta) % sessions.Count + sessions.Count) % sessions.Count;
            _selectedApp = sessions[next].SourceAppUserModelId;
            Invalidate();
        }
        catch
        {
            // ignoré
        }
    }

    /// <summary>
    /// Infos sur la lecture, ou null s'il n'y a aucun lecteur. Un seul appel à la fois (barre des tâches +
    /// centre de contrôle) ; un résultat de moins de 300 ms est réutilisé.
    /// </summary>
    public static async Task<MediaInfo?> GetAsync()
    {
        await Gate.WaitAsync();
        try
        {
            if (Environment.TickCount64 - _lastInfoAt < 300) return _lastInfo;
            _lastInfo = await GetCoreAsync();
            _lastInfoAt = Environment.TickCount64;
            return _lastInfo;
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>À appeler après une commande (lecture, suivant…) pour ne pas réutiliser l'ancien état.</summary>
    public static void Invalidate() => _lastInfoAt = 0;

    private static async Task<MediaInfo?> GetCoreAsync()
    {
        try
        {
            var (session, index, count) = await PickAsync();
            if (session == null) return null;

            var props = await session.TryGetMediaPropertiesAsync();
            var playback = session.GetPlaybackInfo();
            var controls = playback.Controls;
            bool playing = playback.PlaybackStatus == WMC.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            // Progression : Windows ne la met pas à jour en continu, on l'extrapole pendant la lecture.
            var timeline = session.GetTimelineProperties();
            var duration = timeline.EndTime - timeline.StartTime;
            var position = timeline.Position - timeline.StartTime;
            if (playing && timeline.LastUpdatedTime > DateTimeOffset.MinValue)
                position += DateTimeOffset.Now - timeline.LastUpdatedTime;
            if (position < TimeSpan.Zero) position = TimeSpan.Zero;
            if (duration > TimeSpan.Zero && position > duration) position = duration;

            // Pochette : rechargée quand le morceau change. Les navigateurs (YouTube…) envoient souvent la miniature
            // de la vidéo un peu APRÈS le titre : tant qu'elle manque, on réessaie (toutes les 2 s, 15 fois max).
            string key = session.SourceAppUserModelId + "|" + props.Title + "|" + props.Artist;
            bool retry = key == _lastCoverKey && _lastCover == null && _coverTries < 15 &&
                         Environment.TickCount64 - _coverTriedAt > 2000;
            if (key != _lastCoverKey || retry)
            {
                if (key != _lastCoverKey) _coverTries = 0;
                _lastCoverKey = key;
                _coverTries++;
                _coverTriedAt = Environment.TickCount64;
                if (props.Thumbnail == null && retry)
                    props = await session.TryGetMediaPropertiesAsync(); // relire : la miniature est peut-être arrivée
                _lastCover = props.Thumbnail != null ? await LoadCoverAsync(props.Thumbnail) : null;
                _lastCoverColor = _lastCover is BitmapSource bs ? DominantColor(bs) : null;
            }

            return new MediaInfo
            {
                Title = props.Title ?? "",
                Artist = props.Artist ?? "",
                SourceApp = session.SourceAppUserModelId ?? "",
                Playing = playing,
                CanPrevious = controls.IsPreviousEnabled,
                CanNext = controls.IsNextEnabled,
                CanSeek = controls.IsPlaybackPositionEnabled && duration > TimeSpan.Zero,
                Position = position,
                Duration = duration > TimeSpan.Zero ? duration : TimeSpan.Zero,
                Cover = _lastCover,
                CoverColor = _lastCoverColor,
                Index = index,
                Count = count,
                Shuffle = controls.IsShuffleEnabled ? playback.IsShuffleActive ?? false : null,
                Repeat = controls.IsRepeatEnabled
                    ? playback.AutoRepeatMode switch
                    {
                        global::Windows.Media.MediaPlaybackAutoRepeatMode.Track => 1,
                        global::Windows.Media.MediaPlaybackAutoRepeatMode.List => 2,
                        _ => 0,
                    }
                    : null,
            };
        }
        catch
        {
            return null;
        }
    }

    private static async Task<ImageSource?> LoadCoverAsync(global::Windows.Storage.Streams.IRandomAccessStreamReference reference)
    {
        try
        {
            using var ras = await reference.OpenReadAsync();
            using var stream = ras.AsStream();
            var ms = new MemoryStream();
            await stream.CopyToAsync(ms);
            ms.Position = 0;
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.DecodePixelWidth = 200;
            bi.StreamSource = ms;
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Couleur moyenne de l'image, en privilégiant les pixels colorés (les gris comptent moins).</summary>
    private static Color? DominantColor(BitmapSource src)
    {
        try
        {
            var small = new TransformedBitmap(src, new ScaleTransform(12.0 / src.PixelWidth, 12.0 / src.PixelHeight));
            var bgra = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
            int w = bgra.PixelWidth, h = bgra.PixelHeight;
            var px = new byte[w * h * 4];
            bgra.CopyPixels(px, w * 4, 0);
            double r = 0, g = 0, b = 0, total = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                int bb = px[i], gg = px[i + 1], rr = px[i + 2];
                int max = Math.Max(rr, Math.Max(gg, bb)), min = Math.Min(rr, Math.Min(gg, bb));
                double weight = 0.15 + (max - min) / 255.0; // saturation
                r += rr * weight; g += gg * weight; b += bb * weight; total += weight;
            }
            if (total <= 0) return null;
            return Color.FromRgb((byte)(r / total), (byte)(g / total), (byte)(b / total));
        }
        catch
        {
            return null;
        }
    }

    // ---- Commandes : API Windows, et touches multimédia en secours ----------------------

    public static Task PlayPauseAsync() => CommandAsync(s => s.TryTogglePlayPauseAsync().AsTask(), 0xB3);
    public static Task NextAsync() => CommandAsync(s => s.TrySkipNextAsync().AsTask(), 0xB0);
    public static Task PreviousAsync() => CommandAsync(s => s.TrySkipPreviousAsync().AsTask(), 0xB1);

    private static async Task CommandAsync(Func<WMC.GlobalSystemMediaTransportControlsSession, Task<bool>> action, ushort mediaKey)
    {
        bool ok = false;
        try
        {
            var (session, _, _) = await PickAsync();
            if (session != null) ok = await action(session);
        }
        catch
        {
            ok = false;
        }
        if (!ok) SendMediaKey(mediaKey); // certains lecteurs ignorent l'API : la touche multimédia marche toujours
        Invalidate();
    }

    public static async Task ToggleShuffleAsync()
    {
        try
        {
            var (session, _, _) = await PickAsync();
            if (session == null) return;
            var info = session.GetPlaybackInfo();
            bool ok = false;
            if (info.Controls.IsShuffleEnabled)
                ok = await session.TryChangeShuffleActiveAsync(!(info.IsShuffleActive ?? false));
            // Spotify n'accepte pas cette commande de Windows : on utilise son raccourci (Ctrl + S)
            if (!ok) ok = await SpotifyShortcutAsync(session.SourceAppUserModelId, 0x53);
            Invalidate();
        }
        catch
        {
            // ignoré
        }
    }

    /// <summary>Répétition : aucune → liste → morceau → aucune.</summary>
    public static async Task CycleRepeatAsync()
    {
        try
        {
            var (session, _, _) = await PickAsync();
            if (session == null) return;
            var info = session.GetPlaybackInfo();
            bool ok = false;
            if (info.Controls.IsRepeatEnabled)
            {
                var next = info.AutoRepeatMode switch
                {
                    global::Windows.Media.MediaPlaybackAutoRepeatMode.None => global::Windows.Media.MediaPlaybackAutoRepeatMode.List,
                    global::Windows.Media.MediaPlaybackAutoRepeatMode.List => global::Windows.Media.MediaPlaybackAutoRepeatMode.Track,
                    _ => global::Windows.Media.MediaPlaybackAutoRepeatMode.None,
                };
                ok = await session.TryChangeAutoRepeatModeAsync(next);
            }
            // Spotify : raccourci Ctrl + R
            if (!ok) await SpotifyShortcutAsync(session.SourceAppUserModelId, 0x52);
            Invalidate();
        }
        catch
        {
            // ignoré
        }
    }

    public static async Task SeekAsync(TimeSpan position)
    {
        try
        {
            var (session, _, _) = await PickAsync();
            if (session == null) return;
            var start = session.GetTimelineProperties().StartTime;
            await session.TryChangePlaybackPositionAsync((start + position).Ticks);
            Invalidate();
        }
        catch
        {
            // ignoré
        }
    }

    /// <summary>Le lecteur est-il Spotify (ou une version modifiée : Spotifast, SpotX…) ?</summary>
    public static bool IsSpotify(string? aumid) =>
        aumid != null && (aumid.Contains("spotify", StringComparison.OrdinalIgnoreCase) ||
                          aumid.Contains("spotifast", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Envoie Ctrl + touche à la fenêtre de Spotify (aléatoire : S, répéter : R), puis rend le premier plan
    /// à la fenêtre d'avant. Ne fait rien si ce n'est pas Spotify ou si sa fenêtre est introuvable.
    /// </summary>
    private static async Task<bool> SpotifyShortcutAsync(string? aumid, ushort key)
    {
        if (!IsSpotify(aumid)) return false;
        var win = WindowService.List().FirstOrDefault(w =>
            System.IO.Path.GetFileNameWithoutExtension(w.ExePath).Contains("spotify", StringComparison.OrdinalIgnoreCase));
        if (win == null) return false;

        var previous = Native.GetForegroundWindow();
        WindowService.Activate(win.Hwnd);
        await Task.Delay(120);
        if (Native.GetForegroundWindow() != win.Hwnd) return false;
        var m = InputHooks.Marker;
        var inputs = new[]
        {
            Native.Key(0x11, false, m), Native.Key(key, false, m),
            Native.Key(key, true, m), Native.Key(0x11, true, m),
        };
        Native.SendInput((uint)inputs.Length, inputs, System.Runtime.InteropServices.Marshal.SizeOf<Native.INPUT>());
        await Task.Delay(120);
        if (previous != IntPtr.Zero && previous != win.Hwnd) Native.ForceForeground(previous);
        return true;
    }

    private static void SendMediaKey(ushort vk)
    {
        var inputs = new[]
        {
            Native.Key(vk, false, IntPtr.Zero, extended: true),
            Native.Key(vk, true, IntPtr.Zero, extended: true),
        };
        Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Native.INPUT>());
    }
}
