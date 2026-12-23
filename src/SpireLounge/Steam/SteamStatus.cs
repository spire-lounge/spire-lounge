using System;
using SpireLounge.Core;
using Steamworks;

namespace SpireLounge.Steam;

/// <summary>This player's own Steam status (#48): Invisible or Offline hides a friends-only room from friends.</summary>
internal static class SteamStatus
{
    /// <summary>The autotest kit's <c>pretend</c> (#48): shows the note as if Steam were Invisible. False outside a test run.</summary>
    internal static bool PretendHidden { get; set; }

    /// <summary>True when friends see this player offline, so they can't find a friends-only room (<see cref="SteamPresence"/>).</summary>
    public static bool HidesFromFriends()
    {
        if (PretendHidden) return true;
        try
        {
            return SteamPresence.HidesFromFriends((int)SteamFriends.GetPersonaState());
        }
        catch (Exception)
        {
            return false; // no Steam: say nothing
        }
    }
}
