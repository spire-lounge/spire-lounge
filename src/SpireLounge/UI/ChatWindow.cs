using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Audio;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Debug;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Platform;
using SpireLounge.Chat;
using SpireLounge.Core;
using SpireLounge.Core.Chat;
using SpireLounge.Host;
using SpireLounge.Localization;

namespace SpireLounge.UI;

/// <summary>
/// The room chat on screen (#64): one set of nodes under the game root (<c>NGame</c>), right above the game's reaction
/// layer and below its dialogs, hover tips and transitions, so it stays through the waiting room screens and the run.
/// <list type="bullet">
/// <item><b>Folded</b> (default): a small [Chat (T)] button with an unread count, and the newest lines for a few
/// seconds above it (<see cref="ChatSettings.PreviewLines"/>, <see cref="ChatSettings.FadeSeconds"/>). Only the
/// button takes the mouse: every other click goes to the game.</item>
/// <item><b>Open</b>: the window (header, lines, text field). T or a click opens it with the field ready; Enter sends
/// (the field stays ready), Enter on an empty field or Esc folds it.</item>
/// </list>
/// Lines are plain labels (design doc §7.1). A name opens the name menu — profile, add friend, block … (#72,
/// <see cref="PlayerMenu"/>; #64 had a [Block] on every line).
/// The look follows <see cref="ChatSettings"/>; the settings panel (<see cref="ChatSettingsPanel"/>) opens from the
/// window's [Settings]. The mouse drags the open window by its title bar (#214, <see cref="ChatMover"/>).
/// </summary>
internal sealed class ChatWindow
{
    public const string RootName = "SpireLoungeChat";
    public const string ButtonName = "SpireLoungeChatButton";
    public const string WindowName = "SpireLoungeChatWindow";
    public const string PreviewName = "SpireLoungeChatPreview";
    public const string InputName = "SpireLoungeChatInput";
    public const string LinesName = "SpireLoungeChatLines";
    public const string BadgeName = "SpireLoungeChatBadge";
    public const string TabsName = "SpireLoungeChatTabs";
    public const string LangButtonName = "SpireLoungeChatLanguage";
    public const string LeaveButtonName = "SpireLoungeChatLeave";
    public const string LangPickerName = "SpireLoungeChatLanguages";

    /// <summary>A tab's node name: "SpireLoungeChatTab_Room" / "_Ask" / "_Lounge" (the autotest kit clicks them).</summary>
    public static string TabName(ChatChannelKind kind) => "SpireLoungeChatTab_" + kind;

    private const string AlertSound = "event:/sfx/ui/clicks/ui_hover";
    private const long SwallowBackMs = 200;

    public static ChatWindow? Instance { get; private set; }

    public Control Root { get; }

    private readonly NButton _button;
    private readonly Label _buttonLabel;
    private readonly Label _badge;
    private readonly TextureRect _buttonImage;
    private readonly VBoxContainer _preview;
    private readonly Control _window;
    private readonly NinePatchRect _windowBg;
    private readonly HBoxContainer _header;
    private readonly Label _title;
    private readonly Hint _note;

    /// <summary>The worded buttons and their string keys, for the language change (#97).</summary>
    private readonly List<(NButton Button, Label Caption, string Key)> _worded = new();
    private readonly ScrollContainer _scroll;
    private readonly VBoxContainer _lines;

    /// <summary>#204: the newest line stays in view, or the older one the player scrolled up to.</summary>
    private readonly ChatScroll _follow;
    private readonly HBoxContainer _inputRow;
    private readonly NMegaLineEdit _input;

    /// <summary>#215: the list of people on "@", and the emoji button with its window.</summary>
    private readonly ChatTyping _typing;

    /// <summary>
    /// #151: the tab the text in <see cref="_input"/> was typed for; null while it is empty. A line only goes
    /// to the tab the player chose: when that tab goes away (the host turned the room's chat off, the questions ended
    /// and the tab was closed) the text goes with it, and when another tab came to the front by itself (a question
    /// while folded) Enter first shows where the text would go.
    /// </summary>
    private ChatChannel? _typingFor;
    private readonly HFlowContainer _tabs;
    private readonly NButton _langButton;
    private readonly NButton _leaveButton;
    private readonly HFlowContainer _langPicker;
    private ChatSettingsPanel? _settingsPanel;
    private Tween? _flash;

    /// <summary>#96: the focus mode of the open window's buttons — All, or None in a run.</summary>
    private Control.FocusModeEnum _padStop = Control.FocusModeEnum.All;

    /// <summary>#96: what the tabs show now; they are made again only when it changes.</summary>
    private string? _tabsShown;

    private long _renderedVersion = -1;
    private ChatChannel? _renderedChannel;
    private ChatChannel? _previewChannel;
    private long _previewVersion = -1;
    private long _previewRefreshAt;
    private long _swallowBackUntil;
    private long _noteAt;
    private ChatPlacement _placement;
    private readonly ChatMover _mover;
    private readonly LoungeChatFold _loungeFold = new();

    public bool IsOpen => ChatSession.IsOpen;

    public bool SettingsOpen => _settingsPanel != null;

    /// <summary>The autotest kit sets this while it sends a key or an action: nobody focuses the game window in an autotest.</summary>
    public static bool IgnoreWindowFocus { get; set; }

    /// <summary>Puts the chat under the game root, once (the first main menu: NGame exists then).</summary>
    public static void Attach()
    {
        if (Instance != null && GodotObject.IsInstanceValid(Instance.Root)) return;
        if (NGame.Instance is not { } game) return;
        Instance = new ChatWindow();
        game.AddChild(Instance.Root);
        // #96: watches the focus for "down" at the bottom of a screen that pins its neighbours (OnFocusChanged).
        ChatWindow window = Instance;
        game.GetViewport()?.Connect(Viewport.SignalName.GuiFocusChanged, Callable.From<Control>(window.OnFocusChanged));
        // Above the reactions, below hover tips, dialogs and transitions (scenes/game.tscn order).
        if (game.ReactionContainer is { } reactions && GodotObject.IsInstanceValid(reactions) && reactions.GetParent() == game)
        {
            game.MoveChild(Instance.Root, reactions.GetIndex() + 1);
        }
        ChatSession.Start();
        LoungeLog.Info("chat window attached");
    }

    private ChatWindow()
    {
        Root = new Control { Name = RootName, MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false, ProcessMode = Node.ProcessModeEnum.Always };
        Root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        // ── folded: the button ──
        // #96: the pad reaches [Chat] from the bottom edge (ApplySettings, TakeEdgeDown) and the open window's buttons; not in a run.
        _button = new NButton { Name = ButtonName, FocusMode = Control.FocusModeEnum.None, MouseFilter = Control.MouseFilterEnum.Stop };
        _buttonImage = new TextureRect
        {
            Texture = ResourceLoader.Load<Texture2D>(UiKit.ButtonTexture),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            SelfModulate = UiKit.ButtonTint,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _buttonImage.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _button.AddChild(_buttonImage);
        _buttonLabel = UiKit.Label("", UiKit.BoldFont, 22, UiKit.Cream, minSize: 14, outline: 10, outlineColor: UiKit.TealOutline);
        _buttonLabel.HorizontalAlignment = HorizontalAlignment.Center;
        UiKit.Place(_buttonLabel, 0, 0, 1, 1, 14, 4, -14, -4);
        _button.AddChild(_buttonLabel);
        _badge = UiKit.Label("", UiKit.BoldFont, 20, new Color(1, 1, 1), minSize: 12, outline: 8, outlineColor: new Color(0.45f, 0.08f, 0.05f));
        _badge.Name = BadgeName;
        _badge.HorizontalAlignment = HorizontalAlignment.Center;
        UiKit.Place(_badge, 1, 0, 1, 0, -26, -14, 10, 18);
        _badge.Visible = false;
        _button.AddChild(_badge);
        _button.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => Later(() => Open(edit: true))));
        Root.AddChild(_button);

        // ── folded: the preview lines (never take the mouse) ──
        _preview = new VBoxContainer { Name = PreviewName, MouseFilter = Control.MouseFilterEnum.Ignore };
        _preview.AddThemeConstantOverride("separation", 2);
        Root.AddChild(_preview);

        // ── open: the window ──
        _window = new Control { Name = WindowName, MouseFilter = Control.MouseFilterEnum.Stop, Visible = false };
        _windowBg = UiKit.Panel(UiKit.PanelTint);
        _windowBg.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _window.AddChild(_windowBg);

        var margin = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        foreach (string side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) margin.AddThemeConstantOverride(side, (int)ChatLayout.Padding);
        _window.AddChild(margin);

        var column = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 6);
        margin.AddChild(column);

        // #97 (test-040): the header fits the window at every width option. The title takes what the buttons leave (it
        // shrinks a little, then ends in "…"), the hint the rest (words or "?"); [Settings] and [Fold] are icons with the
        // word in a hover tip; [Language] / [Leave] are as wide as their words (FitHeader).
        _header = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(0, ChatLayout.HeaderHeight - 12) };
        _header.AddThemeConstantOverride("separation", HeaderSeparation);
        column.AddChild(_header);
        _title = UiKit.Label(LoungeText.Get("CHAT.title"), UiKit.BoldFont, TitleSize, UiKit.Gold, minSize: 20, outline: 8, outlineColor: UiKit.GoldOutline);
        _title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _title.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        _header.AddChild(_title);
        // #92: the hint part — words when the header has room, else "?".
        _note = new Hint("ChatHeaderHint", fontSize: 20);
        _note.Icon.FocusMode = Control.FocusModeEnum.All; // #96: the pad shows the tip too (the window's buttons are on the pad's path)
        _header.AddChild(_note.Root);
        // #66: the chat room's language (C) and leaving a question (B), only on those tabs.
        _langButton = WordButton(LangButtonName, "ROOMCHAT.language", () => Later(ToggleLanguagePicker));
        _langButton.Visible = false;
        _header.AddChild(_langButton);
        _leaveButton = WordButton(LeaveButtonName, "ROOMCHAT.leave", () => Later(LeaveCurrent));
        _leaveButton.Visible = false;
        _header.AddChild(_leaveButton);
        _header.AddChild(IconButton("ChatSettingsButton", SettingsIcon, down: false, "⚙", "CHAT.settings", () => Later(OpenSettings)));
        _header.AddChild(IconButton("ChatFoldButton", FoldIcon, down: true, "—", "CHAT.fold", () => Later(Fold)));
        _header.Connect(Control.SignalName.Resized, Callable.From(FitHeader));

        // #66: one tab per conversation (room, ask the host, chat room) when there is more than one. #97: they wrap to
        // a second line rather than push the window wider.
        _tabs = new HFlowContainer { Name = TabsName, MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        _tabs.AddThemeConstantOverride("h_separation", 6);
        _tabs.AddThemeConstantOverride("v_separation", 6);
        column.AddChild(_tabs);

        // #66 C: the chat room's language picker, in the lines' place while open.
        _langPicker = new HFlowContainer { Name = LangPickerName, MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        _langPicker.AddThemeConstantOverride("h_separation", 6);
        _langPicker.AddThemeConstantOverride("v_separation", 6);
        column.AddChild(_langPicker);

        _scroll = new ScrollContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            MouseFilter = Control.MouseFilterEnum.Pass,
        };
        column.AddChild(_scroll);
        _lines = new VBoxContainer { Name = LinesName, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        _lines.AddThemeConstantOverride("separation", 2);
        _scroll.AddChild(_lines);
        _follow = new ChatScroll(_scroll, _lines);

        _inputRow = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(0, ChatLayout.InputHeight - 8) };
        _inputRow.AddThemeConstantOverride("separation", 8);
        column.AddChild(_inputRow);
        _input = new NMegaLineEdit
        {
            Name = InputName,
            PlaceholderText = LoungeText.Get("CHAT.placeholder"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MaxLength = ChatWire.MaxChars * 2, // UTF-16 units: an emoji is two; the wire cuts at 200 characters
            FocusMode = Control.FocusModeEnum.All,
            CaretBlink = true,
            KeepEditingOnTextSubmit = true,
        };
        _input.Connect(LineEdit.SignalName.TextSubmitted, Callable.From<string>(OnSubmitted));
        // #151: the text belongs to the tab it was typed in (set by the first character, moved by a tab click).
        _input.Connect(LineEdit.SignalName.TextChanged, Callable.From<string>(OnTyped));
        _input.Connect(Control.SignalName.GuiInput, Callable.From<InputEvent>(OnInputGui));
        _inputRow.AddChild(_input);
        _inputRow.AddChild(WordButton("ChatSendButton", "CHAT.send", () => Later(() => OnSubmitted(_input.Text))));

        Root.AddChild(_window);
        _typing = new ChatTyping(Root, _inputRow, _input, new Vector2(IconButtonWidth, ButtonHeight), OnTyped, () => FocusInput()); // #215: over the window
        _mover = new ChatMover(Root, _window, GripBottom, () => _typing.OpenBox, _typing.PlaceOpen); // #214

        var timer = new Timer { WaitTime = 0.25, Autostart = true, OneShot = false, ProcessMode = Node.ProcessModeEnum.Always };
        timer.Connect(Timer.SignalName.Timeout, Callable.From(Tick));
        Root.AddChild(timer);

        ChatSession.RoomChanged += OnRoomChanged;
        ChatSession.LineAdded += OnLineAdded;
        ChatSession.SettingsChanged += ApplySettings;
        LoungeText.LanguageChanged += Relabel; // #97
        ApplySettings();
    }

    private static void Later(Action action) => Callable.From(() =>
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            LoungeLog.Error("chat: " + e);
        }
    }).CallDeferred();

    private const int HeaderSeparation = 8;
    private const int TitleSize = 24;
    private const int ButtonFontSize = 18;
    private const float ButtonHeight = 40;
    private const float IconButtonWidth = 52;

    /// <summary>#96: the open window moved, opened or folded (the room detail makes room beside it). Main thread.</summary>
    public static event Action? WindowMoved;

    /// <summary>#96: where the open window is (null while folded or hidden).</summary>
    public Rect2? OpenWindowBox => IsOpen && Root.IsVisibleInTree() && _window.IsVisibleInTree() ? _window.GetGlobalRect() : null;

    /// <summary>#214: the window is dragged by what is above this line (from its top): the title bar and the tabs under it.</summary>
    private float GripBottom() => (_tabs.Visible ? (Control)_tabs : _header).GetGlobalRect().End.Y - _window.GlobalPosition.Y;

    /// <summary>#214: a mouse event for the open window alone (<see cref="ChatMover.Keeps"/>).</summary>
    public bool KeepsMouse(InputEvent e) => GodotObject.IsInstanceValid(_window) && _mover.Keeps(e);

    /// <summary>#85: whether the open window has a place on this Lounge window, on the screen as it is (#214).</summary>
    public bool LoungeFits(LoungeView view) => ChatLayout.LoungeWindowFits(ChatSession.Settings, view, Root.Size.X, Root.Size.Y);

    /// <summary>After the layout settles (the window's size comes a frame later).</summary>
    private static void TellMoved() => Callable.From(() =>
    {
        try
        {
            WindowMoved?.Invoke();
        }
        catch (Exception e)
        {
            LoungeLog.Error("chat: " + e);
        }
    }).CallDeferred();

    /// <summary>#96: the player uses a pad (or keys only): the game moves a focus instead of a mouse.</summary>
    internal static bool PadMode => NControllerManager.Instance?.IsUsingDirectionalNavigation == true;

    /// <summary>#96: a pad, not the keyboard-only mode (which also moves a focus but types with keys).</summary>
    private static bool UsingPad => NControllerManager.Instance?.InputType == InputType.Controller;

    /// <summary>The run's top-bar settings gear (#97: the chat window's [Settings]).</summary>
    private const string SettingsIcon = GameAssets.Gear;

    /// <summary>The settings screen's small arrow, turned to point down (#97: the chat window's [Fold]).</summary>
    private const string FoldIcon = GameAssets.RightArrow;

    /// <summary>A small button as wide as its words (#97; before, the width came from the letter count).</summary>
    private NButton WordButton(string name, string key, Action onPressed)
    {
        NButton b = UiKit.HugButton(LoungeText.Get(key), ButtonHeight, 64, 220, primary: false, onPressed, out Label caption, ButtonFontSize);
        b.Name = name;
        b.FocusMode = Control.FocusModeEnum.All; // #96: on the pad's path while the window is open (hidden: out of it)
        b.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        caption.Connect(Control.SignalName.Resized, Callable.From(FitHeader));
        _worded.Add((b, caption, key));
        return b;
    }

    /// <summary>
    /// #97: a small button with a picture from the game (<paramref name="texture"/>; <paramref name="fallback"/> in the
    /// game's font if it is missing) and its word (<paramref name="tipKey"/>) in the game's hover tip.
    /// </summary>
    private static NButton IconButton(string name, string texture, bool down, string fallback, string tipKey, Action onPressed)
    {
        Texture2D? picture = null;
        try
        {
            if (ResourceLoader.Exists(texture)) picture = ResourceLoader.Load<Texture2D>(texture);
        }
        catch (Exception e)
        {
            LoungeLog.Warn($"chat icon {texture} not available: {e.Message}");
        }
        var size = new Vector2(IconButtonWidth, ButtonHeight);
        NButton b = UiKit.TextButton(picture == null ? fallback : "", size, primary: false, onPressed, out _, fontSize: ButtonFontSize);
        b.Name = name;
        b.FocusMode = Control.FocusModeEnum.All; // #96
        b.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        if (picture != null)
        {
            var face = new TextureRect
            {
                Name = "Face",
                Texture = picture,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            const float insetX = 15, insetY = 8;
            UiKit.Place(face, 0, 0, 1, 1, insetX, insetY, -insetX, -insetY);
            if (down)
            {
                face.PivotOffset = new Vector2(size.X / 2 - insetX, size.Y / 2 - insetY);
                face.Rotation = Mathf.Pi / 2;
            }
            b.AddChild(face);
        }
        b.Connect(NClickableControl.SignalName.Focused, Callable.From<NClickableControl>(_ => Hint.ShowTip(b, LoungeText.Get(tipKey))));
        b.Connect(NClickableControl.SignalName.Unfocused, Callable.From<NClickableControl>(_ => Hint.HideTip(b)));
        b.Connect(Node.SignalName.TreeExiting, Callable.From(() => Hint.HideTip(b)));
        return b;
    }

    /// <summary>
    /// #97: the title gets the header's width less the buttons shown and room for the hint's "?" — at most its own
    /// width, so the hint's words come right after it when they fit. The title never pushes the window wider.
    /// </summary>
    private void FitHeader()
    {
        if (!GodotObject.IsInstanceValid(_header)) return;
        // #96 (review of #100): the header's own width can't be the measure: Godot never makes a control narrower than its
        // minimum, so a header that holds too much stays as wide as that and the title never shrinks (Medium to Narrow:
        // [Fold] and [Send] left the screen by 14 px, test-044 D3). The window's planned width is.
        float planned = _placement.Window.Width - 2 * ChatLayout.Padding;
        float headerWidth = planned > 1 ? planned : _header.Size.X;
        if (headerWidth <= 1) return;
        float buttons = 0;
        int parts = 1; // the hint
        foreach (Node child in _header.GetChildren())
        {
            if (child is not Control { Visible: true } c || c == _title || c == _note.Root) continue;
            buttons += c.GetCombinedMinimumSize().X;
            parts++;
        }
        float room = headerWidth - buttons - parts * HeaderSeparation - HintFit.IconWidth;
        float own = _title.GetThemeFont(ThemeConstants.Label.Font) is { } font && _title.Text.Length > 0
            ? font.GetStringSize(_title.Text, HorizontalAlignment.Left, -1, TitleSize).X + _title.GetThemeConstant(ThemeConstants.Label.OutlineSize)
            : HintFit.Width(_title.Text, TitleSize);
        float width = MathF.Floor(Math.Max(0, Math.Min(MathF.Ceiling(own), room)));
        if (Math.Abs(_title.CustomMinimumSize.X - width) < 0.5f) return;
        _title.CustomMinimumSize = new Vector2(width, 0);
    }

    /// <summary>
    /// #97 (test-040): after a language change, the words this window put in when it was made — buttons, the text
    /// field's placeholder, the header, the tabs, "No messages" — in the new language and its font.
    /// </summary>
    private void Relabel()
    {
        if (!GodotObject.IsInstanceValid(Root)) return;
        UiKit.RefreshFonts(Root);
        foreach ((NButton button, Label caption, string key) in _worded)
        {
            UiKit.SetText(caption, LoungeText.Get(key));
            UiKit.Hug(button, caption, ButtonFontSize, 64, 220);
        }
        _input.PlaceholderText = LoungeText.Get("CHAT.placeholder"); // its font: ApplySettings (ChatFonts follows the language)
        if (_settingsPanel != null) CloseSettings(); // made in the old language: it opens again in the new one
        CloseLanguagePicker();
        ApplySettings(); // the folded button's words, the lines and the hint
        RenderHeader();
        RenderTabs();
        FitHeader();
        LoungeLog.Info("chat: words redrawn for " + LoungeText.Language);
    }

    // ───────────────────────────── state ─────────────────────────────

    private void Tick()
    {
        try
        {
            ChatSession.Poll();
            if (!Root.Visible) return;
            long now = ChatSession.NowMs;
            ChatChannel? current = ChatSession.Current;
            if (!IsOpen && (ChatSession.Log.Version != _previewVersion || current != _previewChannel || now >= _previewRefreshAt)) RenderPreview();
            if (IsOpen && now - _noteAt > 2000)
            {
                RenderNote();
                RenderTabs(); // the questions tab counts the people asking
            }
            if (IsOpen && (ChatSession.Log.Version != _renderedVersion || current != _renderedChannel)) RenderLines();
            if (IsOpen) _typing.Tick();
        }
        catch (Exception e)
        {
            LoungeLog.Error("chat tick failed: " + e);
        }
    }

    private void OnRoomChanged()
    {
        bool active = ChatSession.Active;
        if (_typingFor != null && !ChatSession.Channels.Contains(_typingFor))
        {
            // #151: the tab the text was for is gone; it must not go to the one that takes its place.
            _input.Text = "";
            _typingFor = null;
            LoungeLog.Info("chat: the tab the typed text was for went away; the text was dropped");
        }
        if (!active && IsOpen) Fold();
        if (!active) CloseSettings();
        Root.Visible = active;
        if (!active) return;
        if (_langPicker.Visible && ChatSession.Current?.Kind != ChatChannelKind.Lounge) CloseLanguagePicker();
        if (IsOpen) ChatSession.Current?.Log.MarkRead();
        ApplySettings(); // the placement follows the screen (waiting room, run, the Lounge)
        RenderHeader();
        RenderTabs();
        FollowLoungeView();
    }

    /// <summary>
    /// #85: a Lounge window with no place for the open window (room setup, quick join, blocked people, recent players,
    /// the settings) folds the chat; back on the list or a room's detail it opens again (<see cref="LoungeChatFold"/>).
    /// </summary>
    private void FollowLoungeView()
    {
        LoungeView? view = ChatSession.Screen == ChatScreen.Lounge ? ChatSession.LoungeView : null;
        bool fits = view is not { } v || LoungeFits(v);
        switch (_loungeFold.OnView(view, fits, IsOpen))
        {
            case LoungeChatFold.Step.Fold:
                FoldWindow();
                LoungeLog.Info($"chat: folded for the Lounge's {view}");
                break;
            case LoungeChatFold.Step.Open:
                OpenWindow(edit: false);
                LoungeLog.Info($"chat: open again on the Lounge's {view}");
                break;
        }
    }

    // ───────────────────────────── tabs (#66) ─────────────────────────────

    /// <summary>The title and the header's buttons for the selected tab.</summary>
    private void RenderHeader()
    {
        ChatChannel? c = ChatSession.Current;
        UiKit.SetText(_title, c?.Title() ?? LoungeText.Get("CHAT.title"));
        _langButton.Visible = c?.Kind == ChatChannelKind.Lounge;
        _leaveButton.Visible = c is { Kind: ChatChannelKind.Ask, IAmHost: false };
        _inputRow.Visible = c is not { Ended: true };
        FitHeader(); // the title's words and the buttons shown changed
    }

    /// <summary>One small button per conversation; the selected one gold. Hidden when there is only one.</summary>
    private void RenderTabs()
    {
        IReadOnlyList<ChatChannel> channels = ChatSession.Channels;
        ChatChannel? current = ChatSession.Current;
        var tabs = new List<(ChatChannel Channel, string Text)>();
        foreach (ChatChannel c in channels)
        {
            string text = c.TabText();
            if (c.Kind == ChatChannelKind.Ask && c.IAmHost && c.Lobby != 0)
            {
                int asking = Math.Max(0, ChatLobbies.MemberCount(c.Lobby) - 1);
                if (asking > 0) text += " · " + asking.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            if (c != current && c.Log.Unread > 0) text += $" ({(c.Log.Unread > 99 ? "99+" : c.Log.Unread.ToString(System.Globalization.CultureInfo.InvariantCulture))})";
            if (c.Ended) text = "✕ " + text;
            tabs.Add((c, text));
        }
        // #96 (review): made again only when what they show changes — every 2 s a pad's focus on a new tab replayed the
        // button's hover sound and grow.
        string shown = channels.Count > 1 ? string.Join("\n", tabs.Select(t => $"{t.Channel.Kind}|{t.Channel.Lobby}|{t.Channel == current}|{t.Text}")) : "";
        if (shown == _tabsShown) return;
        _tabsShown = shown;
        // A pad's focus on a tab moves to its new button.
        string? focused = _tabs.GetViewport()?.GuiGetFocusOwner() is { } f && _tabs.IsAncestorOf(f) ? f.Name.ToString() : null;
        Clear(_tabs);
        _tabs.Visible = channels.Count > 1;
        if (!_tabs.Visible) return;
        foreach ((ChatChannel c, string text) in tabs)
        {
            ChatChannel channel = c;
            NButton b = UiKit.HugButton(text, 36, 84, 260, primary: c == current, () => Later(() => SelectTab(channel)), out _, fontSize: 17);
            b.Name = TabName(c.Kind);
            b.FocusMode = _padStop; // #96
            _tabs.AddChild(b);
            if (b.Name == focused) Callable.From(() => { if (GodotObject.IsInstanceValid(b) && b.IsVisibleInTree()) b.GrabFocus(); }).CallDeferred();
        }
    }

    /// <summary>Shows <paramref name="channel"/>'s lines (a click on its tab).</summary>
    public void SelectTab(ChatChannel channel)
    {
        _typing.Close();
        CloseLanguagePicker();
        ChatSession.Select(channel);
        if (_input.Text.Length > 0) _typingFor = channel; // the player takes the text to this tab
        RenderLines();
        RenderNote();
        RenderBadge();
        if (IsOpen) FocusInput();
    }

    /// <summary>The ask tab's [Leave] (B): leaves the lobby and closes the tab.</summary>
    private void LeaveCurrent()
    {
        if (ChatSession.Current is { Kind: ChatChannelKind.Ask, IAmHost: false } c) AskSession.LeaveGuest(c, "the player left");
    }

    // ───────────────────────────── the chat room's language (#66 C) ─────────────────────────────

    public bool LanguagePickerOpen => _langPicker.Visible;

    private void ToggleLanguagePicker()
    {
        if (_langPicker.Visible) CloseLanguagePicker();
        else OpenLanguagePicker();
    }

    public void OpenLanguagePicker()
    {
        if (ChatSession.Current is not { Kind: ChatChannelKind.Lounge } c) return;
        _typing.Close();
        Clear(_langPicker);
        string mine = ProfileStore.MyLanguage;
        foreach (string code in MemberLanguages.Known)
        {
            string label = MemberLanguages.Label(code) + (code == mine ? " ★" : "");
            string language = code;
            NButton b = UiKit.TextButton(label, new Vector2(Math.Max(84, 44 + label.Length * 14), 40), primary: code == c.Language,
                () => Later(() => PickLanguage(language)), out _, fontSize: 18);
            b.Name = "SpireLoungeChatLanguage_" + code;
            b.FocusMode = _padStop; // #96
            _langPicker.AddChild(b);
        }
        // #90: no explanation under the buttons: the gold button is the room's language, ★ my main language.
        _langPicker.Visible = true;
        _scroll.Visible = false;
    }

    private void CloseLanguagePicker()
    {
        if (!_langPicker.Visible) return;
        // #96 (review): a pad's focus on a language button would go with it: back to [Language].
        if (PadMode && _langPicker.GetViewport()?.GuiGetFocusOwner() is { } owner && _langPicker.IsAncestorOf(owner))
        {
            Callable.From(() => { if (_langButton.IsVisibleInTree()) _langButton.GrabFocus(); }).CallDeferred();
        }
        _langPicker.Visible = false;
        _scroll.Visible = true;
        Clear(_langPicker);
    }

    /// <summary>For the autotest kit too: moves to the chat room of <paramref name="language"/>.</summary>
    public void PickLanguage(string language)
    {
        CloseLanguagePicker();
        LoungeChatSession.PickLanguage(language);
    }

    /// <summary>Opens the window; <paramref name="edit"/> puts the cursor in the text field.</summary>
    public void Open(bool edit, bool byKey = false)
    {
        _loungeFold.PlayerChose();
        OpenWindow(edit, byKey);
    }

    private void OpenWindow(bool edit, bool byKey = false)
    {
        if (!ChatSession.Active) return;
        if (!IsOpen) _follow.ToEnd(); // #204
        ChatSession.IsOpen = true;
        ChatSession.Log.MarkRead();
        RenderHeader();
        RenderTabs();
        _flash?.Kill();
        _buttonImage.SelfModulate = UiKit.ButtonTint;
        _button.Visible = false;
        _preview.Visible = false;
        _window.Visible = true;
        _typing.Refresh();
        RenderLines();
        RenderNote();
        RenderBadge();
        if (edit) FocusInput(byKey);
        TellMoved();
        LoungeLog.Info("chat opened");
    }

    public void Fold()
    {
        _loungeFold.PlayerChose();
        FoldWindow();
    }

    private void FoldWindow()
    {
        _mover.End(); // #214: folded with the button down (Esc, the room closed): it stays where it was dragged
        if (!IsOpen) return;
        // #96 (review): [Chat] takes a pad's focus back only from the chat itself; when the Lounge folds the chat for a
        // panel, the focus stays on that panel.
        bool focusWasHere = Root.GetViewport()?.GuiGetFocusOwner() is { } owner && Root.IsAncestorOf(owner);
        CloseSettings();
        CloseLanguagePicker();
        _typing.Close();
        ChatSession.IsOpen = false;
        if (_input.IsEditing())
        {
            _input.Unedit();
            PlatformUtil.CloseVirtualKeyboard(); // #96: the Steam keyboard goes with the field (nothing off a Deck / Big Picture)
        }
        if (_input.HasFocus()) _input.ReleaseFocus();
        _window.Visible = false;
        _button.Visible = true;
        _preview.Visible = true;
        _previewVersion = -1;
        RenderPreview();
        RenderBadge();
        // #96: a pad's focus comes back to [Chat] (the window it was in is gone).
        if (focusWasHere && PadMode && _button.FocusMode != Control.FocusModeEnum.None) Callable.From(() => { if (_button.IsVisibleInTree()) _button.GrabFocus(); }).CallDeferred();
        TellMoved();
        LoungeLog.Info("chat folded");
    }

    private void FocusInput(bool byKey = false)
    {
        if (!_inputRow.Visible || !_input.IsInsideTree()) return;
        _input.GrabFocus();
        // #96: opened with a pad button ([Chat], [Ask the Host] with A), the cursor waits in the field: A starts typing and
        // opens the Steam keyboard (NMegaLineEdit). Opened with the open key, or with the mouse or keys only, typing
        // starts at once (the keyboard-only mode moves a focus too, and its letters must not reach the game's
        // hotkeys — NHotkeyManager skips them only while a field is editing).
        if (byKey || !UsingPad) _input.Edit();
        // Godot starts editing a line edit that takes the focus other than by the arrows (test-043 run 2 D8-a): with a pad
        // the field waits for A.
        else if (_input.IsEditing()) _input.Unedit();
    }

    /// <summary>
    /// The open key and Esc (<see cref="Patches.ChatKeyPatch"/>). True = taken; the game doesn't see it.
    /// </summary>
    public bool TakeUnhandledInput(InputEvent e)
    {
        if (!Root.Visible || !ChatSession.Active) return false;
        if ((!NGame.IsGameFocusedWindow() && !IgnoreWindowFocus) || NDevConsole.IsConsoleVisible) return false;
        bool back = e.IsActionPressed(MegaInput.cancel) || e.IsActionPressed(MegaInput.pauseAndBack);
        // Esc reaches the game twice (the key, then the game's own back action): swallow the second one too.
        if (back && ChatSession.NowMs < _swallowBackUntil) return true;
        if (back && (IsOpen || SettingsOpen))
        {
            if (SettingsOpen) CloseSettings();
            else if (LanguagePickerOpen) CloseLanguagePicker();
            else if (_typing.EmojiOpen) _typing.CloseEmoji();
            else Fold();
            _swallowBackUntil = ChatSession.NowMs + SwallowBackMs;
            return true;
        }
        if (!IsOpen && TakeEdgeDown(e)) return true; // #96
        if (IsOpen || e is not InputEventKey { Pressed: true } key || key.Echo) return false;
        if (key.CtrlPressed || key.AltPressed || key.MetaPressed || key.ShiftPressed) return false;
        Control? focus = Root.GetViewport()?.GuiGetFocusOwner();
        if (focus is LineEdit { } edit && edit.IsEditing()) return false;
        if (NModalContainer.Instance?.OpenModal != null) return false;
        if (!MatchesOpenKey(key, ChatSession.Settings.OpenKey)) return false;
        Open(edit: true, byKey: true);
        return true;
    }

    /// <summary>
    /// #96: with a pad, "down" where nothing is below the focus (Godot left it unhandled) goes to [Chat] if [Chat] is
    /// below — the screen's bottom edge is the only way in. Not over a dialog, the name menu or the Lounge settings.
    /// </summary>
    private bool TakeEdgeDown(InputEvent e)
    {
        if (!e.IsActionPressed(MegaInput.down) || e.IsEcho() || !PadMode) return false;
        return Root.GetViewport()?.GuiGetFocusOwner() is { } focus && EdgeDown(focus);
    }

    /// <summary>[Chat] takes the focus from <paramref name="focus"/> if it is below it and nothing else can (see <see cref="TakeEdgeDown"/>).</summary>
    private bool EdgeDown(Control focus)
    {
        if (IsOpen || _button.FocusMode == Control.FocusModeEnum.None || !_button.IsVisibleInTree()) return false;
        if (NModalContainer.Instance?.OpenModal != null || PlayerMenu.IsOpen || ChatSettingsPanel.IsOpen) return false;
        if (focus == _button || Root.IsAncestorOf(focus) || !focus.IsVisibleInTree()) return false;
        // [Chat] lies lower than the focus's middle (test-043 run 2: the waiting room's character buttons reach the screen's
        // bottom and overlap [Chat]'s height; nothing is below them, so down from there is the way to [Chat]).
        Rect2 from = focus.GetGlobalRect();
        if (_button.GetGlobalRect().Position.Y < from.Position.Y + from.Size.Y / 2) return false;
        _button.GrabFocus();
        return true;
    }

    private const string EdgeWatchMeta = "sl_chat_edge";

    /// <summary>
    /// #96 (test-043 run 3): the waiting room's character buttons point their bottom neighbour at themselves, so Godot
    /// takes "down" there (the focus stays) and it never reaches the unhandled pass. The control with the focus hears its
    /// input first (gui_input, before Godot moves the focus): a "down" that would stay or go nowhere goes to [Chat].
    /// </summary>
    private void OnFocusChanged(Control focus)
    {
        try
        {
            if (!GodotObject.IsInstanceValid(focus) || focus.HasMeta(EdgeWatchMeta) || Root.IsAncestorOf(focus)) return;
            focus.SetMeta(EdgeWatchMeta, true);
            focus.Connect(Control.SignalName.GuiInput, Callable.From<InputEvent>(e => OnFocusedInput(focus, e)));
        }
        catch (Exception e)
        {
            LoungeLog.Warn("chat: focus watch failed: " + e.Message);
        }
    }

    private void OnFocusedInput(Control focus, InputEvent e)
    {
        if (!e.IsActionPressed(MegaInput.down) || e.IsEcho() || !PadMode || !Root.Visible || !ChatSession.Active) return;
        if (!GodotObject.IsInstanceValid(focus) || !focus.HasFocus()) return;
        Control? next = focus.FindValidFocusNeighbor(Side.Bottom);
        if (next != null && next != focus) return; // Godot has somewhere to go
        if (EdgeDown(focus)) focus.AcceptEvent();
    }

    public static bool MatchesOpenKey(InputEventKey key, ChatKey open)
    {
        Key k = key.PhysicalKeycode != Key.None ? key.PhysicalKeycode : key.Keycode;
        return open switch
        {
            ChatKey.T => k == Key.T,
            ChatKey.Y => k == Key.Y,
            ChatKey.Slash => k == Key.Slash || key.Unicode == '/',
            _ => false,
        };
    }

    public static string KeyText(ChatKey key) => key switch
    {
        ChatKey.T => "T",
        ChatKey.Y => "Y",
        ChatKey.Slash => "/",
        _ => "",
    };

    // ───────────────────────────── typing ─────────────────────────────

    private void OnInputGui(InputEvent e)
    {
        if (!PlayerMenu.IsOpen && !SettingsOpen && !LanguagePickerOpen && _typing.TakeInput(e))
        {
            _input.AcceptEvent(); // #215: the open list's key
            if (e.IsActionPressed(MegaInput.cancel)) _swallowBackUntil = ChatSession.NowMs + SwallowBackMs;
            return;
        }
        if (!e.IsActionPressed(MegaInput.cancel) || e.IsEcho()) return;
        _input.AcceptEvent();
        // One layer per Esc (#72, test-029 E16: Esc on the settings panel folded the chat too): the name menu, then the
        // settings panel, then the chat. The same press comes back as the game's back action: swallow that one.
        _swallowBackUntil = ChatSession.NowMs + SwallowBackMs;
        if (PlayerMenu.IsOpen) Later(PlayerMenu.Close);
        else if (SettingsOpen) Later(CloseSettings);
        else if (LanguagePickerOpen) Later(CloseLanguagePicker);
        else if (_typing.EmojiOpen) Later(_typing.CloseEmoji);
        else Later(Fold);
    }

    /// <summary>The text field's text changed, by typing or from <see cref="ChatTyping"/>.</summary>
    private void OnTyped(string text) => _typingFor = text.Length == 0 ? null : _typingFor ?? ChatSession.Current;

    private void OnSubmitted(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            Later(Fold);
            return;
        }
        if (_typingFor != null && !ReferenceEquals(_typingFor, ChatSession.Current))
        {
            // #151: another tab came to the front by itself since the text was typed. Not sent; the text
            // stays, now for the tab on screen — a second Enter sends it there.
            _typingFor = ChatSession.Current;
            LoungeLog.Info("chat: the tab changed under the typed text; not sent");
            Later(() => FocusInput());
            return;
        }
        _follow.ToEnd(); // #204: also when a note comes instead of the line (too fast, couldn't send), or nothing at all
        ChatSession.SendResult result = ChatSession.Send(text);
        if (result is ChatSession.SendResult.Sent or ChatSession.SendResult.Empty)
        {
            _input.Text = "";
            _typingFor = null;
            _typing.Close();
        }
        Later(() => FocusInput());
    }

    // ───────────────────────────── a person's name menu (#72) ─────────────────────────────

    /// <summary>
    /// What a name on a chat line opens: the name menu, blocks recorded as "from the chat". The room chat's host can
    /// send the person away from the room (#65); the questions' host from the questions (#66 B). The chat room (C) has
    /// no one who can send others away: each player blocks for themself.
    /// </summary>
    private PlayerMenuTarget? MenuFor(ulong person, string name)
    {
        if (person == 0 || ChatSession.Current is not { } channel) return null;
        PersonTag? seen = channel.Lobby != 0 ? Game.PlayerLanguages.Tag(new Steamworks.CSteamID(channel.Lobby), person) : null;
        // #215: "@name" into the text field, for whom the "@" list of this tab has. The menu asks as it opens and again on the click.
        string? CallName() => _inputRow.Visible && ReferenceEquals(channel, ChatSession.Current) ? ChatPeople.CallName(channel, person) : null;
        PlayerMenuTarget target = channel.Kind switch
        {
            ChatChannelKind.Room => PlayerMenu.ForRoomMember(person, name, BlockSource.Chat, seen),
            ChatChannelKind.Ask when channel.IAmHost => new PlayerMenuTarget(person, name, BlockSource.Chat, seen,
                CanKick: () => AskSession.CanSendAway(channel, person) && !channel.SentAway.Contains(person),
                Kick: block => AskSession.SendAway(channel, person, block, seen)),
            _ => new PlayerMenuTarget(person, name, BlockSource.Chat, seen),
        };
        return target with { CallName = CallName, Call = () => { if (CallName() is { } called) _typing.Call(called); } };
    }

    /// <summary>The name a person called in a line has now; what the line says when Steam doesn't tell.</summary>
    private static string CalledName(ulong person, string inLine) => Steam.LoungeDirectory.PlayerName(person) is { Length: > 0 } now ? now : inLine;

    /// <summary>For the autotest kit: blocks <paramref name="person"/> as the name menu on their chat line does.</summary>
    public void BlockFromChat(ulong person, BlockScope scope)
    {
        if (person == 0) return;
        BlockListStore.Block(person, scope, BlockSource.Chat, MenuFor(person, "")?.Seen); // the session redraws without their lines
        LoungeLog.Info($"chat: blocked {person} ({scope}) from a chat line");
    }

    /// <summary>For the autotest kit: opens the name menu of <paramref name="person"/>'s newest line, as a click on the name does.</summary>
    public bool OpenNameMenu(ulong person)
    {
        if (!IsOpen) Open(edit: false);
        Control? name = _lines.FindChildren("ChatName*", "", true, false).OfType<Control>().LastOrDefault(c => c.GetMeta("person", 0UL).AsUInt64() == person);
        if (name == null || MenuFor(person, ChatSession.Log.Visible(Muted).LastOrDefault(e => e.Sender == person)?.Name ?? "") is not { } target) return false;
        PlayerMenu.Open(target, name.GlobalPosition + new Vector2(0, name.Size.Y), null);
        return true;
    }

    // ───────────────────────────── settings ─────────────────────────────

    public void OpenSettings()
    {
        if (_settingsPanel != null || !ChatSession.Active) return;
        _typing.Close();
        if (_input.IsEditing())
        {
            _input.Unedit();
            PlatformUtil.CloseVirtualKeyboard(); // #96 (review)
        }
        if (_input.HasFocus()) _input.ReleaseFocus(); // Esc then reaches the panel's layer first (#72)
        _settingsPanel = new ChatSettingsPanel(CloseSettings);
        Root.AddChild(_settingsPanel.Root);
    }

    public void CloseSettings()
    {
        if (_settingsPanel == null) return;
        ChatSettingsPanel panel = _settingsPanel;
        _settingsPanel = null;
        if (GodotObject.IsInstanceValid(panel.Root))
        {
            Root.RemoveChild(panel.Root);
            panel.Root.QueueFree();
        }
        if (IsOpen) Later(() => FocusInput());
    }

    /// <summary>Lays out and restyles everything for the current options and screen (lobby or run).</summary>
    private void ApplySettings()
    {
        _mover.OnScreen(ChatSession.Context); // #214
        ChatSettings s = ChatSession.Settings;
        _placement = ChatLayout.Place(s, ChatSession.Context, ChatSession.LobbyKind); // #172: Dread's corner is its best streak
        _placement = _placement with { Window = _mover.Place(_placement.Window, ChatSession.Context) };
        Put(_button, _placement.Button);
        Put(_window, _placement.Window);
        Put(_preview, _placement.Preview);
        // #96: [Chat] is on the pad's path in the Lounge and the waiting room; in a run the game's pad flow stays its own.
        // test-043 D2: with FocusMode All, Godot's search for a neighbour found [Chat] from the detail's buttons (the arrow
        // keys left the window for it). Click keeps it out of that search; the pad reaches it from the bottom edge only
        // (TakeEdgeDown), and grabbing the focus (fold, edge) still works.
        _button.FocusMode = ChatSession.Context == ChatContext.Run ? Control.FocusModeEnum.None : Control.FocusModeEnum.Click;
        // #96 (review): in a run the open window stays out of the game's pad flow too; its field can still take the focus
        // (T, a click), just not by the arrows.
        _padStop = ChatSession.Context == ChatContext.Run ? Control.FocusModeEnum.None : Control.FocusModeEnum.All;
        _input.FocusMode = ChatSession.Context == ChatContext.Run ? Control.FocusModeEnum.Click : Control.FocusModeEnum.All;
        foreach (Node n in _window.FindChildren("*", "", true, false))
        {
            if (n is NClickableControl c && c != _button && c.FocusMode != Control.FocusModeEnum.Click) c.FocusMode = _padStop;
        }
        if (_note.Icon.FocusMode != _padStop) _note.Icon.FocusMode = _padStop;
        _tabsShown = null; // the tabs take the new focus mode
        FitHeader(); // the window's width may have changed
        _preview.Alignment = _placement.PreviewAbove ? BoxContainer.AlignmentMode.End : BoxContainer.AlignmentMode.Begin;
        _preview.GrowVertical = _placement.PreviewAbove ? Control.GrowDirection.Begin : Control.GrowDirection.End;

        string key = KeyText(s.OpenKey);
        UiKit.SetText(_buttonLabel, key.Length > 0 ? LoungeText.Format("CHAT.buttonKey", ("key", key)) : LoungeText.Get("CHAT.button"));

        float alpha = s.Opacity / 100f;
        _windowBg.SelfModulate = new Color(0.06f, 0.14f, 0.17f, alpha * 0.96f);
        _windowBg.Visible = alpha > 0;
        if (ChatFonts.For(s.Font) is { } font) _input.AddThemeFontOverride("font", font);
        _input.AddThemeFontSizeOverride("font_size", s.FontSize);
        if (IsOpen) _typing.Refresh();

        _renderedVersion = -1;
        _previewVersion = -1;
        if (IsOpen)
        {
            RenderLines();
            RenderNote();
        }
        else
        {
            RenderPreview();
        }
        TellMoved();
        RenderBadge();
    }

    /// <summary>Places <paramref name="c"/>; if its content needs more room (long wrapped lines), it grows away from the screen edge.</summary>
    private static void Put(Control c, ChatRect r)
    {
        UiKit.Place(c, r.AnchorX, r.AnchorY, r.AnchorX, r.AnchorY, r.Left, r.Top, r.Right, r.Bottom);
        c.GrowHorizontal = r.AnchorX >= 1 ? Control.GrowDirection.Begin : Control.GrowDirection.End;
        c.GrowVertical = r.AnchorY >= 1 ? Control.GrowDirection.Begin : r.AnchorY > 0 ? Control.GrowDirection.Both : Control.GrowDirection.End;
    }

    // ───────────────────────────── drawing lines ─────────────────────────────

    private void OnLineAdded(ChatChannel channel, ChatEntry entry)
    {
        if (!Root.Visible) return;
        bool current = ReferenceEquals(channel, ChatSession.Current);
        if (IsOpen)
        {
            if (!current)
            {
                RenderTabs(); // the other tab's unread count
                return;
            }
            if (entry.Mine) _follow.ToEnd(); // #204
            RenderLines();
            return;
        }
        // #66: a question for the host, or the host's answer, comes to the front while folded: it is why the tab is there.
        // (Also "… came to ask a question": the host sees who is there before they type.)
        if (!current && channel.Kind == ChatChannelKind.Ask && !entry.Mine && (entry.Kind == ChatEntryKind.Message || entry.Sender != 0))
        {
            ChatSession.Select(channel);
        }
        RenderPreview();
        RenderBadge();
        RenderTabs();
        if (entry.Kind != ChatEntryKind.Message || entry.Mine) return;
        // The chat room (C) can be busy: no sound or flash for it unless it is the tab shown (or a line names me).
        ChatSettings s = ChatSession.Settings;
        bool named = entry.Mentioned && s.HighlightMentions; // #215: with the highlight off, a line that names me is one like the others
        if (channel.Kind == ChatChannelKind.Lounge && !ReferenceEquals(channel, ChatSession.Current) && !named) return;
        if (s.Sound)
        {
            try
            {
                NAudioManager.Instance?.PlayOneShot(AlertSound, named ? 1f : 0.7f);
            }
            catch (Exception e)
            {
                LoungeLog.Warn("chat sound failed: " + e.Message);
            }
        }
        if (s.Flash) Flash(named);
    }

    private void Flash(bool strong)
    {
        _flash?.Kill();
        _buttonImage.SelfModulate = UiKit.ButtonTint;
        _flash = _button.CreateTween();
        Color on = strong ? UiKit.Warn : UiKit.PrimaryButtonHoverTint;
        for (int i = 0; i < 3; i++)
        {
            _flash.TweenProperty(_buttonImage, "self_modulate", on, 0.18);
            _flash.TweenProperty(_buttonImage, "self_modulate", UiKit.ButtonTint, 0.28);
        }
    }

    private void RenderBadge()
    {
        (int unread, int mentions) = ChatSession.UnreadAll(); // #66: every tab
        _badge.Visible = !IsOpen && unread > 0;
        if (_badge.Visible)
        {
            UiKit.SetText(_badge, unread > 99 ? "99+" : unread.ToString(System.Globalization.CultureInfo.InvariantCulture));
            _badge.AddThemeColorOverride(ThemeConstants.Label.FontColor, mentions > 0 && ChatSession.Settings.HighlightMentions ? UiKit.Warn : new Color(1, 1, 1));
        }
    }

    private void RenderNote()
    {
        _noteAt = ChatSession.NowMs;
        int muted = ChatSession.MutedInRoom();
        ChatChannel? c = ChatSession.Current;
        string about = c switch
        {
            { Kind: ChatChannelKind.Lounge, Lobby: not 0 } => LoungeText.Count("ROOMCHAT.loungePeople", ChatLobbies.MemberCount(c.Lobby)),
            { Kind: ChatChannelKind.Ask, IAmHost: true } => LoungeText.Get("ROOMCHAT.questionsNote"),
            { Kind: ChatChannelKind.Ask } => LoungeText.Get("ROOMCHAT.askNote"),
            _ => LoungeText.Get("CHAT.loungeOnly"),
        };
        string note = muted > 0 ? LoungeText.Count("CHAT.blockedHere", muted) : about;
        _note.Show(note);
    }

    private void RenderLines()
    {
        _renderedVersion = ChatSession.Log.Version;
        // #204: another conversation (a tab, the chat room in another language) starts at its newest line.
        if (!ReferenceEquals(_renderedChannel, ChatSession.Current)) _follow.ToEnd();
        _renderedChannel = ChatSession.Current;
        _follow.Redrawing();
        Clear(_lines);
        ChatSettings s = ChatSession.Settings;
        var shown = ChatSession.Log.Visible(Muted).ToList();
        if (shown.Count == 0)
        {
            Label empty = LineLabel(LoungeText.Get("CHAT.empty"), UiKit.Muted, s);
            empty.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _lines.AddChild(empty);
        }
        foreach (ChatEntry e in shown) _lines.AddChild(Row(e, s, withMenu: true));
        _follow.Redrawn(shown);
    }

    private void RenderPreview()
    {
        _previewVersion = ChatSession.Log.Version;
        _previewChannel = ChatSession.Current;
        ChatSettings s = ChatSession.Settings;
        long now = ChatSession.NowMs;
        long fade = s.FadeSeconds * 1000L;
        IReadOnlyList<ChatEntry> lines = ChatSession.Log.Preview(now, fade, s.PreviewLines, Muted);
        _previewRefreshAt = ChatSession.Log.NextFadeAt(now, fade, s.PreviewLines, Muted) ?? long.MaxValue;
        Clear(_preview);
        foreach (ChatEntry e in lines)
        {
            Control row = Row(e, s, withMenu: false);
            float alpha = Math.Min(0.85f, s.Opacity / 100f);
            if (alpha > 0)
            {
                var bg = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
                var style = new StyleBoxFlat { BgColor = new Color(0.04f, 0.09f, 0.11f, alpha), ContentMarginLeft = 8, ContentMarginRight = 8, ContentMarginTop = 2, ContentMarginBottom = 2 };
                style.SetCornerRadiusAll(6);
                bg.AddThemeStyleboxOverride("panel", style);
                bg.AddChild(row);
                _preview.AddChild(bg);
            }
            else
            {
                _preview.AddChild(row);
            }
        }
    }

    private static void Clear(Node container)
    {
        foreach (Node child in container.GetChildren())
        {
            container.RemoveChild(child);
            child.QueueFree();
        }
    }

    /// <summary>One line: [time] [★ name] text. Plain labels only (design doc §7.1); the name opens the name menu (#72).</summary>
    private Control Row(ChatEntry e, ChatSettings s, bool withMenu)
    {
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Name = "ChatLine" + e.Seq };
        row.AddThemeConstantOverride("separation", 8);
        if (s.Timestamps)
        {
            row.AddChild(LineLabel(e.LocalTime.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture), UiKit.Dim, s));
        }
        if (e.Kind == ChatEntryKind.Notice)
        {
            Label notice = LineLabel(e.Text, UiKit.Muted, s);
            notice.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            notice.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            row.AddChild(notice);
            return row;
        }

        Color mine = MyColor(s.MyColor);
        Color nameColor = e.Mine ? mine : e.SenderIsFriend && s.MarkFriends ? UiKit.Friend : new Color(0.62f, 0.86f, 0.84f);
        string name = e.Name.Length > 0 ? e.Name : LoungeText.Get("CHAT.unknown");
        if (e.SenderIsHost && s.MarkHost) name = "★ " + name;
        // #77: name · language · flag (NameTag; the option "language and flag after names" hides the last two), then ":".
        Label nameLabel = LineLabel(name, nameColor, s);
        Label CodeLabel()
        {
            Label l = LineLabel("", UiKit.Muted, s);
            l.AddThemeFontSizeOverride(ThemeConstants.Label.FontSize, Math.Max(12, s.FontSize - 4));
            l.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            return l;
        }
        var tag = new NameTag(nameLabel, CodeLabel, Math.Max(12, s.FontSize - 6), separation: 4);
        tag.Root.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
        Steamworks.CSteamID lobby = new(ChatSession.Current?.Lobby ?? 0); // #66: the tab's lobby holds the member data
        tag.Set(e.Sender, null, e.Sender == 0 ? "" : MemberLanguages.Label(SpireLounge.Game.PlayerLanguages.Of(lobby, e.Sender)), e.Sender == 0 ? null : SpireLounge.Game.PlayerLanguages.CountryOf(lobby, e.Sender));
        tag.ShowTags = s.NameTags;
        // #72 (test-035: "🇦🇺 :"): the colon sits right after the last part shown, with no gap of its own. The language,
        // the flag and the colon go into one tight row; a small gap before it only when a language or flag shows.
        tag.Root.AddThemeConstantOverride("separation", 0);
        var tail = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsVertical = Control.SizeFlags.ShrinkBegin };
        tail.AddThemeConstantOverride("separation", 2);
        bool tagsShown = tag.Language.Visible || tag.Flag.Visible || tag.CountryText.Visible;
        tail.AddChild(new Control { CustomMinimumSize = new Vector2(4, 0), MouseFilter = Control.MouseFilterEnum.Ignore, Visible = tagsShown });
        foreach (Control part in new Control[] { tag.Language, tag.Flag, tag.CountryText })
        {
            part.GetParent()?.RemoveChild(part);
            tail.AddChild(part);
        }
        tail.AddChild(LineLabel(":", nameColor, s));
        tag.Root.AddChild(tail);
        row.AddChild(tag.Root);
        if (withMenu && e.Sender != 0)
        {
            // #72: the name opens the name menu (profile, add friend, block ...) instead of a [Block] on every line.
            ulong person = e.Sender;
            string who = e.Name;
            nameLabel.Name = "ChatName" + e.Seq;
            nameLabel.SetMeta("person", person);
            PlayerMenu.AttachMouse(nameLabel, () => MenuFor(person, who));
        }

        Color textColor = e.Mine ? mine : e.Mentioned && s.HighlightMentions ? UiKit.Warn : UiKit.Cream;
        string shown = ChatText.GlueEmoji(e.Text); // #72: an emoji stays with the word before it
        Label text = LineLabel(shown, textColor, s);
        text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        text.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        text.Name = "ChatText";
        if (ChatNames.Moved(e.Named, e.Text, shown) is { Count: > 0 } calls)
        {
            // #215: "@name" in its own color; in the open window it opens that person's name menu.
            ChatCalls.Show(text, calls, e.Seq.ToString(System.Globalization.CultureInfo.InvariantCulture), color => LineLabel(shown, color, s, outline: false),
                withMenu ? (piece, call) => PlayerMenu.AttachMouse(piece, () => MenuFor(call.Person, CalledName(call.Person, shown.Substring(call.Start + 1, call.Length - 1)))) : null);
        }
        row.AddChild(text);

        if (e.Mentioned && s.HighlightMentions)
        {
            var bg = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            var style = new StyleBoxFlat { BgColor = new Color(0.94f, 0.78f, 0.32f, 0.16f) };
            style.SetCornerRadiusAll(4);
            bg.AddThemeStyleboxOverride("panel", style);
            bg.AddChild(row);
            return bg;
        }
        return row;
    }

    private static Label LineLabel(string text, Color color, ChatSettings s, bool outline = true)
    {
        var label = new Label { Text = text, MouseFilter = Control.MouseFilterEnum.Ignore, VerticalAlignment = VerticalAlignment.Top };
        if (ChatFonts.For(s.Font) is { } font) label.AddThemeFontOverride(ThemeConstants.Label.Font, font);
        label.AddThemeFontSizeOverride(ThemeConstants.Label.FontSize, s.FontSize);
        label.AddThemeColorOverride(ThemeConstants.Label.FontColor, color);
        if (s.Outline && outline)
        {
            label.AddThemeConstantOverride(ThemeConstants.Label.OutlineSize, Math.Max(4, s.FontSize / 4));
            label.AddThemeColorOverride(ThemeConstants.Label.FontOutlineColor, new Color(0, 0, 0, 0.85f));
        }
        return label;
    }

    public static Color MyColor(ChatColor c) => c switch
    {
        ChatColor.Cream => UiKit.Cream,
        ChatColor.Green => UiKit.Good,
        ChatColor.Blue => new Color(0.55f, 0.75f, 1f),
        ChatColor.Pink => new Color(1f, 0.6f, 0.8f),
        ChatColor.Orange => new Color(1f, 0.66f, 0.3f),
        _ => UiKit.Gold,
    };

    // ───────────────────────────── for the autotest kit ─────────────────────────────

    /// <summary>What the chat shows now, as text (kit "chat_read").</summary>
    public (bool Visible, bool Open, int Unread, string Button, string Note, List<string> Preview, List<string> Lines) Describe()
    {
        static string Text(Node n) => string.Join(" ", n.FindChildren("*", "Label", true, false).OfType<Label>().Where(l => l.IsVisibleInTree() && l.Name != ChatCalls.CopyName).Select(l => l.Text));
        var preview = _preview.GetChildren().Select(Text).ToList();
        var lines = _lines.GetChildren().Select(Text).ToList();
        return (Root.Visible, IsOpen, ChatSession.Log.Unread, _buttonLabel.Text, _note.Text, preview, lines);
    }

    /// <summary>#215: the names colored in the lines on screen, as drawn (kit "chat"): the open window's, or the preview's.</summary>
    public IEnumerable<(string Name, bool Me, ulong Person, int Parts, Control Piece)> DescribeCalls() => ChatCalls.Describe(IsOpen ? _lines : _preview);

    public ChatPlacement Placement => _placement;

    /// <summary>#214: the screen the window is placed on, in game units (kit "chat", "chat_drag").</summary>
    public Vector2 ScreenSize => Root.Size;

    /// <summary>
    /// #214: a point of the open window to press (kit "chat_drag"): it is dragged by the "title", the margin over it
    /// ("top") and the row right of the last tab ("tabs"), not by its "lines", nor by the "popup" over it (the margin of
    /// the "@" list or the emoji window, #215). Null: no such point now.
    /// </summary>
    public Vector2? Grip(string part)
    {
        Rect2 window = _window.GetGlobalRect();
        switch (part)
        {
            case "title" when _title.Size.X > 0: return _title.GetGlobalRect().GetCenter();
            case "top": return new Vector2(window.GetCenter().X, window.Position.Y + ChatLayout.Padding / 2);
            case "tabs" when _tabs.Visible && _tabs.GetChildren().OfType<Control>().LastOrDefault() is { } last:
                Rect2 tab = last.GetGlobalRect();
                float right = _tabs.GetGlobalRect().End.X;
                return right - tab.End.X > 8 ? new Vector2((tab.End.X + right) / 2, tab.GetCenter().Y) : null;
            case "lines": return _scroll.GetGlobalRect().GetCenter();
            case "popup": return _typing.OpenBox is { } popup ? popup.Position + new Vector2(4, 4) : null;
            default: return null;
        }
    }

    /// <summary>#204: where the open window's lines are scrolled to (kit "chat", <c>scroll</c>).</summary>
    public (bool Follows, bool AtEnd, double Value, double End, bool LastShown, long TopLine, double Into) DescribeScroll() => _follow.Describe();

    /// <summary>
    /// #97 (test-040): the open window's controls (buttons, the text field, the hint's "?", the tabs) that are not
    /// wholly inside the window's own box and the screen, as "name (x1,y1)–(x2,y2)". Empty when the window is folded.
    /// The kit's <c>windowFits</c> looked only at the window's planned place, so a header pushed past the screen's
    /// edge (its [Fold] and [Send] off the screen) still read as fitting.
    /// </summary>
    public List<string> Overflow()
    {
        var outside = new List<string>();
        if (!IsOpen || !_window.IsVisibleInTree()) return outside;
        const float slack = 2;
        Rect2 window = _window.GetGlobalRect().Grow(slack);
        Rect2 screen = Root.GetViewportRect().Grow(slack);
        foreach (Node n in _window.FindChildren("*", "", true, false))
        {
            if (n is not Control c || !c.IsVisibleInTree()) continue;
            if (c is not (NClickableControl or BaseButton or LineEdit) && c != _title) continue;
            Rect2 r = c.GetGlobalRect();
            if (r.Size.X <= 0 || r.Size.Y <= 0) continue;
            if (window.Encloses(r) && screen.Encloses(r)) continue;
            outside.Add($"{c.Name} ({r.Position.X:0},{r.Position.Y:0})–({r.End.X:0},{r.End.Y:0})");
        }
        return outside;
    }

    /// <summary>#215: the "@" list and the emoji window (kit "chat"), and the text field with its cursor.</summary>
    public ChatTyping Typing => _typing;

    public LineEdit Input => _input;

    /// <summary>The window's title and tab texts as drawn (kit "chat").</summary>
    public (string Title, List<string> Tabs) DescribeTabs() =>
        (_title.Text, _tabs.Visible ? _tabs.GetChildren().OfType<NButton>().Select(b => b.FindChildren("*", "Label", true, false).OfType<Label>().FirstOrDefault()?.Text ?? "").ToList() : new List<string>());

    /// <summary>Muted in the selected tab: blocked, or sent away from the host's questions (#66).</summary>
    private static bool Muted(ulong steamId) =>
        ChatSession.Current is { } c ? ChatSession.IsMutedIn(c, steamId) : ChatSession.IsMuted(steamId);
}
