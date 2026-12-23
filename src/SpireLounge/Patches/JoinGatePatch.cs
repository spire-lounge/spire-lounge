using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Multiplayer;
using SpireLounge.Host;

namespace SpireLounge.Patches;

/// <summary>
/// Patch #5 of the design (§9). The host has just accepted a player's handshake; a player this host sent away from the
/// room or blocked is turned away here instead (<see cref="JoinGate"/>). Nobody is turned away for not having
/// SpireLounge (#163). Any error lets the player in, as the game would.
/// </summary>
[HarmonyPatch(typeof(NetHostGameService), nameof(NetHostGameService.HandshakeSucceeded))]
internal static class JoinGatePatch
{
    private static bool Prefix(NetHostGameService __instance, ulong senderId, PeerVersionInfo versionInfo)
    {
        try
        {
            return JoinGate.OnHandshakeSucceeded(__instance, senderId, versionInfo);
        }
        catch (Exception e)
        {
            LoungeLog.Error($"join check failed for player {senderId}; letting them in: {e}");
            return true;
        }
    }
}
