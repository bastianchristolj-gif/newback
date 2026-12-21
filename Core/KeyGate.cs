namespace LightStart;

/// <summary>
/// Décide quoi faire de chaque touche vue par le crochet clavier : la laisser à Windows, l'avaler,
/// ouvrir un panneau newback. Aucun appel à Windows ici : tout est passé en paramètre, donc testable.
/// </summary>
internal sealed class KeyGate
{
    public enum Panel { None, Start, QuickSettings, PowerMenu }

    /// <param name="Swallow">La touche n'arrive pas à Windows.</param>
    /// <param name="MaskWin">Relâcher Win derrière une touche neutre (sinon le menu de Windows s'ouvre).</param>
    public readonly record struct Act(bool Swallow = false, bool MaskWin = false, Panel Open = Panel.None);

    private const uint LWin = 0x5B, RWin = 0x5C, Escape = 0x1B, A = 0x41, X = 0x58;

    /// <summary>Remplacer la touche Windows, Ctrl + Échap et Win + X.</summary>
    public bool WinKey { get; set; } = true;
    /// <summary>Remplacer Win + A.</summary>
    public bool QuickSettings { get; set; } = true;

    public bool WinDown { get; private set; }
    private bool _combo, _maskOnRelease;
    private uint _swallowUp;
    private long _last;

    /// <summary>Oublie les touches en cours (session verrouillée ou déverrouillée).</summary>
    public void Reset()
    {
        WinDown = _combo = _maskOnRelease = false;
        _swallowUp = 0;
    }

    public Act On(uint vk, bool down, long now, bool ctrl, bool shift, bool alt, bool winHeld)
    {
        // Win + L, demande administrateur… : Windows change d'écran et le relâchement de Win n'arrive jamais.
        // Sans ça, l'appli croirait Win toujours enfoncée et avalerait les lettres « a » et « x ».
        if (WinDown && !winHeld && now - _last > 1500) Reset();
        _last = now;

        if (vk is LWin or RWin)
        {
            if (down)
            {
                if (!WinDown) { WinDown = true; _combo = false; _maskOnRelease = false; }
                return default;
            }
            bool alone = WinDown && !_combo;
            bool mask = (alone && WinKey) || _maskOnRelease;
            WinDown = false;
            _maskOnRelease = false;
            return mask ? new Act(true, true, alone ? Panel.Start : Panel.None) : default;
        }
        if (down && WinKey && vk == Escape && !WinDown && ctrl && !shift && !alt) return Take(Escape, Panel.Start);
        if (!down && _swallowUp != 0 && vk == _swallowUp)
        {
            _swallowUp = 0;
            return new Act(true);
        }
        if (down && WinDown)
        {
            _combo = true; // Win + autre touche : Windows gère…
            if (ctrl || shift || alt) return default; // Win + Maj + S, Win + Ctrl + D…
            if (QuickSettings && vk == A) { _maskOnRelease = true; return Take(A, Panel.QuickSettings); }
            if (WinKey && vk == X) { _maskOnRelease = true; return Take(X, Panel.PowerMenu); }
        }
        return default;
    }

    /// <summary>Avale la touche ; le panneau ne s'ouvre qu'au premier appui, pas à la répétition automatique.</summary>
    private Act Take(uint vk, Panel panel)
    {
        bool repeat = _swallowUp == vk;
        _swallowUp = vk;
        return new Act(true, false, repeat ? Panel.None : panel);
    }
}