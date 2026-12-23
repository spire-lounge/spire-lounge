using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Lobby;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using SpireLounge.Host;
using SpireLounge.UI;

namespace SpireLounge.Patches;

/// <summary>
/// Patch #12 (#70). <c>StartRunLobby.HandleClientLobbyJoinRequestMessage</c> (private) is where the host adds a joining
/// player to a new run's lobby, with the player's multiplayer unlock. In a room that doesn't take lower unlocks a
/// player below the room's ascension is turned away here instead (<see cref="AscensionGuard"/>). Any error lets the
/// player in, as the game would.
/// </summary>
[HarmonyPatch(typeof(StartRunLobby), "HandleClientLobbyJoinRequestMessage")]
internal static class AscensionGuardPatch
{
    private static bool Prefix(StartRunLobby __instance, ClientLobbyJoinRequestMessage message, ulong senderId)
    {
        try
        {
            return AscensionGuard.OnJoinRequest(__instance, message, senderId);
        }
        catch (Exception e)
        {
            LoungeLog.Error($"ascension check failed for player {senderId}; letting them in: {e}");
            return true;
        }
    }
}

/// <summary>
/// Patch #13 (#70), the joining player's side. <c>NErrorPopup.Create(NetErrorInfo)</c> builds the popup of a failed
/// join; when the host turned this player away for their ascension unlock, the Lounge's popup in the player's
/// language replaces the game's "Mod mismatch!" (<see cref="AscensionGatePopup"/>); (#72) so does a turn-away for
/// being blocked, with a neutral text (<see cref="JoinRefusedPopup"/>). Every other failure is the game's.
/// </summary>
[HarmonyPatch(typeof(NErrorPopup), nameof(NErrorPopup.Create), new[] { typeof(NetErrorInfo) })]
internal static class AscensionGatePopupPatch
{
    private static bool Prefix(NetErrorInfo info, ref NErrorPopup? __result)
    {
        try
        {
            if ((AscensionGatePopup.Create(info) ?? JoinRefusedPopup.Create(info)) is not { } popup) return true; // #70, #72
            __result = popup;
            return false;
        }
        catch (Exception e)
        {
            LoungeLog.Warn("ascension popup failed (the game's popup shows): " + e.Message);
            return true;
        }
    }
}
