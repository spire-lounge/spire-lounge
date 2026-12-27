using System;
using System.Collections.Generic;
using SpireLounge.Core;
using SpireLounge.Core.Chat;
using SpireLounge.Localization;
using Xunit;

namespace SpireLounge.Core.Tests;

public class LoungeGateTests
{
    [Theory]
    [InlineData("SpireLounge-0.8.0")]
    [InlineData("SpireLounge-0.1.0")] // an older Lounge is let in too
    public void FindsTheLoungeInTheOtherMods(string entry)
    {
        Assert.True(LoungeGate.HasLounge(new[] { "LoungeTestA-1.0" }, new[] { "UndoAndRestart-0.115.0.3", entry }));
    }

    [Fact]
    public void FindsTheLoungeInTheGameplayModsToo()
    {
        Assert.True(LoungeGate.HasLounge(new[] { "SpireLounge-0.8.0" }, null));
    }

    [Theory]
    [InlineData("SpireLoungeProbe-0.0.2")] // the M0 probe mod is not the Lounge
    [InlineData("SpireLounge")]
    [InlineData("spirelounge-0.8.0")]
    [InlineData("MySpireLounge-1.0")]
    public void OnlyTheExactIdCounts(string entry)
    {
        Assert.False(LoungeGate.HasLounge(null, new[] { entry }));
    }

    [Fact]
    public void VanillaHasNoLounge()
    {
        Assert.False(LoungeGate.HasLounge(null, null));
        Assert.False(LoungeGate.HasLounge(new List<string>(), new List<string>()));
    }

    [Fact]
    public void NobodyIsTurnedAwayForNotHavingTheLounge()
    {
        // #163 (undoes #42): the decision doesn't even ask. Only the host's own lists do.
        Assert.Equal(GateDecision.LetIn, LoungeGate.Decide(kicked: false, blocked: false));
        Assert.Equal(new[] { GateDecision.LetIn, GateDecision.Kicked, GateDecision.Blocked }, Enum.GetValues<GateDecision>());
    }

    [Fact]
    public void NoTextSaysARoomNeedsTheLounge()
    {
        // "Who can join" in all 16 languages: friends, the list, a code, an invite, a link — never the mod.
        foreach (string key in new[] { "HOST.who.friends", "HOST.who.lounge", "HOST.who.code" })
        {
            Assert.DoesNotContain("SpireLounge", Strings.Eng[key]);
            foreach (var language in Strings.ByLanguage) Assert.DoesNotContain("SpireLounge", language.Value[key]);
        }
    }

    // ───────────── who can't see the room chat ─────────────

    private const ulong Me = 1, Lounge = 2, Vanilla = 3, Room = 100;

    private static IReadOnlyList<ulong> Look(ChatAudience a, double now, ulong lobby = Room, params ulong[] members) =>
        a.Look(lobby, Me, members, id => id == Lounge, now);

    [Fact]
    public void ChatAudience_ReportsAPlayerWithoutTheLounge_OnceAfterTheGrace()
    {
        var a = new ChatAudience();
        Assert.Empty(Look(a, 0, Room, Me, Lounge, Vanilla));
        Assert.Empty(Look(a, ChatAudience.GraceSeconds - 1, Room, Me, Lounge, Vanilla));
        Assert.Equal(new[] { Vanilla }, Look(a, ChatAudience.GraceSeconds, Room, Me, Lounge, Vanilla));
        Assert.Empty(Look(a, 100, Room, Me, Lounge, Vanilla));
        Assert.Empty(Look(a, 110, Room, Me, Lounge)); // left
        Assert.Empty(Look(a, 200, Room, Me, Lounge, Vanilla)); // and back: said already
        Assert.Empty(Look(a, 201, 200, Me, Vanilla)); // another lobby starts over
        Assert.Equal(new[] { Vanilla }, Look(a, 201 + ChatAudience.GraceSeconds, 200, Me, Vanilla));
    }

    [Fact]
    public void ChatAudience_WaitsForALoungeThatWritesLate_AndRemembersIt()
    {
        var a = new ChatAudience();
        bool wrote = false;
        IReadOnlyList<ulong> Late(double now) => a.Look(Room, Me, new[] { Me, Lounge }, _ => wrote, now);
        Assert.Empty(Late(0));
        wrote = true;
        Assert.Empty(Late(3));
        wrote = false; // Steam drops member data when they leave; they come back into the run
        Assert.Empty(Late(50));
        Assert.Empty(Late(50 + ChatAudience.GraceSeconds));
    }

    [Fact]
    public void ChatAudience_WhoeverWasSeenWithTheLounge_HasItInThisLobby()
    {
        var a = new ChatAudience();
        Assert.False(a.Has(Room, Lounge)); // nobody was looked at
        Look(a, 0, Room, Me, Lounge, Vanilla);
        Assert.True(a.Has(Room, Lounge));
        Assert.False(a.Has(Room, Vanilla));
        Assert.False(a.Has(200, Lounge));
        Look(a, 1, Room, Me, Vanilla);                                        // left
        a.Look(Room, Me, new[] { Me, Lounge, Vanilla }, _ => false, 50);      // and back, the member data gone
        Assert.True(a.Has(Room, Lounge));
        Look(a, 60, 200, Me, Vanilla); // another lobby
        Assert.False(a.Has(Room, Lounge));
        Assert.False(a.Has(200, Lounge));
        Look(a, 70, 0);
        Assert.False(a.Has(0, Lounge));
    }

    [Fact]
    public void ChatAudience_LeavingStartsTheGraceAgain()
    {
        var a = new ChatAudience();
        Assert.Empty(Look(a, 0, Room, Me, Vanilla));
        Assert.Empty(Look(a, 2, Room, Me));
        Assert.Empty(Look(a, ChatAudience.GraceSeconds + 1, Room, Me, Vanilla));
        Assert.Empty(Look(a, 100, 0)); // no lobby
    }
}
