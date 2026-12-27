using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using SpireLounge.Core;
using SpireLounge.Localization;

namespace SpireLounge.UI;

/// <summary>
/// "Quick Join: ☑ Let players in by Quick Join" (#25): one line in the room setup and in the hosting
/// settings. Only a Lounge-public room is ever a quick-join candidate, so for friends-only and code-only rooms the line
/// is dimmed with the reason; the choice is kept for when the room goes public. On by default; [Host a Room] starts with the
/// last room's (#205).
/// </summary>
internal sealed class RandomMatchRow
{
    public Control Root { get; }

    public NTickbox Tickbox { get; }

    private readonly Hint _note;
    private bool _value;
    private RoomVisibility _visibility = RoomVisibility.Lounge;

    public RandomMatchRow(Func<string, HBoxContainer> row, Func<string, int, Color, Label> text, bool value, Action<bool> onChanged)
    {
        _value = value;
        HBoxContainer line = row(LoungeText.Get("RM.label"));
        Root = line;
        Tickbox = UiKit.Tickbox(LoungeText.Get("RM.allow"), new Vector2(160, 56), fontSize: 24, hug: true); // #92: the hint right after it
        Tickbox.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        Tickbox.Connect(NTickbox.SignalName.Toggled, Callable.From<NTickbox>(t =>
        {
            _value = t.IsTicked;
            Show(_visibility);
            try
            {
                onChanged(_value);
            }
            catch (Exception e)
            {
                LoungeLog.Error("random matching change failed: " + e);
            }
        }));
        // The IsTicked setter only swaps the art and needs the tickbox to be ready.
        Tickbox.Connect(Node.SignalName.Ready, Callable.From(() => Tickbox.IsTicked = _value));
        line.AddChild(Tickbox);
        _note = new Hint("RandomMatchHint"); // #92
        line.AddChild(_note.Root);
    }

    /// <summary>The controller stops on this line (#92: the hint's "?" after the tickbox).</summary>
    public List<Control> FocusStops() => _note.WithStop(new List<Control> { Tickbox });

    /// <summary>The hint's "?" came or went (#92): the window links its focus again.</summary>
    public event Action? StopChanged
    {
        add => _note.StopChanged += value;
        remove => _note.StopChanged -= value;
    }

    /// <summary>Shows <paramref name="value"/> without telling the listener (#205: [Reset]).</summary>
    public void SetValue(bool value)
    {
        if (value == _value) return;
        _value = value;
        if (Tickbox.IsNodeReady()) Tickbox.IsTicked = value;
        Show(_visibility);
    }

    /// <summary>Dims the line, with the reason, unless the room is Lounge public.</summary>
    public void Show(RoomVisibility visibility)
    {
        _visibility = visibility;
        bool matters = visibility == RoomVisibility.Lounge;
        Tickbox.Modulate = matters ? Colors.White : new Color(1, 1, 1, 0.45f);
        string note = matters
            ? LoungeText.Get(_value ? "RM.on" : "RM.off")
            : LoungeText.Get(visibility == RoomVisibility.CodeOnly ? "RM.notListedCode" : "RM.notListedFriends");
        _note.Show(note);
    }
}
