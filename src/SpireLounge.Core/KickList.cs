using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace SpireLounge.Core;

/// <summary>
/// The players the host sent away from one room (#65). A player on the list is turned away when they try to come back
/// into the same room (the host's handshake check, patch #5). The list belongs to one lobby: a new room starts empty
/// ("opening the room again lets them back in"). Not saved anywhere.
/// </summary>
public sealed class KickList
{
    /// <summary>Plenty for a 4-player room; a host who kicks more than this forgets the oldest.</summary>
    public const int Max = 64;

    private readonly List<ulong> _ids = new();

    public int Count => _ids.Count;

    public IReadOnlyList<ulong> All => _ids;

    /// <summary>Adds <paramref name="steamId"/>; false for 0 or someone already on the list.</summary>
    public bool Add(ulong steamId)
    {
        if (steamId == 0 || _ids.Contains(steamId)) return false;
        if (_ids.Count >= Max) _ids.RemoveAt(0);
        _ids.Add(steamId);
        return true;
    }

    public bool Contains(ulong steamId) => steamId != 0 && _ids.Contains(steamId);
}

/// <summary>Who the host can send away (#65), kept out of the UI so it can be tested.</summary>
public static class Kicks
{
    /// <summary>
    /// True when the host can send <paramref name="target"/> away from a room at <paramref name="stage"/>: only from a
    /// new run's lobby (a saved run needs its players back to go on; in a run the game keeps the player's character
    /// and lets them rejoin), and never the host themself.
    /// </summary>
    public static bool CanKick(RoomStage stage, ulong target, ulong host) =>
        stage == RoomStage.Lobby && target != 0 && target != host;
}

/// <summary>
/// The room's sent-away list as other players read it (#71, <see cref="LobbyKeys.Kicked"/>): one mark per player,
/// the first 8 hex digits of SHA-256("&lt;lobby id&gt;:&lt;steam id&gt;"). A player checks the mark of their own id; nobody
/// reads Steam ids off the room. The lobby id is mixed in, so one player's marks differ from room to room and can't
/// be followed across rooms. 32 bits: a stranger matching by chance is about one in a hundred million per room.
/// </summary>
public static class KickMarks
{
    /// <summary>Most marks a room publishes (the newest); the host's own check keeps everyone it sent away.</summary>
    public const int MaxPublished = 16;

    private const int MarkLength = 8;

    /// <summary>Longest value a reader looks at.</summary>
    public const int MaxEncodedChars = MaxPublished * (MarkLength + 1);

    public static string Mark(ulong lobbyId, ulong steamId)
    {
        byte[] hash = SHA256.HashData(Encoding.ASCII.GetBytes(
            lobbyId.ToString(CultureInfo.InvariantCulture) + ":" + steamId.ToString(CultureInfo.InvariantCulture)));
        return Convert.ToHexString(hash, 0, MarkLength / 2).ToLowerInvariant();
    }

    /// <summary><c>sl.kick</c> for <paramref name="kicked"/> (oldest first): the newest <see cref="MaxPublished"/>; null for none or no lobby.</summary>
    public static string? Encode(ulong lobbyId, IEnumerable<ulong>? kicked)
    {
        if (lobbyId == 0 || kicked == null) return null;
        List<ulong> ids = kicked.Where(id => id != 0).Distinct().ToList();
        if (ids.Count == 0) return null;
        return string.Join(",", ids.Skip(Math.Max(0, ids.Count - MaxPublished)).Select(id => Mark(lobbyId, id)));
    }

    /// <summary>Reads <c>sl.kick</c> without trusting it: only 8-digit lowercase hex marks, at most <see cref="MaxPublished"/>.</summary>
    public static IReadOnlyList<string> Decode(string? text)
    {
        var list = new List<string>();
        if (string.IsNullOrEmpty(text) || text.Length > MaxEncodedChars) return list;
        foreach (string mark in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (list.Count >= MaxPublished) break;
            if (mark.Length == MarkLength && mark.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f') && !list.Contains(mark)) list.Add(mark);
        }
        return list;
    }

    /// <summary>True when the host of <paramref name="room"/> sent <paramref name="steamId"/> away from it.</summary>
    public static bool SentAway(RoomInfo room, ulong steamId) =>
        steamId != 0 && room.KickedMarks.Count > 0 && room.KickedMarks.Contains(Mark(room.LobbyId, steamId));
}
