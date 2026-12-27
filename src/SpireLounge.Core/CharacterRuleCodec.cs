using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>
/// A character rule as the lobby key <c>sl.rule</c> carries it (research #23 §6), for readers that may not know the
/// host's rule kinds: which characters may be played, the fixed seats, and "no duplicates".
/// <see cref="Known"/> is false for a value this build can't read (a newer format, or garbage): a reader then shows
/// only "the host has a character rule" and locks nothing (the host turns picks back anyway).
/// <see cref="AllRandom"/>: "everyone random" (#131), each player gets their own random character.
/// </summary>
public sealed record CharacterRuleWire(bool Known, IReadOnlyList<string>? Allowed, IReadOnlyList<string?>? Seats, bool Unique, bool AllRandom = false)
{
    public static CharacterRuleWire Unknown { get; } = new(false, null, null, false);
}

/// <summary>
/// <c>sl.rule</c> = <c>1|&lt;allowed&gt;|&lt;seats&gt;|&lt;unique&gt;</c>. "1" is the format version. Allowed: character ids
/// joined with "." (empty = all), or "*" for "everyone random" (#131). Seats: seat 1–4 joined with "," with "*" for a
/// free seat (empty = no fixed seats). Unique: "u" = no duplicates. No key at all = no rule. Examples:
/// <c>1|IRONCLAD||</c>, <c>1||IRONCLAD,SILENT,*,*|</c>, <c>1|IRONCLAD.SILENT.REGENT.NECROBINDER||u</c>, <c>1|*||u</c>.
/// "*" is not a character id, so a Lounge older than #131 reads "everyone random" as
/// <see cref="CharacterRuleWire.Unknown"/> ("Host's rule"): it locks nothing and keeps no one out, and the host's
/// corrections still hold. Readers need no random id to know the rule (Quick Join, the list's filter).
/// </summary>
public static class CharacterRuleCodec
{
    public const string FormatVersion = "1";

    /// <summary>Longest value a reader looks at. Five characters with all seats fixed is about 60 bytes.</summary>
    public const int MaxLength = 400;

    private const int MaxIdLength = 48;
    private const int MaxAllowed = 32;
    private const char FreeSeat = '*';
    private const string AllRandom = "*";

    /// <summary>The value for <c>sl.rule</c>, or null when the rule is free (the key is then removed).</summary>
    public static string? Encode(CharacterRule rule, CharacterCatalog catalog)
    {
        rule = CharacterRules.Normalize(rule, catalog);
        if (rule.IsFree) return null;
        string allowed = rule.Kind switch
        {
            CharacterRuleKind.Single when CharacterRules.IsEveryoneRandom(rule, catalog) => AllRandom,
            CharacterRuleKind.Single => rule.Character!,
            CharacterRuleKind.Banned => string.Join(".", catalog.All.Where(c => !rule.Banned.Contains(c))),
            _ => "",
        };
        string seats = rule.Kind == CharacterRuleKind.Seats
            ? string.Join(",", Enumerable.Range(0, CharacterRules.MaxSeats).Select(i => CharacterRules.FixedFor(rule, i) ?? FreeSeat.ToString()))
            : "";
        return $"{FormatVersion}|{allowed}|{seats}|{(rule.Unique ? "u" : "")}";
    }

    /// <summary>
    /// Reads <c>sl.rule</c> written by anyone. Null when there is no rule (no value, or empty). Anything this build
    /// can't read safely is <see cref="CharacterRuleWire.Unknown"/>: never an exception.
    /// </summary>
    public static CharacterRuleWire? Decode(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        if (value.Length > MaxLength) return CharacterRuleWire.Unknown;
        string[] parts = value.Split('|');
        if (parts.Length < 4 || parts[0] != FormatVersion) return CharacterRuleWire.Unknown;

        List<string>? allowed = null;
        bool allRandom = parts[1] == AllRandom;
        if (parts[1].Length > 0 && !allRandom)
        {
            allowed = new List<string>();
            foreach (string id in parts[1].Split('.'))
            {
                if (!IsId(id) || allowed.Count >= MaxAllowed) return CharacterRuleWire.Unknown;
                if (!allowed.Contains(id)) allowed.Add(id);
            }
        }

        List<string?>? seats = null;
        if (parts[2].Length > 0)
        {
            seats = new List<string?>();
            foreach (string s in parts[2].Split(','))
            {
                if (s == FreeSeat.ToString())
                {
                    seats.Add(null);
                }
                else if (IsId(s))
                {
                    seats.Add(s);
                }
                else
                {
                    return CharacterRuleWire.Unknown;
                }
                if (seats.Count > 8) return CharacterRuleWire.Unknown;
            }
            // Seats past the base game's four are free (a mod with more players).
            if (seats.Count > CharacterRules.MaxSeats) seats.RemoveRange(CharacterRules.MaxSeats, seats.Count - CharacterRules.MaxSeats);
            if (seats.All(s => s == null)) seats = null;
        }

        if (parts[3].Length > 0 && parts[3] != "u") return CharacterRuleWire.Unknown;
        bool unique = parts[3] == "u";
        if (allRandom && seats != null) return CharacterRuleWire.Unknown; // no writer puts both
        if (allowed == null && seats == null && !unique && !allRandom) return null;
        return new CharacterRuleWire(true, allowed, seats, unique, allRandom);
    }

    /// <summary>
    /// The rule a decoded value stands for, in this lobby's characters: fixed seats → <see cref="CharacterRuleKind.Seats"/>,
    /// one allowed character → <see cref="CharacterRuleKind.Single"/>, several → <see cref="CharacterRuleKind.Banned"/>
    /// (the rest), "*" → "everyone random" (#131; free where random can't be picked). Null for
    /// <see cref="CharacterRuleWire.Unknown"/>.
    /// </summary>
    public static CharacterRule? ToRule(CharacterRuleWire? wire, CharacterCatalog catalog)
    {
        if (wire == null) return CharacterRule.Free;
        if (!wire.Known) return null;
        CharacterRule rule;
        if (wire.AllRandom)
        {
            rule = new CharacterRule { Kind = CharacterRuleKind.Single, Character = catalog.RandomId, Unique = wire.Unique };
        }
        else if (wire.Seats != null)
        {
            rule = new CharacterRule { Kind = CharacterRuleKind.Seats, Seats = wire.Seats.ToArray(), Unique = wire.Unique };
        }
        else if (wire.Allowed is { Count: 1 } one)
        {
            rule = new CharacterRule { Kind = CharacterRuleKind.Single, Character = one[0] };
        }
        else if (wire.Allowed != null)
        {
            rule = new CharacterRule { Kind = CharacterRuleKind.Banned, Banned = catalog.All.Where(c => !wire.Allowed.Contains(c)).ToList(), Unique = wire.Unique };
        }
        else
        {
            rule = new CharacterRule { Unique = wire.Unique };
        }
        return CharacterRules.Normalize(rule, catalog);
    }

    internal static bool IsId(string s)
    {
        if (s.Length == 0 || s.Length > MaxIdLength) return false;
        foreach (char c in s)
        {
            // The game's ids are upper snake case; a modded character may differ, but never uses the separators.
            if (!(c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-')) return false;
        }
        return true;
    }
}
