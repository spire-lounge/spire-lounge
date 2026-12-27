using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using SpireLounge.Localization;

namespace SpireLounge.UI;

/// <summary>
/// "Chat: ☐ Room Chat · Ask the Host" (#151): one line in the room setup and in the hosting settings,
/// the room's chat switch (<see cref="Core.Chat.RoomChat"/>). Off by default; [Host a Room] starts with the last room's
/// (#205). In the hosting settings a change is in effect at once for everyone in the room. The hint after it says what
/// the choice means.
/// </summary>
internal sealed class RoomChatRow
{
    /// <summary>The tickbox's node name (the autotest kit ticks it).</summary>
    public const string TickboxName = "RoomChatTickbox";

    public Control Root { get; }

    public NTickbox Tickbox { get; }

    private readonly Hint _note;
    private bool _value;

    public RoomChatRow(Func<string, HBoxContainer> row, bool value, Action<bool> onChanged)
    {
        _value = value;
        HBoxContainer line = row(LoungeText.Get("RC.label"));
        Root = line;
        Tickbox = UiKit.Tickbox(LoungeText.Get("RC.allow"), new Vector2(160, 56), fontSize: 24, hug: true); // #92: the hint right after it
        Tickbox.Name = TickboxName;
        Tickbox.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        Tickbox.Connect(NTickbox.SignalName.Toggled, Callable.From<NTickbox>(t =>
        {
            _value = t.IsTicked;
            ShowNote();
            try
            {
                onChanged(_value);
            }
            catch (Exception e)
            {
                LoungeLog.Error("room chat change failed: " + e);
            }
        }));
        // The IsTicked setter only swaps the art and needs the tickbox to be ready.
        Tickbox.Connect(Node.SignalName.Ready, Callable.From(() => Tickbox.IsTicked = _value));
        line.AddChild(Tickbox);
        _note = new Hint("RoomChatHint"); // #92
        line.AddChild(_note.Root);
        ShowNote();
    }

    /// <summary>The controller stops on this line (#92: the hint's "?" after the tickbox).</summary>
    public List<Control> FocusStops() => _note.WithStop(new List<Control> { Tickbox });

    /// <summary>The hint's "?" came or went (#92): the window links its focus again.</summary>
    public event Action? StopChanged
    {
        add => _note.StopChanged += value;
        remove => _note.StopChanged -= value;
    }

    /// <summary>Follows a change made elsewhere (the window's refresh), unless the line shows it already.</summary>
    public void Show(bool value)
    {
        if (value == _value) return;
        _value = value;
        if (Tickbox.IsNodeReady()) Tickbox.IsTicked = value;
        ShowNote();
    }

    private void ShowNote() => _note.Show(LoungeText.Get(_value ? "RC.on" : "RC.off"));
}
