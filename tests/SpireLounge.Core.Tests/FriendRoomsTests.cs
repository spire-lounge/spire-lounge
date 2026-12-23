using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>Friends' rooms in the Lounge list (#24): lobbies from friends' Steam status, merged with the search.</summary>
public class FriendRoomsTests
{
    private const ulong Me = 76561190000000002;
    private const ulong Friend = 76561190000000100;
    private const ulong Friend2 = 76561190000000101;
    private const ulong Stranger = 76561190000000200;
    private const long Now = 1_797_310_100;
    private const uint Db = 0x5d828510;

    private static LocalProfile Profile() => new() { SteamId = Me, GameVersion = "v0.111.1", DbHash = Db };

    private static bool IsFriend(ulong id) => id is Friend or Friend2;

    private static Dictionary<string, string> Data(ulong host, bool listed = true, long heartbeat = Now) =>
        LobbyCodec.Encode(LobbyCodecTests.Snapshot() with { DbHash = Db, HostSteamId = host, HeartbeatUnix = heartbeat, Listed = listed });

    private static RoomInfo Listed(ulong lobby, ulong host, long heartbeat = Now) => LobbyCodec.Decode(lobby, Data(host, heartbeat: heartbeat))!;

    private static FriendLobby Lobby(ulong id, params ulong[] friends) => new(id, friends);

    // ───────────── which lobbies ─────────────

    [Fact]
    public void Lobbies_OnePerLobby_FriendsSorted()
    {
        List<FriendLobby> l = FriendRooms.Lobbies(new[]
        {
            new FriendPresence(Friend2, 7),
            new FriendPresence(Friend, 7),
            new FriendPresence(Friend, 7), // the same friend twice is still one
            new FriendPresence(Stranger, 5),
        }, out int inRun);
        Assert.Equal(0, inRun);
        Assert.Equal(new ulong[] { 5, 7 }, l.Select(x => x.LobbyId));
        Assert.Equal(new[] { Friend, Friend2 }, l[1].Friends);
    }

    [Fact]
    public void Lobbies_SkipsRunsInProgress_AndEmptyIds()
    {
        List<FriendLobby> l = FriendRooms.Lobbies(new[]
        {
            new FriendPresence(Friend, 7, InRun: true),
            new FriendPresence(Friend2, 7), // a friend in the same lobby who is not marked in run: the run still started
            new FriendPresence(Stranger, 0),
            new FriendPresence(0, 9),
        }, out int inRun);
        Assert.Empty(l);
        Assert.Equal(1, inRun);
    }

    // ───────────── one friend's lobby ─────────────

    [Fact]
    public void Room_WithLiveData_IsANormalRoom_EvenIfNotListed()
    {
        RoomInfo r = FriendRooms.Room(Lobby(7, Friend), Data(Friend, listed: false), Now);
        Assert.True(r.HasLoungeData);
        Assert.False(r.Listed);
        Assert.Equal(Friend, r.HostSteamId);
        Assert.Equal(new[] { Friend }, r.FriendsInRoom);
        Assert.Equal(JoinVerdict.Joinable, Compatibility.Evaluate(r, Profile()).Verdict);
    }

    [Fact]
    public void Room_Vanilla_HasNoInfo_AndTheFriendStandsInAsHost()
    {
        RoomInfo r = FriendRooms.Room(Lobby(7, Friend, Friend2), new Dictionary<string, string>(), Now);
        Assert.False(r.HasLoungeData);
        Assert.Equal(Friend, r.HostSteamId);
        Assert.Equal(0, r.MaxMembers);
        Assert.Equal(JoinVerdict.NoLoungeInfo, Compatibility.Evaluate(r, Profile()).Verdict);
        Assert.Equal(StatusBadge.NoInfo, StatusBadges.Of(JoinVerdict.NoLoungeInfo));
    }

    [Fact]
    public void Room_NoAnswerFromSteam_HasNoInfo()
    {
        Assert.False(FriendRooms.Room(Lobby(7, Friend), null, Now).HasLoungeData);
    }

    [Fact]
    public void Room_StaleData_IsNotTrusted()
    {
        // An older Lounge that went back to friends only leaves its last data behind, heartbeat frozen.
        RoomInfo r = FriendRooms.Room(Lobby(7, Friend), Data(Friend, heartbeat: Now - LobbyLimits.HeartbeatStaleSeconds - 1), Now);
        Assert.False(r.HasLoungeData);
        Assert.Equal("", r.Title);
    }

    [Fact]
    public void Room_MalformedData_IsDroppedLikeAnyRoom()
    {
        var data = new Dictionary<string, string> { [LobbyKeys.Protocol] = "x", [LobbyKeys.Title] = "fake" };
        RoomInfo r = FriendRooms.Room(Lobby(7, Friend), data, Now);
        Assert.False(r.HasLoungeData);
        Assert.Equal("", r.Title);
    }

    // ───────────── into the list ─────────────

    [Fact]
    public void Merge_SameLobbyFromBoth_IsOneRow_WithTheFriends()
    {
        List<RoomInfo> merged = FriendRooms.Merge(
            new[] { Listed(1, Stranger), Listed(2, Friend) },
            new[] { FriendRooms.Room(Lobby(2, Friend), Data(Friend), Now), FriendRooms.NoInfo(Lobby(3, Friend2)) });
        Assert.Equal(new ulong[] { 1, 2, 3 }, merged.Select(r => r.LobbyId));
        Assert.True(merged[1].Listed);
        Assert.Equal(new[] { Friend }, merged[1].FriendsInRoom);
    }

    [Fact]
    public void Merge_DataBeatsNoInfo_EitherWay()
    {
        RoomInfo noInfo = FriendRooms.NoInfo(Lobby(2, Friend2));
        RoomInfo listed = Listed(2, Stranger);
        RoomInfo a = FriendRooms.Merge(new[] { listed }, new[] { noInfo }).Single();
        RoomInfo b = FriendRooms.Merge(new[] { noInfo }, new[] { listed }).Single();
        foreach (RoomInfo r in new[] { a, b })
        {
            Assert.True(r.HasLoungeData);
            Assert.Equal(Stranger, r.HostSteamId);
            Assert.Equal(new[] { Friend2 }, r.FriendsInRoom); // a friend is in a stranger's room
        }
    }

    [Fact]
    public void Merge_BothWithData_NewerHeartbeatWins()
    {
        RoomInfo r = FriendRooms.Merge(new[] { Listed(2, Friend, Now - 60) }, new[] { Listed(2, Friend, Now) with { FriendsInRoom = new[] { Friend } } }).Single();
        Assert.Equal(Now, r.HeartbeatUnix);
        Assert.Equal(new[] { Friend }, r.FriendsInRoom);
    }

    [Fact]
    public void Build_KeepsNoInfoRooms_DespiteNoHeartbeat()
    {
        RoomListView v = RoomList.Build(new[] { FriendRooms.NoInfo(Lobby(3, Friend)) }, Profile(), Now, _ => null, isFriend: IsFriend);
        RoomEntry e = Assert.Single(v.Rows);
        Assert.Equal(0, v.HiddenStale);
        Assert.Equal(JoinVerdict.NoLoungeInfo, e.Check.Verdict);
        Assert.True(e.HostIsFriend);
        Assert.Null(e.PingMs);
    }

    [Fact]
    public void Build_Order_NoInfoAfterSyncBeforeBlocked_FriendsFirstWithinAVerdict()
    {
        RoomInfo blocked = Listed(1, Stranger) with { GameVersion = "v0.111.1", DbHash = Db + 1 }; // ✖ content differs
        RoomInfo strangerJoinable = Listed(2, Stranger + 1);
        RoomInfo friendJoinable = Listed(3, Friend);
        RoomInfo friendInStrangersRoom = Listed(4, Stranger + 2) with { FriendsInRoom = new[] { Friend2 } };
        RoomInfo noInfo = FriendRooms.NoInfo(Lobby(5, Friend2 + 1));
        RoomListView v = RoomList.Build(new[] { blocked, strangerJoinable, friendJoinable, friendInStrangersRoom, noInfo },
            Profile(), Now, r => r.LobbyId == 2 ? 10 : 90, isFriend: IsFriend);
        Assert.Equal(new ulong[] { 3, 4, 2, 5, 1 }, v.Rows.Select(r => r.Room.LobbyId));
    }

    [Fact]
    public void FriendFilter_KeepsFriendsRooms_OutsideTheLoungeAndInStrangersRooms()
    {
        RoomInfo[] rooms =
        {
            Listed(1, Stranger),
            Listed(2, Stranger + 1) with { FriendsInRoom = new[] { Friend } },
            FriendRooms.NoInfo(Lobby(3, Friend2)),
        };
        RoomListView v = RoomList.Build(rooms, Profile(), Now, _ => 30, isFriend: IsFriend, friendsOnly: true);
        Assert.Equal(new ulong[] { 2, 3 }, v.Rows.Select(r => r.Room.LobbyId).OrderBy(id => id));
        Assert.Equal(1, v.HiddenNotFriend);
    }

    [Fact]
    public void OneRoomPerHost_PrefersTheLobbyTheHostIsIn()
    {
        // The friend's old Lounge room is still listed (heartbeat fresh), but their Steam status says they are in another lobby now.
        RoomInfo old = Listed(1, Friend);
        RoomInfo now = FriendRooms.NoInfo(Lobby(2, Friend));
        RoomListView v = RoomList.Build(new[] { old, now }, Profile(), Now, _ => 30, isFriend: IsFriend);
        Assert.Equal(2ul, Assert.Single(v.Rows).Room.LobbyId);
    }

    [Fact]
    public void OtherVersionFilter_DoesNotHideNoInfoRooms()
    {
        RoomListView v = RoomList.Build(new[] { FriendRooms.NoInfo(Lobby(3, Friend)) }, Profile(), Now, _ => null, isFriend: IsFriend);
        Assert.Equal(0, v.HiddenOtherVersion);
        Assert.Single(v.Rows);
    }

    [Theory]
    [InlineData(new string[0], "")]
    [InlineData(new[] { "Quillby" }, "Quillby")]
    [InlineData(new[] { "Quillby", "Ashwren" }, "Quillby +1")]
    [InlineData(new[] { "", "Ashwren", "a" }, "Ashwren +1")]
    public void NameWithOthers(string[] names, string expected)
    {
        Assert.Equal(expected, RoomDisplay.NameWithOthers(names));
    }
}
