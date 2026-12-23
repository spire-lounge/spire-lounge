using System;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using SpireLounge.Sync;

namespace SpireLounge.Patches;

/// <summary>
/// Patch #4 (M3, #14). A new main menu (after a run, or after leaving a lobby that ended at the main menu): if the
/// player is on mods matched for a room, offer to go back to their own (design doc §6.4-6). The first main menu of
/// a launch is skipped; <see cref="StartupJoinPatch"/> handles start-up.
/// </summary>
[HarmonyPatch(typeof(NMainMenu), nameof(NMainMenu._Ready))]
internal static class MainMenuReadyPatch
{
    private static void Postfix()
    {
        try
        {
            if (!SyncResume.StartupHandled) return;
            Callable.From(() => SyncResume.OfferRevert(SyncResume.RevertContext.MainMenu)).CallDeferred();
        }
        catch (Exception e)
        {
            LoungeLog.Error("main menu revert check failed: " + e);
        }
    }
}
