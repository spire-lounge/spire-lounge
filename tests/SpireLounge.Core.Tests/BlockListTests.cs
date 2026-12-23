using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>Hiding hosts and respecting Steam blocks (#26, design doc §7.2).</summary>
public class HiddenPeopleTests
{
    private const ulong Me = 76561190000000002;
    private const ulong Friend = 76561190000000100;
    private const ulong Troll = 76561190000000300;
    private const ulong Blocked = 76561190000000400;
    private const ulong Stranger = 76561190000000200;
    private const long Now = 1_797_310_100;
    private const uint Db = 0x5d828510;

    private static LocalProfile Profile() => new() { SteamId = Me, GameVersion = "v0.111.1", DbHash = Db };

    private static RoomInfo Room(ulong lobby, ulong host, long heartbeat = Now) =>
        LobbyCodec.Decode(lobby, LobbyCodec.Encode(LobbyCodecTests.Snapshot() with { DbHash = Db, HostSteamId = host, HeartbeatUnix = heartbeat }))!;

    private static bool IsBlocked(ulong id) => id == Blocked;

    // ───────────── the store ─────────────

    [Fact]
    public void Hide_Session_IsNotSaved_Always_Is()
    {
        var h = new BlockList();
        Assert.False(h.Block(Troll, BlockScope.Session, 0, BlockSource.Unknown)); // nothing to save
        Assert.True(h.IsBlocked(Troll));
        Assert.Empty(h.AlwaysIds);

        Assert.True(h.Block(Friend, BlockScope.Always, 0, BlockSource.Unknown));
        Assert.Equal(new[] { Friend }, h.AlwaysIds);
        Assert.Equal(new[] { Friend, Troll }, h.All.Select(x => x.SteamId)); // newest first
    }

    [Fact]
    public void Hide_ChangingScope_KeepsOneEntry_AndReportsSaves()
    {
        var h = new BlockList();
        h.Block(Troll, BlockScope.Session, 0, BlockSource.Unknown);
        Assert.True(h.Block(Troll, BlockScope.Always, 0, BlockSource.Unknown));
        Assert.Equal(1, h.Count);
        Assert.Equal(BlockScope.Always, h.ScopeOf(Troll));
        Assert.True(h.Block(Troll, BlockScope.Session, 0, BlockSource.Unknown)); // leaves the saved list
        Assert.Empty(h.AlwaysIds);
        Assert.Equal(BlockScope.Session, h.ScopeOf(Troll));
    }

    [Fact]
    public void Show_RemovesEitherScope_AndSavesOnlyForAlways()
    {
        var h = new BlockList(new[] { Troll });
        h.Block(Friend, BlockScope.Session, 0, BlockSource.Unknown);
        Assert.False(h.Unblock(Friend));
        Assert.True(h.Unblock(Troll));
        Assert.False(h.Unblock(Stranger)); // not hidden: nothing happens
        Assert.Equal(0, h.Count);
        Assert.False(h.IsBlocked(Troll));
    }

    [Fact]
    public void NoHost_IsNeverHidden()
    {
        var h = new BlockList(new ulong[] { 0 });
        Assert.False(h.Block(0, BlockScope.Always, 0, BlockSource.Unknown));
        Assert.False(h.IsBlocked(0));
        Assert.Equal(0, h.Count);
    }

    [Fact]
    public void Saved_OnlySteamIds_AsStrings_RoundTrip()
    {
        IReadOnlyList<ulong> ids = BlockList.Parse(new[] { "76561190000000300", " 76561190000000100 ", "76561190000000300", "0", "-5", "abc", "", null, "1e5", "999999999999999999999" });
        Assert.Equal(new[] { Troll, Friend }, ids);
        Assert.Equal(new[] { "76561190000000300", "76561190000000100" }, BlockList.Format(ids));
        Assert.Empty(BlockList.Parse(null));
    }

    [Fact]
    public void Always_KeepsTheNewest_UpToTheLimit()
    {
        var h = new BlockList(Enumerable.Range(1, BlockList.MaxAlways + 20).Select(i => (ulong)i));
        Assert.Equal(BlockList.MaxAlways, h.Count);
        h.Block(Troll, BlockScope.Always, 0, BlockSource.Unknown);
        Assert.Equal(BlockList.MaxAlways, h.AlwaysIds.Count);
        Assert.Equal(Troll, h.AlwaysIds[0]);
        Assert.False(h.IsBlocked(BlockList.MaxAlways)); // the oldest went
        h.Block(Stranger, BlockScope.Session, 0, BlockSource.Unknown); // session ones don't count toward the limit
        Assert.Equal(BlockList.MaxAlways + 1, h.Count);
    }

    // ───────────── the list ─────────────

    [Fact]
    public void List_LeavesOutHiddenAndBlockedHosts_AndCountsHosts()
    {
        var h = new BlockList();
        h.Block(Troll, BlockScope.Session, 0, BlockSource.Unknown);
        RoomInfo[] rooms =
        {
            Room(1, Stranger),
            Room(2, Troll),
            Room(3, Troll, Now - 5), // a second room of the same hidden host: one host
            Room(4, Blocked),
            Room(5, Friend),
        };
        RoomListView v = RoomList.Build(rooms, Profile(), Now, _ => 30, isBlocked: IsBlocked, isHidden: h.IsBlocked);
        Assert.Equal(new ulong[] { 1, 5 }, v.Rows.Select(r => r.Room.LobbyId).OrderBy(id => id));
        Assert.Equal(1, v.HiddenByPlayer);
        Assert.Equal(1, v.HiddenBlocked);
    }

    [Fact]
    public void List_BlockedWinsOverHidden_StaleCountsAsStale()
    {
        var h = new BlockList();
        h.Block(Blocked, BlockScope.Always, 0, BlockSource.Unknown);
        h.Block(Troll, BlockScope.Always, 0, BlockSource.Unknown);
        RoomInfo[] rooms = { Room(1, Blocked), Room(2, Troll, heartbeat: Now - 10_000) };
        RoomListView v = RoomList.Build(rooms, Profile(), Now, _ => 30, isBlocked: IsBlocked, isHidden: h.IsBlocked);
        Assert.Empty(v.Rows);
        Assert.Equal(1, v.HiddenBlocked);
        Assert.Equal(0, v.HiddenByPlayer); // the troll's room was abandoned anyway
        Assert.Equal(1, v.HiddenStale);
    }

    [Fact]
    public void List_NeverHidesOwnRoom_OrRoomsWithoutAHost()
    {
        RoomInfo noHost = FriendRooms.NoInfo(new FriendLobby(9, System.Array.Empty<ulong>()));
        RoomListView v = RoomList.Build(new[] { Room(1, Me), noHost }, Profile(), Now, _ => null,
            isBlocked: _ => true, isHidden: _ => true);
        Assert.Equal(new ulong[] { 1, 9 }, v.Rows.Select(r => r.Room.LobbyId).OrderBy(id => id));
        Assert.Equal(0, v.HiddenByPlayer + v.HiddenBlocked);
    }

    [Fact]
    public void List_HiddenPerson_IsNotCountedAsNotFriend()
    {
        var h = new BlockList();
        h.Block(Troll, BlockScope.Session, 0, BlockSource.Unknown);
        RoomListView v = RoomList.Build(new[] { Room(1, Troll), Room(2, Stranger), Room(3, Friend) }, Profile(), Now, _ => 30,
            isFriend: id => id == Friend, friendsOnly: true, isHidden: h.IsBlocked);
        Assert.Equal(new ulong[] { 3 }, v.Rows.Select(r => r.Room.LobbyId));
        Assert.Equal(1, v.HiddenNotFriend);
        Assert.Equal(1, v.HiddenByPlayer);
    }

    [Fact]
    public void List_OneRoomPerHost_StillHolds()
    {
        RoomListView v = RoomList.Build(new[] { Room(1, Stranger, Now - 30), Room(2, Stranger) }, Profile(), Now, _ => null,
            isHidden: new BlockList().IsBlocked);
        Assert.Equal(2ul, Assert.Single(v.Rows).Room.LobbyId);
    }

    [Fact]
    public void ShowingAgain_BringsTheRoomBack()
    {
        var h = new BlockList(new[] { Troll });
        RoomInfo[] rooms = { Room(1, Troll) };
        Assert.Empty(RoomList.Build(rooms, Profile(), Now, _ => null, isHidden: h.IsBlocked).Rows);
        h.Unblock(Troll);
        Assert.Single(RoomList.Build(rooms, Profile(), Now, _ => null, isHidden: h.IsBlocked).Rows);
    }

    // ───────────── Steam relationships ─────────────

    [Theory]
    [InlineData(0, false)] // none
    [InlineData(SteamBlock.DeclinedInvite, false)] // a declined friend invite is not a block
    [InlineData(2, false)] // request recipient
    [InlineData(3, false)] // friend
    [InlineData(4, false)] // request initiator
    [InlineData(SteamBlock.Ignored, true)]
    [InlineData(SteamBlock.IgnoredFriend, true)]
    public void SteamBlock_OnlyIgnoredMeansBlocked(int relationship, bool blocked)
    {
        Assert.Equal(blocked, SteamBlock.IsBlocked(relationship));
    }
}
