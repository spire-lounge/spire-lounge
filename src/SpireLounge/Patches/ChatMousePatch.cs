using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using SpireLounge.UI;

namespace SpireLounge.Patches;

/// <summary>
/// Patch #15 (#214). Three of a run's nodes read the mouse in <c>_Input</c>, ahead of every control on the screen: the
/// map's pencil (<see cref="NMouseModeMapDrawingInput"/>: a line, sent to everyone), a card on the mouse
/// (<see cref="NMouseCardPlay"/>) and targeting (<see cref="NTargetManager"/>). One press of the left button inside the
/// open chat window, with its moves and its release, doesn't reach them (<see cref="Core.Chat.ChatMouseHold"/>).
/// Everything else does: other buttons, the wheel, keys, and a press that began outside the window.
/// <para>A target a game update takes away is left out, with a line in the log; when the check fails, the game gets the
/// event as if the patch weren't there.</para>
/// </summary>
[HarmonyPatch]
internal static class ChatMousePatch
{
    private static bool _failed;

    private static IEnumerable<MethodBase> TargetMethods()
    {
        var found = new List<MethodBase>();
        Add(found, "the map's pencil", Pencil);
        Add(found, "card play", CardPlay);
        Add(found, "targeting", Targeting);
        return found;
    }

    // Each in a method of its own: a type the game no longer has fails there, not for all three.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static MethodBase? Pencil() => InputOf(typeof(NMouseModeMapDrawingInput));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static MethodBase? CardPlay() => InputOf(typeof(NMouseCardPlay));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static MethodBase? Targeting() => InputOf(typeof(NTargetManager));

    private static MethodBase? InputOf(Type type) => AccessTools.DeclaredMethod(type, nameof(Node._Input), new[] { typeof(InputEvent) });

    private static void Add(List<MethodBase> found, string what, Func<MethodBase?> find)
    {
        MethodBase? method = null;
        string why = "it has no _Input of its own";
        try
        {
            method = find();
        }
        catch (Exception e)
        {
            why = e.Message;
        }
        if (method != null) found.Add(method);
        else LoungeLog.Warn($"chat: {what} still gets the mouse under the chat window ({why})");
    }

    private static bool Prefix(InputEvent __0)
    {
        try
        {
            return ChatWindow.Instance is not { } chat || !chat.KeepsMouse(__0);
        }
        catch (Exception e)
        {
            if (!_failed) LoungeLog.Error("chat mouse check failed (the game gets the mouse): " + e);
            _failed = true;
            return true;
        }
    }
}
