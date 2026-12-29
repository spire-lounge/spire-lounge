using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using SpireLounge.Core;
using SpireLounge.Core.Chat;
using SpireLounge.Game;
using SpireLounge.Host;
using SpireLounge.Localization;
using SpireLounge.Steam;
using SpireLounge.Wait;

namespace SpireLounge.UI;

/// <summary>
/// The Lounge: public rooms as a server list (design doc §3.2). Built in code to match the game's
/// "Join Friend" screen (same title, panel, buttons, back button and loading overlay).
/// Press a room to open its detail (mod differences, then Join), which takes the list panel's place.
/// </summary>
internal sealed class NLoungeSubmenu : NSubmenu
{
    private const double AutoRefreshSeconds = 10;
    private const double ManualRefreshMinSeconds = 3;
    private const double CodeSearchMinSeconds = 3;

    // #16: wider than the Join Friend panel so seven columns fit at the larger row text; clear of the back button.
    private const int PanelHalfWidth = 790;
    private const int HeaderFontSize = 24;

    private LoungeMenu _owner = null!;
    private Label _status = null!;
    private Label _message = null!;
    private VBoxContainer _list = null!;
    private NButton _refreshButton = null!;
    private NButton _createButton = null!;
    private NButton _codeButton = null!;
    private NButton _quickButton = null!;
    private QuickJoinPanel? _quickPanel;
    private RoomListView? _lastView;
    private bool _lastViewFriendsOnly; // asked for with "friends' rooms only" on (the tickbox may have changed since)
    private bool _quickBusy;
    private Action? _unbindQuickHotkey;

    /// <summary>Lobbies a quick join just failed to get into (#25), for the whole game session.</summary>
    private static readonly QuickJoinMemory QuickFailures = new();
    private NButton _myModsButton = null!;
    private NTickbox _friendsTickbox = null!;

    // #107: the search box and [Filter] on the "friends' rooms only" line; the filter window is Quick Join's.
    private NMegaLineEdit _searchField = null!;
    private NButton _filterButton = null!;
    private Label _filterButtonLabel = null!;
    private NButton _filterResetButton = null!; // under "No matching room"
    private NButton _waitButton = null!; // #199: [Wait for a Room] / [Stop Waiting] under "No open rooms"
    private Label _waitLabel = null!;
    private NButton _waitHostButton = null!; // [Host a Room] beside it while others wait, and how many do
    private Label _waitPeople = null!;
    private QuickJoinPanel? _filterPanel;
    private FilteredRooms? _shown;

    /// <summary>What the search box holds, for the game session (not saved: a search left from last time would hide rooms unasked).</summary>
    private static RoomSearch _search = RoomSearch.None;

    private static RoomFilter? _filter;

    /// <summary>The list's [Filter] (#107), remembered in the settings apart from Quick Join's conditions.</summary>
    private static RoomFilter ListFilter => _filter ??= RoomFilters.Normalize(LoungeSettings.Current.ListFilter);
    private Control _loadingOverlay = null!;
    private Control _listPanel = null!;
    private MarginContainer _headerMargin = null!;
    private ScrollContainer _scroll = null!;
    private RoomDetail? _detail;
    private RoomRow? _detailOpenedFrom;
    private string? _detailCode; // set when the open detail came from a code search, not from a row

    /// <summary>[Match Mods] is at work in the open room: until it failed, was cancelled or closes the game.</summary>
    internal bool MatchingMods => _detail is { Busy: true };
    private CodeEntry? _codeEntry;
    private BlockedPeoplePanel? _hiddenPanel;
    private NButton _settingsButton = null!;
    private Control? _settingsShade; // #77
    private NButton _hiddenButton = null!;
    private Label _hiddenButtonLabel = null!;
    private RecentPlayersPanel? _recentPanel;
    private NButton _recentButton = null!;
    private Label _recentButtonLabel = null!;
    private RoomSetupPanel? _setup;
    private Timer _timer = null!;

    private readonly Dictionary<ulong, RoomRow> _rows = new();

    // #116: the rows on screen in pages of as many as the list area shows whole; "◀ 2 / 3 ▶" under the list.
    private const int RowSeparation = 6;
    private const int PerPageBeforeLayout = 5; // the list area at 1920 × 1080 and 16:10, until it is laid out
    private const int StatusRight = 150;

    /// <summary>The smallest font the status line keeps on one line; below it, two lines read better (#161).</summary>
    private const int StatusOneLineSize = 20;
    private IReadOnlyList<string> _statusParts = Array.Empty<string>();

    /// <summary>
    /// The page line's middle, a little left of the screen's (the RB glyph nearly met [Recent
    /// Players], which starts at +170 while [Blocked People] shows).
    /// </summary>
    private const float PagerCenter = -20;
    private readonly RoomPager _pager = new();
    private RoomPagerBar _pagerBar = null!;
    private bool _firstPageOnFetch; // "friends' rooms only" changed: the fetch it starts shows page 1
    private Action? _unbindPageHotkeys;

    /// <summary>The Lounge on screen, for PageUp / PageDown (patch #11: mod nodes get no unhandled input of their own).</summary>
    private static NLoungeSubmenu? _pageKeysTarget;

    private bool _fetching;
    private bool _refetchWhenDone;
    private DateTime _lastFetch = DateTime.MinValue;
    private readonly Throttle _codeThrottle = new(CodeSearchMinSeconds);
    private bool _codeSearching;

    private static bool FriendsRoomsOnly => LoungeSettings.Current.FriendsRoomsOnly;

    // Read by the autotest kit (#45): the last list shown and the status line above it.
    internal RoomListView? LastView => _lastView;
    internal string StatusText => string.Join(StatusLine.Separator, _statusParts);

    // #205, for the kit: the room setup while it is open.
    internal RoomSetupPanel? Setup => _setup;

    // #161, for the kit: on how many lines the status line is, and whether its words are cut even so.
    internal int StatusLines => _status.Text.Contains('\n') ? 2 : 1;
    internal bool StatusCut => _status.Text.Split('\n').Any(l => StatusWidth(l, _status.GetThemeFontSize("font_size")) > StatusRoom);

    // #107, for the kit: the rows on screen after the search and the filter, and the two.
    internal IReadOnlyList<RoomEntry> ShownRows => _shown?.Rows ?? _lastView?.Rows ?? Array.Empty<RoomEntry>();
    internal string SearchText => _search.Text;
    internal RoomFilter CurrentFilter => ListFilter;

    // #116, for the kit: the page (from 1), the pages, the rows a page holds, the rows on this page, whether they fit
    // (no scroll bar) and what the page line shows.
    internal int Page => _pager.Page + 1;
    internal int PageCount => _pager.Count;
    internal int PerPage => _pager.PerPage;
    internal IReadOnlyList<RoomEntry> PageRows => ShownRows.Skip(_pager.Start).Take(_pager.Length).ToList();
    internal bool PageFits => _list.Size.Y <= _scroll.Size.Y + 0.5f && !_scroll.GetVScrollBar().Visible;
    internal string PagerText => _pagerBar.Root.Visible ? _pagerBar.Text : "";

    /// <summary>The list itself is what the player sees (no window or panel in its place).</summary>
    internal bool ListOnScreen => View == LoungeView.List && _listPanel.Visible;

    /// <summary>#85: the window on top, for the chat's place (<see cref="ChatLayout.LoungeWindowFits"/>). The same order as the focus.</summary>
    internal LoungeView View =>
        _settingsShade != null ? LoungeView.Settings
        : _setup != null ? LoungeView.Setup
        : _quickPanel != null ? LoungeView.QuickJoin
        : _filterPanel != null ? LoungeView.Filter
        : _codeEntry != null ? LoungeView.CodeEntry
        : _hiddenPanel != null ? LoungeView.BlockedPeople
        : _recentPanel != null ? LoungeView.RecentPlayers
        : _detail != null ? LoungeView.Detail
        : LoungeView.List;

    protected override Control? InitialFocusedControl
    {
        get
        {
            if (_setup != null) return _setup.DefaultFocus;
            if (_quickPanel != null) return _quickPanel.DefaultFocus;
            if (_filterPanel != null) return _filterPanel.DefaultFocus;
            if (_codeEntry != null) return _codeEntry.DefaultFocus;
            if (_hiddenPanel != null) return _hiddenPanel.DefaultFocus;
            if (_recentPanel != null) return _recentPanel.DefaultFocus;
            if (_detail != null) return _detail.DefaultFocus;
            foreach (Node child in _list.GetChildren())
            {
                if (child is Control c && c.Visible) return c;
            }
            // #107: "No matching room" → [Clear Filters]; #199: "No open rooms" → [Wait for a Room]
            return _filterResetButton.Visible ? _filterResetButton : _waitButton.Visible ? _waitButton : _refreshButton;
        }
    }

    public static NLoungeSubmenu Create(LoungeMenu owner)
    {
        var screen = new NLoungeSubmenu
        {
            Name = "SpireLoungeSubmenu",
            MouseFilter = MouseFilterEnum.Ignore,
            _owner = owner,
        };
        screen.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        screen.Build();
        return screen;
    }

    // The game's NSubmenu._Ready throws by design; subclasses call ConnectSignals instead.
    public override void _Ready()
    {
        ConnectSignals();
    }

    private void Build()
    {
        // Title, like the Join Friend screen's TitleLabel.
        Label title = UiKit.Label(LoungeText.Get("title"), UiKit.TitleFont, 48, UiKit.Gold, minSize: 28, outline: 12, outlineColor: UiKit.GoldOutline);
        title.AddThemeColorOverride("font_shadow_color", Colors.Black);
        title.AddThemeConstantOverride("shadow_offset_x", 4);
        title.AddThemeConstantOverride("shadow_offset_y", 3);
        title.AddThemeConstantOverride("shadow_outline_size", 12);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        UiKit.Place(title, 0.5f, 0, 0.5f, 0, -651, 70, 651, 150);
        AddChild(title);

        // #107: the status line ("Rooms: 12 · 4 shown …") under the list panel's left part, where the list ends; the line
        // above the list holds the search box and [Filter].
        _status = UiKit.Label("", UiKit.RegularFont, 24, UiKit.Muted, minSize: 16, outline: 8, outlineColor: new Color(0, 0, 0, 0.5f));
        _status.Name = "LoungeStatus";
        _status.HorizontalAlignment = HorizontalAlignment.Left;
        _status.VerticalAlignment = VerticalAlignment.Center;
        _status.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _status.MaxLinesVisible = 2; // #161: two lines when long (ArrangeStatus)
        UiKit.Place(_status, 0.5f, 0.5f, 0.5f, 0.5f, -740, 314, StatusRight, 368); // x 220: clear of the game's back button (0–215)
        AddChild(_status);

        // #116: "◀ 2 / 3 ▶" in the middle under the list panel, right of the status line (which gives it room while it shows).
        _pagerBar = new RoomPagerBar(() => Later(() => TurnPage(-1, fromHotkey: false)), () => Later(() => TurnPage(+1, fromHotkey: false)));
        UiKit.Place(_pagerBar.Root, 0.5f, 0.5f, 0.5f, 0.5f, PagerCenter - RoomPagerBar.Width / 2, 316, PagerCenter + RoomPagerBar.Width / 2, 316 + RoomPagerBar.Height);
        AddChild(_pagerBar.Root);

        // #107: the search box, on the "friends' rooms only" line. The game's line edit opens the Steam keyboard on a
        // controller's A (and a click) on a Deck or in Big Picture (#96); Esc while typing clears it; the clear icon too.
        _searchField = new NMegaLineEdit
        {
            Name = "LoungeSearch",
            PlaceholderText = LoungeText.Get("LIST.search"),
            Text = _search.Text,
            MaxLength = RoomSearch.MaxChars,
            ClearButtonEnabled = true,
            FocusMode = FocusModeEnum.All,
            CaretBlink = true,
        };
        _searchField.AddThemeFontSizeOverride("font_size", 26);
        UiKit.Place(_searchField, 0.5f, 0, 0.5f, 0, -480, 143, 120, 199);
        _searchField.Connect(LineEdit.SignalName.TextChanged, Callable.From<string>(OnSearchChanged));
        _searchField.Connect(Control.SignalName.GuiInput, Callable.From<InputEvent>(OnSearchInput));
        AddChild(_searchField);

        // [Filter (N)] (#107), right of the search box.
        _filterButton = UiKit.TextButton("", new Vector2(240, 56), primary: false, () => Later(OpenFilter), out _filterButtonLabel, fontSize: 24);
        _filterButton.Name = "LoungeFilterButton";
        UiKit.Place(_filterButton, 0.5f, 0, 0.5f, 0, 140, 143, 380, 199);
        AddChild(_filterButton);
        UpdateFilterButton();

        // "Friends' rooms only", above the list panel's right edge, on the status line.
        _friendsTickbox = UiKit.Tickbox(LoungeText.Get("LIST.friendsOnly"), new Vector2(300, 40), fontSize: 22);
        _friendsTickbox.Name = "LoungeFriendsOnly"; // #116: for the kit's tick
        UiKit.Place(_friendsTickbox, 0.5f, 0, 0.5f, 0, PanelHalfWidth - 300, 151, PanelHalfWidth, 191);
        _friendsTickbox.Connect(NTickbox.SignalName.Toggled, Callable.From<NTickbox>(_ => OnFriendsFilterToggled()));
        // The IsTicked setter only swaps the art and needs the tickbox to be ready.
        _friendsTickbox.Connect(Node.SignalName.Ready, Callable.From(() => _friendsTickbox.IsTicked = FriendsRoomsOnly));
        AddChild(_friendsTickbox);

        // "My Mods" (M3, #13), on the status line above the list panel's left edge.
        _myModsButton = UiKit.TextButton(LoungeText.Get("MODS.button"), new Vector2(260, 60), primary: false,
            () => Later(() => NMyModsSubmenu.Open(this)), out _, fontSize: 26);
        UiKit.Place(_myModsButton, 0.5f, 0, 0.5f, 0, -760, 141, -500, 201);
        AddChild(_myModsButton);

        // "Settings" (#77): the Lounge settings — about me (language, country) and the chat options — above "My Mods"
        // (the status line takes the middle of the row "My Mods" is on).
        _settingsButton = UiKit.TextButton(LoungeText.Get("LIST.settings"), new Vector2(220, 56), primary: false,
            () => Later(OpenSettings), out _, fontSize: 26);
        _settingsButton.Name = "LoungeSettingsButton";
        UiKit.Place(_settingsButton, 0.5f, 0, 0.5f, 0, -760, 79, -540, 135);
        AddChild(_settingsButton);

        // The list panel.
        NinePatchRect panel = UiKit.Panel(UiKit.PanelTint);
        _listPanel = panel;
        UiKit.Place(panel, 0.5f, 0.5f, 0.5f, 0.5f, -PanelHalfWidth, -330, PanelHalfWidth, 310);
        AddChild(panel);

        var margin = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 26);
        margin.AddThemeConstantOverride("margin_right", 26);
        margin.AddThemeConstantOverride("margin_top", 18);
        margin.AddThemeConstantOverride("margin_bottom", 22);
        panel.AddChild(margin);

        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 8);
        margin.AddChild(column);

        _headerMargin = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        _headerMargin.AddThemeConstantOverride("margin_left", RoomColumns.SidePadding);
        _headerMargin.AddThemeConstantOverride("margin_right", RoomColumns.SidePadding); // + the scroll bar's width while it shows (AlignHeader)
        _headerMargin.AddChild(RoomColumns.Row(
            Header("LIST.col.title"), Header("LIST.col.host"), Header("LIST.col.mode"),
            Header("LIST.col.ascension", true), Header("LIST.col.players", true), Header("LIST.col.status", true), Header("LIST.col.ping", true)));
        column.AddChild(_headerMargin);

        column.AddChild(new ColorRect
        {
            Color = new Color(UiKit.Gold, 0.35f),
            CustomMinimumSize = new Vector2(0, 2),
            MouseFilter = MouseFilterEnum.Ignore,
        });

        // #116: a page holds the rows that fit, so the list no longer scrolls; the scroll area stays only as a fallback
        // (a scroll bar rather than a cut row if a row ever grows taller than the page counted on).
        _scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true,
            MouseFilter = MouseFilterEnum.Pass,
        };
        column.AddChild(_scroll);

        _list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
        _list.AddThemeConstantOverride("separation", RowSeparation);
        _list.Connect(Control.SignalName.Resized, Callable.From(AlignHeader));
        _scroll.Connect(Control.SignalName.Resized, Callable.From(AlignHeader));
        _scroll.Connect(Control.SignalName.Resized, Callable.From(OnListAreaResized));
        _scroll.AddChild(_list);

        _message = UiKit.Label("", UiKit.RegularFont, 30, UiKit.Cream, minSize: 18, outline: 8, outlineColor: new Color(0, 0, 0, 0.5f));
        _message.HorizontalAlignment = HorizontalAlignment.Center;
        _message.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        UiKit.Place(_message, 0, 0, 1, 1, 80, 90, -80, -40);
        panel.AddChild(_message);

        // #107: "No matching room" (the search or the filter left nothing) has [Clear Filters] under it.
        _filterResetButton = UiKit.TextButton(LoungeText.Get("LIST.filterReset"), new Vector2(320, 64), primary: false, () => Later(ClearSearchAndFilter), out _, fontSize: 26);
        _filterResetButton.Name = "LoungeFilterClear";
        _filterResetButton.Visible = false;
        // Under the message, which is centred in the panel below the header (its centre about 25 under the panel's).
        UiKit.Place(_filterResetButton, 0.5f, 0.5f, 0.5f, 0.5f, -160, 70, 160, 134);
        panel.AddChild(_filterResetButton);

        // #199: "No open rooms" has [Wait for a Room] there (never both: that one is for a list with rooms in it).
        _waitButton = UiKit.TextButton("", new Vector2(360, 64), primary: true, () => Later(ToggleWait), out _waitLabel, fontSize: 26);
        _waitButton.Name = "LoungeWait";
        _waitButton.Visible = false;
        panel.AddChild(_waitButton);
        // While others wait: how many, under the message, and [Host a Room] beside it (ShowWaiting).
        _waitPeople = UiKit.Label("", UiKit.RegularFont, 28, UiKit.Gold, minSize: 18, outline: 8, outlineColor: new Color(0, 0, 0, 0.5f));
        _waitPeople.Name = "LoungeWaitPeople";
        _waitPeople.HorizontalAlignment = HorizontalAlignment.Center;
        _waitPeople.Visible = false;
        UiKit.Place(_waitPeople, 0, 0.5f, 1, 0.5f, 80, 10, -80, 54);
        panel.AddChild(_waitPeople);
        _waitHostButton = UiKit.TextButton(LoungeText.Get("LIST.create"), new Vector2(360, 64), primary: true, () => Later(HostForTheWaiting), out _, fontSize: 26);
        _waitHostButton.Name = "LoungeWaitHost";
        _waitHostButton.Visible = false;
        UiKit.Place(_waitHostButton, 0.5f, 0.5f, 0.5f, 0.5f, -372, 70, -12, 134);
        panel.AddChild(_waitHostButton);

        // Bottom buttons, where the Join Friend screen has its Refresh button: Join with Code, Quick Join and Host a Room
        // (both gold, in the middle: the two ways into a game), Refresh. #25: four buttons of 290 instead of three of 315.
        _codeButton = UiKit.TextButton(LoungeText.Get("LIST.code"), new Vector2(290, 78), primary: false, () => Later(OpenCodeEntry), out Label codeCaption);
        UiKit.Place(_codeButton, 0.5f, 1, 0.5f, 1, -610, -167, -320, -89);
        AddChild(_codeButton);

        _quickButton = UiKit.TextButton(LoungeText.Get("LIST.quick"), new Vector2(290, 78), primary: true, () => Later(OpenQuickJoin), out Label quickCaption);
        UiKit.Place(_quickButton, 0.5f, 1, 0.5f, 1, -300, -167, -10, -89);
        HotkeyGlyph.Add(_quickButton, QuickJoinHotkey.Action);
        AddChild(_quickButton);

        _createButton = UiKit.TextButton(LoungeText.Get("LIST.create"), new Vector2(290, 78), primary: true, OnCreatePressed, out Label createCaption);
        _createButton.Name = "LoungeCreate"; // the empty list can have a second [Host a Room] ("LoungeWaitHost")
        UiKit.Place(_createButton, 0.5f, 1, 0.5f, 1, 10, -167, 300, -89);
        AddChild(_createButton);

        _refreshButton = UiKit.TextButton(LoungeText.Get("LIST.refresh"), new Vector2(290, 78), primary: false, () => Refresh(manual: true), out Label refreshCaption);
        UiKit.Place(_refreshButton, 0.5f, 1, 0.5f, 1, 320, -167, 610, -89);
        AddChild(_refreshButton);
        // #96 (test-041): the four words at one size, the longest one's, instead of only the long ones shrinking.
        UiKit.FitTogether(codeCaption, quickCaption, createCaption, refreshCaption);

        // "Blocked People (N)" (#26, #64), small, under the list panel right edge; only while someone is blocked.
        _hiddenButton = UiKit.TextButton("", new Vector2(300, 50), primary: false, () => Later(OpenHiddenHosts), out _hiddenButtonLabel, fontSize: 22);
        UiKit.Place(_hiddenButton, 0.5f, 0.5f, 0.5f, 0.5f, PanelHalfWidth - 300, 316, PanelHalfWidth, 364);
        AddChild(_hiddenButton);

        // "Recent Players (N)" (#27), the same size, left of "Blocked People" (in its place while nobody is blocked).
        _recentButton = UiKit.TextButton("", new Vector2(300, 50), primary: false, () => Later(OpenRecentPlayers), out _recentButtonLabel, fontSize: 22);
        AddChild(_recentButton);
        UpdateHiddenButton();

        NBackButton? back = UiKit.Instantiate<NBackButton>(UiKit.BackButtonScene);
        if (back == null) throw new InvalidOperationException("the game's back button scene is missing");
        back.Name = "BackButton";
        AddChild(back);

        Control? overlay = UiKit.Instantiate<Control>(UiKit.LoadingOverlayScene);
        _loadingOverlay = overlay ?? new Control { MouseFilter = MouseFilterEnum.Ignore };
        _loadingOverlay.Name = "LoadingOverlay";
        _loadingOverlay.Visible = false;
        AddChild(_loadingOverlay);

        _timer = new Timer { WaitTime = AutoRefreshSeconds, OneShot = false, Autostart = false };
        _timer.Connect(Timer.SignalName.Timeout, Callable.From(() => Refresh(manual: false)));
        AddChild(_timer);
    }

    /// <summary>
    /// Keeps the header exactly as wide as a row (#16, test-002 observation 2): the rows lose the scroll bar's width
    /// only while it shows, so the header's right margin follows the real gap between the scroll area and the list.
    /// </summary>
    private void AlignHeader()
    {
        if (!GodotObject.IsInstanceValid(_headerMargin) || !GodotObject.IsInstanceValid(_scroll) || !GodotObject.IsInstanceValid(_list)) return;
        int gap = Math.Max(0, Mathf.RoundToInt(_scroll.Size.X - _list.Size.X));
        _headerMargin.AddThemeConstantOverride("margin_right", RoomColumns.SidePadding + gap);
    }

    private static Control Header(string key, bool center = false)
    {
        Label l = UiKit.Label(LoungeText.Get(key), UiKit.BoldFont, HeaderFontSize, UiKit.Gold, minSize: 14, outline: 8, outlineColor: UiKit.GoldOutline);
        l.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        if (!center) return l;
        l.HorizontalAlignment = HorizontalAlignment.Center;
        // #102: centred headers keep an inset on both sides, so long ones (esp · ita · tur) no longer meet.
        var inset = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        inset.AddThemeConstantOverride("margin_left", RoomColumns.HeaderInset);
        inset.AddThemeConstantOverride("margin_right", RoomColumns.HeaderInset);
        inset.AddChild(l);
        return inset;
    }

    // ───────────────────────────── screen lifecycle ─────────────────────────────

    public override void OnSubmenuOpened()
    {
        base.OnSubmenuOpened();
        // A fresh visit starts from the list (a setup left from before, e.g. the stack was cleared, goes).
        CloseSetup(restoreFocus: false);
        HostSession.CancelSetupRequest();
    }

    public override void OnSubmenuClosed()
    {
        base.OnSubmenuClosed();
        CloseSetup(restoreFocus: false);
    }

    protected override void OnSubmenuShown()
    {
        base.OnSubmenuShown();
        ResumeSetup();
        Refresh(manual: false);
        _timer.Start();
        _unbindQuickHotkey?.Invoke();
        _unbindQuickHotkey = QuickJoinHotkey.Bind(this, OnQuickHotkey);
        // #116: LB / RB (the game's tab left / right) and PageUp / PageDown turn the list's page.
        _unbindPageHotkeys?.Invoke();
        _unbindPageHotkeys = PageHotkeys.Bind(this, () => OnPageHotkey(-1), () => OnPageHotkey(+1));
        _pageKeysTarget = this;
        // #72: a block or unblock from a name menu (room detail, recent players, blocked people) shows in the list at once.
        BlockListStore.Changed -= OnBlocksChanged;
        BlockListStore.Changed += OnBlocksChanged;
        // #85: the ask conversation started, ended or was sent away: the detail's [Ask the Host] follows at once.
        SpireLounge.Chat.ChatSession.RoomChanged -= OnChatChanged;
        SpireLounge.Chat.ChatSession.RoomChanged += OnChatChanged;
        // #199: the wait's buttons here follow it; a room that opened meanwhile has the focus when the list comes.
        WaitSession.Changed -= OnWaitChanged;
        WaitSession.Changed += OnWaitChanged;
        WaitCrowd.Changed -= OnWaitPeopleChanged;
        WaitCrowd.Changed += OnWaitPeopleChanged;
        OnWaitChanged();
        OnWaitPeopleChanged();
        _onTop = this;
        if (WaitSession.Open is { Count: > 0 } open) _goToRoom = open[0].Room.LobbyId;
        // Back from a room joined with matched mods: offer to go back to the player's own (design doc §6.4-6) — not on the way into another (#199).
        SpireLounge.Sync.SyncResume.OfferRevert(SpireLounge.Sync.SyncResume.RevertContext.Lounge);
    }

    protected override void OnSubmenuHidden()
    {
        base.OnSubmenuHidden();
        _timer.Stop();
        _unbindQuickHotkey?.Invoke();
        _unbindQuickHotkey = null;
        _unbindPageHotkeys?.Invoke(); // #116
        _unbindPageHotkeys = null;
        if (_pageKeysTarget == this) _pageKeysTarget = null;
        BlockListStore.Changed -= OnBlocksChanged;
        SpireLounge.Chat.ChatSession.RoomChanged -= OnChatChanged;
        WaitSession.Changed -= OnWaitChanged;
        WaitCrowd.Changed -= OnWaitPeopleChanged;
        if (_onTop == this) _onTop = null;
        _goToRoom = 0;
        // Another screen is on top (joining, hosting): the detail's back button must not keep Esc / B.
        CloseDetail(restoreFocus: false);
        CloseCodeEntry(restoreFocus: false);
        CloseHiddenHosts(restoreFocus: false);
        CloseQuickJoin(restoreFocus: false);
        CloseFilter(restoreFocus: false); // #107
        CloseRecentPlayers(restoreFocus: false);
        // The room setup stays, with its choices, for when the player comes back from the mode choice (#36).
        _setup?.Deactivate();
    }

    /// <summary>Opening or closing a panel frees the button whose signal is running, so act after the signal returns.</summary>
    private static void Later(Action action) => Callable.From(action).CallDeferred();

    // ───────────────────────────── after a mod-sync restart (M3, #14) ─────────────────────────────

    /// <summary>
    /// Opens the detail of a room looked up by its lobby id (#155), with an optional note above the verdict. A room the list
    /// doesn't hold (code-only, or "friends' rooms only" hides it) is followed by its code instead.
    /// </summary>
    public void ShowRoom(RoomEntry entry, string? notice)
    {
        bool listed = ListedRoom(entry.Room.LobbyId) != null; // #107: also a room the search or the filter hides
        OpenDetail(entry, _rows.TryGetValue(entry.Room.LobbyId, out RoomRow? row) ? row : null, listed || entry.Room.Code.Length == 0 ? null : entry.Room.Code);
        _detail?.SetNotice(notice);
    }

    public Task JoinRoomAsync(ulong lobbyId) => JoinAsync(lobbyId);

    // ───────────────────────────── waiting for a room (#199) ─────────────────────────────

    /// <summary>
    /// The room to show when the next list comes: the one that opened while the player waited. 0 = none. That one list
    /// only, and not once the player left this screen: later they are doing something else.
    /// </summary>
    private ulong _goToRoom;

    /// <summary>[Quick Join] could not get in there a moment ago, so a wait doesn't announce it either.</summary>
    internal static bool FailedRecently(ulong lobbyId) => QuickFailures.IsRecentFailure(lobbyId, Time.GetTicksMsec() / 1000.0);

    /// <summary>[Join] on the notice: the list's own way in; a room that didn't let the player in is skipped for a while.</summary>
    public async Task JoinWaitedRoomAsync(ulong lobbyId)
    {
        if (await JoinAsync(lobbyId) == false) QuickFailures.Failed(lobbyId, Time.GetTicksMsec() / 1000.0);
    }

    /// <summary>The marker was pressed: the list, whatever window was over it, on the page and row of the best room that opened, if any.</summary>
    public void GoToWaitedRoom()
    {
        TypingIn()?.Unedit(); // the press ends it, wherever it was; typing again before the list comes keeps the list as it is
        if (View != LoungeView.List)
        {
            CloseWindows();
            _lastFocusedControl = null;
            ActiveScreenContext.Instance.Update();
        }
        if (WaitSession.Open is not { Count: > 0 } open) return;
        _goToRoom = open[0].Room.LobbyId;
        ShowWaitedRoom();
    }

    /// <returns>Whether the focus went to the room's row.</returns>
    private bool ShowWaitedRoom()
    {
        if (_goToRoom == 0 || !ListOnScreen || !IsVisibleInTree() || !_rows.TryGetValue(_goToRoom, out RoomRow? row)) return false;
        if (TypingIn() != null) return false; // the search box or the chat: the page and the focus stay
        ulong id = _goToRoom;
        _goToRoom = 0;
        ShowRoomPage(id);
        if (!row.Button.IsVisibleInTree()) return false; // the search or the filter hides it
        _lastFocusedControl = row.Button;
        if (NControllerManager.Instance?.IsUsingDirectionalNavigation != true) return false;
        row.Button.GrabFocus();
        return true;
    }

    /// <summary>The text field the player is typing in, here or in the chat; null when none.</summary>
    private LineEdit? TypingIn() => GetViewport()?.GuiGetFocusOwner() is LineEdit edit && edit.IsEditing() ? edit : null;

    /// <summary>[Wait for a Room] / [Stop Waiting] under "No open rooms": any room the list would show.</summary>
    private void ToggleWait()
    {
        if (WaitSession.Request != null) WaitSession.Stop();
        else WaitSession.Start(new WaitRequest(MatchConditions.Any, FromList: true));
    }

    /// <summary>[Wait for a Room] / [Stop Waiting] after [Find] found nothing: rooms [Quick Join] would take.</summary>
    private void ToggleQuickWait(MatchConditions conditions)
    {
        RememberConditions(conditions);
        if (WaitSession.Request is { FromList: false } r && r.Conditions.Equals(conditions)) WaitSession.Stop();
        else WaitSession.Start(new WaitRequest(conditions));
        CloseQuickJoin(restoreFocus: true);
    }

    private static NLoungeSubmenu? _onTop;

    /// <summary>The player sees here how many others wait: no notice about them.</summary>
    internal static bool ShowsMoreWaiting => _onTop is { } l && GodotObject.IsInstanceValid(l) && l.IsVisibleInTree() && (l._setup != null || l._waitPeople.IsVisibleInTree());

    /// <summary>
    /// What "No open rooms" has under it: [Wait for a Room]; while others wait, their number and [Host a Room] too.
    /// To someone who waits it is the number of those a room of theirs would interest.
    /// </summary>
    private void ShowWaiting()
    {
        bool empty = _lastView is { Rows.Count: 0 } && !_lastViewFriendsOnly;
        bool waiting = WaitSession.Request != null;
        int count = waiting ? WaitCrowd.Matching : WaitCrowd.Others;
        bool people = empty && count > 0;
        bool focusGoes = !people && _waitHostButton.HasFocus();
        UiKit.SetText(_waitLabel, LoungeText.Get(waiting ? "WAIT.stop" : "WAIT.start"));
        UiKit.SetPrimary(_waitButton, !waiting && !people); // the green one is what to do next
        UiKit.Place(_waitButton, 0.5f, 0.5f, 0.5f, 0.5f, people ? 12 : -180, 70, people ? 372 : 180, 134);
        _waitButton.Visible = empty;
        _waitHostButton.Visible = _waitPeople.Visible = people;
        _message.OffsetBottom = people ? -140 : -40; // centred: 50 px up, the number takes its place
        if (people) UiKit.SetText(_waitPeople, LoungeText.Format(waiting ? "WAIT.more" : "WAIT.people", ("count", count)));
        if (focusGoes && _waitButton.IsVisibleInTree()) _waitButton.GrabFocus();
    }

    private void OnWaitPeopleChanged()
    {
        try
        {
            if (!GodotObject.IsInstanceValid(this)) return;
            ShowWaiting();
            ShowStatus();
            _quickPanel?.ShowCount();
            _setup?.ShowPeople();
        }
        catch (Exception e)
        {
            LoungeLog.Error("waiting: the Lounge could not show the numbers: " + e);
        }
    }

    /// <summary>
    /// [Host a Room] where the others who wait are shown, also on the notice: the setup, filled from what this player waits
    /// for. Without conditions it starts as a first room, not as the last one (#205): the number beside the button counts
    /// who would be told of such a room (<see cref="WaitHost"/>), and a last room for friends only would reach nobody. Like
    /// a room for conditions, it isn't remembered.
    /// </summary>
    public void HostForTheWaiting()
    {
        LoungeLog.Info("host a room pressed, for the people who wait");
        if (IsVisibleInTree() && !MayHost()) return; // not on screen, or open already: OpenSetup says so (#222)
        if (WaitSession.Request is { FromList: false } r) OpenSetup(() => HostingPreset(r.Conditions));
        else OpenSetup(() => (new RoomSetup(RoomVisibility.Lounge, "", null), null));
    }

    private void OnWaitChanged()
    {
        try
        {
            if (!GodotObject.IsInstanceValid(this)) return;
            ShowWaiting();
            _quickPanel?.WaitChanged();
            // The marker's ✕ is in the corner left of the bottom buttons: the pad goes there from [Join with Code].
            if (WaitView.StopButton is { } stop && stop.IsInsideTree() && _codeButton.IsInsideTree())
            {
                _codeButton.FocusNeighborLeft = _codeButton.GetPathTo(stop);
                stop.FocusNeighborRight = stop.FocusNeighborTop = stop.GetPathTo(_codeButton);
            }
            else
            {
                if (!_codeButton.FocusNeighborLeft.IsEmpty && _codeButton.IsVisibleInTree()
                    && NControllerManager.Instance?.IsUsingDirectionalNavigation == true && GetViewport()?.GuiGetFocusOwner() is not { Visible: true })
                {
                    _codeButton.GrabFocus(); // the focus was on ✕, which is gone
                }
                _codeButton.FocusNeighborLeft = new NodePath("");
            }
        }
        catch (Exception e)
        {
            LoungeLog.Error("waiting: the Lounge could not follow: " + e);
        }
    }

    // ───────────────────────────── room list ─────────────────────────────

    private void Refresh(bool manual)
    {
        if (_fetching) return;
        if (manual && (DateTime.UtcNow - _lastFetch).TotalSeconds < ManualRefreshMinSeconds) return;
        LoungeTasks.Run(RefreshAsync(), "room list refresh");
    }

    /// <summary>The filter changed: the list follows at once (or right after a fetch that is still running).</summary>
    private void OnFriendsFilterToggled()
    {
        try
        {
            LoungeSettings.Current.FriendsRoomsOnly = _friendsTickbox.IsTicked;
            LoungeSettings.Current.Save();
            LoungeLog.Info("friends' rooms only: " + (_friendsTickbox.IsTicked ? "on" : "off"));
            // #116: another list, from its first page — shown at once (the old "3 / 6" stayed until the
            // fetch came back, and RB meanwhile went to "2 / 6"), and again when the fetch brings the new list.
            _pager.Reset();
            ApplyPage();
            _firstPageOnFetch = true;
            if (_fetching) _refetchWhenDone = true;
            else Refresh(manual: false);
        }
        catch (Exception e)
        {
            LoungeLog.Error("friends filter failed: " + e);
        }
    }

    private async Task RefreshAsync()
    {
        _fetching = true;
        _refetchWhenDone = false;
        _lastFetch = DateTime.UtcNow;
        if (_rows.Count == 0) ShowMessage(LoungeText.Get("LIST.loading"));
        try
        {
            bool friendsOnly = FriendsRoomsOnly; // the tickbox can change before Steam answers: the list is what was asked for
            RoomListView view = await LoungeDirectory.FetchAsync(friendsOnly);
            if (!GodotObject.IsInstanceValid(this)) return;
            Apply(view, friendsOnly);
        }
        catch (Exception e)
        {
            LoungeLog.Warn("room list failed: " + e.Message);
            _firstPageOnFetch = false; // #116: page 1 already shows; a later refresh keeps the page as usual
            if (!GodotObject.IsInstanceValid(this)) return;
            if (_rows.Count == 0) ShowMessage(LoungeText.Get("LIST.error"));
            SetStatus(new[] { BranchText.Mine, LoungeText.Get("LIST.error") });
        }
        finally
        {
            _fetching = false;
        }
        if (_refetchWhenDone && GodotObject.IsInstanceValid(this) && IsVisibleInTree()) Refresh(manual: false);
    }

    private void Apply(RoomListView view, bool friendsOnly)
    {
        // A host hidden while this fetch was running (#26) is dropped now; the next fetch counts them.
        BlockList hidden = BlockListStore.Current;
        if (view.Rows.Any(e => e.Check.Verdict != JoinVerdict.Mine && hidden.IsBlocked(e.Room.HostSteamId)))
        {
            view = view with { Rows = view.Rows.Where(e => e.Check.Verdict == JoinVerdict.Mine || !hidden.IsBlocked(e.Room.HostSteamId)).ToList() };
        }
        UpdateHiddenButton();
        _lastView = view;
        _lastViewFriendsOnly = friendsOnly;
        _quickPanel?.ShowCount(); // #25: "N rooms match" follows the list
        if (!friendsOnly) WaitSession.ListShown(view.Rows); // #199: a list on screen is a look for the wait too
        WaitCrowd.ListRead(); // and the time to ask how many wait
        bool firstPage = _firstPageOnFetch; // #116: a refresh keeps the page; "friends' rooms only" starts from page 1
        _firstPageOnFetch = false;
        ShowRows(firstPage);
        _goToRoom = 0; // this was the list it waited for
    }

    /// <summary>
    /// The list's rows on screen (#107): the last list (<see cref="_lastView"/>) after the search box and [Filter], and
    /// the status line. Called after each fetch, and when the search or the filter changes (no fetch: the same list).
    /// Quick Join, the detail and "recent players" keep using the whole list.
    /// #116: then cut into pages — <paramref name="firstPage"/> for a new search, filter or "friends' rooms only", else
    /// the same page (the last one when there are fewer now).
    /// </summary>
    private void ShowRows(bool firstPage = false)
    {
        if (_lastView is not { } view) return;
        bool friendsOnly = _lastViewFriendsOnly;
        int focusSlot = FocusedRowSlot(); // #116: where on its page the focused row was, before the rows change
        _shown = RoomFilters.Apply(view.Rows, _search, ListFilter, RoomRow.HostName);
        IReadOnlyList<RoomEntry> rows = _shown.Rows;
        ShowStatus();
        _filterPanel?.ShowCount(); // #107: "N rooms shown" follows the list

        // Keep rows (and the focused one) across refreshes; only add, remove and reorder.
        Control? focused = GetViewport()?.GuiGetFocusOwner();
        bool focusInList = focused != null && (_rows.Values.Any(r => r.Button == focused) || focused == _filterResetButton
            || focused == _waitButton || focused == _waitHostButton // #199
            || focused == _pagerBar.Previous || focused == _pagerBar.Next); // #116: the arrows go when one page is left

        var keep = new HashSet<ulong>(rows.Select(e => e.Room.LobbyId));
        foreach (ulong gone in _rows.Keys.Where(id => !keep.Contains(id)).ToList())
        {
            RoomRow row = _rows[gone];
            _rows.Remove(gone);
            if (_lastFocusedControl == row.Button) _lastFocusedControl = null; // never restore focus to a freed row
            _list.RemoveChild(row.Button);
            row.Button.QueueFree();
        }

        bool added = false;
        for (int i = 0; i < rows.Count; i++)
        {
            RoomEntry entry = rows[i];
            if (_rows.TryGetValue(entry.Room.LobbyId, out RoomRow? row))
            {
                row.Update(entry);
            }
            else
            {
                row = new RoomRow(entry, OnRowPressed);
                _rows[entry.Room.LobbyId] = row;
                _list.AddChild(row.Button);
                added = true;
            }
            _list.MoveChild(row.Button, i);
        }

        // #116: only this page's rows show (a row on another page keeps its node, hidden).
        if (firstPage) _pager.Reset();
        UpdatePerPage();
        _pager.SetRows(rows.Count);
        ApplyPage();
        bool refocused = KeepFocusSlot(focusSlot, focused, rows, firstPage);

        if (view.Rows.Count == 0) ShowMessage(LoungeText.Get(friendsOnly ? "LIST.emptyFriends" : "LIST.empty"));
        else if (rows.Count == 0) ShowMessage(LoungeText.Get("LIST.noMatch")); // #107: the search or the filter left nothing
        else ShowMessage(null);
        _filterResetButton.Visible = view.Rows.Count > 0 && rows.Count == 0;
        ShowWaiting(); // #199
        if (ShowWaitedRoom()) refocused = true; // #199

        if (_detail != null && _detailCode != null)
        {
            // A room found by its code may be unlisted: the detail follows the code, not the list.
            LoungeTasks.Run(RefreshCodeDetailAsync(_detail, _detailCode), "code detail refresh");
            return;
        }
        if (_detail != null)
        {
            // The open detail follows the list: new verdicts (someone left, the host changed mods) or "no longer listed".
            // #107: the whole list — a room the search or the filter hides now is still listed.
            if (ListedRoom(_detail.LobbyId) is { } listed) _detail.Update(listed);
            else _detail.MarkGone();
            // Join may have disappeared (the room filled up) while it had focus.
            if (IsVisibleInTree() && (focused == null || !GodotObject.IsInstanceValid(focused) || !focused.IsVisibleInTree()))
            {
                ActiveScreenContext.Instance.FocusOnDefaultControl();
            }
            return;
        }

        // A controller user whose row vanished (or who had nothing to focus yet) gets a sensible focus again.
        bool focusLost = focusInList && (focused == null || !GodotObject.IsInstanceValid(focused) || !focused.IsInsideTree() || !focused.IsVisibleInTree());
        if (!refocused && (focusLost || (added && focused == null)) && IsVisibleInTree())
        {
            _lastFocusedControl = null;
            ActiveScreenContext.Instance.Update();
        }
    }

    /// <summary>A room in the whole list (blocked hosts out), whether or not the search and the filter show it (#107).</summary>
    private RoomEntry? ListedRoom(ulong lobbyId) => _lastView?.Rows.FirstOrDefault(e => e.Room.LobbyId == lobbyId);

    // ───────────────────────────── pages (#116) ─────────────────────────────

    /// <summary>
    /// Rows per page from the list area's height (rows are <see cref="RoomRow.Height"/> tall, <see cref="RowSeparation"/> apart).
    /// Called after a fetch, a search or a filter, and when the area changes size.
    /// </summary>
    /// <returns>Whether the rows per page changed.</returns>
    private bool UpdatePerPage()
    {
        // A row is always RoomRow.Height tall: its cells are anchored inside the button, not laid out by a container, so
        // a taller font clips in the row instead of growing it (#116: measuring the rows measured 96 again).
        float area = _scroll.Size.Y;
        if (area <= 0) return _pager.SetPerPage(PerPageBeforeLayout);
        return _pager.SetPerPage(RoomPager.RowsThatFit(area, RoomRow.Height, RowSeparation));
    }

    /// <summary>Another resolution or aspect (#96, 16:10): as many rows a page as fit now, the first one still in view.</summary>
    private void OnListAreaResized()
    {
        try
        {
            if (!GodotObject.IsInstanceValid(_scroll) || !UpdatePerPage()) return;
            ApplyPage();
        }
        catch (Exception e)
        {
            LoungeLog.Warn("lounge pages after a resize: " + e.Message);
        }
    }

    /// <summary>Shows this page's rows and hides the others (their nodes stay for the next page or fetch); the page line follows.</summary>
    private void ApplyPage()
    {
        IReadOnlyList<RoomEntry> rows = _shown?.Rows ?? Array.Empty<RoomEntry>();
        for (int i = 0; i < rows.Count; i++)
        {
            if (!_rows.TryGetValue(rows[i].Room.LobbyId, out RoomRow? row)) continue;
            bool on = _pager.IsOn(i);
            row.Button.Visible = on;
            if (!on && _lastFocusedControl == row.Button) _lastFocusedControl = null; // never restore focus to a hidden row
        }
        UpdatePagerBar();
    }

    /// <summary>"◀ 2 / 3 ▶" only with the list on screen and more than one page; the status line gives it room meanwhile.</summary>
    private void UpdatePagerBar()
    {
        bool shown = _pager.Shown && _listPanel.Visible;
        _pagerBar.Root.Visible = shown;
        _pagerBar.Show(_pager.Label, canGoBack: !_pager.IsFirst, canGoOn: !_pager.IsLast);
        // The LB glyph left of ◀ (RoomPagerBar.GlyphReach), and a gap.
        float right = shown ? PagerCenter - RoomPagerBar.Width / 2 - RoomPagerBar.GlyphReach - 6 : StatusRight;
        if (!Mathf.IsEqualApprox(_status.OffsetRight, right))
        {
            _status.OffsetRight = right;
            ArrangeStatus();
        }

        // #116: the pad reaches the arrows from the buttons below too ([Join with Code] · [Quick Join] up to
        // ◀, [Host a Room] up to ▶); with no arrows the game finds the neighbour itself again.
        SetUp(_codeButton, shown ? _pagerBar.Previous : null);
        SetUp(_quickButton, shown ? _pagerBar.Previous : null);
        SetUp(_createButton, shown ? _pagerBar.Next : null);
    }

    /// <summary>The status line of the last list: "Beta v0.115.0 · Rooms: 3 · Waiting: 2 · 5 Stable rooms hidden" (#161).</summary>
    private void ShowStatus()
    {
        if (_lastView is not { } view || _shown is not { } shown) return;
        var status = new List<string> { BranchText.Mine };
        status.Add(LoungeText.Format(_lastViewFriendsOnly ? "LIST.countFriends" : "LIST.count", ("count", view.Rows.Count)));
        if (!_search.IsEmpty || !ListFilter.IsNone) status.Add(LoungeText.Format("LIST.shown", ("count", shown.Rows.Count))); // #107: "Rooms: 12 · 4 shown"
        if (WaitCrowd.Others > 0) status.Add(LoungeText.Format("WAIT.people", ("count", WaitCrowd.Everyone))); // #199
        if (view.HiddenNotFriend > 0) status.Add(LoungeText.Format("LIST.hiddenNotFriend", ("count", view.HiddenNotFriend)));
        if (view.HiddenOtherVersion > 0) status.Add(BranchText.Hidden(view.HiddenVersionBranch, view.HiddenOtherVersion));
        if (view.HiddenByPlayer > 0) status.Add(LoungeText.Format("LIST.hiddenHosts", ("count", view.HiddenByPlayer)));
        SetStatus(status);
    }

    private void SetStatus(IReadOnlyList<string> parts)
    {
        _statusParts = parts;
        ArrangeStatus();
    }

    /// <summary>#161: the status line on one line, or on two where a long language (or the page line beside it) leaves too little room.</summary>
    private void ArrangeStatus()
    {
        string text = StatusLine.Arrange(_statusParts, line => StatusWidth(line, StatusOneLineSize), StatusRoom);
        // Wrapped only for the two lines: UiKit.FitText then shrinks them to the box's height, and one line to its width.
        _status.AutowrapMode = text.Contains('\n') ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off;
        if (_status.Text != text) UiKit.SetText(_status, text);
    }

    private float StatusRoom => _status.OffsetRight - _status.OffsetLeft - _status.GetThemeConstant("outline_size");

    private float StatusWidth(string line, int size) =>
        _status.GetThemeFont("font") is { } font ? font.GetStringSize(line, HorizontalAlignment.Left, -1, size).X : 0;

    private static void SetUp(Control from, Control? to)
    {
        NodePath path = to != null ? from.GetPathTo(to) : new NodePath();
        if (from.FocusNeighborTop != path) from.FocusNeighborTop = path;
    }

    /// <summary>
    /// The next or the previous page. From LB / RB / PageUp / PageDown (<paramref name="fromHotkey"/>), or when the focus
    /// was on a row of the page that went, the focus goes to the new page's first row; an arrow pressed keeps it, so
    /// pressing again goes on.
    /// </summary>
    private void TurnPage(int delta, bool fromHotkey)
    {
        try
        {
            if (!GodotObject.IsInstanceValid(this) || !_listPanel.Visible) return;
            Control? focused = GetViewport()?.GuiGetFocusOwner();
            bool rowFocused = focused != null && _rows.Values.Any(r => r.Button == focused);
            if (!(delta > 0 ? _pager.Next() : _pager.Previous())) return;
            ApplyPage();
            LoungeLog.Info($"lounge page {_pager.Label}");
            if (!(fromHotkey || rowFocused) || !IsVisibleInTree()) return;
            _lastFocusedControl = null;
            ActiveScreenContext.Instance.Update();
            ActiveScreenContext.Instance.FocusOnDefaultControl(); // the first row on screen (InitialFocusedControl)
        }
        catch (Exception e)
        {
            LoungeLog.Error("lounge page turn failed: " + e);
        }
    }

    /// <summary>LB / RB: only on the list itself (not behind a window or a popup, which keep their own keys).</summary>
    private void OnPageHotkey(int delta)
    {
        if (!PageKeysReach()) return;
        TurnPage(delta, fromHotkey: true);
    }

    /// <summary>
    /// Whether LB / RB / PageUp / PageDown are the list's now: the list on top (no window over it, no popup) and the
    /// player not in something of the Lounge's that floats over it — the chat window (under <c>NGame</c>, not this
    /// screen), its settings, a name menu, the character list (#116: RB on [Chat] turned the list behind it
    /// and took the focus out of the chat). A focus outside this screen means the player is elsewhere.
    /// </summary>
    private bool PageKeysReach()
    {
        if (!IsVisibleInTree() || NModalContainer.Instance?.OpenModal != null || View != LoungeView.List) return false;
        if (PlayerMenu.IsOpen || ChatSettingsPanel.IsOpen || CharacterPickerWindow.IsOpen || ListPickerWindow.IsOpen) return false;
        return GetViewport()?.GuiGetFocusOwner() is not { } focus || IsAncestorOf(focus);
    }

    /// <summary>
    /// Patch #11: PageUp / PageDown on the list turn its page. Not while typing in a text field (the game's own rule for
    /// its hotkeys), not behind a window or a popup.
    /// </summary>
    /// <returns>Whether the key was taken.</returns>
    internal static bool TakePageKey(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } key) return false;
        int delta = key.Keycode switch
        {
            Key.Pagedown => +1,
            Key.Pageup => -1,
            _ => 0,
        };
        if (delta == 0 || _pageKeysTarget is not { } lounge || !GodotObject.IsInstanceValid(lounge)) return false;
        if (lounge.GetViewport()?.GuiGetFocusOwner() is LineEdit edit && edit.IsEditing()) return false;
        if (!lounge.PageKeysReach()) return false;
        lounge.TurnPage(delta, fromHotkey: true);
        return true;
    }

    /// <summary>Where on the page (0 = its first row) the focused row is, or -1 when no row of this page has the focus.</summary>
    private int FocusedRowSlot()
    {
        if (_shown == null || GetViewport()?.GuiGetFocusOwner() is not { } focus) return -1;
        for (int i = _pager.Start; i < _pager.Start + _pager.Length && i < _shown.Rows.Count; i++)
        {
            if (_rows.TryGetValue(_shown.Rows[i].Room.LobbyId, out RoomRow? row) && row.Button == focus) return i - _pager.Start;
        }
        return -1;
    }

    /// <summary>
    /// #116: a fetch sorted the focused row onto another page (a ping moving across a page's edge) or
    /// took it away: the focus stays at the same place on the page, not back at its first row every ten seconds.
    /// Not after a new search or filter (page 1: its first row, as before).
    /// </summary>
    /// <returns>Whether the focus was moved here.</returns>
    private bool KeepFocusSlot(int slot, Control? was, IReadOnlyList<RoomEntry> rows, bool firstPage)
    {
        if (slot < 0 || firstPage || was == null || _pager.Length == 0 || !IsVisibleInTree()) return false;
        if (GodotObject.IsInstanceValid(was) && was.IsInsideTree() && was.IsVisibleInTree()) return false; // still on screen
        int index = _pager.Start + Math.Min(slot, _pager.Length - 1);
        if (index >= rows.Count || !_rows.TryGetValue(rows[index].Room.LobbyId, out RoomRow? row) || !row.Button.IsVisibleInTree()) return false;
        row.Button.GrabFocus();
        return true;
    }

    /// <summary>
    /// The page with this room's row on it, as a player turning pages to it (the kit: a step that presses a row on
    /// another page). False when the row is not on screen at all (the search or the filter hides it) or already shows.
    /// </summary>
    internal bool ShowRoomPage(ulong lobbyId)
    {
        if (_shown == null || !ListOnScreen) return false;
        for (int i = 0; i < _shown.Rows.Count; i++)
        {
            if (_shown.Rows[i].Room.LobbyId != lobbyId) continue;
            if (!_pager.ShowRow(i)) return false;
            ApplyPage();
            return true;
        }
        return false;
    }

    /// <summary>
    /// The row's button to give the focus back to (from its detail, a join that came back): on another page now, that
    /// page shows, so the focus never lands on a hidden row.
    /// </summary>
    private Control? RowFocus(RoomRow? row)
    {
        if (row == null || !_rows.ContainsValue(row) || !GodotObject.IsInstanceValid(row.Button)) return null;
        if (!row.Button.Visible && _shown != null)
        {
            int index = -1;
            for (int i = 0; i < _shown.Rows.Count; i++)
            {
                if (_shown.Rows[i].Room.LobbyId != row.LobbyId) continue;
                index = i;
                break;
            }
            if (_pager.ShowRow(index)) ApplyPage();
        }
        return row.Button.Visible ? row.Button : null;
    }

    // ───────────────────────────── search and filter (#107) ─────────────────────────────

    /// <summary>Typing narrows the list at once, from the list already fetched (no Steam search).</summary>
    private void OnSearchChanged(string text)
    {
        try
        {
            RoomSearch search = RoomSearch.Parse(text);
            if (search.Text == _search.Text) return;
            _search = search;
            ShowRows(firstPage: true); // #116: a new search starts from page 1
        }
        catch (Exception e)
        {
            LoungeLog.Error("lounge search failed: " + e);
        }
    }

    /// <summary>
    /// Esc (B) while typing with text in the box clears it and keeps typing; on an empty box the game's line edit stops
    /// typing as usual, and the next Esc leaves the screen.
    /// </summary>
    private void OnSearchInput(InputEvent e)
    {
        if (!e.IsActionPressed(MegaInput.cancel) || e.IsEcho()) return;
        if (_searchField.Text.Length == 0 || !_searchField.IsEditing()) return;
        _searchField.AcceptEvent();
        SetSearch("");
    }

    /// <summary>The search box's text, as the player would type it (the kit's "lounge_filter" too).</summary>
    internal void SetSearch(string text)
    {
        _searchField.Text = text;
        OnSearchChanged(text); // setting Text doesn't send text_changed
    }

    private void UpdateFilterButton()
    {
        int n = ListFilter.ActiveCount;
        UiKit.SetText(_filterButtonLabel, n == 0 ? LoungeText.Get("LIST.filter") : LoungeText.Format("LIST.filterOn", ("count", n)));
    }

    /// <summary>The filter as the window would leave it (also the kit's "lounge_filter"): applied, remembered.</summary>
    internal void SetFilter(RoomFilter filter)
    {
        _filter = RoomFilters.Normalize(filter);
        RememberFilter();
        UpdateFilterButton();
        ShowRows(firstPage: true); // #116
        _filterPanel?.ShowCount();
    }

    private static void RememberFilter()
    {
        RoomFilter? saved = ListFilter.IsNone && !ListFilter.Conditions.IncludeModSync ? null : ListFilter;
        if (Equals(saved, LoungeSettings.Current.ListFilter)) return;
        LoungeSettings.Current.ListFilter = saved;
        LoungeSettings.Current.Save();
        LoungeLog.Info($"list filter: {ListFilter.ActiveCount} on");
    }

    /// <summary>[Clear Filters] under "No matching room": the search and the filter both.</summary>
    private void ClearSearchAndFilter()
    {
        try
        {
            SetSearch("");
            SetFilter(RoomFilter.None);
            if (!IsVisibleInTree()) return;
            _lastFocusedControl = null;
            ActiveScreenContext.Instance.Update();
            ActiveScreenContext.Instance.FocusOnDefaultControl();
        }
        catch (Exception e)
        {
            LoungeLog.Error("clear filters failed: " + e);
        }
    }

    /// <summary>[Filter]: Quick Join's window for the list; every change shows on the list at once.</summary>
    private void OpenFilter()
    {
        try
        {
            if (_filterPanel != null || !IsVisibleInTree()) return;
            CloseDetail(restoreFocus: false);
            CloseQuickJoin(restoreFocus: false);
            CloseCodeEntry(restoreFocus: false);
            CloseHiddenHosts(restoreFocus: false);
            CloseRecentPlayers(restoreFocus: false);
            _filterPanel = QuickJoinPanel.ForFilter(ListFilter,
                f => RoomFilters.Apply(_lastView?.Rows ?? Array.Empty<RoomEntry>(), _search, f, RoomRow.HostName).Rows.Count,
                OnFilterChanged, () => CloseFilter(restoreFocus: true), ResetFilterWindow);
            SetListVisible(false);
            AddChild(_filterPanel.Root);
            MoveChild(_loadingOverlay, -1);
            _filterPanel.Activate();
            _lastFocusedControl = null;
            ActiveScreenContext.Instance.Update();
            ActiveScreenContext.Instance.FocusOnDefaultControl();
        }
        catch (Exception e)
        {
            LoungeLog.Error("could not open the filter: " + e);
        }
    }

    private void OnFilterChanged(RoomFilter filter)
    {
        _filter = RoomFilters.Normalize(filter);
        UpdateFilterButton();
        ShowRows(firstPage: true); // #116
    }

    /// <summary>[Reset] in the filter window: no filter, and the window again from nothing (the search box stays).</summary>
    private void ResetFilterWindow()
    {
        if (_filterPanel == null) return;
        CloseFilter(restoreFocus: false);
        SetFilter(RoomFilter.None);
        OpenFilter();
    }

    private void CloseFilter(bool restoreFocus)
    {
        if (_filterPanel == null) return;
        QuickJoinPanel panel = _filterPanel;
        _filterPanel = null;
        RememberFilter();
        panel.Deactivate();
        if (GodotObject.IsInstanceValid(panel.Root))
        {
            RemoveChild(panel.Root);
            panel.Root.QueueFree();
        }
        if (_detail == null && _codeEntry == null && _setup == null && _hiddenPanel == null && _recentPanel == null && _quickPanel == null) SetListVisible(true);
        if (!restoreFocus || !IsVisibleInTree()) return;
        _lastFocusedControl = _filterButton;
        ActiveScreenContext.Instance.Update();
        ActiveScreenContext.Instance.FocusOnDefaultControl();
    }

    private void ShowMessage(string? text)
    {
        _message.Visible = text != null;
        if (text != null) UiKit.SetText(_message, text);
    }

    // ───────────────────────────── room detail ─────────────────────────────

    private void OnRowPressed(RoomRow row)
    {
        try
        {
            if (row.Entry.Check.Verdict == JoinVerdict.Mine)
            {
                UiKit.Popup(LoungeText.Get("POPUP.mine.title"), LoungeText.Get("POPUP.mine"));
                return;
            }
            OpenDetail(row.Entry, row, code: null);
        }
        catch (Exception ex)
        {
            LoungeLog.Error("room press failed: " + ex);
        }
    }

    /// <summary>Puts the room's detail where the list panel is (every room has a detail).</summary>
    /// <param name="row">The row pressed, or null for a room found by <paramref name="code"/>.</param>
    private void OpenDetail(RoomEntry entry, RoomRow? row, string? code)
    {
        CloseWindows(); // e.g. a join resumed after a restart, a room that opened while waiting (#199)
        _detailOpenedFrom = row;
        _detailCode = code;
        _detail = new RoomDetail(entry, OnDetailJoin, () => CloseDetail(restoreFocus: true), OnHideHost, OnShowHost);
        SetListVisible(false);
        AddChild(_detail.Root);
        MoveChild(_loadingOverlay, -1);
        _detail.Activate();
        _lastFocusedControl = null;
        ActiveScreenContext.Instance.Update();
        ActiveScreenContext.Instance.FocusOnDefaultControl();
    }

    /// <summary>Closes every window that can be over the list; the focus is the caller's.</summary>
    private void CloseWindows()
    {
        CloseSetup(restoreFocus: false);
        CloseDetail(restoreFocus: false);
        CloseQuickJoin(restoreFocus: false);
        CloseFilter(restoreFocus: false); // #107
        CloseHiddenHosts(restoreFocus: false);
        CloseRecentPlayers(restoreFocus: false);
        CloseCodeEntry(restoreFocus: false);
        CloseSettings();
    }

    private void CloseDetail(bool restoreFocus)
    {
        if (_detail == null) return;
        RoomDetail detail = _detail;
        _detail = null;
        detail.Deactivate();
        if (GodotObject.IsInstanceValid(detail.Root))
        {
            RemoveChild(detail.Root);
            detail.Root.QueueFree();
        }
        SetListVisible(true);

        RoomRow? from = _detailOpenedFrom;
        bool fromCode = _detailCode != null;
        _detailOpenedFrom = null;
        _detailCode = null;
        if (!restoreFocus || !IsVisibleInTree()) return;
        // #116: a room that moved to another page while its detail was open brings its page with it.
        _lastFocusedControl = RowFocus(from) ?? (fromCode ? _codeButton : null);
        ActiveScreenContext.Instance.Update();
        ActiveScreenContext.Instance.FocusOnDefaultControl();
    }

    private void SetListVisible(bool visible)
    {
        _listPanel.Visible = visible;
        _createButton.Visible = visible;
        _refreshButton.Visible = visible;
        _codeButton.Visible = visible;
        _quickButton.Visible = visible;
        _myModsButton.Visible = visible;
        _settingsButton.Visible = visible;
        _friendsTickbox.Visible = visible;
        _searchField.Visible = visible; // #107
        _filterButton.Visible = visible;
        // #107: the status line sits under the list panel now, where the windows that replace the list reach too.
        _status.Visible = visible;
        UpdateHiddenButton();
        UpdatePagerBar(); // #116
    }

    // ───────────────────────────── blocked people (#26, #64) ─────────────────────────────

    /// <summary>
    /// "Blocked People (N)" and "Recent Players (N)" (#27) under the list: each only while the list shows and its list
    /// has someone. "Recent Players" sits left of "Blocked People", or in its place when that one is not shown.
    /// </summary>
    private void UpdateHiddenButton()
    {
        // #72: people blocked only on Steam are in the window too (read-only), so they count.
        int count = BlockListStore.Current.Count + LoungeDirectory.SteamBlockedIds().Count(id => !BlockListStore.Current.IsBlocked(id));
        UiKit.SetText(_hiddenButtonLabel, LoungeText.Format("LIST.hiddenButton", ("count", count)));
        _hiddenButton.Visible = _listPanel.Visible && count > 0;

        int recent = RecentPlayerStore.Visible().Count;
        UiKit.SetText(_recentButtonLabel, LoungeText.Format("LIST.recentButton", ("count", recent)));
        _recentButton.Visible = _listPanel.Visible && recent > 0;
        int right = _hiddenButton.Visible ? PanelHalfWidth - 320 : PanelHalfWidth;
        UiKit.Place(_recentButton, 0.5f, 0.5f, 0.5f, 0.5f, right - 300, 316, right, 364);
    }

    /// <summary>[This Session] / [Always] in a room's detail: the host's rooms leave the list at once.</summary>
    private void OnHideHost(RoomEntry entry, BlockScope scope)
    {
        try
        {
            ulong host = entry.Room.HostSteamId;
            BlockListStore.Block(host, scope, BlockSource.RoomDetail, new PersonTag(host, entry.Room.HostLanguage, entry.Room.HostCountry)); // #77
            CloseDetail(restoreFocus: false);
            // #107 (review): out of the whole list too, not only the rows on screen — the search box and the filter
            // build the rows again from it, and the next fetch is seconds away. Then the rows, the message and
            // [Clear Filters] follow as after a fetch.
            if (_lastView is { } view && view.Rows.Any(e => e.Room.HostSteamId == host && e.Check.Verdict != JoinVerdict.Mine))
            {
                _lastView = view with { Rows = view.Rows.Where(e => e.Room.HostSteamId != host || e.Check.Verdict == JoinVerdict.Mine).ToList() };
            }
            ShowRows();
            UpdateHiddenButton();
            RefreshSoon();
            if (IsVisibleInTree())
            {
                _lastFocusedControl = null;
                ActiveScreenContext.Instance.Update();
                ActiveScreenContext.Instance.FocusOnDefaultControl();
            }
        }
        catch (Exception e)
        {
            LoungeLog.Error("block host failed: " + e);
        }
    }

    /// <summary>#72: someone was blocked or unblocked somewhere else (a name menu): the button and the list follow.</summary>
    private void OnBlocksChanged()
    {
        try
        {
            if (!IsInstanceValid(this) || !IsInsideTree()) return;
            UpdateHiddenButton();
            RefreshSoon();
        }
        catch (Exception e)
        {
            LoungeLog.Warn("lounge list after a block change: " + e.Message);
        }
    }

    /// <summary>#85: the chat's tabs changed (an ask conversation began or ended): the detail's [Ask the Host] follows.</summary>
    private void OnChatChanged()
    {
        try
        {
            if (!IsInstanceValid(this) || !IsInsideTree()) return;
            _detail?.RefreshAskButton();
        }
        catch (Exception e)
        {
            LoungeLog.Warn("lounge detail after a chat change: " + e.Message);
        }
    }

    /// <summary>[Unblock] in the detail of a blocked host room found by code.</summary>
    private void OnShowHost(RoomEntry entry)
    {
        try
        {
            BlockListStore.Unblock(entry.Room.HostSteamId);
            UpdateHiddenButton();
            RefreshSoon();
        }
        catch (Exception e)
        {
            LoungeLog.Error("show host failed: " + e);
        }
    }

    /// <summary>The list follows a change at once, or right after a fetch that is still running.</summary>
    private void RefreshSoon()
    {
        if (_fetching) _refetchWhenDone = true;
        else Refresh(manual: false);
    }

    // ───────────────────────────── settings (#77) ─────────────────────────────

    /// <summary>The Lounge settings over the list, on a shade that keeps clicks off the list until it is closed.</summary>
    private void OpenSettings()
    {
        try
        {
            if (_settingsShade != null || !IsVisibleInTree()) return;
            var shade = new ColorRect { Name = "SpireLoungeSettingsShade", Color = new Color(0, 0, 0, 0.55f), MouseFilter = Control.MouseFilterEnum.Stop };
            shade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            var panel = new ChatSettingsPanel(() => Later(CloseSettings));
            shade.AddChild(panel.Root);
            _settingsShade = shade;
            AddChild(shade);
            // #96 (test-043 run 2 D7: the arrows left the panel for the list behind it): only the panel takes the focus.
            FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;
            shade.FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Enabled;
            MoveChild(_loadingOverlay, -1);
        }
        catch (Exception e)
        {
            LoungeLog.Error("could not open the settings: " + e);
        }
    }

    private void CloseSettings()
    {
        if (_settingsShade == null) return;
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Inherited; // #96
        Control shade = _settingsShade;
        _settingsShade = null;
        if (GodotObject.IsInstanceValid(shade))
        {
            RemoveChild(shade);
            shade.QueueFree();
        }
        Refresh(manual: false); // the host tags in the list follow a changed language or country at the next read
    }

    private void OpenHiddenHosts()
    {
        try
        {
            if (_hiddenPanel != null || !IsVisibleInTree()) return;
            CloseDetail(restoreFocus: false);
            CloseQuickJoin(restoreFocus: false);
            CloseFilter(restoreFocus: false); // #107
            CloseCodeEntry(restoreFocus: false);
            CloseRecentPlayers(restoreFocus: false);
            _hiddenPanel = new BlockedPeoplePanel(OnHiddenHostShown, () => CloseHiddenHosts(restoreFocus: true));
            SetListVisible(false);
            AddChild(_hiddenPanel.Root);
            MoveChild(_loadingOverlay, -1);
            _hiddenPanel.Activate();
            _lastFocusedControl = null;
            ActiveScreenContext.Instance.Update();
            ActiveScreenContext.Instance.FocusOnDefaultControl();
        }
        catch (Exception e)
        {
            LoungeLog.Error("could not open blocked people: " + e);
        }
    }

    private void OnHiddenHostShown(ulong steamId)
    {
        BlockListStore.Unblock(steamId);
        RefreshSoon();
    }

    private void CloseHiddenHosts(bool restoreFocus)
    {
        if (_hiddenPanel == null) return;
        BlockedPeoplePanel panel = _hiddenPanel;
        _hiddenPanel = null;
        panel.Deactivate();
        if (GodotObject.IsInstanceValid(panel.Root))
        {
            RemoveChild(panel.Root);
            panel.Root.QueueFree();
        }
        if (_detail == null && _codeEntry == null && _setup == null && _recentPanel == null) SetListVisible(true);
        UpdateHiddenButton();
        if (!restoreFocus || !IsVisibleInTree()) return;
        _lastFocusedControl = _hiddenButton.Visible ? _hiddenButton : null;
        ActiveScreenContext.Instance.Update();
        ActiveScreenContext.Instance.FocusOnDefaultControl();
    }

    // ───────────────────────────── recent players (#27) ─────────────────────────────

    private void OpenRecentPlayers()
    {
        try
        {
            if (_recentPanel != null || !IsVisibleInTree()) return;
            CloseDetail(restoreFocus: false);
            CloseCodeEntry(restoreFocus: false);
            CloseQuickJoin(restoreFocus: false);
            CloseFilter(restoreFocus: false); // #107
            CloseHiddenHosts(restoreFocus: false);
            _recentPanel = new RecentPlayersPanel(RoomHostedBy, OnRecentRoomPressed, () => CloseRecentPlayers(restoreFocus: true));
            SetListVisible(false);
            AddChild(_recentPanel.Root);
            MoveChild(_loadingOverlay, -1);
            _recentPanel.Activate();
            _lastFocusedControl = null;
            ActiveScreenContext.Instance.Update();
            ActiveScreenContext.Instance.FocusOnDefaultControl();
        }
        catch (Exception e)
        {
            LoungeLog.Error("could not open recent players: " + e);
        }
    }

    /// <summary>The room <paramref name="steamId"/> hosts in the list now (one per host), not this player's own.</summary>
    private RoomEntry? RoomHostedBy(ulong steamId) =>
        steamId == 0 ? null
            : (_lastView?.Rows ?? Array.Empty<RoomEntry>()).FirstOrDefault(e => e.Room.HostSteamId == steamId && e.Check.Verdict != JoinVerdict.Mine); // #107: the whole list

    /// <summary>[View Room] in recent players: that room's detail, as from its row (back returns to the list).</summary>
    private void OnRecentRoomPressed(RoomEntry entry)
    {
        try
        {
            CloseRecentPlayers(restoreFocus: false);
            OpenDetail(entry, _rows.TryGetValue(entry.Room.LobbyId, out RoomRow? row) ? row : null, code: null);
        }
        catch (Exception e)
        {
            LoungeLog.Error("could not open a recent player's room: " + e);
        }
    }

    private void CloseRecentPlayers(bool restoreFocus)
    {
        if (_recentPanel == null) return;
        RecentPlayersPanel panel = _recentPanel;
        _recentPanel = null;
        panel.Deactivate();
        if (GodotObject.IsInstanceValid(panel.Root))
        {
            RemoveChild(panel.Root);
            panel.Root.QueueFree();
        }
        if (_detail == null && _codeEntry == null && _setup == null && _hiddenPanel == null && _recentPanel == null && _quickPanel == null) SetListVisible(true);
        UpdateHiddenButton();
        if (!restoreFocus || !IsVisibleInTree()) return;
        _lastFocusedControl = _recentButton.Visible ? _recentButton : null;
        ActiveScreenContext.Instance.Update();
        ActiveScreenContext.Instance.FocusOnDefaultControl();
    }

    /// <summary>The detail of a room found by code follows the code search, every auto refresh.</summary>
    private async Task RefreshCodeDetailAsync(RoomDetail detail, string code)
    {
        IReadOnlyList<RoomEntry> found;
        try
        {
            found = await LoungeDirectory.FindByCodeAsync(code);
        }
        catch (Exception e)
        {
            LoungeLog.Warn("code detail refresh failed: " + e.Message);
            return;
        }
        if (!GodotObject.IsInstanceValid(this) || !ReferenceEquals(_detail, detail)) return;
        // Several rooms may share the code (#16): follow the one the player picked.
        RoomEntry? same = found.FirstOrDefault(e => e.Room.LobbyId == detail.LobbyId);
        if (same != null) detail.Update(same);
        else detail.MarkGone();
        Control? focused = GetViewport()?.GuiGetFocusOwner();
        if (IsVisibleInTree() && (focused == null || !GodotObject.IsInstanceValid(focused) || !focused.IsVisibleInTree()))
        {
            ActiveScreenContext.Instance.FocusOnDefaultControl();
        }
    }

    // ───────────────────────────── join with a code ─────────────────────────────

    private void OpenCodeEntry()
    {
        try
        {
            if (_codeEntry != null || !IsVisibleInTree()) return;
            CloseDetail(restoreFocus: false);
            CloseQuickJoin(restoreFocus: false);
            CloseFilter(restoreFocus: false); // #107
            CloseHiddenHosts(restoreFocus: false);
            CloseRecentPlayers(restoreFocus: false);
            _codeEntry = new CodeEntry(OnCodeFind, () => CloseCodeEntry(restoreFocus: true));
            SetListVisible(false);
            AddChild(_codeEntry.Root);
            MoveChild(_loadingOverlay, -1);
            _codeEntry.Activate();
            _lastFocusedControl = null;
            ActiveScreenContext.Instance.Update();
            ActiveScreenContext.Instance.FocusOnDefaultControl();
        }
        catch (Exception e)
        {
            LoungeLog.Error("could not open the code entry: " + e);
        }
    }

    private void CloseCodeEntry(bool restoreFocus)
    {
        if (_codeEntry == null) return;
        CodeEntry entry = _codeEntry;
        _codeEntry = null;
        entry.Deactivate();
        if (GodotObject.IsInstanceValid(entry.Root))
        {
            RemoveChild(entry.Root);
            entry.Root.QueueFree();
        }
        if (_detail == null) SetListVisible(true);
        if (!restoreFocus || !IsVisibleInTree()) return;
        _lastFocusedControl = _codeButton;
        ActiveScreenContext.Instance.Update();
        ActiveScreenContext.Instance.FocusOnDefaultControl();
    }

    private void OnCodeFind(string code)
    {
        if (_codeEntry == null || _codeSearching) return;
        double now = Time.GetTicksMsec() / 1000.0;
        if (!_codeThrottle.TryEnter(now))
        {
            _codeEntry.ShowMessage(LoungeText.Get("CODE.wait"), UiKit.Warn);
            return;
        }
        LoungeTasks.Run(FindCodeAsync(_codeEntry, code), "code search");
    }

    /// <summary>One Steam search on the code; a room found opens its detail (same verdict and [Join] as from the list).</summary>
    private async Task FindCodeAsync(CodeEntry entry, string code)
    {
        _codeSearching = true;
        entry.ShowMessage(LoungeText.Get("CODE.searching"), UiKit.Muted);
        try
        {
            IReadOnlyList<RoomEntry> found = await LoungeDirectory.FindByCodeAsync(code);
            if (!GodotObject.IsInstanceValid(this) || !ReferenceEquals(_codeEntry, entry)) return;
            entry.ClearChoices();
            if (found.Count == 0)
            {
                entry.ShowMessage(LoungeText.Get("CODE.notFound"), UiKit.Bad);
                return;
            }
            // Two hosts with one code (#16): never pick silently. The player's own room is no choice.
            List<RoomEntry> others = found.Where(e => e.Check.Verdict != JoinVerdict.Mine).ToList();
            if (others.Count == 0)
            {
                entry.ShowMessage(LoungeText.Get("CODE.mine"), UiKit.Gold);
                return;
            }
            if (others.Count > 1)
            {
                entry.ShowMessage(LoungeText.Format("CODE.several", ("count", others.Count)), UiKit.Warn);
                entry.ShowChoices(others, picked => Later(() => OpenCodeRoom(entry, picked, code)));
                _lastFocusedControl = null;
                ActiveScreenContext.Instance.Update();
                ActiveScreenContext.Instance.FocusOnDefaultControl();
                return;
            }
            OpenCodeRoom(entry, others[0], code);
        }
        catch (Exception e)
        {
            LoungeLog.Warn($"code search {RoomCodeShow.ForLog(code)} failed: {e.Message}");
            if (GodotObject.IsInstanceValid(this) && ReferenceEquals(_codeEntry, entry)) entry.ShowMessage(LoungeText.Get("CODE.error"), UiKit.Bad);
        }
        finally
        {
            _codeSearching = false;
        }
    }

    /// <summary>The room a code search found (or the player picked among several): its detail, as from the list.</summary>
    private void OpenCodeRoom(CodeEntry entry, RoomEntry room, string code)
    {
        try
        {
            if (!ReferenceEquals(_codeEntry, entry)) return;
            CloseCodeEntry(restoreFocus: false);
            OpenDetail(room, _rows.TryGetValue(room.Room.LobbyId, out RoomRow? row) ? row : null, code);
        }
        catch (Exception e)
        {
            LoungeLog.Error("could not open the room found by code: " + e);
        }
    }

    private void OnDetailJoin(RoomEntry entry)
    {
        try
        {
            // A friend's room without Lounge data (#24) is joined to find out; a refusal shows the game's reason.
            if (entry.Check.Verdict is not (JoinVerdict.Joinable or JoinVerdict.NoLoungeInfo)) return;
            bool fromCode = _detailCode != null;
            CloseDetail(restoreFocus: false);
            _lastFocusedControl = (_rows.TryGetValue(entry.Room.LobbyId, out RoomRow? row) ? RowFocus(row) : null) ?? (fromCode ? _codeButton : null); // #116: on its page
            LoungeTasks.Run(JoinAsync(entry.Room.LobbyId), "join");
        }
        catch (Exception ex)
        {
            LoungeLog.Error("join from detail failed: " + ex);
        }
    }

    // ───────────────────────────── actions ─────────────────────────────

    /// <returns>True when joined, false when the join failed, null when it never started (another was running).</returns>
    private async Task<bool?> JoinAsync(ulong lobbyId)
    {
        _timer.Stop();
        return await _owner.JoinAsync(lobbyId);
    }

    // ───────────────────────────── quick join (#25) ─────────────────────────────

    /// <summary>X (keyboard-only W): opens the conditions from the list, or is [Find] on them. Nothing behind a popup.</summary>
    private void OnQuickHotkey()
    {
        if (!IsVisibleInTree() || _quickBusy || NModalContainer.Instance?.OpenModal != null) return;
        if (_quickPanel != null)
        {
            _quickPanel.Find();
            return;
        }
        if (_detail != null || _codeEntry != null || _setup != null || _hiddenPanel != null || _recentPanel != null || _filterPanel != null) return;
        OpenQuickJoin();
    }

    private void OpenQuickJoin()
    {
        try
        {
            if (_quickPanel != null || _quickBusy || !IsVisibleInTree()) return;
            CloseRecentPlayers(restoreFocus: false);
            CloseDetail(restoreFocus: false);
            CloseCodeEntry(restoreFocus: false);
            CloseHiddenHosts(restoreFocus: false);
            int top = GameFacts.MaxMultiplayerAscension() ?? RoomMatch.MaxAscension;
            _quickPanel = new QuickJoinPanel(LoungeSettings.Current.QuickJoin ?? MatchConditions.Any, top, PickQuick,
                conditions => Later(() => OnQuickFind(conditions)), ToggleQuickWait, HostLikeThis, () => CloseQuickJoin(restoreFocus: true));
            SetListVisible(false);
            AddChild(_quickPanel.Root);
            MoveChild(_loadingOverlay, -1);
            _quickPanel.Activate();
            _lastFocusedControl = null;
            ActiveScreenContext.Instance.Update();
            ActiveScreenContext.Instance.FocusOnDefaultControl();
            if (QuickJoinPanel.PretendBroken) throw new InvalidOperationException("the autotest kit's stand-in for a window that can't open");
            LoungeLog.Info("quick join opened");
        }
        catch (Exception e)
        {
            LoungeLog.Error("could not open quick join: " + e);
            QuickJoinPanel? half = _quickPanel;
            _quickPanel = null;
            OpenFailed(half?.Root, half == null ? null : half.Deactivate, _quickButton, "LIST.quick"); // #222
        }
    }

    private void CloseQuickJoin(bool restoreFocus)
    {
        if (_quickPanel == null) return;
        QuickJoinPanel panel = _quickPanel;
        _quickPanel = null;
        RememberConditions(panel.Conditions);
        panel.Deactivate();
        if (GodotObject.IsInstanceValid(panel.Root))
        {
            RemoveChild(panel.Root);
            panel.Root.QueueFree();
        }
        if (_detail == null && _codeEntry == null && _setup == null && _hiddenPanel == null && _recentPanel == null && _quickPanel == null) SetListVisible(true);
        if (!restoreFocus || !IsVisibleInTree()) return;
        _lastFocusedControl = _quickButton;
        ActiveScreenContext.Instance.Update();
        ActiveScreenContext.Instance.FocusOnDefaultControl();
    }

    private static void RememberConditions(MatchConditions conditions)
    {
        if (conditions.Equals(LoungeSettings.Current.QuickJoin)) return;
        LoungeSettings.Current.QuickJoin = conditions;
        LoungeSettings.Current.Save();
    }

    /// <summary>The rooms that fit, from the list as it is now (blocked people are already out, #26, #64).</summary>
    private QuickJoinPick PickQuick(MatchConditions conditions) =>
        QuickJoin.Pick(_lastView?.Rows ?? Array.Empty<RoomEntry>(), conditions,
            recentlyFailed: id => QuickFailures.IsRecentFailure(id, Time.GetTicksMsec() / 1000.0));

    private void OnQuickFind(MatchConditions conditions)
    {
        if (_quickBusy || _quickPanel == null) return;
        RememberConditions(conditions);
        LoungeTasks.Run(QuickFindAsync(conditions), "quick join");
    }

    /// <summary>
    /// [Find]: a fresh list (unless it is only seconds old), then one of the best rooms. ✔ joins at once; ⟳ opens the
    /// room (Match Mods restarts the game); nothing: the window offers to wait for one or to host one like it (#199).
    /// A join that fails shows the game's own reason and comes back here; that lobby is skipped for a while, so the
    /// next [Find] goes elsewhere (no chain of joins and popups).
    /// </summary>
    private async Task QuickFindAsync(MatchConditions conditions)
    {
        _quickBusy = true;
        try
        {
            _loadingOverlay.Visible = true;
            for (int i = 0; i < 100 && _fetching; i++) await Task.Delay(100);
            if ((DateTime.UtcNow - _lastFetch).TotalSeconds > ManualRefreshMinSeconds) await RefreshAsync();
            if (!GodotObject.IsInstanceValid(this)) return;
            _loadingOverlay.Visible = false;
            if (_quickPanel == null || !IsVisibleInTree()) return;

            QuickJoinPick pick = PickQuick(conditions);
            LoungeLog.Info($"quick join: {pick.Candidates} candidates{(conditions.Languages.Count > 0 ? " (host language " + string.Join("/", conditions.Languages) + ")" : "")} (left out: {pick.NeedsModSync} need mods, {pick.TooHigh} above unlock, " +
                $"{pick.TooFar} far, {pick.RecentlyFailed} failed before)" + (pick.Room is { } r ? $" -> lobby {r.Room.LobbyId} ({r.Check.Verdict}, {r.PingMs?.ToString() ?? "?"} ms)" : ""));
            if (pick.Room is not { } entry)
            {
                _quickPanel.FoundNothing();
                return;
            }
            if (entry.Check.Verdict == JoinVerdict.NeedsModSync)
            {
                CloseQuickJoin(restoreFocus: false);
                OpenDetail(entry, _rows.TryGetValue(entry.Room.LobbyId, out RoomRow? row) ? row : null, code: null);
                _detail?.SetNotice(LoungeText.Get("QUICK.syncNotice"));
                return;
            }
            CloseQuickJoin(restoreFocus: false);
            _lastFocusedControl = _quickButton;
            bool? joined = await JoinAsync(entry.Room.LobbyId);
            if (joined == false)
            {
                QuickFailures.Failed(entry.Room.LobbyId, Time.GetTicksMsec() / 1000.0);
                LoungeLog.Info($"quick join: lobby {entry.Room.LobbyId} failed; skipped for {QuickJoinMemory.ForgetAfterSeconds:0} s");
            }
        }
        catch (Exception e)
        {
            LoungeLog.Warn("quick join failed: " + e.Message);
        }
        finally
        {
            _quickBusy = false;
            if (GodotObject.IsInstanceValid(_loadingOverlay)) _loadingOverlay.Visible = false;
        }
    }

    /// <summary>[Host One Like This] after [Find] found nothing: the room setup, filled from the conditions.</summary>
    private void HostLikeThis(MatchConditions conditions)
    {
        if (!IsVisibleInTree() || _quickPanel == null) return;
        if (!MayHost()) return;
        OpenSetup(() => // closes this window first, like every other
        {
            (RoomSetup preset, string? note) = HostingPreset(conditions);
            LoungeLog.Info($"quick join: host a room with the conditions ({preset.Mode?.ToString() ?? "mode to choose"}, ascension {preset.Ascension?.ToString() ?? "as last"}, {(preset.Rule != null ? "one character" : "no rule")})");
            return (preset, note);
        });
    }

    /// <summary>
    /// What "host a room with these conditions" starts with: one mode asked for → that mode without the mode choice;
    /// an ascension range → the player's last ascension moved into it; "one character" → the first ticked character's
    /// rule. Everything else is as [Host a Room] has it (Lounge public, random matching on).
    /// </summary>
    private static (RoomSetup Preset, string? Note) HostingPreset(MatchConditions c)
    {
        int top = LobbyAscension.Unlocked();
        int preferred = LobbyAscension.Preferred();
        RoomGameMode? mode = RoomMatch.HostMode(c);
        bool ascAsked = c.MinAscension > 0 || c.MaxAscension != null;
        int? ascension = ascAsked ? RoomMatch.HostAscension(c, preferred, top) : null;
        CharacterRule? rule = RoomMatch.HostRule(c, LobbyCharacters.RandomId);
        var preset = new RoomSetup(RoomVisibility.Lounge, "", rule, Mode: mode, Ascension: ascension);

        var parts = new List<string>
        {
            mode is { } m ? RoomRow.ModeText(new RoomInfo { LobbyId = 0, Protocol = 0, Mode = m }) : LoungeText.Get("QUICK.preset.modeLater"),
        };
        // The ascension has its own line in the room setup now (#49), where the host can still change it.
        if (rule?.Character == LobbyCharacters.RandomId) parts.Add(LoungeText.Get("RULE.allRandom")); // #131
        else if (rule?.Character is { } ch) parts.Add(LoungeText.Format("RULE.single", ("name", CharacterRuleSection.NameInText(ch))));
        return (preset, LoungeText.Format("QUICK.preset", ("what", string.Join("  ·  ", parts))));
    }

    // ───────────────────────────── host a room (#36) ─────────────────────────────

    /// <summary>[Host a Room]: the room setup first (who can join, name, character rule), then the game's mode choice.</summary>
    private void OnCreatePressed()
    {
        try
        {
            LoungeLog.Info("host a room pressed"); // #222: every way on from here leaves a line, so a report's log tells them apart
            if (!MayHost()) return;
            Later(() => OpenSetup());
        }
        catch (Exception e)
        {
            LoungeLog.Error("host a room failed: " + e);
        }
    }

    /// <summary><see cref="LoungeMenu.CanHostRoom"/>; a failure there is told on screen too, like a window that can't open (#222).</summary>
    private bool MayHost()
    {
        try
        {
            return _owner.CanHostRoom();
        }
        catch (Exception e)
        {
            LoungeLog.Error("host a room failed: " + e);
            UiKit.Popup(LoungeText.Get("LIST.create"), LoungeText.Get("POPUP.open"));
            return false;
        }
    }

    /// <param name="from">From quick-join conditions (#25): the rule, mode and ascension the room starts with. Worked out in here, so a failure there is told like any other (#222).</param>
    private void OpenSetup(Func<(RoomSetup Preset, string? Note)>? from = null)
    {
        if (!IsVisibleInTree())
        {
            LoungeLog.Warn("room setup not opened: the Lounge is not on screen");
            return;
        }
        if (_setup is { } open)
        {
            if (GodotObject.IsInstanceValid(open.Root) && open.Root.IsVisibleInTree())
            {
                LoungeLog.Info("room setup not opened: it is already open");
                return;
            }
            LoungeLog.Warn("room setup: one from before was still kept but not on screen; opening a new one"); // #222: CloseWindows drops it
        }
        var root = new Control();
        try
        {
            CloseWindows(); // the settings too: the notice's [Host a Room] can be pressed over them (#199)
            (RoomSetup? preset, string? presetNote) = from != null ? from() : (null, null);
            _setup = new RoomSetupPanel(root, OnSetupNext, () => CloseSetup(restoreFocus: true), preset, presetNote);
            SetListVisible(false);
            AddChild(_setup.Root);
            MoveChild(_loadingOverlay, -1);
            _setup.Activate();
            _lastFocusedControl = null;
            ActiveScreenContext.Instance.Update();
            ActiveScreenContext.Instance.FocusOnDefaultControl();
            if (RoomSetupPanel.PretendFails == RoomSetupPanel.PretendFailure.Shown) throw new InvalidOperationException("the autotest kit's stand-in for a window that can't open");
            LoungeLog.Info("room setup opened");
        }
        catch (Exception e)
        {
            LoungeLog.Error("could not open the room setup: " + e);
            RoomSetupPanel? half = _setup;
            _setup = null;
            OpenFailed(root, half == null ? null : half.Deactivate, _createButton, "LIST.create");
        }
    }

    /// <summary>
    /// #222: a window that takes the list's place failed while it opened. Only the log said so, and the button looked dead.
    /// What was built goes away, the list comes back with the focus on <paramref name="button"/>, and a popup with the
    /// button's own words (<paramref name="titleKey"/>) says that it didn't open.
    /// </summary>
    private void OpenFailed(Control? root, Action? deactivate, Control button, string titleKey)
    {
        try
        {
            deactivate?.Invoke();
        }
        catch (Exception e)
        {
            LoungeLog.Warn("closing a window that didn't open: " + e.Message);
        }
        try
        {
            if (root != null && GodotObject.IsInstanceValid(root))
            {
                root.GetParent()?.RemoveChild(root);
                root.QueueFree();
            }
            SetListVisible(true);
            _lastFocusedControl = button;
            ActiveScreenContext.Instance.Update();
            ActiveScreenContext.Instance.FocusOnDefaultControl();
        }
        catch (Exception e)
        {
            LoungeLog.Error("could not go back to the list: " + e);
        }
        UiKit.Popup(LoungeText.Get(titleKey), LoungeText.Get("POPUP.open"));
    }

    /// <summary>[Next]: the game's mode choice, whose lobby starts with this setup. The panel stays behind it.</summary>
    private void OnSetupNext(RoomSetup setup)
    {
        if (_setup == null || !IsVisibleInTree()) return;
        _setup.Requested = setup;
        LoungeLog.Info($"room setup: next ({setup.Visibility})");
        _owner.HostRoom(_loadingOverlay, setup);
    }

    /// <summary>
    /// The Lounge is on top again with the setup open. If a lobby opened with the setup, the room was hosted (and
    /// left): back to the list. Otherwise the player came back from the mode choice: the setup is not used, and the
    /// panel takes Esc / B again with what was chosen.
    /// </summary>
    private void ResumeSetup()
    {
        if (_setup == null)
        {
            HostSession.CancelSetupRequest();
            return;
        }
        if (_setup.Requested is { } requested && HostSession.WasTaken(requested))
        {
            LoungeLog.Info("room setup: the room was hosted; back to the list");
            CloseSetup(restoreFocus: false);
            _lastFocusedControl = _createButton;
            return;
        }
        HostSession.CancelSetupRequest();
        _setup.Requested = null;
        _setup.Activate();
    }

    private void CloseSetup(bool restoreFocus)
    {
        if (_setup == null) return;
        RoomSetupPanel setup = _setup;
        _setup = null;
        setup.Deactivate();
        if (GodotObject.IsInstanceValid(setup.Root))
        {
            RemoveChild(setup.Root);
            setup.Root.QueueFree();
        }
        if (_detail == null && _codeEntry == null) SetListVisible(true);
        if (!restoreFocus || !IsVisibleInTree()) return;
        _lastFocusedControl = _createButton;
        ActiveScreenContext.Instance.Update();
        ActiveScreenContext.Instance.FocusOnDefaultControl();
    }
}
