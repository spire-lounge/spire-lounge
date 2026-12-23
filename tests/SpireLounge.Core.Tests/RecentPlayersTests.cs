using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>People this player played runs with (#27): the store, the saved form, "how long ago", and the room list.</summary>
public class RecentPlayersTests
{
    private const ulong Me = 76561190000000002;
    private const ulong Ally = 76561190000000500;
    private const ulong Other = 76561190000000600;
    private const ulong Friend = 76561190000000100;
    private const ulong Stranger = 76561190000000200;
    private const long Now = 1_797_310_100;
    private const uint Db = 0x5d828510;

    private static LocalProfile Profile() => new() { SteamId = Me, GameVersion = "v0.111.1", DbHash = Db };

    private static RoomInfo Room(ulong lobby, ulong host) =>
        LobbyCodec.Decode(lobby, LobbyCodec.Encode(LobbyCodecTests.Snapshot() with { DbHash = Db, HostSteamId = host, HeartbeatUnix = Now }))!;

    // ───────────── the store ─────────────

    [Fact]
    public void Record_SkipsMeAndNoId_CountsRuns_NewestFirst()
    {
        var r = new RecentPlayers();
        Assert.True(r.Record(new[] { Me, Ally, 0UL, Ally }, Me, Now - 100));
        Assert.Equal(new[] { Ally }, r.All.Select(p => p.SteamId));
        Assert.Equal(1, r.Find(Ally)!.Runs);

        r.Record(new[] { Other }, Me, Now - 50);
        r.Record(new[] { Ally, Me }, Me, Now);
        Assert.Equal(new[] { Ally, Other }, r.All.Select(p => p.SteamId));
        Assert.Equal(new RecentPlayer(Ally, Now, 2), r.Find(Ally));
    }

    [Fact]
    public void Record_OnlyMe_ChangesNothing()
    {
        var r = new RecentPlayers();
        Assert.False(r.Record(new[] { Me }, Me, Now));
        Assert.False(r.Record(new ulong[0], Me, Now));
        Assert.Equal(0, r.Count);
    }

    [Fact]
    public void Record_ARunOfThree_KeepsTheirOrder()
    {
        var r = new RecentPlayers();
        r.Record(new[] { Other, Ally, Friend }, Me, Now);
        Assert.Equal(new[] { Other, Ally, Friend }, r.All.Select(p => p.SteamId));
    }

    [Fact]
    public void KeepsTheNewest_UpToTheLimit()
    {
        var r = new RecentPlayers();
        for (ulong i = 1; i <= RecentPlayers.Max + 5; i++) r.Record(new[] { 76561190100000000 + i }, Me, Now + (long)i);
        Assert.Equal(RecentPlayers.Max, r.Count);
        Assert.Equal(76561190100000000UL + RecentPlayers.Max + 5, r.All[0].SteamId);
        Assert.DoesNotContain(r.All, p => p.SteamId == 76561190100000001UL);
    }

    [Fact]
    public void Visible_LeavesOutHiddenOrBlocked_ButKeepsThem()
    {
        var r = new RecentPlayers();
        r.Record(new[] { Ally, Other }, Me, Now);
        Assert.Equal(new[] { Other }, r.Visible(id => id == Ally).Select(p => p.SteamId));
        Assert.Equal(2, r.Count); // shown again → back in the list
        Assert.Equal(2, r.Visible(null).Count);
    }

    [Fact]
    public void Remove_Forgets()
    {
        var r = new RecentPlayers();
        r.Record(new[] { Ally }, Me, Now);
        Assert.True(r.Remove(Ally));
        Assert.False(r.Remove(Ally));
        Assert.False(r.Contains(Ally));
    }

    // ───────────── the settings file ─────────────

    [Fact]
    public void Saved_RoundTrips_IdsAsStrings()
    {
        var r = new RecentPlayers();
        r.Record(new[] { Other }, Me, Now - 10);
        r.Record(new[] { Ally }, Me, Now);
        var saved = RecentPlayers.Format(r.All);
        Assert.Equal(Ally.ToString(), saved[0].Id);

        var back = new RecentPlayers(RecentPlayers.Parse(saved));
        Assert.Equal(r.All, back.All);
    }

    [Fact]
    public void Parse_DropsBadEntries_AndDuplicates_SortsByTime()
    {
        var saved = new[]
        {
            new RecentPlayerRecord { Id = Other.ToString(), Last = Now - 100, Runs = 3 },
            null,
            new RecentPlayerRecord { Id = "not an id", Last = Now },
            new RecentPlayerRecord { Id = "0", Last = Now },
            new RecentPlayerRecord { Id = null, Last = Now },
            new RecentPlayerRecord { Id = Other.ToString(), Last = Now }, // a second entry for the same id: the first wins
            new RecentPlayerRecord { Id = " " + Ally + " ", Last = Now, Runs = 0 }, // runs at least 1
        };
        var r = new RecentPlayers(RecentPlayers.Parse(saved));
        Assert.Equal(new[] { new RecentPlayer(Ally, Now, 1), new RecentPlayer(Other, Now - 100, 3) }, r.All);
    }

    // ───────────── how long ago ─────────────

    [Theory]
    [InlineData(0, AgoUnit.JustNow, 0)]
    [InlineData(59, AgoUnit.JustNow, 0)]
    [InlineData(60, AgoUnit.Minutes, 1)]
    [InlineData(3599, AgoUnit.Minutes, 59)]
    [InlineData(3600, AgoUnit.Hours, 1)]
    [InlineData(86399, AgoUnit.Hours, 23)]
    [InlineData(86400, AgoUnit.Days, 1)]
    [InlineData(86400 * 40, AgoUnit.Days, 40)]
    [InlineData(-500, AgoUnit.JustNow, 0)] // a clock that went backwards
    public void Ago_LargestWholeUnit(long secondsAgo, AgoUnit unit, long count)
    {
        Assert.Equal((unit, count), RecentPlayers.Ago(Now - secondsAgo, Now));
    }

    // ───────────── the room list ─────────────

    [Fact]
    public void List_MarksRecentHosts_NotMyOwnRoom()
    {
        var r = new RecentPlayers();
        r.Record(new[] { Ally, Me }, Me, Now);
        RoomListView v = RoomList.Build(new[] { Room(1, Ally), Room(2, Stranger), Room(3, Me) }, Profile(), Now, _ => 30, isRecent: r.Contains);
        Assert.True(v.Rows.Single(e => e.Room.HostSteamId == Ally).HostIsRecent);
        Assert.False(v.Rows.Single(e => e.Room.HostSteamId == Stranger).HostIsRecent);
        Assert.False(v.Rows.Single(e => e.Room.HostSteamId == Me).HostIsRecent);
    }

    [Fact]
    public void List_SortsFriendThenRecentThenStranger_WithinAVerdict()
    {
        var r = new RecentPlayers();
        r.Record(new[] { Ally }, Me, Now);
        // The stranger has the best ping; friends and recent players still come first among equally joinable rooms.
        int? Ping(RoomInfo room) => room.HostSteamId == Stranger ? 10 : room.HostSteamId == Ally ? 50 : 90;
        RoomListView v = RoomList.Build(new[] { Room(1, Stranger), Room(2, Ally), Room(3, Friend) }, Profile(), Now, Ping,
            isFriend: id => id == Friend, isRecent: r.Contains);
        Assert.Equal(new[] { Friend, Ally, Stranger }, v.Rows.Select(e => e.Room.HostSteamId));
    }

    [Fact]
    public void List_RecentDoesNotPassTheFriendsOnlyFilter()
    {
        var r = new RecentPlayers();
        r.Record(new[] { Ally }, Me, Now);
        RoomListView v = RoomList.Build(new[] { Room(1, Ally), Room(2, Friend) }, Profile(), Now, _ => 30,
            isFriend: id => id == Friend, friendsOnly: true, isRecent: r.Contains);
        Assert.Equal(new[] { Friend }, v.Rows.Select(e => e.Room.HostSteamId));
        Assert.Equal(1, v.HiddenNotFriend);
    }

    [Fact]
    public void List_HiddenRecentHost_StaysHidden()
    {
        var r = new RecentPlayers();
        r.Record(new[] { Ally }, Me, Now);
        RoomListView v = RoomList.Build(new[] { Room(1, Ally) }, Profile(), Now, _ => 30, isHidden: id => id == Ally, isRecent: r.Contains);
        Assert.Empty(v.Rows);
        Assert.Equal(1, v.HiddenByPlayer);
    }

    [Fact]
    public void Entry_ForACodeSearch_CarriesTheMark()
    {
        var r = new RecentPlayers();
        r.Record(new[] { Ally }, Me, Now);
        Assert.True(RoomList.Entry(Room(1, Ally), Profile(), _ => 30, isRecent: r.Contains).HostIsRecent);
    }
}
