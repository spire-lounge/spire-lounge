using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>
/// The Lounge's seats in a new-run lobby (#122), apart from the game's <c>slotId</c> (joining order, never changes):
/// seat N holds one player's Steam id or nobody. Only the host's Lounge changes it, and publishes it in
/// <see cref="LobbyKeys.Seats"/>; the character rule's fixed seats (<see cref="CharacterRule.Seats"/>) mean these seats.
/// A player who joins takes the lowest empty seat, one who leaves empties theirs and nobody else moves — so as long as
/// nobody moved, the table is exactly the game's slotIds.
/// </summary>
public sealed class SeatTable
{
    /// <summary>Most seats a table has, written or read (the base game has 4; mods may add a few).</summary>
    public const int MaxSeats = 8;

    private ulong[] _seats;

    public SeatTable(int capacity)
    {
        _seats = new ulong[Math.Clamp(capacity, 1, MaxSeats)];
    }

    private SeatTable(ulong[] seats)
    {
        _seats = seats;
    }

    public int Capacity => _seats.Length;

    /// <summary>The player in <paramref name="seat"/>, or 0 for an empty seat or one out of range.</summary>
    public ulong At(int seat) => seat >= 0 && seat < _seats.Length ? _seats[seat] : 0;

    /// <summary>The seat <paramref name="id"/> holds, or null.</summary>
    public int? SeatOf(ulong id)
    {
        if (id == 0) return null;
        int i = Array.IndexOf(_seats, id);
        return i >= 0 ? i : null;
    }

    public bool Has(ulong id) => SeatOf(id) != null;

    /// <summary>The players, by seat.</summary>
    public IEnumerable<(int Seat, ulong Id)> Seated => _seats.Select((id, i) => (i, id)).Where(s => s.id != 0);

    /// <summary>The lowest empty seat, or null when every seat is taken.</summary>
    public int? NextEmpty
    {
        get
        {
            int i = Array.IndexOf(_seats, 0UL);
            return i >= 0 ? i : null;
        }
    }

    /// <summary>
    /// A table that starts from the game's seats (slotId): each player in their slot when it is in range and free,
    /// the others in the lowest empty seats.
    /// </summary>
    public static SeatTable FromSlots(IEnumerable<(ulong Id, int Slot)> players, int capacity)
    {
        List<(ulong Id, int Slot)> list = players.Where(p => p.Id != 0).GroupBy(p => p.Id).Select(g => g.First()).OrderBy(p => p.Slot).ToList();
        var table = new SeatTable(Math.Max(capacity, Math.Min(list.Count, MaxSeats)));
        var late = new List<ulong>();
        foreach ((ulong id, int slot) in list)
        {
            if (slot >= 0 && slot < table.Capacity && table._seats[slot] == 0) table._seats[slot] = id;
            else late.Add(id);
        }
        foreach (ulong id in late) table.Add(id);
        return table;
    }

    /// <summary>
    /// Follows the lobby: players no longer in it leave their seats; new ones (in <paramref name="present"/>'s order)
    /// take the lowest empty seat. Returns true when the table changed.
    /// </summary>
    public bool Sync(IEnumerable<ulong> present) => Sync(present.Select(id => (id, -1)));

    /// <summary>
    /// <see cref="Sync(IEnumerable{ulong})"/> with the game's slotIds: a new player takes their own game seat when it is
    /// empty (so a joiner's seat is what their game, and an older Lounge, thinks), else the lowest
    /// empty seat.
    /// </summary>
    public bool Sync(IEnumerable<(ulong Id, int Slot)> present)
    {
        var players = present.Where(p => p.Id != 0).GroupBy(p => p.Id).Select(g => g.First()).ToList();
        var ids = players.Select(p => p.Id).ToHashSet();
        bool changed = false;
        for (int i = 0; i < _seats.Length; i++)
        {
            if (_seats[i] != 0 && !ids.Contains(_seats[i]))
            {
                _seats[i] = 0;
                changed = true;
            }
        }
        foreach ((ulong id, int slot) in players)
        {
            if (Has(id)) continue;
            if (slot >= 0 && slot < _seats.Length && _seats[slot] == 0)
            {
                _seats[slot] = id;
                changed = true;
            }
            else if (Add(id))
            {
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>
    /// The seat the next player to join will get, when the game gives them <paramref name="gameSlot"/> (the lowest free
    /// slotId; null when the game has none): that seat if it is empty here, else the lowest empty one.
    /// </summary>
    public int? NextFor(int? gameSlot)
    {
        if (gameSlot is not { } slot) return null;
        return slot >= 0 && slot < _seats.Length && _seats[slot] == 0 ? slot : NextEmpty ?? (_seats.Length < MaxSeats ? _seats.Length : null);
    }

    private bool Add(ulong id)
    {
        if (NextEmpty is not { } seat)
        {
            if (_seats.Length >= MaxSeats) return false;
            Array.Resize(ref _seats, _seats.Length + 1);
            seat = _seats.Length - 1;
        }
        _seats[seat] = id;
        return true;
    }

    /// <summary>
    /// Puts <paramref name="id"/> in <paramref name="seat"/>; whoever sat there takes <paramref name="id"/>'s old seat.
    /// False when the seat is out of range, <paramref name="id"/> has no seat, or it is already theirs.
    /// </summary>
    public bool Move(ulong id, int seat)
    {
        if (seat < 0 || seat >= _seats.Length || SeatOf(id) is not { } from || from == seat) return false;
        _seats[from] = _seats[seat];
        _seats[seat] = id;
        return true;
    }

    /// <summary>Gives <paramref name="a"/> and <paramref name="b"/> each other's seats.</summary>
    public bool Swap(ulong a, ulong b) => a != b && SeatOf(b) is { } seat && Move(a, seat);

    public SeatTable Copy() => new((ulong[])_seats.Clone());

    // ───────────────────────────── wire ─────────────────────────────

    /// <summary><c>sl.seats</c>: the Steam ids by seat, empty for an empty seat — "7656…,,7656…".</summary>
    public string Encode() => string.Join(",", _seats.Select(id => id == 0 ? "" : id.ToString(CultureInfo.InvariantCulture)));

    /// <summary>Longest <c>sl.seats</c> a reader looks at (8 × 20 digits and commas).</summary>
    public const int MaxEncodedChars = MaxSeats * 21;

    /// <summary>
    /// Reads <c>sl.seats</c> without trusting it: null for no value, too long a value, more than
    /// <see cref="MaxSeats"/> seats, an entry that is not a Steam id, or one id in two seats (the whole table is then
    /// unusable, and the reader falls back to the game's slotIds).
    /// </summary>
    public static SeatTable? Decode(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > MaxEncodedChars) return null;
        string[] parts = text.Split(',');
        if (parts.Length > MaxSeats) return null;
        var seats = new ulong[parts.Length];
        var seen = new HashSet<ulong>();
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length == 0) continue;
            if (!SeatWire.TryId(parts[i], out ulong id) || !seen.Add(id)) return null;
            seats[i] = id;
        }
        return new SeatTable(seats);
    }

    public override string ToString() =>
        "[" + string.Join(", ", _seats.Select((id, i) => $"{i + 1} " + (id == 0 ? "-" : "…" + (id % 10000).ToString("D4", CultureInfo.InvariantCulture)))) + "]";
}

/// <summary>A swap the host passed on (#122, <see cref="LobbyKeys.SeatOffers"/>): <see cref="From"/> asks <see cref="To"/> for their seat.</summary>
public sealed record SeatOffer(ulong From, ulong To, int Number);

/// <summary>A player's answer to a swap (<see cref="LobbyKeys.MemberSeatAnswer"/>).</summary>
public sealed record SeatAnswer(ulong From, int Number, bool Yes);

/// <summary>
/// The text of the seat keys (#122). Everything another player wrote is read with these, and anything odd is dropped.
/// </summary>
public static class SeatWire
{
    /// <summary>Highest request number (nine digits; a player asking every two seconds needs years to get there).</summary>
    public const int MaxNumber = 999_999_999;

    /// <summary>Most entries a reader takes from <see cref="LobbyKeys.SeatOffers"/>.</summary>
    public const int MaxOffers = SeatTable.MaxSeats;

    public static bool TryId(string text, out ulong id)
    {
        id = 0;
        return text.Length is > 0 and <= 20 && text.All(c => c is >= '0' and <= '9')
            && ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id != 0;
    }

    private static bool TryNumber(string text, out int n)
    {
        n = 0;
        return text.Length is > 0 and <= 9 && text.All(c => c is >= '0' and <= '9')
            && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out n) && n is > 0 and <= MaxNumber;
    }

    private static string N(long n) => n.ToString(CultureInfo.InvariantCulture);

    /// <summary><c>sl.sw</c>: "&lt;seat 0–7&gt;.&lt;number&gt;".</summary>
    public static string Want(int seat, int number) => N(seat) + "." + N(number);

    /// <summary>Reads <c>sl.sw</c>; null for anything but a seat 0–7 and a number 1–999999999.</summary>
    public static (int Seat, int Number)? ParseWant(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 12) return null;
        string[] f = text.Split('.');
        if (f.Length != 2 || f[0].Length != 1 || f[0][0] is < '0' or > '7' || !TryNumber(f[1], out int n)) return null;
        return (f[0][0] - '0', n);
    }

    /// <summary><c>sl.swa</c>: "&lt;asker's id&gt;.&lt;number&gt;.&lt;1 yes | 0 no&gt;".</summary>
    public static string Answer(SeatAnswer a) => a.From.ToString(CultureInfo.InvariantCulture) + "." + N(a.Number) + "." + (a.Yes ? "1" : "0");

    public static SeatAnswer? ParseAnswer(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 32) return null;
        string[] f = text.Split('.');
        if (f.Length != 3 || !TryId(f[0], out ulong from) || !TryNumber(f[1], out int n) || f[2] is not ("0" or "1")) return null;
        return new SeatAnswer(from, n, f[2] == "1");
    }

    /// <summary><c>sl.swap</c>: "&lt;from&gt;:&lt;to&gt;:&lt;number&gt;,…"; null when there are none (no key).</summary>
    public static string? Offers(IEnumerable<SeatOffer> offers)
    {
        List<string> parts = offers.Take(MaxOffers).Select(o => o.From.ToString(CultureInfo.InvariantCulture) + ":" + o.To.ToString(CultureInfo.InvariantCulture) + ":" + N(o.Number)).ToList();
        return parts.Count == 0 ? null : string.Join(",", parts);
    }

    /// <summary>Reads <c>sl.swap</c>: malformed entries, someone asking themself and a second offer to the same player are dropped.</summary>
    public static IReadOnlyList<SeatOffer> ParseOffers(string? text)
    {
        var list = new List<SeatOffer>();
        if (string.IsNullOrEmpty(text) || text.Length > MaxOffers * 52) return list;
        foreach (string entry in text.Split(','))
        {
            if (list.Count >= MaxOffers) break;
            string[] f = entry.Split(':');
            if (f.Length != 3 || !TryId(f[0], out ulong from) || !TryId(f[1], out ulong to) || from == to || !TryNumber(f[2], out int n)) continue;
            if (list.Any(o => o.To == to || o.From == from)) continue;
            list.Add(new SeatOffer(from, to, n));
        }
        return list;
    }
}
