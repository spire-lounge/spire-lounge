using System;
using Godot;
using SpireLounge.Core;
using SpireLounge.Host;

namespace SpireLounge.UI;

/// <summary>
/// Streamer mode (#132): the code is hidden and given out with a copy button. When on,
/// every place the Lounge draws a room code shows ●●●●●● (<see cref="RoomCodeShow"/>): the hosting settings, the bar on
/// the lobby screen, the Join with Code field. The code goes out through [Copy] only. Saved in the Lounge settings and
/// switched in the Lounge's settings panel; open screens follow <see cref="Changed"/>.
/// </summary>
internal static class StreamerMode
{
    public static bool On => LoungeSettings.Current.StreamerMode;

    /// <summary>Raised after the mode changed (on the main thread, from the settings panel).</summary>
    public static event Action? Changed;

    public static void Set(bool on)
    {
        if (on == On) return;
        LoungeSettings.Current.StreamerMode = on;
        LoungeSettings.Current.Save();
        LoungeLog.Info("streamer mode " + (on ? "on: room codes hidden" : "off"));
        Changed?.Invoke();
    }

    /// <summary>The mask symbol <paramref name="font"/> can draw (●, else •, else *).</summary>
    public static char Mask(Font? font) => RoomCodeShow.MaskChar(font == null ? null : c => font.HasChar(c));

    /// <summary>The code as the Lounge draws it in <paramref name="font"/>: masked when streamer mode is on.</summary>
    public static string? Shown(string? code, Font? font) => RoomCodeShow.Shown(code, On, Mask(font));

    /// <summary>
    /// Puts the code on the clipboard. The log says that it was copied, not what (the code is in the hosting lines
    /// already, and a log can end up on a stream too).
    /// </summary>
    public static void Copy(string code, string where)
    {
        DisplayServer.ClipboardSet(code);
        LoungeLog.Info($"room code copied ({where})");
    }

    /// <summary>
    /// Puts the room's Steam join link (#163) on the clipboard: the lobby it has right now. The link is never drawn, and
    /// the log only says that it was copied. False when the room is gone.
    /// </summary>
    public static bool CopyLink(HostSession session, string where)
    {
        if (session.JoinLink is not { } link) return false;
        DisplayServer.ClipboardSet(link);
        LoungeLog.Info($"join link copied ({where})");
        return true;
    }
}
