using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using SpireLounge.Core;
using SpireLounge.Localization;

namespace SpireLounge.UI;

/// <summary>
/// A settings line's [value ▾] (#125: in a long list, stepping one by one with ◀ ▶ makes a row hard to find): the
/// chosen row's words and the game's dropdown arrow; a press opens <see cref="ListPickerWindow"/>. Replaces ◀ ▶ for the long lists (main language, country,
/// chat room language); the short ones keep ◀ ▶.
/// </summary>
internal sealed class ListPickButton
{
    /// <summary>Set on the button, for the autotest kit's <c>choose</c>.</summary>
    public const string Meta = "spire_lounge_list_pick";

    public const float Width = 420;
    private const float Height = 56;
    private const int FontSize = 22;
    private const string ArrowTexture = GameAssets.LeftArrow;

    public NButton Button { get; }

    private readonly Label _label;
    private readonly string _title;
    private readonly IReadOnlyList<PickItem> _items;
    private readonly Action<PickItem> _onPicked;
    private string _key;

    /// <param name="name">The button's node name (the kit's target, as the ◀ ▶ row was).</param>
    /// <param name="title">The window's title (the line's label).</param>
    /// <param name="items">The rows, in order (<see cref="PickList.Order"/>).</param>
    /// <param name="key">The chosen row's key.</param>
    /// <param name="onPicked">A row was picked (also the one already chosen: nothing changes then).</param>
    public ListPickButton(string name, string title, IReadOnlyList<PickItem> items, string key, Action<PickItem> onPicked)
    {
        _title = title;
        _items = items;
        _key = key;
        _onPicked = onPicked;
        Button = UiKit.TextButton("", new Vector2(Width, Height), primary: false, Open, out _label, fontSize: FontSize);
        Button.Name = name;
        Button.SetMeta(Meta, true);
        Button.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        _label.OffsetRight = -52; // the arrow's room
        _label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        AddArrow();
        Show();
    }

    /// <summary>The game's dropdown arrow (its settings dropdown turns the small left arrow to point down).</summary>
    private void AddArrow()
    {
        Texture2D? texture = null;
        try
        {
            if (ResourceLoader.Exists(ArrowTexture)) texture = ResourceLoader.Load<Texture2D>(ArrowTexture);
        }
        catch (Exception e)
        {
            LoungeLog.Warn("list pick arrow texture: " + e.Message);
        }
        if (texture == null) return; // a game update moved it: the button still opens the list
        var arrow = new TextureRect
        {
            Name = "Arrow",
            Texture = texture,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            PivotOffset = new Vector2(13, 13),
            Rotation = -Mathf.Pi / 2,
        };
        UiKit.Place(arrow, 1, 0.5f, 1, 0.5f, -44, -13, -18, 13);
        Button.AddChild(arrow);
    }

    private void Show()
    {
        PickItem? chosen = _items.FirstOrDefault(i => i.Key == _key);
        UiKit.SetText(_label, chosen != null ? PickList.Text(chosen) : _key);
    }

    private void Open() => ListPickerWindow.Open(_title, _items, _key, Button, item =>
    {
        bool changed = item.Key != _key;
        _key = item.Key;
        Show();
        if (changed) _onPicked(item);
    });
}

/// <summary>
/// The list window of <see cref="ListPickButton"/> (#125), built like the character list (#104,
/// <see cref="CharacterPickerWindow"/>): the title, a search box on long lists (the countries — <see cref="PickList.NeedsSearch"/>),
/// one row per value ("flag  Name (CODE)", the special values first), and [Cancel]. The chosen row is gold and scrolled
/// into the middle when the window opens. A row picks and closes in one press (click, A, Enter). Up / down walk the rows
/// (the scroll follows) and never leave the window; Esc / B or a click outside is [Cancel] (patch #11 asks
/// <see cref="TakeInput"/> first). Enter in the search box picks the first row found. One window at a time, above the
/// Lounge's windows and the chat; it closes with the button it was opened from, and focus goes back to the button.
/// </summary>
internal static class ListPickerWindow
{
    public const string RootName = "SpireLoungeListPicker";

    /// <summary>On each row: its code ("JA", "KR", "" for a special value), for the autotest kit's <c>choose</c>.</summary>
    public const string CodeMeta = "spire_lounge_pick_code";
    private const float Width = 760;
    private const float MaxHeight = 880;
    private const float RowHeight = 52;
    private const int FontSize = 24;
    private const int FlagHeight = 26;
    private const long SwallowBackMs = 200;

    private static Control? _root;
    private static Control? _returnFocus;
    private static Callable? _fromExit;
    private static LineEdit? _search;
    private static long _swallowBackUntil;

    public static bool IsOpen => _root != null && GodotObject.IsInstanceValid(_root);

    private static long NowMs => (long)Time.GetTicksMsec();

    private static bool PadMode => NControllerManager.Instance?.IsUsingDirectionalNavigation == true;

    /// <param name="items">The rows, in order.</param>
    /// <param name="chosen">The key of the value chosen now (gold, scrolled to).</param>
    /// <param name="from">The button: focus comes back here, and the window closes when it leaves the screen.</param>
    /// <param name="onPick">A row was picked; the window is already closed.</param>
    public static void Open(string title, IReadOnlyList<PickItem> items, string? chosen, Control from, Action<PickItem> onPick)
    {
        if (NGame.Instance is not { } game) return;
        Close(restoreFocus: false);
        _returnFocus = from;

        var root = new Control { Name = RootName, MouseFilter = Control.MouseFilterEnum.Stop, ProcessMode = Node.ProcessModeEnum.Always };
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var dim = new ColorRect { Color = new Color(0, 0, 0, 0.55f), MouseFilter = Control.MouseFilterEnum.Stop };
        dim.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        dim.Connect(Control.SignalName.GuiInput, Callable.From<InputEvent>(e =>
        {
            if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right }) return;
            dim.AcceptEvent();
            Later(() => Close(restoreFocus: true)); // a click outside = [Cancel]
        }));
        root.AddChild(dim);

        bool search = PickList.NeedsSearch(items.Count);
        float height = Math.Min(MaxHeight, 24 + 52 + 12 + (search ? 56 + 12 : 0) + items.Count * (RowHeight + 2) + 12 + 70 + 28);
        NinePatchRect panel = UiKit.Panel(new Color(0.06f, 0.15f, 0.18f, 0.97f));
        panel.Name = "Panel";
        panel.MouseFilter = Control.MouseFilterEnum.Stop;
        UiKit.Place(panel, 0.5f, 0.5f, 0.5f, 0.5f, -Width / 2, -height / 2, Width / 2, height / 2);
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

        NMegaLineEdit? field = null;
        if (search)
        {
            // The Lounge list's search box (#107): the same fold, the Steam keyboard on a Deck's A.
            field = new NMegaLineEdit
            {
                Name = "ListPickerSearch",
                PlaceholderText = LoungeText.Get("PICK.search"),
                MaxLength = RoomSearch.MaxChars,
                ClearButtonEnabled = true,
                FocusMode = Control.FocusModeEnum.All,
                CaretBlink = true,
                CustomMinimumSize = new Vector2(0, 56),
            };
            field.AddThemeFontSizeOverride("font_size", 26);
            column.AddChild(field);
        }

        var scroll = new ScrollContainer
        {
            Name = "Scroll",
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true,
            MouseFilter = Control.MouseFilterEnum.Pass,
        };
        column.AddChild(scroll);
        var list = new VBoxContainer { Name = "Rows", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        list.AddThemeConstantOverride("separation", 2);
        scroll.AddChild(list);

        Label none = UiKit.Label(LoungeText.Get("PICK.none"), UiKit.BoldFont, FontSize, UiKit.Muted, minSize: 14, outline: 6, outlineColor: new Color(0, 0, 0, 0.45f));
        none.Name = "NoMatch";
        none.HorizontalAlignment = HorizontalAlignment.Center;
        none.CustomMinimumSize = new Vector2(0, RowHeight);
        none.Visible = false;
        list.AddChild(none);

        void Pick(PickItem item) => Later(() =>
        {
            Close(restoreFocus: true);
            onPick(item);
        });

        bool flags = items.Any(i => i.Flag != null);
        var rows = new List<NButton>(items.Count);
        NButton? chosenRow = null;
        foreach (PickItem item in items)
        {
            bool isChosen = item.Key == chosen;
            NButton row = Row(item, isChosen, flags, () => Pick(item));
            list.AddChild(row);
            rows.Add(row);
            if (isChosen) chosenRow = row;
        }

        var buttons = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
        NButton cancel = UiKit.TextButton(LoungeText.Get("SETUP.cancel"), new Vector2(260, 70), primary: false, () => Later(() => Close(restoreFocus: true)));
        cancel.Name = "ListPickerCancel";
        buttons.AddChild(cancel);
        column.AddChild(buttons);

        IReadOnlyList<int> shown = Enumerable.Range(0, items.Count).ToList();
        void Link()
        {
            var lines = new List<List<Control>>();
            if (field != null) lines.Add(new List<Control> { field });
            lines.AddRange(shown.Select(i => new List<Control> { rows[i] }));
            FocusLines.Link(lines, new List<Control> { cancel });
        }

        if (field != null)
        {
            field.Connect(LineEdit.SignalName.TextChanged, Callable.From<string>(text =>
            {
                shown = PickList.Find(items, text);
                var on = new HashSet<int>(shown);
                for (int i = 0; i < rows.Count; i++) rows[i].Visible = on.Contains(i);
                int at = 1; // after "No match"
                foreach (int i in shown) list.MoveChild(rows[i], at++);
                none.Visible = shown.Count == 0;
                scroll.ScrollVertical = 0;
                Link();
            }));
            field.Connect(LineEdit.SignalName.TextSubmitted, Callable.From<string>(_ =>
            {
                if (shown.Count > 0) Pick(items[shown[0]]);
            }));
        }

        game.AddChild(root);
        // Above the chat and every Lounge window; below the game's hover tips, dialogs and transitions.
        Node? under = game.GetNodeOrNull(ChatWindow.RootName) ?? game.ReactionContainer;
        if (under != null && GodotObject.IsInstanceValid(under) && under.GetParent() == game) game.MoveChild(root, under.GetIndex() + 1);
        _root = root;
        _search = field;

        // The window goes with the place it was opened from (the settings closed, say).
        _fromExit = Callable.From(() => Close(restoreFocus: false));
        from.Connect(Node.SignalName.TreeExiting, _fromExit.Value);

        Link();
        // Once laid out (the next frame): the chosen row in the middle, then the focus — on it with a pad, in the search
        // box with a keyboard (type at once), else on the chosen row.
        Control target = chosenRow ?? (rows.Count > 0 ? rows[0] : cancel);
        root.GetTree().Connect(SceneTree.SignalName.ProcessFrame, Callable.From(() => Later(() =>
        {
            if (!GodotObject.IsInstanceValid(scroll) || !GodotObject.IsInstanceValid(target)) return;
            if (chosenRow != null) scroll.ScrollVertical = (int)Math.Max(0, chosenRow.Position.Y - (scroll.Size.Y - chosenRow.Size.Y) / 2);
            Control focus = field != null && !PadMode ? field : target;
            if (focus.IsVisibleInTree()) focus.GrabFocus();
        })), (uint)GodotObject.ConnectFlags.OneShot);
        LoungeLog.Info($"list picker: {title} ({items.Count} rows, chosen {chosen ?? "none"})");
    }

    /// <summary>
    /// One row: "flag  Name (CODE)" over a plain strip that lights up (the list rows' hover colour, a gold edge) when
    /// focused or hovered, as a controller user needs to see where they are. The chosen value is gold with a gold bar.
    /// </summary>
    private static NButton Row(PickItem item, bool chosen, bool flags, Action onPressed)
    {
        var row = new NButton
        {
            Name = "Pick_" + item.Key,
            CustomMinimumSize = new Vector2(0, RowHeight),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            FocusMode = Control.FocusModeEnum.All,
            MouseFilter = Control.MouseFilterEnum.Pass, // the wheel still reaches the scroll
        };
        row.SetMeta(CodeMeta, item.Code ?? "");
        var normal = new StyleBoxFlat { BgColor = chosen ? UiKit.RowTint : new Color(0, 0, 0, 0) };
        normal.SetCornerRadiusAll(6);
        var lit = new StyleBoxFlat { BgColor = UiKit.RowHoverTint, BorderColor = UiKit.Gold };
        lit.SetCornerRadiusAll(6);
        lit.SetBorderWidthAll(2);
        var strip = new Panel { Name = "Strip", MouseFilter = Control.MouseFilterEnum.Ignore };
        strip.AddThemeStyleboxOverride("panel", normal);
        strip.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        row.AddChild(strip);
        if (chosen)
        {
            var bar = new ColorRect { Name = "Chosen", Color = UiKit.Gold, MouseFilter = Control.MouseFilterEnum.Ignore };
            UiKit.Place(bar, 0, 0, 0, 1, 0, 8, 5, -8);
            row.AddChild(bar);
        }

        var line = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        line.AddThemeConstantOverride("separation", 14);
        UiKit.Place(line, 0, 0, 1, 1, 18, 0, -12, 0);
        row.AddChild(line);
        if (flags)
        {
            // Every row keeps the flag's place, so the names line up (special values and missing flags too).
            Control flag = Flags.Icon(item.Flag, FlagHeight) ?? new Control();
            flag.Name = "Flag";
            flag.MouseFilter = Control.MouseFilterEnum.Ignore;
            flag.CustomMinimumSize = new Vector2((float)Math.Round(FlagHeight * 4 / 3.0), FlagHeight);
            flag.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            line.AddChild(flag);
        }
        Label text = UiKit.Label(PickList.Text(item), UiKit.BoldFont, FontSize, chosen ? UiKit.Gold : UiKit.Cream, minSize: 14, outline: 8,
            outlineColor: chosen ? UiKit.GoldOutline : UiKit.TealOutline);
        text.Name = "Text";
        text.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        text.SizeFlagsVertical = Control.SizeFlags.Fill;
        text.VerticalAlignment = VerticalAlignment.Center;
        text.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        line.AddChild(text);

        void Light(bool on) => strip.AddThemeStyleboxOverride("panel", on ? lit : normal);
        row.Connect(NClickableControl.SignalName.Focused, Callable.From<NClickableControl>(_ => Light(true)));
        row.Connect(NClickableControl.SignalName.Unfocused, Callable.From<NClickableControl>(_ => Light(false)));
        row.Connect(Control.SignalName.MouseEntered, Callable.From(() => Light(true)));
        row.Connect(Control.SignalName.MouseExited, Callable.From(() => Light(row.HasFocus())));
        row.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => onPressed()));
        return row;
    }

    public static void Close() => Close(restoreFocus: true);

    private static void Close(bool restoreFocus)
    {
        Control? root = _root;
        _root = null;
        _search = null;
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
    /// Esc / B while the window is open: with words in the search box being typed, clears them (as the Lounge list's
    /// search does); else [Cancel]. Nothing else gets it (patch #11 asks first). True = taken. A press reaches the game
    /// twice (the key, then the game's back action): the second one is swallowed too.
    /// </summary>
    public static bool TakeInput(InputEvent e)
    {
        bool back = e.IsActionPressed(MegaInput.cancel) || e.IsActionPressed(MegaInput.pauseAndBack);
        if (!back) return false;
        if (NowMs < _swallowBackUntil) return true;
        if (!IsOpen) return false;
        _swallowBackUntil = NowMs + SwallowBackMs;
        if (_search is { } field && GodotObject.IsInstanceValid(field) && field.HasFocus() && field.Text.Length > 0)
        {
            field.Clear();
            field.EmitSignal(LineEdit.SignalName.TextChanged, "");
            return true;
        }
        Close(restoreFocus: true);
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
            LoungeLog.Error("list picker: " + e);
        }
    }).CallDeferred();
}
