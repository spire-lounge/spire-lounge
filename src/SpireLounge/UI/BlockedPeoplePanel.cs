using System;
using System.Collections.Generic;
using System.Linq;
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
/// "Blocked People" (#26 hidden hosts, #64 the block list, #72 this window, design doc §7.2): one line per person —
/// name (opens the name menu), language, when, where they were blocked and for how long, [Steam Profile] and [Unblock].
/// People blocked on Steam are listed too, read-only ("Blocked on Steam: unblock them in Steam"). Newest first or by
/// name ([Sort]); the lines scroll; a controller moves through name · profile · unblock on each line.
/// Opened from the button under the Lounge list; takes the list panel's place like the code entry, with its own back
/// button, so Esc / B closes only this panel. Names are Steam's (plain Labels, §7.1). Follows the block list while
/// open (a block or unblock from a name menu shows at once).
/// </summary>
internal sealed class BlockedPeoplePanel
{
    private const int RowHeight = 64;
    private const int FontSize = 22;
    private const double NameRetrySeconds = 1.5;

    public Control Root { get; }

    private readonly Action<ulong> _onShow;
    private readonly Action _onClose;
    private readonly Label _title;
    private readonly VBoxContainer _rows;
    private readonly Label _empty;
    private readonly NButton _sortButton;
    private readonly Label _sortLabel;
    private readonly NButton _closeButton;
    private readonly NBackButton? _back;
    private readonly List<List<Control>> _stops = new();
    private BlockedSort _sort = BlockedSort.Newest;
    private bool _retrying;
    private int _retries;
    private const int MaxRetries = 4;
    private readonly HashSet<ulong> _unknownNames = new();
    private bool _refillQueued;

    // #82 (test-034 desk-C3: "Steam user 76561198…"): a name Steam didn't know yet arrives as PersonaStateChange.
    private static Callback<PersonaStateChange_t>? _persona;
    private static WeakReference<BlockedPeoplePanel>? _waiting;

    /// <param name="onShow">The player unblocked someone: the Lounge updates the store and the list.</param>
    public BlockedPeoplePanel(Action<ulong> onShow, Action onClose)
    {
        _onShow = onShow;
        _onClose = onClose;

        // The node name is #26's: older autotest scenarios find the window by it.
        Root = new Control { Name = "SpireLoungeHiddenHosts", MouseFilter = Control.MouseFilterEnum.Stop };
        Root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        NinePatchRect panel = UiKit.Panel(UiKit.PanelTint);
        UiKit.Place(panel, 0.5f, 0.5f, 0.5f, 0.5f, -720, -330, 720, 310);
        Root.AddChild(panel);

        var margin = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 36);
        margin.AddThemeConstantOverride("margin_right", 36);
        margin.AddThemeConstantOverride("margin_top", 24);
        margin.AddThemeConstantOverride("margin_bottom", 24);
        panel.AddChild(margin);

        var column = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 10);
        margin.AddChild(column);

        var header = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        header.AddThemeConstantOverride("separation", 16);
        column.AddChild(header);
        _title = UiKit.Label(LoungeText.Get("HIDDEN.title"), UiKit.BoldFont, 34, UiKit.Gold, minSize: 20, outline: 8, outlineColor: UiKit.GoldOutline);
        _title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        header.AddChild(_title);
        _sortButton = UiKit.TextButton("", new Vector2(260, 50), primary: false, () => Later(ToggleSort), out _sortLabel, fontSize: 20);
        _sortButton.Name = "BlockedSort";
        _sortButton.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        header.AddChild(_sortButton);

        // #90: no paragraph under the title; what blocking does is the title's tooltip (a phrase).
        _title.TooltipText = LoungeText.Get("HIDDEN.hint");
        _title.MouseFilter = Control.MouseFilterEnum.Pass;

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true,
            MouseFilter = Control.MouseFilterEnum.Pass,
        };
        column.AddChild(scroll);

        _rows = new VBoxContainer { Name = "BlockedRows", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        _rows.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(_rows);

        _empty = UiKit.Label(LoungeText.Get("HIDDEN.empty"), UiKit.RegularFont, 28, UiKit.Muted, minSize: 16, outline: 8, outlineColor: new Color(0, 0, 0, 0.5f));
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.Visible = false;
        column.AddChild(_empty);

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

        BlockListStore.Changed += OnStoreChanged;
        Root.Connect(Node.SignalName.TreeExiting, Callable.From(() => BlockListStore.Changed -= OnStoreChanged));
        Fill(keepFocusAt: null);
    }

    /// <summary>Acts after the signal returns: a line frees itself when pressed.</summary>
    private static void Later(Action action) => Callable.From(() =>
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            LoungeLog.Error("blocked people: " + e);
        }
    }).CallDeferred();

    public Control DefaultFocus => _stops.Count > 0 ? _stops[0][0] : _closeButton;

    /// <summary>Call once <see cref="Root"/> is in the tree: slides the back button in and takes over Esc / B.</summary>
    public void Activate() => _back?.Enable();

    /// <summary>Releases Esc / B before the node goes away.</summary>
    public void Deactivate()
    {
        _back?.Disable();
        BlockListStore.Changed -= OnStoreChanged;
    }

    /// <summary>The lines as shown now (the autotest kit reads them).</summary>
    public IReadOnlyList<BlockedRow> Shown { get; private set; } = Array.Empty<BlockedRow>();

    private void OnStoreChanged() => Later(() =>
    {
        if (GodotObject.IsInstanceValid(Root) && Root.IsInsideTree()) Fill(keepFocusAt: FocusedLine());
    });

    private void ToggleSort()
    {
        _sort = _sort == BlockedSort.Newest ? BlockedSort.Name : BlockedSort.Newest;
        Fill(keepFocusAt: null);
        if (Root.IsVisibleInTree()) _sortButton.GrabFocus();
    }

    private int? FocusedLine()
    {
        Control? focus = Root.GetViewport()?.GuiGetFocusOwner();
        if (focus == null) return null;
        for (int i = 0; i < _stops.Count; i++)
        {
            if (_stops[i].Contains(focus)) return i;
        }
        return null;
    }

    private void Fill(int? keepFocusAt)
    {
        foreach (Node child in _rows.GetChildren())
        {
            _rows.RemoveChild(child);
            child.QueueFree();
        }
        _stops.Clear();

        bool unknownName = false;
        _unknownNames.Clear();
        string NameOf(ulong id)
        {
            string name = LoungeDirectory.PlayerName(id);
            if (name.Length > 0) return name;
            unknownName = true;
            _unknownNames.Add(id);
            SteamFriends.RequestUserInformation(new CSteamID(id), true); // the name arrives shortly
            return "";
        }
        Shown = BlockedPeopleView.Rows(BlockListStore.Current.All, LoungeDirectory.SteamBlockedIds(), NameOf, _sort);
        long now = Now();
        foreach (BlockedRow row in Shown) _rows.AddChild(Line(row, now));
        _empty.Visible = Shown.Count == 0;
        UiKit.SetText(_title, Shown.Count > 0 ? LoungeText.Format("LIST.hiddenButton", ("count", Shown.Count)) : LoungeText.Get("HIDDEN.title"));
        UiKit.SetText(_sortLabel, LoungeText.Get(_sort == BlockedSort.Newest ? "BLOCK.sortNewest" : "BLOCK.sortName"));
        _sortButton.Visible = Shown.Count > 1;

        var top = _sortButton.Visible ? new List<Control> { _sortButton } : new List<Control>();
        FocusLines.Link(top.Count > 0 ? new List<List<Control>> { top }.Concat(_stops).ToList() : _stops, new List<Control> { _closeButton });

        if (keepFocusAt is int at && Root.IsVisibleInTree())
        {
            Control target = _stops.Count == 0 ? _closeButton : _stops[Math.Clamp(at, 0, _stops.Count - 1)][0];
            target.GrabFocus();
        }

        // Steam may not know a name yet (someone who is not a friend, people blocked on Steam, after a restart): it was
        // asked. #82: the line is drawn again when Steam sends the name (PersonaStateChange), and a few more times on a
        // timer in case that never comes; still unknown, it stays "Steam user <id>".
        if (unknownName)
        {
            _waiting = new WeakReference<BlockedPeoplePanel>(this);
            _persona ??= Callback<PersonaStateChange_t>.Create(OnPersonaChange);
        }
        if (unknownName && !_retrying && _retries < MaxRetries)
        {
            _retrying = true;
            _retries++;
            var retry = new Timer { WaitTime = NameRetrySeconds * _retries, OneShot = true, Autostart = true };
            retry.Connect(Timer.SignalName.Timeout, Callable.From(() =>
            {
                retry.QueueFree();
                _retrying = false;
                if (GodotObject.IsInstanceValid(Root) && Root.IsInsideTree()) Fill(keepFocusAt: FocusedLine());
            }));
            Root.AddChild(retry);
        }
    }

    private static void OnPersonaChange(PersonaStateChange_t change)
    {
        try
        {
            if ((change.m_nChangeFlags & EPersonaChange.k_EPersonaChangeName) == 0) return;
            if (_waiting?.TryGetTarget(out BlockedPeoplePanel? panel) != true || panel == null) return;
            if (!GodotObject.IsInstanceValid(panel.Root) || !panel.Root.IsInsideTree() || !panel._unknownNames.Contains(change.m_ulSteamID)) return;
            if (panel._refillQueued) return;
            panel._refillQueued = true;
            Callable.From(() =>
            {
                panel._refillQueued = false;
                if (GodotObject.IsInstanceValid(panel.Root) && panel.Root.IsInsideTree()) panel.Fill(keepFocusAt: panel.FocusedLine());
            }).CallDeferred();
        }
        catch (Exception e)
        {
            LoungeLog.Warn("blocked people: name update failed: " + e.Message);
        }
    }

    private static long Now()
    {
        try
        {
            return SteamUtils.GetServerRealTime();
        }
        catch (Exception)
        {
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }
    }

    private static string RowName(ulong steamId) => "Hidden" + steamId;

    private static Label Cell(string text, Color color, float width, HorizontalAlignment align = HorizontalAlignment.Left)
    {
        Label l = UiKit.Label(text, UiKit.RegularFont, FontSize, color, minSize: 14, outline: 6, outlineColor: new Color(0, 0, 0, 0.45f));
        l.CustomMinimumSize = new Vector2(width, 0);
        l.HorizontalAlignment = align;
        l.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        l.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        return l;
    }

    /// <summary>"Chat · always", "Room detail · this session", "Blocked on Steam".</summary>
    private static string Where(BlockedRow row)
    {
        if (row.SteamOnly) return LoungeText.Get("BLOCK.steam");
        string from = LoungeText.Get("BLOCK.from." + row.Source switch
        {
            BlockSource.RoomDetail => "detail",
            BlockSource.Chat => "chat",
            BlockSource.Kick => "kick",
            BlockSource.OldHiddenHosts => "old",
            BlockSource.RecentPlayers => "recent",
            BlockSource.Lobby => "lobby",
            BlockSource.HostSettings => "host",
            _ => "unknown",
        });
        string scope = LoungeText.Get(row.Scope == BlockScope.Always ? "HIDDEN.always" : "HIDDEN.session");
        return from + "  ·  " + scope + (row.AlsoSteam ? "  ·  Steam" : "");
    }

    private Control Line(BlockedRow person, long now)
    {
        var line = new PanelContainer { Name = RowName(person.SteamId), MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(0, RowHeight) };
        var style = new StyleBoxFlat { BgColor = UiKit.RowTint, ContentMarginLeft = 14, ContentMarginRight = 10, ContentMarginTop = 4, ContentMarginBottom = 4 };
        style.SetCornerRadiusAll(8);
        line.AddThemeStyleboxOverride("panel", style);

        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 14);
        line.AddChild(row);

        ulong id = person.SteamId;
        string shownName = person.Name.Length > 0 ? person.Name : LoungeText.Format("HIDDEN.unknown", ("id", id));
        BlockSource source = person.SteamOnly ? BlockSource.Unknown : person.Source;
        Label nameLabel = UiKit.Label(shownName, UiKit.BoldFont, 26, UiKit.Cream, minSize: 16, outline: 6, outlineColor: new Color(0, 0, 0, 0.45f));
        nameLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        nameLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        nameLabel.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        // #77: name · language · flag as last seen; #72: the tag opens the name menu, with a controller too.
        NButton name = PlayerMenu.Focusable(RecentPlayersPanel.Tag(id, nameLabel), new Vector2(380, RowHeight - 12),
            () => new PlayerMenuTarget(id, person.Name, source, PeopleTagStore.Get(id)), nodeName: "BlockedName");
        name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(name);

        string when = person.SteamOnly ? "" : person.AtUnix > 0 ? RecentPlayersPanel.AgoText(person.AtUnix, now) : LoungeText.Get("BLOCK.whenUnknown");
        row.AddChild(Cell(when, UiKit.Muted, 150, HorizontalAlignment.Center));
        Label where = Cell(Where(person), person.SteamOnly ? UiKit.Dim : UiKit.Muted, 330);
        where.TooltipText = person.SteamOnly ? LoungeText.Get("BLOCK.steamHint") : "";
        where.MouseFilter = person.SteamOnly ? Control.MouseFilterEnum.Pass : Control.MouseFilterEnum.Ignore;
        row.AddChild(where);

        var stops = new List<Control> { name };
        NButton profile = UiKit.TextButton(LoungeText.Get("RECENT.profile"), new Vector2(200, RowHeight - 12), primary: false,
            () => Later(() =>
            {
                LoungeLog.Info($"blocked people: Steam profile of {id}");
                SteamFriends.ActivateGameOverlayToUser("steamid", new CSteamID(id));
            }), out _, fontSize: 20);
        profile.Name = "BlockedProfile";
        profile.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        row.AddChild(profile);
        stops.Add(profile);

        if (person.SteamOnly)
        {
            // Unblocked in Steam only (Steam has no call for it): said in words, nothing to press.
            row.AddChild(Cell(LoungeText.Get("BLOCK.steamOnly"), UiKit.Dim, 170, HorizontalAlignment.Center));
        }
        else
        {
            NButton unblock = UiKit.TextButton(LoungeText.Get("HIDDEN.show"), new Vector2(170, RowHeight - 12), primary: true, () => Later(() => Unblock(id)), out _, fontSize: 20);
            unblock.Name = "BlockedUnblock";
            unblock.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            row.AddChild(unblock);
            stops.Add(unblock);
        }
        _stops.Add(stops);
        return line;
    }

    private void Unblock(ulong steamId)
    {
        int? at = FocusedLine();
        _onShow(steamId); // the store changes; the line goes on the next fill
        Fill(keepFocusAt: at ?? 0);
    }
}
