using System;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

public class RoomSetupTests
{
    private static readonly DateTime T0 = new(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);

    private static readonly CharacterRule IroncladOnly = new() { Kind = CharacterRuleKind.Single, Character = "IRONCLAD" };

    // ───────────────────────────── pending: once, within the lifetime ─────────────────────────────

    [Fact]
    public void Take_GivesTheSetupOnce()
    {
        var pending = new PendingRoomSetup();
        var setup = new RoomSetup(RoomVisibility.Lounge, "a");
        pending.Request(setup, T0);
        Assert.True(pending.IsPending(T0));
        Assert.Same(setup, pending.Take(T0.AddSeconds(30)));
        Assert.False(pending.IsPending(T0.AddSeconds(30)));
        Assert.Null(pending.Take(T0.AddSeconds(31)));
    }

    [Fact]
    public void Take_AfterTheLifetime_GivesNothing_AndForgetsIt()
    {
        var setup = new RoomSetup(RoomVisibility.Lounge, "a");
        var atTheEnd = new PendingRoomSetup();
        atTheEnd.Request(setup, T0);
        Assert.Same(setup, atTheEnd.Take(T0 + RoomSetups.Lifetime)); // the last moment still counts

        var pending = new PendingRoomSetup();
        pending.Request(setup, T0);
        Assert.Null(pending.Take(T0 + RoomSetups.Lifetime + TimeSpan.FromSeconds(1)));
        Assert.False(pending.WasTaken(setup));
        Assert.Null(pending.Take(T0)); // gone, not waiting for a clock that goes back
    }

    [Fact]
    public void Lifetime_IsFiveMinutes()
    {
        Assert.Equal(TimeSpan.FromMinutes(5), RoomSetups.Lifetime);
    }

    [Fact]
    public void Cancel_LeavesNothingToTake()
    {
        var pending = new PendingRoomSetup();
        pending.Request(new RoomSetup(RoomVisibility.CodeOnly, ""), T0);
        pending.Cancel();
        Assert.False(pending.IsPending(T0));
        Assert.Null(pending.Take(T0));
    }

    [Fact]
    public void Request_ReplacesTheEarlierOne_AndRestartsTheClock()
    {
        var pending = new PendingRoomSetup();
        var first = new RoomSetup(RoomVisibility.Lounge, "first");
        var second = new RoomSetup(RoomVisibility.FriendsOnly, "second");
        pending.Request(first, T0);
        pending.Request(second, T0.AddMinutes(4));
        Assert.Same(second, pending.Take(T0.AddMinutes(8)));
    }

    [Fact]
    public void WasTaken_IsAboutThatSetup_NotAnEqualOne()
    {
        // The Lounge asks "did my setup open a room?" when the player comes back; a later, equal request is not it.
        var pending = new PendingRoomSetup();
        var mine = new RoomSetup(RoomVisibility.Lounge, "a");
        var equal = new RoomSetup(RoomVisibility.Lounge, "a");
        pending.Request(mine, T0);
        Assert.False(pending.WasTaken(mine)); // came back from the mode choice without hosting
        pending.Take(T0);
        Assert.True(pending.WasTaken(mine));
        Assert.False(pending.WasTaken(equal));
    }

    [Fact]
    public void Request_RefusesNull()
    {
        Assert.Throws<ArgumentNullException>(() => new PendingRoomSetup().Request(null!, T0));
    }

    // ───────────────────────────── plan: what the lobby gets ─────────────────────────────

    [Theory]
    [InlineData(RoomGameMode.Standard, RoomStage.Lobby, true)]
    [InlineData(RoomGameMode.Custom, RoomStage.Lobby, true)]
    [InlineData(RoomGameMode.Daily, RoomStage.Lobby, false)]
    [InlineData(RoomGameMode.Standard, RoomStage.Loaded, false)]
    [InlineData(RoomGameMode.Unknown, RoomStage.Lobby, false)]
    public void Rule_AppliesToNewStandardAndCustomRunsOnly(RoomGameMode mode, RoomStage stage, bool applies)
    {
        Assert.Equal(applies, RoomSetups.RuleApplies(mode, stage));
        RoomSetupPlan plan = RoomSetups.Plan(new RoomSetup(RoomVisibility.Lounge, "", IroncladOnly), mode, stage);
        Assert.Equal(applies ? IroncladOnly : null, plan.Rule);
        Assert.Equal(!applies, plan.RuleDropped);
    }

    [Fact]
    public void Daily_WithoutARule_HasNothingToTell()
    {
        Assert.False(RoomSetups.Plan(new RoomSetup(RoomVisibility.Lounge, ""), RoomGameMode.Daily, RoomStage.Lobby).RuleDropped);
        Assert.False(RoomSetups.Plan(new RoomSetup(RoomVisibility.Lounge, "", CharacterRule.Free), RoomGameMode.Daily, RoomStage.Lobby).RuleDropped);
    }

    [Fact]
    public void FreeRule_IsNoRule()
    {
        RoomSetupPlan plan = RoomSetups.Plan(new RoomSetup(RoomVisibility.Lounge, "", CharacterRule.Free), RoomGameMode.Standard, RoomStage.Lobby);
        Assert.Null(plan.Rule);
        Assert.False(plan.RuleDropped);
    }

    [Fact]
    public void UniqueOnly_IsARule()
    {
        var unique = new CharacterRule { Unique = true };
        Assert.Equal(unique, RoomSetups.Plan(new RoomSetup(RoomVisibility.Lounge, "", unique), RoomGameMode.Custom, RoomStage.Lobby).Rule);
        Assert.True(RoomSetups.Plan(new RoomSetup(RoomVisibility.Lounge, "", unique), RoomGameMode.Daily, RoomStage.Lobby).RuleDropped);
    }

    [Theory]
    [InlineData(RoomVisibility.FriendsOnly)]
    [InlineData(RoomVisibility.Lounge)]
    [InlineData(RoomVisibility.CodeOnly)]
    public void Visibility_GoesThrough_ForEveryMode(RoomVisibility visibility)
    {
        foreach (RoomGameMode mode in new[] { RoomGameMode.Standard, RoomGameMode.Daily, RoomGameMode.Custom })
        {
            Assert.Equal(visibility, RoomSetups.Plan(new RoomSetup(visibility, ""), mode, RoomStage.Lobby).Visibility);
        }
    }

    [Fact]
    public void UnknownVisibility_IsFriendsOnly()
    {
        // Never more open than the host chose: a value from nowhere falls back to the game's own default.
        Assert.Equal(RoomVisibility.FriendsOnly, RoomSetups.Plan(new RoomSetup((RoomVisibility)7, ""), RoomGameMode.Standard, RoomStage.Lobby).Visibility);
    }

    [Fact]
    public void Title_IsCleanedLikeAnyTitle()
    {
        string raw = "a\u0000b" + new string('x', 60);
        RoomSetupPlan plan = RoomSetups.Plan(new RoomSetup(RoomVisibility.Lounge, raw), RoomGameMode.Standard, RoomStage.Lobby);
        Assert.DoesNotContain('\0', plan.Title);
        Assert.True(plan.Title.Length <= LobbyLimits.TitleMaxChars);
        Assert.Equal("", RoomSetups.Plan(new RoomSetup(RoomVisibility.Lounge, null!), RoomGameMode.Standard, RoomStage.Lobby).Title);
    }

    [Fact]
    public void Code_IsNormalized_OrDropped()
    {
        Assert.Equal("K7Q2MX", RoomSetups.Plan(new RoomSetup(RoomVisibility.CodeOnly, "", null, "k7q-2mx"), RoomGameMode.Standard, RoomStage.Lobby).Code);
        Assert.Null(RoomSetups.Plan(new RoomSetup(RoomVisibility.CodeOnly, "", null, "TOO-LONG-CODE"), RoomGameMode.Standard, RoomStage.Lobby).Code);
        Assert.Null(RoomSetups.Plan(new RoomSetup(RoomVisibility.Lounge, ""), RoomGameMode.Standard, RoomStage.Lobby).Code);
    }

    // ───────────────────────────── reopen (#15) takes the same path ─────────────────────────────

    [Fact]
    public void FromReopen_KeepsVisibilityTitleRuleAndCode()
    {
        string code = RoomCode.Generate();
        var reopen = new RoomReopen(RoomGameMode.Custom, RoomVisibility.CodeOnly, "철수의 방", code, IroncladOnly);
        RoomSetup setup = RoomSetups.FromReopen(reopen);
        Assert.Equal(new RoomSetup(RoomVisibility.CodeOnly, "철수의 방", IroncladOnly, code), setup);

        RoomSetupPlan plan = RoomSetups.Plan(setup, reopen.Mode, RoomStage.Lobby);
        Assert.Equal(code, plan.Code);
        Assert.Equal(IroncladOnly, plan.Rule);
    }

    [Fact]
    public void FromReopen_DailyRoom_HadNoRuleToDrop()
    {
        // A daily room never had a rule in its hosting settings, so reopening it has nothing to tell.
        var reopen = new RoomReopen(RoomGameMode.Daily, RoomVisibility.Lounge, "");
        Assert.False(RoomSetups.Plan(RoomSetups.FromReopen(reopen), reopen.Mode, RoomStage.Lobby).RuleDropped);
    }
}
