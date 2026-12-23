using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

// Enum values are written to the settings file as numbers: never renumber, only add.

/// <summary>Which country a player shows next to their name (#77).</summary>
public enum CountryChoice
{
    /// <summary>Steam's country for this connection (<c>SteamUtils.GetIPCountry()</c>), country level only.</summary>
    Auto = 0,

    /// <summary>No country at all: nothing is written into the lobby.</summary>
    Hidden = 1,

    /// <summary>The code the player picked (<see cref="ProfileSettings.Country"/>).</summary>
    Chosen = 2,
}

/// <summary>
/// What the Lounge shows about this player next to their name (#77): the main language (default: the
/// game's language, as #65 did) and the country (default: Steam's, shown without asking; it can be turned off). Kept in the Lounge settings file;
/// every value is checked when read (<see cref="Normalized"/>), so a hand-edited file can't put anything odd on the wire.
/// </summary>
public sealed class ProfileSettings
{
    /// <summary>The country choice a new player starts with. Change this one line to start hidden instead.</summary>
    public const CountryChoice DefaultCountry = CountryChoice.Auto;

    /// <summary>A <c>LocManager</c> code ("kor"); null = follow the game's language.</summary>
    public string? Language { get; set; }

    public CountryChoice CountryChoice { get; set; } = DefaultCountry;

    /// <summary>The picked country (alpha-2), used when <see cref="CountryChoice"/> is <see cref="CountryChoice.Chosen"/>.</summary>
    public string? Country { get; set; }

    /// <summary>A copy with every value checked (null = defaults). A language the game doesn't have goes back to "game".</summary>
    public static ProfileSettings Normalized(ProfileSettings? s)
    {
        if (s == null) return new ProfileSettings();
        string? country = MemberCountries.Normalize(s.Country);
        CountryChoice choice = System.Enum.IsDefined(s.CountryChoice) ? s.CountryChoice : DefaultCountry;
        if (choice == CountryChoice.Chosen && country == null) choice = DefaultCountry;
        return new ProfileSettings
        {
            Language = MemberLanguages.IsKnown(s.Language) ? s.Language : null,
            CountryChoice = choice,
            Country = country,
        };
    }

    public ProfileSettings Copy() => Normalized(this);

    /// <summary>The language this player shows: the chosen one, else <paramref name="gameLanguage"/>.</summary>
    public string MainLanguage(string gameLanguage) => Language ?? gameLanguage;

    /// <summary>The country this player shows, or null for none (hidden, or Steam gave none).</summary>
    public string? ShownCountry(string? steamCountry) => CountryChoice switch
    {
        CountryChoice.Hidden => null,
        CountryChoice.Chosen => MemberCountries.Normalize(Country),
        _ => MemberCountries.FromSteam(steamCountry),
    };

    /// <summary>
    /// The language row's choices: null (= game language) first, then the game's languages in the game's order.
    /// </summary>
    public static IReadOnlyList<string?> LanguageChoices() =>
        new string?[] { null }.Concat(MemberLanguages.Known).ToList();
}
