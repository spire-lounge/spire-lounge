using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>One Steam friend playing this game in a lobby, as Steam's "game played" status says (#24).</summary>
/// <param name="InRun">The friend's rich presence says a run is going on (the game sets "#IN_RUN" when a run starts).</param>
public sealed record FriendPresence(ulong FriendSteamId, ulong LobbyId, bool InRun = false);

/// <summary>A lobby one or more friends are in, with those friends (sorted by Steam id).</summary>
public sealed record FriendLobby(ulong LobbyId, IReadOnlyList<ulong> Friends);

/// <summary>
/// Friends' rooms in the Lounge list (#24), so the Lounge can stand in for the game's Join Friend screen. The game finds
/// them from each friend's Steam "game played" status (the lobby id in it); the Lounge does the same, then reads each
/// lobby's data with one lobby data request. A lobby that carries live Lounge data is judged like any other room; any
/// other (vanilla, an older Lounge's friends-only room, stale data) becomes a "no Lounge info" room.
/// Rooms the Lounge search found and friends' rooms go into one table, one row per lobby.
/// </summary>
public static class FriendRooms
{
    /// <summary>
    /// The lobbies friends are in, one entry per lobby. A lobby where any friend is in a run is left out
    /// (<paramref name="inRun"/> counts them): its run started, and the game turns such a join away.
    /// </summary>
    public static List<FriendLobby> Lobbies(IEnumerable<FriendPresence> seen, out int inRun)
    {
        var lobbies = new List<FriendLobby>();
        inRun = 0;
        foreach (IGrouping<ulong, FriendPresence> g in seen.Where(p => p.LobbyId != 0 && p.FriendSteamId != 0).GroupBy(p => p.LobbyId))
        {
            if (g.Any(p => p.InRun))
            {
                inRun++;
                continue;
            }
            lobbies.Add(new FriendLobby(g.Key, g.Select(p => p.FriendSteamId).Distinct().OrderBy(id => id).ToArray()));
        }
        lobbies.Sort((a, b) => a.LobbyId.CompareTo(b.LobbyId));
        return lobbies;
    }

    /// <summary>
    /// The room for a friend's lobby. <paramref name="data"/> is the lobby's key/value data (null when Steam did not
    /// answer). Live Lounge data, listed or not, makes a normal room; anything else a room with only the friends.
    /// Nothing the host wrote is trusted more than in a listed room (design doc §7.1): it goes through the same decoder.
    /// </summary>
    public static RoomInfo Room(FriendLobby lobby, IReadOnlyDictionary<string, string>? data, long nowUnix)
    {
        RoomInfo? decoded = data == null ? null : LobbyCodec.Decode(lobby.LobbyId, data, requireListed: false);
        if (decoded != null && !RoomList.IsStale(decoded, nowUnix)) return decoded with { FriendsInRoom = lobby.Friends };
        return NoInfo(lobby);
    }

    /// <summary>
    /// A friend's lobby without Lounge data. Steam does not say who owns a lobby one isn't in, so the first friend in
    /// it stands in as the host (the game's Join Friend screen also shows the friend, not the owner).
    /// </summary>
    public static RoomInfo NoInfo(FriendLobby lobby) => new()
    {
        LobbyId = lobby.LobbyId,
        Protocol = 0,
        HasLoungeData = false,
        HostSteamId = lobby.Friends.Count > 0 ? lobby.Friends[0] : 0,
        Listed = false,
        Members = 0,
        MaxMembers = 0,
        FriendsInRoom = lobby.Friends,
    };

    /// <summary>
    /// Puts the friends' rooms into the rooms the Lounge search found: one room per lobby. When a lobby comes from
    /// both, the one with Lounge data wins (both with data: the newer heartbeat), and the friends in it are kept.
    /// Search rooms keep their order; friends' rooms the search did not have follow.
    /// </summary>
    public static List<RoomInfo> Merge(IEnumerable<RoomInfo> searched, IEnumerable<RoomInfo> friendRooms)
    {
        var result = new List<RoomInfo>();
        var index = new Dictionary<ulong, int>();
        foreach (RoomInfo r in searched.Concat(friendRooms))
        {
            if (!index.TryGetValue(r.LobbyId, out int i))
            {
                index[r.LobbyId] = result.Count;
                result.Add(r);
                continue;
            }
            RoomInfo old = result[i];
            RoomInfo best = Better(old, r);
            IReadOnlyList<ulong> friends = old.FriendsInRoom.Concat(r.FriendsInRoom).Distinct().OrderBy(id => id).ToArray();
            result[i] = best with { FriendsInRoom = friends };
        }
        return result;
    }

    private static RoomInfo Better(RoomInfo a, RoomInfo b)
    {
        if (a.HasLoungeData != b.HasLoungeData) return a.HasLoungeData ? a : b;
        return b.HeartbeatUnix > a.HeartbeatUnix ? b : a;
    }

    /// <summary>A friend is in the room, or hosts it: the "friends' rooms only" filter keeps it.</summary>
    public static bool HasFriend(RoomEntry e) => e.HostIsFriend || e.Room.FriendsInRoom.Count > 0;
}
