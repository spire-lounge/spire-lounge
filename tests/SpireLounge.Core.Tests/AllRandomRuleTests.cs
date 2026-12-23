using System;
using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>
/// #131: "one character only" on random = everyone random, each their own. Players sit on random in the lobby; the host
/// draws each one's real character at the start, from every character (locked ones too).
/// </summary>
public class AllRandomRuleTests
{
    private const string I = "IRONCLAD", S = "SILENT", R = "REGENT", N = "NECROBINDER", D = "DEFECT", Rnd = "RANDOM_CHARACTER";
    private static readonly string[] AllIds = { I, S, R, N, D };

    private static readonly CharacterCatalog Standard = new(AllIds, Rnd, RandomSelectable: true);
    private static readonly CharacterCatalog Custom = Standard with { RandomSelectable = false };

    private static readonly CharacterRule AllRandom = new() { Kind = CharacterRuleKind.Single, Character = Rnd };
    private static readonly CharacterRule AllRandomUnique = AllRandom with { Unique = true };

    private static RulePlayer P(ulong id, int seat, string character, params string[] unlocked) =>
        new(id, seat, character, unlocked.Length > 0 ? unlocked : null);

    private static Dictionary<ulong, string> Changes(RulePlan plan) => plan.Changes.ToDictionary(c => c.Id, c => c.Character);

    // ───────────────────────────── the rule ─────────────────────────────

    [Fact]
    public void NormalizeKeepsRandomAndUniqueInStandard()
    {
        Assert.Equal(AllRandom, CharacterRules.Normalize(AllRandom, Standard));
        Assert.Equal(AllRandomUnique, CharacterRules.Normalize(AllRandomUnique, Standard));
        Assert.True(CharacterRules.IsEveryoneRandom(AllRandomUnique, Standard));
    }

    [Fact]
    public void CustomRunCantPickRandom()
    {
        Assert.True(CharacterRules.Normalize(AllRandom, Custom).IsFree);
        CharacterRule r = CharacterRules.Normalize(AllRandomUnique, Custom); // only "no duplicates" is left
        Assert.Equal(CharacterRuleKind.Free, r.Kind);
        Assert.True(r.Unique);
    }

    [Fact]
    public void RealSingleStillDropsUnique() =>
        Assert.False(CharacterRules.Normalize(new CharacterRule { Kind = CharacterRuleKind.Single, Character = I, Unique = true }, Standard).Unique);

    [Fact]
    public void EverySeatTakesOnlyRandom()
    {
        for (int seat = 0; seat < 4; seat++)
        {
            Assert.Equal(Rnd, CharacterRules.ForcedFor(AllRandom, seat, Standard));
            Assert.Null(CharacterRules.FixedFor(AllRandom, seat)); // not a fixed seat: seat moves stay off (#122)
            Assert.True(CharacterRules.RandomAllowed(AllRandom, seat, Standard));
            Assert.True(CharacterRules.Allows(AllRandom, seat, Rnd, new[] { Rnd, Rnd }, Standard));
            foreach (string c in AllIds) Assert.False(CharacterRules.Allows(AllRandom, seat, c, Array.Empty<string>(), Standard));
        }
        Assert.Equal(AllIds, CharacterRules.AllowedFor(AllRandom, 2, Standard)); // what the draw takes from
    }

    [Fact]
    public void LobbyPutsEveryoneOnRandom()
    {
        RulePlan plan = CharacterRules.Resolve(AllRandomUnique, new[] { P(1, 0, I), P(2, 1, Rnd), P(3, 2, S, S) }, Standard);
        Assert.Equal(new Dictionary<ulong, string> { [1] = Rnd, [3] = Rnd }, Changes(plan));
        Assert.All(plan.Changes, c => Assert.False(c.Locked));
        Assert.False(plan.UniqueBroken);
    }

    // ───────────────────────────── the start ─────────────────────────────

    [Fact]
    public void StartDrawsARealCharacterForEveryone()
    {
        RulePlayer[] players = { P(1, 0, Rnd), P(2, 1, Rnd), P(3, 2, I) };
        RulePlan plan = CharacterRules.ResolveForStart(AllRandom, players, Standard, n => n - 1);
        Dictionary<ulong, string> c = Changes(plan);
        Assert.Equal(new[] { 1UL, 2UL, 3UL }, c.Keys.OrderBy(k => k));
        Assert.All(c.Values, v => Assert.Contains(v, AllIds));
        Assert.Equal(new[] { D, D, D }, c.Values); // without "no duplicates" a draw may repeat
    }

    [Fact]
    public void NoDuplicatesDrawsDifferentCharacters()
    {
        RulePlayer[] players = { P(1, 0, Rnd), P(2, 1, Rnd), P(3, 2, Rnd), P(4, 3, Rnd) };
        RulePlan plan = CharacterRules.ResolveForStart(AllRandomUnique, players, Standard, _ => 0);
        Assert.Equal(new[] { I, S, R, N }, players.Select(p => Changes(plan)[p.Id]));
        Assert.False(plan.UniqueBroken);
    }

    [Fact]
    public void DrawTakesLockedCharactersToo()
    {
        // The player unlocked only the Ironclad; the draw still lands on the Defect, on purpose.
        RulePlan plan = CharacterRules.ResolveForStart(AllRandom, new[] { P(1, 1, Rnd, I) }, Standard, n => n - 1);
        RuleChange change = Assert.Single(plan.Changes);
        Assert.Equal(D, change.Character);
        Assert.True(change.Locked);
    }

    [Fact]
    public void EveryCharacterCanBeDrawn()
    {
        var seen = new HashSet<string>();
        for (int k = 0; k < AllIds.Length; k++)
        {
            int pick = k;
            RulePlan plan = CharacterRules.ResolveForStart(AllRandom, new[] { P(1, 0, Rnd, I, S) }, Standard, _ => pick);
            seen.Add(Assert.Single(plan.Changes).Character);
        }
        Assert.Equal(AllIds.OrderBy(x => x), seen.OrderBy(x => x));
    }

    [Fact]
    public void OtherRulesStillPreferUnlockedOnTheirDraw()
    {
        // A seat fixed to random with "no duplicates" (#30) keeps drawing from what the player unlocked.
        var seats = new CharacterRule { Kind = CharacterRuleKind.Seats, Seats = new string?[] { Rnd, null, null, null }, Unique = true };
        RulePlan plan = CharacterRules.ResolveForStart(seats, new[] { P(1, 0, Rnd, S) }, Standard, n => n - 1);
        Assert.Equal(S, Assert.Single(plan.Changes).Character);
    }

    // ───────────────────────────── sl.rule ─────────────────────────────

    [Fact]
    public void EncodesAsStar()
    {
        Assert.Equal("1|*||", CharacterRuleCodec.Encode(AllRandom, Standard));
        Assert.Equal("1|*||u", CharacterRuleCodec.Encode(AllRandomUnique, Standard));
        Assert.Equal("1|||u", CharacterRuleCodec.Encode(AllRandomUnique, Custom));
    }

    [Theory]
    [InlineData("1|*||", false)]
    [InlineData("1|*||u", true)]
    public void RoundTrips(string value, bool unique)
    {
        CharacterRuleWire wire = CharacterRuleCodec.Decode(value)!;
        Assert.True(wire.Known);
        Assert.True(wire.AllRandom);
        Assert.Null(wire.Allowed);
        Assert.Equal(unique, wire.Unique);
        Assert.Equal(unique ? AllRandomUnique : AllRandom, CharacterRuleCodec.ToRule(wire, Standard));
    }

    [Theory]
    [InlineData("1|*|IRONCLAD,*,*,*|")] // no writer puts both
    [InlineData("1|*.IRONCLAD||")]
    [InlineData("1|**||")]
    public void OddStarsAreUnknown(string value) => Assert.False(CharacterRuleCodec.Decode(value)!.Known);

    [Fact]
    public void ReaderWhereRandomCantBePickedSeesNoCharacterRule() =>
        Assert.True(CharacterRuleCodec.ToRule(CharacterRuleCodec.Decode("1|*||"), Custom)!.IsFree);

    [Fact]
    public void OlderReadersSeeAnUnknownRule()
    {
        // A Lounge before #131 reads the allowed list as character ids only; "*" is not one, so the whole value is
        // Unknown there ("Host's rule", locks nothing). Same check as this build's for an id: the separators and "*"
        // never appear in one.
        Assert.False(CharacterRuleCodec.Decode("1|*.SILENT||")!.Known);
        Assert.False(CharacterRuleCodec.Decode("1|SILENT.*||")!.Known);
    }

    [Fact]
    public void ReopenCarriesEveryoneRandom()
    {
        var r = new RoomReopen(RoomGameMode.Standard, RoomVisibility.Lounge, "", "K7Q2MX", AllRandomUnique);
        Assert.Equal(r, RoomReopens.Parse(RoomReopens.Serialize(r)));
    }

    // ───────────────────────────── before joining ─────────────────────────────

    private static RoomInfo Room(string rule, RoomGameMode mode = RoomGameMode.Standard, int members = 2, params string[] characters)
    {
        HostSnapshot s = LobbyCodecTests.Snapshot() with
        {
            DbHash = 0x5d828510,
            Mode = mode,
            Stage = RoomStage.Lobby,
            Members = members,
            Characters = characters.Length > 0 ? characters : Enumerable.Repeat(Rnd, members).ToArray(),
        };
        Dictionary<string, string> data = LobbyCodec.Encode(s);
        data[LobbyKeys.CharacterRule] = rule;
        return LobbyCodec.Decode(42, data)!;
    }

    [Theory]
    [InlineData("1|*||")]
    [InlineData("1|*||u")]
    public void UnlocksKeepNoOneOut(string rule)
    {
        // A new account (only the Ironclad, the random button locked) may join: nobody knows who gets what.
        RuleJoinCheck c = CharacterRuleJoin.Check(Room(rule, members: 3), new CharacterUnlocks(AllIds, Rnd, new[] { I }));
        Assert.True(c.HasRule);
        Assert.False(c.Unknown);
        Assert.False(c.Blocks);
        Assert.True(CharacterRules.IsEveryoneRandom(c.Rule!, Standard));
    }

    [Fact]
    public void ASeatFixedToRandomStillNeedsEveryCharacter() =>
        Assert.Equal(RuleBlock.SeatRandom,
            CharacterRuleJoin.Check(Room("1||*,RANDOM_CHARACTER,*,*|", members: 1), new CharacterUnlocks(AllIds, Rnd, new[] { I })).Block);

    [Fact]
    public void BlitzTakesIt()
    {
        RuleJoinCheck c = CharacterRuleJoin.Check(Room("1|*||", RoomGameMode.Blitz), new CharacterUnlocks(AllIds, Rnd, new[] { I }));
        Assert.True(c.HasRule);
        Assert.False(c.Blocks);
    }

    // ───────────────────────────── Quick Join · filter ─────────────────────────────

    private static RoomInfo Wire(string rule) => new()
    {
        LobbyId = 1,
        Protocol = LobbyKeys.ProtocolVersion,
        Mode = RoomGameMode.Standard,
        CharacterRule = CharacterRuleCodec.Decode(rule),
        Stage = RoomStage.Lobby,
        Members = 1,
        MaxMembers = 4,
        HostSteamId = 1001,
    };

    [Fact]
    public void AllRandomConditionFindsOnlyEveryoneRandomRooms()
    {
        var c = new MatchConditions { CharacterRule = CharacterCondition.AllRandom };
        Assert.True(RoomMatch.Matches(Wire("1|*||"), c));
        Assert.True(RoomMatch.Matches(Wire("1|*||u"), c));
        Assert.False(RoomMatch.Matches(Wire("1|IRONCLAD||"), c));
        Assert.False(RoomMatch.Matches(Wire("1||RANDOM_CHARACTER,*,*,*|"), c));
        Assert.False(RoomMatch.Matches(Wire("1|||u"), c));
        Assert.False(RoomMatch.Matches(new RoomInfo { LobbyId = 2, Protocol = LobbyKeys.ProtocolVersion, Stage = RoomStage.Lobby }, c));
    }

    [Fact]
    public void OneCharacterConditionLeavesEveryoneRandomOut()
    {
        Assert.False(RoomMatch.Matches(Wire("1|*||"), new MatchConditions { CharacterRule = CharacterCondition.OnlyCharacter }));
        Assert.Null(RoomMatch.SingleCharacter(CharacterRuleCodec.Decode("1|*||")));
    }

    [Fact]
    public void HostingWithTheConditionStartsEveryoneRandom() =>
        Assert.Equal(AllRandom, RoomMatch.HostRule(new MatchConditions { CharacterRule = CharacterCondition.AllRandom }, Rnd));

    [Fact]
    public void ConditionSurvivesNormalizing()
    {
        MatchConditions c = RoomMatch.Normalize(new MatchConditions { CharacterRule = CharacterCondition.AllRandom, Characters = new[] { I } }, 10);
        Assert.Equal(CharacterCondition.AllRandom, c.CharacterRule);
        Assert.Empty(c.Characters);
    }
}
