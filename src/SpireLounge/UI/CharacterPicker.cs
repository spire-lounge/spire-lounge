using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using SpireLounge.Core;
using SpireLounge.Core.Chat;
using SpireLounge.Game;
using SpireLounge.Localization;

namespace SpireLounge.UI;

/// <summary>
/// A line that picks several characters (#104): "Ban characters" in the hosting settings and the room setup, and Quick
/// Join's one-character condition. While every tickbox fits on the line (the vanilla game's five), the line is the
/// tickboxes, as before (<see cref="TickboxFlow"/>). Once they don't — a beta or modded game, or the autotest's
/// stand-ins (#48) — the line is [Choose (N)] and the picks in a few words ("The Ironclad · The Silent +2"), and the
/// tickboxes are in <see cref="CharacterPickerWindow"/>. Which one is decided once, from the names' widths in the
/// language's own font (<see cref="CharacterPicks.Choose"/>).
/// Stand-ins are on screen only: ticking one does nothing, and <see cref="Picked"/> never holds one.
/// </summary>
internal sealed class CharacterPickLine
{
    private const int FontSize = 24;
    private const float Gap = 16;

    /// <summary>The indented line: add it where the tickbox row was.</summary>
    public Control Root { get; }

    public PickShape Shape { get; }

    /// <summary>The controls on screen changed (the flow wrapped, or the line was built): link focus again.</summary>
    public event Action? Relaid;

    /// <summary>The player changed the picks (not raised by <see cref="SetPicked"/>).</summary>
    public event Action? Changed;

    private readonly IReadOnlyList<string> _ids;
    private readonly Func<string, string> _name;
    private readonly string _title;
    private readonly int? _max;
    private readonly HashSet<string> _picked = new();

    // Inline.
    private readonly TickboxFlow? _flow;
    private readonly List<(string Id, NTickbox Box)> _boxes = new();
    private bool _quiet;

    // List.
    private readonly NButton? _choose;
    private readonly Label? _chooseLabel;
    private readonly Label? _summary;

    /// <param name="ids">The characters in the game's order, stand-ins included.</param>
    /// <param name="name">A character's name on screen.</param>
    /// <param name="title">The list window's title.</param>
    /// <param name="max">At most this many real characters ticked (null = any).</param>
    /// <param name="indent">The line's indent (the label column).</param>
    /// <param name="room">The line's width after the indent, in 1080p pixels.</param>
    /// <param name="minWidth">A tickbox's least width.</param>
    /// <param name="nodeName">The [Choose] button is "&lt;nodeName&gt;Choose" (autotest).</param>
    public CharacterPickLine(IReadOnlyList<string> ids, Func<string, string> name, string title, int? max, float indent, float room,
        float minWidth, string nodeName, bool visible)
    {
        _ids = ids;
        _name = name;
        _title = title;
        _max = max;

        Font? font = ChatFonts.For(ChatFont.Bold); // the language's own bold font, as the tickbox labels draw in
        List<float> widths = ids.Select(id => CharacterPicks.TickboxWidth(Measure(font, name(id)), minWidth)).ToList();
        Shape = CharacterPicks.Choose(widths, room, Gap);

        if (Shape == PickShape.Inline)
        {
            _flow = new TickboxFlow(indent, visible);
            _flow.Relaid += () => Relaid?.Invoke();
            foreach (string id in ids)
            {
                NTickbox t = UiKit.Tickbox(name(id), new Vector2(minWidth, 56), fontSize: FontSize, hug: true);
                string character = id;
                t.Connect(NTickbox.SignalName.Toggled, Callable.From<NTickbox>(b => OnToggled(character, b)));
                t.Connect(Node.SignalName.Ready, Callable.From(() => t.IsTicked = _picked.Contains(character)));
                _flow.Add(t);
                _boxes.Add((id, t));
            }
            Root = _flow.Root;
            return;
        }

        var line = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = visible, CustomMinimumSize = new Vector2(0, 60) };
        line.AddThemeConstantOverride("separation", 16);
        line.AddChild(new Control { CustomMinimumSize = new Vector2(indent, 0), MouseFilter = Control.MouseFilterEnum.Ignore });
        _choose = UiKit.HugButton(ChooseText(), 56, 160, 360, primary: false, OpenWindow, out Label chooseLabel, fontSize: FontSize);
        _chooseLabel = chooseLabel;
        _choose.Name = nodeName + "Choose";
        _choose.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        line.AddChild(_choose);
        _summary = UiKit.Label("", UiKit.BoldFont, FontSize, UiKit.Gold, minSize: 14, outline: 8, outlineColor: UiKit.GoldOutline);
        _summary.Name = nodeName + "Picked";
        _summary.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _summary.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _summary.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        line.AddChild(_summary);
        Root = line;
        ShowPicked();
    }

    private static float Measure(Font? font, string text) =>
        font != null && text.Length > 0 ? font.GetStringSize(text, HorizontalAlignment.Left, -1, FontSize).X + 8 : HintFit.Width(text, FontSize);

    public bool Visible
    {
        get => Root.Visible;
        set => Root.Visible = value;
    }

    /// <summary>The ticked real characters, in the game's order.</summary>
    public IReadOnlyList<string> Picked => _ids.Where(_picked.Contains).ToList();

    /// <summary>Shows <paramref name="ids"/> as ticked, without raising <see cref="Changed"/>.</summary>
    public void SetPicked(IEnumerable<string> ids)
    {
        _picked.Clear();
        foreach (string id in ids)
        {
            if (!LobbyCharacters.IsStandIn(id)) _picked.Add(id);
        }
        _quiet = true;
        try
        {
            foreach ((string id, NTickbox box) in _boxes)
            {
                if (box.IsNodeReady()) box.IsTicked = _picked.Contains(id);
            }
        }
        finally
        {
            _quiet = false;
        }
        ShowPicked();
    }

    /// <summary>Controller focus, line by line: the tickboxes as laid out, or [Choose].</summary>
    public List<List<Control>> Lines()
    {
        if (!Root.Visible) return new List<List<Control>>();
        if (_flow != null) return _flow.Lines();
        return _choose != null ? new List<List<Control>> { new() { _choose } } : new List<List<Control>>();
    }

    private void OnToggled(string id, NTickbox box)
    {
        if (_quiet) return;
        bool want = box.IsTicked;
        if (want && (LobbyCharacters.IsStandIn(id) || !CharacterPicks.CanTick(_picked, id, _max)))
        {
            box.IsTicked = false; // stand-ins are on screen only (#48); "ban" keeps one character playable
            return;
        }
        if (want) _picked.Add(id);
        else _picked.Remove(id);
        Changed?.Invoke();
    }

    private void OpenWindow()
    {
        if (_choose == null) return;
        CharacterPickerWindow.Open(_title, _ids, _name, _picked, _max, _choose, picked =>
        {
            _picked.Clear();
            foreach (string id in picked) _picked.Add(id);
            ShowPicked();
            Changed?.Invoke();
        });
    }

    private string ChooseText() => LoungeText.Format("PICK.choose", ("count", _picked.Count));

    private void ShowPicked()
    {
        if (_choose == null || _chooseLabel == null || _summary == null) return;
        UiKit.SetText(_chooseLabel, ChooseText());
        UiKit.Hug(_choose, _chooseLabel, FontSize, 160, 360);
        UiKit.SetText(_summary, CharacterPicks.Summary(Picked.Select(_name).ToList()));
    }
}

/// <summary>
/// The list window of <see cref="CharacterPickLine"/> (#104): the title, every character's tickbox in a scrolling
/// column, and [OK] / [Cancel]. Up / down walk the column (the scroll follows), then the two buttons; Esc / B or a click
/// outside the window is [Cancel] (patch #11 asks <see cref="TakeInput"/> first). The picks change only on [OK]. One
/// window at a time, on top of the Lounge's windows and the chat (under the game's dialogs); it closes with the window
/// it was opened from, and focus goes back to [Choose].
/// </summary>
internal static class CharacterPickerWindow
{
    public const string RootName = "SpireLoungeCharacterPicker";
    private const float Width = 720;
    private const float MaxHeight = 860;
    private const float RowHeight = 56;
    private const long SwallowBackMs = 200;

    private static Control? _root;
    private static Control? _returnFocus;
    private static Callable? _fromExit;
    private static long _swallowBackUntil;

    public static bool IsOpen => _root != null && GodotObject.IsInstanceValid(_root);

    private static long NowMs => (long)Time.GetTicksMsec();

    /// <param name="picked">The real characters ticked now.</param>
    /// <param name="from">[Choose]: focus comes back here, and the window closes when it leaves the screen.</param>
    /// <param name="onOk">[OK], with the ticked real characters in the game's order.</param>
    public static void Open(string title, IReadOnlyList<string> ids, Func<string, string> name, IReadOnlyCollection<string> picked, int? max,
        Control from, Action<IReadOnlyList<string>> onOk)
    {
        if (NGame.Instance is not { } game) return;
        Close(restoreFocus: false);
        _returnFocus = from;
        var ticked = new HashSet<string>(picked);

        var root = new Control { Name = RootName, MouseFilter = Control.MouseFilterEnum.Stop, ProcessMode = Node.ProcessModeEnum.Always };
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var dim = new ColorRect { Color = new Color(0, 0, 0, 0.55f), MouseFilter = Control.MouseFilterEnum.Stop };
        dim.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        dim.Connect(Control.SignalName.GuiInput, Callable.From<InputEvent>(e =>
        {
            if (e is not InputEventMouseButton { Pressed: true }) return;
            dim.AcceptEvent();
            Later(() => Close(restoreFocus: true)); // a click outside = [Cancel]
        }));
        root.AddChild(dim);

        float height = Math.Min(MaxHeight, 24 + 52 + 12 + ids.Count * (RowHeight + 4) + 12 + 78 + 28);
        NinePatchRect panel = UiKit.Panel(new Color(0.06f, 0.15f, 0.18f, 0.97f));
        panel.Name = "Panel";
        panel.MouseFilter = Control.MouseFilterEnum.Stop;
        UiKit.Place(panel, 0.5f, 0.5f, 0.5f, 0.5f, -Width / 2, -height / 2 - 20, Width / 2, height / 2 - 20);
        root.AddChild(panel);

        var margin = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 32);
        margin.AddThemeConstantOverride("margin_right", 32);
        margin.AddThemeConstantOverride("margin_top", 24);
        margin.AddThemeConstantOverride("margin_bottom", 28);
        panel.AddChild(margin);

        var column = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 12);
        margin.AddChild(column);

        Label head = UiKit.Label(title, UiKit.TitleFont, 34, UiKit.Gold, minSize: 20, outline: 12, outlineColor: UiKit.GoldOutline);
        head.Name = "Title";
        head.HorizontalAlignment = HorizontalAlignment.Center;
        head.CustomMinimumSize = new Vector2(0, 52);
        column.AddChild(head);

        var scroll = new ScrollContainer
        {
            Name = "Scroll",
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true,
            MouseFilter = Control.MouseFilterEnum.Pass,
        };
        column.AddChild(scroll);
        var list = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        list.AddThemeConstantOverride("separation", 4);
        scroll.AddChild(list);

        var boxes = new List<Control>();
        foreach (string id in ids)
        {
            NTickbox t = UiKit.Tickbox(name(id), new Vector2(Width - 64 - 24, RowHeight), fontSize: 26);
            t.Name = "Pick_" + id;
            Highlight(t);
            string character = id;
            t.Connect(Node.SignalName.Ready, Callable.From(() => t.IsTicked = ticked.Contains(character)));
            t.Connect(NTickbox.SignalName.Toggled, Callable.From<NTickbox>(b =>
            {
                if (b.IsTicked && (LobbyCharacters.IsStandIn(character) || !CharacterPicks.CanTick(ticked, character, max)))
                {
                    b.IsTicked = false; // stand-ins are on screen only (#48); "ban" keeps one character playable
                    return;
                }
                if (b.IsTicked) ticked.Add(character);
                else ticked.Remove(character);
            }));
            list.AddChild(t);
            boxes.Add(t);
        }

        var buttons = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
        buttons.AddThemeConstantOverride("separation", 40);
        NButton ok = UiKit.TextButton(LoungeText.Get("PICK.ok"), new Vector2(260, 78), primary: true, () => Later(() =>
        {
            Close(restoreFocus: true);
            onOk(ids.Where(ticked.Contains).ToList());
        }));
        ok.Name = "CharacterPickerOk";
        buttons.AddChild(ok);
        NButton cancel = UiKit.TextButton(LoungeText.Get("SETUP.cancel"), new Vector2(260, 78), primary: false, () => Later(() => Close(restoreFocus: true)));
        cancel.Name = "CharacterPickerCancel";
        buttons.AddChild(cancel);
        column.AddChild(buttons);

        game.AddChild(root);
        // Above the chat and every Lounge window; below the game's hover tips, dialogs and transitions.
        Node? under = game.GetNodeOrNull(ChatWindow.RootName) ?? game.ReactionContainer;
        if (under != null && GodotObject.IsInstanceValid(under) && under.GetParent() == game) game.MoveChild(root, under.GetIndex() + 1);
        _root = root;

        // The window goes with the place it was opened from (the lobby closed under the hosting settings, say).
        _fromExit = Callable.From(() => Close(restoreFocus: false));
        from.Connect(Node.SignalName.TreeExiting, _fromExit.Value);

        FocusLines.Link(boxes.Select(b => new List<Control> { b }).ToList(), new List<Control> { ok, cancel });
        Control first = boxes.Count > 0 ? boxes[0] : ok;
        Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(first) && first.IsVisibleInTree()) first.GrabFocus();
        }).CallDeferred();
        LoungeLog.Info($"character picker: {title} ({ids.Count} characters, {ticked.Count} ticked)");
    }

    /// <summary>
    /// #104 (test-045 mac-M3): the game's tickbox only grows a little when focused, which can't be seen down a long
    /// list. The focused line gets a row behind it (the list rows' hover colour, a gold edge), as a controller user
    /// needs to see where they are.
    /// </summary>
    private static void Highlight(NTickbox box)
    {
        var style = new StyleBoxFlat { BgColor = UiKit.RowHoverTint, BorderColor = UiKit.Gold };
        style.SetCornerRadiusAll(6);
        style.SetBorderWidthAll(2);
        var row = new Panel { Name = "FocusRow", MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        row.AddThemeStyleboxOverride("panel", style);
        UiKit.Place(row, 0, 0, 1, 1, -8, 2, 0, -2);
        box.AddChild(row);
        box.MoveChild(row, 0); // behind the tick and the name
        box.Connect(NClickableControl.SignalName.Focused, Callable.From<NClickableControl>(_ => row.Visible = true));
        box.Connect(NClickableControl.SignalName.Unfocused, Callable.From<NClickableControl>(_ => row.Visible = false));
    }

    public static void Close() => Close(restoreFocus: true);

    private static void Close(bool restoreFocus)
    {
        Control? root = _root;
        _root = null;
        if (root != null && GodotObject.IsInstanceValid(root))
        {
            root.GetParent()?.RemoveChild(root);
            root.QueueFree();
        }
        Control? back = _returnFocus;
        _returnFocus = null;
        if (_fromExit is { } exit && back != null && GodotObject.IsInstanceValid(back) && back.IsConnected(Node.SignalName.TreeExiting, exit))
        {
            back.Disconnect(Node.SignalName.TreeExiting, exit);
        }
        _fromExit = null;
        if (restoreFocus && back != null && GodotObject.IsInstanceValid(back) && back.IsVisibleInTree() && back.FocusMode != Control.FocusModeEnum.None)
        {
            back.GrabFocus();
        }
    }

    /// <summary>
    /// Esc / B while the window is open is [Cancel], and nothing else (patch #11 asks first). True = taken. A press
    /// reaches the game twice (the key, then the game's back action): the second one is swallowed too.
    /// </summary>
    public static bool TakeInput(InputEvent e)
    {
        bool back = e.IsActionPressed(MegaInput.cancel) || e.IsActionPressed(MegaInput.pauseAndBack);
        if (!back) return false;
        if (NowMs < _swallowBackUntil) return true;
        if (!IsOpen) return false;
        Close(restoreFocus: true);
        _swallowBackUntil = NowMs + SwallowBackMs;
        return true;
    }

    private static void Later(Action action) => Callable.From(() =>
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            LoungeLog.Error("character picker: " + e);
        }
    }).CallDeferred();
}
