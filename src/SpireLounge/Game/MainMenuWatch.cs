using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;

namespace SpireLounge.Game;

/// <summary>
/// Runs things once, shortly after the first main menu of this launch is ready (startup popups such as the save
/// restore question). No game patch: it listens to the scene tree's <c>node_added</c> until the main menu appears.
/// </summary>
internal static class MainMenuWatch
{
    // After the game's own startup popups (save errors, "modded saves copied").
    private const double Delay = 1.0;

    private static readonly List<Action> Pending = new();
    private static bool _listening;
    private static bool _done;

    public static void OnFirstMainMenu(Action action)
    {
        if (_done) return;
        Pending.Add(action);
        if (_listening || Engine.GetMainLoop() is not SceneTree tree) return;
        _listening = true;
        tree.NodeAdded += OnNodeAdded;
    }

    private static void OnNodeAdded(Node node)
    {
        if (node is not NMainMenu menu) return;
        if (Engine.GetMainLoop() is SceneTree tree) tree.NodeAdded -= OnNodeAdded;
        _listening = false;
        menu.Connect(Node.SignalName.Ready, Callable.From(() =>
        {
            menu.GetTree().CreateTimer(Delay).Connect(SceneTreeTimer.SignalName.Timeout, Callable.From(RunAll));
        }), (uint)GodotObject.ConnectFlags.OneShot);
    }

    private static void RunAll()
    {
        _done = true;
        foreach (Action a in Pending)
        {
            try
            {
                a();
            }
            catch (Exception e)
            {
                LoungeLog.Error("main menu startup step failed: " + e);
            }
        }
        Pending.Clear();
    }
}
