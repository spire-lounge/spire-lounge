using System;
using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

public class CompatibilityTests
{
    private const ulong Me = 76561190000000002;
    private const uint Db = 0x5d828510;

    private static readonly ModEntry BaseLib = new("BaseLib", "3.1.0", 3500000001, true);
    private static readonly ModEntry Watcher = new("WatcherPlayable", "1.2.0", 3500000002, true);
    private static readonly ModEntry Undo = new("UndoAndRestart", "0.115.0.3", null, false);

    private static LocalProfile Profile(params ModEntry[] mods) =>
        new() { SteamId = Me, GameVersion = "v0.111.1", DbHash = Db, Mods = mods };

    private static RoomInfo Room(params ModEntry[] mods)
    {
        HostSnapshot s = LobbyCodecTests.Snapshot(mods) with { DbHash = Db };
        return LobbyCodec.Decode(42, LobbyCodec.Encode(s))!;
    }

    [Fact]
    public void SameEverything_IsJoinable()
    {
        Assert.Equal(JoinVerdict.Joinable, Compatibility.Evaluate(Room(BaseLib, Undo), Profile(BaseLib)).Verdict);
    }

    [Fact]
    public void Vanilla_BothSides_IsJoinable()
    {
        Assert.Equal(JoinVerdict.Joinable, Compatibility.Evaluate(Room(), Profile()).Verdict);
    }

    [Fact]
    public void OtherModsNeverBlock()
    {
        Assert.Equal(JoinVerdict.Joinable, Compatibility.Evaluate(Room(Undo), Profile()).Verdict);
        Assert.Equal(JoinVerdict.Joinable, Compatibility.Evaluate(Room(), Profile(Undo)).Verdict);
    }

    [Fact]
    public void GameplayModOrder_DoesNotMatter()
    {
        Assert.Equal(JoinVerdict.Joinable, Compatibility.Evaluate(Room(BaseLib, Watcher), Profile(Watcher, BaseLib)).Verdict);
    }

    [Fact]
    public void OwnRoom()
    {
        RoomInfo r = Room() with { HostSteamId = Me };
        Assert.Equal(JoinVerdict.Mine, Compatibility.Evaluate(r, Profile()).Verdict);
    }

    [Fact]
    public void DifferentGameVersion()
    {
        RoomInfo r = Room() with { GameVersion = "v0.115.0" };
        Assert.Equal(JoinVerdict.GameVersionDiffers, Compatibility.Evaluate(r, Profile()).Verdict);
    }

    [Fact]
    public void NewerProtocol()
    {
        RoomInfo r = Room() with { Protocol = LobbyKeys.ProtocolVersion + 1 };
        Assert.Equal(JoinVerdict.NeedsNewerLounge, Compatibility.Evaluate(r, Profile()).Verdict);
    }

    [Fact]
    public void ModsDiffer_ReportsEachLine()
    {
        var oldBaseLib = BaseLib with { Version = "3.0.0" };
        var mine = new ModEntry("OnlyMine", "1.0", null, true);
        JoinCheck c = Compatibility.Evaluate(Room(BaseLib, Watcher), Profile(oldBaseLib, mine));

        Assert.Equal(JoinVerdict.NeedsModSync, c.Verdict);
        Assert.NotNull(c.Mods);
        Assert.Equal(new[] { ("BaseLib", ModChangeKind.Update), ("WatcherPlayable", ModChangeKind.Download), ("OnlyMine", ModChangeKind.Disable) },
            c.Mods!.Gameplay.Select(l => (l.Id, l.Kind)));
        Assert.Equal(3, c.ChangeCount);
    }

    [Fact]
    public void SameMods_DifferentDatabase_IsContentDiffers()
    {
        RoomInfo r = Room(BaseLib) with { DbHash = 0x12345678 };
        Assert.Equal(JoinVerdict.ContentDiffers, Compatibility.Evaluate(r, Profile(BaseLib)).Verdict);
    }

    [Fact]
    public void Full()
    {
        RoomInfo r = Room() with { Members = 4, MaxMembers = 4 };
        Assert.Equal(JoinVerdict.Full, Compatibility.Evaluate(r, Profile()).Verdict);
    }

    /// <summary>#112: a full room shows no ✔ (the game's tick is green, a dim tint left it reading "join").</summary>
    [Theory]
    [InlineData(JoinVerdict.Joinable, StatusIcon.Tick)]
    [InlineData(JoinVerdict.Full, StatusIcon.None)]
    [InlineData(JoinVerdict.NeedsModSync, StatusIcon.None)]
    [InlineData(JoinVerdict.Mine, StatusIcon.None)]
    [InlineData(JoinVerdict.NoLoungeInfo, StatusIcon.None)]
    [InlineData(JoinVerdict.ModsIncompatible, StatusIcon.Lock)]
    [InlineData(JoinVerdict.Kicked, StatusIcon.Lock)]
    public void StatusIcon_TickOnlyWhenJoinable(JoinVerdict v, StatusIcon icon)
    {
        Assert.Equal(icon, StatusBadges.IconOf(StatusBadges.Of(v)));
    }

    /// <summary>#112: list, quick join and "joinable only" read the same verdict — a full room is never offered as joinable.</summary>
    [Fact]
    public void Full_IsNotJoinable()
    {
        RoomInfo r = Room() with { Members = 4, MaxMembers = 4 };
        JoinCheck c = Compatibility.Evaluate(r, Profile());
        Assert.False(c.CanJoin);
        Assert.NotEqual(StatusBadge.Ready, StatusBadges.Of(c.Verdict));
    }

    [Fact]
    public void IncompleteModList_FallsBackToHash()
    {
        LocalProfile me = Profile(BaseLib);
        RoomInfo same = Room() with { ModListComplete = false, ModHash = me.ModHash };
        RoomInfo other = Room() with { ModListComplete = false, ModHash = "00000000" };
        Assert.Equal(JoinVerdict.Joinable, Compatibility.Evaluate(same, me).Verdict);
        JoinCheck c = Compatibility.Evaluate(other, me);
        Assert.Equal(JoinVerdict.ModsIncompatible, c.Verdict);
        Assert.False(c.Mods!.ListKnown); // details unknown
    }

    // ───────────────────────────── list building ─────────────────────────────

    private const long Now = 1_797_310_100;

    [Fact]
    public void List_HidesStaleAndOtherVersions_AndCountsThem()
    {
        RoomInfo ok = Room() with { LobbyId = 1, HostSteamId = 11, HeartbeatUnix = Now - 10 };
        RoomInfo stale = Room() with { LobbyId = 2, HostSteamId = 12, HeartbeatUnix = Now - 1000 };
        RoomInfo noHeartbeat = Room() with { LobbyId = 3, HostSteamId = 13, HeartbeatUnix = 0 };
        RoomInfo otherVersion = Room() with { LobbyId = 4, HostSteamId = 14, HeartbeatUnix = Now, GameVersion = "v0.115.0" };

        RoomListView v = RoomList.Build(new[] { ok, stale, noHeartbeat, otherVersion }, Profile(), Now, _ => 30);
        Assert.Equal(new ulong[] { 1 }, v.Rows.Select(r => r.Room.LobbyId));
        Assert.Equal(2, v.HiddenStale);
        Assert.Equal(1, v.HiddenOtherVersion);

        RoomListView all = RoomList.Build(new[] { ok, otherVersion }, Profile(), Now, _ => 30, showOtherVersions: true);
        Assert.Equal(2, all.Rows.Count);
    }

    [Fact]
    public void List_KeepsOneRoomPerHost_TheNewest()
    {
        RoomInfo older = Room() with { LobbyId = 1, HostSteamId = 11, HeartbeatUnix = Now - 100 };
        RoomInfo newer = Room() with { LobbyId = 2, HostSteamId = 11, HeartbeatUnix = Now - 5 };
        RoomListView v = RoomList.Build(new[] { older, newer }, Profile(), Now, _ => null);
        Assert.Equal(new ulong[] { 2 }, v.Rows.Select(r => r.Room.LobbyId));
    }

    [Fact]
    public void List_Sorts_MineFirst_ThenJoinableByPing_ThenFull_ThenIncompatible()
    {
        RoomInfo mine = Room() with { LobbyId = 1, HostSteamId = Me, HeartbeatUnix = Now };
        RoomInfo farJoinable = Room() with { LobbyId = 2, HostSteamId = 21, HeartbeatUnix = Now };
        RoomInfo nearJoinable = Room() with { LobbyId = 3, HostSteamId = 22, HeartbeatUnix = Now };
        RoomInfo full = Room() with { LobbyId = 4, HostSteamId = 23, HeartbeatUnix = Now, Members = 4, MaxMembers = 4 };
        RoomInfo modded = Room(Watcher) with { LobbyId = 5, HostSteamId = 24, HeartbeatUnix = Now };
        RoomInfo unknownPing = Room() with { LobbyId = 6, HostSteamId = 25, HeartbeatUnix = Now };

        int? Ping(RoomInfo r) => r.LobbyId switch { 2 => 150, 3 => 20, 6 => null, _ => 50 };
        RoomListView v = RoomList.Build(new[] { modded, full, farJoinable, unknownPing, mine, nearJoinable }, Profile(), Now, Ping);

        Assert.Equal(new ulong[] { 1, 3, 2, 6, 4, 5 }, v.Rows.Select(r => r.Room.LobbyId));
        Assert.Null(v.Rows[0].PingMs); // own room is not pinged
    }
}

public class FriendFilterTests
{
    private const ulong Me = 76561190000000002;
    private const ulong Friend = 76561190000000100;
    private const ulong Stranger = 76561190000000200;
    private const long Now = 1_797_310_100;

    private static LocalProfile Profile() => new() { SteamId = Me, GameVersion = "v0.111.1", DbHash = 0x5d828510 };

    private static RoomInfo Room(ulong lobby, ulong host, string version = "v0.111.1") =>
        LobbyCodec.Decode(lobby, LobbyCodec.Encode(LobbyCodecTests.Snapshot() with { DbHash = 0x5d828510, HostSteamId = host, HeartbeatUnix = Now }))!
            with { GameVersion = version };

    private static bool IsFriend(ulong id) => id == Friend;

    [Fact]
    public void FilterOff_ShowsEveryone_AndMarksFriends()
    {
        RoomListView v = RoomList.Build(new[] { Room(1, Friend), Room(2, Stranger), Room(3, Me) }, Profile(), Now, _ => 30, isFriend: IsFriend);
        Assert.Equal(3, v.Rows.Count);
        Assert.Equal(0, v.HiddenNotFriend);
        Assert.True(v.Rows.Single(r => r.Room.LobbyId == 1).HostIsFriend);
        Assert.False(v.Rows.Single(r => r.Room.LobbyId == 2).HostIsFriend);
        Assert.False(v.Rows.Single(r => r.Room.LobbyId == 3).HostIsFriend); // own room is never "a friend's"
    }

    [Fact]
    public void FilterOn_KeepsFriendsAndOwnRoom_CountsTheRest()
    {
        RoomListView v = RoomList.Build(
            new[] { Room(1, Friend), Room(2, Stranger), Room(3, Me), Room(4, Stranger + 1, "v0.115.0") },
            Profile(), Now, _ => 30, isFriend: IsFriend, friendsOnly: true);
        Assert.Equal(new ulong[] { 3, 1 }, v.Rows.Select(r => r.Room.LobbyId));
        Assert.Equal(2, v.HiddenNotFriend);
        Assert.Equal(0, v.HiddenOtherVersion); // counted once, as "not a friend"
    }

    [Fact]
    public void FilterOn_WithoutFriendLookup_ShowsOnlyOwnRoom()
    {
        RoomListView v = RoomList.Build(new[] { Room(1, Friend), Room(3, Me) }, Profile(), Now, _ => 30, friendsOnly: true);
        Assert.Equal(new ulong[] { 3 }, v.Rows.Select(r => r.Room.LobbyId));
    }

    [Fact]
    public void Entry_ForACodeRoom_IsJudgedLikeAListRow()
    {
        RoomEntry e = RoomList.Entry(Room(1, Friend), Profile(), _ => 42, IsFriend);
        Assert.Equal(JoinVerdict.Joinable, e.Check.Verdict);
        Assert.Equal(42, e.PingMs);
        Assert.True(e.HostIsFriend);
    }
}
