using System;
using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

public class CharacterRuleTests
{
    private const string I = "IRONCLAD", S = "SILENT", R = "REGENT", N = "NECROBINDER", D = "DEFECT", Rnd = "RANDOM_CHARACTER";

    private static readonly CharacterCatalog Standard = new(new[] { I, S, R, N, D }, Rnd, RandomSelectable: true);
    private static readonly CharacterCatalog Custom = Standard with { RandomSelectable = false };

    private static CharacterRule Single(string c) => new() { Kind = CharacterRuleKind.Single, Character = c };
    private static CharacterRule Seats(params string?[] seats) => new() { Kind = CharacterRuleKind.Seats, Seats = seats };
    private static CharacterRule Banned(params string[] banned) => new() { Kind = CharacterRuleKind.Banned, Banned = banned };
    private static CharacterRule Unique => new() { Unique = true };

    private static RulePlayer P(ulong id, int seat, string character, params string[] unlocked) =>
        new(id, seat, character, unlocked.Length > 0 ? unlocked : null);

    private static Dictionary<ulong, string> Changes(RulePlan plan) => plan.Changes.ToDictionary(c => c.Id, c => c.Character);

    // ───────────────────────────── normalize ─────────────────────────────

    [Fact]
    public void NullAndFreeAreFree()
    {
        Assert.True(CharacterRules.Normalize(null, Standard).IsFree);
        Assert.True(CharacterRules.Normalize(CharacterRule.Free, Standard).IsFree);
    }

    [Fact]
    public void SingleWithUnknownCharacterIsFree() =>
        Assert.True(CharacterRules.Normalize(Single("WATCHER"), Standard).IsFree);

    [Fact]
    public void SingleDropsUnique() =>
        Assert.Equal(Single(I), CharacterRules.Normalize(Single(I) with { Unique = true }, Standard));

    [Fact]
    public void SeatsDropUnknownAndExtraSeats()
    {
        CharacterRule r = CharacterRules.Normalize(Seats("WATCHER", S, null, null, I, D), Standard);
        Assert.Equal(new string?[] { null, S, null, null }, r.Seats);
    }

    [Fact]
    public void AllFreeSeatsIsFreeButKeepsUnique()
    {
        CharacterRule r = CharacterRules.Normalize(Seats(null, null) with { Unique = true }, Standard);
        Assert.Equal(CharacterRuleKind.Free, r.Kind);
        Assert.True(r.Unique);
        Assert.False(r.IsFree);
    }

    [Fact]
    public void RandomSeatIsFreeInCustom()
    {
        Assert.Equal(Rnd, CharacterRules.Normalize(Seats(Rnd, S), Standard).Seats[0]);
        Assert.Null(CharacterRules.Normalize(Seats(Rnd, S), Custom).Seats[0]);
    }

    [Fact]
    public void BanningEveryCharacterBansNone() =>
        Assert.True(CharacterRules.Normalize(Banned(I, S, R, N, D), Standard).IsFree);

    [Fact]
    public void BannedKeepsGameOrderAndDropsUnknown() =>
        Assert.Equal(new[] { S, D }, CharacterRules.Normalize(Banned(D, "WATCHER", S, S), Standard).Banned);

    // ───────────────────────────── allows ─────────────────────────────

    [Fact]
    public void SingleAllowsOnlyThatCharacter()
    {
        CharacterRule r = Single(S);
        Assert.True(CharacterRules.Allows(r, 2, S, new[] { S }, Standard));
        Assert.False(CharacterRules.Allows(r, 2, I, Array.Empty<string>(), Standard));
        Assert.False(CharacterRules.Allows(r, 2, Rnd, Array.Empty<string>(), Standard));
    }

    [Fact]
    public void FixedSeatTakesOnlyItsCharacterFreeSeatTakesAny()
    {
        CharacterRule r = Seats(I, null);
        Assert.True(CharacterRules.Allows(r, 0, I, Array.Empty<string>(), Standard));
        Assert.False(CharacterRules.Allows(r, 0, S, Array.Empty<string>(), Standard));
        Assert.True(CharacterRules.Allows(r, 1, D, Array.Empty<string>(), Standard));
        Assert.True(CharacterRules.Allows(r, 1, Rnd, Array.Empty<string>(), Standard));
        Assert.True(CharacterRules.Allows(r, 3, S, Array.Empty<string>(), Standard)); // seats past the rule are free
    }

    [Fact]
    public void RandomSeatTakesOnlyRandom()
    {
        CharacterRule r = Seats(Rnd);
        Assert.True(CharacterRules.Allows(r, 0, Rnd, Array.Empty<string>(), Standard));
        Assert.False(CharacterRules.Allows(r, 0, I, Array.Empty<string>(), Standard));
    }

    [Fact]
    public void BannedCharacterIsNotAllowedRandomIs()
    {
        CharacterRule r = Banned(D);
        Assert.False(CharacterRules.Allows(r, 1, D, Array.Empty<string>(), Standard));
        Assert.True(CharacterRules.Allows(r, 1, S, Array.Empty<string>(), Standard));
        Assert.True(CharacterRules.Allows(r, 1, Rnd, Array.Empty<string>(), Standard));
    }

    [Fact]
    public void UniqueRefusesTakenCharacter()
    {
        Assert.False(CharacterRules.Allows(Unique, 1, S, new[] { S }, Standard));
        Assert.True(CharacterRules.Allows(Unique, 1, S, new[] { I }, Standard));
    }

    [Fact]
    public void NoRandomInCustom() =>
        Assert.False(CharacterRules.Allows(Banned(D), 1, Rnd, Array.Empty<string>(), Custom));

    // ───────────────────────────── resolve ─────────────────────────────

    [Fact]
    public void FreeRuleChangesNothing() =>
        Assert.Empty(CharacterRules.Resolve(CharacterRule.Free, new[] { P(1, 0, S), P(2, 1, S) }, Standard).Changes);

    [Fact]
    public void SingleMovesEveryoneToIt()
    {
        RulePlan plan = CharacterRules.Resolve(Single(R), new[] { P(1, 0, I), P(2, 1, R), P(3, 2, Rnd) }, Standard);
        Assert.Equal(new Dictionary<ulong, string> { [1] = R, [3] = R }, Changes(plan));
    }

    [Fact]
    public void LockedCharacterIsEnforcedAndMarked()
    {
        RulePlan plan = CharacterRules.Resolve(Single(S), new[] { P(1, 0, S), P(2, 1, I, I) }, Standard);
        RuleChange c = Assert.Single(plan.Changes);
        Assert.Equal((2UL, S, true), (c.Id, c.Character, c.Locked));
    }

    [Fact]
    public void FixedSeatsAreSet()
    {
        RulePlan plan = CharacterRules.Resolve(Seats(I, S), new[] { P(1, 0, S), P(2, 1, I), P(3, 2, D) }, Standard);
        Assert.Equal(new Dictionary<ulong, string> { [1] = I, [2] = S }, Changes(plan));
    }

    [Fact]
    public void BannedPickGoesToFirstUnlockedAllowed()
    {
        // Player 2 has unlocked only the Ironclad and the Regent: the Regent is the first allowed one they have.
        RulePlan plan = CharacterRules.Resolve(Banned(I), new[] { P(1, 0, S), P(2, 1, I, I, R) }, Standard);
        Assert.Equal(new Dictionary<ulong, string> { [2] = R }, Changes(plan));
        Assert.False(plan.Changes[0].Locked);
    }

    [Fact]
    public void BannedPickFallsBackToLockedWhenNothingAllowedIsUnlocked()
    {
        RulePlan plan = CharacterRules.Resolve(Banned(I), new[] { P(1, 0, I, I) }, Standard);
        RuleChange c = Assert.Single(plan.Changes);
        Assert.Equal((S, true), (c.Character, c.Locked));
    }

    [Fact]
    public void UniqueTurnsBackTheLastChangedPlayer()
    {
        RulePlayer[] players = { P(1, 0, S), P(2, 1, S) };
        Assert.Equal(new Dictionary<ulong, string> { [2] = I }, Changes(CharacterRules.Resolve(Unique, players, Standard, lastChanged: 2)));
        Assert.Equal(new Dictionary<ulong, string> { [1] = I }, Changes(CharacterRules.Resolve(Unique, players, Standard, lastChanged: 1)));
    }

    [Fact]
    public void UniqueKeepsLowerSeatWithoutLastChanged() =>
        Assert.Equal(new Dictionary<ulong, string> { [2] = I }, Changes(CharacterRules.Resolve(Unique, new[] { P(2, 1, S), P(1, 0, S) }, Standard)));

    [Fact]
    public void FixedSeatWinsOverEarlierFreePlayer()
    {
        // Seat 2 (index 1) is fixed to Silent; the host on seat 1 plays Silent and must move.
        CharacterRule r = Seats(null, S) with { Unique = true };
        RulePlan plan = CharacterRules.Resolve(r, new[] { P(1, 0, S), P(2, 1, I) }, Standard);
        Assert.Equal(new Dictionary<ulong, string> { [1] = I, [2] = S }, Changes(plan));
        Assert.False(plan.UniqueBroken);
    }

    [Fact]
    public void UniqueBrokenWhenTooFewCharacters()
    {
        CharacterRule r = Banned(S, R, N) with { Unique = true }; // only Ironclad and Defect
        RulePlan plan = CharacterRules.Resolve(r, new[] { P(1, 0, I), P(2, 1, D), P(3, 2, I) }, Standard, lastChanged: 3);
        Assert.True(plan.UniqueBroken);
        Assert.Empty(plan.Changes); // a duplicate is the best it can do; player 3 keeps an allowed character
    }

    [Fact]
    public void RandomStaysRandomWhileLobbyIsOpen() =>
        Assert.Empty(CharacterRules.Resolve(Banned(D), new[] { P(1, 0, Rnd) }, Standard).Changes);

    // ───────────────────────────── resolve for start ─────────────────────────────

    [Fact]
    public void UnconstrainedRandomIsLeftToTheGame() =>
        Assert.Empty(CharacterRules.ResolveForStart(Seats(I), new[] { P(1, 0, I), P(2, 1, Rnd) }, Standard, _ => 0).Changes);

    [Fact]
    public void RandomSeatIsLeftToTheGame() =>
        Assert.Equal(Rnd, Assert.Single(CharacterRules.ResolveForStart(Seats(Rnd), new[] { P(1, 0, I) }, Standard, _ => 0).Changes).Character);

    [Fact]
    public void ConstrainedRandomIsResolvedWithinTheRule()
    {
        RulePlan plan = CharacterRules.ResolveForStart(Banned(I, S) with { Unique = true }, new[] { P(1, 0, R), P(2, 1, Rnd) }, Standard, n => n - 1);
        // Allowed: Regent, Necrobinder, Defect; Regent taken → Necrobinder, Defect; rng picks the last.
        Assert.Equal(new Dictionary<ulong, string> { [2] = D }, Changes(plan));
    }

    [Fact]
    public void RandomSeatWithUniqueIsResolvedAvoidingOthers()
    {
        RulePlan plan = CharacterRules.ResolveForStart(Seats(I, Rnd) with { Unique = true }, new[] { P(1, 0, I), P(2, 1, Rnd) }, Standard, _ => 0);
        Assert.Equal(new Dictionary<ulong, string> { [2] = S }, Changes(plan));
    }

    [Fact]
    public void StartKeepsEarlierChanges()
    {
        RulePlan plan = CharacterRules.ResolveForStart(Single(N), new[] { P(1, 0, I), P(2, 1, N) }, Standard, _ => 0);
        Assert.Equal(new Dictionary<ulong, string> { [1] = N }, Changes(plan));
    }

    // ───────────────────────────── codec ─────────────────────────────

    [Theory]
    [MemberData(nameof(EncodeCases))]
    public void Encodes(CharacterRule rule, string? expected) => Assert.Equal(expected, CharacterRuleCodec.Encode(rule, Standard));

    public static IEnumerable<object?[]> EncodeCases() => new[]
    {
        new object?[] { CharacterRule.Free, null },
        new object?[] { Single(I), "1|IRONCLAD||" },
        new object?[] { Seats(I, S), "1||IRONCLAD,SILENT,*,*|" },
        new object?[] { Banned(D) with { Unique = true }, "1|IRONCLAD.SILENT.REGENT.NECROBINDER||u" },
        new object?[] { Unique, "1|||u" },
        new object?[] { Seats(null, null, null, Rnd), "1||*,*,*,RANDOM_CHARACTER|" },
    };

    [Theory]
    [MemberData(nameof(RoundTripCases))]
    public void RoundTrips(CharacterRule rule)
    {
        string? value = CharacterRuleCodec.Encode(rule, Standard);
        Assert.Equal(CharacterRules.Normalize(rule, Standard), CharacterRuleCodec.ToRule(CharacterRuleCodec.Decode(value), Standard));
    }

    public static IEnumerable<object[]> RoundTripCases() => new[]
    {
        new object[] { CharacterRule.Free },
        new object[] { Single(R) },
        new object[] { Seats(I, null, S, Rnd) with { Unique = true } },
        new object[] { Banned(N, D) },
        new object[] { Unique },
    };

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1|||")]
    [InlineData("1||*,*,*,*|")]
    public void NoRule(string? value) => Assert.Null(CharacterRuleCodec.Decode(value));

    [Theory]
    [InlineData("2|IRONCLAD||")]
    [InlineData("1|IRONCLAD|")]
    [InlineData("1|IRON CLAD||")]
    [InlineData("1|[b]x[/b]||")]
    [InlineData("1||I,S,*,*,*,*,*,*,*|")]
    [InlineData("1|||yes")]
    [InlineData("garbage")]
    public void UnreadableIsUnknownNotAnError(string value)
    {
        CharacterRuleWire? wire = CharacterRuleCodec.Decode(value);
        Assert.NotNull(wire);
        Assert.False(wire!.Known);
        Assert.Null(CharacterRuleCodec.ToRule(wire, Standard));
    }

    [Fact]
    public void TooLongIsUnknown() =>
        Assert.False(CharacterRuleCodec.Decode("1|" + string.Join(".", Enumerable.Repeat("A", 300)) + "||")!.Known);

    [Fact]
    public void SeatsPastFourAreDropped()
    {
        // Only the first four count: here they are all free, so there is no rule at all.
        Assert.Null(CharacterRuleCodec.Decode("1||*,*,*,*,IRONCLAD,SILENT|"));
        Assert.Equal(new string?[] { I, null, null, null }, CharacterRuleCodec.Decode("1||IRONCLAD,*,*,*,SILENT|")!.Seats);
    }

    [Fact]
    public void ExtraFieldsAfterTheFourthAreIgnored() =>
        Assert.True(CharacterRuleCodec.Decode("1|IRONCLAD||u|later")!.Known);

    [Fact]
    public void ReaderWithoutTheCharacterDropsIt()
    {
        CharacterRule? rule = CharacterRuleCodec.ToRule(CharacterRuleCodec.Decode("1|WATCHER||"), Standard);
        Assert.True(rule!.IsFree);
    }

    [Fact]
    public void SeveralAllowedBecomesBannedRest()
    {
        CharacterRule? rule = CharacterRuleCodec.ToRule(CharacterRuleCodec.Decode("1|IRONCLAD.SILENT||"), Standard);
        Assert.Equal(Banned(R, N, D), rule);
    }

    // ───────────────────────────── reopen note ─────────────────────────────

    [Fact]
    public void ReopenCarriesTheRule()
    {
        var r = new RoomReopen(RoomGameMode.Standard, RoomVisibility.Lounge, "", "K7Q2MX", Seats(I, S) with { Unique = true });
        Assert.Equal(r, RoomReopens.Parse(RoomReopens.Serialize(r)));
    }

    [Fact]
    public void OldReopenNoteHasNoRule() =>
        Assert.Null(RoomReopens.Parse("{\"Mode\":\"Standard\",\"Visibility\":\"Lounge\",\"Title\":\"\"}")!.Rule);

    [Fact]
    public void OddRuleInNoteReopensWithoutRule()
    {
        RoomReopen? r = RoomReopens.Parse("{\"Mode\":\"Standard\",\"Visibility\":\"Lounge\",\"Title\":\"\",\"Rule\":{\"Kind\":\"Seats\",\"Seats\":[\"A\",\"B\",\"C\",\"D\",\"E\"]}}");
        Assert.NotNull(r);
        Assert.Null(r!.Rule);
    }
}
