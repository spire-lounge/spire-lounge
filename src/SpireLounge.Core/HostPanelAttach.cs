using System;

namespace SpireLounge.Core;

/// <summary>How far the lobby behind a screen is, as far as the host panel cares.</summary>
public enum LobbyReadiness
{
    /// <summary>Not one of the game's run lobby screens.</summary>
    NotLobbyScreen = 0,

    /// <summary>
    /// A lobby screen whose lobby does not exist yet. The daily screen, for one, builds its lobby only after the
    /// time server answered, which on the first daily of a session happens after the screen is already on top.
    /// </summary>
    Pending,

    /// <summary>The lobby exists but this player does not host it over Steam (client, single player, LAN).</summary>
    NotHosted,

    /// <summary>This player hosts the lobby over Steam: the panel belongs on the screen.</summary>
    Hosted,
}

/// <summary>What to do with the host panel of the screen on top of the stack.</summary>
public enum HostPanelStep
{
    /// <summary>Nothing: the screen is not a lobby screen, or it is no longer on top.</summary>
    Leave = 0,
    Show,
    Hide,

    /// <summary>Hide any panel from an earlier lobby and look again after <see cref="HostPanelAttach.RetryDelay"/>.</summary>
    Wait,
}

/// <summary>
/// When the host panel goes on a lobby screen. The stack's "modified" signal comes right after the screen opened,
/// but a screen may build its lobby later (the daily screen waits for the time server first). So a lobby screen
/// whose lobby is not there yet is checked again on a short timer until the lobby appears or the screen leaves
/// the top of the stack — for any of the lobby screens, not just the daily one.
/// </summary>
public static class HostPanelAttach
{
    /// <summary>First retry delay in seconds; each retry doubles it up to <see cref="MaxDelay"/>.</summary>
    public const double FirstDelay = 0.1;

    public const double MaxDelay = 1.0;

    public static HostPanelStep Decide(bool screenOnTop, LobbyReadiness readiness)
    {
        if (!screenOnTop) return HostPanelStep.Leave;
        return readiness switch
        {
            LobbyReadiness.Hosted => HostPanelStep.Show,
            LobbyReadiness.NotHosted => HostPanelStep.Hide,
            LobbyReadiness.Pending => HostPanelStep.Wait,
            _ => HostPanelStep.Leave,
        };
    }

    /// <summary>Seconds to wait before check number <paramref name="retry"/> (0 = the first retry).</summary>
    public static double RetryDelay(int retry)
    {
        if (retry <= 0) return FirstDelay;
        double delay = FirstDelay * Math.Pow(2, Math.Min(retry, 16));
        return Math.Min(delay, MaxDelay);
    }
}
