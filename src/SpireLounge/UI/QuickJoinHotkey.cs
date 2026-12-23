using System;
using Godot;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;

namespace SpireLounge.UI;

/// <summary>
/// The [Quick Join] shortcut (#25): the game's "top panel" input — controller X (west face button), W in keyboard-only
/// mode. Chosen because nothing on the Lounge uses it: a focused row opens with "select" (A / Space), the Join Friend
/// screen's refresh and the game's popups use "confirm" (Y / Enter / E), and Esc / B is the back button. On the list
/// it opens the conditions; on the conditions it is [Find].
/// </summary>
internal static class QuickJoinHotkey
{
    public static string Action => MegaInput.topPanel;

    /// <summary>Binds <paramref name="onPressed"/> on top of the game's hotkeys; returns how to unbind it.</summary>
    public static Action Bind(Node owner, Action onPressed)
    {
        if (NHotkeyManager.Instance is not { } manager) return () => { };
        void Handler()
        {
            try
            {
                onPressed();
            }
            catch (Exception e)
            {
                LoungeLog.Error("quick join hotkey failed: " + e);
            }
        }
        return Game.GameCompat.BindHotkey(manager, Action, owner, Handler, released: true); // #124: the beta adds an owner
    }
}

/// <summary>
/// The controller glyph of a hotkey on one of our buttons, like the game's own hotkey buttons show it
/// (<c>NHotkeyIcon</c>): only while a controller is in use, and following the controller type.
/// </summary>
internal static class HotkeyGlyph
{
    /// <summary>Where the glyph sits: over the button's left end (the default), or just outside its left or right end (#116, small arrows).</summary>
    public enum Side
    {
        InsideLeft,
        OutsideLeft,
        OutsideRight,
    }

    public static void Add(NButton button, string input, Side side = Side.InsideLeft)
    {
        var glyph = new TextureRect
        {
            Name = "HotkeyGlyph",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
        };
        switch (side)
        {
            case Side.OutsideLeft:
                UiKit.Place(glyph, 0, 0.5f, 0, 0.5f, -48, -22, -4, 22);
                break;
            case Side.OutsideRight:
                UiKit.Place(glyph, 1, 0.5f, 1, 0.5f, 4, -22, 48, 22);
                break;
            default:
                UiKit.Place(glyph, 0, 0.5f, 0, 0.5f, -14, -22, 30, 22);
                break;
        }
        button.AddChild(glyph);

        void Update()
        {
            if (!GodotObject.IsInstanceValid(glyph)) return;
            NControllerManager? controllers = NControllerManager.Instance;
            Texture2D? icon = NInputManager.Instance?.GetHotkeyIcon(input);
            glyph.Texture = icon;
            glyph.Visible = icon != null && controllers != null && controllers.InputType == InputType.Controller;
        }

        Callable update = Callable.From(Update);
        glyph.Connect(Node.SignalName.TreeEntered, Callable.From(() =>
        {
            if (NControllerManager.Instance is { } c)
            {
                if (!c.IsConnected(NControllerManager.SignalName.ControllerDetected, update)) c.Connect(NControllerManager.SignalName.ControllerDetected, update);
                if (!c.IsConnected(NControllerManager.SignalName.MouseDetected, update)) c.Connect(NControllerManager.SignalName.MouseDetected, update);
                if (!c.IsConnected(NControllerManager.SignalName.ControllerTypeChanged, update)) c.Connect(NControllerManager.SignalName.ControllerTypeChanged, update);
            }
            Update();
        }));
        glyph.Connect(Node.SignalName.TreeExiting, Callable.From(() =>
        {
            if (NControllerManager.Instance is not { } c) return;
            if (c.IsConnected(NControllerManager.SignalName.ControllerDetected, update)) c.Disconnect(NControllerManager.SignalName.ControllerDetected, update);
            if (c.IsConnected(NControllerManager.SignalName.MouseDetected, update)) c.Disconnect(NControllerManager.SignalName.MouseDetected, update);
            if (c.IsConnected(NControllerManager.SignalName.ControllerTypeChanged, update)) c.Disconnect(NControllerManager.SignalName.ControllerTypeChanged, update);
        }));
    }
}
