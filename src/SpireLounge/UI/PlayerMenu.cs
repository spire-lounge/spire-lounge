using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using SpireLounge.Core;
using SpireLounge.Host;
using SpireLounge.Localization;
using SpireLounge.Steam;
using Steamworks;

namespace SpireLounge.UI;

/// <summary>
/// Who a name menu is about, and what the place it opened from can do (#72).
/// </summary>
/// <param name="Source">Where a block made from this menu is recorded ("Blocked People" shows it).</param>
/// <param name="Seen">Their language and country if this place knows them (#77: remembered with a block).</param>
/// <param name="CanKick">This player hosts the new run's lobby they are in (#65): [Send Away] · [Send Away and Block].</param>
/// <param name="Kick">Sends them away; the argument is "also block". The place shows its own "sent away" line.</param>
/// <param name="ViewRoom">The room they host in the Lounge list now ("Recent Players").</param>
/// <param name="CallName">From a chat line (#215): their name when they can be called in its tab, else null.</param>
/// <param name="Call">Puts "@name" into the chat's text field.</param>
internal sealed record PlayerMenuTarget(
    ulong SteamId,
    string Name,
    BlockSource Source,
    PersonTag? Seen = null,
    Func<bool>? CanKick = null,
    Action<bool>? Kick = null,
    Action? ViewRoom = null,
    Func<string?>? CallName = null,
    Action? Call = null);

/// <summary>
/// The name menu (#72; no block button on every row):
/// right-click (or click) a player's name — or focus it with a controller and confirm — and a small menu opens
/// there: (a chat line) "@name" · Steam profile · add friend · (host, waiting room) send away · send away and block · block / unblock · copy
/// name (<see cref="PlayerMenus"/>). Block asks how long in the same menu ([This Session] / [Always]) with one line on
/// what it does. One menu at a time, on top of the Lounge's screens and the chat (under the game's dialogs); a click
/// outside, Esc or B closes it (<see cref="TakeInput"/>, patch #11), and focus goes back where it was.
/// The same menu serves every place a name shows: the chat, the waiting room's player list, the hosting settings'
/// player lines, the room detail's players, "Recent Players" and "Blocked People".
/// </summary>
internal static class PlayerMenu
{
    public const string RootName = "SpireLoungePlayerMenu";
    private const float Width = 330;
    private const float ItemHeight = 50;
    private const long SwallowBackMs = 200;

    private static Control? _root;
    private static Control? _returnFocus;
    private static PlayerMenuTarget? _target;
    private static long _swallowBackUntil;

    public static bool IsOpen => _root != null && GodotObject.IsInstanceValid(_root);

    /// <summary>Who the open menu is about (the autotest kit reads it); 0 when closed.</summary>
    public static ulong OpenFor => IsOpen ? _target?.SteamId ?? 0 : 0;

    private static long NowMs => (long)Time.GetTicksMsec();

    // ───────────────────────────── hooking names up ─────────────────────────────

    /// <summary>
    /// Makes <paramref name="name"/> (a label, or any control drawn over a name) open the menu on a left or right click.
    /// <paramref name="target"/> is asked when clicked (null = nothing to show).
    /// </summary>
    public static void AttachMouse(Control name, Func<PlayerMenuTarget?> target)
    {
        name.MouseFilter = Control.MouseFilterEnum.Pass; // the wheel still scrolls the list it is in
        name.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
        name.TooltipText = LoungeText.Get("MENU.tip");
        name.Connect(Control.SignalName.GuiInput, Callable.From<InputEvent>(e =>
        {
            if (e is not InputEventMouseButton { Pressed: true } mb || mb.ButtonIndex is not (MouseButton.Left or MouseButton.Right)) return;
            name.AcceptEvent();
            Vector2 at = name.GetGlobalMousePosition();
            Later(() =>
            {
                if (target() is { } t) Open(t, at, null);
            });
        }));
    }

    /// <summary>
    /// A name that a controller can reach: a flat button with the name in it. Confirm or a click opens the menu under it;
    /// a right-click opens it at the mouse.
    /// </summary>
    public static NButton NameButton(string text, Color color, int fontSize, Func<PlayerMenuTarget?> target, string? nodeName = null)
    {
        Label label = UiKit.Label(text, UiKit.RegularFont, fontSize, color, minSize: Math.Min(14, fontSize), outline: 8, outlineColor: new Color(0, 0, 0, 0.6f));
        label.Name = "Name";
        label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        // A plain control doesn't size to its children: fit the name (callers may set a fixed width instead).
        float textWidth = UiKit.RegularFont?.GetStringSize(text, HorizontalAlignment.Left, -1, fontSize).X ?? text.Length * fontSize * 0.6f;
        return Focusable(label, new Vector2(MathF.Ceiling(textWidth) + 16, fontSize + 14), target, nodeName, inset: 6);
    }

    /// <summary>
    /// Puts <paramref name="content"/> (a <see cref="NameTag"/>'s row, #77) in a flat button of <paramref name="size"/>
    /// that a controller can reach: confirm or a click opens the name menu under it, a right-click at the mouse.
    /// </summary>
    /// <param name="grow">
    /// The button grows to the content's minimum size once it is in the tree (#115: a NameTag measured before that has
    /// no fonts yet, so the room detail's "Players:" tags came out too narrow and the next one was drawn over the
    /// unlock and the "·").
    /// </param>
    public static NButton Focusable(Control content, Vector2 size, Func<PlayerMenuTarget?> target, string? nodeName = null, float inset = 4,
        bool grow = false)
    {
        var button = new NButton
        {
            FocusMode = Control.FocusModeEnum.All,
            MouseFilter = Control.MouseFilterEnum.Stop,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            TooltipText = LoungeText.Get("MENU.tip"),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            CustomMinimumSize = size,
        };
        if (nodeName != null) button.Name = nodeName;
        var bg = new Panel { MouseFilter = Control.MouseFilterEnum.Ignore, SelfModulate = new Color(1, 1, 1, 0) };
        var style = new StyleBoxFlat { BgColor = UiKit.RowHoverTint };
        style.SetCornerRadiusAll(6);
        bg.AddThemeStyleboxOverride("panel", style);
        bg.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        button.AddChild(bg);
        content.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        content.OffsetLeft = inset;
        content.OffsetRight = -inset;
        button.AddChild(content);
        if (grow)
        {
            void Fit()
            {
                if (!GodotObject.IsInstanceValid(button) || !GodotObject.IsInstanceValid(content)) return;
                Vector2 need = content.GetCombinedMinimumSize() + new Vector2(inset * 2 + 2, 8);
                var fit = new Vector2(Math.Max(size.X, MathF.Ceiling(need.X)), Math.Max(size.Y, MathF.Ceiling(need.Y)));
                if (fit != button.CustomMinimumSize) button.CustomMinimumSize = fit;
            }
            // The content's fonts arrive when it enters the tree; its minimum size changes then (and with a new flag).
            content.Connect(Control.SignalName.MinimumSizeChanged, Callable.From(Fit));
            button.Connect(Node.SignalName.Ready, Callable.From(Fit));
        }
        UiKit.IgnoreMouseRecursive(button);
        button.Connect(NClickableControl.SignalName.Focused, Callable.From<NClickableControl>(_ => bg.SelfModulate = Colors.White));
        button.Connect(NClickableControl.SignalName.Unfocused, Callable.From<NClickableControl>(_ => bg.SelfModulate = new Color(1, 1, 1, 0)));
        button.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => Later(() =>
        {
            if (target() is { } t) Open(t, button.GlobalPosition + new Vector2(0, button.Size.Y), button);
        })));
        button.Connect(Control.SignalName.GuiInput, Callable.From<InputEvent>(e =>
        {
            if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right }) return;
            button.AcceptEvent();
            Vector2 at = button.GetGlobalMousePosition();
            Later(() =>
            {
                if (target() is { } t) Open(t, at, button);
            });
        }));
        return button;
    }

    /// <summary>
    /// The menu for someone who may be in the lobby this player hosts: [Send Away] / [Send Away and Block] when the host
    /// can send them away now (#65, <see cref="HostKick"/>), with the game's own close. <paramref name="onKicked"/>
    /// lets the place show its own "sent away" line.
    /// </summary>
    public static PlayerMenuTarget ForRoomMember(ulong id, string name, BlockSource source, PersonTag? seen, Action<ulong, bool>? onKicked = null) =>
        new(id, name, source, seen,
            CanKick: () => HostSession.Current is { } s && HostKick.CanKick(s, id),
            Kick: block =>
            {
                if (HostSession.Current is not { } s) return;
                if (onKicked != null) onKicked(id, block);
                else HostKick.Kick(s, id, block);
            });

    /// <summary>The name inside a <see cref="NameButton"/>, to change it when Steam learns the name.</summary>
    public static Label? NameLabel(NButton button) => button.GetNodeOrNull<Label>("Name");

    private static void Later(Action action) => Callable.From(() =>
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            LoungeLog.Error("name menu: " + e);
        }
    }).CallDeferred();

    // ───────────────────────────── opening and closing ─────────────────────────────

    /// <summary>Opens the menu for <paramref name="target"/> with its top-left near <paramref name="at"/> (global position).</summary>
    public static void Open(PlayerMenuTarget target, Vector2 at, Control? returnFocus)
    {
        if (target.SteamId == 0 || NGame.Instance is not { } game) return;
        Close(restoreFocus: false);
        _target = target;
        _returnFocus = returnFocus ?? game.GetViewport()?.GuiGetFocusOwner();

        var root = new Control { Name = RootName, MouseFilter = Control.MouseFilterEnum.Stop, ProcessMode = Node.ProcessModeEnum.Always };
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        // A click anywhere outside the menu closes it (and goes nowhere else).
        root.Connect(Control.SignalName.GuiInput, Callable.From<InputEvent>(e =>
        {
            if (e is InputEventMouseButton { Pressed: true })
            {
                root.AcceptEvent();
                Later(() => Close(restoreFocus: true));
            }
        }));
        game.AddChild(root);
        // Above the chat and every Lounge screen; below the game's hover tips, dialogs and transitions.
        Node? under = game.GetNodeOrNull(ChatWindow.RootName) ?? game.ReactionContainer;
        if (under != null && GodotObject.IsInstanceValid(under) && under.GetParent() == game) game.MoveChild(root, under.GetIndex() + 1);
        _root = root;
        _anchor = at;
        ShowItems();
        Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(root) && root.IsInsideTree()) CloseTooltip(root);
        }).CallDeferred();
        LoungeLog.Info($"name menu: {target.SteamId} (from {target.Source})");
    }

    private static Vector2 _anchor;

    /// <summary>
    /// #82 (test-034 MA3: the menu stayed open after the first Esc and closed on the second): the name's tooltip
    /// ("Click for options ...") stayed up over the menu — Godot keeps it until the mouse moves — and is the likely
    /// taker of that first Esc. A mouse move where the mouse already is lets Godot see the menu under it and drop the tooltip.
    /// </summary>
    private static void CloseTooltip(Control root)
    {
        try
        {
            if (root.GetViewport() is not { } viewport) return;
            Vector2 mouse = viewport.GetMousePosition();
            viewport.PushInput(new InputEventMouseMotion { Position = mouse, GlobalPosition = mouse }, true);
        }
        catch (Exception e)
        {
            LoungeLog.Warn("name menu: tooltip: " + e.Message);
        }
    }

    public static void Close() => Close(restoreFocus: true);

    private static void Close(bool restoreFocus)
    {
        Control? root = _root;
        _root = null;
        _target = null;
        if (root != null && GodotObject.IsInstanceValid(root))
        {
            root.GetParent()?.RemoveChild(root);
            root.QueueFree();
        }
        Control? back = _returnFocus;
        _returnFocus = null;
        if (restoreFocus && back != null && GodotObject.IsInstanceValid(back) && back.IsVisibleInTree() && back.FocusMode != Control.FocusModeEnum.None)
        {
            back.GrabFocus();
        }
    }

    /// <summary>
    /// Esc / B while the menu is open closes it, and only it (patch #11 asks first). True = taken. A press reaches the
    /// game twice (the key, then the game's back action): the second one is swallowed too.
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

    // ───────────────────────────── the items ─────────────────────────────

    private static PlayerMenuFacts Facts(PlayerMenuTarget t) => new(
        t.SteamId,
        SteamUser.GetSteamID().m_SteamID,
        IsFriend: LoungeDirectory.IsFriend(t.SteamId),
        LoungeBlocked: BlockListStore.Current.IsBlocked(t.SteamId),
        SteamBlocked: LoungeDirectory.IsBlocked(t.SteamId),
        CanKick: t.Kick != null && (t.CanKick?.Invoke() ?? false),
        HasRoom: t.ViewRoom != null,
        CanCall: t.Call != null && t.CallName?.Invoke() != null);

    /// <summary>What the open menu offers (the autotest kit reads it); empty when closed.</summary>
    public static IReadOnlyList<PlayerMenuItem> OpenItems => IsOpen && _target is { } t ? ItemsFor(t) : Array.Empty<PlayerMenuItem>();

    /// <summary>What the menu offers now (also for the autotest kit).</summary>
    public static IReadOnlyList<PlayerMenuItem> ItemsFor(PlayerMenuTarget t) => PlayerMenus.Items(Facts(t));

    private static string ItemKey(PlayerMenuItem item) => item switch
    {
        PlayerMenuItem.ViewRoom => "MENU.viewRoom",
        PlayerMenuItem.Profile => "MENU.profile",
        PlayerMenuItem.AddFriend => "MENU.addFriend",
        PlayerMenuItem.Kick => "MENU.kick",
        PlayerMenuItem.KickAndBlock => "MENU.kickBlock",
        PlayerMenuItem.Block => "MENU.block",
        PlayerMenuItem.Unblock => "MENU.unblock",
        PlayerMenuItem.SteamBlocked => "MENU.steamBlocked",
        _ => "MENU.copy",
    };

    private static void ShowItems()
    {
        if (_target is not { } t) return;
        var buttons = new List<(string Name, string Text, bool Enabled, Action? Do)>();
        foreach (PlayerMenuItem item in ItemsFor(t))
        {
            string text = item == PlayerMenuItem.Call ? "@" + t.CallName?.Invoke() : LoungeText.Get(ItemKey(item)); // #215: what it puts in is its own label
            buttons.Add(("Menu" + item, text, item != PlayerMenuItem.SteamBlocked, item == PlayerMenuItem.SteamBlocked ? null : () => Do(item)));
        }
        Build(Title(t), null, buttons);
    }

    private static void ShowBlockQuestion()
    {
        if (_target is not { } t) return;
        Build(LoungeText.Format("HIDE.ask", ("name", Title(t))), LoungeText.Get("BLOCK.what"), new List<(string, string, bool, Action?)>
        {
            ("MenuBlockSession", LoungeText.Get("HIDE.session"), true, () => BlockNow(BlockScope.Session)),
            ("MenuBlockAlways", LoungeText.Get("HIDE.always"), true, () => BlockNow(BlockScope.Always)),
            ("MenuBlockCancel", LoungeText.Get("KICK.cancel"), true, ShowItems),
        });
    }

    private static string Title(PlayerMenuTarget t)
    {
        string name = t.Name.Length > 0 ? t.Name : LoungeDirectory.PlayerName(t.SteamId);
        return name.Length > 0 ? name : LoungeText.Format("HIDDEN.unknown", ("id", t.SteamId));
    }

    private static void Do(PlayerMenuItem item)
    {
        if (_target is not { } t) return;
        var id = new CSteamID(t.SteamId);
        switch (item)
        {
            case PlayerMenuItem.Call:
                Close(restoreFocus: false); // the text field takes it
                t.Call?.Invoke();
                return;
            case PlayerMenuItem.ViewRoom:
                Close(restoreFocus: false);
                t.ViewRoom?.Invoke();
                return;
            case PlayerMenuItem.Profile:
                LoungeLog.Info($"name menu: Steam profile of {t.SteamId}");
                SteamFriends.ActivateGameOverlayToUser("steamid", id);
                break;
            case PlayerMenuItem.AddFriend:
                LoungeLog.Info($"name menu: add {t.SteamId} as a friend (Steam overlay)");
                SteamFriends.ActivateGameOverlayToUser("friendadd", id);
                break;
            case PlayerMenuItem.Kick:
            case PlayerMenuItem.KickAndBlock:
                Close(restoreFocus: false);
                t.Kick?.Invoke(item == PlayerMenuItem.KickAndBlock);
                return;
            case PlayerMenuItem.Block:
                ShowBlockQuestion();
                return;
            case PlayerMenuItem.Unblock:
                BlockListStore.Unblock(t.SteamId);
                LoungeLog.Info($"name menu: unblocked {t.SteamId}");
                break;
            case PlayerMenuItem.CopyName:
                DisplayServer.ClipboardSet(Title(t));
                break;
        }
        Close(restoreFocus: true);
    }

    private static void BlockNow(BlockScope scope)
    {
        if (_target is not { } t) return;
        BlockListStore.Block(t.SteamId, scope, t.Source, t.Seen);
        LoungeLog.Info($"name menu: blocked {t.SteamId} ({scope}, from {t.Source})");
        Close(restoreFocus: true);
    }

    /// <summary>For the autotest kit: presses an item of the open menu, as a click does. False when it isn't offered.</summary>
    public static bool Press(PlayerMenuItem item)
    {
        if (!IsOpen || _target is not { } t || !ItemsFor(t).Contains(item) || item == PlayerMenuItem.SteamBlocked) return false;
        Do(item);
        return true;
    }

    /// <summary>For the autotest kit: answers the block question as [This Session] / [Always] do.</summary>
    public static bool AnswerBlock(BlockScope scope)
    {
        if (!IsOpen || _target == null) return false;
        BlockNow(scope);
        return true;
    }

    // ───────────────────────────── drawing ─────────────────────────────

    private static void Build(string title, string? note, List<(string Name, string Text, bool Enabled, Action? Do)> items)
    {
        if (_root is not { } root) return;
        foreach (Node child in root.GetChildren())
        {
            root.RemoveChild(child);
            child.QueueFree();
        }

        NinePatchRect panel = UiKit.Panel(new Color(0.06f, 0.15f, 0.18f, 0.97f));
        panel.Name = "Panel";
        panel.MouseFilter = Control.MouseFilterEnum.Stop; // clicks on the panel don't close it
        root.AddChild(panel);

        var margin = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        foreach (string side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) margin.AddThemeConstantOverride(side, 14);
        panel.AddChild(margin);

        var column = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 6);
        margin.AddChild(column);

        Label head = UiKit.Label(title, UiKit.BoldFont, 22, UiKit.Gold, minSize: 14, outline: 8, outlineColor: UiKit.GoldOutline);
        head.Name = "Title";
        head.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        head.CustomMinimumSize = new Vector2(Width - 28, 32);
        column.AddChild(head);
        float height = 28 + 32 + 6;
        if (note != null)
        {
            Label what = UiKit.Label(note, UiKit.RegularFont, 18, UiKit.Cream, minSize: 12, outline: 6, outlineColor: new Color(0, 0, 0, 0.5f));
            what.Name = "Note";
            what.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            what.CustomMinimumSize = new Vector2(Width - 28, 0);
            column.AddChild(what);
            height += 84 + 6;
        }

        var stops = new List<Control>();
        foreach ((string name, string text, bool enabled, Action? act) in items)
        {
            NButton b = UiKit.TextButton(text, new Vector2(Width - 28, ItemHeight - 4), primary: false, () => Later(() => act?.Invoke()), out Label label, fontSize: 20);
            b.Name = name;
            if (name == "Menu" + PlayerMenuItem.Call) label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis; // a person's name, up to 32 letters
            if (!enabled)
            {
                b.FocusMode = Control.FocusModeEnum.None;
                b.MouseFilter = Control.MouseFilterEnum.Ignore;
                b.Modulate = new Color(1, 1, 1, 0.55f);
            }
            else
            {
                stops.Add(b);
            }
            column.AddChild(b);
            height += ItemHeight + 6;
        }

        // Near the name, kept on screen (game units: the root covers the whole screen).
        Vector2 screen = root.Size.X > 0 && root.Size.Y > 0 ? root.Size : new Vector2(1920, 1080);
        Vector2 at = _anchor - root.GlobalPosition;
        float x = Math.Clamp(at.X, 8, Math.Max(8, screen.X - Width - 8));
        float y = Math.Clamp(at.Y, 8, Math.Max(8, screen.Y - height - 8));
        panel.Position = new Vector2(x, y);
        panel.Size = new Vector2(Width, height);

        FocusLines.Link(stops.Select(s => new List<Control> { s }).ToList(), new List<Control>());
        if (stops.Count > 0)
        {
            Control first = stops[0];
            Callable.From(() =>
            {
                if (GodotObject.IsInstanceValid(first) && first.IsVisibleInTree()) first.GrabFocus();
            }).CallDeferred();
        }
    }
}
