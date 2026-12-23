using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Multiplayer.Transport.Steam;
using SpireLounge.Host;

namespace SpireLounge.Patches;

/// <summary>
/// Patch #2 of the design (§9). The game reopens a lobby as friends-only; a lobby the host listed in the
/// Lounge goes back to public instead. Closing (run start → private) is left exactly as the game does it; both are
/// noted for the lobby state line (#42).
/// </summary>
[HarmonyPatch(typeof(SteamHost), nameof(SteamHost.SetHostIsClosed))]
internal static class SteamHostReopenPatch
{
    private static void Postfix(SteamHost __instance, bool isClosed)
    {
        try
        {
            HostSession.OnHostClosedChanged(__instance, isClosed);
        }
        catch (Exception e)
        {
            LoungeLog.Error("lobby close/reopen follow-up failed: " + e);
        }
    }
}
