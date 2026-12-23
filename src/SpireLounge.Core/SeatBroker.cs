using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>
/// A player in the lobby as the host's seat broker sees them (#122). <paramref name="Want"/> and
/// <paramref name="Answer"/> are their raw member data (<see cref="LobbyKeys.MemberSeatWant"/>,
/// <see cref="LobbyKeys.MemberSeatAnswer"/>) — written by them, so not trusted.
/// </summary>
/// <param name="Aware">They wrote <see cref="LobbyKeys.MemberSeatAware"/>: their Lounge can answer a swap.</param>
/// <param name="Ready">They pressed Embark: their seat is locked until they take it back.</param>
/// <param name="Slot">The game's slotId (-1 = unknown): where an older Lounge thinks they sit.</param>
/// <param name="OldLounge">
/// They run a Lounge older than #122 (it writes <see cref="LobbyKeys.MemberLanguage"/> but not
/// <see cref="LobbyKeys.MemberSeatAware"/>): their own screen locks characters by <paramref name="Slot"/>, so they are
/// kept in that seat. Players without the Lounge have no lock of their own and move freely.
/// </param>
public sealed record SeatMember(ulong Id, bool Aware, bool Ready, string? Want = null, string? Answer = null, int Slot = -1, bool OldLounge = false);

/// <summary>
/// The host's side of moving seats (#122): an empty seat is free to take, a taken one needs its player's yes,
/// and the host moves anyone. Players ask with member data; the host's Lounge reads it here and changes the <see cref="SeatTable"/>:
/// <list type="bullet">
/// <item>An empty seat: the player moves there at once.</item>
/// <item>A taken seat: the host passes the request on as an offer (<see cref="Offers"/>, <c>sl.swap</c>); the seat's
/// player answers; yes swaps the two, no or <see cref="OfferSeconds"/> of silence drops it, and the same player can't
/// ask the same player again for <see cref="CooldownSeconds"/>.</item>
/// <item>The host moves anyone, anywhere (<see cref="HostMove"/>): a taken seat swaps without asking.</item>
/// </list>
/// A ready player stays where they are, and nothing moves while <see cref="Locked"/> (no fixed-seat rule, or the run
/// is starting). A player on an older Lounge stays in their game seat (<see cref="SeatMember.OldLounge"/>). Requests are
/// numbered: each number is handled once, a number lower than the last is dropped, and one request per
/// <see cref="RequestGapSeconds"/> per player is handled (a flood leaves only its last request).
/// </summary>
public sealed class SeatBroker
{
    public const double RequestGapSeconds = 2;
    public const double OfferSeconds = 20;

    /// <summary>After a no or no answer, the same player can't ask the same player again for this long.</summary>
    public const double CooldownSeconds = 10; // 30 s was too long in play

    /// <summary>
    /// How long a player with the language key but not the seat key counts as just arrived (a new Lounge writes both
    /// within a moment; only after this is it taken for an older one).
    /// </summary>
    public const double OldLoungeGraceSeconds = 5;

    private sealed record Pending(SeatOffer Offer, int FromSeat, int ToSeat, DateTime Until);

    private readonly List<Pending> _offers = new();
    private readonly Dictionary<ulong, int> _lastNumber = new();
    private readonly Dictionary<ulong, DateTime> _lastRequest = new();
    private readonly Dictionary<ulong, string> _lastAnswer = new();
    private readonly Dictionary<ulong, string> _lastWant = new();
    private readonly Dictionary<ulong, DateTime> _firstSeen = new();
    private readonly Dictionary<(ulong From, ulong To), DateTime> _cooldown = new();
    private readonly HashSet<string> _logged = new();
    private readonly List<string> _log = new();
    private readonly HashSet<int> _filledThisStep = new();
    private readonly List<ulong> _moved = new();
    private DateTime _now;

    public SeatBroker(SeatTable table)
    {
        Table = table;
    }

    public SeatTable Table { get; }

    /// <summary>No moving at all: the room has no fixed-seat rule, or the run is starting.</summary>
    public bool Locked { get; set; }

    /// <summary>Swaps waiting for an answer, oldest first.</summary>
    public IReadOnlyList<SeatOffer> Offers => _offers.Select(p => p.Offer).ToList();

    /// <summary>
    /// The broker needs another look soon even if nothing changes in the lobby: a request held back by the gap, or an
    /// offer that times out (the host's bar timer stops while its lobby screen is hidden).
    /// </summary>
    public bool NeedsStep { get; private set; }

    /// <summary>Lines for the log since the last call (each odd value once per player and kind).</summary>
    public IReadOnlyList<string> TakeLog()
    {
        List<string> lines = _log.ToList();
        _log.Clear();
        return lines;
    }

    /// <summary>
    /// The players who changed seat since the last call, last mover last (the character rule turns back the
    /// last one who changed, so a mover's pick gives way before someone who only sat still).
    /// </summary>
    public IReadOnlyList<ulong> TakeMoved()
    {
        List<ulong> moved = _moved.ToList();
        _moved.Clear();
        return moved;
    }

    /// <summary>
    /// One look at the lobby: <paramref name="members"/> are everyone in it, host included. Seats follow who is there
    /// (<see cref="SeatTable.Sync"/>), older Lounges go back to their game seat, stale offers go, then answers and
    /// requests are handled. Returns true when the table or the offers changed.
    /// </summary>
    public bool Step(IReadOnlyList<SeatMember> members, DateTime now)
    {
        _now = now;
        _filledThisStep.Clear();
        NeedsStep = false;
        string before = State();
        var present = members.Select(m => m.Id).ToHashSet();
        foreach (SeatMember m in members) _firstSeen.TryAdd(m.Id, now);
        Table.Sync(members.Select(m => (m.Id, m.Slot)));
        foreach (ulong gone in _firstSeen.Keys.Concat(_lastNumber.Keys).Concat(_lastAnswer.Keys).Concat(_lastWant.Keys).Where(id => !present.Contains(id)).Distinct().ToList())
        {
            Forget(gone);
        }
        foreach (var key in _cooldown.Where(kv => kv.Value <= now || !present.Contains(kv.Key.From) || !present.Contains(kv.Key.To)).Select(kv => kv.Key).ToList())
        {
            _cooldown.Remove(key);
        }
        KeepOldLoungesInPlace(members);
        DropStale(members, now);

        foreach (SeatMember m in members)
        {
            if (string.IsNullOrEmpty(m.Answer) || (_lastAnswer.TryGetValue(m.Id, out string? last) && last == m.Answer)) continue;
            _lastAnswer[m.Id] = m.Answer;
            if (SeatWire.ParseAnswer(m.Answer) is not { } answer)
            {
                Odd(m.Id, "answer", $"seat answer from …{Tail(m.Id)} unreadable; dropped");
                continue;
            }
            Answer(m.Id, answer, members);
        }

        foreach (SeatMember m in members)
        {
            bool hadWant = _lastWant.TryGetValue(m.Id, out string? lastWant) && lastWant.Length > 0;
            _lastWant[m.Id] = m.Want ?? "";
            if (string.IsNullOrEmpty(m.Want))
            {
                // A request emptied takes back the player's offer. (The host never writes one: its own offers stay.)
                if (hadWant && _offers.RemoveAll(p => p.Offer.From == m.Id) > 0) _log.Add($"seat: …{Tail(m.Id)} took back their swap");
                continue;
            }
            if (SeatWire.ParseWant(m.Want) is not { } want)
            {
                Odd(m.Id, "want", $"seat request from …{Tail(m.Id)} unreadable; dropped");
                continue;
            }
            int lastNumber = _lastNumber.TryGetValue(m.Id, out int n) ? n : 0;
            if (want.Number == lastNumber) continue;
            if (want.Number < lastNumber)
            {
                Odd(m.Id, "number", $"seat request from …{Tail(m.Id)} numbered lower than the last; dropped");
                continue;
            }
            if (_lastRequest.TryGetValue(m.Id, out DateTime at) && (now - at).TotalSeconds < RequestGapSeconds)
            {
                NeedsStep = true; // held back: handled on a later look
                continue;
            }
            _lastNumber[m.Id] = want.Number;
            _lastRequest[m.Id] = now;
            Request(m, want.Seat, want.Number, members, now);
        }
        if (_offers.Count > 0) NeedsStep = true;
        return State() != before;
    }

    /// <summary>
    /// Can the host move <paramref name="id"/> to <paramref name="seat"/> now (the hosting settings' ◀ ▶ are off when not)?
    /// Not a ready player on either side, not a player on an older Lounge, not while locked.
    /// </summary>
    public bool CanHostMove(ulong id, int seat, IReadOnlyList<SeatMember> members, DateTime now)
    {
        if (Locked || seat < 0 || seat >= Table.Capacity || Table.SeatOf(id) is not { } from || from == seat) return false;
        ulong other = Table.At(seat);
        foreach (ulong who in other == 0 ? new[] { id } : new[] { id, other })
        {
            if (IsReady(members, who) || IsPinned(members.FirstOrDefault(m => m.Id == who), now)) return false;
        }
        return true;
    }

    /// <summary>
    /// The host moves <paramref name="id"/> to <paramref name="seat"/>; whoever sits there takes <paramref name="id"/>'s
    /// old seat, without being asked (<see cref="CanHostMove"/>).
    /// </summary>
    public bool HostMove(ulong id, int seat, IReadOnlyList<SeatMember> members, DateTime now)
    {
        if (!CanHostMove(id, seat, members, now)) return false;
        int from = Table.SeatOf(id)!.Value;
        ulong other = Table.At(seat);
        Table.Move(id, seat);
        _offers.RemoveAll(p => Involves(p.Offer, id) || (other != 0 && Involves(p.Offer, other)));
        if (other != 0) _moved.Add(other);
        _moved.Add(id);
        _log.Add($"seat: host moved …{Tail(id)} to seat {seat + 1}" + (other != 0 ? $" (…{Tail(other)} to seat {from + 1})" : ""));
        return true;
    }

    /// <summary>
    /// <paramref name="to"/> answers <paramref name="answer"/>.From's swap: the host's own answer (from its bar), or a
    /// player's from <see cref="Step"/>. False when there is no such offer (any more) or the swap could not be made.
    /// </summary>
    public bool Answer(ulong to, SeatAnswer answer, IReadOnlyList<SeatMember> members)
    {
        Pending? p = _offers.FirstOrDefault(o => o.Offer.To == to && o.Offer.From == answer.From && o.Offer.Number == answer.Number);
        if (p == null) return false;
        _offers.Remove(p);
        if (!answer.Yes)
        {
            CoolDown(p.Offer);
            _log.Add($"seat: …{Tail(to)} said no to …{Tail(answer.From)}");
            return false;
        }
        if (Locked || Table.SeatOf(p.Offer.From) != p.FromSeat || Table.SeatOf(to) != p.ToSeat
            || IsReady(members, p.Offer.From) || IsReady(members, to) || !Table.Swap(p.Offer.From, to))
        {
            _log.Add($"seat: swap …{Tail(answer.From)} ⇄ …{Tail(to)} no longer possible");
            return false;
        }
        _offers.RemoveAll(o => Involves(o.Offer, to) || Involves(o.Offer, answer.From));
        _moved.Add(to);
        _moved.Add(answer.From); // the one who asked changed last
        _log.Add($"seat: …{Tail(answer.From)} ⇄ …{Tail(to)} swapped (seats {p.ToSeat + 1} and {p.FromSeat + 1})");
        return true;
    }

    /// <summary>
    /// The host asks for a seat from its own seat bar (#122: the host has the bar too), like a player: an empty
    /// seat moves the host at once, a taken one is offered to its player. <paramref name="number"/> is the host bar's
    /// own request number. Forced moves stay in <see cref="HostMove"/> (the hosting settings).
    /// </summary>
    public void Ask(ulong host, int seat, int number, IReadOnlyList<SeatMember> members, DateTime now)
    {
        if (members.FirstOrDefault(m => m.Id == host) is not { } me || number <= 0) return;
        _now = now;
        _filledThisStep.Clear();
        Request(me, seat, number, members, now);
    }

    /// <summary>The host takes back its own open request.</summary>
    public bool TakeBack(ulong host)
    {
        if (_offers.RemoveAll(p => p.Offer.From == host) == 0) return false;
        _log.Add($"seat: …{Tail(host)} took back their swap");
        return true;
    }

    private void Request(SeatMember m, int seat, int number, IReadOnlyList<SeatMember> members, DateTime now)
    {
        string who = "…" + Tail(m.Id);
        if (Locked)
        {
            _log.Add($"seat: {who} asked for seat {seat + 1}; seats are locked");
            return;
        }
        if (Table.SeatOf(m.Id) is not { } from)
        {
            Odd(m.Id, "seatless", $"seat request from {who}, who has no seat; dropped");
            return;
        }
        if (seat >= Table.Capacity)
        {
            Odd(m.Id, "range", $"seat request from {who} for seat {seat + 1} of {Table.Capacity}; dropped");
            return;
        }
        ulong other = Table.At(seat);
        // Asking the same player again keeps the offer and its time (asking over and over can't keep a
        // player's bar on the question); any other request replaces it.
        if (other != 0 && _offers.Any(p => p.Offer.From == m.Id && p.Offer.To == other)) return;
        _offers.RemoveAll(p => p.Offer.From == m.Id);
        if (seat == from) return;
        if (m.Ready)
        {
            _log.Add($"seat: {who} is ready; stays in seat {from + 1}");
            return;
        }
        if (IsPinned(m, now))
        {
            _log.Add($"seat: {who} runs an older Lounge; stays in game seat {from + 1}");
            return;
        }
        if (other == 0)
        {
            Table.Move(m.Id, seat);
            _filledThisStep.Add(seat);
            _moved.Add(m.Id);
            _log.Add($"seat: {who} moved to empty seat {seat + 1}");
            return;
        }
        SeatMember? o = members.FirstOrDefault(x => x.Id == other);
        // A seat someone just moved into in this same look was empty when this player asked — not a swap.
        string refused = o == null ? "not in the lobby"
            : _filledThisStep.Contains(seat) ? "the seat was just taken"
            : o.Ready ? "is ready"
            : !o.Aware ? "can't answer (no Lounge, or an older one)"
            : _offers.Any(p => p.Offer.To == other) ? "has an open swap"
            : _cooldown.TryGetValue((m.Id, other), out DateTime until) && until > now ? "asked a moment ago"
            : "";
        if (refused.Length > 0)
        {
            _log.Add($"seat: {who} asked …{Tail(other)} for seat {seat + 1}; not passed on ({refused})");
            return;
        }
        _offers.Add(new Pending(new SeatOffer(m.Id, other, number), from, seat, now.AddSeconds(OfferSeconds)));
        _log.Add($"seat: {who} asks …{Tail(other)} for seat {seat + 1}");
    }

    /// <summary>
    /// A player on an older Lounge goes back to their game seat (their own screen locks characters by it):
    /// into it when it is empty, or swapped with whoever moved into it (never another such player or a ready one).
    /// </summary>
    private void KeepOldLoungesInPlace(IReadOnlyList<SeatMember> members)
    {
        foreach (SeatMember m in members)
        {
            if (!IsPinned(m, _now) || m.Ready || m.Slot < 0 || m.Slot >= Table.Capacity || Table.SeatOf(m.Id) == m.Slot) continue;
            ulong other = Table.At(m.Slot);
            SeatMember? o = members.FirstOrDefault(x => x.Id == other);
            if (other != 0 && (o == null || o.Ready || IsPinned(o, _now))) continue;
            Table.Move(m.Id, m.Slot);
            if (other != 0) _moved.Add(other);
            _moved.Add(m.Id);
            _log.Add($"seat: …{Tail(m.Id)} runs an older Lounge; back in game seat {m.Slot + 1}" + (other != 0 ? $" (…{Tail(other)} moved over)" : ""));
        }
    }

    private bool IsPinned(SeatMember? m, DateTime now) =>
        m is { OldLounge: true, Aware: false } && _firstSeen.TryGetValue(m.Id, out DateTime seen) && (now - seen).TotalSeconds >= OldLoungeGraceSeconds;

    private void DropStale(IReadOnlyList<SeatMember> members, DateTime now)
    {
        foreach (Pending p in _offers.ToList())
        {
            string? why = now >= p.Until ? "no answer"
                : Locked ? "seats locked"
                : Table.SeatOf(p.Offer.From) != p.FromSeat || Table.SeatOf(p.Offer.To) != p.ToSeat ? "a seat changed"
                : IsReady(members, p.Offer.From) || IsReady(members, p.Offer.To) ? "a player is ready"
                : null;
            if (why == null) continue;
            _offers.Remove(p);
            if (now >= p.Until) CoolDown(p.Offer);
            _log.Add($"seat: swap …{Tail(p.Offer.From)} ⇄ …{Tail(p.Offer.To)} dropped ({why})");
        }
    }

    private void CoolDown(SeatOffer o) => _cooldown[(o.From, o.To)] = (_now == default ? DateTime.UtcNow : _now).AddSeconds(CooldownSeconds);

    private void Forget(ulong id)
    {
        _firstSeen.Remove(id);
        _lastNumber.Remove(id);
        _lastRequest.Remove(id);
        _lastAnswer.Remove(id);
        _lastWant.Remove(id);
        _logged.RemoveWhere(k => k.StartsWith(id + "|", StringComparison.Ordinal));
    }

    /// <summary>One log line per player and kind of odd value, so a player writing junk can't flood the log.</summary>
    private void Odd(ulong id, string kind, string line)
    {
        if (_logged.Add(id + "|" + kind)) _log.Add(line);
    }

    private string State() => Table.Encode() + "/" + SeatWire.Offers(Offers);

    private static bool Involves(SeatOffer o, ulong id) => o.From == id || o.To == id;

    private static bool IsReady(IReadOnlyList<SeatMember> members, ulong id) => members.FirstOrDefault(m => m.Id == id)?.Ready == true;

    private static string Tail(ulong id) => (id % 10000).ToString("D4", System.Globalization.CultureInfo.InvariantCulture);
}
