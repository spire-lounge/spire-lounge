using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>Which character rules a quick join looks for (#25).</summary>
public enum CharacterCondition
{
    /// <summary>Any room, rule or not.</summary>
    Any = 0,

    /// <summary>Rooms where everyone picks freely (no <c>sl.rule</c>).</summary>
    NoRule,

    /// <summary>"One character only" rooms whose character is one of <see cref="MatchConditions.Characters"/>.</summary>
    OnlyCharacter,

    /// <summary>"Everyone random" rooms (#131): each player gets their own random character.</summary>
    AllRandom,
}

/// <summary>
/// What the player looks for with [Quick Join] (#25): the same conditions as when hosting a room.
/// Kinds combine with AND; inside a kind, the values combine with OR. A kind left empty means "any".
/// </summary>
public sealed record MatchConditions
{
    /// <summary>Game modes to accept; empty = any.</summary>
    public IReadOnlyList<RoomGameMode> Modes { get; init; } = Array.Empty<RoomGameMode>();

    /// <summary>Lowest ascension to accept (0 = no lower bound).</summary>
    public int MinAscension { get; init; }

    /// <summary>Highest ascension to accept; null = up to what this player has unlocked.</summary>
    public int? MaxAscension { get; init; }

    public CharacterCondition CharacterRule { get; init; }

    /// <summary>With <see cref="CharacterCondition.OnlyCharacter"/>: the characters (game ids); empty = any one-character room.</summary>
    public IReadOnlyList<string> Characters { get; init; } = Array.Empty<string>();

    /// <summary>
    /// The host's game language (#71, <see cref="RoomInfo.HostLanguage"/>): codes the game uses ("kor", "eng"); empty =
    /// any. A room whose host published no language fits only "any".
    /// </summary>
    public IReadOnlyList<string> Languages { get; init; } = Array.Empty<string>();

    /// <summary>Also rooms that need Match Mods (⟳, a restart): picking one opens its detail instead of joining.</summary>
    public bool IncludeModSync { get; init; }

    public static MatchConditions Any { get; } = new();

    /// <summary>True when nothing narrows the search.</summary>
    public bool IsAny => Modes.Count == 0 && MinAscension <= 0 && MaxAscension == null && CharacterRule == CharacterCondition.Any && Languages.Count == 0;

    public bool Equals(MatchConditions? other) =>
        other is not null && Modes.SequenceEqual(other.Modes) && MinAscension == other.MinAscension && MaxAscension == other.MaxAscension
        && CharacterRule == other.CharacterRule && Characters.SequenceEqual(other.Characters) && Languages.SequenceEqual(other.Languages) && IncludeModSync == other.IncludeModSync;

    public override int GetHashCode() => HashCode.Combine(Modes.Count, MinAscension, MaxAscension, CharacterRule, Characters.Count, Languages.Count, IncludeModSync);
}

/// <summary>
/// Whether a room fits <see cref="MatchConditions"/> (#25). Reads only what the room publishes (<c>sl.gm</c>,
/// <c>sl.asc</c>, <c>sl.rule</c>, the host's entry in <c>sl.pl</c>), so it is the same for every player.
/// </summary>
public static class RoomMatch
{
    /// <summary>The game's highest ascension (it stops raising the multiplayer unlock at 10).</summary>
    public const int MaxAscension = 10;

    private static readonly RoomGameMode[] KnownModes = { RoomGameMode.Standard, RoomGameMode.Custom, RoomGameMode.Daily, RoomGameMode.Blitz, RoomGameMode.Dread };

    public static bool Matches(RoomInfo room, MatchConditions c)
    {
        if (c.Modes.Count > 0 && !c.Modes.Contains(room.Mode)) return false;
        if (room.Ascension < c.MinAscension) return false;
        if (c.MaxAscension is int max && room.Ascension > max) return false;
        if (!LanguageFits(room, c)) return false;
        return c.CharacterRule switch
        {
            CharacterCondition.NoRule => room.CharacterRule == null,
            CharacterCondition.OnlyCharacter => SingleCharacter(room.CharacterRule) is { } one
                && (c.Characters.Count == 0 || c.Characters.Contains(one, StringComparer.Ordinal)),
            CharacterCondition.AllRandom => room.CharacterRule is { Known: true, AllRandom: true },
            _ => true,
        };
    }

    /// <summary>
    /// The host's language is one asked for (#71, OR inside the kind); any language when none is asked for. A room
    /// whose host published none (older Lounge) fits only "any": nothing says it speaks the language.
    /// </summary>
    public static bool LanguageFits(RoomInfo room, MatchConditions c) =>
        c.Languages.Count == 0 || room.HostLanguage is { } lang && c.Languages.Contains(lang, StringComparer.Ordinal);

    /// <summary>The character of a "one character only" rule as <c>sl.rule</c> carries it; null for any other rule or none.</summary>
    public static string? SingleCharacter(CharacterRuleWire? wire) =>
        wire is { Known: true, Seats: null, Allowed: { Count: 1 } allowed } ? allowed[0] : null;

    /// <summary>
    /// Conditions as this build and this player can use them (a remembered file may be old or edited): known modes
    /// once each in a fixed order, the game's languages once each in the game's order (#71; codes it doesn't have are
    /// dropped: the window can't show them), ascension within 0–<paramref name="myMaxAscension"/> with min ≤ max (a max at the
    /// top means "no upper bound"), characters once each, and none kept unless the condition is "one character".
    /// </summary>
    public static MatchConditions Normalize(MatchConditions? c, int myMaxAscension)
    {
        if (c == null) return MatchConditions.Any;
        int top = Math.Clamp(myMaxAscension, 0, MaxAscension);
        int min = Math.Clamp(c.MinAscension, 0, top);
        int? max = c.MaxAscension is int m ? Math.Clamp(m, min, top) : null;
        if (max == top) max = null;
        CharacterCondition rule = Enum.IsDefined(c.CharacterRule) ? c.CharacterRule : CharacterCondition.Any;
        IReadOnlyList<string> chars = rule == CharacterCondition.OnlyCharacter
            ? (c.Characters ?? Array.Empty<string>()).Where(s => !string.IsNullOrEmpty(s)).Distinct(StringComparer.Ordinal).ToList()
            : Array.Empty<string>();
        return new MatchConditions
        {
            Modes = KnownModes.Where(k => (c.Modes ?? Array.Empty<RoomGameMode>()).Contains(k)).ToList(),
            MinAscension = min,
            MaxAscension = max,
            CharacterRule = rule,
            Characters = chars,
            Languages = MemberLanguages.Known.Where(k => (c.Languages ?? Array.Empty<string>()).Contains(k, StringComparer.Ordinal)).ToList(),
            IncludeModSync = c.IncludeModSync,
        };
    }

    /// <summary>
    /// The ascension a room hosted "with these conditions" opens at: the player's last choice when it fits the range,
    /// else the nearest bound, never above what they unlocked.
    /// </summary>
    public static int HostAscension(MatchConditions c, int preferred, int myMaxAscension)
    {
        int top = Math.Clamp(myMaxAscension, 0, MaxAscension);
        int lo = Math.Clamp(c.MinAscension, 0, top);
        int hi = Math.Clamp(c.MaxAscension ?? top, lo, top);
        return Math.Clamp(preferred, lo, hi);
    }

    /// <summary>The one game mode a room hosted "with these conditions" opens in; null when several or any (the player chooses).</summary>
    public static RoomGameMode? HostMode(MatchConditions c) => c.Modes.Count == 1 ? c.Modes[0] : null;

    /// <summary>
    /// The rule a room hosted "with these conditions" starts with: the first character asked for, "everyone random"
    /// (#131, the game's random id <paramref name="randomId"/>), or none.
    /// </summary>
    public static CharacterRule? HostRule(MatchConditions c, string randomId) => c.CharacterRule switch
    {
        CharacterCondition.OnlyCharacter when c.Characters.Count > 0 => new CharacterRule { Kind = CharacterRuleKind.Single, Character = c.Characters[0] },
        CharacterCondition.AllRandom => new CharacterRule { Kind = CharacterRuleKind.Single, Character = randomId },
        _ => null,
    };
}

/// <summary>
/// What [Quick Join] found (#25): the room to go to, how many fit, and what kept other fitting rooms out, so the
/// "no room" question can say what the player could still do.
/// </summary>
/// <param name="Room">The room picked; null when none fits.</param>
/// <param name="Candidates">Rooms that fit (the "N rooms match" line), the one picked included.</param>
/// <param name="NeedsModSync">⟳ rooms that fit but were left out (Match Mods not included).</param>
/// <param name="TooFar">Rooms that fit but whose ping is over <see cref="QuickJoin.MaxPingMs"/>.</param>
/// <param name="TooHigh">Rooms that fit but play a higher ascension than this player has unlocked.</param>
/// <param name="RecentlyFailed">Rooms that fit but a join into them just failed.</param>
public sealed record QuickJoinPick(RoomEntry? Room, int Candidates, int NeedsModSync = 0, int TooFar = 0, int TooHigh = 0, int RecentlyFailed = 0);

/// <summary>Every room that fits (<see cref="QuickJoin.Fitting"/>); the counts are those of <see cref="QuickJoinPick"/>.</summary>
/// <param name="Joinable">✔ rooms, in the list's order.</param>
/// <param name="Syncable">⟳ rooms with a free seat, in the list's order; only when the conditions include Match Mods or the rooms are taken as listed.</param>
public sealed record QuickJoinRooms(
    IReadOnlyList<RoomEntry> Joinable, IReadOnlyList<RoomEntry> Syncable, int NeedsModSync, int TooFar, int TooHigh, int RecentlyFailed)
{
    public int Count => Joinable.Count + Syncable.Count;
}

/// <summary>
/// [Quick Join] (#25, design doc §3.2): a random room among the best that fit the player's conditions.
/// <para>A candidate is a Lounge-public room (<c>sl.listed=1</c>: not a friend's friends-only room, nor a code-only
/// room) whose host allows random matching (<see cref="RoomInfo.AllowsRandomMatch"/>), a new-run lobby (a saved run's
/// lobby only takes that run's players) that fits
/// <see cref="MatchConditions"/> and that this player can join as is: ✔ (<see cref="JoinVerdict.Joinable"/>: same
/// game version, mods and content, a free seat, a character rule this player can play, not their own room), or ⟳
/// with a free seat when the conditions include Match Mods. Left out: friends' rooms without Lounge data (no
/// verdict), rooms over the ping cap, rooms above this player's unlocked ascension (✖
/// <see cref="JoinVerdict.AscensionLocked"/>: the game would lower the room's ascension for everyone; a room whose host
/// takes lower unlocks is ✔ and stays a candidate, its own ascension compared with the range, #58), rooms that just failed, and whatever the caller excludes (blocked hosts, #26).</para>
/// <para>Order: ✔ before ⟳, then the list's order (friends' rooms, then rooms of people this player played with,
/// then lower ping, unknown last). For the
/// "random" in random matching, the first room is drawn among the leading rooms of the same kind whose ping is within
/// <see cref="SimilarPingMs"/> of the best: they are as good as each other, and several players pressing at once
/// then spread out instead of racing for the same last seat.</para>
/// </summary>
public static class QuickJoin
{
    /// <summary>
    /// The ping cap. The game's turns don't need a fast line, so the cap only keeps out rooms across the world
    /// (the list paints anything over 120 ms red, but such rooms still play fine). Unknown ping is no reason to skip.
    /// </summary>
    public const int MaxPingMs = 200;

    /// <summary>Rooms this close in ping to the best one count as equally good (the draw).</summary>
    public const int SimilarPingMs = 30;

    /// <param name="rows">The list as shown (already filtered and sorted by <see cref="RoomList.Build"/>).</param>
    /// <param name="conditions">What the player looks for (normalized).</param>
    /// <param name="recentlyFailed">Lobbies to skip for now because joining them just failed (<see cref="QuickJoinMemory"/>).</param>
    /// <param name="exclude">Any other room to leave out (e.g. a blocked host, #26).</param>
    /// <param name="draw">Picks an index below the given count (tests pass a fixed one); null = <see cref="Random.Shared"/>.</param>
    public static QuickJoinPick Pick(
        IEnumerable<RoomEntry> rows,
        MatchConditions conditions,
        Func<ulong, bool>? recentlyFailed = null,
        Func<RoomEntry, bool>? exclude = null,
        Func<int, int>? draw = null)
    {
        QuickJoinRooms found = Fitting(rows, conditions, recentlyFailed, exclude);
        IReadOnlyList<RoomEntry> best = found.Joinable.Count > 0 ? found.Joinable : found.Syncable;
        RoomEntry? room = best.Count == 0 ? null : best[DrawIndex(best, draw)];
        return new QuickJoinPick(room, found.Count, found.NeedsModSync, found.TooFar, found.TooHigh, found.RecentlyFailed);
    }

    /// <summary>Every candidate among <paramref name="rows"/>, in the list's order, and how many fitting rooms were left out.</summary>
    /// <param name="asListed">
    /// Whatever of the list this player could join: also friends' rooms that are not public, rooms whose host turned random
    /// matching off, rooms that need Match Mods, and rooms over the ping cap — those after the nearer ones of their kind.
    /// For a player who is told of the room and then chooses it (#199), not for one who is sent there.
    /// </param>
    public static QuickJoinRooms Fitting(
        IEnumerable<RoomEntry> rows,
        MatchConditions conditions,
        Func<ulong, bool>? recentlyFailed = null,
        Func<RoomEntry, bool>? exclude = null,
        bool asListed = false)
    {
        int sync = 0, far = 0, high = 0, failed = 0;
        var joinable = new List<RoomEntry>();
        var syncable = new List<RoomEntry>();
        var farJoinable = new List<RoomEntry>(); // asListed only
        var farSyncable = new List<RoomEntry>();
        foreach (RoomEntry e in rows)
        {
            RoomInfo r = e.Room;
            if (r.Stage != RoomStage.Lobby || (!asListed && !(r.Listed && r.AllowsRandomMatch))) continue;
            bool ok = e.Check.Verdict == JoinVerdict.Joinable;
            bool needsSync = e.Check.Verdict == JoinVerdict.NeedsModSync && r.FreeSlots > 0;
            bool locked = e.Check.Verdict == JoinVerdict.AscensionLocked;
            if (!ok && !needsSync && !locked) continue;
            if (!RoomMatch.Matches(r, conditions)) continue;
            if (exclude != null && exclude(e)) continue;
            if (locked)
            {
                high++;
                continue;
            }
            bool tooFar = IsFar(e.PingMs);
            if (tooFar && !asListed)
            {
                far++;
                continue;
            }
            if (needsSync && !conditions.IncludeModSync && !asListed)
            {
                sync++;
                continue;
            }
            if (recentlyFailed != null && recentlyFailed(r.LobbyId))
            {
                failed++;
                continue;
            }
            (tooFar ? ok ? farJoinable : farSyncable : ok ? joinable : syncable).Add(e);
        }

        joinable.AddRange(farJoinable);
        syncable.AddRange(farSyncable);
        return new QuickJoinRooms(joinable, syncable, sync, far, high, failed);
    }

    /// <summary>Over <see cref="MaxPingMs"/>. An unknown ping is not.</summary>
    public static bool IsFar(int? pingMs) => pingMs > MaxPingMs;

    /// <summary>
    /// The leading rooms as good as the first (same friend and "played with" marks, #24 · #27, ping within
    /// <see cref="SimilarPingMs"/>), one drawn.
    /// </summary>
    private static int DrawIndex(IReadOnlyList<RoomEntry> rooms, Func<int, int>? draw)
    {
        RoomEntry first = rooms[0];
        bool friend = FriendRooms.HasFriend(first);
        int tied = 1;
        while (tied < rooms.Count)
        {
            RoomEntry e = rooms[tied];
            if (FriendRooms.HasFriend(e) != friend || e.HostIsRecent != first.HostIsRecent) break;
            bool similar = first.PingMs is int a ? e.PingMs is int b && b - a <= SimilarPingMs : e.PingMs == null;
            if (!similar) break;
            tied++;
        }
        if (tied == 1) return 0;
        int i = draw?.Invoke(tied) ?? Random.Shared.Next(tied);
        return Math.Clamp(i, 0, tied - 1);
    }
}

/// <summary>
/// Lobbies a quick join could not get into (#25). The game already showed why (its own error popup), so the next
/// [Find] tries another room instead of the same one again; after <see cref="ForgetAfterSeconds"/> the lobby is a
/// candidate again (a full room may have a free seat by then). Kept for the game session only.
/// </summary>
public sealed class QuickJoinMemory
{
    public const double ForgetAfterSeconds = 300;

    private readonly Dictionary<ulong, double> _failedAt = new();

    public void Failed(ulong lobbyId, double nowSeconds) => _failedAt[lobbyId] = nowSeconds;

    public bool IsRecentFailure(ulong lobbyId, double nowSeconds)
    {
        if (!_failedAt.TryGetValue(lobbyId, out double at)) return false;
        if (nowSeconds >= at && nowSeconds - at < ForgetAfterSeconds) return true;
        _failedAt.Remove(lobbyId);
        return false;
    }
}
