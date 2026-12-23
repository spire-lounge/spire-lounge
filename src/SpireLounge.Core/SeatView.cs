using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>What a seat on a player's seat bar (#122) lets them do.</summary>
public enum SeatCellState
{
    /// <summary>Nobody: pressing moves there.</summary>
    Empty,

    /// <summary>This player's own seat.</summary>
    Mine,

    /// <summary>Someone who can be asked: pressing asks them to swap.</summary>
    Taken,

    /// <summary>Someone who can't be asked now (ready, or no Lounge that answers): only the host can move them.</summary>
    Held,

    /// <summary>This player asked for this seat and waits.</summary>
    Asked,

    /// <summary>
    /// This player asked this one a moment ago and got no (or no answer): the host won't pass a new request on for
    /// <see cref="SeatCell.Wait"/> more seconds (<see cref="SeatBroker.CooldownSeconds"/>), so the cell says so instead
    /// of taking a press that would come to nothing.
    /// </summary>
    Cooling,
}

/// <summary>
/// One seat on the bar: who sits there, the character the rule fixes there (null = free), its state, and for
/// <see cref="SeatCellState.Cooling"/> the seconds left.
/// </summary>
public sealed record SeatCell(int Seat, ulong Id, string? Fixed, SeatCellState State, int Wait = 0)
{
    /// <summary>Pressing it does something: move, ask, or take the request back.</summary>
    public bool Pressable => State is SeatCellState.Empty or SeatCellState.Taken or SeatCellState.Asked;
}

/// <summary>The seats as a player sees them (#122): from the host's <c>sl.seats</c> and <c>sl.swap</c>.</summary>
public static class SeatView
{
    /// <summary>
    /// The seat bar: one cell per seat. <paramref name="aware"/> = that player's Lounge can answer a swap
    /// (<see cref="LobbyKeys.MemberSeatAware"/>); <paramref name="ready"/> = they pressed Embark; <paramref name="wait"/>
    /// = seconds before this player may ask them again (<see cref="SeatAsk.WaitFor"/>). With <paramref name="locked"/>
    /// (this player is ready, or the run is starting) nothing can be pressed.
    /// </summary>
    public static IReadOnlyList<SeatCell> Cells(SeatTable table, CharacterRule rule, ulong me, Func<ulong, bool> aware, Func<ulong, bool> ready,
        int? asking, bool locked, Func<ulong, int>? wait = null)
    {
        var cells = new List<SeatCell>();
        for (int seat = 0; seat < table.Capacity; seat++)
        {
            ulong id = table.At(seat);
            int left = id != 0 && id != me && wait != null ? wait(id) : 0;
            SeatCellState state = id == me ? SeatCellState.Mine
                : locked ? SeatCellState.Held
                : asking == seat ? SeatCellState.Asked
                : id == 0 ? SeatCellState.Empty
                : !aware(id) || ready(id) ? SeatCellState.Held
                : left > 0 ? SeatCellState.Cooling
                : SeatCellState.Taken;
            cells.Add(new SeatCell(seat, id, CharacterRules.FixedFor(rule, seat), state, state == SeatCellState.Cooling ? left : 0));
        }
        return cells;
    }

    /// <summary>The swap someone asked of <paramref name="me"/>, or null.</summary>
    public static SeatOffer? IncomingFor(IReadOnlyList<SeatOffer> offers, ulong me) => offers.FirstOrDefault(o => o.To == me);

    /// <summary>
    /// The seat this player sits in: the host's table when it has them, else the game's slotId (a host without #122,
    /// or a table not written yet).
    /// </summary>
    public static int SeatFor(SeatTable? table, ulong me, int slotId) => table?.SeatOf(me) ?? slotId;
}

/// <summary>What became of this player's last request (#122), for a moment on the bar.</summary>
public enum SeatAskOutcome
{
    None,
    Moved,
    NotTaken,
}

/// <summary>
/// This player's side of asking for a seat (#122): numbers the requests (<see cref="LobbyKeys.MemberSeatWant"/>) and
/// follows one until it is done — the table has them in the seat (moved), or the host's offer is gone without that, or
/// the host never passed it on within <see cref="HostSeconds"/> (not taken). A request that ends "not taken" must be
/// taken back (<see cref="Follow"/> says so), so a host that handles it late can't still pass it on. A new
/// request waits out <see cref="SeatBroker.RequestGapSeconds"/> after the last one, so the host never holds one back.
/// </summary>
public sealed class SeatAsk
{
    /// <summary>How long a request may wait for the host to move them or pass it on.</summary>
    public const double HostSeconds = 6;

    /// <summary>How long the outcome stays on the bar.</summary>
    public const double OutcomeSeconds = 3;

    private int _number;
    private int? _seat;
    private int? _fromSeat;
    private ulong _target;
    private DateTime? _goneAt;

    /// <summary>How long a request whose offer went away waits for the seat table before it counts as "not taken".</summary>
    public const double SettleSeconds = 2;
    private readonly Dictionary<ulong, DateTime> _cooling = new();
    private DateTime _sent;
    private bool _offered;
    private SeatAskOutcome _outcome;
    private DateTime _outcomeAt;

    /// <summary>The seat asked for, while the request is open.</summary>
    public int? Asking => _seat;

    public int Number => _number;

    /// <summary>A new request may be sent now (the host takes one per <see cref="SeatBroker.RequestGapSeconds"/>).</summary>
    public bool CanAsk(DateTime now) => _number == 0 || (now - _sent).TotalSeconds >= SeatBroker.RequestGapSeconds;

    /// <summary>A new request: the member data to write. Null while <see cref="CanAsk"/> is false.</summary>
    public string? Ask(int seat, int? fromSeat, DateTime now, ulong target = 0)
    {
        if (!CanAsk(now)) return null;
        _number = _number >= SeatWire.MaxNumber ? 1 : _number + 1;
        _seat = seat;
        _fromSeat = fromSeat;
        _target = target;
        _goneAt = null;
        _sent = now;
        _offered = false;
        _outcome = SeatAskOutcome.None;
        return SeatWire.Want(seat, _number);
    }

    /// <summary>Takes the request back: the member data to write (empty).</summary>
    public string Cancel()
    {
        _seat = null;
        return "";
    }

    /// <summary>
    /// Follows the open request against the host's latest table and offers. True when it just ended "not taken": the
    /// caller then takes it back (writes an empty request), so a late host can't still pass it on.
    /// </summary>
    public bool Follow(SeatTable? table, IReadOnlyList<SeatOffer> offers, ulong me, DateTime now)
    {
        if (_seat is not { } seat) return false;
        int? mine = table?.SeatOf(me);
        if (mine == seat)
        {
            End(SeatAskOutcome.Moved, now);
            return false;
        }
        bool open = offers.Any(o => o.From == me && o.Number == _number);
        if (open)
        {
            _offered = true;
            _goneAt = null;
            return false;
        }
        bool movedElsewhere = mine != null && _fromSeat != null && mine != _fromSeat;
        // Passed on and now gone: a yes or a no. The host writes the swap list and the seat table as two keys, and they
        // may arrive in either order (#122: a swap that went through once showed the cooldown) — so wait
        // SettleSeconds for the table to show this player in the seat before calling it a no.
        if (_offered && !movedElsewhere)
        {
            _goneAt ??= now;
            if ((now - _goneAt.Value).TotalSeconds < SettleSeconds) return false;
        }
        // Passed on and gone, or never passed on in time: not taken (a seat that changed under them ends it too).
        if (_offered || (now - _sent).TotalSeconds >= HostSeconds || movedElsewhere)
        {
            // Passed on and then no (or no answer): the host waits out the same cooldown before it asks them again.
            if (_offered && _target != 0) _cooling[_target] = now.AddSeconds(SeatBroker.CooldownSeconds);
            End(SeatAskOutcome.NotTaken, now);
            return true;
        }
        return false;
    }

    /// <summary>The last outcome, for <see cref="OutcomeSeconds"/>.</summary>
    public SeatAskOutcome Outcome(DateTime now) => (now - _outcomeAt).TotalSeconds < OutcomeSeconds ? _outcome : SeatAskOutcome.None;

    /// <summary>The seat the last finished request asked for (where the bar shows its outcome).</summary>
    public int? LastSeat { get; private set; }

    /// <summary>Seconds the open request may still wait for an answer (the host drops it after <see cref="SeatBroker.OfferSeconds"/>).</summary>
    public int SecondsLeft(DateTime now) =>
        _seat == null ? 0 : (int)Math.Ceiling(Math.Max(0, SeatBroker.OfferSeconds - (now - _sent).TotalSeconds));

    /// <summary>
    /// Seconds before this player may ask <paramref name="target"/> again (0 = now): after a swap they asked was passed
    /// on and then turned down or left unanswered, like the host's <see cref="SeatBroker.CooldownSeconds"/>.
    /// </summary>
    public int WaitFor(ulong target, DateTime now) =>
        _cooling.TryGetValue(target, out DateTime until) && until > now ? (int)Math.Ceiling((until - now).TotalSeconds) : 0;

    private void End(SeatAskOutcome outcome, DateTime now)
    {
        LastSeat = _seat;
        _seat = null;
        _outcome = outcome;
        _outcomeAt = now;
    }
}

/// <summary>
/// This player's side of being asked (#122): the host's offer to them shows until they answer, the host drops it, or
/// <see cref="SeatBroker.OfferSeconds"/> pass (the host drops it then too; this covers a host that stopped writing).
/// </summary>
public sealed class SeatReply
{
    private SeatOffer? _offer;
    private DateTime _seen;
    private bool _answered;

    /// <summary>The offer to answer now, or null.</summary>
    public SeatOffer? Prompt(IReadOnlyList<SeatOffer> offers, ulong me, DateTime now)
    {
        SeatOffer? incoming = SeatView.IncomingFor(offers, me);
        if (incoming != _offer)
        {
            _offer = incoming;
            _seen = now;
            _answered = false;
        }
        if (_offer == null || _answered || (now - _seen).TotalSeconds >= SeatBroker.OfferSeconds) return null;
        return _offer;
    }

    /// <summary>Seconds left to answer the shown offer (for the countdown).</summary>
    public double SecondsLeft(DateTime now) => _offer == null ? 0 : Math.Max(0, SeatBroker.OfferSeconds - (now - _seen).TotalSeconds);

    /// <summary>Answers the shown offer: the answer to send, or null when there is none.</summary>
    public SeatAnswer? Answer(bool yes)
    {
        if (_offer == null || _answered) return null;
        _answered = true;
        return new SeatAnswer(_offer.From, _offer.Number, yes);
    }
}
