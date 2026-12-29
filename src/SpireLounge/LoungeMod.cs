using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;
using SpireLounge.Localization;
using SpireLounge.Patches;

namespace SpireLounge;

/// <summary>
/// Entry point. Everything the Lounge adds hangs off seven game patches (design doc §9):
/// the multiplayer menu gets a Lounge button, a re-opened host lobby keeps its public visibility, (M3) the
/// start-up join check and the main menu resume or undo a mod match at the next start, a hosted room turns
/// away players its host sent away or blocked (#65, #72), and (#30) it keeps to the host's character rule (every
/// character change, and the list the run starts from).
/// Each patch is applied on its own, so a game update that breaks one only turns that feature off.
/// </summary>
[ModInitializer(nameof(Initialize))]
public static class LoungeMod
{
    public const string Version = "1.3.1";

    private static Harmony? _harmony;

    public static void Initialize()
    {
        try
        {
            LoungeLog.Info($"loaded {Version}");
            _harmony = new Harmony("spirelounge");
            Patch(typeof(MultiplayerSubmenuReadyPatch));
            Patch(typeof(SteamHostReopenPatch));
            Patch(typeof(StartupJoinPatch));
            Patch(typeof(MainMenuReadyPatch));
            Patch(typeof(JoinGatePatch));
            Patch(typeof(LobbyCharacterChangePatch));
            Patch(typeof(LobbyBeginRunPatch));
            Patch(typeof(CharacterSelectRulePatch));
            Patch(typeof(CustomRunSelectRulePatch));
            Patch(typeof(AscensionCapPatch)); // #10, #58 (lost in the #60 merge, 0.22.0–0.23.0; back in #70)
            Patch(typeof(ChatKeyPatch)); // #11, #64: the chat's open key and Esc
            Patch(typeof(AscensionGuardPatch)); // #12, #70: lower unlocks turned away by the host
            Patch(typeof(AscensionGatePopupPatch)); // #13, #70: the turned-away player's popup
            Patch(typeof(LocaleChangePatch)); // #14, #97: our strings in the new language's table before the game redraws
            Patch(typeof(ChatMousePatch)); // #15, #214: a press in the chat window isn't the map pencil's, a card's or a target's
            LoungeText.Install();
            StartupSteps();
        }
        catch (Exception e)
        {
            LoungeLog.Error("initialization failed; the Lounge is off: " + e);
        }
    }

    /// <summary>M3 (#13): the restart record, the first-launch save backup and the save check at the main menu.</summary>
    private static void StartupSteps()
    {
        try
        {
            Game.AfterRestartStore.CheckAtStartup();
            UI.HostSettingsReopen.WatchAtStartup(); // #15: the room [Apply and Quit] closed opens again
            Game.SaveGuard.OnModInit();
            Game.SaveGuard.WatchMainMenu();
        }
        catch (Exception e)
        {
            LoungeLog.Error("startup steps failed (restart record / save guard): " + e);
        }
        try
        {
            Game.RecentPlayersWatch.Attach(); // #27: who this player runs with (no patch: the game's RunStarted event)
        }
        catch (Exception e)
        {
            LoungeLog.Error("recent players are off: " + e);
        }
        try
        {
            Game.MainMenuWatch.OnFirstMainMenu(UI.ChatWindow.Attach); // #64: the room chat lives under the game root from then on
        }
        catch (Exception e)
        {
            LoungeLog.Error("chat is off: " + e);
        }
        try
        {
            Game.MainMenuWatch.OnFirstMainMenu(UI.WaitView.Attach); // #199: waiting for a room shows over every screen
        }
        catch (Exception e)
        {
            LoungeLog.Error("waiting for a room is off: " + e);
        }
    }

    private static void Patch(Type patchClass)
    {
        try
        {
            _harmony!.CreateClassProcessor(patchClass).Patch();
        }
        catch (Exception e)
        {
            LoungeLog.Error($"could not apply {patchClass.Name}; that part of the Lounge is off for this game version: {e.Message}");
        }
    }
}
