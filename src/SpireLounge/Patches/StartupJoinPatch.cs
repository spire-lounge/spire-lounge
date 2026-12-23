using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Platform.Steam;
using SpireLounge.Sync;

namespace SpireLounge.Patches;

/// <summary>
/// Patch #3 (M3, #14). The game checks its command line for "+connect_lobby" once, right after the main menu is up.
/// When the Lounge restarted the game to join a room with matched mods, it steps in here: it checks the loaded mods
/// first and then joins through the Lounge, or shows what still differs (design doc §6.4-5). Without a pending
/// match the game's own check runs unchanged.
/// </summary>
[HarmonyPatch(typeof(SteamJoinCallbackHandler), nameof(SteamJoinCallbackHandler.CheckForCommandLineJoin))]
internal static class StartupJoinPatch
{
    private static bool Prefix()
    {
        try
        {
            return SyncResume.OnStartupJoinCheck();
        }
        catch (Exception e)
        {
            LoungeLog.Error("start-up join check failed; leaving it to the game: " + e);
            return true;
        }
    }
}
