using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using SpireLounge.Core;
using SpireLounge.Game;
using SpireLounge.Host;
using SpireLounge.Localization;

namespace SpireLounge.UI;

/// <summary>
/// The room setup (#36): what [Host a Room] in the Lounge opens first. Who can join (the Lounge by default), the room
/// name (the last one the host wrote, or the default), the character rule (free by default), the ascension (#49, the
/// game's last multiplayer ascension), Quick Join and the chat, built from the hosting settings window's parts in the same
/// order (#170). [Next] hands the setup to the Lounge, which opens the game's own mode choice
/// (standard / daily / custom); the lobby that opens next starts with this setup (<see cref="HostSession.Bind"/>).
///
/// Nothing reaches Steam here: the room does not exist yet, so the code is only promised, and mods are changed in
/// [My Mods] or later in [Hosting Settings] (a change needs a restart). Like the code entry, the panel takes the list's
/// place on the Lounge screen and brings its own back button: Esc / B is [Cancel]. It stays (with what was chosen)
/// while the mode choice is on top, so going back there returns to it.
/// </summary>
internal sealed class RoomSetupPanel
{
    private const float PanelHalfWidth = 770; // as wide as the hosting settings: room for the banned-character tickboxes
    // 1080p: y 170-906, between the Lounge's title (y 140 and up) and the buttons (y 913 and down). #151: 36 px taller
    // than y 200-900 (and 2 px between lines, not 4) for the chat line, so fixed seats from a friends-only room still fit.
    private const float PanelTop = -370;
    private const float PanelBottom = 366;
    private const float LabelColumn = 300;
    private const int RowHeight = 64;

    public Control Root { get; }

    /// <summary>The setup last handed to hosting, while the mode choice (or the lobby it opened) is on top.</summary>
    public RoomSetup? Requested { get; set; }

    private readonly Action<RoomSetup> _onNext;
    private readonly HostSettingsPaginator? _visibility;
    private readonly Hint _who;
    private readonly InvisibleNote _invisible;
    private readonly NMegaLineEdit _titleEdit;
    private readonly Label _codeNote;
    private readonly AscensionRow _ascension;
    private readonly int _ascensionTop;
    private int _ascensionValue;
    private readonly DraftRuleTarget _rule;
    private readonly CharacterRuleSection _characters;
    private readonly NButton _nextButton;
    private readonly NButton _cancelButton;
    private readonly NBackButton? _back;

    private RoomVisibility _visibilityValue = RoomVisibility.Lounge;
    private bool _randomMatchValue = true;
    private bool _allowLowerValue;
    private readonly RandomMatchRow _randomMatch;
    private bool _roomChatValue = SpireLounge.Core.Chat.RoomChat.NewRoom; // #151: not remembered
    private readonly RoomChatRow _roomChat;

    /// <summary>Mode and ascension asked for by quick-join conditions (#25); null when the setup came from [Host a Room].</summary>
    private readonly RoomSetup? _preset;
    private string? _customTitle = HostSession.RememberedTitle();

    /// <param name="preset">
    /// "Host a room with these conditions" from [Quick Join] (#25): the character rule to start with, and the mode and
    /// ascension the room opens at. <paramref name="presetNote"/> says so in place of the mods note.
    /// </param>
    public RoomSetupPanel(Action<RoomSetup> onNext, Action onCancel, RoomSetup? preset = null, string? presetNote = null)
    {
        _onNext = onNext;
        _preset = preset;

        Root = new Control { Name = "SpireLoungeRoomSetup", MouseFilter = Control.MouseFilterEnum.Stop };
        Root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        NinePatchRect panel = UiKit.Panel(UiKit.PanelTint);
        UiKit.Place(panel, 0.5f, 0.5f, 0.5f, 0.5f, -PanelHalfWidth, PanelTop, PanelHalfWidth, PanelBottom);
        panel.MouseFilter = Control.MouseFilterEnum.Stop;
        Root.AddChild(panel);

        var margin = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 40);
        margin.AddThemeConstantOverride("margin_right", 40);
        margin.AddThemeConstantOverride("margin_top", 16);
        margin.AddThemeConstantOverride("margin_bottom", 18);
        panel.AddChild(margin);

        var column = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 2); // #25 quick join, #151 chat: more lines in about the same height
        margin.AddChild(column);

        Label title = UiKit.Label(LoungeText.Get("LIST.create"), UiKit.TitleFont, 40, UiKit.Gold, minSize: 24, outline: 12, outlineColor: UiKit.GoldOutline);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(title);
        column.AddChild(Divider(4));

        // Who can join: the hosting settings' paginator and line, the Lounge first chosen.
        HBoxContainer visRow = Row(LoungeText.Get("HOST.visibility"));
        _visibility = HostSettingsPaginator.Create(VisibilityOptions.Select(v => LoungeText.Get(VisibilityKey(v))).ToList(),
            Array.IndexOf(VisibilityOptions, _visibilityValue), OnVisibilityChanged, "SetupVisibilityPaginator");
        if (_visibility != null)
        {
            _visibility.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            visRow.AddChild(_visibility);
        }
        _who = new Hint("VisibilityHint"); // #92
        visRow.AddChild(_who.Root);
        column.AddChild(visRow);

        // Room name: the game's line edit, as in the hosting settings.
        HBoxContainer nameRow = Row(LoungeText.Get("HOST.roomName"));
        _titleEdit = new NMegaLineEdit
        {
            Text = ShownTitle(),
            MaxLength = LobbyLimits.TitleMaxChars,
            PlaceholderText = LoungeText.Get("HOST.titlePlaceholder"),
            CustomMinimumSize = new Vector2(0, 52),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            FocusMode = Control.FocusModeEnum.All,
            CaretBlink = true,
        };
        if (UiKit.RegularFont is { } font) _titleEdit.AddThemeFontOverride("font", font);
        _titleEdit.AddThemeFontSizeOverride("font_size", 26);
        _titleEdit.Connect(LineEdit.SignalName.TextSubmitted, Callable.From<string>(CommitTitle));
        _titleEdit.Connect(Control.SignalName.FocusExited, Callable.From(() => CommitTitle(_titleEdit.Text)));
        nameRow.AddChild(_titleEdit);
        column.AddChild(nameRow);

        // Character rule (#30): the same section, on a rule the room starts with.
        _rule = new DraftRuleTarget(preset?.Rule ?? CharacterRule.Free);
        _characters = new CharacterRuleSection(_rule, Row, Text, LabelColumn + 20);
        _characters.LayoutChanged += LinkFocus;
        column.AddChild(_characters.Root);

        // Ascension (#49): the game's last multiplayer ascension within the unlock, or what quick-join conditions asked
        // for. (The room code used to have this line; it is made with the room, so a note at the bottom says so now.)
        _ascensionTop = HostAscensions.Top(LobbyAscension.Unlocked());
        _ascensionValue = Math.Clamp(preset?.Ascension ?? LobbyAscension.NextRoomStart(), 0, _ascensionTop);
        _ascension = new AscensionRow(Row, Text, _ascensionValue, OnAscensionChanged, "SetupAscensionPaginator");
        // Take lower unlocks (#58): off for every new room; the line's note says what the choice means.
        _ascension.AddAllowLower(_allowLowerValue, allowed =>
        {
            _allowLowerValue = allowed;
            ShowAscension();
        });
        ShowAscension();
        column.AddChild(_ascension.Root);

        // Quick Join (#25): may random matching bring players in? On for every new room.
        _randomMatch = new RandomMatchRow(Row, Text, _randomMatchValue, allowed => _randomMatchValue = allowed);
        column.AddChild(_randomMatch.Root);

        // Chat (#151): the room chat and "ask the host", one switch. Off for every new room.
        _roomChat = new RoomChatRow(Row, _roomChatValue, on => _roomChatValue = on);
        column.AddChild(_roomChat.Root);

        // #92: a hint that turns into "?" (or back) adds or drops a controller stop on its line.
        _who.StopChanged += LinkFocus;
        _randomMatch.StopChanged += LinkFocus;
        _roomChat.StopChanged += LinkFocus;
        _ascension.StopChanged += LinkFocus;

        column.AddChild(Divider(6));

        // Mods: no checklist here (a change needs a restart); say where they are changed.
        // From quick-join conditions (#25): what the room opens with takes this line.
        Label mods = presetNote != null
            ? Text(presetNote, 22, UiKit.Gold)
            : Text(LoungeText.Format("SETUP.mods", ("myMods", LoungeText.Get("MODS.button")), ("hosting", LoungeText.Get("HOST.button"))), 22, UiKit.Muted);
        mods.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        // Room code: made with the lobby. Only rooms others can search for have one to show.
        _codeNote = Text(LoungeText.Get("SETUP.code"), 22, UiKit.Muted);
        _codeNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(_codeNote);
        // #48: Steam Invisible hides a friends-only room. Shown where the code note is (public rooms only), so the
        // window keeps its height.
        _invisible = new InvisibleNote(0);
        column.AddChild(_invisible.Root);
        column.AddChild(mods);

        // [Next] and [Cancel] where the list has its buttons, so the eye and the controller stay in the same place.
        _nextButton = UiKit.TextButton(LoungeText.Get("SETUP.next"), new Vector2(315, 78), primary: true, () => Later(Next));
        UiKit.Place(_nextButton, 0.5f, 1, 0.5f, 1, -335, -167, -20, -89);
        Root.AddChild(_nextButton);

        _cancelButton = UiKit.TextButton(LoungeText.Get("SETUP.cancel"), new Vector2(315, 78), primary: false, () => Later(onCancel));
        UiKit.Place(_cancelButton, 0.5f, 1, 0.5f, 1, 20, -167, 335, -89);
        Root.AddChild(_cancelButton);

        _back = UiKit.Instantiate<NBackButton>(UiKit.BackButtonScene);
        if (_back != null)
        {
            _back.Name = "BackButton";
            _back.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => Later(onCancel)));
            Root.AddChild(_back);
        }

        ShowVisibility();
    }

    /// <summary>Acting from a button's own signal could free it mid-signal, so act after the signal returns.</summary>
    private static void Later(Action action) => Callable.From(action).CallDeferred();

    public Control DefaultFocus => _visibility != null ? _visibility : _titleEdit;

    /// <summary>
    /// Call once <see cref="Root"/> is in the tree, and again whenever the Lounge comes back on top with the panel
    /// open: slides the back button in and takes over Esc / B.
    /// </summary>
    public void Activate()
    {
        _back?.Enable();
        _invisible.Show(_visibilityValue); // Steam status may have changed while another screen was on top
        LinkFocus();
    }

    /// <summary>Releases Esc / B: another screen is on top, or the panel is going away.</summary>
    public void Deactivate()
    {
        if (GodotObject.IsInstanceValid(_titleEdit) && _titleEdit.HasFocus()) CommitTitle(_titleEdit.Text);
        _back?.Disable();
    }

    /// <summary>The setup as chosen now.</summary>
    public RoomSetup Setup()
    {
        _characters.Flush(); // #104: a rule kind just turned to
        return new(_visibilityValue, _customTitle ?? "", _rule.Rule.IsFree ? null : _rule.Rule,
            RandomMatch: _randomMatchValue, Mode: _preset?.Mode, RoomChat: _roomChatValue,
            AllowLowerUnlock: _allowLowerValue && (_preset?.Mode is not { } m || RoomModes.UsesMultiplayerAscension(m, null)), // #124: not daily, Blitz, Dread
            Ascension: HostAscensions.ForSetup(_ascensionValue, _preset?.Mode, _ascensionTop));
    }

    private void Next()
    {
        try
        {
            if (!GodotObject.IsInstanceValid(Root)) return;
            CommitTitle(_titleEdit.Text);
            _onNext(Setup());
        }
        catch (Exception e)
        {
            LoungeLog.Error("room setup: next failed: " + e);
        }
    }

    // ───────────────────────────── values ─────────────────────────────

    private static readonly RoomVisibility[] VisibilityOptions =
        { RoomVisibility.FriendsOnly, RoomVisibility.Lounge, RoomVisibility.CodeOnly }; // the hosting settings' order

    private void OnVisibilityChanged(int index)
    {
        _visibilityValue = VisibilityOptions[Math.Clamp(index, 0, VisibilityOptions.Length - 1)];
        ShowVisibility();
    }

    private void OnAscensionChanged(int index)
    {
        _ascensionValue = Math.Clamp(index, 0, _ascensionTop);
    }

    /// <summary>
    /// A daily challenge from quick-join conditions: the day sets it. Otherwise the host picks; the mode choice comes
    /// next, where a daily challenge would ignore it, so say so unless the mode is already known.
    /// </summary>
    private void ShowAscension()
    {
        RoomGameMode? mode = _preset?.Mode;
        if (mode == RoomGameMode.Daily)
        {
            _ascension.ShowAllowLower(false);
            _ascension.ShowFixed(_ascensionValue, LoungeText.Get("ASC.byDaily"));
            return;
        }
        if (mode is RoomGameMode.Blitz or RoomGameMode.Dread)
        {
            // #124: Blitz opens at the game's last Blitz ascension (its own unlock), Dread at 10; set in the lobby.
            _ascension.ShowAllowLower(false);
            _ascension.ShowFixed(mode == RoomGameMode.Dread ? 10 : GameCompat.MyPreferredBlitzAscension() ?? 0, LoungeText.Get("ASC.byMode"));
            return;
        }
        // Take lower unlocks (#58) means something once there is an ascension to keep.
        bool changed = _ascension.ShowAllowLower(_ascensionTop > 0);
        string? note = _ascensionTop == 0 ? LoungeText.Get("ASC.locked")
            : _allowLowerValue ? LoungeText.Get("ASC.allowLowerOn")
            : mode == null ? LoungeText.Get("ASC.dailyNote")
            : LoungeText.Get("ASC.allowLowerOff");
        changed |= _ascension.ShowChoice(_ascensionValue, _ascensionTop, note);
        if (changed && Root.IsInsideTree()) LinkFocus();
    }

    private void ShowVisibility()
    {
        _who.Show(LoungeText.Get(WhoKey(_visibilityValue)), _visibilityValue == RoomVisibility.FriendsOnly ? UiKit.Cream : UiKit.Good);
        _codeNote.Visible = _visibilityValue.IsPublic();
        _randomMatch.Show(_visibilityValue);
        _invisible.Show(_visibilityValue);
    }

    /// <summary>
    /// Like the hosting settings (#16): empty or the default title in any language means "no name of my own", shown
    /// as the default and published empty. The room remembers a name of its own for next time once it opens.
    /// </summary>
    private void CommitTitle(string text)
    {
        string clean = TextSanitizer.CleanText(text, LobbyLimits.TitleMaxChars);
        _customTitle = clean.Length == 0 || HostSession.IsDefaultTitle(clean) ? null : clean;
        string shown = ShownTitle();
        if (_titleEdit.Text != shown) _titleEdit.Text = shown;
    }

    private string ShownTitle() => _customTitle ?? HostSession.LocalDefaultTitle();

    private static string VisibilityKey(RoomVisibility v) => v switch
    {
        RoomVisibility.Lounge => "HOST.vis.lounge",
        RoomVisibility.CodeOnly => "HOST.vis.code",
        _ => "HOST.vis.friends",
    };

    private static string WhoKey(RoomVisibility v) => v switch
    {
        RoomVisibility.Lounge => "HOST.who.lounge",
        RoomVisibility.CodeOnly => "HOST.who.code",
        _ => "HOST.who.friends",
    };

    // ───────────────────────────── focus ─────────────────────────────

    /// <summary>
    /// Top to bottom, line by line, then [Next] / [Cancel] (left / right between them).
    /// Every neighbour is set, so a controller never wanders onto the hidden list below.
    /// </summary>
    private void LinkFocus()
    {
        if (!Root.IsInsideTree()) return;
        var lines = new List<List<Control>>();
        if (_visibility != null) lines.Add(_who.WithStop(new List<Control> { _visibility }));
        lines.Add(new List<Control> { _titleEdit });
        lines.AddRange(_characters.FocusRows());
        if (_ascension.FocusStops() is { Count: > 0 } asc) lines.Add(asc);
        lines.Add(_randomMatch.FocusStops());
        lines.Add(_roomChat.FocusStops());
        FocusLines.Link(lines, new List<Control> { _nextButton, _cancelButton });
    }

    // ───────────────────────────── building blocks (the hosting settings' look) ─────────────────────────────

    internal static HBoxContainer Row(string label)
    {
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(0, RowHeight) };
        row.AddThemeConstantOverride("separation", 20);
        Label name = UiKit.Label(label, UiKit.BoldFont, 26, UiKit.Gold, minSize: 16, outline: 8, outlineColor: UiKit.GoldOutline);
        name.CustomMinimumSize = new Vector2(LabelColumn, 0);
        name.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        row.AddChild(name);
        return row;
    }

    internal static Label Text(string text, int size, Color color)
    {
        Label l = UiKit.Label(text, UiKit.RegularFont, size, color, minSize: 14, outline: 8, outlineColor: new Color(0, 0, 0, 0.6f));
        l.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        return l;
    }

    internal static Control Divider(int top)
    {
        var box = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        box.AddThemeConstantOverride("margin_top", top);
        box.AddThemeConstantOverride("margin_bottom", 4);
        box.AddChild(new ColorRect
        {
            Color = new Color(UiKit.Gold, 0.35f),
            CustomMinimumSize = new Vector2(0, 2),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        return box;
    }
}
