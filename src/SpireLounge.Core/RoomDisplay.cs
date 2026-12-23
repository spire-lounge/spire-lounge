using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>How good a ping is, for the list's colors (design doc §3.2: ~60 green, ~120 yellow, more red).</summary>
public enum PingTier
{
    Unknown = 0,
    Good,
    Fair,
    Poor,
}

/// <summary>Small display decisions of the room list, kept out of the UI so they can be tested.</summary>
public static class RoomDisplay
{
    public const int GoodPingMaxMs = 60;
    public const int FairPingMaxMs = 120;

    public static PingTier Ping(int? ms) => ms switch
    {
        null or < 0 => PingTier.Unknown,
        <= GoodPingMaxMs => PingTier.Good,
        <= FairPingMaxMs => PingTier.Fair,
        _ => PingTier.Poor,
    };

    /// <summary>"2/4"; empty when the room did not say how many fit.</summary>
    public static string Players(int members, int max) =>
        max > 0 ? $"{System.Math.Max(0, members)}/{max}" : "";

    /// <summary>
    /// The characters a row or the detail header shows (#102): no more than the room has players. Steam's member
    /// count is fresher than the host's <c>sl.ch</c> — a room kept from an earlier search (test-044) or a host whose
    /// character list ran ahead of Steam (test-041: "Ironclad, Ironclad" at 1/4) showed more characters than players.
    /// An unknown count (0) keeps the list.
    /// </summary>
    public static IReadOnlyList<string> ShownCharacters(IReadOnlyList<string> characters, int members) =>
        members > 0 && characters.Count > members ? characters.Take(members).ToArray() : characters;

    /// <summary>
    /// The players and their ascension unlocks (#58): "Ironside A10 · Moonfox A3", in seat order. A name Steam hasn't
    /// sent yet shows as <paramref name="unknownName"/>.
    /// </summary>
    public static string MemberUnlocks(IEnumerable<MemberUnlock> members, System.Func<ulong, string> nameOf, string unknownName = "?") =>
        string.Join(" · ", members.Select(m =>
        {
            string name = nameOf(m.SteamId);
            return (string.IsNullOrEmpty(name) ? unknownName : name) + " A" + System.Math.Clamp(m.MaxAscension, 0, RoomMatch.MaxAscension);
        }));

    /// <summary>
    /// The players with their language and ascension unlock (#65, #58): "Ironside KO A10 · Moonfox EN A3". Seat order
    /// from the unlocks, then anyone only the languages know (a saved run's lobby has no unlocks). A part nobody wrote is
    /// left out ("Moonfox A3" from a Lounge older than 0.23.0).
    /// </summary>
    public static string Members(IReadOnlyList<MemberUnlock> unlocks, IReadOnlyList<MemberLanguage> languages,
        System.Func<ulong, string> nameOf, string unknownName = "?", IReadOnlyList<MemberCountry>? countries = null) =>
        string.Join(" · ", MemberViews(unlocks, languages, countries).Select(v =>
        {
            string name = nameOf(v.SteamId);
            string text = string.IsNullOrEmpty(name) ? unknownName : name;
            if (v.Language.Length > 0) text += " " + v.Language;
            if (v.Country != null) text += " " + v.Country;
            if (v.Unlock is { } u) text += " A" + u;
            return text;
        }));

    /// <summary>
    /// The room's players for a "Players:" line (#65, #58, #77): seat order from the unlocks, then anyone only the
    /// languages or countries know. Each with the language label ("KO", "" = none), the country (null = none) and the
    /// unlock (null = not written), so the screen can draw a flag where the text has the code.
    /// </summary>
    public static IReadOnlyList<MemberView> MemberViews(IReadOnlyList<MemberUnlock> unlocks, IReadOnlyList<MemberLanguage> languages,
        IReadOnlyList<MemberCountry>? countries = null)
    {
        countries ??= System.Array.Empty<MemberCountry>();
        var ids = new List<ulong>();
        foreach (ulong id in unlocks.Select(m => m.SteamId).Concat(languages.Select(m => m.SteamId)).Concat(countries.Select(m => m.SteamId)))
        {
            if (id != 0 && !ids.Contains(id)) ids.Add(id);
        }
        return ids.Select(id => new MemberView(
            id,
            MemberLanguages.Label(MemberLanguages.Of(languages, id)),
            MemberCountries.Of(countries, id),
            unlocks.FirstOrDefault(m => m.SteamId == id) is { } u ? System.Math.Clamp(u.MaxAscension, 0, RoomMatch.MaxAscension) : null)).ToList();
    }

    /// <summary>
    /// The host cell of a friend's room without Lounge data (#24): the first friend's name, and "+N" for the other
    /// friends in it ("Quillby +1"). Empty names are skipped.
    /// </summary>
    public static string NameWithOthers(IEnumerable<string> names)
    {
        List<string> all = names.Where(n => !string.IsNullOrEmpty(n)).ToList();
        if (all.Count == 0) return "";
        return all.Count == 1 ? all[0] : $"{all[0]} +{all.Count - 1}";
    }

    /// <summary>"a, b, c" — or "a, b, … (+3)" when there are more than <paramref name="max"/>.</summary>
    public static string ListWithOverflow(IEnumerable<string> items, int max)
    {
        List<string> all = items.ToList();
        if (max <= 0 || all.Count <= max) return string.Join(", ", all);
        return string.Join(", ", all.Take(max)) + $", ... (+{all.Count - max})";
    }
}

/// <summary>One player on a room's "Players:" line (<see cref="RoomDisplay.MemberViews"/>).</summary>
/// <param name="Language">The language label ("KO"); empty when none was written.</param>
/// <param name="Country">The country code ("KR"); null when the player shows none.</param>
/// <param name="Unlock">The multiplayer ascension unlock (0–10); null when not written.</param>
public sealed record MemberView(ulong SteamId, string Language, string? Country, int? Unlock);

/// <summary>The status column's three states (design doc §3.2): ✔ join as is · ⟳N match N mods · ✖ can't.</summary>
public enum StatusBadge
{
    /// <summary>This player's own room (no badge, a label).</summary>
    Mine = 0,

    /// <summary>✔ Join as is.</summary>
    Ready,

    /// <summary>No free slot: dim "Full" with no ✔ (#112: a ✔ reads as "you can join").</summary>
    Full,

    /// <summary>⟳N: matching N mods makes it joinable.</summary>
    Sync,

    /// <summary>✖ Nothing the Lounge can do.</summary>
    Blocked,

    /// <summary>A friend's room without Lounge data (#24): no badge, "no info".</summary>
    NoInfo,
}

public static class StatusBadges
{
    public static StatusBadge Of(JoinVerdict v) => v switch
    {
        JoinVerdict.Mine => StatusBadge.Mine,
        JoinVerdict.Joinable => StatusBadge.Ready,
        JoinVerdict.Full => StatusBadge.Full,
        JoinVerdict.NeedsModSync => StatusBadge.Sync,
        JoinVerdict.NoLoungeInfo => StatusBadge.NoInfo,
        _ => StatusBadge.Blocked,
    };

    /// <summary>
    /// The icon before the status text: ✔ only for a room this player can join as is, the lock for ✖. A full room shows
    /// none (#112): the game's tick is green art, so even a dimmed one read as "join".
    /// </summary>
    public static StatusIcon IconOf(StatusBadge b) => b switch
    {
        StatusBadge.Ready => StatusIcon.Tick,
        StatusBadge.Blocked => StatusIcon.Lock,
        _ => StatusIcon.None,
    };
}

/// <summary>The status column's icon (<see cref="StatusBadges.IconOf"/>).</summary>
public enum StatusIcon
{
    None = 0,
    Tick,
    Lock,
}
