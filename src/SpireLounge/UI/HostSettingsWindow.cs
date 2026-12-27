using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using SpireLounge.Core;
using SpireLounge.Game;
using SpireLounge.Host;
using SpireLounge.Localization;
using SpireLounge.Steam;

namespace SpireLounge.UI;

/// <summary>
/// The hosting settings window (issue #15), opened from the [Hosting Settings] button on a lobby screen this player
/// hosts: who can join, the room name, the room code with [Copy], the character rule, the ascension, Quick Join, the chat,
/// the players and the mods. The mods are one line with [Mods] (#170), which turns the window into the Lounge's mods page
/// (<see cref="ModsView"/>, [Apply and Quit] is there); Back returns to the settings, which show what is still to apply.
///
/// It lies over the lobby screen as a modal of its own rather than in the game's NModalContainer, so the game's
/// own popups (a network error, a player leaving) still open above it. While it is open:
/// the screen is dimmed and takes no clicks; the game's hotkeys are blocked with the game's own
/// NHotkeyManager.AddBlockingScreen, and the window's back button is bound on top, so Esc / B closes the window
/// only; controller focus moves between the window's controls only (every neighbour is set explicitly).
/// Room names come from the player but are still shown only in plain Labels / the line edit (design doc §7.1).
/// #117: the window is as tall as the screen. #170: the settings show without scrolling for a host alone, and for a full
/// room with a free character rule; seat lines on top of four players scroll (<see cref="HostSettingsFit"/>).
/// </summary>
internal sealed class HostSettingsWindow
{
    private const float PanelWidth = 1540;
    // #117: as tall as the screen lets it, clear of the back button's row: 1080p y 50-950 (900, as before), 16:10 50-1070.
    private const float PanelTop = 50;
    private const float PanelBottom = 130;
    // #170: as tight as the room setup, so a host alone with fixed seats, or four players with a
    // free rule (710 px of about 725), shows whole at 1080p.
    private const int MarginTop = 12;
    private const int MarginBottom = 18;
    private const int LineGap = 2;
    private const float LabelColumn = 300;
    private const int RowHeight = 64;

    public Control Root { get; }

    private readonly NSubmenu _screen;
    private readonly HostSession _session;
    private readonly Action _onClosed;
    private readonly HostSettingsPaginator? _visibility;
    private readonly Hint _who;
    private readonly InvisibleNote _invisible;
    private readonly NMegaLineEdit _titleEdit;
    private readonly Label _codeRowName;
    private readonly Label _code;
    private readonly NButton _copyButton;
    private readonly NButton _newCodeButton;
    private readonly NButton _linkButton;
    private readonly Label _copied;
    private int _noteTimer;
    private readonly RandomMatchRow _randomMatch;
    private readonly RoomChatRow _roomChat;
    private readonly AscensionRow _ascension;
    private readonly ParticipantRows _members;
    private readonly CharacterRuleSection _characters;
    private readonly Control _panel;
    private readonly Control _column;
    private readonly ScrollContainer _settingsScroll;
    private readonly Control _settings;
    private bool _fitQueued;
    private bool _scrolledOnce;
    private readonly ModChecklistModel _mods; // #170: keeps the ticks while the mods page is closed
    private readonly Label _modsOn;
    private readonly NButton _modsButton;
    private readonly Label _modsNote;
    private ModsView? _modsView;
    private readonly NButton _closeButton;
    private readonly NBackButton? _back;
    private bool _closed;
    private bool _showingFailure;

    private HostSettingsWindow(NSubmenu screen, HostSession session, Action onClosed)
    {
        _screen = screen;
        _session = session;
        _onClosed = onClosed;

        Root = new Control { Name = "SpireLoungeHostSettings", MouseFilter = Control.MouseFilterEnum.Stop };
        Root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        // Dims the lobby screen and eats its clicks, like the game's modal backstop.
        var dim = new ColorRect { Color = new Color(0, 0, 0, 0.7f), MouseFilter = Control.MouseFilterEnum.Stop };
        dim.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        Root.AddChild(dim);

        NinePatchRect panel = UiKit.Panel(UiKit.PanelTint);
        // x 190-1730, clear of the back button in the bottom-left corner; the height follows the screen (#117).
        UiKit.Place(panel, 0.5f, 0f, 0.5f, 1f, -PanelWidth / 2, PanelTop, PanelWidth / 2, -PanelBottom);
        panel.MouseFilter = Control.MouseFilterEnum.Stop;
        Root.AddChild(panel);
        _panel = panel;

        var margin = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 40);
        margin.AddThemeConstantOverride("margin_right", 40);
        margin.AddThemeConstantOverride("margin_top", MarginTop);
        margin.AddThemeConstantOverride("margin_bottom", MarginBottom);
        panel.AddChild(margin);

        var outer = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        outer.AddThemeConstantOverride("separation", 4);
        margin.AddChild(outer);
        _column = outer;

        Label title = UiKit.Label(LoungeText.Get("HOST.window"), UiKit.TitleFont, 40, UiKit.Gold, minSize: 24, outline: 12, outlineColor: UiKit.GoldOutline);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        outer.AddChild(title);
        outer.AddChild(Divider(4));

        // #117: the settings scroll in a box of their own when they don't fit (HostSettingsFit); a controller's focus
        // scrolls them along.
        _settingsScroll = new ScrollContainer
        {
            Name = "SpireLoungeHostSettingsScroll",
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true,
            MouseFilter = Control.MouseFilterEnum.Pass,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        outer.AddChild(_settingsScroll);
        var column = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", LineGap);
        _settingsScroll.AddChild(column);
        _settings = column;

        // Who can join: the game's paginator, then a line saying what that means.
        HBoxContainer visRow = Row(LoungeText.Get("HOST.visibility"));
        _visibility = HostSettingsPaginator.Create(VisibilityOptions().Select(v => LoungeText.Get(VisibilityKey(v))).ToList(),
            VisibilityIndex(CurrentVisibility()), OnVisibilityChanged);
        if (_visibility != null)
        {
            _visibility.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            visRow.AddChild(_visibility);
        }
        _who = new Hint("VisibilityHint"); // #92
        visRow.AddChild(_who.Root);
        column.AddChild(visRow);
        _invisible = new InvisibleNote(LabelColumn + 20); // #48: Steam Invisible hides a friends-only room
        column.AddChild(_invisible.Root);

        // Room name: the game's line edit (per-language font, Steam Deck keyboard).
        HBoxContainer nameRow = Row(LoungeText.Get("HOST.roomName"));
        _titleEdit = new NMegaLineEdit
        {
            Text = session.Title,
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
        // Enter ends editing (the game's line edit), but focus stays here so a controller can move on inside the window.
        _titleEdit.Connect(LineEdit.SignalName.TextSubmitted, Callable.From<string>(CommitTitle));
        _titleEdit.Connect(Control.SignalName.FocusExited, Callable.From(() => CommitTitle(_titleEdit.Text)));
        nameRow.AddChild(_titleEdit);
        column.AddChild(nameRow);

        // Room code, large and gold, with [Copy Code], [New Code] and [Copy Link] (#163). A friends-only room, which
        // nobody can search for, has no code: the line is then the Steam link's alone.
        HBoxContainer codeRow = Row(LoungeText.Get("HOST.code"));
        _codeRowName = codeRow.GetChild<Label>(0);
        _code = UiKit.Label("", UiKit.TitleFont, 44, UiKit.Gold, minSize: 28, outline: 12, outlineColor: UiKit.GoldOutline);
        _code.CustomMinimumSize = new Vector2(220, 0); // 260 until #163: room for [Copy Link] in the longest languages
        codeRow.AddChild(_code);
        _copyButton = UiKit.HugButton(LoungeText.Get("HOST.copyCode"), 60, 150, 250, primary: false, CopyCode, out _, fontSize: 24);
        _copyButton.Name = "CodeCopy";
        _copyButton.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        codeRow.AddChild(_copyButton);
        // #132: a new code for this room when the old one leaked; players already in stay.
        _newCodeButton = UiKit.HugButton(LoungeText.Get("HOST.newCode"), 60, 150, 250, primary: false, NewCode, out _, fontSize: 24);
        _newCodeButton.Name = "CodeNew";
        _newCodeButton.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        codeRow.AddChild(_newCodeButton);
        _linkButton = UiKit.HugButton(LoungeText.Get("HOST.copyLink"), 60, 150, 250, primary: false, CopyLink, out _, fontSize: 24);
        _linkButton.Name = "LinkCopy";
        _linkButton.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        codeRow.AddChild(_linkButton);
        _copied = Text(LoungeText.Get("HOST.copied"), 22, UiKit.Good);
        _copied.Name = "CodeNote";
        _copied.Visible = false;
        codeRow.AddChild(_copied);
        column.AddChild(codeRow);
        session.CodeChanged += OnCodeChanged;
        StreamerMode.Changed += OnStreamerModeChanged;
        Root.Connect(Node.SignalName.TreeExiting, Callable.From(() =>
        {
            session.CodeChanged -= OnCodeChanged;
            StreamerMode.Changed -= OnStreamerModeChanged;
        }));

        // Character rule (#30): in effect at once, no restart.
        _characters = new CharacterRuleSection(new SessionRuleTarget(session), Row, Text, LabelColumn + 20);
        _characters.LayoutChanged += LinkFocus;
        column.AddChild(_characters.Root);
        session.CharacterRuleChanged += OnCharacterRuleChanged;
        Root.Connect(Node.SignalName.TreeExiting, Callable.From(() => session.CharacterRuleChanged -= OnCharacterRuleChanged));

        // Ascension (#49): the game's ascension panel, both ways. A change goes through the panel (players see it at
        // once); a change from a join that lowers the cap shows on the next refresh.
        _ascension = new AscensionRow(Row, Text, LobbyScreens.Ascension(session.Lobby.Lobby), OnAscensionChanged, "AscensionPaginator");
        // Take lower unlocks (#58): in effect at once (the cap follows, players' screens too).
        _ascension.AddAllowLower(session.AllowLowerUnlock, allowed =>
        {
            session.SetAllowLowerUnlock(allowed);
            if (ShowAscension()) LinkFocus();
        });
        column.AddChild(_ascension.Root);

        // Quick Join (#25): may random matching bring players in? Only a new-run lobby is ever a candidate.
        _randomMatch = new RandomMatchRow(Row, Text, session.RandomMatch, allowed => session.SetRandomMatch(allowed));
        _randomMatch.Root.Visible = LobbyScreens.Stage(session.Lobby.Lobby) == RoomStage.Lobby;
        column.AddChild(_randomMatch.Root);

        // Chat (#151): the room chat and "ask the host", in effect at once for everyone (a saved run's lobby too).
        _roomChat = new RoomChatRow(Row, session.RoomChat, on => session.SetRoomChat(on));
        column.AddChild(_roomChat.Root);

        // #92: a hint that turns into "?" (or back) adds or drops a controller stop on its line.
        _who.StopChanged += LinkFocus;
        _randomMatch.StopChanged += LinkFocus;
        _roomChat.StopChanged += LinkFocus;
        _ascension.StopChanged += LinkFocus;

        // The players, one line each (#58 unlocks, #65 language; #82 sending away is in the name menu). Above the mods (#170):
        // with people in the room the host looks for them, hardly ever for the mods.
        _members = new ParticipantRows(session, LabelColumn + 20);
        _members.LayoutChanged += LinkFocus;
        column.AddChild(_members.Root);

        // Mods (#170): how many are on, [Mods] (the page with the list), and what is ticked but not applied yet. A lobby
        // that continues a saved run shows the list, but the save's mods stay as they are.
        _mods = ModChecklist.Read(readOnly: LobbyScreens.Stage(session.Lobby.Lobby) == RoomStage.Loaded);
        HBoxContainer modsRow = Row(LoungeText.Get("HOST.mods"));
        _modsOn = Text("", 26, UiKit.Cream);
        _modsOn.Name = "ModsOn";
        _modsOn.CustomMinimumSize = new Vector2(220, 0); // as the code above: the buttons line up
        modsRow.AddChild(_modsOn);
        _modsButton = UiKit.HugButton(LoungeText.Get("HOST.mods"), 60, 150, 250, primary: false, () => Later(OpenMods), out _, fontSize: 24);
        _modsButton.Name = "ModsButton";
        _modsButton.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        modsRow.AddChild(_modsButton);
        _modsNote = Text("", 22, UiKit.Muted);
        _modsNote.Name = "ModsNote";
        modsRow.AddChild(_modsNote);
        column.AddChild(modsRow);
        ShowMods();

        _closeButton = UiKit.TextButton(LoungeText.Get("HOST.close"), new Vector2(300, 70), primary: false, () => Later(Close));
        _closeButton.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        _closeButton.SizeFlagsVertical = Control.SizeFlags.Expand | Control.SizeFlags.ShrinkEnd; // at the window's foot
        outer.AddChild(_closeButton);

        _back = UiKit.Instantiate<NBackButton>(UiKit.BackButtonScene);
        if (_back != null)
        {
            _back.Name = "BackButton";
            _back.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => Later(Back)));
            Root.AddChild(_back);
        }

        Refresh();

        // #117: fit again whenever the window or the settings change size.
        _panel.Connect(Control.SignalName.Resized, Callable.From(QueueFit));
        _column.Connect(Control.SignalName.MinimumSizeChanged, Callable.From(QueueFit));
        _settings.Connect(Control.SignalName.MinimumSizeChanged, Callable.From(QueueFit));
    }

    /// <summary>Opens the window over <paramref name="screen"/> and moves focus into it.</summary>
    public static HostSettingsWindow Open(NSubmenu screen, HostSession session, Action onClosed)
    {
        var window = new HostSettingsWindow(screen, session, onClosed);
        screen.AddChild(window.Root);
        NHotkeyManager.Instance?.AddBlockingScreen(window.Root);
        // However the window goes (closed, or freed along with the lobby screen), the game's hotkeys come back.
        Control root = window.Root;
        root.Connect(Node.SignalName.TreeExiting, Callable.From(() => NHotkeyManager.Instance?.RemoveBlockingScreen(root)));
        window._back?.Enable(); // bound after the block, so Esc / B reaches this window only
        window.Fit();
        window.LinkFocus();
        window.DefaultFocus.GrabFocus();
        // #117 (test-048 run 1): the focus scrolled the box while it was still being sized, hiding "Who can join".
        // Start at the top, after the focus's own scroll (deferred too) has run.
        Callable.From(window.ScrollToTop).CallDeferred();
        LoungeLog.Info("hosting settings opened");
        return window;
    }

    public bool IsOpen => !_closed && GodotObject.IsInstanceValid(Root);

    /// <summary>Closes the window and gives Esc / B and the hotkeys back to the lobby screen.</summary>
    public void Close()
    {
        if (_closed) return;
        _closed = true;
        if (GodotObject.IsInstanceValid(_titleEdit) && _titleEdit.HasFocus()) CommitTitle(_titleEdit.Text);
        _characters.Flush(); // #104: a rule kind the host just turned to
        _back?.Disable();
        if (GodotObject.IsInstanceValid(Root))
        {
            Root.GetParent()?.RemoveChild(Root); // TreeExiting removes the hotkey block
            Root.QueueFree();
        }
        LoungeLog.Info("hosting settings closed");
        _onClosed();
    }

    /// <summary>Esc / B: from the mods page to the settings, from there out (the restart question is the game's popup, which has its own).</summary>
    private void Back()
    {
        if (_modsView != null) CloseMods();
        else Close();
    }

    private Control DefaultFocus => _visibility != null ? _visibility : _titleEdit;

    /// <summary>Closing frees the button whose signal is running, so act after the signal returns.</summary>
    private static void Later(Action action) => Callable.From(action).CallDeferred();

    // ───────────────────────────── state ─────────────────────────────

    /// <summary>Follows the lobby: who can join, the code, and Steam failures. Called every second by the host panel.</summary>
    public void Refresh()
    {
        if (_closed) return;
        RoomVisibility v = CurrentVisibility();
        if (_visibility != null && _visibility.IsNodeReady() && !_visibility.HasFocus() && _visibility.Index != VisibilityIndex(v))
        {
            _visibility.Show(VisibilityIndex(v));
        }
        if (!_showingFailure)
        {
            _who.Show(LoungeText.Get(WhoKey(v)), v == RoomVisibility.FriendsOnly ? UiKit.Cream : UiKit.Good);
        }
        string? code = CodeFor(v);
        bool showCode = code != null;
        if (_copyButton.Visible != showCode)
        {
            foreach (Control c in new Control[] { _code, _copyButton, _newCodeButton }) c.Visible = showCode;
            UiKit.SetText(_codeRowName, LoungeText.Get(showCode ? "HOST.code" : "HOST.link"));
            LinkFocus();
        }
        if (code != null) UiKit.SetText(_code, ShownCode(code));
        ShowNewCodeState();
        _randomMatch.Show(v);
        _roomChat.Show(_session.RoomChat);
        _invisible.Show(v);
        if (ShowAscension()) LinkFocus();
        if (!_titleEdit.HasFocus() && _titleEdit.Text != _session.Title) _titleEdit.Text = _session.Title;
        _characters.Refresh();
    }

    private void OnVisibilityChanged(int index)
    {
        RoomVisibility want = VisibilityOptions()[Math.Clamp(index, 0, VisibilityOptions().Count - 1)];
        CommitTitle(_titleEdit.Text);
        bool ok = want == CurrentVisibility() || ApplyVisibility(want);
        if (!ok)
        {
            _showingFailure = true;
            _who.Show(LoungeText.Get("HOST.failed"), UiKit.Bad);
            Root.GetTree().CreateTimer(4.0).Connect(SceneTreeTimer.SignalName.Timeout, Callable.From(() =>
            {
                _showingFailure = false;
                if (!_closed) Refresh();
            }));
        }
        // The paginator already shows the new value; if Steam refused, the lobby did not move, so show where it is.
        _visibility?.Show(VisibilityIndex(CurrentVisibility()));
        Refresh();
    }

    // ───────────────────────────── ascension (#49) ─────────────────────────────

    /// <summary>Follows the lobby: its ascension, the cap (the lowest unlock among the players) and who sets it.</summary>
    /// <returns>True when the line's controller stop came or went.</returns>
    private bool ShowAscension()
    {
        object lobby = _session.Lobby.Lobby;
        int value = LobbyScreens.Ascension(lobby);
        _members.Refresh();
        switch (HostAscensions.Source(LobbyScreens.Mode(lobby), LobbyScreens.Stage(lobby)))
        {
            case AscensionSource.Daily:
                return _ascension.ShowAllowLower(false) | _ascension.ShowFixed(value, LoungeText.Get("ASC.byDaily"));
            case AscensionSource.Save:
                return _ascension.ShowAllowLower(false) | _ascension.ShowFixed(value, LoungeText.Get("ASC.bySave"));
            case AscensionSource.Mode: // #124: Dread is 10
                return _ascension.ShowAllowLower(false) | _ascension.ShowFixed(value, LoungeText.Get("ASC.byMode"));
        }
        int cap = LobbyAscension.Max(lobby);
        int mine = HostAscensions.Top(LobbyAscension.Unlocked(lobby));
        // "Take lower unlocks" is for the multiplayer unlock only, not Blitz's own (#124).
        bool changed = _ascension.ShowAllowLower(mine > 0 && lobby is StartRunLobby s && GameCompat.UsesMultiplayerAscension(s));
        // Who holds the room down is on the players' line below (#58: "Moonfox's unlock: up to 3").
        string note = mine == 0 ? LoungeText.Get("ASC.locked")
            : cap < mine ? LoungeText.Format("ASC.capped", ("max", cap))
            : _session.AllowLowerUnlock ? LoungeText.Get("ASC.allowLowerOn")
            : LoungeText.Get("ASC.live");
        return changed | _ascension.ShowChoice(value, cap, note);
    }

    private static string MemberName(ulong id) => ParticipantRows.MemberName(id);

    private void OnAscensionChanged(int index)
    {
        if (_closed) return;
        LobbyAscension.Set(_session.Lobby, index);
        // The paginator already shows the new value; show where the lobby is (the same, unless the game refused).
        if (ShowAscension()) LinkFocus();
        _ascension.Paginator?.Show(LobbyScreens.Ascension(_session.Lobby.Lobby));
        _session.Sync(); // sl.asc for the Lounge list now, not on the next heartbeat
    }

    private void CommitTitle(string text)
    {
        _session.SetTitle(text);
        if (_titleEdit.Text != _session.Title) _titleEdit.Text = _session.Title;
    }

    private void CopyCode()
    {
        // #132: not while a new code is on its way (the old one no longer finds the room).
        if (_session.RenewingCode || CodeFor(CurrentVisibility()) is not { } code) return;
        StreamerMode.Copy(code, "hosting settings");
        ShowNote(LoungeText.Get("HOST.copied"));
    }

    /// <summary>#163: the Steam join link, in every room.</summary>
    private void CopyLink()
    {
        if (StreamerMode.CopyLink(_session, "hosting settings")) ShowNote(LoungeText.Get("HOST.copied"));
    }

    /// <summary>#132 [New Code]: the code row says "Code changed" once it is out (in streamer mode the masked code looks the same).</summary>
    private void NewCode()
    {
        if (!_session.RenewCode()) return;
        _wantsNewCodeNote = true;
        _copied.Visible = false;
        ShowNewCodeState();
    }

    private bool _wantsNewCodeNote;

    /// <summary>The session's code changed: a new code from [New Code], or a clash on the first publish (#16).</summary>
    private void OnCodeChanged() => Callable.From(() =>
    {
        if (_closed || !GodotObject.IsInstanceValid(Root)) return;
        Refresh();
        if (_wantsNewCodeNote && !_session.RenewingCode)
        {
            _wantsNewCodeNote = false;
            ShowNote(LoungeText.Get("HOST.newCodeDone"));
        }
    }).CallDeferred();

    private void OnStreamerModeChanged()
    {
        if (!_closed && GodotObject.IsInstanceValid(Root)) Refresh();
    }

    /// <summary>The code as drawn here: masked in streamer mode (#132), "..." while a new one is being checked.</summary>
    private string ShownCode(string code) =>
        _session.RenewingCode ? "..." : StreamerMode.Shown(code, UiKit.TitleFont) ?? code;

    /// <summary>[New Code] waits while one is being checked and for a few seconds after (<see cref="HostSession.CanRenewCode"/>).</summary>
    private void ShowNewCodeState()
    {
        if (!GodotObject.IsInstanceValid(_newCodeButton)) return;
        bool can = _session.CanRenewCode;
        _newCodeButton.Modulate = can ? Colors.White : new Color(1, 1, 1, 0.45f);
        _copyButton.Modulate = _session.RenewingCode ? new Color(1, 1, 1, 0.45f) : Colors.White;
    }

    /// <summary>A short green note after the buttons for two seconds ("Copied", "Code changed").</summary>
    private void ShowNote(string text)
    {
        if (!GodotObject.IsInstanceValid(_copied)) return;
        UiKit.SetText(_copied, text);
        _copied.Visible = true;
        int mine = ++_noteTimer;
        Root.GetTree().CreateTimer(2.0).Connect(SceneTreeTimer.SignalName.Timeout, Callable.From(() =>
        {
            if (mine == _noteTimer && GodotObject.IsInstanceValid(_copied)) _copied.Visible = false;
        }));
    }

    // ───────────────────────────── visibility (HostSession) ─────────────────────────────

    /// <summary>The paginator's order: friends only (the game's own default), the Lounge, code only.</summary>
    private static IReadOnlyList<RoomVisibility> VisibilityOptions() =>
        new[] { RoomVisibility.FriendsOnly, RoomVisibility.Lounge, RoomVisibility.CodeOnly };

    private static int VisibilityIndex(RoomVisibility v)
    {
        IReadOnlyList<RoomVisibility> options = VisibilityOptions();
        for (int i = 0; i < options.Count; i++)
        {
            if (options[i] == v) return i;
        }
        return 0;
    }

    private RoomVisibility CurrentVisibility() => VisibilityOf(_session);

    private static RoomVisibility VisibilityOf(HostSession s) => s.Visibility;

    private bool ApplyVisibility(RoomVisibility v) => _session.SetVisibility(v);

    private string? CodeFor(RoomVisibility v) => CodeOf(_session, v);

    /// <summary>The code people can type to find the room; none for friends-only rooms, which nobody can search for.</summary>
    private static string? CodeOf(HostSession s, RoomVisibility v) => v.IsPublic() ? s.Code : null;

    /// <summary>
    /// The short state next to the [Hosting Settings] button, so the host knows it without opening the window:
    /// "Friends only", "Lounge · K7Q2MX · A10", "Code only · K7Q2MX". In parts the bar can break between (#104: never
    /// inside "The Ironclad banned"), and in up to three ways, each shorter than the one before (#189,
    /// <see cref="HostBarLayout.Arrange"/>): in full; without the words after the ascension; one banned character without its name.
    /// </summary>
    public static (IReadOnlyList<IReadOnlyList<string>> Choices, Color Color) Status(HostSession s)
    {
        RoomVisibility v = VisibilityOf(s);
        // #132: masked in streamer mode, "..." while a new code is being checked.
        string? code = CodeOf(s, v) is { } c ? (s.RenewingCode ? "..." : StreamerMode.Shown(c, UiKit.RegularFont)) : null;
        string room = LoungeText.Get(VisibilityKey(v)) + (code != null ? StatusLine.Separator + code : ""); // one part: they stay together
        string? tag = HostAscensions.StatusTag(LobbyScreens.Ascension(s.Lobby.Lobby)); // #49
        IReadOnlyList<string> Say(string? ascension, bool shorterRule)
        {
            var parts = new List<string> { room };
            if (ascension != null) parts.Add(ascension);
            parts.AddRange(CharacterRuleSection.SummaryParts(s, shorterRule)); // #30: "Ironclad only", "Fixed seats", …
            // #36: the room setup had a character rule, but a daily run has none. Said for a few seconds.
            if (s.ShowsRuleDropped) parts.Add(LoungeText.Get("SETUP.ruleDropped"));
            return parts;
        }
        Color color = s.ShowsRuleDropped ? UiKit.Warn : v == RoomVisibility.FriendsOnly ? UiKit.Cream : UiKit.Good;
        return (new[] { Say(tag != null ? AscensionStatus(s, tag) : null, false), Say(tag, false), Say(tag, true) }, color);
    }

    /// <summary>
    /// "A10 (lower unlocks welcome)" when the room takes lower unlocks, "A3 (Moonfox's unlock)" when a player's unlock
    /// holds the room below the host's (#58), else just "A10".
    /// </summary>
    private static string AscensionStatus(HostSession s, string tag)
    {
        object lobby = s.Lobby.Lobby;
        if (HostAscensions.Source(LobbyScreens.Mode(lobby), LobbyScreens.Stage(lobby)) != AscensionSource.Host) return tag;
        if (s.AllowLowerUnlock) return LoungeText.Format("ASC.statusAllow", ("asc", tag));
        IReadOnlyList<MemberUnlock> heldBy = HostAscensions.HeldDownBy(LobbyScreens.MemberUnlocks(lobby), Steamworks.SteamUser.GetSteamID().m_SteamID, false);
        return heldBy.Count > 0 && LobbyAscension.Max(lobby) < HostAscensions.Top(LobbyAscension.Unlocked(lobby))
            ? LoungeText.Format("ASC.statusHeldBy", ("asc", tag), ("names", string.Join(", ", heldBy.Select(m => MemberName(m.SteamId)))))
            : tag;
    }

    /// <summary>The rule changed, or changed someone's character: the note under the rule follows at once.</summary>
    private void OnCharacterRuleChanged()
    {
        if (!_closed) _characters.Refresh();
    }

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

    // ───────────────────────────── mods (#170) ─────────────────────────────

    /// <summary>The [Mods] line: how many are on now, and what waits for [Apply and Quit].</summary>
    private void ShowMods()
    {
        UiKit.SetText(_modsOn, LoungeText.Format("HOST.modsOn", ("count", _mods.LoadedCount)));
        int pending = _mods.Pending.Count;
        UiKit.SetText(_modsNote, _mods.ReadOnly ? LoungeText.Get("HOST.mods.loadedRun")
            : pending > 0 ? LoungeText.Format("MODS.pending", ("count", pending))
            : "");
        _modsNote.AddThemeColorOverride("font_color", pending > 0 ? UiKit.Warn : UiKit.Muted);
    }

    /// <summary>
    /// [Mods]: the Lounge's mods page in place of the settings, in the same window — the same dimmed screen, blocked
    /// hotkeys and back button. The ticks stay in <see cref="_mods"/> until this window closes.
    /// </summary>
    private void OpenMods()
    {
        if (_closed || _modsView != null) return;
        CommitTitle(_titleEdit.Text);
        var view = new ModsView(() => Later(ApplyAndQuit));
        _modsView = view;
        _panel.Visible = false;
        Root.AddChild(view.Root);
        if (_back != null) Root.MoveChild(_back, -1); // above the page
        view.Load(_mods);
        view.DefaultFocus?.GrabFocus();
        LoungeLog.Info("hosting settings: mods opened");
    }

    private void CloseMods()
    {
        if (_modsView is not { } view) return;
        _modsView = null;
        Root.RemoveChild(view.Root);
        view.Root.QueueFree();
        _panel.Visible = true;
        ShowMods();
        Refresh();
        LinkFocus();
        _modsButton.GrabFocus();
        LoungeLog.Info($"hosting settings: mods closed ({_mods.Pending.Count} to apply)");
    }

    // ───────────────────────────── restart ─────────────────────────────

    /// <summary>
    /// #13's flow: the game-style question (with our line that the room closes and opens again at the next start), save backup, mod
    /// settings, quit (#155: the player starts the game again). The next start gets a "reopen-room" note: same mode, visibility, name and code.
    /// </summary>
    private void ApplyAndQuit()
    {
        if (_closed) return;

        RoomReopen? reopen = null;
        RoomGameMode mode = LobbyScreens.Mode(_session.Lobby.Lobby);
        if (RoomReopens.CanReopen(mode, LobbyScreens.Stage(_session.Lobby.Lobby)))
        {
            // A default title stays default (#16: published empty, shown in each reader's language).
            reopen = new RoomReopen(mode, _session.Visibility, _session.HasCustomTitle ? _session.Title : "", _session.Code,
                _session.CharacterRule.IsFree ? null : _session.CharacterRule, _session.RandomMatch,
                HostAscensions.ForReopen(mode, LobbyScreens.Ascension(_session.Lobby.Lobby)), // #49
                _session.AllowLowerUnlock, // #58
                _session.Kicked.Count > 0 ? BlockList.Format(_session.Kicked.All) : null, // #72: the same room keeps them out
                _session.RoomChat, // #151
                _session.Remembered); // #205
            LoungeLog.Info($"hosting settings: apply and quit, reopen at the next start ({mode}, {_session.Visibility})");
        }
        else
        {
            LoungeLog.Warn($"hosting settings: apply and quit; this lobby ({mode}) can't be reopened afterwards");
        }
        LoungeTasks.Run(ApplyAndQuitAsync(reopen), "apply and quit from the hosting settings");
    }

    private async System.Threading.Tasks.Task ApplyAndQuitAsync(RoomReopen? reopen)
    {
        // The ten minutes run from the player's yes, as the text says, not from this window's button.
        Func<IReadOnlyList<AfterRestartNote>>? notes = reopen == null ? null : () => new[]
        {
            new AfterRestartNote(RoomReopens.Kind, RoomReopens.Serialize(reopen), DateTimeOffset.UtcNow + RoomReopens.Lifetime),
        };
        await ModChangeFlow.ApplyAndQuitAsync(_mods, notes, "host-settings",
            warning: LoungeText.Get("HOST.restartWarnNoReopen"),
            again: reopen == null ? null : LoungeText.Format("HOST.restartWarn", ("min", (int)RoomReopens.Lifetime.TotalMinutes)));
        // Cancelled or failed: the game's popup gave focus back to the lobby screen; take it back into the window.
        if (!QuitToRestart.Quitting && IsOpen && _screen.IsVisibleInTree())
        {
            (_modsView == null ? _modsButton : _modsView.ApplyFocus ?? _modsView.DefaultFocus)?.GrabFocus();
        }
    }

    // ───────────────────────────── height (#117) ─────────────────────────────

    private void QueueFit()
    {
        if (_fitQueued || _closed) return;
        _fitQueued = true;
        Callable.From(Fit).CallDeferred();
    }

    /// <summary>
    /// The scroll box's height (<see cref="HostSettingsFit"/>): the settings show whole when they fit, else the box ends at
    /// a whole line and scrolls. A size is set only when it differs, so the size signals this sets off settle on the next pass.
    /// </summary>
    private void Fit()
    {
        _fitQueued = false;
        if (_closed || !GodotObject.IsInstanceValid(Root) || !Root.IsInsideTree()) return;
        // The panel's height comes from its anchors (the screen); before the first layout, from the screen itself.
        float panel = _panel.Size.Y > 0 ? _panel.Size.Y : Root.GetViewportRect().Size.Y - PanelTop - PanelBottom;
        float inside = panel - MarginTop - MarginBottom;
        if (inside <= 0) return;
        // What the title, divider, button and gaps take: the column's least height without the scroll box.
        float others = _column.GetCombinedMinimumSize().Y - _settingsScroll.GetCombinedMinimumSize().Y;
        float content = _settings.GetCombinedMinimumSize().Y;
        SetMinHeight(_settingsScroll, HostSettingsFit.Height(inside - others, content, LineBottoms(_settings, _settings)));
    }

    /// <summary>
    /// The bottoms of the settings' lines, in <paramref name="top"/>'s space: a column's visible children, going into
    /// nested columns and their margins (players, character rule) so a block of lines counts line by line.
    /// </summary>
    private static IEnumerable<float> LineBottoms(Control top, Control column)
    {
        foreach (Node child in column.GetChildren())
        {
            if (child is not Control k || !k.Visible) continue;
            if (k is VBoxContainer or MarginContainer)
            {
                foreach (float b in LineBottoms(top, k)) yield return b;
                continue;
            }
            float scale = top.GetGlobalTransform().Scale.Y;
            if (k.Size.Y > 0 && scale > 0) yield return (k.GlobalPosition.Y - top.GlobalPosition.Y) / scale + k.Size.Y;
        }
    }

    private void ScrollToTop()
    {
        if (_closed || !GodotObject.IsInstanceValid(_settingsScroll) || !_settingsScroll.IsInsideTree()) return;
        _settingsScroll.ScrollVertical = 0;
        if (!_scrolledOnce)
        {
            // Once more on the next frame, after every sizing pass of this one (Fit is deferred too).
            _scrolledOnce = true;
            Root.GetTree().Connect(SceneTree.SignalName.ProcessFrame, Callable.From(ScrollToTop), (uint)GodotObject.ConnectFlags.OneShot);
        }
    }

    private static void SetMinHeight(Control c, float height)
    {
        height = MathF.Ceiling(height - 0.01f); // a settings box as tall as its content shows no scroll bar
        if (Math.Abs(c.CustomMinimumSize.Y - height) >= 1) c.CustomMinimumSize = new Vector2(c.CustomMinimumSize.X, height);
    }

    // ───────────────────────────── focus ─────────────────────────────

    /// <summary>
    /// Top to bottom, line by line, then [Close]. Every neighbour is set, so a controller never leaves the window for the
    /// lobby screen below.
    /// </summary>
    private void LinkFocus()
    {
        if (!Root.IsInsideTree()) return; // Open links once the window is in the tree
        // Lines top to bottom; controls on one line (a line of banned-character tickboxes) go left / right between them.
        var lines = new List<List<Control>>();
        if (_visibility != null) lines.Add(_who.WithStop(new List<Control> { _visibility }));
        lines.Add(new List<Control> { _titleEdit });
        lines.Add(_copyButton.Visible ? new List<Control> { _copyButton, _newCodeButton, _linkButton } : new List<Control> { _linkButton });
        lines.AddRange(_characters.FocusRows());
        if (_ascension.FocusStops() is { Count: > 0 } asc) lines.Add(asc);
        if (_randomMatch.Root.Visible) lines.Add(_randomMatch.FocusStops());
        lines.Add(_roomChat.FocusStops());
        lines.AddRange(_members.FocusRows()); // one name per player: confirm opens the name menu (#72, #82)
        lines.Add(new List<Control> { _modsButton });
        FocusLines.Link(lines, new List<Control> { _closeButton });
    }

    // ───────────────────────────── building blocks ─────────────────────────────

    private static HBoxContainer Row(string label)
    {
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(0, RowHeight) };
        row.AddThemeConstantOverride("separation", 20);
        Label name = UiKit.Label(label, UiKit.BoldFont, 26, UiKit.Gold, minSize: 16, outline: 8, outlineColor: UiKit.GoldOutline);
        name.CustomMinimumSize = new Vector2(LabelColumn, 0);
        name.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        row.AddChild(name);
        return row;
    }

    private static Label Text(string text, int size, Color color)
    {
        Label l = UiKit.Label(text, UiKit.RegularFont, size, color, minSize: 14, outline: 8, outlineColor: new Color(0, 0, 0, 0.6f));
        l.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        return l;
    }

    private static Control Divider(int top)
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
