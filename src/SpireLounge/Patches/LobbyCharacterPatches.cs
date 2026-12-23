using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.CustomRun;
using SpireLounge.Game;
using SpireLounge.Host;

namespace SpireLounge.Patches;

/// <summary>
/// Patch #6 (#30). <c>StartRunLobby.ChangeCharacter</c> (private) is where every character change lands in a lobby:
/// a player's own pick, a pick relayed by the host, and the host's corrections. On the host, a pick the character
/// rule doesn't allow is turned back (<see cref="CharacterRuleHost"/>). On every side, when this player's own character
/// changed, their screen shows it (#31, <see cref="CharacterRuleLock"/>). Nothing happens without a rule, except that
/// the player list is laid out again once the changes settle (#42, <see cref="PlayerListLayout"/>).
/// <para>The third argument is taken by position (<c>__2</c>, #124): it is "random resolved at the run's start" in the
/// public game and "Dread rotating" in the beta, so in the beta the start's resolution is known from patch #7
/// (<see cref="CharacterRuleHost.BeginningRun"/>) instead.</para>
/// </summary>
[HarmonyPatch(typeof(StartRunLobby), "ChangeCharacter")]
internal static class LobbyCharacterChangePatch
{
    private static void Postfix(StartRunLobby __instance, ulong playerId, bool __2)
    {
        try
        {
            bool randomResolution = GameCompat.ChangeCharacterFlagIsRandomResolution ? __2 : CharacterRuleHost.BeginningRun;
            CharacterRuleHost.OnCharacterChanged(__instance, playerId, randomResolution);
            CharacterRuleLock.OnCharacterChanged(__instance, playerId);
            PlayerListLayout.OnCharacterChanged(__instance); // #42: the player list's lines back in place
        }
        catch (Exception e)
        {
            LoungeLog.Error("character change check failed: " + e);
        }
    }
}

/// <summary>
/// Patch #7 (#30). <c>StartRunLobby.BeginRunForAllPlayers</c> (private, host only) sends the player list everyone
/// starts the run from. Before it does, the list is rewritten to fit the host's character rule, so the run always
/// starts within it, even for a vanilla player whose screen still shows their own pick.
/// </summary>
[HarmonyPatch(typeof(StartRunLobby), "BeginRunForAllPlayers")]
internal static class LobbyBeginRunPatch
{
    private static void Prefix(StartRunLobby __instance)
    {
        CharacterRuleHost.BeginningRun = true; // #124: random picks resolved inside are the start's (patch #6)
        try
        {
            CharacterRuleHost.BeforeBeginRun(__instance);
        }
        catch (Exception e)
        {
            LoungeLog.Error("character rule at run start failed: " + e);
        }
    }

    private static Exception? Finalizer(Exception? __exception)
    {
        CharacterRuleHost.BeginningRun = false;
        return __exception;
    }
}

/// <summary>
/// Patch #8 (#31, #42). <c>NCharacterSelectScreen.SelectCharacter</c> is where a player's pick on the standard lobby
/// screen lands. A character the host's rule doesn't allow this player is refused: the game's code is skipped, the
/// selection stays on the character they play and a hover tip gives the rule. A character the host forced on them
/// although it's locked for them can be picked (<see cref="CharacterRuleLock"/>). Nothing changes without a rule.
/// <para>The picked character comes as a second argument in the public game and from the button in the beta (#124).</para>
/// </summary>
[HarmonyPatch(typeof(NCharacterSelectScreen), nameof(NCharacterSelectScreen.SelectCharacter))]
internal static class CharacterSelectRulePatch
{
    /// <summary>The character picked: the public game's second argument, else the button's (the beta passes only the button).</summary>
    internal static CharacterModel Picked(NCharacterSelectButton button, object[] args) =>
        args.Length > 1 && args[1] is CharacterModel model ? model : button.Character;

    private static bool Prefix(NCharacterSelectScreen __instance, NCharacterSelectButton charSelectButton, object[] __args, out CharacterRuleLock.Pick __state)
    {
        __state = default;
        try
        {
            return CharacterRuleLock.BeforeStandardPick(__instance, charSelectButton, Picked(charSelectButton, __args), out __state);
        }
        catch (Exception e)
        {
            LoungeLog.Error("character rule pick check failed: " + e);
            return true;
        }
    }

    // A finalizer, not a postfix: it runs even when the game's SelectCharacter throws, so a button's lock is never
    // left changed (#42: 0.9.0–0.14.0 left Ironclad "locked" for good after the locked branch threw on its missing
    // unlock text, and every later pick of it was refused or threw again).
    private static Exception? Finalizer(Exception? __exception, NCharacterSelectButton charSelectButton, CharacterRuleLock.Pick __state)
    {
        try
        {
            CharacterRuleLock.AfterStandardPick(charSelectButton, __state);
        }
        catch (Exception e)
        {
            LoungeLog.Error("character rule pick check failed: " + e);
        }
        return __exception;
    }
}

/// <summary>
/// Patch #9 (#31). <c>NCustomRunScreen.SelectCharacter</c>, the custom lobby's pick: a character the host's rule
/// doesn't allow this player is refused (nothing sent, the last pick stays) with the rule in a hover tip.
/// </summary>
[HarmonyPatch(typeof(NCustomRunScreen), nameof(NCustomRunScreen.SelectCharacter))]
internal static class CustomRunSelectRulePatch
{
    private static bool Prefix(NCustomRunScreen __instance, NCharacterSelectButton charSelectButton, object[] __args)
    {
        try
        {
            return CharacterRuleLock.BeforeCustomPick(__instance, charSelectButton, CharacterSelectRulePatch.Picked(charSelectButton, __args));
        }
        catch (Exception e)
        {
            LoungeLog.Error("character rule pick check failed: " + e);
            return true;
        }
    }
}
