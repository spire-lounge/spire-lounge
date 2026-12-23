using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using SpireLounge.Core;
using SpireLounge.Localization;

namespace SpireLounge.UI;

/// <summary>
/// "Join with Code" (design doc §3.1, §5.5): a small panel over the Lounge list with the game's text field.
/// What the player types is cleaned as they type (capitals, look-alikes mapped, at most six symbols), so the field
/// only ever shows something that can be a code. [Find] hands the code to the Lounge, which searches Steam and opens
/// the room's detail. Like the room detail it brings its own back button, so Esc / B closes only this panel.
/// </summary>
internal sealed class CodeEntry
{
    // The panel's place (1920×1080) and how far it may grow down before it meets the buttons (#16 choices).
    private const int PanelTop = -250;
    private const int PanelBottom = 130;
    private const int MaxGrowDown = 230;
    private const int ChoiceHeight = 72;
    private const int ChoiceSeparation = 10;
    private const int ColumnSeparation = 14;

    public Control Root { get; }

    private readonly Action<string> _onFind;
    private readonly Action _onClose;
    private readonly NMegaLineEdit _edit;
    private readonly Label _message;
    private readonly NButton _findButton;
    private readonly NBackButton? _back;
    private readonly NinePatchRect _panel;
    private readonly VBoxContainer _choices;

    public CodeEntry(Action<string> onFind, Action onClose)
    {
        _onFind = onFind;
        _onClose = onClose;

        Root = new Control { Name = "SpireLoungeCodeEntry", MouseFilter = Control.MouseFilterEnum.Stop };
        Root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        NinePatchRect panel = _panel = UiKit.Panel(UiKit.PanelTint);
        UiKit.Place(panel, 0.5f, 0.5f, 0.5f, 0.5f, -440, PanelTop, 440, PanelBottom);
        Root.AddChild(panel);

        var margin = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 40);
        margin.AddThemeConstantOverride("margin_right", 40);
        margin.AddThemeConstantOverride("margin_top", 26);
        margin.AddThemeConstantOverride("margin_bottom", 26);
        panel.AddChild(margin);

        var column = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", ColumnSeparation);
        margin.AddChild(column);

        Label title = UiKit.Label(LoungeText.Get("CODE.title"), UiKit.BoldFont, 34, UiKit.Gold, minSize: 20, outline: 8, outlineColor: UiKit.GoldOutline);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(title);

        Label hint = UiKit.Label(LoungeText.Get("CODE.hint"), UiKit.RegularFont, 22, UiKit.Cream, minSize: 14, outline: 6, outlineColor: new Color(0, 0, 0, 0.45f));
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(hint);

        _edit = new NMegaLineEdit
        {
            Name = "CodeField",
            PlaceholderText = LoungeText.Get("CODE.placeholder"),
            CustomMinimumSize = new Vector2(360, 76),
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
            Alignment = HorizontalAlignment.Center,
            FocusMode = Control.FocusModeEnum.All,
            CaretBlink = true,
            // No MaxLength: a pasted " k7q-2mx " is longer than six before it is cleaned.
        };
        if (UiKit.BoldFont is { } font) _edit.AddThemeFontOverride("font", font);
        // #132: in streamer mode a typed or pasted code shows as ●●●●●● (the panel opens fresh each time).
        _edit.Secret = StreamerMode.On;
        _edit.SecretCharacter = StreamerMode.Mask(UiKit.BoldFont).ToString();
        _edit.AddThemeFontSizeOverride("font_size", 48);
        _edit.Connect(LineEdit.SignalName.TextChanged, Callable.From<string>(OnTextChanged));
        _edit.Connect(LineEdit.SignalName.TextSubmitted, Callable.From<string>(_ => Later(Find)));
        column.AddChild(_edit);

        _message = UiKit.Label("", UiKit.RegularFont, 24, UiKit.Cream, minSize: 14, outline: 6, outlineColor: new Color(0, 0, 0, 0.5f));
        _message.HorizontalAlignment = HorizontalAlignment.Center;
        _message.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _message.CustomMinimumSize = new Vector2(0, 60);
        column.AddChild(_message);

        // Rooms to pick from when two hosts share the code (#16). Empty otherwise.
        _choices = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        _choices.AddThemeConstantOverride("separation", ChoiceSeparation);
        column.AddChild(_choices);

        // Buttons where the list has its own, so the eye and the controller stay in the same place.
        _findButton = UiKit.TextButton(LoungeText.Get("CODE.find"), new Vector2(315, 78), primary: true, () => Later(Find));
        UiKit.Place(_findButton, 0.5f, 1, 0.5f, 1, -335, -167, -20, -89);
        Root.AddChild(_findButton);

        NButton close = UiKit.TextButton(LoungeText.Get("DETAIL.close"), new Vector2(315, 78), primary: false, () => Later(_onClose));
        UiKit.Place(close, 0.5f, 1, 0.5f, 1, 20, -167, 335, -89);
        Root.AddChild(close);

        _back = UiKit.Instantiate<NBackButton>(UiKit.BackButtonScene);
        if (_back != null)
        {
            _back.Name = "BackButton";
            _back.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => Later(_onClose)));
            Root.AddChild(_back);
        }
    }

    /// <summary>Closing frees the button whose signal is running, so act after the signal returns.</summary>
    private static void Later(Action action) => Callable.From(action).CallDeferred();

    public Control DefaultFocus => _choices.Visible && _choices.GetChildCount() > 0 && _choices.GetChild(0) is Control first ? first : _edit;

    /// <summary>Call once <see cref="Root"/> is in the tree: slides the back button in and takes over Esc / B.</summary>
    public void Activate()
    {
        _back?.Enable();
        _edit.GrabFocus();
    }

    /// <summary>Releases Esc / B before the node goes away.</summary>
    public void Deactivate() => _back?.Disable();

    /// <summary>
    /// Two or more live rooms share the code (#16): one button per room (title, host, players) and the panel grows to
    /// hold them — downward first, as far as the buttons below allow, then upward. Picking one calls <paramref name="onPick"/>.
    /// </summary>
    public void ShowChoices(IReadOnlyList<RoomEntry> rooms, Action<RoomEntry> onPick)
    {
        ClearChoices();
        foreach (RoomEntry room in rooms) _choices.AddChild(Choice(room, onPick));
        _choices.Visible = rooms.Count > 0;
        int extra = rooms.Count == 0 ? 0 : rooms.Count * ChoiceHeight + (rooms.Count - 1) * ChoiceSeparation + ColumnSeparation;
        int down = Math.Min(extra, MaxGrowDown);
        _panel.OffsetBottom = PanelBottom + down;
        _panel.OffsetTop = PanelTop - (extra - down);
    }

    public void ClearChoices()
    {
        foreach (Node child in _choices.GetChildren())
        {
            _choices.RemoveChild(child);
            child.QueueFree();
        }
        _choices.Visible = false;
        _panel.OffsetTop = PanelTop;
        _panel.OffsetBottom = PanelBottom;
    }

    private static NButton Choice(RoomEntry entry, Action<RoomEntry> onPick)
    {
        RoomInfo r = entry.Room;
        var button = new NButton
        {
            Name = "Choice" + r.LobbyId,
            CustomMinimumSize = new Vector2(0, ChoiceHeight),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            FocusMode = Control.FocusModeEnum.All,
            MouseFilter = Control.MouseFilterEnum.Stop,
        };
        NinePatchRect bg = UiKit.Panel(UiKit.RowTint);
        bg.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        button.AddChild(bg);

        var margin = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 18);
        margin.AddThemeConstantOverride("margin_right", 18);
        button.AddChild(margin);

        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 16);
        margin.AddChild(row);

        // Titles and names come from other players: plain Labels only (design doc §7.1).
        Label title = UiKit.Label(RoomRow.TitleText(r), UiKit.BoldFont, 28, UiKit.Cream, minSize: 16, outline: 6, outlineColor: new Color(0, 0, 0, 0.45f));
        title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        title.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        row.AddChild(title);

        string facts = LoungeText.Format("CODE.choice", ("host", r.HostName), ("players", RoomDisplay.Players(r.Members, r.MaxMembers)));
        Label host = UiKit.Label(facts, UiKit.RegularFont, 24, entry.HostIsFriend ? UiKit.Friend : UiKit.Muted, minSize: 14, outline: 6, outlineColor: new Color(0, 0, 0, 0.45f));
        host.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        host.HorizontalAlignment = HorizontalAlignment.Right;
        host.CustomMinimumSize = new Vector2(300, 0);
        host.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        row.AddChild(host);

        UiKit.IgnoreMouseRecursive(button);
        button.Connect(NClickableControl.SignalName.Focused, Callable.From<NClickableControl>(_ => bg.SelfModulate = UiKit.RowHoverTint));
        button.Connect(NClickableControl.SignalName.Unfocused, Callable.From<NClickableControl>(_ => bg.SelfModulate = UiKit.RowTint));
        button.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => onPick(entry)));
        return button;
    }

    /// <summary>A line under the field: what went wrong, or that the search is running.</summary>
    public void ShowMessage(string text, Color color)
    {
        UiKit.SetText(_message, text);
        _message.AddThemeColorOverride("font_color", color);
    }

    private void OnTextChanged(string text)
    {
        string clean = RoomCode.CleanInput(text);
        if (clean != text)
        {
            // Setting Text from code does not emit text_changed again. Six symbols: the caret simply goes to the end.
            _edit.Text = clean;
            _edit.CaretColumn = clean.Length;
        }
        if (clean.Length > 0) ShowMessage("", UiKit.Cream);
        if (_choices.Visible) ClearChoices(); // the rooms were for the code that was there
    }

    private void Find()
    {
        try
        {
            if (!GodotObject.IsInstanceValid(_edit)) return;
            string? code = RoomCode.Normalize(_edit.Text);
            if (code == null)
            {
                ShowMessage(LoungeText.Get("CODE.incomplete"), UiKit.Warn);
                _edit.GrabFocus();
                return;
            }
            _onFind(code);
        }
        catch (Exception e)
        {
            LoungeLog.Error("code search failed: " + e);
        }
    }
}
