namespace SpireLounge.Core;

/// <summary>What is on top of the main menu's screen stack, as far as returning to the Lounge cares.</summary>
public enum StackTop
{
    None = 0,
    Lounge,

    /// <summary>The game's "Join Friend" screen, which the Lounge opens to join with the game's own code.</summary>
    JoinScreen,

    /// <summary>Any of the game's run lobby screens.</summary>
    LobbyScreen,
    Other,
}

/// <summary>
/// Decides when to close the game's Join Friend screen so the player lands back in the Lounge.
/// A Lounge join stacks Lounge → Join Friend → lobby screen. The Join Friend screen comes back to the top
/// when the join fails, is cancelled, or when the player later leaves the lobby; in all of those cases the
/// Lounge closes it. Closing happens one frame later and only if the stack did not change in between, so a
/// Steam invite (which clears the whole stack and opens Join Friend again by itself) is never interrupted.
/// </summary>
public sealed class JoinReturnTracker
{
    private bool _tracking;
    private int _generation;

    /// <summary>True while the game's join call is running; the Join Friend screen is busy then.</summary>
    public bool JoinRunning { get; private set; }

    /// <summary>Call before opening the Join Friend screen for a Lounge join.</summary>
    public void JoinStarted()
    {
        _tracking = true;
        JoinRunning = true;
    }

    /// <summary>Call when the game's join call returned. True: close the Join Friend screen now (join failed).</summary>
    public bool JoinFinished(StackTop top)
    {
        JoinRunning = false;
        if (!_tracking) return false;
        if (top == StackTop.JoinScreen)
        {
            _tracking = false;
            return true;
        }
        return false;
    }

    /// <summary>
    /// Call on every stack change. Returns a token when the Join Friend screen should be closed one frame later
    /// (pass it to <see cref="ShouldClose"/> then); null otherwise.
    /// </summary>
    public int? StackChanged(StackTop top)
    {
        _generation++;
        if (!_tracking) return null;
        switch (top)
        {
            case StackTop.JoinScreen:
                return JoinRunning ? null : _generation;
            case StackTop.LobbyScreen:
                return null; // joined; keep watching until the player leaves the lobby
            default:
                _tracking = false; // the player went somewhere else; this join is over
                return null;
        }
    }

    /// <summary>The deferred check: close only if nothing changed since <see cref="StackChanged"/> gave the token.</summary>
    public bool ShouldClose(int token, StackTop top)
    {
        if (!_tracking || JoinRunning || token != _generation || top != StackTop.JoinScreen) return false;
        _tracking = false;
        return true;
    }
}
