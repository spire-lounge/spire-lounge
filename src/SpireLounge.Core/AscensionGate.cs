using System;
using System.Text;
using System.Text.RegularExpressions;

namespace SpireLounge.Core;

/// <summary>
/// "A room that doesn't take lower unlocks turns them away, whichever way they come" (#70): the room's
/// setting decides. With the option on, a player with a lower unlock comes in and plays at the room's ascension.
///
/// The Lounge list already keeps a player out of a room above their multiplayer unlock (#25), but the game's Join
/// Friend screen, a Steam invite and the friends list's Join Game don't ask the Lounge. Before #70 such a player got
/// in, and the game lowered the room to their unlock (<c>StartRunLobby.UpdateMaxMultiplayerAscension</c>) and left it
/// lowered when they went (#58). The host now checks every joining player: a player's unlock first reaches the host in
/// the join request (<c>ClientLobbyJoinRequestMessage.maxAscensionUnlocked</c>, after the handshake), and the host turns
/// the player away there, before the game adds them, so the room's ascension never moves.
/// A room that takes lower unlocks (<c>sl.al</c>, #58) lets them in and keeps the host's ascension.
/// </summary>
public static class AscensionGate
{
    /// <summary>
    /// True when a player whose multiplayer unlock is <paramref name="playerUnlock"/> is turned away from a room at
    /// <paramref name="roomAscension"/>: the room doesn't take lower unlocks and the player hasn't unlocked its ascension.
    /// </summary>
    public static bool TurnsAway(bool allowLower, int roomAscension, int playerUnlock) =>
        !allowLower && Math.Max(0, playerUnlock) < Math.Clamp(roomAscension, 0, RoomMatch.MaxAscension);

    /// <summary>Steam keeps at most this many bytes of a connection's close text.</summary>
    public const int MaxCloseTextBytes = 127;

    private const string RejectPrefix = "This room plays Ascension ";

    /// <summary>
    /// The close text a turned-away player gets. A player with this Lounge reads the ascension back out of it
    /// (<see cref="ReadRejectText"/>) and shows the Lounge's popup in their language; an older Lounge shows it as the
    /// game does for a mod mismatch, "1107 - &lt;this&gt;", so it is a whole English sentence.
    /// </summary>
    public static string RejectText(int roomAscension)
    {
        int a = Math.Clamp(roomAscension, 0, RoomMatch.MaxAscension);
        return $"{RejectPrefix}{a}. Unlock multiplayer Ascension {a} to join.";
    }

    private static readonly Regex RejectPattern = new(
        Regex.Escape(RejectPrefix) + @"(\d{1,2})\. Unlock multiplayer Ascension \1 to join\.",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// The room's ascension from a close text written by <see cref="RejectText"/>, anywhere in
    /// <paramref name="text"/> (the game's error string puts the Steam reason in front of it); null for anything else.
    /// </summary>
    public static int? ReadRejectText(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        Match m = RejectPattern.Match(text);
        if (!m.Success || !int.TryParse(m.Groups[1].Value, out int a) || a < 0 || a > RoomMatch.MaxAscension) return null;
        return a;
    }

    /// <summary>True when <see cref="RejectText"/> fits in a Steam close text for every ascension.</summary>
    public static bool FitsCloseText(int roomAscension) => Encoding.UTF8.GetByteCount(RejectText(roomAscension)) <= MaxCloseTextBytes;

    /// <summary>"A10" for the host's notice and the player's popup: the room's ascension or a player's unlock.</summary>
    public static string Tag(int ascension) => "A" + Math.Clamp(ascension, 0, RoomMatch.MaxAscension);
}
