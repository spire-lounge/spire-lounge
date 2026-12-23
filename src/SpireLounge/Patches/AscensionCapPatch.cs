using System;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using SpireLounge.Game;

namespace SpireLounge.Patches;

/// <summary>
/// Patch #10 (#58). <c>StartRunLobby.UpdateMaxMultiplayerAscension</c> (private) is where the game caps a new-run lobby
/// at the lowest ascension unlock among its players, and where the host lowers the room when someone with a lower
/// unlock joins. In a room that takes lower unlocks (<c>sl.al=1</c>) the cap is the host's unlock instead, on the host
/// and on every Lounge player (<see cref="AscensionAllow"/>). Everywhere else the game's method runs unchanged.
/// <para>The beta renamed it <c>UpdateMaxSharedAscension(bool sync)</c> (it also caps Blitz by the Blitz unlocks, #124):
/// the target is whichever this game has (<see cref="GameCompat.UpdateMaxAscensionMethod"/>).</para>
/// </summary>
[HarmonyPatch(typeof(StartRunLobby))]
internal static class AscensionCapPatch
{
    private static MethodBase? TargetMethod() => GameCompat.UpdateMaxAscensionMethod;

    private static bool Prefix(StartRunLobby __instance)
    {
        try
        {
            return AscensionAllow.BeforeUpdateMax(__instance);
        }
        catch (Exception e)
        {
            LoungeLog.Error("ascension cap check failed (the game's rule applies): " + e);
            return true;
        }
    }
}
