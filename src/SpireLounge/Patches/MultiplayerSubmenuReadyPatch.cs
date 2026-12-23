using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using SpireLounge.UI;

namespace SpireLounge.Patches;

/// <summary>
/// Patch #3 of the design (§9): the multiplayer menu gets a "Lounge" button next to Host / Join.
/// The same hook connects the Lounge to the menu's screen stack once, which is how the host panel reaches
/// the lobby screens without patching each of them (design §9 #4 is folded into this one).
/// </summary>
[HarmonyPatch(typeof(NMultiplayerSubmenu), nameof(NMultiplayerSubmenu._Ready))]
internal static class MultiplayerSubmenuReadyPatch
{
    private static void Postfix(NMultiplayerSubmenu __instance)
    {
        try
        {
            LoungeMenu.Attach(__instance);
        }
        catch (Exception e)
        {
            LoungeLog.Error("could not add the Lounge to the multiplayer menu: " + e);
        }
    }
}
