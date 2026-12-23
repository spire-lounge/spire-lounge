using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>One player in a room and their game language (#65, <see cref="LobbyKeys.MemberLanguages"/>).</summary>
public sealed record MemberLanguage(ulong SteamId, string Language);

/// <summary>
/// Players' game languages (#65): the codes the game's <c>LocManager</c> uses, checked before they are shown or passed
/// on (design doc §7.1 — member data is written by other players), and the short label the Lounge shows ("KO").
/// Labels are plain Latin letters, so every game font can draw them (the game's language names need each script's font).
/// </summary>
public static class MemberLanguages
{
    /// <summary>The game's languages (LocManager._supportedLanguages, sts2 0.111) and their labels.</summary>
    private static readonly IReadOnlyDictionary<string, string> Labels = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["eng"] = "EN",
        ["zhs"] = "ZH",
        ["zht"] = "ZH-TW",
        ["deu"] = "DE",
        ["esp"] = "ES-LA", // Latin American Spanish (es-419)
        ["fra"] = "FR",
        ["ind"] = "ID",
        ["ita"] = "IT",
        ["jpn"] = "JA",
        ["kor"] = "KO",
        ["pol"] = "PL",
        ["ptb"] = "PT-BR",
        ["rus"] = "RU",
        ["spa"] = "ES", // Spanish (Spain)
        ["tha"] = "TH",
        ["tur"] = "TR",
    };

    /// <summary>The game's language codes, in the game's order.</summary>
    public static IReadOnlyCollection<string> Known => (IReadOnlyCollection<string>)Labels.Keys;

    /// <summary>Longest value a reader looks at in <see cref="LobbyKeys.MemberLanguages"/>.</summary>
    public const int MaxEncodedChars = 512;

    /// <summary>
    /// The code if it is one a language code can be — exactly three lowercase ASCII letters — else null. A code the
    /// game doesn't have yet (a later game version) is kept, and labelled by itself.
    /// </summary>
    public static string? Normalize(string? raw) =>
        raw is { Length: 3 } && raw.All(c => c is >= 'a' and <= 'z') ? raw : null;

    /// <summary>True for one of the game's own languages.</summary>
    public static bool IsKnown(string? code) => code != null && Labels.ContainsKey(code);

    /// <summary>"KO" for "kor"; a valid code the game doesn't have is shown in capitals ("XYZ"); anything else is "".</summary>
    public static string Label(string? code)
    {
        if (Normalize(code) is not { } c) return "";
        return Labels.TryGetValue(c, out string? label) ? label : c.ToUpperInvariant();
    }

    /// <summary><c>sl.pl</c>: "id:code" per player. Zero ids and invalid codes are left out; null when nobody is left.</summary>
    public static string? Encode(IEnumerable<MemberLanguage>? members) =>
        MemberValueList.Encode(members?.Select(m => (m.SteamId, m.Language)), Normalize);

    /// <summary>
    /// Reads <c>sl.pl</c> without trusting it: a malformed entry, a zero id, an id seen before or a code that isn't
    /// three lowercase letters is dropped; no more entries than the room's max players; too long a value is ignored.
    /// </summary>
    public static IReadOnlyList<MemberLanguage> Decode(string? text, int maxMembers) =>
        MemberValueList.Decode(text, maxMembers, MaxEncodedChars, Normalize).Select(e => new MemberLanguage(e.Id, e.Value)).ToList();

    /// <summary>The language <paramref name="steamId"/> has in <paramref name="members"/>, or null.</summary>
    public static string? Of(IEnumerable<MemberLanguage> members, ulong steamId) =>
        members.FirstOrDefault(m => m.SteamId == steamId)?.Language;
}
