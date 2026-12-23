using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>One player of the host's new-run lobby, as the game holds it: Steam id, seat, character id.</summary>
public readonly record struct SeatCharacter(ulong SteamId, int Seat, string Character);

/// <summary>
/// The character list the host writes into <c>sl.ch</c> (#102). The game's lobby and Steam's lobby are two lists
/// that change at different moments: a player Steam already let go can still hold a seat in the game for a moment,
/// and the published list once ran ahead of the member count (test-041: "Ironclad, Ironclad" at 1/4).
/// </summary>
public static class RoomCharacters
{
    /// <summary>
    /// The characters in seat order, of the players who are also in the Steam lobby. An empty
    /// <paramref name="steamMembers"/> (Steam didn't say) keeps every seat. Players without a character are left out.
    /// </summary>
    public static List<string> Published(IEnumerable<SeatCharacter> seats, IReadOnlyCollection<ulong> steamMembers)
    {
        var members = steamMembers.Count > 0 ? new HashSet<ulong>(steamMembers) : null;
        return seats
            .Where(p => !string.IsNullOrEmpty(p.Character) && (members == null || members.Contains(p.SteamId)))
            .GroupBy(p => p.SteamId) // one entry per player, whatever the game list held
            .Select(g => g.First())
            .OrderBy(p => p.Seat)
            .Select(p => p.Character)
            .ToList();
    }
}
