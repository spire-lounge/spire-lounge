using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SpireLounge.Core;

/// <summary>
/// Who gets Steam's places for invisible lobbies (#199): "A user can be in only one regular lobby, and up to two invisible
/// lobbies." The chats come first (a chat room and "ask the host", #66). The lobby of the people who wait for a room yields:
/// it takes a free place only, and is left when a chat needs that place (<see cref="MakePlace"/>).
/// <para>One thread; Steam's answers come later, so lobbies on their way count as places taken.</para>
/// </summary>
public sealed class LobbyPlaces
{
    public const int Max = 2;

    private readonly HashSet<ulong> _held = new();
    private readonly List<Arrival> _yielding = new();
    private int _onTheWay;

    /// <summary>A yielding lobby that Steam hasn't answered for yet.</summary>
    private sealed class Arrival
    {
        public bool Unwanted;
        public readonly TaskCompletionSource Over = new();
    }

    /// <summary>
    /// A chat is about to go into a lobby and both places are taken: whoever holds one that yields leaves it. The chat waits
    /// for this, so it may take a moment (<see cref="WaitExit"/>); it is done once the lobby is left, or there was none.
    /// </summary>
    public Func<Task>? MakePlace { get; set; }

    /// <summary>The lobbies this player is in.</summary>
    public IReadOnlyCollection<ulong> Held => _held;

    /// <summary>A chat that waits for its place counts: nobody takes it meanwhile.</summary>
    public bool HasPlace => _held.Count + _onTheWay < Max;

    /// <summary>
    /// Goes into a lobby through <paramref name="call"/> (makes or joins it; 0 = refused), once there is a place.
    /// A chat gets one freed for it, waiting until the yielding lobby is left, also one that is still on its way; when both
    /// are chats' it tries all the same, and Steam decides.
    /// </summary>
    /// <param name="yields">Only with a free place, and only if no chat asks for it before Steam answers.</param>
    /// <param name="leave">Leaves a yielding lobby that came too late.</param>
    /// <returns>The lobby; 0 = not in.</returns>
    public async Task<ulong> EnterAsync(bool yields, Func<Task<ulong>> call, Action<ulong> leave)
    {
        bool full = !HasPlace;
        if (full && yields) return 0;

        Arrival? mine = null;
        _onTheWay++;
        try
        {
            if (full) await FreeAPlaceAsync();
            if (yields) _yielding.Add(mine = new Arrival());
            ulong lobby = await call();
            if (lobby != 0 && mine is { Unwanted: true })
            {
                leave(lobby);
                return 0;
            }
            if (lobby != 0) _held.Add(lobby);
            return lobby;
        }
        finally
        {
            _onTheWay--;
            if (mine != null)
            {
                _yielding.Remove(mine);
                mine.Over.SetResult(); // after the lobby was left: only then is the place free
            }
        }
    }

    private async Task FreeAPlaceAsync()
    {
        Arrival[] coming = _yielding.ToArray();
        foreach (Arrival a in coming) a.Unwanted = true;
        if (MakePlace is { } makePlace) await makePlace();
        foreach (Arrival a in coming) await a.Over.Task;
    }

    public bool Left(ulong lobby) => _held.Remove(lobby);
}
