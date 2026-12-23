using System;
using System.Threading.Tasks;

namespace SpireLounge.Core;

/// <summary>
/// The order in which the Lounge closes the game for a restart by the player (#155). The note for the next start comes
/// first: from the moment a screen says "start it again from Steam → …", the player may close the window themselves.
/// </summary>
public static class QuitFlow
{
    /// <param name="leaveNote">Writes the note for the next start; false when it could not.</param>
    /// <param name="noteMatters">The next start has something to follow up. Without it a failed write changes nothing for
    /// the player, and staying open can do harm (after a save restore, a normal quit writes over the restored files).</param>
    /// <param name="tell">Shows what happens next, long enough to read.</param>
    /// <param name="quit">Closes the game.</param>
    /// <param name="takeNoteBack">The game stays open after all: the next start must not follow the note.</param>
    /// <returns>False when the game stays open.</returns>
    public static async Task<bool> RunAsync(Func<bool> leaveNote, bool noteMatters, Func<Task> tell, Func<Task> quit, Action takeNoteBack)
    {
        if (!leaveNote() && noteMatters) return false;
        try
        {
            await tell();
            await quit();
            return true;
        }
        catch (Exception)
        {
            takeNoteBack();
            return false;
        }
    }
}

/// <summary>What Steam says about the one room a note names.</summary>
public enum RoomLook
{
    /// <summary>There, and this player can join it as it is.</summary>
    Joinable = 0,

    /// <summary>There, but not joinable as it is (full, mods still differ, …).</summary>
    NotAsIs,

    /// <summary>Steam says so: closed, or its run started.</summary>
    Gone,

    /// <summary>Steam did not answer. That says nothing about the room.</summary>
    NoAnswer,
}

public enum ResumeEnd
{
    Join = 0,
    Show,
    Gone,
    Declined,

    /// <summary>Steam did not answer, twice. The note stays.</summary>
    NoAnswer,

    /// <summary>The player is in another room or run by now.</summary>
    MovedOn,

    /// <summary>The game is closing again (a save restore). The note stays for the next start.</summary>
    Closing,

    /// <summary>The question never got on screen. The note stays.</summary>
    NotAsked,
}

/// <summary>What <see cref="ResumeFlow"/> needs from the game.</summary>
public interface IResumeSteps
{
    /// <summary>Completes when the save check is over, its question (if any) answered.</summary>
    Task SaveCheckAsync();

    /// <summary>Completes when no popup is open, or <see cref="GameClosing"/> or <see cref="MovedOn"/> turned true.</summary>
    Task ScreenFreeAsync();

    bool GameClosing { get; }

    bool MovedOn { get; }

    Task<RoomLook> LookAsync();

    /// <summary>Null when the question could not be shown: that is not an answer.</summary>
    Task<bool?> AskAsync();

    /// <summary>The note is used up: the next start does not ask again.</summary>
    void ForgetNote();
}

/// <summary>
/// The start after a match closed the game (#155): save question first (the game shows one popup at a time and drops the
/// next), then the room, then "Join this room?", then the room once more. The note is used up by an answer, or by a room
/// that is known to be gone or different — never by something that only got in the way.
/// </summary>
public static class ResumeFlow
{
    public const int MaxAsks = 5;

    public static async Task<ResumeEnd> RunAsync(IResumeSteps steps)
    {
        await steps.SaveCheckAsync();
        for (int i = 0; i < MaxAsks; i++)
        {
            await steps.ScreenFreeAsync();
            if (steps.GameClosing) return ResumeEnd.Closing;
            if (steps.MovedOn) return Used(steps, ResumeEnd.MovedOn);

            if (EndOf(await LookTwiceAsync(steps)) is { } end) return end == ResumeEnd.NoAnswer ? end : Used(steps, end);

            bool? answer = await steps.AskAsync();
            if (answer == null) continue; // another popup got there first
            steps.ForgetNote();
            if (answer == false) return ResumeEnd.Declined;
            // The question may have stood for a while.
            return EndOf(await LookTwiceAsync(steps)) ?? ResumeEnd.Join;
        }
        return ResumeEnd.NotAsked;
    }

    private static async Task<RoomLook> LookTwiceAsync(IResumeSteps steps)
    {
        RoomLook look = await steps.LookAsync();
        return look == RoomLook.NoAnswer ? await steps.LookAsync() : look;
    }

    private static ResumeEnd? EndOf(RoomLook look) => look switch
    {
        RoomLook.Joinable => null,
        RoomLook.NotAsIs => ResumeEnd.Show,
        RoomLook.Gone => ResumeEnd.Gone,
        _ => ResumeEnd.NoAnswer,
    };

    private static ResumeEnd Used(IResumeSteps steps, ResumeEnd end)
    {
        steps.ForgetNote();
        return end;
    }
}

/// <summary>Whether a lobby looked up by its id (not through the list) is still a room to join.</summary>
public static class RoomLookup
{
    /// <summary>
    /// The host takes a room off the list and drops its code when it closes to new players (run started, friends only),
    /// while the Steam lobby lives on. So: listed, or code-only (<c>sl.listed=0</c> with a code), or a lobby a Steam friend
    /// waits in; and the host's heartbeat still goes.
    /// </summary>
    public static bool IsOpen(RoomInfo? room, bool friendWaitsThere, long nowUnix) =>
        room != null && !RoomList.IsStale(room, nowUnix) && (room.Listed || !string.IsNullOrEmpty(room.Code) || friendWaitsThere);
}
