using System;
using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>[Quick Join] with conditions (#25): which rooms match, which are candidates, and which one is picked.</summary>
public class QuickJoinTests
{
    private static readonly CharacterRuleWire Defect = new(true, new[] { "DEFECT" }, null, false);
    private static readonly CharacterRuleWire Silent = new(true, new[] { "SILENT" }, null, false);
    private static readonly CharacterRuleWire Banned = new(true, new[] { "IRONCLAD", "SILENT", "DEFECT" }, null, false);
    private static readonly CharacterRuleWire Seats = new(true, null, new string?[] { "DEFECT", null, null, null }, false);
    private static readonly CharacterRuleWire UniqueOnly = new(true, null, null, true);

    private static RoomInfo Room(
        ulong id,
        RoomGameMode mode = RoomGameMode.Standard,
        int asc = 0,
        CharacterRuleWire? rule = null,
        RoomStage stage = RoomStage.Lobby,
        int members = 1) => new()
    {
        LobbyId = id,
        Protocol = LobbyKeys.ProtocolVersion,
        Mode = mode,
        Ascension = asc,
        CharacterRule = rule,
        Stage = stage,
        Members = members,
        MaxMembers = 4,
        HostSteamId = 1000 + id,
    };

    private static RoomEntry Entry(RoomInfo r, JoinVerdict v = JoinVerdict.Joinable, int? ping = 40, bool friend = false) =>
        new(r, new JoinCheck(v), ping, friend);

    private static RoomEntry Entry(ulong id, JoinVerdict v = JoinVerdict.Joinable, int? ping = 40, bool friend = false) =>
        Entry(Room(id), v, ping, friend);

    private static readonly Func<int, int> First = _ => 0;

    // ───────────── RoomMatch: kinds AND, values OR ─────────────

    [Fact]
    public void Any_MatchesEverything()
    {
        Assert.True(MatchConditions.Any.IsAny);
        Assert.True(RoomMatch.Matches(Room(1, RoomGameMode.Daily, 7, Seats), MatchConditions.Any));
    }

    [Fact]
    public void Modes_AreOr()
    {
        var c = new MatchConditions { Modes = new[] { RoomGameMode.Standard, RoomGameMode.Custom } };
        Assert.True(RoomMatch.Matches(Room(1, RoomGameMode.Standard), c));
        Assert.True(RoomMatch.Matches(Room(1, RoomGameMode.Custom), c));
        Assert.False(RoomMatch.Matches(Room(1, RoomGameMode.Daily), c));
        Assert.False(RoomMatch.Matches(Room(1, RoomGameMode.Unknown), c));
    }

    [Theory]
    [InlineData(0, null, 0, true)]
    [InlineData(10, 10, 10, true)] // exactly 10
    [InlineData(10, 10, 9, false)]
    [InlineData(3, 5, 2, false)]
    [InlineData(3, 5, 3, true)]
    [InlineData(3, 5, 5, true)]
    [InlineData(3, 5, 6, false)]
    [InlineData(4, null, 10, true)] // no upper bound
    public void Ascension_IsARange(int min, int? max, int asc, bool matches)
    {
        var c = new MatchConditions { MinAscension = min, MaxAscension = max };
        Assert.Equal(matches, RoomMatch.Matches(Room(1, asc: asc), c));
    }

    [Fact]
    public void OnlyCharacter_IsOrAmongTheCharacters_AndOnlyOneCharacterRooms()
    {
        var c = new MatchConditions { CharacterRule = CharacterCondition.OnlyCharacter, Characters = new[] { "DEFECT", "SILENT" } };
        Assert.True(RoomMatch.Matches(Room(1, rule: Defect), c));
        Assert.True(RoomMatch.Matches(Room(1, rule: Silent), c));
        Assert.False(RoomMatch.Matches(Room(1, rule: new CharacterRuleWire(true, new[] { "IRONCLAD" }, null, false)), c));
        Assert.False(RoomMatch.Matches(Room(1), c)); // no rule
        Assert.False(RoomMatch.Matches(Room(1, rule: Banned), c)); // several allowed
        Assert.False(RoomMatch.Matches(Room(1, rule: Seats), c)); // seat 1 Defect is not "everyone Defect"
        Assert.False(RoomMatch.Matches(Room(1, rule: CharacterRuleWire.Unknown), c));
    }

    [Fact]
    public void OnlyCharacter_WithNoCharacterTicked_IsAnyOneCharacterRoom()
    {
        var c = new MatchConditions { CharacterRule = CharacterCondition.OnlyCharacter };
        Assert.True(RoomMatch.Matches(Room(1, rule: Defect), c));
        Assert.False(RoomMatch.Matches(Room(1), c));
    }

    [Fact]
    public void NoRule_LeavesOutEveryRule_EvenUnreadableOnes()
    {
        var c = new MatchConditions { CharacterRule = CharacterCondition.NoRule };
        Assert.True(RoomMatch.Matches(Room(1), c));
        Assert.False(RoomMatch.Matches(Room(1, rule: UniqueOnly), c));
        Assert.False(RoomMatch.Matches(Room(1, rule: Defect), c));
        Assert.False(RoomMatch.Matches(Room(1, rule: CharacterRuleWire.Unknown), c));
    }

    [Fact]
    public void Kinds_AreAnd_StandardA10Defect()
    {
        var c = new MatchConditions
        {
            Modes = new[] { RoomGameMode.Standard },
            MinAscension = 10,
            MaxAscension = 10,
            CharacterRule = CharacterCondition.OnlyCharacter,
            Characters = new[] { "DEFECT" },
        };
        Assert.True(RoomMatch.Matches(Room(1, RoomGameMode.Standard, 10, Defect), c));
        Assert.False(RoomMatch.Matches(Room(1, RoomGameMode.Custom, 10, Defect), c));
        Assert.False(RoomMatch.Matches(Room(1, RoomGameMode.Standard, 9, Defect), c));
        Assert.False(RoomMatch.Matches(Room(1, RoomGameMode.Standard, 10, Silent), c));
    }

    // ───────────── Normalize ─────────────

    [Fact]
    public void Normalize_ClampsAscensionToUnlocks_AndTopMeansNoBound()
    {
        MatchConditions n = RoomMatch.Normalize(new MatchConditions { MinAscension = 8, MaxAscension = 12 }, myMaxAscension: 5);
        Assert.Equal(5, n.MinAscension);
        Assert.Null(n.MaxAscension);

        n = RoomMatch.Normalize(new MatchConditions { MinAscension = 6, MaxAscension = 2 }, 10);
        Assert.Equal(6, n.MinAscension);
        Assert.Equal(6, n.MaxAscension); // max never below min

        n = RoomMatch.Normalize(new MatchConditions { MinAscension = -3, MaxAscension = 4 }, 10);
        Assert.Equal(0, n.MinAscension);
        Assert.Equal(4, n.MaxAscension);
    }

    [Fact]
    public void Normalize_CleansModesAndCharacters()
    {
        MatchConditions n = RoomMatch.Normalize(new MatchConditions
        {
            Modes = new[] { RoomGameMode.Daily, RoomGameMode.Unknown, RoomGameMode.Standard, RoomGameMode.Daily, (RoomGameMode)99 },
            CharacterRule = CharacterCondition.OnlyCharacter,
            Characters = new[] { "DEFECT", "", "DEFECT", "SILENT" },
        }, 10);
        Assert.Equal(new[] { RoomGameMode.Standard, RoomGameMode.Daily }, n.Modes);
        Assert.Equal(new[] { "DEFECT", "SILENT" }, n.Characters);

        n = RoomMatch.Normalize(new MatchConditions { CharacterRule = CharacterCondition.NoRule, Characters = new[] { "DEFECT" } }, 10);
        Assert.Empty(n.Characters);

        n = RoomMatch.Normalize(new MatchConditions { CharacterRule = (CharacterCondition)7 }, 10);
        Assert.Equal(CharacterCondition.Any, n.CharacterRule);
        Assert.Equal(MatchConditions.Any, RoomMatch.Normalize(null, 10));
    }

    // ───────────── hosting with the conditions ─────────────

    [Theory]
    [InlineData(0, null, 3, 10, 3)] // any: the player's last choice
    [InlineData(10, 10, 3, 10, 10)]
    [InlineData(5, 8, 9, 10, 8)]
    [InlineData(5, 8, 2, 10, 5)]
    [InlineData(5, 8, 6, 10, 6)]
    [InlineData(9, null, 2, 4, 4)] // never above the unlock
    public void HostAscension_KeepsTheLastChoiceInsideTheRange(int min, int? max, int preferred, int unlocked, int expected)
    {
        var c = new MatchConditions { MinAscension = min, MaxAscension = max };
        Assert.Equal(expected, RoomMatch.HostAscension(c, preferred, unlocked));
    }

    [Fact]
    public void HostModeAndRule_OnlyWhenOneIsClear()
    {
        Assert.Null(RoomMatch.HostMode(MatchConditions.Any));
        Assert.Equal(RoomGameMode.Custom, RoomMatch.HostMode(new MatchConditions { Modes = new[] { RoomGameMode.Custom } }));
        Assert.Null(RoomMatch.HostMode(new MatchConditions { Modes = new[] { RoomGameMode.Standard, RoomGameMode.Custom } }));

        Assert.Null(RoomMatch.HostRule(MatchConditions.Any, "RANDOM_CHARACTER"));
        Assert.Null(RoomMatch.HostRule(new MatchConditions { CharacterRule = CharacterCondition.OnlyCharacter }, "RANDOM_CHARACTER"));
        CharacterRule? rule = RoomMatch.HostRule(new MatchConditions { CharacterRule = CharacterCondition.OnlyCharacter, Characters = new[] { "DEFECT", "SILENT" } }, "RANDOM_CHARACTER");
        Assert.Equal(new CharacterRule { Kind = CharacterRuleKind.Single, Character = "DEFECT" }, rule);
    }

    // ───────────── candidates ─────────────

    [Fact]
    public void Pick_TakesOnlyJoinableNewRunLobbies()
    {
        var rows = new[]
        {
            Entry(1, JoinVerdict.Mine),
            Entry(Room(2, stage: RoomStage.Loaded)),
            Entry(3, JoinVerdict.Full),
            Entry(4, JoinVerdict.CharacterLocked),
            Entry(5, JoinVerdict.NoLoungeInfo),
            Entry(6, JoinVerdict.ModsIncompatible),
            Entry(7, JoinVerdict.GameVersionDiffers),
            Entry(8, JoinVerdict.Joinable),
        };
        QuickJoinPick p = QuickJoin.Pick(rows, MatchConditions.Any, draw: First);
        Assert.Equal(8ul, p.Room!.Room.LobbyId);
        Assert.Equal(1, p.Candidates);
    }

    [Fact]
    public void Pick_None_SaysWhatWasLeftOut()
    {
        var rows = new[]
        {
            Entry(1, JoinVerdict.NeedsModSync),
            Entry(2, JoinVerdict.Joinable, ping: 260),
            Entry(Room(3, asc: 8), JoinVerdict.AscensionLocked),
            Entry(4),
            Entry(Room(5, RoomGameMode.Daily)), // doesn't match: not counted anywhere
            Entry(Room(6, RoomGameMode.Custom, 9), JoinVerdict.AscensionLocked), // nor here
        };
        var c = new MatchConditions { Modes = new[] { RoomGameMode.Standard } };
        QuickJoinPick p = QuickJoin.Pick(rows, c, recentlyFailed: id => id == 4);
        Assert.Null(p.Room);
        Assert.Equal(0, p.Candidates);
        Assert.Equal(1, p.NeedsModSync);
        Assert.Equal(1, p.TooFar);
        Assert.Equal(1, p.TooHigh);
        Assert.Equal(1, p.RecentlyFailed);
    }

    [Fact]
    public void Pick_ModSyncRooms_OnlyWhenAsked_AndAfterJoinableOnes()
    {
        var c = new MatchConditions { IncludeModSync = true };
        QuickJoinPick p = QuickJoin.Pick(new[] { Entry(1, JoinVerdict.NeedsModSync, ping: 10), Entry(2, ping: 100) }, c, draw: First);
        Assert.Equal(2ul, p.Room!.Room.LobbyId);
        Assert.Equal(2, p.Candidates);

        p = QuickJoin.Pick(new[] { Entry(1, JoinVerdict.NeedsModSync) }, c, draw: First);
        Assert.Equal(1ul, p.Room!.Room.LobbyId);

        // A full ⟳ room is no candidate even then.
        p = QuickJoin.Pick(new[] { Entry(Room(1, members: 4), JoinVerdict.NeedsModSync) }, c);
        Assert.Null(p.Room);
    }

    [Fact]
    public void Pick_UnknownPing_IsACandidate_AndCapIsInclusive()
    {
        QuickJoinPick p = QuickJoin.Pick(new[] { Entry(1, ping: null), Entry(2, ping: QuickJoin.MaxPingMs) }, MatchConditions.Any, draw: First);
        Assert.Equal(2, p.Candidates);
        Assert.Equal(1ul, p.Room!.Room.LobbyId); // list order
    }

    [Fact]
    public void Pick_Exclude_LeavesRoomsOut()
    {
        QuickJoinPick p = QuickJoin.Pick(new[] { Entry(1), Entry(2) }, MatchConditions.Any, exclude: e => e.Room.LobbyId == 1, draw: First);
        Assert.Equal(2ul, p.Room!.Room.LobbyId);
        Assert.Equal(1, p.Candidates);
    }

    // ───────────── ascension unlock (✖ AscensionLocked) ─────────────

    private static LocalProfile Me(int? maxAscension) => new() { SteamId = 1, GameVersion = "v0.111.1", DbHash = 7, MaxAscension = maxAscension };

    private static RoomInfo Judged(RoomGameMode mode, int asc, RoomStage stage = RoomStage.Lobby) =>
        Room(1, mode, asc, stage: stage) with { GameVersion = "v0.111.1", DbHash = 7, ModHash = LobbyCodec.ComputeModHash(Array.Empty<ModEntry>(), 7) };

    [Theory]
    [InlineData(RoomGameMode.Standard, 6, 5, JoinVerdict.AscensionLocked)]
    [InlineData(RoomGameMode.Custom, 6, 5, JoinVerdict.AscensionLocked)]
    [InlineData(RoomGameMode.Standard, 5, 5, JoinVerdict.Joinable)]
    [InlineData(RoomGameMode.Daily, 6, 5, JoinVerdict.Joinable)] // the daily keeps its own ascension
    [InlineData(RoomGameMode.Standard, 10, null, JoinVerdict.Joinable)] // unknown unlock: no block
    public void Ascension_AboveUnlock_Blocks(RoomGameMode mode, int asc, int? unlocked, JoinVerdict expected)
    {
        Assert.Equal(expected, Compatibility.Evaluate(Judged(mode, asc), Me(unlocked)).Verdict);
    }

    [Fact]
    public void Ascension_SavedRun_IsNotBlocked()
    {
        Assert.Equal(JoinVerdict.Joinable, Compatibility.Evaluate(Judged(RoomGameMode.Standard, 9, RoomStage.Loaded), Me(2)).Verdict);
    }

    [Fact]
    public void Ascension_Locked_IsListedWithTheOtherPlayToUnlockRooms()
    {
        LocalProfile me = Me(3);
        RoomInfo high = Judged(RoomGameMode.Standard, 8) with { LobbyId = 2, HostSteamId = 2, HeartbeatUnix = 100 };
        RoomInfo ok = Judged(RoomGameMode.Standard, 1) with { LobbyId = 3, HostSteamId = 3, HeartbeatUnix = 100 };
        RoomListView v = RoomList.Build(new[] { high, ok }, me, 100, _ => 40);
        Assert.Equal(new ulong[] { 3, 2 }, v.Rows.Select(r => r.Room.LobbyId));
        Assert.False(v.Rows[1].Check.CanJoin);
    }

    // ───────────── the host's "allow random matching" (sl.rm) ─────────────

    [Fact]
    public void RandomMatch_Off_IsNoCandidate_ButStaysJoinable()
    {
        RoomInfo off = Room(1) with { AllowsRandomMatch = false };
        QuickJoinPick p = QuickJoin.Pick(new[] { Entry(off), Entry(2) }, MatchConditions.Any, draw: First);
        Assert.Equal(2ul, p.Room!.Room.LobbyId);
        Assert.Equal(1, p.Candidates);
        Assert.Null(QuickJoin.Pick(new[] { Entry(off) }, MatchConditions.Any).Room);
    }

    [Fact]
    public void Unlisted_IsNoCandidate_FriendsOnlyOrCodeOnly()
    {
        RoomInfo unlisted = Room(1) with { Listed = false };
        Assert.Null(QuickJoin.Pick(new[] { Entry(unlisted, friend: true) }, MatchConditions.Any).Room);
    }

    [Theory]
    [InlineData(true, "1", true)]
    [InlineData(false, "0", false)]
    public void RandomMatch_RoundTrips(bool allowed, string wire, bool read)
    {
        Dictionary<string, string> data = LobbyCodec.Encode(LobbyCodecTests.Snapshot() with { RandomMatch = allowed });
        Assert.Equal(wire, data[LobbyKeys.RandomMatch]);
        Assert.Equal(read, LobbyCodec.Decode(5, data)!.AllowsRandomMatch);
    }

    [Fact]
    public void RandomMatch_MissingKey_IsAllowed_OlderHosts()
    {
        Dictionary<string, string> data = LobbyCodec.Encode(LobbyCodecTests.Snapshot());
        data.Remove(LobbyKeys.RandomMatch);
        Assert.True(LobbyCodec.Decode(5, data)!.AllowsRandomMatch);
        data[LobbyKeys.RandomMatch] = "garbage";
        Assert.True(LobbyCodec.Decode(5, data)!.AllowsRandomMatch);
    }

    [Fact]
    public void RandomMatch_TravelsThroughSetupAndReopen()
    {
        RoomSetupPlan plan = RoomSetups.Plan(new RoomSetup(RoomVisibility.Lounge, "", RandomMatch: false), RoomGameMode.Standard, RoomStage.Lobby);
        Assert.False(plan.RandomMatch);
        Assert.True(RoomSetups.Plan(new RoomSetup(RoomVisibility.Lounge, ""), RoomGameMode.Standard, RoomStage.Lobby).RandomMatch);

        var reopen = new RoomReopen(RoomGameMode.Standard, RoomVisibility.Lounge, "", RandomMatch: false);
        RoomReopen? back = RoomReopens.Parse(RoomReopens.Serialize(reopen));
        Assert.False(back!.RandomMatch);
        Assert.False(RoomSetups.FromReopen(back).RandomMatch);

        // A note written before 0.14.0 (no field) reopens with matching allowed.
        RoomReopen? old = RoomReopens.Parse("{\"Mode\":\"Standard\",\"Visibility\":\"Lounge\",\"Title\":\"\"}");
        Assert.True(old!.RandomMatch);
    }

    // ───────────── the draw ─────────────

    [Fact]
    public void Draw_AmongRoomsWithinSimilarPingOfTheBest()
    {
        var rows = new[] { Entry(1, ping: 20), Entry(2, ping: 45), Entry(3, ping: 50), Entry(4, ping: 51) };
        int seen = 0;
        QuickJoinPick p = QuickJoin.Pick(rows, MatchConditions.Any, draw: n => { seen = n; return n - 1; });
        Assert.Equal(3, seen); // 20, 45, 50 are within 30 ms of 20
        Assert.Equal(3ul, p.Room!.Room.LobbyId);
    }

    [Fact]
    public void Draw_NeverMixesFriendsRoomsWithOthers_NorKnownWithUnknownPing()
    {
        int seen = -1;
        QuickJoin.Pick(new[] { Entry(1, ping: 30, friend: true), Entry(2, ping: 30) }, MatchConditions.Any, draw: n => { seen = n; return 0; });
        Assert.Equal(-1, seen); // only one room was as good: no draw

        QuickJoin.Pick(new[] { Entry(1, ping: 30), Entry(2, ping: null) }, MatchConditions.Any, draw: n => { seen = n; return 0; });
        Assert.Equal(-1, seen);

        // Nor rooms of people this player played with (#27) with strangers'.
        QuickJoin.Pick(new[] { Entry(1, ping: 30) with { HostIsRecent = true }, Entry(2, ping: 30) }, MatchConditions.Any, draw: n => { seen = n; return 0; });
        Assert.Equal(-1, seen);

        QuickJoin.Pick(new[] { Entry(1, ping: null), Entry(2, ping: null) }, MatchConditions.Any, draw: n => { seen = n; return 0; });
        Assert.Equal(2, seen);
    }

    [Fact]
    public void Draw_OutOfRangeIndex_IsClamped()
    {
        QuickJoinPick p = QuickJoin.Pick(new[] { Entry(1), Entry(2) }, MatchConditions.Any, draw: _ => 99);
        Assert.Equal(2ul, p.Room!.Room.LobbyId);
    }

    // ───────────── failed joins ─────────────

    [Fact]
    public void Memory_ForgetsAfterFiveMinutes()
    {
        var m = new QuickJoinMemory();
        m.Failed(7, 100);
        Assert.True(m.IsRecentFailure(7, 100));
        Assert.True(m.IsRecentFailure(7, 100 + QuickJoinMemory.ForgetAfterSeconds - 1));
        Assert.False(m.IsRecentFailure(7, 100 + QuickJoinMemory.ForgetAfterSeconds));
        Assert.False(m.IsRecentFailure(7, 101)); // forgotten for good
        Assert.False(m.IsRecentFailure(8, 100));
    }
}
