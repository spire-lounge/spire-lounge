using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>A room as the list shows it: decoded data plus what this player measured and decided.</summary>
/// <param name="HostIsFriend">The host is on this player's Steam friends list (shown with a friend mark).</param>
/// <param name="HostIsRecent">This player played a run with the host (#27): a "recent" mark when not a friend.</param>
public sealed record RoomEntry(RoomInfo Room, JoinCheck Check, int? PingMs, bool HostIsFriend = false, bool HostIsRecent = false);

/// <summary>The rows to show, plus what was left out and why (for the status line).</summary>
/// <param name="HiddenNotFriend">Rooms left out by the "friends' rooms only" filter.</param>
/// <param name="HiddenByPlayer">Hosts the player hid (#26) that have a live room now: "N hidden" on the status line.</param>
/// <param name="HiddenBlocked">Hosts the player blocked on Steam that have a live room now (log only).</param>
/// <param name="HiddenVersionBranch">The other branch all <paramref name="HiddenOtherVersion"/> rooms are on, or Unknown (<see cref="GameBranches.Common"/>, #161).</param>
public sealed record RoomListView(
    IReadOnlyList<RoomEntry> Rows, int HiddenOtherVersion, int HiddenStale, int HiddenNotFriend = 0, int HiddenByPlayer = 0, int HiddenBlocked = 0,
    GameBranch HiddenVersionBranch = GameBranch.Unknown);

/// <summary>
/// Turns raw rooms into the list the player sees (design doc §3.2, §5.5, §7.2):
/// drops abandoned rooms, rooms of hosts blocked on Steam or hidden by the player (#26), keeps one room per host,
/// optionally keeps only friends' rooms, hides other game versions unless asked, and sorts by "own room → joinable (✔)
/// → full → needs mod sync (⟳, fewer changes first) → no Lounge info (a friend's room, #24) → can't join (✖)", then
/// friends' rooms first, then rooms of people this player played with (#27), then ping. Quick join (#25) picks from these rows, so what is filtered here is never picked.
/// </summary>
public static class RoomList
{
    /// <param name="isFriend">Whether a Steam id is this player's friend; null means "nobody is".</param>
    /// <param name="friendsOnly">Keep only rooms whose host is a friend (and this player's own room).</param>
    /// <param name="isBlocked">Whether this player blocked a Steam id on Steam (design doc §7.2); null means "nobody".</param>
    /// <param name="isHidden">Whether this player hid a host in the Lounge (#26); null means "nobody".</param>
    /// <param name="isRecent">Whether this player played a run with a Steam id (#27); null means "nobody".</param>
    public static RoomListView Build(
        IEnumerable<RoomInfo> rooms,
        LocalProfile me,
        long nowUnix,
        Func<RoomInfo, int?> estimatePing,
        bool showOtherVersions = false,
        Func<ulong, bool>? isFriend = null,
        bool friendsOnly = false,
        Func<ulong, bool>? isBlocked = null,
        Func<ulong, bool>? isHidden = null,
        Func<ulong, bool>? isRecent = null)
    {
        int stale = 0;
        var otherVersion = new List<GameBranch>();
        int notFriend = 0;
        var blockedHosts = new HashSet<ulong>();
        var hiddenHosts = new HashSet<ulong>();
        var fresh = new List<RoomInfo>();
        foreach (RoomInfo r in rooms)
        {
            if (r.HasLoungeData && IsStale(r, nowUnix)) stale++;
            else if (LeftOut(r, me, isBlocked)) blockedHosts.Add(r.HostSteamId);
            else if (LeftOut(r, me, isHidden)) hiddenHosts.Add(r.HostSteamId);
            else fresh.Add(r);
        }

        // One room per host: the lobby the host's own Steam status points at (they are in it now, #24), else the most
        // recent heartbeat (a crashed client can leave an old lobby behind).
        IEnumerable<RoomInfo> perHost = fresh
            .GroupBy(r => r.HostSteamId == 0 ? r.LobbyId : r.HostSteamId)
            .Select(g => g.OrderByDescending(r => r.FriendsInRoom.Contains(r.HostSteamId)).ThenByDescending(r => r.HeartbeatUnix).ThenByDescending(r => r.LobbyId).First());

        var rows = new List<RoomEntry>();
        foreach (RoomInfo r in perHost)
        {
            RoomEntry entry = Entry(r, me, estimatePing, isFriend, isRecent);
            if (friendsOnly && !PassesFriendFilter(entry))
            {
                notFriend++;
                continue;
            }
            if (entry.Check.Verdict == JoinVerdict.GameVersionDiffers && !showOtherVersions)
            {
                otherVersion.Add(r.Branch);
                continue;
            }
            rows.Add(entry);
        }

        rows.Sort(CompareRows);
        return new RoomListView(rows, otherVersion.Count, stale, notFriend, hiddenHosts.Count, blockedHosts.Count,
            GameBranches.Common(otherVersion, me.Branch));
    }

    /// <summary>The host is left out by <paramref name="test"/>. The player's own room and rooms without a known host never are.</summary>
    private static bool LeftOut(RoomInfo r, LocalProfile me, Func<ulong, bool>? test) =>
        test != null && r.HostSteamId != 0 && r.HostSteamId != me.SteamId && test(r.HostSteamId);

    /// <summary>
    /// One room judged for this player: verdict, ping estimate, friend and "played with" (#27) marks. Also used for a
    /// room found by code.
    /// </summary>
    public static RoomEntry Entry(RoomInfo r, LocalProfile me, Func<RoomInfo, int?> estimatePing, Func<ulong, bool>? isFriend = null,
        Func<ulong, bool>? isRecent = null)
    {
        JoinCheck check = Compatibility.Evaluate(r, me);
        bool mine = check.Verdict == JoinVerdict.Mine;
        return new RoomEntry(r, check, mine ? null : estimatePing(r), !mine && HostIs(r, isFriend), !mine && HostIs(r, isRecent));
    }

    /// <summary>
    /// The "friends' rooms only" filter keeps rooms hosted by a friend or with a friend in them (#24: friends' rooms
    /// outside the Lounge too), and always this player's own room.
    /// </summary>
    public static bool PassesFriendFilter(RoomEntry e) => FriendRooms.HasFriend(e) || e.Check.Verdict == JoinVerdict.Mine;

    private static bool HostIs(RoomInfo r, Func<ulong, bool>? test) =>
        test != null && r.HostSteamId != 0 && test(r.HostSteamId);

    public static bool IsStale(RoomInfo r, long nowUnix) =>
        r.HeartbeatUnix <= 0 || nowUnix - r.HeartbeatUnix > LobbyLimits.HeartbeatStaleSeconds;

    /// <summary>
    /// Own room → ✔ → full → ⟳ → no Lounge info (#24: may well be joinable, but nobody can tell) → ✖, a character
    /// not unlocked (#31) first among ✖: the one the player can fix by playing. A room the host sent this player away
    /// from (#71) is the very last: nothing gets them in.
    /// </summary>
    private static int Rank(JoinVerdict v) => v switch
    {
        JoinVerdict.Mine => -4,
        JoinVerdict.NoLoungeInfo => (int)JoinVerdict.NeedsModSync * 4 + 2,
        JoinVerdict.CharacterLocked => (int)JoinVerdict.ModsIncompatible * 4 - 1,
        JoinVerdict.AscensionLocked => (int)JoinVerdict.ModsIncompatible * 4 - 2, // #25: also fixed by playing
        JoinVerdict.ModeLocked => (int)JoinVerdict.ModsIncompatible * 4 - 3, // #124: also fixed by playing
        _ => (int)v * 4,
    };

    private static int CompareRows(RoomEntry a, RoomEntry b)
    {
        int c = Rank(a.Check.Verdict).CompareTo(Rank(b.Check.Verdict));
        if (c != 0) return c;
        c = a.Check.ChangeCount.CompareTo(b.Check.ChangeCount); // ⟳1 before ⟳3
        if (c != 0) return c;
        c = FriendRooms.HasFriend(b).CompareTo(FriendRooms.HasFriend(a)); // a friend's room before a stranger's (#24)
        if (c != 0) return c;
        c = b.HostIsRecent.CompareTo(a.HostIsRecent); // then someone this player played with (#27)
        if (c != 0) return c;
        // Known ping before unknown, then lower ping first.
        c = (a.PingMs ?? int.MaxValue).CompareTo(b.PingMs ?? int.MaxValue);
        if (c != 0) return c;
        c = b.Room.Members.CompareTo(a.Room.Members); // livelier rooms first
        if (c != 0) return c;
        return a.Room.LobbyId.CompareTo(b.Room.LobbyId);
    }
}
