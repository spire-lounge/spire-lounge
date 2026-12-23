using System;
using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#122: moving seats under a fixed-seat rule — the table, its wire, the host's broker and a player's side.</summary>
public class SeatTests
{
    private const ulong H = 76561190000000001, A = 76561190000000002, B = 76561190000000003, C = 76561190000000004;
    private static readonly DateTime T0 = new(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);

    private static SeatMember M(ulong id, string? want = null, string? answer = null, bool aware = true, bool ready = false, int slotted = -1) =>
        new(id, aware, ready, want, answer, slotted);

    /// <summary>Host in seat 1, A in 2, B in 3 (joining order), four seats.</summary>
    private static SeatBroker Broker() => new(SeatTable.FromSlots(new[] { (H, 0), (A, 1), (B, 2) }, 4));

    private static List<SeatMember> Everyone(params SeatMember[] changed)
    {
        var list = new List<SeatMember> { M(H), M(A), M(B) };
        foreach (SeatMember m in changed)
        {
            int i = list.FindIndex(x => x.Id == m.Id);
            if (i >= 0) list[i] = m;
            else list.Add(m);
        }
        return list;
    }

    // ───────────────────────────── the table ─────────────────────────────

    [Fact]
    public void FromSlots_IsTheGameSeats()
    {
        SeatTable t = SeatTable.FromSlots(new[] { (B, 2), (H, 0), (A, 1) }, 4);
        Assert.Equal(new ulong[] { H, A, B, 0 }, Enumerable.Range(0, 4).Select(t.At));
        Assert.Equal(3, t.NextEmpty);
    }

    [Fact]
    public void FromSlots_KeepsGaps_AndPlacesClashes()
    {
        SeatTable t = SeatTable.FromSlots(new[] { (H, 0), (A, 2), (B, 2) }, 4);
        Assert.Equal(0, t.SeatOf(H));
        Assert.Equal(2, t.SeatOf(A));
        Assert.Equal(1, t.SeatOf(B)); // slot taken: lowest empty
    }

    [Fact]
    public void Sync_JoinTakesLowestEmpty_LeaveEmptiesOnlyTheirSeat()
    {
        SeatTable t = SeatTable.FromSlots(new[] { (H, 0), (A, 1), (B, 2) }, 4);
        Assert.True(t.Sync(new[] { H, B }));
        Assert.Equal(new ulong[] { H, 0, B, 0 }, Enumerable.Range(0, 4).Select(t.At));
        Assert.True(t.Sync(new[] { H, B, C }));
        Assert.Equal(1, t.SeatOf(C));
        Assert.False(t.Sync(new[] { H, B, C }));
    }

    [Fact]
    public void Sync_WithoutMoves_MatchesTheGame()
    {
        // The game gives a joiner the lowest free slotId; the table does the same for seats.
        SeatTable t = SeatTable.FromSlots(new[] { (H, 0) }, 4);
        t.Sync(new[] { H, A });
        t.Sync(new[] { H, A, B });
        t.Sync(new[] { H, B });
        t.Sync(new[] { H, B, C });
        Assert.Equal(new ulong[] { H, C, B, 0 }, Enumerable.Range(0, 4).Select(t.At));
    }

    [Fact]
    public void Move_ToTakenSeatSwaps()
    {
        SeatTable t = SeatTable.FromSlots(new[] { (H, 0), (A, 1) }, 4);
        Assert.True(t.Move(A, 3));
        Assert.Equal(3, t.SeatOf(A));
        Assert.True(t.Move(A, 0));
        Assert.Equal(0, t.SeatOf(A));
        Assert.Equal(3, t.SeatOf(H));
        Assert.False(t.Move(A, 0));
        Assert.False(t.Move(A, 4));
        Assert.False(t.Move(C, 1));
    }

    [Fact]
    public void Wire_RoundTrips()
    {
        SeatTable t = SeatTable.FromSlots(new[] { (H, 0), (B, 2) }, 4);
        string text = t.Encode();
        Assert.Equal($"{H},,{B},", text);
        SeatTable back = SeatTable.Decode(text)!;
        Assert.Equal(4, back.Capacity);
        Assert.Equal(2, back.SeatOf(B));
        Assert.Null(back.SeatOf(A));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc,1")]
    [InlineData("0,76561190000000001")]
    [InlineData("76561190000000001,76561190000000001")]
    [InlineData("-5")]
    [InlineData("1,2,3,4,5,6,7,8,9")]
    [InlineData("99999999999999999999999")]
    public void Decode_DropsWhatItCantTrust(string? text) => Assert.Null(SeatTable.Decode(text));

    [Fact]
    public void Decode_TooLong_IsDropped() => Assert.Null(SeatTable.Decode(new string('1', SeatTable.MaxEncodedChars + 1)));

    [Theory]
    [InlineData("2.5", 2, 5)]
    [InlineData("0.1", 0, 1)]
    [InlineData("7.999999999", 7, 999999999)]
    public void ParseWant_Reads(string text, int seat, int n) => Assert.Equal((seat, n), SeatWire.ParseWant(text));

    [Theory]
    [InlineData("")]
    [InlineData("8.1")]
    [InlineData("-1.1")]
    [InlineData("2.0")]
    [InlineData("2")]
    [InlineData("2.1.1")]
    [InlineData("12.1")]
    [InlineData("2.1000000000")]
    [InlineData("2.+5")]
    [InlineData("2. 5")]
    public void ParseWant_DropsJunk(string text) => Assert.Null(SeatWire.ParseWant(text));

    [Fact]
    public void Answer_RoundTrips_AndDropsJunk()
    {
        var a = new SeatAnswer(A, 3, true);
        Assert.Equal(a, SeatWire.ParseAnswer(SeatWire.Answer(a)));
        Assert.Null(SeatWire.ParseAnswer($"{A}.3.2"));
        Assert.Null(SeatWire.ParseAnswer($"{A}.0.1"));
        Assert.Null(SeatWire.ParseAnswer("x.3.1"));
        Assert.Null(SeatWire.ParseAnswer($"0.3.1"));
    }

    [Fact]
    public void Offers_RoundTrip_AndDropJunk()
    {
        var offers = new[] { new SeatOffer(A, B, 2), new SeatOffer(C, H, 7) };
        Assert.Equal(offers, SeatWire.ParseOffers(SeatWire.Offers(offers)));
        Assert.Null(SeatWire.Offers(Array.Empty<SeatOffer>()));
        // Self, a second offer to the same player or from the same player, junk.
        IReadOnlyList<SeatOffer> read = SeatWire.ParseOffers($"{A}:{A}:1,{A}:{B}:2,{C}:{B}:3,{A}:{H}:4,x:1:1,{C}:{H}:0,{C}:{H}:5");
        Assert.Equal(new[] { new SeatOffer(A, B, 2), new SeatOffer(C, H, 5) }, read);
    }

    // ───────────────────────────── the host's broker ─────────────────────────────

    [Fact]
    public void EmptySeat_MovesAtOnce()
    {
        SeatBroker b = Broker();
        Assert.True(b.Step(Everyone(M(A, want: "3.1")), T0));
        Assert.Equal(3, b.Table.SeatOf(A));
        Assert.Equal(0UL, b.Table.At(1));
        Assert.Empty(b.Offers);
    }

    [Fact]
    public void SameNumber_IsHandledOnce()
    {
        SeatBroker b = Broker();
        b.Step(Everyone(M(A, want: "3.1")), T0);
        b.HostMove(A, 1, Everyone(), T0); // the host moves them back
        Assert.False(b.Step(Everyone(M(A, want: "3.1")), T0.AddSeconds(5)));
        Assert.Equal(1, b.Table.SeatOf(A));
    }

    [Fact]
    public void TakenSeat_BecomesAnOffer_YesSwaps()
    {
        SeatBroker b = Broker();
        b.Step(Everyone(M(A, want: "2.1")), T0);
        Assert.Equal(new[] { new SeatOffer(A, B, 1) }, b.Offers);
        Assert.Equal(1, b.Table.SeatOf(A)); // not yet

        Assert.True(b.Step(Everyone(M(A, want: "2.1"), M(B, answer: $"{A}.1.1")), T0.AddSeconds(3)));
        Assert.Equal(2, b.Table.SeatOf(A));
        Assert.Equal(1, b.Table.SeatOf(B));
        Assert.Empty(b.Offers);
    }

    [Fact]
    public void No_DropsTheOffer()
    {
        SeatBroker b = Broker();
        b.Step(Everyone(M(A, want: "2.1")), T0);
        b.Step(Everyone(M(A, want: "2.1"), M(B, answer: $"{A}.1.0")), T0.AddSeconds(3));
        Assert.Empty(b.Offers);
        Assert.Equal(1, b.Table.SeatOf(A));
        Assert.Equal(2, b.Table.SeatOf(B));
    }

    [Fact]
    public void AnswerForAnotherOffer_DoesNothing()
    {
        SeatBroker b = Broker();
        b.Step(Everyone(M(A, want: "2.4")), T0);
        b.Step(Everyone(M(A, want: "2.4"), M(B, answer: $"{A}.3.1")), T0.AddSeconds(1)); // an old number
        b.Step(Everyone(M(A, want: "2.4"), M(H, answer: $"{A}.4.1")), T0.AddSeconds(2)); // not the one asked
        Assert.Single(b.Offers);
        Assert.Equal(1, b.Table.SeatOf(A));
    }

    [Fact]
    public void Silence_DropsTheOfferAfter20Seconds()
    {
        SeatBroker b = Broker();
        b.Step(Everyone(M(A, want: "2.1")), T0);
        Assert.False(b.Step(Everyone(M(A, want: "2.1")), T0.AddSeconds(19)));
        Assert.True(b.Step(Everyone(M(A, want: "2.1")), T0.AddSeconds(SeatBroker.OfferSeconds)));
        Assert.Empty(b.Offers);
        // A late yes changes nothing.
        b.Step(Everyone(M(A, want: "2.1"), M(B, answer: $"{A}.1.1")), T0.AddSeconds(21));
        Assert.Equal(1, b.Table.SeatOf(A));
    }

    [Fact]
    public void EmptyRequest_TakesTheOfferBack()
    {
        SeatBroker b = Broker();
        b.Step(Everyone(M(A, want: "2.1")), T0);
        Assert.True(b.Step(Everyone(M(A, want: "")), T0.AddSeconds(1)));
        Assert.Empty(b.Offers);
    }

    [Fact]
    public void NewRequest_ReplacesTheOld()
    {
        SeatBroker b = Broker();
        b.Step(Everyone(M(A, want: "2.1")), T0);
        b.Step(Everyone(M(A, want: "0.2")), T0.AddSeconds(3));
        Assert.Equal(new[] { new SeatOffer(A, H, 2) }, b.Offers);
    }

    [Fact]
    public void Flood_OnlyOnePerGap_LastOneWins()
    {
        SeatBroker b = Broker();
        b.Step(Everyone(M(A, want: "3.1")), T0);
        Assert.Equal(3, b.Table.SeatOf(A));
        // Within the gap: held back, not lost.
        b.Step(Everyone(M(A, want: "1.2")), T0.AddSeconds(0.5));
        b.Step(Everyone(M(A, want: "3.3")), T0.AddSeconds(1));
        b.Step(Everyone(M(A, want: "1.4")), T0.AddSeconds(1.5));
        Assert.Equal(3, b.Table.SeatOf(A));
        b.Step(Everyone(M(A, want: "1.4")), T0.AddSeconds(2));
        Assert.Equal(1, b.Table.SeatOf(A));
    }

    [Fact]
    public void LowerNumber_IsDropped_AndLoggedOnce()
    {
        SeatBroker b = Broker();
        b.Step(Everyone(M(A, want: "3.5")), T0);
        b.TakeLog();
        b.Step(Everyone(M(A, want: "1.2")), T0.AddSeconds(3));
        b.Step(Everyone(M(A, want: "1.1")), T0.AddSeconds(6));
        Assert.Equal(3, b.Table.SeatOf(A));
        Assert.Single(b.TakeLog(), l => l.Contains("lower"));
    }

    [Fact]
    public void Junk_IsDropped_AndLoggedOncePerPlayer()
    {
        SeatBroker b = Broker();
        b.Step(Everyone(M(A, want: "9.1"), M(B, answer: "nonsense")), T0);
        b.Step(Everyone(M(A, want: "x"), M(B, answer: "nonsense2")), T0.AddSeconds(3));
        IReadOnlyList<string> log = b.TakeLog();
        Assert.Single(log, l => l.Contains("request from") && l.Contains("unreadable"));
        Assert.Single(log, l => l.Contains("answer from") && l.Contains("unreadable"));
        Assert.Equal(1, b.Table.SeatOf(A));
    }

    [Fact]
    public void SeatOutOfRange_IsDropped()
    {
        SeatBroker b = Broker(); // four seats
        b.Step(Everyone(M(A, want: "5.1")), T0);
        Assert.Equal(1, b.Table.SeatOf(A));
        Assert.Contains(b.TakeLog(), l => l.Contains("of 4"));
    }

    [Fact]
    public void SomeoneNotInTheLobby_CantAsk()
    {
        SeatBroker b = Broker();
        // C writes member data but is not a lobby player: Step only takes the lobby's players, so C gets a seat by
        // joining first. Asking for a seat C doesn't have yet never happens: their request is read after they're seated.
        b.Step(Everyone(M(C, want: "3.1")), T0);
        Assert.Equal(3, b.Table.SeatOf(C)); // seated on join (lowest empty), the request then asks for their own seat
        Assert.Empty(b.Offers);
    }

    [Fact]
    public void ReadyPlayers_StayPut()
    {
        SeatBroker b = Broker();
        b.Step(Everyone(M(A, want: "3.1", ready: true)), T0);
        Assert.Equal(1, b.Table.SeatOf(A));
        b.Step(Everyone(M(A, want: "2.2"), M(B, ready: true)), T0.AddSeconds(3));
        Assert.Empty(b.Offers);
        Assert.False(b.HostMove(B, 0, Everyone(M(B, ready: true)), T0));
        Assert.False(b.HostMove(H, 2, Everyone(M(B, ready: true)), T0));
    }

    [Fact]
    public void Ready_DropsAnOpenOffer()
    {
        SeatBroker b = Broker();
        b.Step(Everyone(M(A, want: "2.1")), T0);
        Assert.True(b.Step(Everyone(M(A, want: "2.1"), M(B, ready: true)), T0.AddSeconds(1)));
        Assert.Empty(b.Offers);
    }

    [Fact]
    public void PlayerWithoutLounge_CantBeAsked_ButHostMovesThem()
    {
        SeatBroker b = Broker();
        b.Step(Everyone(M(B, aware: false), M(A, want: "2.1")), T0);
        Assert.Empty(b.Offers);
        Assert.True(b.HostMove(B, 3, Everyone(M(B, aware: false)), T0));
        Assert.Equal(3, b.Table.SeatOf(B));
        Assert.True(b.HostMove(B, 0, Everyone(M(B, aware: false)), T0));
        Assert.Equal(0, b.Table.SeatOf(B));
        Assert.Equal(3, b.Table.SeatOf(H)); // the host gave up their seat: swapped without asking
    }

    [Fact]
    public void OneOfferPerAskedPlayer()
    {
        SeatBroker b = new(SeatTable.FromSlots(new[] { (H, 0), (A, 1), (B, 2), (C, 3) }, 4));
        b.Step(new[] { M(H), M(A, want: "2.1"), M(B), M(C, want: "2.1") }, T0);
        Assert.Equal(new[] { new SeatOffer(A, B, 1) }, b.Offers);
    }

    [Fact]
    public void HostCanBeAsked_AndAnswersInPlace()
    {
        SeatBroker b = Broker();
        b.Step(Everyone(M(A, want: "0.1")), T0);
        Assert.Equal(new[] { new SeatOffer(A, H, 1) }, b.Offers);
        Assert.True(b.Answer(H, new SeatAnswer(A, 1, true), Everyone()));
        Assert.Equal(0, b.Table.SeatOf(A));
        Assert.Equal(1, b.Table.SeatOf(H));
    }

    [Fact]
    public void HostAsks_FromItsBar_LikeAPlayer()
    {
        SeatBroker b = Broker();
        b.Ask(H, 3, 1, Everyone(), T0); // empty: at once
        Assert.Equal(3, b.Table.SeatOf(H));
        b.Ask(H, 1, 2, Everyone(), T0.AddSeconds(1)); // A's seat: an offer, not a forced move
        Assert.Equal(new[] { new SeatOffer(H, A, 2) }, b.Offers);
        Assert.Equal(3, b.Table.SeatOf(H));
        // The host writes no member data: Step must not read its empty request as "taken back".
        b.Step(Everyone(), T0.AddSeconds(2));
        Assert.Single(b.Offers);
        b.Step(Everyone(M(A, answer: $"{H}.2.1")), T0.AddSeconds(3));
        Assert.Equal(1, b.Table.SeatOf(H));
        Assert.Equal(3, b.Table.SeatOf(A));
    }

    [Fact]
    public void HostTakesBack()
    {
        SeatBroker b = Broker();
        b.Ask(H, 1, 1, Everyone(), T0);
        Assert.True(b.TakeBack(H));
        Assert.Empty(b.Offers);
        Assert.False(b.TakeBack(H));
    }

    [Fact]
    public void PlayerWhoNeverAsked_HasNothingToTakeBack()
    {
        SeatBroker b = Broker();
        b.Ask(H, 1, 1, Everyone(), T0);
        b.Step(Everyone(M(A, want: "")), T0.AddSeconds(1)); // A's empty value is no take-back of the host's offer
        Assert.Single(b.Offers);
    }

    [Fact]
    public void Leaving_DropsOffers_AndRejoiningStartsOver()
    {
        SeatBroker b = Broker();
        b.Step(Everyone(M(A, want: "2.7")), T0);
        Assert.Single(b.Offers);
        // A leaves: their seat empties, their offer goes.
        b.Step(new[] { M(H), M(B) }, T0.AddSeconds(1));
        Assert.Empty(b.Offers);
        Assert.Null(b.Table.SeatOf(A));
        // A comes back (Steam dropped their member data; their Lounge numbers from 1 again): lowest empty seat, and
        // their new request counts.
        b.Step(new[] { M(H), M(B), M(A) }, T0.AddSeconds(2));
        Assert.Equal(1, b.Table.SeatOf(A));
        b.Step(new[] { M(H), M(B), M(A, want: "3.1") }, T0.AddSeconds(3));
        Assert.Equal(3, b.Table.SeatOf(A));
    }

    [Fact]
    public void SeatChangedUnderTheOffer_DropsIt()
    {
        SeatBroker b = Broker();
        b.Step(Everyone(M(A, want: "2.1")), T0);
        b.HostMove(B, 3, Everyone(), T0);
        Assert.Empty(b.Offers);
        b.Step(Everyone(M(A, want: "2.1"), M(B, answer: $"{A}.1.1")), T0.AddSeconds(1));
        Assert.Equal(1, b.Table.SeatOf(A));
    }

    [Fact]
    public void Locked_NothingMoves()
    {
        SeatBroker b = Broker();
        b.Step(Everyone(M(A, want: "2.1")), T0);
        b.Locked = true;
        Assert.True(b.Step(Everyone(M(A, want: "2.1")), T0.AddSeconds(1))); // the offer goes
        Assert.Empty(b.Offers);
        b.Step(Everyone(M(A, want: "3.2")), T0.AddSeconds(3));
        Assert.Equal(1, b.Table.SeatOf(A));
        Assert.False(b.HostMove(A, 3, Everyone(), T0));
    }

    // ───────────────────────────── the rule follows the seat ─────────────────────────────

    private const string I = "IRONCLAD", S = "SILENT", D = "DEFECT", Rnd = "RANDOM_CHARACTER";
    private static readonly CharacterCatalog Catalog = new(new[] { I, S, "REGENT", "NECROBINDER", D }, Rnd, true);

    [Fact]
    public void Swap_EachTakesTheOtherSeatsCharacter()
    {
        var rule = new CharacterRule { Kind = CharacterRuleKind.Seats, Seats = new string?[] { I, S, D, null } };
        SeatBroker b = Broker();
        b.Step(Everyone(M(A, want: "2.1")), T0);
        b.Step(Everyone(M(A, want: "2.1"), M(B, answer: $"{A}.1.1")), T0.AddSeconds(1));
        // Before the swap A played seat 2's SILENT and B seat 3's DEFECT.
        var players = new[] { (H, I), (A, S), (B, D) }.Select(p => new RulePlayer(p.Item1, b.Table.SeatOf(p.Item1)!.Value, p.Item2)).ToList();
        RulePlan plan = CharacterRules.Resolve(rule, players, Catalog);
        Assert.Equal(2, plan.Changes.Count);
        Assert.Contains(plan.Changes, c => c.Id == A && c.Character == D);
        Assert.Contains(plan.Changes, c => c.Id == B && c.Character == S);
    }

    [Fact]
    public void MoveToFreeSeat_KeepsThePick_UnlessUnique()
    {
        var rule = new CharacterRule { Kind = CharacterRuleKind.Seats, Seats = new string?[] { I, S, null, null }, Unique = true };
        SeatBroker b = Broker();
        b.Step(Everyone(M(A, want: "3.1")), T0); // A leaves fixed SILENT seat 2 for free seat 4
        var players = new List<RulePlayer> { new(H, b.Table.SeatOf(H)!.Value, I), new(A, b.Table.SeatOf(A)!.Value, S), new(B, b.Table.SeatOf(B)!.Value, D) };
        Assert.Empty(CharacterRules.Resolve(rule, players, Catalog).Changes);
        // Someone joins seat 2 (fixed SILENT): A, in a free seat, gives SILENT up — the fixed seat wins.
        b.Step(Everyone(M(C)), T0.AddSeconds(1));
        Assert.Equal(1, b.Table.SeatOf(C));
        players.Add(new RulePlayer(C, 1, I));
        RulePlan plan = CharacterRules.Resolve(rule, players, Catalog, lastChanged: C);
        Assert.Contains(plan.Changes, c => c.Id == C && c.Character == S);
        Assert.Contains(plan.Changes, c => c.Id == A && c.Character != S);
    }

    // ───────────────────────────── a player's side ─────────────────────────────

    [Fact]
    public void Cells_ShowWhatCanBePressed()
    {
        var rule = new CharacterRule { Kind = CharacterRuleKind.Seats, Seats = new string?[] { I, S, null, D } };
        SeatTable t = SeatTable.FromSlots(new[] { (H, 0), (A, 1), (B, 2) }, 4);
        IReadOnlyList<SeatCell> cells = SeatView.Cells(t, rule, A, id => id != B, _ => false, asking: null, locked: false);
        Assert.Equal(new[] { SeatCellState.Taken, SeatCellState.Mine, SeatCellState.Held, SeatCellState.Empty }, cells.Select(c => c.State));
        Assert.Equal(new[] { I, S, null, D }, cells.Select(c => c.Fixed));
        Assert.Equal(new[] { true, false, false, true }, cells.Select(c => c.Pressable));

        cells = SeatView.Cells(t, rule, A, _ => true, id => id == H, asking: 2, locked: false);
        Assert.Equal(new[] { SeatCellState.Held, SeatCellState.Mine, SeatCellState.Asked, SeatCellState.Empty }, cells.Select(c => c.State));

        cells = SeatView.Cells(t, rule, A, _ => true, _ => false, asking: null, locked: true);
        Assert.DoesNotContain(cells, c => c.Pressable);
    }

    [Fact]
    public void SeatFor_FallsBackToTheSlot()
    {
        Assert.Equal(2, SeatView.SeatFor(null, A, 2));
        SeatTable t = SeatTable.FromSlots(new[] { (H, 0), (A, 3) }, 4);
        Assert.Equal(3, SeatView.SeatFor(t, A, 1));
        Assert.Equal(1, SeatView.SeatFor(t, B, 1));
    }

    [Fact]
    public void Ask_MovedWhenTheTableHasThem()
    {
        var ask = new SeatAsk();
        Assert.Equal("3.1", ask.Ask(3, 1, T0));
        Assert.Null(ask.Ask(2, 1, T0.AddSeconds(1))); // sooner than the host's gap: nothing sent
        Assert.Equal("2.2", ask.Ask(2, 1, T0.AddSeconds(SeatBroker.RequestGapSeconds)));
        SeatTable t = SeatTable.FromSlots(new[] { (H, 0), (A, 2) }, 4);
        Assert.False(ask.Follow(t, Array.Empty<SeatOffer>(), A, T0.AddSeconds(3)));
        Assert.Null(ask.Asking);
        Assert.Equal(SeatAskOutcome.Moved, ask.Outcome(T0.AddSeconds(4)));
        Assert.Equal(SeatAskOutcome.None, ask.Outcome(T0.AddSeconds(7)));
    }

    [Fact]
    public void Ask_NotTaken_SaysToTakeItBack_OnlyOnce()
    {
        var ask = new SeatAsk();
        ask.Ask(2, 1, T0);
        SeatTable t = SeatTable.FromSlots(new[] { (H, 0), (A, 1), (B, 2) }, 4);
        Assert.True(ask.Follow(t, Array.Empty<SeatOffer>(), A, T0.AddSeconds(SeatAsk.HostSeconds)));
        Assert.False(ask.Follow(t, Array.Empty<SeatOffer>(), A, T0.AddSeconds(SeatAsk.HostSeconds + 1)));
    }

    [Fact]
    public void Ask_TurnedDown_TheCellCoolsLikeTheHost()
    {
        // A request the host's cooldown would bury shows as ✕ and seconds, not a silent press.
        var ask = new SeatAsk();
        ask.Ask(0, 2, T0, target: H);
        SeatTable t = SeatTable.FromSlots(new[] { (H, 0), (A, 2) }, 4);
        ask.Follow(t, new[] { new SeatOffer(A, H, 1) }, A, T0.AddSeconds(1)); // passed on
        Assert.False(ask.Follow(t, Array.Empty<SeatOffer>(), A, T0.AddSeconds(3))); // gone: the table may still be on its way
        Assert.True(ask.Follow(t, Array.Empty<SeatOffer>(), A, T0.AddSeconds(3 + SeatAsk.SettleSeconds))); // no
        Assert.Equal((int)SeatBroker.CooldownSeconds - 1, ask.WaitFor(H, T0.AddSeconds(6)));
        Assert.Equal(0, ask.WaitFor(B, T0.AddSeconds(6)));
        var rule = new CharacterRule { Kind = CharacterRuleKind.Seats, Seats = new string?[] { "IRONCLAD", null, null, null } };
        IReadOnlyList<SeatCell> cells = SeatView.Cells(t, rule, A, _ => true, _ => false, null, false, id => ask.WaitFor(id, T0.AddSeconds(6)));
        Assert.Equal(SeatCellState.Cooling, cells[0].State);
        Assert.False(cells[0].Pressable);
        Assert.Equal((int)SeatBroker.CooldownSeconds - 1, cells[0].Wait);
        cells = SeatView.Cells(t, rule, A, _ => true, _ => false, null, false, id => ask.WaitFor(id, T0.AddSeconds(5 + SeatBroker.CooldownSeconds)));
        Assert.Equal(SeatCellState.Taken, cells[0].State);
    }

    [Fact]
    public void Ask_NeverPassedOn_DoesNotCool()
    {
        var ask = new SeatAsk();
        ask.Ask(0, 2, T0, target: H);
        SeatTable t = SeatTable.FromSlots(new[] { (H, 0), (A, 2) }, 4);
        Assert.True(ask.Follow(t, Array.Empty<SeatOffer>(), A, T0.AddSeconds(SeatAsk.HostSeconds)));
        Assert.Equal(0, ask.WaitFor(H, T0.AddSeconds(SeatAsk.HostSeconds)));
    }

    // ───────────────────────────── who keeps and who gives way ─────────────────────────────

    [Fact]
    public void OldLounge_StaysInItsGameSeat()
    {
        // A runs 0.41 (language key, no seat key): after the grace, the host can't move them, nor can they move.
        SeatBroker b = Broker();
        var old = M(A, aware: false) with { OldLounge = true, Slot = 1 };
        b.Step(Everyone(old), T0);
        Assert.True(b.CanHostMove(A, 3, Everyone(old), T0)); // still in the grace: maybe a new Lounge not written yet
        b.Step(Everyone(old), T0.AddSeconds(SeatBroker.OldLoungeGraceSeconds));
        Assert.False(b.CanHostMove(A, 3, Everyone(old), T0.AddSeconds(6)));
        Assert.False(b.HostMove(A, 3, Everyone(old), T0.AddSeconds(6)));
        Assert.False(b.CanHostMove(H, 1, Everyone(old), T0.AddSeconds(6))); // nor swapped with
        Assert.Equal(1, b.Table.SeatOf(A));
    }

    [Fact]
    public void OldLounge_MovedBeforeTheGrace_GoesBack()
    {
        SeatBroker b = Broker();
        var old = M(A, aware: false) with { OldLounge = true, Slot = 1 };
        b.Step(Everyone(old), T0);
        Assert.True(b.HostMove(A, 3, Everyone(old), T0.AddSeconds(1)));
        b.TakeMoved();
        b.Step(Everyone(old), T0.AddSeconds(SeatBroker.OldLoungeGraceSeconds));
        Assert.Equal(1, b.Table.SeatOf(A));
        Assert.Contains(A, b.TakeMoved());
    }

    [Fact]
    public void OldLounge_JoiningIntoAMovedSeat_TakesItBack()
    {
        // Someone moved into the game seat an older Lounge then joins with: that one moves over.
        SeatBroker b = new(SeatTable.FromSlots(new[] { (H, 0), (B, 2) }, 4));
        b.Step(new[] { M(H, slotted: 0), M(B, slotted: 2, want: "1.1") }, T0); // B: seat 3 → empty seat 2
        Assert.Equal(1, b.Table.SeatOf(B));
        var old = M(A, aware: false) with { OldLounge = true, Slot = 1 }; // the game gives A slot 1
        b.Step(new[] { M(H, slotted: 0), M(B, slotted: 2, want: "1.1"), old }, T0.AddSeconds(1));
        Assert.Equal(2, b.Table.SeatOf(A)); // first: the lowest empty seat
        b.Step(new[] { M(H, slotted: 0), M(B, slotted: 2, want: "1.1"), old }, T0.AddSeconds(1 + SeatBroker.OldLoungeGraceSeconds));
        Assert.Equal(1, b.Table.SeatOf(A));
        Assert.Equal(2, b.Table.SeatOf(B));
    }

    [Fact]
    public void NoLounge_HostStillMovesThem()
    {
        SeatBroker b = Broker();
        var vanilla = M(A, aware: false) with { Slot = 1 };
        b.Step(Everyone(vanilla), T0);
        Assert.True(b.HostMove(A, 3, Everyone(vanilla), T0.AddSeconds(10)));
        b.Step(Everyone(vanilla), T0.AddSeconds(11));
        Assert.Equal(3, b.Table.SeatOf(A));
    }

    [Fact]
    public void Joiner_TakesTheirGameSeat_WhenFree()
    {
        SeatTable t = SeatTable.FromSlots(new[] { (H, 0), (A, 1) }, 4);
        t.Move(A, 3); // [H, -, -, A]
        Assert.Equal(2, t.NextFor(2)); // the game gives slot 2 (slot 1 is A's)
        t.Sync(new[] { (H, 0), (A, 1), (B, 2) });
        Assert.Equal(2, t.SeatOf(B));
        t.Move(B, 1); // [H, B, -, A]
        Assert.Equal(2, t.NextFor(3)); // slot 3 is A's seat now: lowest empty
        Assert.Null(t.NextFor(null));
    }

    [Fact]
    public void AskingTheSamePlayerAgain_KeepsTheOfferAndItsTime()
    {
        // Re-asking doesn't put a fresh 20 s question on B's bar.
        SeatBroker b = Broker();
        b.Step(Everyone(M(A, want: "2.1")), T0);
        b.Step(Everyone(M(A, want: "2.2")), T0.AddSeconds(15));
        Assert.Equal(new[] { new SeatOffer(A, B, 1) }, b.Offers);
        b.Step(Everyone(M(A, want: "2.2")), T0.AddSeconds(SeatBroker.OfferSeconds));
        Assert.Empty(b.Offers);
    }

    [Fact]
    public void AfterNoOrSilence_TheSamePairWaits()
    {
        SeatBroker b = Broker();
        b.Step(Everyone(M(A, want: "2.1")), T0);
        b.Step(Everyone(M(A, want: "2.1"), M(B, answer: $"{A}.1.0")), T0.AddSeconds(1));
        b.Step(Everyone(M(A, want: "2.2"), M(B, answer: $"{A}.1.0")), T0.AddSeconds(5));
        Assert.Empty(b.Offers);
        Assert.Contains(b.TakeLog(), l => l.Contains("asked a moment ago"));
        b.Step(Everyone(M(A, want: "0.3"), M(B, answer: $"{A}.1.0")), T0.AddSeconds(8)); // someone else: fine
        Assert.Single(b.Offers);
        b.Step(Everyone(M(A, want: "2.4"), M(B, answer: $"{A}.1.0")), T0.AddSeconds(1 + SeatBroker.CooldownSeconds));
        Assert.Equal(new[] { new SeatOffer(A, B, 4) }, b.Offers);
    }

    [Fact]
    public void TwoAskingForOneEmptySeat_TheSecondIsNotASwap()
    {
        // Both asked while seat 4 was empty: the first gets it, the second is not turned into a question for them.
        SeatBroker b = Broker();
        b.Step(Everyone(M(A, want: "3.1"), M(B, want: "3.1")), T0);
        Assert.Equal(3, b.Table.SeatOf(A));
        Assert.Equal(2, b.Table.SeatOf(B));
        Assert.Empty(b.Offers);
    }

    [Fact]
    public void Moves_AreReported_LastMoverLast()
    {
        // The rule turns back the last mover.
        SeatBroker b = Broker();
        b.Step(Everyone(M(A, want: "2.1")), T0);
        b.Step(Everyone(M(A, want: "2.1"), M(B, answer: $"{A}.1.1")), T0.AddSeconds(1));
        Assert.Equal(new[] { B, A }, b.TakeMoved());
        Assert.Empty(b.TakeMoved());
        b.Step(Everyone(M(H, slotted: 0)), T0.AddSeconds(2)); // nothing moved: a sync alone
        Assert.Empty(b.TakeMoved());
    }

    [Fact]
    public void HeldBackRequest_AsksForAnotherLook()
    {
        // The host looks again soon while a request waits out the gap, or a swap waits.
        SeatBroker b = Broker();
        b.Step(Everyone(M(A, want: "3.1")), T0);
        Assert.False(b.NeedsStep);
        b.Step(Everyone(M(A, want: "1.2")), T0.AddSeconds(0.5));
        Assert.True(b.NeedsStep);
        b.Step(Everyone(M(A, want: "0.3")), T0.AddSeconds(3));
        Assert.True(b.NeedsStep); // an offer to the host is open
    }

    [Fact]
    public void Ask_OfferedThenGone_IsNotTaken()
    {
        var ask = new SeatAsk();
        ask.Ask(2, 1, T0);
        SeatTable t = SeatTable.FromSlots(new[] { (H, 0), (A, 1), (B, 2) }, 4);
        ask.Follow(t, new[] { new SeatOffer(A, B, 1) }, A, T0.AddSeconds(1));
        Assert.Equal(2, ask.Asking);
        ask.Follow(t, new[] { new SeatOffer(A, B, 1) }, A, T0.AddSeconds(15)); // still waiting for B
        Assert.Equal(2, ask.Asking);
        Assert.False(ask.Follow(t, Array.Empty<SeatOffer>(), A, T0.AddSeconds(16))); // gone: waits for the table a moment
        Assert.Equal(2, ask.Asking);
        Assert.True(ask.Follow(t, Array.Empty<SeatOffer>(), A, T0.AddSeconds(16 + SeatAsk.SettleSeconds)));
        Assert.Null(ask.Asking);
        Assert.Equal(SeatAskOutcome.NotTaken, ask.Outcome(T0.AddSeconds(18)));
    }

    [Fact]
    public void Ask_OfferGoneBeforeTheTable_IsStillAYes()
    {
        // The host writes sl.swap and sl.seats as two keys: the offer can vanish before the new table arrives. Before the
        // settle window this read as "no" and put a cooldown on a swap that went through.
        var ask = new SeatAsk();
        ask.Ask(2, 1, T0, target: B);
        SeatTable before = SeatTable.FromSlots(new[] { (H, 0), (A, 1), (B, 2) }, 4);
        ask.Follow(before, new[] { new SeatOffer(A, B, 1) }, A, T0.AddSeconds(1));
        Assert.False(ask.Follow(before, Array.Empty<SeatOffer>(), A, T0.AddSeconds(5))); // offer gone, old table
        SeatTable after = SeatTable.FromSlots(new[] { (H, 0), (B, 1), (A, 2) }, 4);
        Assert.False(ask.Follow(after, Array.Empty<SeatOffer>(), A, T0.AddSeconds(6))); // the table arrives
        Assert.Equal(SeatAskOutcome.Moved, ask.Outcome(T0.AddSeconds(6)));
        Assert.Equal(0, ask.WaitFor(B, T0.AddSeconds(6)));
    }

    [Fact]
    public void Cooldown_IsOnlyForThatPlayer()
    {
        // User (run 5): after a no, this player can still move to an empty seat and ask someone else.
        SeatBroker b = new(SeatTable.FromSlots(new[] { (H, 0), (A, 1), (B, 2) }, 4));
        b.Step(Everyone(M(A, want: "0.1")), T0);
        b.Step(Everyone(M(A, want: "0.1"), M(H, answer: null)), T0.AddSeconds(1));
        Assert.False(b.Answer(H, new SeatAnswer(A, 1, false), Everyone())); // no: nothing swapped
        b.Step(Everyone(M(A, want: "3.2")), T0.AddSeconds(3)); // empty seat 4
        Assert.Equal(3, b.Table.SeatOf(A));
        b.Step(Everyone(M(A, want: "2.3")), T0.AddSeconds(6)); // B
        Assert.Equal(new[] { new SeatOffer(A, B, 3) }, b.Offers);
    }

    [Fact]
    public void Ask_NeverPassedOn_IsNotTakenAfterAWhile()
    {
        var ask = new SeatAsk();
        ask.Ask(2, 1, T0);
        SeatTable t = SeatTable.FromSlots(new[] { (H, 0), (A, 1), (B, 2) }, 4);
        ask.Follow(t, Array.Empty<SeatOffer>(), A, T0.AddSeconds(1));
        Assert.Equal(2, ask.Asking);
        ask.Follow(t, Array.Empty<SeatOffer>(), A, T0.AddSeconds(SeatAsk.HostSeconds));
        Assert.Equal(SeatAskOutcome.NotTaken, ask.Outcome(T0.AddSeconds(SeatAsk.HostSeconds)));
    }

    [Fact]
    public void Reply_ShowsUntilAnswered_OrTimeUp()
    {
        var reply = new SeatReply();
        var offers = new[] { new SeatOffer(A, B, 1) };
        Assert.Null(reply.Prompt(offers, H, T0));
        Assert.Equal(offers[0], reply.Prompt(offers, B, T0));
        Assert.Equal(new SeatAnswer(A, 1, true), reply.Answer(true));
        Assert.Null(reply.Prompt(offers, B, T0.AddSeconds(1)));
        Assert.Null(reply.Answer(false));

        var next = new[] { new SeatOffer(A, B, 2) };
        Assert.Equal(next[0], reply.Prompt(next, B, T0.AddSeconds(2)));
        Assert.Null(reply.Prompt(next, B, T0.AddSeconds(2 + SeatBroker.OfferSeconds)));
    }
}
