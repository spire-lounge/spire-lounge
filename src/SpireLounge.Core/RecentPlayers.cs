using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>One person this player played a run with, as the "Recent Players" list shows it.</summary>
/// <param name="LastUnix">When the last run together started (Unix seconds, Steam server time).</param>
/// <param name="Runs">How many runs together this Lounge has seen (new and continued runs alike).</param>
public sealed record RecentPlayer(ulong SteamId, long LastUnix, int Runs);

/// <summary>One saved entry in the Lounge settings file. The Steam id is a string (see <see cref="BlockList"/>).</summary>
public sealed class RecentPlayerRecord
{
    public string? Id { get; set; }
    public long Last { get; set; }
    public int Runs { get; set; }
}

/// <summary>How long ago, in the largest whole unit: "just now", "5 minutes", "3 hours", "2 days".</summary>
public enum AgoUnit
{
    JustNow,
    Minutes,
    Hours,
    Days,
}

/// <summary>
/// The people this player played runs with (#27): recorded when a multiplayer run starts or continues, newest first,
/// kept in the Lounge settings (Steam id, when, how many runs). The room list marks their rooms and sorts them right
/// after friends' rooms; the "Recent Players" panel lists them. People hidden in the Lounge (#26) or blocked on Steam
/// are kept here but never shown (<see cref="Visible"/>), so showing a host again brings them back.
/// Not thread-safe: the game's main thread owns it.
/// </summary>
public sealed class RecentPlayers
{
    /// <summary>The settings file keeps at most this many; the longest ago go first.</summary>
    public const int Max = 100;

    // Newest first.
    private readonly List<RecentPlayer> _players = new();

    public RecentPlayers(IEnumerable<RecentPlayer>? saved = null)
    {
        foreach (RecentPlayer p in (saved ?? Enumerable.Empty<RecentPlayer>()).OrderByDescending(p => p.LastUnix))
        {
            if (p.SteamId == 0 || Contains(p.SteamId)) continue;
            if (_players.Count >= Max) break;
            _players.Add(p with { Runs = Math.Max(1, p.Runs) });
        }
    }

    /// <summary>Everyone, newest first, hidden and blocked people included.</summary>
    public IReadOnlyList<RecentPlayer> All => _players;

    public int Count => _players.Count;

    public bool Contains(ulong steamId) => steamId != 0 && _players.Any(p => p.SteamId == steamId);

    public RecentPlayer? Find(ulong steamId) => steamId == 0 ? null : _players.FirstOrDefault(p => p.SteamId == steamId);

    /// <summary>
    /// A run with <paramref name="players"/> started at <paramref name="nowUnix"/>: each of them (not
    /// <paramref name="me"/>, not id 0, once each) becomes the newest, one more run. Returns whether anything changed.
    /// </summary>
    public bool Record(IEnumerable<ulong> players, ulong me, long nowUnix)
    {
        var others = players.Where(id => id != 0 && id != me).Distinct().ToList();
        if (others.Count == 0) return false;
        // Insert in reverse so the first player of the run ends up first; all share the same time anyway.
        for (int i = others.Count - 1; i >= 0; i--)
        {
            ulong id = others[i];
            RecentPlayer? before = Find(id);
            _players.RemoveAll(p => p.SteamId == id);
            _players.Insert(0, new RecentPlayer(id, nowUnix, (before?.Runs ?? 0) + 1));
        }
        if (_players.Count > Max) _players.RemoveRange(Max, _players.Count - Max);
        return true;
    }

    /// <summary>Forgets <paramref name="steamId"/>. Returns whether they were in the list.</summary>
    public bool Remove(ulong steamId) => steamId != 0 && _players.RemoveAll(p => p.SteamId == steamId) > 0;

    /// <summary>The people to show, newest first: not hidden in the Lounge, not blocked on Steam.</summary>
    /// <param name="leftOut">Hidden or blocked; null means "nobody is".</param>
    public IReadOnlyList<RecentPlayer> Visible(Func<ulong, bool>? leftOut) =>
        leftOut == null ? _players.ToList() : _players.Where(p => !leftOut(p.SteamId)).ToList();

    // ───────────── time ─────────────

    /// <summary>"How long ago" for the list, in the largest whole unit. A clock that went backwards reads as just now.</summary>
    public static (AgoUnit Unit, long Count) Ago(long thenUnix, long nowUnix)
    {
        long s = Math.Max(0, nowUnix - thenUnix);
        if (s < 60) return (AgoUnit.JustNow, 0);
        if (s < 3600) return (AgoUnit.Minutes, s / 60);
        if (s < 86400) return (AgoUnit.Hours, s / 3600);
        return (AgoUnit.Days, s / 86400);
    }

    // ───────────── the settings file ─────────────

    /// <summary>The saved list as read from the settings file: entries without a Steam id are dropped.</summary>
    public static IReadOnlyList<RecentPlayer> Parse(IEnumerable<RecentPlayerRecord?>? saved)
    {
        var list = new List<RecentPlayer>();
        foreach (RecentPlayerRecord? r in saved ?? Enumerable.Empty<RecentPlayerRecord?>())
        {
            if (r == null) continue;
            IReadOnlyList<ulong> id = BlockList.Parse(new[] { r.Id });
            if (id.Count == 0 || list.Any(p => p.SteamId == id[0])) continue;
            list.Add(new RecentPlayer(id[0], Math.Max(0, r.Last), Math.Max(1, r.Runs)));
        }
        return list;
    }

    public static List<RecentPlayerRecord> Format(IEnumerable<RecentPlayer> players) =>
        players.Select(p => new RecentPlayerRecord
        {
            Id = p.SteamId.ToString(CultureInfo.InvariantCulture),
            Last = p.LastUnix,
            Runs = p.Runs,
        }).ToList();
}
