using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>
/// The characters this player's game has and which of them they have unlocked: what a room's character rule is
/// checked against before joining (#31). <see cref="All"/> is the game's order (<c>ModelDb.AllCharacters</c>).
/// </summary>
public sealed record CharacterUnlocks(IReadOnlyList<string> All, string RandomId, IReadOnlyCollection<string> Unlocked)
{
    public bool HasUnlocked(string character) =>
        character == RandomId ? All.All(Unlocked.Contains) : Unlocked.Contains(character);
}

/// <summary>Why a room's character rule keeps this player out (#31). <see cref="None"/>: it doesn't.</summary>
public enum RuleBlock
{
    None = 0,

    /// <summary>"One character only", and this player hasn't unlocked it.</summary>
    Single,

    /// <summary>The seat this player would take is fixed to a character they haven't unlocked.</summary>
    Seat,

    /// <summary>The seat this player would take is fixed to random, which needs every character unlocked (as in the game).</summary>
    SeatRandom,

    /// <summary>Banned characters: this player has unlocked none of the ones left.</summary>
    Allowed,

    /// <summary>No duplicates: every allowed character nobody plays yet is one this player hasn't unlocked.</summary>
    Taken,
}

/// <summary>
/// What a room's character rule means for this player before joining (#31).
/// <paramref name="Rule"/> is the rule in this player's characters; null when the room has no rule this build can read
/// (<see cref="HasRule"/> tells "no rule" from "a rule this build can't read").
/// <paramref name="Seat"/> is the seat (slotId) this player would most likely get. <paramref name="Characters"/> are
/// the characters behind a block: the one they lack, or the allowed ones.
/// </summary>
public sealed record RuleJoinCheck(bool HasRule, CharacterRule? Rule, int Seat, RuleBlock Block, IReadOnlyList<string> Characters)
{
    public static RuleJoinCheck NoRule { get; } = new(false, CharacterRule.Free, 0, RuleBlock.None, Array.Empty<string>());

    public bool Blocks => Block != RuleBlock.None;

    /// <summary>The room has a rule, but in a format this build can't read: shown as "the host has a character rule", never blocks.</summary>
    public bool Unknown => HasRule && Rule == null;
}

/// <summary>
/// Checks a room's character rule (<c>sl.rule</c>) against this player's unlocked characters before joining (#31):
/// a Lounge player who hasn't unlocked the character can't join. The host enforces the
/// rule on locked characters too (#30), so this check is what keeps a Lounge player from starting a run with a
/// character they never unlocked. It only ever blocks on what it knows: a rule it can't read, a character this game
/// doesn't have, or unknown unlocks never block (the host's rule holds anyway).
///
/// <para><b>Which seat.</b> Before joining nobody can know the seat for sure: the game gives a joining player the lowest
/// free slotId, and others may join or leave meanwhile. The check takes the room's <see cref="RoomInfo.NextSeat"/>
/// (the host writes its lowest free slot, 0.11.0) and, from an older host, the member count (right as long as nobody
/// left). A fixed seat is judged for that one seat only; the detail says it is an expectation.</para>
///
/// <para><b>No duplicates</b> mirrors the host's correction (<see cref="CharacterRules.Resolve"/>): a newcomer keeps an
/// unlocked allowed character nobody plays, and when every allowed character is taken, the host lets a duplicate
/// through (an unlocked one). So it blocks only when some allowed character is free but none of the free ones is
/// unlocked: the host would then put this player on a locked one.</para>
/// </summary>
public static class CharacterRuleJoin
{
    /// <summary>The rule can be in force: a new standard, custom or Blitz run (never daily or Dread, never a saved run; #124).</summary>
    public static bool Applies(RoomInfo room) =>
        room.HasLoungeData && !room.NeedsNewerLounge && room.Stage == RoomStage.Lobby
        && RoomModes.RuleApplies(room.Mode, room.CustomMode);

    /// <summary>This player's characters as a lobby of the room's kind sees them (random only in standard and Blitz runs).</summary>
    public static CharacterCatalog Catalog(RoomInfo room, CharacterUnlocks me) =>
        new(me.All, me.RandomId, RoomModes.RandomSelectable(room.Mode));

    /// <summary>The seat this player would most likely take (slotId, 0 = host).</summary>
    public static int ExpectedSeat(RoomInfo room) =>
        room.NextSeat is { } s && s >= 0 ? s : Math.Clamp(room.Members, 1, 99);

    /// <summary>The room's rule, read for display and judging. <paramref name="me"/> null: no characters known (no rule shown).</summary>
    public static RuleJoinCheck Check(RoomInfo room, CharacterUnlocks? me)
    {
        if (!Applies(room) || room.CharacterRule == null || me == null) return RuleJoinCheck.NoRule;
        CharacterCatalog catalog = Catalog(room, me);
        int seat = ExpectedSeat(room);
        CharacterRule? rule = CharacterRuleCodec.ToRule(room.CharacterRule, catalog);
        if (rule == null) return new RuleJoinCheck(true, null, seat, RuleBlock.None, Array.Empty<string>());
        if (rule.IsFree)
        {
            // A rule made only of characters this game doesn't know (a mod's): nothing to judge.
            return new RuleJoinCheck(true, rule, seat, RuleBlock.None, Array.Empty<string>());
        }
        (RuleBlock block, IReadOnlyList<string> chars) = Judge(rule, seat, catalog, me, room.Characters);
        return new RuleJoinCheck(true, rule, seat, block, chars);
    }

    private static (RuleBlock, IReadOnlyList<string>) Judge(CharacterRule rule, int seat, CharacterCatalog catalog, CharacterUnlocks me, IReadOnlyList<string> others)
    {
        var none = (RuleBlock.None, (IReadOnlyList<string>)Array.Empty<string>());
        // "Everyone random" (#131): the host draws from every character, locked ones too, and
        // nobody knows before the start who gets what, so unlocks keep no one out (unlike a seat fixed to random).
        if (CharacterRules.IsEveryoneRandom(rule, catalog)) return none;
        if (CharacterRules.FixedFor(rule, seat) is { } fixedChar)
        {
            if (fixedChar == catalog.RandomId) return me.HasUnlocked(fixedChar) ? none : (RuleBlock.SeatRandom, Array.Empty<string>());
            return me.HasUnlocked(fixedChar) ? none : (RuleBlock.Seat, new[] { fixedChar });
        }

        IReadOnlyList<string> allowed = CharacterRules.AllowedFor(rule, seat, catalog);
        List<string> unlocked = allowed.Where(me.HasUnlocked).ToList();
        if (unlocked.Count == 0)
        {
            return (rule.Kind == CharacterRuleKind.Single ? RuleBlock.Single : RuleBlock.Allowed, allowed);
        }
        if (rule.Unique)
        {
            List<string> free = allowed.Where(c => !others.Contains(c)).ToList();
            if (free.Count > 0 && !free.Any(me.HasUnlocked)) return (RuleBlock.Taken, free);
        }
        return none;
    }
}
