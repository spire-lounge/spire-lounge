using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>The language and country last seen for one person (#77). Either may be null.</summary>
public sealed record PersonTag(ulong SteamId, string? Language, string? Country);

/// <summary>One saved entry in the Lounge settings file. The Steam id is a string (see <see cref="BlockList"/>).</summary>
public sealed class PersonTagRecord
{
    public string? Id { get; set; }
    public string? Lang { get; set; }
    public string? Country { get; set; }
}

/// <summary>
/// The language and country last seen for people (#77): the "Recent Players" and "Blocked People" panels list people
/// who are usually not in a lobby any more, so the Lounge remembers what they showed when they were — when a run with
/// them starts, or when they are blocked. Only people on one of those lists are kept (<see cref="KeepOnly"/>); the
/// newest first, at most <see cref="Max"/>. Values are checked like lobby values. Not thread-safe: the main thread owns it.
/// </summary>
public sealed class PeopleTags
{
    /// <summary>Recent players (100) and blocked people (500) together.</summary>
    public const int Max = 600;

    // Newest first.
    private readonly List<PersonTag> _tags = new();

    public PeopleTags(IEnumerable<PersonTag>? saved = null)
    {
        foreach (PersonTag t in saved ?? Enumerable.Empty<PersonTag>())
        {
            if (Clean(t) is not { } c || _tags.Any(x => x.SteamId == c.SteamId)) continue;
            if (_tags.Count >= Max) break;
            _tags.Add(c);
        }
    }

    public IReadOnlyList<PersonTag> All => _tags;

    public PersonTag? Get(ulong steamId) => steamId == 0 ? null : _tags.FirstOrDefault(t => t.SteamId == steamId);

    /// <summary>
    /// Remembers what <paramref name="steamId"/> shows now. A value not seen (null) keeps the one remembered, so a
    /// lobby read that missed one doesn't wipe it. Returns whether anything changed.
    /// </summary>
    public bool Remember(ulong steamId, string? language, string? country)
    {
        if (steamId == 0) return false;
        PersonTag? before = Get(steamId);
        string? lang = MemberLanguages.Normalize(language) ?? before?.Language;
        string? cc = MemberCountries.Normalize(country) ?? before?.Country;
        if (lang == null && cc == null) return false;
        var tag = new PersonTag(steamId, lang, cc);
        bool changed = before != tag || _tags.IndexOf(before) != 0;
        _tags.RemoveAll(t => t.SteamId == steamId);
        _tags.Insert(0, tag);
        if (_tags.Count > Max) _tags.RemoveRange(Max, _tags.Count - Max);
        return changed;
    }

    /// <summary>Forgets everyone <paramref name="keep"/> says no to. Returns whether anyone went.</summary>
    public bool KeepOnly(Func<ulong, bool> keep) => _tags.RemoveAll(t => !keep(t.SteamId)) > 0;

    public static IEnumerable<PersonTag> Parse(IEnumerable<PersonTagRecord>? records)
    {
        foreach (PersonTagRecord r in records ?? Enumerable.Empty<PersonTagRecord>())
        {
            if (r == null || !ulong.TryParse(r.Id, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id)) continue;
            if (Clean(new PersonTag(id, r.Lang, r.Country)) is { } t) yield return t;
        }
    }

    public static List<PersonTagRecord> Format(IEnumerable<PersonTag> tags) =>
        tags.Select(t => new PersonTagRecord
        {
            Id = t.SteamId.ToString(CultureInfo.InvariantCulture),
            Lang = t.Language,
            Country = t.Country,
        }).ToList();

    private static PersonTag? Clean(PersonTag? t)
    {
        if (t == null || t.SteamId == 0) return null;
        string? lang = MemberLanguages.Normalize(t.Language);
        string? cc = MemberCountries.Normalize(t.Country);
        return lang == null && cc == null ? null : new PersonTag(t.SteamId, lang, cc);
    }
}
