using System;
using System.Threading.Tasks;

namespace SpireLounge.Core;

/// <summary>
/// The way out of the waiting lobby (#199). A player who opened a room says so in there first: the room gets its data, the
/// line goes out, then the lobby is left. A chat that needs the place meanwhile (Steam has two, <see cref="LobbyPlaces"/>)
/// waits those seconds: a lobby left at once takes the line with it. Without a room to tell of, the place is free at once.
/// <para>One lobby at a time: the next one is entered after <see cref="Done"/>. One thread.</para>
/// </summary>
/// <param name="openedARoom">Whether this player hosts a room the others can find. Asked again just before the line.</param>
/// <param name="delay">Waits this many milliseconds.</param>
/// <param name="failed">The others could not be told (for the log).</param>
public sealed class WaitExit(Func<bool> openedARoom, Action<ulong> signal, Action<ulong> leave, Func<int, Task> delay, Action<Exception> failed)
{
    /// <summary>Until the line (a new room gets its data meanwhile), and from there until leaving.</summary>
    public const int SignalAfterMs = 2000, LeaveAfterMs = 1000;

    private TaskCompletionSource _nothingToTell = new();

    /// <summary>
    /// Done once the last lobby that was on its way out is left. It doesn't fail when the line does: everyone who enters
    /// the next lobby waits for this first, and would never get in again.
    /// </summary>
    public Task Done { get; private set; } = Task.CompletedTask;

    /// <summary>The player is with others now. Whether in a room of their own shows a moment later.</summary>
    /// <param name="lobby">0 = in none, or on the way out already.</param>
    public Task LeaveSoon(ulong lobby)
    {
        if (lobby == 0) return Done;
        _nothingToTell = new TaskCompletionSource();
        return Done = LeaveAsync(lobby, _nothingToTell.Task);
    }

    /// <summary>The place is needed: done once it is free.</summary>
    /// <param name="lobby">The one this player still waits in; 0 = none, or on the way out already.</param>
    public Task MakePlace(ulong lobby)
    {
        if (openedARoom()) return LeaveSoon(lobby);
        if (lobby != 0) leave(lobby);
        _nothingToTell.TrySetResult();
        return Done;
    }

    private async Task LeaveAsync(ulong lobby, Task nothingToTell)
    {
        try
        {
            await Task.WhenAny(delay(SignalAfterMs), nothingToTell);
            if (!openedARoom()) return;
            signal(lobby);
            await delay(LeaveAfterMs);
        }
        catch (Exception e)
        {
            failed(e);
        }
        finally
        {
            leave(lobby); // whatever went wrong: a lobby that is never left keeps its place from the chats
        }
    }
}
