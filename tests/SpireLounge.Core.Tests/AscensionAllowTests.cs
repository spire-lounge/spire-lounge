using System;
using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#58: "take lower unlocks" (sl.al) and the players' ascension unlocks (sl.pa).</summary>
public class AscensionAllowTests
{
    private const ulong Host = 76561190000000001;
    private const ulong Guest = 76561190000000002;

    private static LocalProfile Me(int? max) => new() { SteamId = 1, GameVersion = "v0.111.1", DbHash = 7, MaxAscension = max };

    private static RoomInfo Room(int asc, bool allow, RoomGameMode mode = RoomGameMode.Standard, RoomStage stage = RoomStage.Lobby) => new()
    {
        LobbyId = 5,
        Protocol = LobbyKeys.ProtocolVersion,
        GameVersion = "v0.111.1",
        DbHash = 7,
        ModHash = LobbyCodec.ComputeModHash(Array.Empty<ModEntry>(), 7),
        Mode = mode,
        Ascension = asc,
        Stage = stage,
        Members = 1,
        MaxMembers = 4,
        HostSteamId = Host,
        AllowsLowerUnlock = allow,
    };

    private static RoomInfo RoundTrip(HostSnapshot s) => LobbyCodec.Decode(9, LobbyCodec.Encode(s))!;

    // ───────────── lobby data ─────────────

    [Fact]
    public void Codec_RoundTrips_TheOptionAndTheUnlocks()
    {
        HostSnapshot s = LobbyCodecTests.Snapshot() with
        {
            AllowLowerUnlock = true,
            MemberUnlocks = new[] { new MemberUnlock(Host, 10), new MemberUnlock(Guest, 3) },
        };
        Dictionary<string, string> data = LobbyCodec.Encode(s);
        Assert.Equal("1", data[LobbyKeys.AllowLowerUnlock]);
        Assert.Equal($"{Host}:10,{Guest}:3", data[LobbyKeys.MemberUnlocks]);
        RoomInfo r = RoundTrip(s);
        Assert.True(r.AllowsLowerUnlock);
        Assert.Equal(new[] { new MemberUnlock(Host, 10), new MemberUnlock(Guest, 3) }, r.MemberUnlocks);
    }

    [Fact]
    public void Codec_Off_And_NoPlayers()
    {
        Dictionary<string, string> data = LobbyCodec.Encode(LobbyCodecTests.Snapshot());
        Assert.Equal("0", data[LobbyKeys.AllowLowerUnlock]);
        Assert.False(data.ContainsKey(LobbyKeys.MemberUnlocks));
        RoomInfo r = RoundTrip(LobbyCodecTests.Snapshot());
        Assert.False(r.AllowsLowerUnlock);
        Assert.Empty(r.MemberUnlocks);
    }

    [Fact]
    public void Codec_OlderHost_WithoutKeys_IsOff()
    {
        Dictionary<string, string> data = LobbyCodec.Encode(LobbyCodecTests.Snapshot());
        data.Remove(LobbyKeys.AllowLowerUnlock);
        RoomInfo r = LobbyCodec.Decode(9, data)!;
        Assert.False(r.AllowsLowerUnlock);
    }

    [Fact]
    public void Encode_ClampsUnlocks_AndSkipsZeroIds()
    {
        string? text = LobbyCodec.EncodeMemberUnlocks(new[] { new MemberUnlock(Host, 15), new MemberUnlock(0, 3), new MemberUnlock(Guest, -2) });
        Assert.Equal($"{Host}:10,{Guest}:0", text);
        Assert.Null(LobbyCodec.EncodeMemberUnlocks(Array.Empty<MemberUnlock>()));
    }

    [Theory]
    [InlineData("1:11", 0)] // above 10
    [InlineData("1:-1", 0)] // negative
    [InlineData("0:3", 0)] // zero id
    [InlineData("abc:3", 0)]
    [InlineData("1:3:4", 0)]
    [InlineData("1:3,1:4", 1)] // the same player twice: the first counts
    [InlineData("1:3,2:4,3:5,4:6,5:7", 4)] // never more than the max players (4)
    [InlineData("1:3,,2:x,3:5", 2)]
    public void Decode_TrustsNothing(string text, int count)
    {
        IReadOnlyList<MemberUnlock> list = LobbyCodec.DecodeMemberUnlocks(text, 4);
        Assert.Equal(count, list.Count);
        Assert.All(list, m => Assert.InRange(m.MaxAscension, 0, 10));
    }

    [Fact]
    public void Decode_TooLong_IsDropped()
    {
        Assert.Empty(LobbyCodec.DecodeMemberUnlocks(string.Join(",", Enumerable.Range(1, 200).Select(i => $"{76561190000000000 + i}:5")), 4));
    }

    // ───────────── joining ─────────────

    [Fact]
    public void AboveUnlock_Off_IsLocked()
    {
        Assert.Equal(JoinVerdict.AscensionLocked, Compatibility.Evaluate(Room(10, allow: false), Me(3)).Verdict);
        Assert.False(Compatibility.PlaysAboveUnlock(Room(10, allow: false), Me(3)));
    }

    [Fact]
    public void AboveUnlock_On_JoinsAndPlaysTheRoomsAscension()
    {
        RoomInfo room = Room(10, allow: true);
        Assert.Equal(JoinVerdict.Joinable, Compatibility.Evaluate(room, Me(3)).Verdict);
        Assert.True(Compatibility.PlaysAboveUnlock(room, Me(3)));
    }

    [Theory]
    [InlineData(3, 3)] // not above
    [InlineData(2, null)] // unknown unlock
    public void PlaysAboveUnlock_OnlyWhenAbove(int asc, int? mine)
    {
        Assert.False(Compatibility.PlaysAboveUnlock(Room(asc, allow: true), Me(mine)));
    }

    [Fact]
    public void PlaysAboveUnlock_NotForDailyOrSavedRuns()
    {
        Assert.False(Compatibility.PlaysAboveUnlock(Room(10, true, RoomGameMode.Daily), Me(3)));
        Assert.False(Compatibility.PlaysAboveUnlock(Room(10, true, stage: RoomStage.Loaded), Me(3)));
    }

    // ───────────── quick join: the room's own ascension ─────────────

    [Fact]
    public void QuickJoin_AllowedRoomAboveUnlock_IsACandidate_ComparedByItsOwnAscension()
    {
        LocalProfile me = Me(3);
        RoomInfo room = Room(10, allow: true) with { Listed = true };
        var entry = new RoomEntry(room, Compatibility.Evaluate(room, me), 40, false);

        QuickJoinPick any = QuickJoin.Pick(new[] { entry }, MatchConditions.Any);
        Assert.Same(entry, any.Room);
        Assert.Equal(0, any.TooHigh);

        // The range is the room's ascension (A10), not what this player has unlocked.
        Assert.Null(QuickJoin.Pick(new[] { entry }, new MatchConditions { MaxAscension = 5 }).Room);
        Assert.Same(entry, QuickJoin.Pick(new[] { entry }, new MatchConditions { MinAscension = 8 }).Room);
    }

    [Fact]
    public void QuickJoin_LockedRoom_CountsAsTooHigh()
    {
        RoomInfo room = Room(10, allow: false);
        var entry = new RoomEntry(room, Compatibility.Evaluate(room, Me(3)), 40, false);
        QuickJoinPick p = QuickJoin.Pick(new[] { entry }, MatchConditions.Any);
        Assert.Null(p.Room);
        Assert.Equal(1, p.TooHigh);
    }

    // ───────────── the cap and who holds it down ─────────────

    [Fact]
    public void LobbyCap_Off_IsTheLowestUnlock_On_IsTheHosts()
    {
        Assert.Equal(3, HostAscensions.LobbyCap(false, 10, new[] { 10, 3, 7 }));
        Assert.Equal(10, HostAscensions.LobbyCap(true, 10, new[] { 10, 3, 7 }));
        Assert.Equal(10, HostAscensions.LobbyCap(false, 10, Array.Empty<int>()));
    }

    [Fact]
    public void HeldDownBy_NamesThePlayersAtTheCap()
    {
        var members = new[] { new MemberUnlock(Host, 10), new MemberUnlock(Guest, 3), new MemberUnlock(3, 3), new MemberUnlock(4, 7) };
        Assert.Equal(new ulong[] { Guest, 3 }, HostAscensions.HeldDownBy(members, Host, allowLower: false).Select(m => m.SteamId));
        Assert.Empty(HostAscensions.HeldDownBy(members, Host, allowLower: true));
        Assert.Empty(HostAscensions.HeldDownBy(new[] { new MemberUnlock(Host, 3), new MemberUnlock(Guest, 5) }, Host, false));
    }

    // ───────────── display, setup and reopen ─────────────

    [Fact]
    public void MemberUnlocks_Text()
    {
        var members = new[] { new MemberUnlock(Host, 10), new MemberUnlock(Guest, 3) };
        Assert.Equal("Ironside A10 · ? A3", RoomDisplay.MemberUnlocks(members, id => id == Host ? "Ironside" : ""));
    }

    [Fact]
    public void Setup_CarriesTheOption()
    {
        RoomSetupPlan plan = RoomSetups.Plan(new RoomSetup(RoomVisibility.Lounge, "", AllowLowerUnlock: true), RoomGameMode.Standard, RoomStage.Lobby);
        Assert.True(plan.AllowLowerUnlock);
        Assert.False(RoomSetups.Plan(new RoomSetup(RoomVisibility.Lounge, ""), RoomGameMode.Standard, RoomStage.Lobby).AllowLowerUnlock);
    }

    [Fact]
    public void Reopen_KeepsTheOption_AndAnOldNoteIsOff()
    {
        var reopen = new RoomReopen(RoomGameMode.Standard, RoomVisibility.Lounge, "", AllowLowerUnlock: true);
        RoomReopen? back = RoomReopens.Parse(RoomReopens.Serialize(reopen));
        Assert.True(back!.AllowLowerUnlock);
        Assert.True(RoomSetups.FromReopen(back).AllowLowerUnlock);

        RoomReopen? old = RoomReopens.Parse("{\"Mode\":\"Standard\",\"Visibility\":\"Lounge\",\"Title\":\"\"}");
        Assert.False(old!.AllowLowerUnlock);
    }
}
