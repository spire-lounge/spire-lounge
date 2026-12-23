using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>One player in a room and the country they show (#77, <see cref="LobbyKeys.MemberCountries"/>).</summary>
public sealed record MemberCountry(ulong SteamId, string Country);

/// <summary>
/// Players' countries (#77): ISO 3166-1 alpha-2 codes ("KR"), country level only — never a city or an address. A
/// player who chose "don't show" writes nothing at all. Values from other players are checked before they are shown or
/// passed on (design doc §7.1). A well-formed code the flag atlas doesn't have is shown as the code itself.
/// </summary>
public static class MemberCountries
{
    /// <summary>Longest value a reader looks at in <see cref="LobbyKeys.MemberCountries"/>.</summary>
    public const int MaxEncodedChars = 512;

    /// <summary>The code if it has the shape of an alpha-2 code — exactly two uppercase ASCII letters — else null.</summary>
    public static string? Normalize(string? raw) =>
        raw is { Length: 2 } && raw.All(c => c is >= 'A' and <= 'Z') ? raw : null;

    /// <summary>
    /// What Steam's <c>SteamUtils.GetIPCountry()</c> gave, as a code: trimmed, in capitals; null when it is empty or not
    /// a two-letter code.
    /// </summary>
    public static string? FromSteam(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? null : Normalize(raw.Trim().ToUpperInvariant());

    /// <summary><c>sl.pc</c>: "id:CC" per player. Zero ids and invalid codes are left out; null when nobody is left.</summary>
    public static string? Encode(IEnumerable<MemberCountry>? members) =>
        MemberValueList.Encode(members?.Select(m => (m.SteamId, m.Country)), Normalize);

    /// <summary>
    /// Reads <c>sl.pc</c> without trusting it: a malformed entry, a zero id, an id seen before or a code that isn't
    /// two capital letters is dropped; no more entries than the room's max players; too long a value is ignored.
    /// </summary>
    public static IReadOnlyList<MemberCountry> Decode(string? text, int maxMembers) =>
        MemberValueList.Decode(text, maxMembers, MaxEncodedChars, Normalize).Select(e => new MemberCountry(e.Id, e.Value)).ToList();

    /// <summary>The country <paramref name="steamId"/> has in <paramref name="members"/>, or null.</summary>
    public static string? Of(IEnumerable<MemberCountry> members, ulong steamId) =>
        members.FirstOrDefault(m => m.SteamId == steamId)?.Country;
}

/// <summary>
/// The "id:value,id:value" lists the host gathers from member data (<c>sl.pl</c>, <c>sl.pc</c>): one entry per player,
/// in the order given. Both directions check every value with the caller's <c>normalize</c>.
/// </summary>
internal static class MemberValueList
{
    public static string? Encode(IEnumerable<(ulong Id, string Value)>? members, Func<string?, string?> normalize)
    {
        if (members == null) return null;
        var seen = new HashSet<ulong>();
        List<string> parts = members
            .Where(m => m.Id != 0 && normalize(m.Value) != null && seen.Add(m.Id))
            .Take(LobbyLimits.MaxMemberUnlocks)
            .Select(m => m.Id.ToString(CultureInfo.InvariantCulture) + ":" + m.Value)
            .ToList();
        return parts.Count == 0 ? null : string.Join(",", parts);
    }

    public static List<(ulong Id, string Value)> Decode(string? text, int maxMembers, int maxChars, Func<string?, string?> normalize)
    {
        var list = new List<(ulong, string)>();
        if (string.IsNullOrEmpty(text) || text.Length > maxChars) return list;
        int cap = Math.Clamp(maxMembers, 1, LobbyLimits.MaxMemberUnlocks);
        var seen = new HashSet<ulong>();
        foreach (string entry in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (list.Count >= cap) break;
            string[] f = entry.Split(':');
            if (f.Length != 2) continue;
            if (!ulong.TryParse(f[0], NumberStyles.None, CultureInfo.InvariantCulture, out ulong id) || id == 0) continue;
            if (normalize(f[1]) is not { } value) continue;
            if (!seen.Add(id)) continue;
            list.Add((id, value));
        }
        return list;
    }
}
