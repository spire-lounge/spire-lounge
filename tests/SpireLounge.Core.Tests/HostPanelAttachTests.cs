using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

public class HostPanelAttachTests
{
    [Fact]
    public void HostedLobby_OnTop_ShowsPanel()
    {
        Assert.Equal(HostPanelStep.Show, HostPanelAttach.Decide(true, LobbyReadiness.Hosted));
    }

    [Fact]
    public void LobbyNotBuiltYet_Waits()
    {
        // The first daily of a session: the screen is on top while the game still waits for the time server.
        Assert.Equal(HostPanelStep.Wait, HostPanelAttach.Decide(true, LobbyReadiness.Pending));
    }

    [Fact]
    public void LobbyBuiltLater_ShowsOnTheNextCheck()
    {
        Assert.Equal(HostPanelStep.Wait, HostPanelAttach.Decide(true, LobbyReadiness.Pending));
        Assert.Equal(HostPanelStep.Wait, HostPanelAttach.Decide(true, LobbyReadiness.Pending));
        Assert.Equal(HostPanelStep.Show, HostPanelAttach.Decide(true, LobbyReadiness.Hosted));
    }

    [Fact]
    public void NotOurLobby_HidesAndStops()
    {
        Assert.Equal(HostPanelStep.Hide, HostPanelAttach.Decide(true, LobbyReadiness.NotHosted));
    }

    [Fact]
    public void OtherScreen_LeavesAlone()
    {
        Assert.Equal(HostPanelStep.Leave, HostPanelAttach.Decide(true, LobbyReadiness.NotLobbyScreen));
    }

    [Theory]
    [InlineData(LobbyReadiness.Pending)]
    [InlineData(LobbyReadiness.Hosted)]
    [InlineData(LobbyReadiness.NotHosted)]
    [InlineData(LobbyReadiness.NotLobbyScreen)]
    public void ScreenNoLongerOnTop_StopsChecking(LobbyReadiness readiness)
    {
        // The player backed out while the daily was loading: the waiting stops, nothing is shown.
        Assert.Equal(HostPanelStep.Leave, HostPanelAttach.Decide(false, readiness));
    }

    [Fact]
    public void RetryDelay_StartsShort_DoublesAndCaps()
    {
        Assert.Equal(0.1, HostPanelAttach.RetryDelay(0), 6);
        Assert.Equal(0.2, HostPanelAttach.RetryDelay(1), 6);
        Assert.Equal(0.4, HostPanelAttach.RetryDelay(2), 6);
        Assert.Equal(0.8, HostPanelAttach.RetryDelay(3), 6);
        Assert.Equal(1.0, HostPanelAttach.RetryDelay(4), 6);
        Assert.Equal(1.0, HostPanelAttach.RetryDelay(1000), 6);
        Assert.Equal(0.1, HostPanelAttach.RetryDelay(-1), 6);
    }
}
