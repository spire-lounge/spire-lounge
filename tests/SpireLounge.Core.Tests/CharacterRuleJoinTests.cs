using System;
using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#31: a room's character rule against this player's unlocks, before joining.</summary>
public class CharacterRuleJoinTests
{
    private const string I = "IRONCLAD", S = "SILENT", R = "REGENT", N = "NECROBINDER", D = "DEFECT", Rnd = "RANDOM_CHARACTER";
    private const ulong Me = 76561190000000002;
    private const uint Db = 0x5d828510;
    private static readonly string[] All = { I, S, R, N, D };

    private static CharacterUnlocks Unlocks(params string[] unlocked) => new(All, Rnd, unlocked);

    private static readonly CharacterUnlocks Everything = Unlocks(All);
    private static readonly CharacterUnlocks NewPlayer = Unlocks(I);

    /// <summary>A Lounge room as a reader decodes it, with <paramref name="rule"/> in <c>sl.rule</c>.</summary>
    private static RoomInfo Room(string? rule, int members = 2, int? nextSeat = null, RoomGameMode mode = RoomGameMode.Standard,
        RoomStage stage = RoomStage.Lobby, params string[] characters)
    {
        HostSnapshot s = LobbyCodecTests.Snapshot() with
        {
            DbHash = Db,
            Mode = mode,
            Stage = stage,
            Members = members,
            NextSeat = nextSeat,
            Characters = characters.Length > 0 ? characters : Enumerable.Repeat(I, members).ToArray(),
        };
        Dictionary<string, string> data = LobbyCodec.Encode(s);
        if (rule != null) data[LobbyKeys.CharacterRule] = rule;
        return LobbyCodec.Decode(42, data)!;
    }

    private static LocalProfile Profile(CharacterUnlocks? unlocks) =>
        new() { SteamId = Me, GameVersion = "v0.111.1", DbHash = Db, Characters = unlocks };

    private static RuleJoinCheck Check(RoomInfo room, CharacterUnlocks? me) => CharacterRuleJoin.Check(room, me);

    // ───────────────────────────── reading the room ─────────────────────────────

    [Fact]
    public void NoKey_IsNoRule()
    {
        RuleJoinCheck c = Check(Room(null), NewPlayer);
        Assert.False(c.HasRule);
        Assert.False(c.Blocks);
    }

    [Fact]
    public void Decode_ReadsRuleAndSeat()
    {
        RoomInfo r = Room("1|SILENT||", nextSeat: 1);
        Assert.NotNull(r.CharacterRule);
        Assert.True(r.CharacterRule!.Known);
        Assert.Equal(new[] { S }, r.CharacterRule.Allowed);
        Assert.Equal(1, r.NextSeat);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("99")]
    [InlineData("x")]
    [InlineData("")]
    public void Decode_BadSeat_IsUnknownSeat(string seat)
    {
        HostSnapshot s = LobbyCodecTests.Snapshot();
        Dictionary<string, string> data = LobbyCodec.Encode(s);
        data[LobbyKeys.NextSeat] = seat;
        Assert.Null(LobbyCodec.Decode(1, data)!.NextSeat);
    }

    [Fact]
    public void Encode_WritesNextSeat_OnlyWhenKnown()
    {
        Assert.Equal("2", LobbyCodec.Encode(LobbyCodecTests.Snapshot() with { NextSeat = 2 })[LobbyKeys.NextSeat]);
        Assert.False(LobbyCodec.Encode(LobbyCodecTests.Snapshot()).ContainsKey(LobbyKeys.NextSeat));
    }

    [Theory]
    [InlineData("2|IRONCLAD||")]
    [InlineData("garbage")]
    [InlineData("1|IRON CLAD||")]
    public void UnreadableRule_IsUnknown_AndNeverBlocks(string rule)
    {
        RuleJoinCheck c = Check(Room(rule), NewPlayer);
        Assert.True(c.HasRule);
        Assert.True(c.Unknown);
        Assert.False(c.Blocks);
    }

    [Theory]
    [InlineData(RoomGameMode.Daily, RoomStage.Lobby)]
    [InlineData(RoomGameMode.Standard, RoomStage.Loaded)]
    public void RuleNeverApplies_ToDailyOrSavedRuns(RoomGameMode mode, RoomStage stage)
    {
        RuleJoinCheck c = Check(Room("1|SILENT||", mode: mode, stage: stage), NewPlayer);
        Assert.False(c.HasRule);
        Assert.False(c.Blocks);
    }

    [Fact]
    public void UnknownUnlocks_NeverBlock()
    {
        Assert.False(Check(Room("1|SILENT||"), null).Blocks);
        Assert.Equal(JoinVerdict.Joinable, Compatibility.Evaluate(Room("1|SILENT||"), Profile(null)).Verdict);
    }

    [Fact]
    public void CharacterThisGameLacks_NeverBlocks()
    {
        // A modded character the joiner doesn't have: nothing to judge (the mod difference is shown instead).
        RuleJoinCheck c = Check(Room("1|WATCHER||"), NewPlayer);
        Assert.True(c.HasRule);
        Assert.False(c.Blocks);
        Assert.False(Check(Room("1||WATCHER,WATCHER,WATCHER,WATCHER|", nextSeat: 1), NewPlayer).Blocks);
    }

    // ───────────────────────────── one character ─────────────────────────────

    [Fact]
    public void Single_Unlocked_Joins()
    {
        RuleJoinCheck c = Check(Room("1|SILENT||"), Unlocks(I, S));
        Assert.False(c.Blocks);
        Assert.Equal(CharacterRuleKind.Single, c.Rule!.Kind);
    }

    [Fact]
    public void Single_NotUnlocked_Blocks()
    {
        RuleJoinCheck c = Check(Room("1|SILENT||"), NewPlayer);
        Assert.Equal(RuleBlock.Single, c.Block);
        Assert.Equal(new[] { S }, c.Characters);
    }

    // ───────────────────────────── fixed seats ─────────────────────────────

    [Fact]
    public void Seats_UseTheSeatTheHostAnnounced()
    {
        // Seat 2 (slotId 1) is Silent, seat 3 Regent. Someone left seat 2: the next player gets it, not seat 3.
        const string rule = "1||IRONCLAD,SILENT,REGENT,*|";
        RuleJoinCheck c = Check(Room(rule, members: 2, nextSeat: 1), Unlocks(I, R));
        Assert.Equal(1, c.Seat);
        Assert.Equal(RuleBlock.Seat, c.Block);
        Assert.Equal(new[] { S }, c.Characters);

        Assert.False(Check(Room(rule, members: 2, nextSeat: 1), Unlocks(I, S)).Blocks);
    }

    [Fact]
    public void Seats_FromAnOlderHost_GuessTheSeatFromTheMemberCount()
    {
        // No sl.seat (0.9.0 host): two members → slotIds 0 and 1 taken → this player is seat 3 (slotId 2).
        const string rule = "1||IRONCLAD,SILENT,REGENT,*|";
        RuleJoinCheck c = Check(Room(rule, members: 2), Unlocks(I, S));
        Assert.Equal(2, c.Seat);
        Assert.Equal(RuleBlock.Seat, c.Block);
        Assert.Equal(new[] { R }, c.Characters);
    }

    [Fact]
    public void Seats_FreeSeat_Joins()
    {
        Assert.False(Check(Room("1||IRONCLAD,SILENT,REGENT,*|", members: 3, nextSeat: 3), NewPlayer).Blocks);
    }

    [Fact]
    public void Seats_PastTheFourth_AreFree()
    {
        Assert.False(Check(Room("1||SILENT,SILENT,SILENT,SILENT|", members: 5, nextSeat: 5), NewPlayer).Blocks);
    }

    [Fact]
    public void Seats_RandomSeat_NeedsEveryCharacter()
    {
        // The game locks its random button until every character is unlocked.
        const string rule = "1||IRONCLAD,RANDOM_CHARACTER,*,*|";
        RuleJoinCheck c = Check(Room(rule, members: 1, nextSeat: 1), Unlocks(I, S, R, N));
        Assert.Equal(RuleBlock.SeatRandom, c.Block);
        Assert.False(Check(Room(rule, members: 1, nextSeat: 1), Everything).Blocks);
    }

    [Fact]
    public void Seats_RandomSeat_InACustomRun_IsFree()
    {
        // Custom runs have no random: a host's random seat there means nothing (Normalize drops it).
        Assert.False(Check(Room("1||IRONCLAD,RANDOM_CHARACTER,*,*|", members: 1, nextSeat: 1, mode: RoomGameMode.Custom), NewPlayer).Blocks);
    }

    // ───────────────────────────── banned ─────────────────────────────

    [Fact]
    public void Banned_SomeAllowedUnlocked_Joins()
    {
        Assert.False(Check(Room("1|IRONCLAD.SILENT.REGENT.NECROBINDER||"), NewPlayer).Blocks);
    }

    [Fact]
    public void Banned_NoAllowedUnlocked_Blocks()
    {
        RuleJoinCheck c = Check(Room("1|SILENT.REGENT||"), NewPlayer);
        Assert.Equal(RuleBlock.Allowed, c.Block);
        Assert.Equal(new[] { S, R }, c.Characters);
    }

    // ───────────────────────────── no duplicates ─────────────────────────────

    [Fact]
    public void Unique_MyOnlyCharacterIsTaken_Blocks()
    {
        // The host turns a newcomer to a free allowed character, a locked one if none is unlocked: so don't join.
        RuleJoinCheck c = Check(Room("1|||u", members: 1, characters: new[] { I }), NewPlayer);
        Assert.Equal(RuleBlock.Taken, c.Block);
        Assert.Equal(new[] { S, R, N, D }, c.Characters);
    }

    [Fact]
    public void Unique_AFreeUnlockedCharacter_Joins()
    {
        Assert.False(Check(Room("1|||u", members: 1, characters: new[] { I }), Unlocks(I, D)).Blocks);
        Assert.False(Check(Room("1|||u", members: 1, characters: new[] { S }), NewPlayer).Blocks);
    }

    [Fact]
    public void Unique_EveryAllowedTaken_LetsADuplicateThrough()
    {
        // Two allowed, both taken: the host gives up on "no duplicates" and keeps an unlocked character.
        Assert.False(Check(Room("1|IRONCLAD.SILENT||u", members: 2, characters: new[] { I, S }), NewPlayer).Blocks);
    }

    [Fact]
    public void Unique_RandomPicks_DontTakeACharacter()
    {
        Assert.False(Check(Room("1|||u", members: 1, characters: new[] { Rnd }), NewPlayer).Blocks);
    }

    // ───────────────────────────── verdict and order ─────────────────────────────

    [Fact]
    public void Verdict_CharacterLocked_CarriesTheReason()
    {
        JoinCheck check = Compatibility.Evaluate(Room("1|SILENT||"), Profile(NewPlayer));
        Assert.Equal(JoinVerdict.CharacterLocked, check.Verdict);
        Assert.False(check.CanJoin);
        Assert.Equal(RuleBlock.Single, check.Rule!.Block);
        Assert.Equal(StatusBadge.Blocked, StatusBadges.Of(check.Verdict));
    }

    [Fact]
    public void Verdict_Joinable_StillCarriesTheRule()
    {
        JoinCheck check = Compatibility.Evaluate(Room("1|SILENT||"), Profile(Unlocks(I, S)));
        Assert.Equal(JoinVerdict.Joinable, check.Verdict);
        Assert.Equal(CharacterRuleKind.Single, check.Rule!.Rule!.Kind);
    }

    [Fact]
    public void Verdict_FullRoomWithALockedCharacter_SaysLocked()
    {
        // Waiting for a free seat would not help.
        RoomInfo full = Room("1|SILENT||", members: 4);
        Assert.Equal(JoinVerdict.CharacterLocked, Compatibility.Evaluate(full, Profile(NewPlayer)).Verdict);
    }

    [Fact]
    public void Verdict_LockedBeatsModSync_ButNotModsNoButtonFixes()
    {
        var gameplay = new ModEntry("BaseLib", "3.1.0", 3500000001, true);
        HostSnapshot s = LobbyCodecTests.Snapshot(gameplay) with { DbHash = Db };
        Dictionary<string, string> data = LobbyCodec.Encode(s);
        data[LobbyKeys.CharacterRule] = "1|SILENT||";
        RoomInfo room = LobbyCodec.Decode(42, data)!;

        // Missing a Workshop mod is fixable (⟳), but the restart would not unlock Silent.
        Assert.Equal(JoinVerdict.CharacterLocked, Compatibility.Evaluate(room, Profile(NewPlayer)).Verdict);
        Assert.Equal(JoinVerdict.NeedsModSync, Compatibility.Evaluate(room, Profile(Unlocks(I, S))).Verdict);

        // Mods no button fixes (here: a list too long to publish, and the hashes differ) are said first, with the rule
        // kept for the detail.
        data[LobbyKeys.ModsTruncated] = "1";
        JoinCheck c = Compatibility.Evaluate(LobbyCodec.Decode(42, data)!, Profile(NewPlayer));
        Assert.Equal(JoinVerdict.ModsIncompatible, c.Verdict);
        Assert.Equal(RuleBlock.Single, c.Rule!.Block);
    }

    [Fact]
    public void List_PutsLockedRooms_FirstAmongTheBlocked()
    {
        RoomInfo locked = Room("1|SILENT||") with { LobbyId = 1, HostSteamId = 11 };
        RoomInfo version = Room(null) with { LobbyId = 2, HostSteamId = 12, GameVersion = "v0.110.0" };
        RoomInfo open = Room(null) with { LobbyId = 3, HostSteamId = 13 };
        RoomInfo friend = new() { LobbyId = 4, Protocol = 0, HostSteamId = 14, HasLoungeData = false, FriendsInRoom = new ulong[] { 14 } };
        RoomListView view = RoomList.Build(new[] { version, locked, friend, open }, Profile(NewPlayer), 1_797_310_010, _ => null, showOtherVersions: true);
        Assert.Equal(new ulong[] { 3, 4, 1, 2 }, view.Rows.Select(r => r.Room.LobbyId).ToArray());
    }
}
