using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>How long a block lasts (design doc §7.2).</summary>
public enum BlockScope
{
    /// <summary>Until the game closes.</summary>
    Session,

    /// <summary>Until the player unblocks them; kept in the Lounge settings (Steam id, when, where).</summary>
    Always,
}

/// <summary>Where the player blocked someone. Saved as a number: never renumber, only add.</summary>
public enum BlockSource
{
    Unknown = 0,

    /// <summary>[Block This Person] in a room's detail (#26).</summary>
    RoomDetail = 1,

    /// <summary>[Block] on a chat line (#64).</summary>
    Chat = 2,

    /// <summary>[Send Away and Block] in the host's player list (#65).</summary>
    Kick = 3,

    /// <summary>Moved from the #26 "hidden hosts" list (before 0.24.0): when and where are not known.</summary>
    OldHiddenHosts = 4,

    /// <summary>The name menu in "Recent Players" (#72).</summary>
    RecentPlayers = 5,

    /// <summary>The name menu on the waiting room's player list (#72).</summary>
    Lobby = 6,

    /// <summary>The name menu on a player line of the hosting settings, without sending them away (#72).</summary>
    HostSettings = 7,
}

/// <summary>
/// One blocked person, as the "Blocked People" list shows it. <see cref="AtUnix"/> 0 = not known. (Their language and
/// country as last seen are kept apart, in <see cref="PeopleTags"/>, #77.)
/// </summary>
public sealed record BlockedPerson(ulong SteamId, BlockScope Scope, long AtUnix, BlockSource Source);

/// <summary>One saved entry in the Lounge settings file. The Steam id is a string (JSON readers that use doubles lose digits).</summary>
public sealed class BlockRecord
{
    public string? Id { get; set; }

    /// <summary>When (Unix seconds; 0 = not known).</summary>
    public long At { get; set; }

    public BlockSource From { get; set; }
}

/// <summary>
/// The Lounge's block list — "Blocked People" (#64: one list, the #26 "hidden hosts" widened to every
/// person, design doc §7.2). A blocked person's rooms leave the list and quick join's candidates
/// (<see cref="RoomList.Build"/>), and their chat lines are not shown (<see cref="Chat.ChatText.Sender"/>). People
/// blocked on Steam are left out everywhere too, but that is Steam's list (<see cref="SteamBlock"/>), not this one.
/// <para>#72: a blocked person can't join this player's rooms either (<see cref="BlockGate"/>), and the "Blocked People"
/// window lists them (<see cref="BlockedPeopleView"/>) with when and where they were blocked. Only Steam ids
/// and those facts are kept, never sent to anyone; names are looked up when shown. Newest first. Not thread-safe: the
/// game's main thread owns it.</para>
/// </summary>
public sealed class BlockList
{
    /// <summary>The settings file keeps at most this many; the oldest go first.</summary>
    public const int MaxAlways = 500;

    // Newest first.
    private readonly List<BlockedPerson> _people = new();

    public BlockList()
    {
    }

    /// <summary>A list of "always" blocks with nothing known about them but the id (tests, and the old #26 key).</summary>
    public BlockList(IEnumerable<ulong> always)
        : this(always.Select(id => new BlockRecord { Id = id.ToString(CultureInfo.InvariantCulture), From = BlockSource.Unknown }))
    {
    }

    /// <summary>The saved list (newest first). Entries that are not a Steam id, and repeats, are dropped.</summary>
    public BlockList(IEnumerable<BlockRecord?>? saved)
    {
        foreach (BlockRecord? r in saved ?? Enumerable.Empty<BlockRecord?>())
        {
            if (r == null || ParseId(r.Id) is not { } id || IsBlocked(id)) continue;
            if (_people.Count >= MaxAlways) break;
            BlockSource from = Enum.IsDefined(r.From) ? r.From : BlockSource.Unknown;
            _people.Add(new BlockedPerson(id, BlockScope.Always, Math.Max(0, r.At), from));
        }
    }

    /// <summary>Every blocked person, newest first.</summary>
    public IReadOnlyList<BlockedPerson> All => _people;

    public int Count => _people.Count;

    /// <summary>The ids of the "always" blocks, newest first.</summary>
    public IReadOnlyList<ulong> AlwaysIds => _people.Where(p => p.Scope == BlockScope.Always).Select(p => p.SteamId).ToList();

    /// <summary>What to save: the "always" blocks, newest first.</summary>
    public List<BlockRecord> Saved => _people.Where(p => p.Scope == BlockScope.Always)
        .Select(p => new BlockRecord { Id = p.SteamId.ToString(CultureInfo.InvariantCulture), At = p.AtUnix, From = p.Source })
        .ToList();

    public bool IsBlocked(ulong steamId) => steamId != 0 && _people.Any(p => p.SteamId == steamId);

    public BlockedPerson? Get(ulong steamId) => _people.FirstOrDefault(p => p.SteamId == steamId);

    public BlockScope? ScopeOf(ulong steamId) => Get(steamId)?.Scope;

    /// <summary>
    /// Blocks <paramref name="steamId"/> (or changes how long, which also makes it the newest, at <paramref name="atUnix"/>
    /// from <paramref name="source"/>). Returns whether the saved ("always") list changed. Id 0 (nobody known) is never blocked.
    /// </summary>
    public bool Block(ulong steamId, BlockScope scope, long atUnix, BlockSource source)
    {
        if (steamId == 0) return false;
        BlockScope? before = ScopeOf(steamId);
        _people.RemoveAll(p => p.SteamId == steamId);
        _people.Insert(0, new BlockedPerson(steamId, scope, Math.Max(0, atUnix), source));
        bool changed = before == BlockScope.Always || scope == BlockScope.Always;
        if (scope == BlockScope.Always) TrimAlways();
        return changed;
    }

    /// <summary>Unblocks <paramref name="steamId"/>. Returns whether the saved ("always") list changed.</summary>
    public bool Unblock(ulong steamId)
    {
        BlockScope? before = ScopeOf(steamId);
        _people.RemoveAll(p => p.SteamId == steamId);
        return before == BlockScope.Always;
    }

    private void TrimAlways()
    {
        int seen = 0;
        for (int i = 0; i < _people.Count; i++)
        {
            if (_people[i].Scope != BlockScope.Always) continue;
            if (++seen > MaxAlways) _people.RemoveAt(i--);
        }
    }

    // ───────────── the settings file ─────────────

    /// <summary>
    /// The saved list from the settings file: the <c>BlockedPeople</c> key, then the #26 key <c>HiddenHosts</c> (Steam ids
    /// only) that files from before 0.24.0 have — those become blocks "from the old hidden hosts", time unknown.
    /// The store then saves only the new key and drops the old one.
    /// </summary>
    public static BlockList Load(IEnumerable<BlockRecord?>? blocked, IEnumerable<string?>? oldHiddenHosts)
    {
        var records = new List<BlockRecord?>(blocked ?? Enumerable.Empty<BlockRecord?>());
        foreach (ulong id in Parse(oldHiddenHosts))
        {
            records.Add(new BlockRecord { Id = id.ToString(CultureInfo.InvariantCulture), At = 0, From = BlockSource.OldHiddenHosts });
        }
        return new BlockList(records);
    }

    /// <summary>Steam ids written as strings: anything that is not one is dropped, repeats too.</summary>
    public static IReadOnlyList<ulong> Parse(IEnumerable<string?>? saved)
    {
        var ids = new List<ulong>();
        foreach (string? s in saved ?? Enumerable.Empty<string?>())
        {
            if (ParseId(s) is { } id && !ids.Contains(id)) ids.Add(id);
        }
        return ids;
    }

    private static ulong? ParseId(string? s)
    {
        if (string.IsNullOrWhiteSpace(s) || s!.Trim().Length > 20) return null;
        if (!ulong.TryParse(s.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out ulong id) || id == 0) return null;
        return id;
    }

    public static List<string> Format(IEnumerable<ulong> ids) =>
        ids.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToList();
}
