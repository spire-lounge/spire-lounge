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
/// The room setup (#36): what [Host a Room] in the Lounge opens first. Who can join, the room name, the character rule,
/// the ascension (#49), Quick Join and the chat, built from the hosting settings window's parts in the same order (#170).
/// It starts like the last room opened from here (#205, <see cref="LastRoom"/>): its values are on screen before anything
/// opens. [Reset] puts the first-time values back (Lounge, default name, no rule). [Next] hands the setup to the Lounge,
/// which opens the game's own mode choice (standard / daily / custom); the lobby that opens next starts with this setup
/// (<see cref="HostSession.Bind"/>).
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
    private readonly NButton? _resetButton;
    private readonly int _ascensionStart;
    private readonly Label _people;

    private RoomVisibility _visibilityValue;
    private bool _randomMatchValue;
    private bool _allowLowerValue;
    private readonly RandomMatchRow _randomMatch;
    private bool _roomChatValue;
    private readonly RoomChatRow _roomChat;

    /// <summary>Mode and ascension asked for by quick-join conditions (#25); null when the setup came from [Host a Room].</summary>
    private readonly RoomSetup? _preset;
    private string? _customTitle = HostSession.RememberedTitle();

    /// <summary>Where the autotest kit makes the window fail (#222, <c>pretend setupFails</c>): never outside a test run.</summary>
    internal enum PretendFailure { None, Building, Shown }

    /// <summary><see cref="PretendFailure.Building"/>: almost built, not on screen yet. <see cref="PretendFailure.Shown"/>: on screen, the list hidden, the focus in it.</summary>
    internal static PretendFailure PretendFails { get; set; }

    /// <param name="root">An empty control to build in: the caller frees it if this fails halfway (#222).</param>
    /// <param name="preset">
    /// "Host a room with these conditions" from [Quick Join] (#25): the character rule to start with, and the mode and
    /// ascension the room opens at. <paramref name="presetNote"/> says so in place of the mods note. One without any of
    /// them is a room for the people who wait (#199). Either way the last room (#205) is neither used nor replaced.
    /// </param>
    public RoomSetupPanel(Control root, Action<RoomSetup> onNext, Action onCancel, RoomSetup? preset = null, string? presetNote = null)
    {
        _onNext = onNext;
        _preset = preset;
        _ascensionTop = HostAscensions.Top(LobbyAscension.Unlocked());
        _ascensionStart = LobbyAscension.NextRoomStart();

        // #205: the last room's values; a room for quick-join conditions starts as a first one, with only the conditions.
        LastRoom start = preset == null && LastRoomStore.Current is { } last
            ? LastRooms.Usable(last, LobbyCharacters.StandardCatalog(randomSelectable: true), _ascensionTop)
            : LastRoom.Default;
        _visibilityValue = start.Visibility;
        _allowLowerValue = start.AllowLowerUnlock;
        _randomMatchValue = start.RandomMatch;
        _roomChatValue = start.RoomChat;

        Root = root;
        Root.Name = "SpireLoungeRoomSetup";
        Root.MouseFilter = Control.MouseFilterEnum.Stop;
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
        // #205: as wide as its words (in a container a label that isn't cut keeps its full size, UiKit.FitText), so its box
        // leaves both corners of this line free: [Reset] on the left.
        title.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        column.AddChild(title);
        column.AddChild(Divider(4));

        // #205 [Reset]: in the panel's corner beside the title, so no line moves. Not with quick-join conditions, whose
        // values belong to this one room.
        if (preset == null)
        {
            _resetButton = UiKit.HugButton(LoungeText.Get("FILTER.reset"), 52, 160, 360, primary: false, () => Later(Reset), out _, fontSize: 24);
            _resetButton.Name = "SetupReset";
            _resetButton.Position = new Vector2(40, 13);
            panel.AddChild(_resetButton);
        }

        // #199: how many wait for a room, in the panel's corner beside the title: no line of its own.
        _people = Text("", 24, UiKit.Gold);
        _people.Name = "SetupPeople";
        _people.HorizontalAlignment = HorizontalAlignment.Right;
        UiKit.Place(_people, 1, 0, 1, 0, -460, 22, -44, 62);
        panel.AddChild(_people);
        ShowPeople();

        // Who can join: the hosting settings' paginator and line.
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
        _rule = new DraftRuleTarget(preset != null ? preset.Rule ?? CharacterRule.Free : start.Rule);
        _characters = new CharacterRuleSection(_rule, Row, Text, LabelColumn + 20);
        _characters.LayoutChanged += LinkFocus;
        _characters.LayoutChanged += ShowReset; // a kind just turned to, before the rule follows it
        _rule.Changed += ShowReset;
        column.AddChild(_characters.Root);

        // Ascension (#49): the game's last multiplayer ascension within the unlock, or what quick-join conditions asked
        // for. (The room code used to have this line; it is made with the room, so a note at the bottom says so now.)
        _ascensionValue = Math.Clamp(preset?.Ascension ?? _ascensionStart, 0, _ascensionTop);
        _ascension = new AscensionRow(Row, Text, _ascensionValue, OnAscensionChanged, "SetupAscensionPaginator");
        // Take lower unlocks (#58): the line's note says what the choice means.
        _ascension.AddAllowLower(_allowLowerValue, allowed =>
        {
            _allowLowerValue = allowed;
            ShowAscension();
            ShowReset();
        });
        ShowAscension();
        column.AddChild(_ascension.Root);

        // Quick Join (#25): may random matching bring players in?
        _randomMatch = new RandomMatchRow(Row, Text, _randomMatchValue, allowed =>
        {
            _randomMatchValue = allowed;
            ShowReset();
        });
        column.AddChild(_randomMatch.Root);

        // Chat (#151): the room chat and "ask the host", one switch.
        _roomChat = new RoomChatRow(Row, _roomChatValue, on =>
        {
            _roomChatValue = on;
            ShowReset();
        });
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
        if (PretendFails == PretendFailure.Building) throw new InvalidOperationException("the autotest kit's stand-in for a window that can't open");

        ShowVisibility();
        ShowReset();
    }

    /// <summary>#199: the people who wait for a room now; nothing while nobody does.</summary>
    public void ShowPeople()
    {
        int people = Wait.WaitCrowd.Others;
        _people.Visible = people > 0;
        if (people > 0) UiKit.SetText(_people, LoungeText.Format("WAIT.people", ("count", people)));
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
        if (GodotObject.IsInstanceValid(_back)) _back!.Disable(); // #222: the window may be gone already, and a dead node throws
    }

    /// <summary>The setup as chosen now.</summary>
    public RoomSetup Setup()
    {
        _characters.Flush(); // #104: a rule kind just turned to
        return new(_visibilityValue, _customTitle ?? "", _rule.Rule.IsFree ? null : _rule.Rule,
            RandomMatch: _randomMatchValue, Mode: _preset?.Mode, RoomChat: _roomChatValue, Remember: _preset == null, // #205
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

    // ───────────────────────────── [Reset] (#205) ─────────────────────────────

    /// <summary>
    /// Everything as [Host a Room] starts without a remembered room: <see cref="LastRoom.Default"/>, the default name, and
    /// the ascension the panel opened with (the game's own memory). The remembered room itself changes only when a room opens.
    /// </summary>
    private void Reset()
    {
        try
        {
            if (!GodotObject.IsInstanceValid(Root)) return;
            CommitTitle(_titleEdit.Text); // still being typed
            if (AtFirstValues) return;
            LastRoom first = LastRoom.Default;
            CommitTitle("");
            _visibilityValue = first.Visibility;
            _visibility?.Show(Array.IndexOf(VisibilityOptions, _visibilityValue));
            _rule.SetRule(first.Rule);
            _characters.Reload();
            _ascensionValue = _ascensionStart;
            _allowLowerValue = first.AllowLowerUnlock;
            _ascension.SetAllowLower(_allowLowerValue);
            ShowAscension();
            _randomMatchValue = first.RandomMatch;
            _randomMatch.SetValue(_randomMatchValue);
            _roomChatValue = first.RoomChat;
            _roomChat.Show(_roomChatValue);
            ShowVisibility();
            ShowReset();
            LinkFocus();
            LoungeLog.Info("room setup: reset");
        }
        catch (Exception e)
        {
            LoungeLog.Error("room setup: reset failed: " + e);
        }
    }

    /// <summary>True while the panel shows what [Reset] would.</summary>
    private bool AtFirstValues =>
        Shown.Equals(LastRoom.Default) && _characters.ShowsFree && _customTitle == null && _ascensionValue == _ascensionStart;

    /// <summary>
    /// [Reset] is dim while there is nothing to reset. It stays in its place and in the controller's way (like [New Code]
    /// in the hosting settings), so pressing it doesn't leave the focus nowhere.
    /// </summary>
    private void ShowReset()
    {
        if (_resetButton == null || !GodotObject.IsInstanceValid(_resetButton)) return;
        _resetButton.Modulate = AtFirstValues ? new Color(1, 1, 1, 0.45f) : Colors.White;
    }

    // Read by the autotest kit: the values on screen, the host's own name (null = the default) and [Reset] (null = not there).
    internal LastRoom Shown => new(_visibilityValue, _rule.Rule, _allowLowerValue, _randomMatchValue, _roomChatValue);
    internal string? OwnTitle => _customTitle;
    internal int Ascension => _ascensionValue;
    internal bool? CanReset => _resetButton == null ? null : !AtFirstValues;

    // ───────────────────────────── values ─────────────────────────────

    private static readonly RoomVisibility[] VisibilityOptions =
        { RoomVisibility.FriendsOnly, RoomVisibility.Lounge, RoomVisibility.CodeOnly }; // the hosting settings' order

    private void OnVisibilityChanged(int index)
    {
        _visibilityValue = VisibilityOptions[Math.Clamp(index, 0, VisibilityOptions.Length - 1)];
        ShowVisibility();
        ShowReset();
    }

    private void OnAscensionChanged(int index)
    {
        _ascensionValue = Math.Clamp(index, 0, _ascensionTop);
        ShowReset();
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
        ShowReset();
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
    /// [Reset], then top to bottom, line by line, then [Next] / [Cancel] (left / right between them).
    /// Every neighbour is set, so a controller never wanders onto the hidden list below.
    /// </summary>
    private void LinkFocus()
    {
        if (!Root.IsInsideTree()) return;
        var lines = new List<List<Control>>();
        if (_resetButton != null) lines.Add(new List<Control> { _resetButton });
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
