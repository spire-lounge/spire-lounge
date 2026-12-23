using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>
/// The four kinds of host character rule (#30, research #23 §7). <see cref="CharacterRule.Unique"/> goes with any kind
/// but <see cref="Single"/> of a real character ("everyone random" takes it, #131).
/// </summary>
public enum CharacterRuleKind
{
    /// <summary>Everyone picks freely (the base game).</summary>
    Free = 0,

    /// <summary>
    /// Everyone plays <see cref="CharacterRule.Character"/>. The random character's id there means "everyone random"
    /// (#131): each player sits on random in the lobby, and the host draws each one's own real character when the run
    /// starts, from every character in the game (locked ones too, on purpose).
    /// </summary>
    Single,

    /// <summary>Seat N (the game's <c>slotId</c>, in joining order, host = seat 1) plays <see cref="CharacterRule.Seats"/>[N]; empty = free.</summary>
    Seats,

    /// <summary>Nobody plays the characters in <see cref="CharacterRule.Banned"/>.</summary>
    Banned,
}

/// <summary>
/// A host's character rule (#30): one model for "one character only", "fixed seats", "banned characters" and
/// "no duplicates". The host's Lounge enforces it on every player, vanilla ones too (design doc §4.6): a player whose
/// pick breaks it is turned back, and the list the run starts with is rewritten to fit it.
/// Characters are the game's <c>ModelId.Entry</c> strings ("IRONCLAD", …). Use <see cref="CharacterRules.Normalize"/>
/// before trusting a rule that came from a file or another program.
/// </summary>
public sealed record CharacterRule
{
    public CharacterRuleKind Kind { get; init; }

    /// <summary><see cref="CharacterRuleKind.Single"/>: the one character, or the random id for "everyone random" (#131).</summary>
    public string? Character { get; init; }

    /// <summary><see cref="CharacterRuleKind.Seats"/>: index = seat (slotId 0–3); null = free. May hold the random character's id.</summary>
    public IReadOnlyList<string?> Seats { get; init; } = Array.Empty<string?>();

    /// <summary><see cref="CharacterRuleKind.Banned"/>: characters nobody may play.</summary>
    public IReadOnlyList<string> Banned { get; init; } = Array.Empty<string>();

    /// <summary>No two players on the same character.</summary>
    public bool Unique { get; init; }

    public static CharacterRule Free { get; } = new();

    /// <summary>True when the rule changes nothing (the base game).</summary>
    public bool IsFree => Kind == CharacterRuleKind.Free && !Unique;

    public bool Equals(CharacterRule? other) =>
        other is not null && Kind == other.Kind && Character == other.Character && Unique == other.Unique
        && Seats.SequenceEqual(other.Seats) && Banned.SequenceEqual(other.Banned);

    public override int GetHashCode() => HashCode.Combine(Kind, Character, Unique, Seats.Count, Banned.Count);

    /// <summary>
    /// "Banned [IRONCLAD, SILENT] unique" — for logs and the autotest kit's <c>state</c> (#104: the record's own text
    /// wrote the lists as "System.String[]").
    /// </summary>
    public override string ToString()
    {
        string text = Kind switch
        {
            CharacterRuleKind.Single => "Single " + Character,
            CharacterRuleKind.Seats => "Seats [" + string.Join(", ", Seats.Select(s => s ?? "-")) + "]",
            CharacterRuleKind.Banned => "Banned [" + string.Join(", ", Banned) + "]",
            _ => "Free",
        };
        return Unique ? text + " unique" : text;
    }
}

/// <summary>
/// The characters a lobby knows: every playable character in the game's order (<c>ModelDb.AllCharacters</c>), the
/// random pick's id, and whether random can be picked in this lobby (not in custom runs: the game throws when a custom
/// lobby resolves a random character).
/// </summary>
public sealed record CharacterCatalog(IReadOnlyList<string> All, string RandomId, bool RandomSelectable)
{
    public bool IsKnown(string? id) => id != null && (All.Contains(id) || id == RandomId);
}

/// <summary>A player in a new-run lobby, as the rule sees them.</summary>
/// <param name="Id">Net id (Steam id).</param>
/// <param name="Seat">The game's slotId (0 = host).</param>
/// <param name="Character">Current pick; may be the random id.</param>
/// <param name="Unlocked">Characters this player has unlocked, or null when unknown (treated as all).</param>
public sealed record RulePlayer(ulong Id, int Seat, string Character, IReadOnlyCollection<string>? Unlocked = null)
{
    public bool HasUnlocked(string character) => Unlocked == null || Unlocked.Contains(character);
}

/// <summary>One correction: <see cref="Id"/> plays <see cref="Character"/> from now on.</summary>
public sealed record RuleChange(ulong Id, string From, string Character, bool Locked);

/// <summary>What the rule makes of a lobby: the changes to make, and whether "no duplicates" could not be kept.</summary>
public sealed record RulePlan(IReadOnlyList<RuleChange> Changes, bool UniqueBroken)
{
    public static RulePlan None { get; } = new(Array.Empty<RuleChange>(), false);
}

public static class CharacterRules
{
    /// <summary>The base game has four seats (slotId is written in 2 bits). Seats past these are free.</summary>
    public const int MaxSeats = 4;

    // ───────────────────────────── normalizing ─────────────────────────────

    /// <summary>
    /// The rule as this lobby can use it: unknown characters dropped, random only where it can be picked, at most
    /// <see cref="MaxSeats"/> seats, and a rule that says nothing turned into <see cref="CharacterRule.Free"/>.
    /// "One character" with "no duplicates" can't both hold with two players, so the latter is dropped there; "everyone
    /// random" keeps it (no two drawn alike, #131). Banning every character bans none.
    /// </summary>
    public static CharacterRule Normalize(CharacterRule? rule, CharacterCatalog catalog)
    {
        if (rule == null) return CharacterRule.Free;
        bool unique = rule.Unique;
        switch (rule.Kind)
        {
            case CharacterRuleKind.Single:
                if (rule.Character != null && catalog.All.Contains(rule.Character))
                {
                    return new CharacterRule { Kind = CharacterRuleKind.Single, Character = rule.Character };
                }
                if (rule.Character == catalog.RandomId && catalog.RandomSelectable)
                {
                    return new CharacterRule { Kind = CharacterRuleKind.Single, Character = catalog.RandomId, Unique = unique };
                }
                break;

            case CharacterRuleKind.Seats:
                var seats = new string?[MaxSeats];
                bool any = false;
                for (int i = 0; i < MaxSeats && i < (rule.Seats?.Count ?? 0); i++)
                {
                    string? s = rule.Seats![i];
                    if (s == null || !catalog.IsKnown(s)) continue;
                    if (s == catalog.RandomId && !catalog.RandomSelectable) continue;
                    seats[i] = s;
                    any = true;
                }
                if (any) return new CharacterRule { Kind = CharacterRuleKind.Seats, Seats = seats, Unique = unique };
                break;

            case CharacterRuleKind.Banned:
                var banned = catalog.All.Where(c => rule.Banned?.Contains(c) == true).ToList();
                if (banned.Count > 0 && banned.Count < catalog.All.Count)
                {
                    return new CharacterRule { Kind = CharacterRuleKind.Banned, Banned = banned, Unique = unique };
                }
                break;
        }
        return unique ? new CharacterRule { Unique = true } : CharacterRule.Free;
    }

    // ───────────────────────────── checking ─────────────────────────────

    /// <summary>The seat's fixed character (maybe random), or null when the seat is free. Fixed seats only.</summary>
    public static string? FixedFor(CharacterRule rule, int seat) =>
        rule.Kind == CharacterRuleKind.Seats && seat >= 0 && seat < rule.Seats.Count ? rule.Seats[seat] : null;

    /// <summary>"One character only" on random (#131): everyone sits on random; the host draws each one's character at the start.</summary>
    public static bool IsEveryoneRandom(CharacterRule rule, CharacterCatalog catalog) =>
        rule.Kind == CharacterRuleKind.Single && rule.Character == catalog.RandomId;

    /// <summary>
    /// The one pick the seat may hold in the lobby: a fixed seat's character, random for "everyone random" (#131), or
    /// null when the seat has a choice.
    /// </summary>
    public static string? ForcedFor(CharacterRule rule, int seat, CharacterCatalog catalog) =>
        IsEveryoneRandom(rule, catalog) ? catalog.RandomId : FixedFor(rule, seat);

    /// <summary>The real characters the seat may play (for a random pick: may be drawn), in the game's order.</summary>
    public static IReadOnlyList<string> AllowedFor(CharacterRule rule, int seat, CharacterCatalog catalog)
    {
        switch (rule.Kind)
        {
            case CharacterRuleKind.Single:
                return IsEveryoneRandom(rule, catalog) ? catalog.All : new[] { rule.Character! };
            case CharacterRuleKind.Banned:
                return catalog.All.Where(c => !rule.Banned.Contains(c)).ToList();
            case CharacterRuleKind.Seats:
                string? fixedChar = FixedFor(rule, seat);
                if (fixedChar != null && fixedChar != catalog.RandomId) return new[] { fixedChar };
                return catalog.All;
            default:
                return catalog.All;
        }
    }

    /// <summary>
    /// May the seat pick random? Where it may, and the seat is not free of the rule (banned characters, no
    /// duplicates), the host turns the random pick into an allowed character when the run starts.
    /// </summary>
    public static bool RandomAllowed(CharacterRule rule, int seat, CharacterCatalog catalog)
    {
        if (!catalog.RandomSelectable) return false;
        if (rule.Kind == CharacterRuleKind.Single) return IsEveryoneRandom(rule, catalog);
        string? fixedChar = FixedFor(rule, seat);
        return fixedChar == null || fixedChar == catalog.RandomId;
    }

    /// <summary>
    /// Is <paramref name="character"/> fine for <paramref name="seat"/> while the others play <paramref name="taken"/>?
    /// A fixed seat takes only its character (random only for a random seat); "everyone random" takes only random.
    /// </summary>
    public static bool Allows(CharacterRule rule, int seat, string character, IEnumerable<string> taken, CharacterCatalog catalog)
    {
        string? fixedChar = ForcedFor(rule, seat, catalog);
        if (fixedChar != null) return character == fixedChar;
        if (character == catalog.RandomId) return RandomAllowed(rule, seat, catalog);
        if (!AllowedFor(rule, seat, catalog).Contains(character)) return false;
        return !rule.Unique || !taken.Contains(character);
    }

    /// <summary>
    /// The corrections that bring a lobby within the rule. Fixed seats come first (a fixed seat always wins), then
    /// the others by seat, and the player who changed last (<paramref name="lastChanged"/>) last: so their new pick is
    /// what gets turned back, never someone who was already fine. A turned-back player gets their current pick if it
    /// fits, otherwise the first allowed character nobody else plays, one they unlocked if there is one, else a
    /// locked one (the host enforces locked characters too, #30 decision 3).
    /// </summary>
    public static RulePlan Resolve(CharacterRule rule, IReadOnlyList<RulePlayer> players, CharacterCatalog catalog, ulong? lastChanged = null)
    {
        if (rule.IsFree || players.Count == 0) return RulePlan.None;

        IEnumerable<RulePlayer> ordered = players
            .OrderBy(p => ForcedFor(rule, p.Seat, catalog) != null ? 0 : 1)
            .ThenBy(p => lastChanged.HasValue && p.Id == lastChanged.Value ? 1 : 0)
            .ThenBy(p => p.Seat);

        var taken = new List<string>();
        var changes = new List<RuleChange>();
        bool broken = false;
        foreach (RulePlayer p in ordered)
        {
            string target;
            if (ForcedFor(rule, p.Seat, catalog) is { } fixedChar)
            {
                target = fixedChar;
            }
            else if (Allows(rule, p.Seat, p.Character, taken, catalog))
            {
                target = p.Character;
            }
            else
            {
                (target, bool ok) = Pick(rule, p, taken, catalog, rng: null);
                broken |= !ok;
            }
            if (target != catalog.RandomId) taken.Add(target);
            if (target != p.Character) changes.Add(new RuleChange(p.Id, p.Character, target, target != catalog.RandomId && !p.HasUnlocked(target)));
        }
        return new RulePlan(changes, broken);
    }

    /// <summary>
    /// The list the run starts with (the host sends it to everyone in <c>LobbyBeginRunMessage</c>): <see cref="Resolve"/>,
    /// then every random pick the rule constrains (banned characters, no duplicates, or a custom run, where the game
    /// can't resolve random) is turned into an allowed character here, with <paramref name="rng"/> (n → 0..n-1).
    /// A random pick the rule doesn't touch is left for the game to resolve (it plays its random animation).
    /// "Everyone random" (#131) is always drawn here, from every character, locked ones included (on
    /// purpose): the game's own draw takes only what each player unlocked, and leaning on it would tie the rule to
    /// the game's random button, which some accounts have locked.
    /// </summary>
    public static RulePlan ResolveForStart(CharacterRule rule, IReadOnlyList<RulePlayer> players, CharacterCatalog catalog, Func<int, int> rng)
    {
        RulePlan plan = Resolve(rule, players, catalog);
        if (players.Count == 0) return plan;

        var final = players.ToDictionary(p => p.Id, p => p.Character);
        foreach (RuleChange c in plan.Changes) final[c.Id] = c.Character;

        var changes = plan.Changes.ToDictionary(c => c.Id);
        var taken = final.Values.Where(c => c != catalog.RandomId).ToList();
        bool broken = plan.UniqueBroken;
        foreach (RulePlayer p in players.OrderBy(p => p.Seat))
        {
            if (final[p.Id] != catalog.RandomId) continue;
            bool constrained = !catalog.RandomSelectable || rule.Unique || IsEveryoneRandom(rule, catalog)
                || AllowedFor(rule, p.Seat, catalog).Count < catalog.All.Count;
            if (!constrained) continue;
            (string target, bool ok) = Pick(rule, p, taken, catalog, rng);
            broken |= !ok;
            taken.Add(target);
            final[p.Id] = target;
            changes[p.Id] = new RuleChange(p.Id, p.Character, target, !p.HasUnlocked(target));
        }
        return new RulePlan(players.Where(p => changes.ContainsKey(p.Id)).Select(p => changes[p.Id]).ToList(), broken);
    }

    /// <summary>
    /// An allowed real character for a player who must change: nobody else's (with no duplicates), unlocked by them
    /// if possible (not for "everyone random", #131: every character is in its draw); the first in the game's order,
    /// or a random one with <paramref name="rng"/>. ok = false when no duplicates can't be kept (more players than
    /// allowed characters): then a duplicate is picked.
    /// </summary>
    private static (string Character, bool Ok) Pick(CharacterRule rule, RulePlayer p, List<string> taken, CharacterCatalog catalog, Func<int, int>? rng)
    {
        IReadOnlyList<string> allowed = AllowedFor(rule, p.Seat, catalog);
        List<string> free = rule.Unique ? allowed.Where(c => !taken.Contains(c)).ToList() : allowed.ToList();
        bool ok = free.Count > 0;
        if (!ok) free = allowed.ToList();
        List<string> unlocked = IsEveryoneRandom(rule, catalog) ? free : free.Where(p.HasUnlocked).ToList();
        List<string> pool = unlocked.Count > 0 ? unlocked : free;
        if (rng != null) return (pool[Math.Clamp(rng(pool.Count), 0, pool.Count - 1)], ok);
        return (pool[0], ok); // the first: easy to predict while the lobby is open
    }
}
