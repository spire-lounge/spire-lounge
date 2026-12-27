using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using SpireLounge.Localization;

namespace SpireLounge.UI;

/// <summary>
/// "Ascension ◀ N ▶  note" (#49): one line in the room setup and in the hosting settings. The game's paginator from 0
/// to the cap when the host picks it; the value alone with the reason when the game or the save sets it, or when
/// nothing above 0 is unlocked yet (the game hides its own panel then).
/// </summary>
internal sealed class AscensionRow
{
    public Control Root { get; }

    /// <summary>The ◀ N ▶ choice; null when the game's scene is missing.</summary>
    public HostSettingsPaginator? Paginator { get; }

    /// <summary>The controller stop on this line, or null while the value can't be changed here.</summary>
    public Control? FocusStop => Paginator is { Visible: true } p ? p : null;

    private readonly Label _value;
    private readonly Hint _note;
    private int _top = -1;

    public AscensionRow(Func<string, HBoxContainer> row, Func<string, int, Color, Label> text, int value, Action<int> onChanged, string name)
    {
        HBoxContainer line = row(LoungeText.Get("ASC.label"));
        Root = line;
        Paginator = HostSettingsPaginator.Create(new[] { "0" }, 0, onChanged, name);
        if (Paginator != null)
        {
            Paginator.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            line.AddChild(Paginator);
        }
        // #92 (test-039): the value alone reads like the paginator's own (bold 28, cream, in the middle of its 324 px), not a hint.
        _value = UiKit.Label(value.ToString(), UiKit.BoldFont, 28, UiKit.Cream, outline: 8, outlineColor: new Color(0, 0, 0, 0.6f));
        _value.Name = "AscensionValue";
        _value.HorizontalAlignment = HorizontalAlignment.Center;
        _value.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        _value.CustomMinimumSize = new Vector2(Paginator?.CustomMinimumSize.X ?? 120, 0);
        _value.Visible = false;
        line.AddChild(_value);
        _note = new Hint("AscensionHint"); // #92
        line.AddChild(_note.Root);
    }

    /// <summary>The host picks: 0 to <paramref name="top"/>, at <paramref name="value"/> (without telling the listener).</summary>
    /// <returns>True when the controller stops on this line changed (shown or hidden): the caller links focus again.</returns>
    public bool ShowChoice(int value, int top, string? note)
    {
        bool hadStop = FocusStop != null;
        if (Paginator == null || top <= 0)
        {
            ShowValue(Math.Max(0, Math.Min(value, top)), note);
            return hadStop != (FocusStop != null);
        }
        if (top != _top)
        {
            _top = top;
            Paginator.SetOptions(Enumerable.Range(0, top + 1).Select(i => i.ToString()).ToList(), value);
        }
        else if (Paginator.Index != value)
        {
            Paginator.Show(value);
        }
        Paginator.Visible = true;
        _value.Visible = false;
        SetNote(note);
        return hadStop != (FocusStop != null);
    }

    /// <summary>The game or the save sets it: the value and why.</summary>
    /// <returns>As <see cref="ShowChoice"/>.</returns>
    public bool ShowFixed(int value, string note)
    {
        bool hadStop = FocusStop != null;
        ShowValue(value, note);
        return hadStop != (FocusStop != null);
    }

    private void ShowValue(int value, string? note)
    {
        if (Paginator != null) Paginator.Visible = false;
        _top = -1;
        _value.Visible = true;
        UiKit.SetText(_value, value.ToString());
        SetNote(note);
    }

    // ───────────────────────────── lower unlocks (#58) ─────────────────────────────

    /// <summary>"☐ Take lower unlocks" on this line (#58); null until <see cref="AddAllowLower"/>.</summary>
    public NTickbox? AllowLower { get; private set; }

    private bool _allowLowerValue;

    /// <summary>True while the "take lower unlocks" tickbox is on (the last value set or clicked).</summary>
    public bool AllowLowerValue => _allowLowerValue;

    /// <summary>
    /// Adds "☐ Take lower unlocks" between the value and the note (#58): off by default. When on,
    /// players whose multiplayer unlock is below the room's ascension can join, and the room keeps this ascension.
    /// </summary>
    public void AddAllowLower(bool value, Action<bool> onChanged)
    {
        _allowLowerValue = value;
        NTickbox tick = UiKit.Tickbox(LoungeText.Get("ASC.allowLower"), new Vector2(160, 56), fontSize: 24, hug: true); // #92: the hint right after it
        tick.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        tick.Connect(NTickbox.SignalName.Toggled, Callable.From<NTickbox>(t =>
        {
            _allowLowerValue = t.IsTicked;
            try
            {
                onChanged(_allowLowerValue);
            }
            catch (Exception e)
            {
                LoungeLog.Error("lower unlocks change failed: " + e);
            }
        }));
        // The IsTicked setter only swaps the art and needs the tickbox to be ready.
        tick.Connect(Node.SignalName.Ready, Callable.From(() => tick.IsTicked = _allowLowerValue));
        Root.AddChild(tick);
        Root.MoveChild(tick, _note.Root.GetIndex());
        AllowLower = tick;
    }

    /// <summary>Shows <paramref name="value"/> in the tickbox without telling the listener (#205: [Reset]).</summary>
    public void SetAllowLower(bool value)
    {
        _allowLowerValue = value;
        if (AllowLower is { } tick && tick.IsNodeReady()) tick.IsTicked = value;
    }

    /// <summary>Shows or hides the tickbox (it means nothing where the host doesn't pick the ascension).</summary>
    /// <returns>True when the controller stops on this line changed.</returns>
    public bool ShowAllowLower(bool shown)
    {
        if (AllowLower == null || AllowLower.Visible == shown) return false;
        AllowLower.Visible = shown;
        return true;
    }

    /// <summary>The controller stops on this line, left to right.</summary>
    public List<Control> FocusStops()
    {
        var stops = new List<Control>();
        if (FocusStop is { } p) stops.Add(p);
        if (AllowLower is { Visible: true } t) stops.Add(t);
        if (_note.FocusStop is { } hint) stops.Add(hint); // #92
        return stops;
    }

    /// <summary>The note's "?" came or went (#92): the window links its focus again.</summary>
    public event Action? StopChanged
    {
        add => _note.StopChanged += value;
        remove => _note.StopChanged -= value;
    }

    private void SetNote(string? note)
    {
        _note.Show(note ?? "");
    }
}
