using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>
/// Keeps a room in the list through one missed search (#16, test-002 observation 3). Steam's lobby search sometimes
/// leaves out a public room for one refresh (seen as "1 → 0 → 1" while the host was in the lobby), so a room that was
/// there a moment ago is shown from its last result once more. It goes when it is missing
/// <see cref="MissesToDrop"/> searches in a row, when it was last seen more than <see cref="MaxCarrySeconds"/> ago,
/// or when its heartbeat is stale.
/// </summary>
public sealed class RoomPresence
{
    /// <summary>A room is dropped when this many searches in a row did not return it.</summary>
    public const int MissesToDrop = 2;

    /// <summary>A room not returned for longer than this is never carried (the list was closed meanwhile).</summary>
    public const int MaxCarrySeconds = 45;

    private sealed class Seen
    {
        public required RoomInfo Room;
        public long LastSeenUnix;
        public int Misses;
    }

    private readonly Dictionary<ulong, Seen> _seen = new();

    /// <summary>
    /// The rooms of this search plus the rooms carried over from earlier ones. <paramref name="carried"/> lists the
    /// carried rooms (for the log).
    /// </summary>
    public List<RoomInfo> Apply(IReadOnlyList<RoomInfo> found, long nowUnix, out List<RoomInfo> carried)
    {
        var result = new List<RoomInfo>(found);
        var foundIds = new HashSet<ulong>();
        foreach (RoomInfo r in found)
        {
            foundIds.Add(r.LobbyId);
            _seen[r.LobbyId] = new Seen { Room = r, LastSeenUnix = nowUnix, Misses = 0 };
        }

        carried = new List<RoomInfo>();
        foreach (ulong id in _seen.Keys.Where(id => !foundIds.Contains(id)).ToList())
        {
            Seen s = _seen[id];
            s.Misses++;
            if (s.Misses >= MissesToDrop || nowUnix - s.LastSeenUnix > MaxCarrySeconds || RoomList.IsStale(s.Room, nowUnix))
            {
                _seen.Remove(id);
                continue;
            }
            carried.Add(s.Room);
        }
        result.AddRange(carried);
        return result;
    }

    /// <summary>Forgets a room at once, e.g. after a join found it gone.</summary>
    public void Forget(ulong lobbyId) => _seen.Remove(lobbyId);

    public void Clear() => _seen.Clear();
}
