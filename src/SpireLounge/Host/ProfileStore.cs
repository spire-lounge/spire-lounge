using System;
using SpireLounge.Core;
using SpireLounge.Localization;
using Steamworks;

namespace SpireLounge.Host;

/// <summary>
/// This player's main language and country (#77), kept in the Lounge settings. <see cref="SpireLounge.Game.PlayerLanguages"/>
/// writes them into every lobby the player is in; a change shows to the others within a second.
/// </summary>
internal static class ProfileStore
{
    private static ProfileSettings? _current;

    public static ProfileSettings Current => _current ??= ProfileSettings.Normalized(LoungeSettings.Current.Profile);

    public static event Action? Changed;

    public static void Save(ProfileSettings s)
    {
        _current = ProfileSettings.Normalized(s);
        LoungeSettings.Current.Profile = _current.Copy();
        LoungeSettings.Current.Save();
        LoungeLog.Info($"profile: language {_current.Language ?? "game"}, country {_current.CountryChoice} {_current.Country}");
        Changed?.Invoke();
    }

    /// <summary>The language shown next to this player's name: the chosen one, else the game's.</summary>
    public static string MyLanguage => Current.MainLanguage(LoungeText.Language);

    /// <summary>The country shown next to this player's name, or null (hidden, or Steam gave none).</summary>
    public static string? MyCountry => Current.ShownCountry(SteamCountry());

    /// <summary>
    /// Steam's two-letter country for this connection (<c>SteamUtils.GetIPCountry()</c>), or null. Only the country
    /// code is read: the Lounge never sees an IP address or a city.
    /// </summary>
    public static string? SteamCountry()
    {
        try
        {
            return MemberCountries.FromSteam(SteamUtils.GetIPCountry());
        }
        catch (Exception)
        {
            return null; // Steam not running
        }
    }
}
