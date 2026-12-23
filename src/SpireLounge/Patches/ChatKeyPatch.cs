using System;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using SpireLounge.UI;

namespace SpireLounge.Patches;

/// <summary>
/// Patch #11 (#64): the chat's keys, ahead of the game's hotkeys in <c>NHotkeyManager._UnhandledInput</c>. Mod-made
/// nodes get no <c>_UnhandledInput</c> of their own, and the game's hotkeys are input actions, not keys.
/// Only two things are taken, and only while the chat is on in a room:
/// <list type="bullet">
/// <item>the open key (T by default — unused by the game's mouse-and-keyboard and keyboard-only maps) opens the chat;</item>
/// <item>Esc / B (cancel, pause-and-back) while the chat is open folds it instead of leaving the screen.</item>
/// <item>(#72) Esc / B while a name menu is open closes the menu, and nothing else (<see cref="PlayerMenu"/>); (#104) the
/// same for the character list window (<see cref="CharacterPickerWindow"/>); (#125) the list window over the Lounge
/// settings (<see cref="ListPickerWindow"/>); (#96) and the Lounge settings
/// (<see cref="ChatSettingsPanel"/>).</item>
/// <item>(#96) A (select) while a Lounge control has the focus is the Lounge's alone: the waiting room binds Embark to
/// select, so A on [Hosting Settings] readied the player too.</item>
/// <item>(#96) with a pad, down where nothing is below goes to [Chat] (<see cref="ChatWindow"/>).</item>
/// <item>(#116) PageUp / PageDown on the Lounge list turn its page (<see cref="NLoungeSubmenu.TakePageKey"/>); the game binds
/// nothing to them. LB / RB are the game's own tab inputs, bound as hotkeys (<see cref="PageHotkeys"/>), not here.</item>
/// </list>
/// Everything else goes on to the game unchanged. While the chat's text field is editing, keys never get here: the
/// field takes them, and the game's own check skips hotkeys for an editing LineEdit.
/// </summary>
[HarmonyPatch(typeof(NHotkeyManager), nameof(NHotkeyManager._UnhandledInput))]
internal static class ChatKeyPatch
{
    private static bool Prefix(NHotkeyManager __instance, InputEvent inputEvent)
    {
        try
        {
            // #72: an open name menu takes Esc / B first (it sits on top of everything the Lounge shows); #104: so does
            // the character list window.
            // #96 (test-043 run 2): A on a Lounge button over a game screen also reached the game's hotkeys — the waiting
            // room binds Embark to select, so A on [Hosting Settings] readied the player, and the ready change put the
            // lobby's back binding above the hosting settings' (B then left the window open and unreadied). A press on a
            // Lounge control is the Lounge's.
            if (IsLoungeSelect(inputEvent, __instance.GetViewport()))
            {
                __instance.GetViewport()?.SetInputAsHandled();
                return false;
            }
            // #116: PageUp / PageDown on the Lounge list turn its page (keys the game binds to nothing).
            if (PlayerMenu.TakeInput(inputEvent) || CharacterPickerWindow.TakeInput(inputEvent) || ListPickerWindow.TakeInput(inputEvent)
                || SeatBar.TakeInput(inputEvent) // #122: B / Esc puts a picked seat back
                || ChatSettingsPanel.TakeInput(inputEvent)
                || NLoungeSubmenu.TakePageKey(inputEvent))
            {
                __instance.GetViewport()?.SetInputAsHandled();
                return false;
            }
            if (ChatWindow.Instance is not { } window) return true;
            if (!window.TakeUnhandledInput(inputEvent)) return true;
            __instance.GetViewport()?.SetInputAsHandled();
            return false;
        }
        catch (Exception e)
        {
            LoungeLog.Error("chat key check failed: " + e.Message);
            return true;
        }
    }

    private static bool IsLoungeSelect(InputEvent e, Viewport? viewport)
    {
        if (!e.IsActionPressed(MegaInput.select) && !e.IsActionReleased(MegaInput.select)) return false;
        if (viewport?.GuiGetFocusOwner() is not { } focus) return false;
        for (Node? n = focus; n != null; n = n.GetParent())
        {
            if (n.Name.ToString().StartsWith("SpireLounge", StringComparison.Ordinal)) return true;
        }
        return false;
    }
}
