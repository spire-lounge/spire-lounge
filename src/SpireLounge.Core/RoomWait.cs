using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>What a player waits for (#199).</summary>
/// <param name="Conditions">The quick join's conditions; <see cref="MatchConditions.Any"/> from the empty list.</param>
/// <param name="FromList">
/// Started on the empty list: the player wants whatever the list would show, so friends' rooms that are not public, rooms
/// whose host turned random matching off, rooms that need Match Mods and far rooms count too. A wait started from
/// [Quick Join] looks for the rooms [Quick Join] would take.
/// </param>
public sealed record WaitRequest(MatchConditions Conditions, bool FromList = false);

/// <summary>One line to show: a room that opened (#199).</summary>
/// <param name="Room">The best of the new rooms, in the list's order.</param>
/// <param name="More">How many other new rooms came with it ("+2").</param>
public sealed record WaitNotice(RoomEntry Room, int More);

/// <summary>Why a wait is over (#199).</summary>
public enum WaitEnd
{
    /// <summary>It goes on.</summary>
    None = 0,

    /// <summary>[Stop Waiting].</summary>
    Stopped,

    /// <summary>In a multiplayer lobby or run, as host or guest, through the Lounge or not.</summary>
    Together,

    /// <summary><see cref="RoomWait.MaxSeconds"/> passed: someone away from the keyboard is not waiting any more.</summary>
    TimeUp,

    /// <summary>The game could not be read or drawn on, again and again: nobody would see a notice.</summary>
    Failed,
}

/// <summary>
/// Waiting for a room (#199): the player goes on alone, and is told when a room opens that they could join. This is the
/// whole rule without Steam or the game: which rooms count, which are worth a notice, when to look next, when it ends.
/// Nothing of it is saved: a wait ends with the game.
/// <para><b>Which rooms:</b> <see cref="QuickJoin.Fitting"/>, so blocked hosts and locked ascensions are treated as
/// [Quick Join] treats them; so are far rooms, unless the wait began on the list, which shows them: then they come after
/// the nearer ones. A friend's room without Lounge data is not announced: whether it can be joined, or is even a waiting
/// room, is unknown.</para>
/// <para><b>Which notices:</b> a room is announced once per wait, whatever happens to it later (it fills up and a seat
/// frees again, one search misses it). A host who closes a room and opens another within
/// <see cref="SameHostQuietSeconds"/> is not announced again either. Whoever a room says its host is, notices keep
/// <see cref="NoticeGapSeconds"/> apart: rooms that open meanwhile are in the next one. <see cref="Open"/> keeps counting
/// all of them, so a missed notice is not lost.</para>
/// <para><b>When to look:</b> about every <see cref="LookSeconds"/> after the last answer, spread by
/// <see cref="SpreadSeconds"/> so that players who started together don't search together; slower after failures. Any
/// list that arrives counts as a look: while the Lounge's own list refreshes, the wait never searches itself. Sooner when
/// another waiting player says they opened a room (<see cref="LookSoon"/>).</para>
/// </summary>
public sealed class RoomWait
{
    public const double LookSeconds = 30;

    /// <summary>The next look comes up to this much sooner or later.</summary>
    public const double SpreadSeconds = 5;

    /// <summary>The longest pause between looks, after searches that failed in a row.</summary>
    public const double SlowestLookSeconds = 120;

    public const double SameHostQuietSeconds = 300;

    /// <summary>The host's id is what the room's data says, so it alone can't keep someone from ringing every time.</summary>
    public const double NoticeGapSeconds = 60;

    /// <summary>After "I opened a room": time for Steam's search to know the room, then a spread so that not everyone searches at once.</summary>
    public const double SoonSeconds = 1, SoonSpreadSeconds = 2;

    /// <summary>However many say so, no look within this time of the last one.</summary>
    public const double SoonestSeconds = 10;

    public const double MaxSeconds = 3 * 60 * 60;

    private readonly double _startedAt;
    private readonly HashSet<ulong> _seen = new();
    private readonly HashSet<ulong> _untold = new();
    private double _lastNotice = double.NegativeInfinity;
    private readonly Dictionary<ulong, double> _hostAnnouncedAt = new();
    private readonly HashSet<ulong> _calledBy = new();
    private double _nextLook;
    private double? _soonAt;
    private double _lastLook = double.NegativeInfinity;
    private bool _looking;
    private int _failures;

    /// <param name="now">Seconds on a clock that only goes forward.</param>
    /// <param name="roll">0–1, drawn by the caller: where in the spread the first look falls.</param>
    public RoomWait(WaitRequest request, double now, double roll)
    {
        Request = request;
        _startedAt = now;
        _nextLook = now + Pause(0, roll);
    }

    public WaitRequest Request { get; }

    /// <summary>The rooms that fit right now (as of the last list), best first, announced or not.</summary>
    public IReadOnlyList<RoomEntry> Open { get; private set; } = Array.Empty<RoomEntry>();

    /// <summary>Time to search. False again once <see cref="LookStarted"/> was called.</summary>
    public bool ShouldLook(double now) =>
        now >= _nextLook || (!_looking && now >= _soonAt && now - _lastLook >= SoonestSeconds);

    /// <summary>Searches that started sooner than usual because someone opened a room (for the autotest kit).</summary>
    public int EarlyLooks { get; private set; }

    /// <summary>A search is on its way: no second one, even when its answer never comes.</summary>
    public void LookStarted(double now)
    {
        if (now >= _soonAt && now < _nextLook) EarlyLooks++;
        _looking = true;
        _lastLook = now;
        _soonAt = null;
        _nextLook = now + SlowestLookSeconds;
    }

    /// <summary>
    /// <paramref name="who"/>, waiting too, says they opened a room. Once per person during a wait, so nobody can keep the
    /// others searching; a later room of theirs is found by the usual look.
    /// </summary>
    public void LookSoon(ulong who, double now, double roll)
    {
        if (!_calledBy.Add(who)) return;
        double at = now + SoonSeconds + Math.Clamp(roll, 0, 1) * SoonSpreadSeconds;
        if (_soonAt is not { } sooner || at < sooner) _soonAt = at;
    }

    /// <summary>The search failed or timed out. What was open stays as it was.</summary>
    public void LookFailed(double now, double roll)
    {
        _looking = false;
        _failures++;
        _nextLook = now + Pause(_failures, roll);
    }

    /// <summary>
    /// A list arrived, from the wait's own search or the Lounge's. Must be the whole list: one narrowed to friends'
    /// rooms would look as if the others had closed.
    /// </summary>
    /// <returns>What to tell the player; null when nothing new opened.</returns>
    public WaitNotice? ListArrived(IEnumerable<RoomEntry> rows, double now, double roll, Func<ulong, bool>? recentlyFailed = null)
    {
        _looking = false;
        _failures = 0;
        _lastLook = now;
        if (now >= _soonAt) _soonAt = null; // this list is late enough to have the room
        _nextLook = now + Pause(0, roll);

        QuickJoinRooms fitting = QuickJoin.Fitting(rows, Request.Conditions, recentlyFailed, asListed: Request.FromList);
        Open = fitting.Joinable.Concat(fitting.Syncable).ToList();

        foreach (RoomEntry e in Open)
        {
            ulong host = e.Room.HostSteamId;
            bool newRoom = _seen.Add(e.Room.LobbyId);
            bool quiet = host != 0 && _hostAnnouncedAt.TryGetValue(host, out double at) && now - at < SameHostQuietSeconds;
            if (newRoom && !quiet) _untold.Add(e.Room.LobbyId);
        }
        if (now - _lastNotice < NoticeGapSeconds) return null;
        List<RoomEntry> fresh = Open.Where(e => _untold.Contains(e.Room.LobbyId)).ToList();
        if (fresh.Count == 0) return null;
        _lastNotice = now;
        foreach (RoomEntry e in fresh)
        {
            _untold.Remove(e.Room.LobbyId);
            if (e.Room.HostSteamId != 0) _hostAnnouncedAt[e.Room.HostSteamId] = now;
        }
        return new WaitNotice(fresh[0], fresh.Count - 1);
    }

    /// <summary>
    /// The notice on screen with its room as the last list has it: seats fill, and what a player has to do to get in
    /// changes. Null once the room doesn't fit any more: closed, full, blocked.
    /// </summary>
    public WaitNotice? Current(WaitNotice shown) =>
        Open.FirstOrDefault(e => e.Room.LobbyId == shown.Room.Room.LobbyId) is { } room ? shown with { Room = room } : null;

    /// <summary>Rooms the player doesn't want any more (they just blocked the host): gone now, not at the next list.</summary>
    /// <returns>Whether any was open.</returns>
    public bool Drop(Func<RoomEntry, bool> unwanted)
    {
        int before = Open.Count;
        Open = Open.Where(e => !unwanted(e)).ToList();
        return Open.Count != before;
    }

    /// <param name="together">This player is in a multiplayer lobby or run, or hosting one.</param>
    public WaitEnd EndNow(double now, bool together) =>
        together ? WaitEnd.Together : now - _startedAt >= MaxSeconds ? WaitEnd.TimeUp : WaitEnd.None;

    /// <summary>The pause after an answer: <see cref="LookSeconds"/>, doubled per failure in a row, then spread.</summary>
    public static double Pause(int failures, double roll)
    {
        double pause = Math.Min(LookSeconds * Math.Pow(2, Math.Clamp(failures, 0, 8)), SlowestLookSeconds);
        return pause + (Math.Clamp(roll, 0, 1) * 2 - 1) * SpreadSeconds;
    }
}
