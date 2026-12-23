using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

public class JoinReturnTrackerTests
{
    [Fact]
    public void NoLoungeJoin_NeverCloses()
    {
        var t = new JoinReturnTracker();
        // The player opened Join Friend from the multiplayer menu: not ours to close.
        Assert.Null(t.StackChanged(StackTop.JoinScreen));
        Assert.Null(t.StackChanged(StackTop.LobbyScreen));
        Assert.Null(t.StackChanged(StackTop.JoinScreen));
    }

    [Fact]
    public void JoinScreenOpening_WhileJoining_IsLeftAlone()
    {
        var t = new JoinReturnTracker();
        t.JoinStarted();
        Assert.Null(t.StackChanged(StackTop.JoinScreen));
    }

    [Fact]
    public void FailedJoin_ClosesRightAway()
    {
        var t = new JoinReturnTracker();
        t.JoinStarted();
        t.StackChanged(StackTop.JoinScreen);
        Assert.True(t.JoinFinished(StackTop.JoinScreen));
        // Our own pop brings the Lounge back and ends tracking.
        Assert.Null(t.StackChanged(StackTop.Lounge));
        Assert.Null(t.StackChanged(StackTop.JoinScreen));
    }

    [Fact]
    public void CancelledJoin_PlayerBackedOut_NothingToClose()
    {
        var t = new JoinReturnTracker();
        t.JoinStarted();
        t.StackChanged(StackTop.JoinScreen);
        t.StackChanged(StackTop.Lounge); // back button while connecting
        Assert.False(t.JoinFinished(StackTop.Lounge));
    }

    [Fact]
    public void LeavingTheLobby_ClosesJoinScreenNextFrame()
    {
        var t = new JoinReturnTracker();
        t.JoinStarted();
        t.StackChanged(StackTop.JoinScreen);
        t.StackChanged(StackTop.LobbyScreen);
        Assert.False(t.JoinFinished(StackTop.LobbyScreen));

        int? token = t.StackChanged(StackTop.JoinScreen); // player left the lobby
        Assert.NotNull(token);
        Assert.True(t.ShouldClose(token!.Value, StackTop.JoinScreen));
        Assert.False(t.ShouldClose(token.Value, StackTop.JoinScreen)); // only once
    }

    [Fact]
    public void SteamInviteRebuildingTheStack_IsNotInterrupted()
    {
        var t = new JoinReturnTracker();
        t.JoinStarted();
        t.StackChanged(StackTop.JoinScreen);
        t.StackChanged(StackTop.LobbyScreen);
        t.JoinFinished(StackTop.LobbyScreen);

        // The invite handler pops everything (Join Friend shows up on the way down) and opens Join Friend again.
        int? token = t.StackChanged(StackTop.JoinScreen);
        t.StackChanged(StackTop.Lounge);
        t.StackChanged(StackTop.Other);
        t.StackChanged(StackTop.None);
        t.StackChanged(StackTop.Other);
        t.StackChanged(StackTop.JoinScreen);
        Assert.False(t.ShouldClose(token!.Value, StackTop.JoinScreen));
    }

    [Fact]
    public void StaleToken_AfterAnotherChange_DoesNotClose()
    {
        var t = new JoinReturnTracker();
        t.JoinStarted();
        t.StackChanged(StackTop.LobbyScreen);
        t.JoinFinished(StackTop.LobbyScreen);
        int? token = t.StackChanged(StackTop.JoinScreen);
        t.StackChanged(StackTop.LobbyScreen);
        t.StackChanged(StackTop.JoinScreen);
        Assert.False(t.ShouldClose(token!.Value, StackTop.JoinScreen));
    }

    [Fact]
    public void SecondJoin_StartsFresh()
    {
        var t = new JoinReturnTracker();
        t.JoinStarted();
        t.StackChanged(StackTop.JoinScreen);
        Assert.True(t.JoinFinished(StackTop.JoinScreen));
        t.StackChanged(StackTop.Lounge);

        t.JoinStarted();
        Assert.Null(t.StackChanged(StackTop.JoinScreen));
        t.StackChanged(StackTop.LobbyScreen);
        t.JoinFinished(StackTop.LobbyScreen);
        int? token = t.StackChanged(StackTop.JoinScreen);
        Assert.True(t.ShouldClose(token!.Value, StackTop.JoinScreen));
    }
}
