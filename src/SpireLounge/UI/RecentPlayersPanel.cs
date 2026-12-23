using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using SpireLounge.Core;
using SpireLounge.Host;
using SpireLounge.Localization;
using SpireLounge.Steam;
using Steamworks;

namespace SpireLounge.UI;

/// <summary>
/// "Recent Players" (#27): the people this player played runs with, newest first, each with when and how many runs.
/// A row opens the name menu (#72): [View Room] first when they host a room in the list now (opens its detail), then
/// Steam profile, add friend, block. People blocked in the Lounge (#64) or on Steam are left out. Opened from the button under the Lounge
/// list; takes the list panel's place like the blocked people panel, with its own back button.
/// </summary>
internal sealed class RecentPlayersPanel
{
    private const int RowHeight = 64;
    private const double NameRetrySeconds = 1.5;

    public Control Root { get; }

    private readonly Func<ulong, RoomEntry?> _roomOf;
    private readonly Action<RoomEntry> _onOpenRoom;
    private readonly Action _onClose;
    private readonly VBoxContainer _rows;
    private readonly NButton _closeButton;
    private readonly NBackButton? _back;
    private readonly Dictionary<ulong, Label> _names = new();

    /// <param name="roomOf">The room a Steam id hosts in the list now, or null.</param>
    /// <param name="onOpenRoom">[View Room]: the Lounge closes this panel and opens the room's detail.</param>
    public RecentPlayersPanel(Func<ulong, RoomEntry?> roomOf, Action<RoomEntry> onOpenRoom, Action onClose)
    {
        _roomOf = roomOf;
        _onOpenRoom = onOpenRoom;
        _onClose = onClose;

        Root = new Control { Name = "SpireLoungeRecentPlayers", MouseFilter = Control.MouseFilterEnum.Stop };
        Root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        NinePatchRect panel = UiKit.Panel(UiKit.PanelTint);
        UiKit.Place(panel, 0.5f, 0.5f, 0.5f, 0.5f, -620, -330, 620, 310);
        Root.AddChild(panel);

        var margin = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 36);
        margin.AddThemeConstantOverride("margin_right", 36);
        margin.AddThemeConstantOverride("margin_top", 24);
        margin.AddThemeConstantOverride("margin_bottom", 24);
        panel.AddChild(margin);

        var column = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 12);
        margin.AddChild(column);

        Label title = UiKit.Label(LoungeText.Get("RECENT.title"), UiKit.BoldFont, 34, UiKit.Gold, minSize: 20, outline: 8, outlineColor: UiKit.GoldOutline);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(title);

        // #90: no paragraph under the title; who is listed (and the clock mark) is the title's tooltip (a phrase).
        title.TooltipText = LoungeText.Get("RECENT.hint");
        title.MouseFilter = Control.MouseFilterEnum.Pass;

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true,
            MouseFilter = Control.MouseFilterEnum.Pass,
        };
        column.AddChild(scroll);

        _rows = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        _rows.AddThemeConstantOverride("separation", 8);
        scroll.AddChild(_rows);

        Label empty = UiKit.Label(LoungeText.Get("RECENT.empty"), UiKit.RegularFont, 28, UiKit.Muted, minSize: 16, outline: 8, outlineColor: new Color(0, 0, 0, 0.5f));
        empty.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(empty);

        _closeButton = UiKit.TextButton(LoungeText.Get("DETAIL.close"), new Vector2(315, 78), primary: false, () => Later(_onClose));
        UiKit.Place(_closeButton, 0.5f, 1, 0.5f, 1, -157, -167, 158, -89);
        Root.AddChild(_closeButton);

        _back = UiKit.Instantiate<NBackButton>(UiKit.BackButtonScene);
        if (_back != null)
        {
            _back.Name = "BackButton";
            _back.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => Later(_onClose)));
            Root.AddChild(_back);
        }

        long now = SteamUtils.GetServerRealTime();
        IReadOnlyList<RecentPlayer> people = RecentPlayerStore.Visible();
        bool unknownName = false;
        foreach (RecentPlayer p in people) _rows.AddChild(Row(p, now, ref unknownName));
        empty.Visible = people.Count == 0;

        // Steam may not know a name yet (someone who is not a friend, after a restart): it was asked, try once more.
        if (unknownName)
        {
            var retry = new Timer { WaitTime = NameRetrySeconds, OneShot = true, Autostart = true };
            retry.Connect(Timer.SignalName.Timeout, Callable.From(UpdateNames));
            Root.AddChild(retry);
        }
    }

    /// <summary>Acts after the signal returns: the Lounge frees this panel on [View Room] and [Close].</summary>
    private static void Later(Action action) => Callable.From(() =>
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            LoungeLog.Error("recent players: " + e);
        }
    }).CallDeferred();

    public Control DefaultFocus => _rows.GetChildCount() > 0 && _rows.GetChild(0) is Control first ? first : _closeButton;

    /// <summary>Call once <see cref="Root"/> is in the tree: slides the back button in and takes over Esc / B.</summary>
    public void Activate() => _back?.Enable();

    /// <summary>Releases Esc / B before the node goes away.</summary>
    public void Deactivate() => _back?.Disable();

    /// <summary>"3 h ago" in this player's language (also for the room detail).</summary>
    public static string AgoText(long thenUnix, long nowUnix)
    {
        (AgoUnit unit, long count) = RecentPlayers.Ago(thenUnix, nowUnix);
        return unit switch
        {
            AgoUnit.Minutes => LoungeText.Format("RECENT.minutes", ("count", count)),
            AgoUnit.Hours => LoungeText.Format("RECENT.hours", ("count", count)),
            AgoUnit.Days => LoungeText.Format("RECENT.days", ("count", count)),
            _ => LoungeText.Get("RECENT.justNow"),
        };
    }

    private static string NameOf(ulong steamId, out bool known)
    {
        string name = LoungeDirectory.PlayerName(steamId);
        known = name.Length > 0;
        return known ? name : LoungeText.Format("HIDDEN.unknown", ("id", steamId));
    }

    private void UpdateNames()
    {
        foreach ((ulong id, Label label) in _names)
        {
            if (!GodotObject.IsInstanceValid(label)) continue;
            string name = NameOf(id, out bool known);
            if (known) UiKit.SetText(label, name);
        }
    }

    /// <summary>
    /// The name with the language and flag they showed when last seen (#77, <see cref="PeopleTagStore"/>), in a column at
    /// the right end of the name's space.
    /// </summary>
    internal static Control Tag(ulong id, Label nameLabel)
    {
        static Label CodeLabel()
        {
            Label l = UiKit.Label("", UiKit.BoldFont, 22, UiKit.Muted, minSize: 14, outline: 6, outlineColor: new Color(0, 0, 0, 0.45f));
            l.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            return l;
        }
        var tag = new NameTag(nameLabel, CodeLabel, flagHeight: 22, separation: 10);
        tag.Root.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        PersonTag? seen = PeopleTagStore.Get(id);
        tag.Set(id, null, MemberLanguages.Label(seen?.Language), seen?.Country);
        return tag.Root;
    }

    private NButton Row(RecentPlayer p, long now, ref bool unknownName)
    {
        var button = new NButton
        {
            Name = "Recent" + p.SteamId,
            CustomMinimumSize = new Vector2(0, RowHeight),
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

        ulong id = p.SteamId;
        bool friend = LoungeDirectory.IsFriend(id);
        string name = NameOf(id, out bool known);
        if (!known)
        {
            unknownName = true;
            SteamFriends.RequestUserInformation(new CSteamID(id), true); // the name only; it arrives shortly
        }
        Label nameLabel = UiKit.Label(name, UiKit.BoldFont, 26, friend ? UiKit.Friend : UiKit.Cream, minSize: 16, outline: 6, outlineColor: new Color(0, 0, 0, 0.45f));
        nameLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        nameLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        nameLabel.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        row.AddChild(Tag(id, nameLabel));
        _names[id] = nameLabel;

        Label when = UiKit.Label(AgoText(p.LastUnix, now) + "  ·  " + LoungeText.Format("RECENT.runs", ("count", p.Runs)),
            UiKit.RegularFont, 22, UiKit.Muted, minSize: 14, outline: 6, outlineColor: new Color(0, 0, 0, 0.45f));
        when.CustomMinimumSize = new Vector2(300, 0);
        when.HorizontalAlignment = HorizontalAlignment.Center;
        when.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        row.AddChild(when);

        RoomEntry? room = _roomOf(id);
        Label action = UiKit.Label(LoungeText.Get(room != null ? "RECENT.room" : "MENU.open"),
            UiKit.BoldFont, 22, room != null ? UiKit.Gold : UiKit.Muted, minSize: 14, outline: 6,
            outlineColor: room != null ? UiKit.GoldOutline : new Color(0, 0, 0, 0.45f));
        action.CustomMinimumSize = new Vector2(220, 0);
        action.HorizontalAlignment = HorizontalAlignment.Right;
        action.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        row.AddChild(action);

        UiKit.IgnoreMouseRecursive(button);
        button.Connect(NClickableControl.SignalName.Focused, Callable.From<NClickableControl>(_ => bg.SelfModulate = UiKit.RowHoverTint));
        button.Connect(NClickableControl.SignalName.Unfocused, Callable.From<NClickableControl>(_ => bg.SelfModulate = UiKit.RowTint));
        button.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => Later(() => OnRowPressed(id, button, null))));
        // #72: a right-click opens the same menu at the mouse.
        button.MouseFilter = Control.MouseFilterEnum.Stop;
        button.Connect(Control.SignalName.GuiInput, Callable.From<InputEvent>(e =>
        {
            if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right }) return;
            button.AcceptEvent();
            Vector2 at = button.GetGlobalMousePosition();
            Later(() => OnRowPressed(id, button, at));
        }));
        return button;
    }

    /// <summary>
    /// #72: a row opens the name menu — [View Room] first when they host a room in the list now (looked up again: the
    /// list may have changed since the panel opened), then profile, add friend, block.
    /// </summary>
    private void OnRowPressed(ulong steamId, Control row, Vector2? at)
    {
        RoomEntry? room = _roomOf(steamId);
        Action? viewRoom = room == null ? null : () => _onOpenRoom(room);
        var target = new PlayerMenuTarget(steamId, LoungeDirectory.PlayerName(steamId), BlockSource.RecentPlayers, ViewRoom: viewRoom);
        PlayerMenu.Open(target, at ?? row.GlobalPosition + new Vector2(row.Size.X - 360, row.Size.Y), row);
    }

    /// <summary>For the autotest kit: opens <paramref name="steamId"/>'s name menu as pressing their row does.</summary>
    public bool OpenMenu(ulong steamId)
    {
        if (_rows.GetNodeOrNull<Control>("Recent" + steamId) is not { } row) return false;
        OnRowPressed(steamId, row, null);
        return true;
    }
}
