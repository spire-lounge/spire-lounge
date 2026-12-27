using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core.Chat;

/// <summary>
/// Who in the room can't see the room chat because they have no SpireLounge (#163: such players can join since 0.50.0).
/// Every Lounge that has the chat writes its language into the lobby as member data (<see cref="LobbyKeys.MemberLanguage"/>),
/// so a member without it has no Lounge. A player who just came gets <see cref="GraceSeconds"/> to write it. Once seen
/// with it, a player counts as having the Lounge for as long as this is the same lobby: Steam drops member data when
/// someone leaves, and a player who comes back into a run passes no lobby screen that would write it again.
/// Each player without it is reported once per lobby.
/// </summary>
public sealed class ChatAudience
{
    public const double GraceSeconds = 8;

    private readonly Dictionary<ulong, double> _firstSeen = new();
    private readonly HashSet<ulong> _hasLounge = new();
    private readonly HashSet<ulong> _reported = new();
    private ulong _lobby;

    /// <summary>Seen with the Lounge in this lobby since the last <see cref="Look"/> began on it.</summary>
    public bool Has(ulong lobby, ulong id) => lobby != 0 && lobby == _lobby && _hasLounge.Contains(id);

    /// <summary>
    /// One look at the <paramref name="members"/> of <paramref name="lobby"/> at <paramref name="now"/> (seconds): the
    /// players to report now. <paramref name="hasLounge"/> reads one member's data.
    /// </summary>
    public IReadOnlyList<ulong> Look(ulong lobby, ulong me, IReadOnlyCollection<ulong> members, Func<ulong, bool> hasLounge, double now)
    {
        if (lobby != _lobby)
        {
            _lobby = lobby;
            _firstSeen.Clear();
            _hasLounge.Clear();
            _reported.Clear();
        }
        var report = new List<ulong>();
        if (lobby == 0) return report;
        foreach (ulong id in members)
        {
            if (id == 0 || id == me || _hasLounge.Contains(id) || _reported.Contains(id)) continue;
            if (hasLounge(id)) _hasLounge.Add(id);
            else if (!_firstSeen.TryGetValue(id, out double since)) _firstSeen[id] = now;
            else if (now - since >= GraceSeconds && _reported.Add(id)) report.Add(id);
        }
        // Someone who left before the grace was over starts it again when they come back.
        foreach (ulong gone in _firstSeen.Keys.Where(id => !members.Contains(id)).ToList()) _firstSeen.Remove(gone);
        return report;
    }
}
