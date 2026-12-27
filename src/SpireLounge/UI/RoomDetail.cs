using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using SpireLounge.Core;
using SpireLounge.Core.Chat;
using SpireLounge.Game;
using SpireLounge.Localization;
using SpireLounge.Steam;
using SpireLounge.Sync;

namespace SpireLounge.UI;

/// <summary>
/// The room detail (design doc §3.3, §6.3): opens over the list panel when a room is pressed. Room facts, the verdict
/// in words, the gameplay-mod difference table and the host's convenience mods, then [Join] / [Match Mods] / [Close].
/// [Match Mods] turns the same window into the confirmation (what changes, download size, snapshot and backup notice,
/// [Match and Join] / [Cancel]), then into the live progress (one status per mod, overall percent), and on failure
/// into the reason with "nothing changed" (M3, #14).
/// It takes the list panel's place, so controller focus can only move between its own rows and buttons, and it brings
/// its own game back button, whose Esc / B binding sits on top of the Lounge's while the detail is open.
/// The mod table scrolls inside the window; the buttons below it stay put. Every row takes focus, so a controller
/// scrolls the table by moving through it. Everything here is a plain Label: mod ids, titles and Workshop titles
/// come from other players (§7.1).
/// </summary>
internal sealed class RoomDetail
{
    private const int KindWidth = 230;
    private const int VersionWidth = 200;
    private const int NoteWidth = 520;

    /// <summary>The Lounge itself is not worth a line among the host's convenience mods (test-004 note).</summary>
    private const string LoungeModId = "SpireLounge";

    private enum Mode
    {
        Detail,
        Confirm,
        Progress,
        Failed,

        /// <summary>"Hide this host's rooms?" with [This Session] / [Always] / [Cancel] (#26).</summary>
        Hide,
    }

    public Control Root { get; }
    public ulong LobbyId { get; private set; }
    public RoomEntry Entry { get; private set; }

    private readonly Action<RoomEntry> _onJoin;
    private readonly Action _onClose;
    private readonly Action<RoomEntry, BlockScope> _onHide;
    private readonly Action<RoomEntry> _onShowHost;
    private readonly Label _title;
    private readonly Label _facts;
    private readonly Label _rule;
    private readonly HFlowContainer _members;
    private string? _membersShown;
    private readonly Label _verdict;
    private readonly Label _hint;
    private readonly ScrollContainer _scroll;
    private readonly MarginContainer _tableMargin;
    private readonly VBoxContainer _table;
    private readonly NButton _joinButton;
    private readonly NButton _syncButton;
    private readonly NButton _goButton;
    private readonly NButton _cancelButton;
    private readonly NButton _closeButton;
    private readonly NButton _sessionButton;
    private readonly NButton _alwaysButton;
    private readonly NButton _hideButton;
    private readonly Label _hideLabel;
    private readonly NButton _askButton;
    private readonly Label _askLabel;

    /// <summary>The node name of [Ask the Host] (#66 B; the autotest kit clicks it).</summary>
    public const string AskButtonName = "SpireLoungeAskHost";
    private readonly NBackButton? _back;
    private readonly NButton _policyButton;
    private readonly Label _policyLabel;
    private bool _gone;
    private string? _notice;

    private Mode _mode = Mode.Detail;
    private SyncPlan? _plan;
    private IReadOnlyDictionary<ulong, WorkshopItemInfo>? _workshop;
    private bool _workshopFailed;
    private SyncRunner? _runner;

    /// <param name="onHide">The player hid the room's host (#26): the Lounge saves it, closes the detail and drops their rooms.</param>
    /// <param name="onShowHost">The player unblocked the host (a room found by code, #26, #64).</param>
    public RoomDetail(RoomEntry entry, Action<RoomEntry> onJoin, Action onClose, Action<RoomEntry, BlockScope> onHide, Action<RoomEntry> onShowHost)
    {
        Entry = entry;
        LobbyId = entry.Room.LobbyId;
        _onJoin = onJoin;
        _onClose = onClose;
        _onHide = onHide;
        _onShowHost = onShowHost;
        Compact = false; // #96: a detail starts at full width; FitBesideChat narrows it beside an open chat window

        Root = new Control { Name = "SpireLoungeRoomDetail", MouseFilter = Control.MouseFilterEnum.Stop };
        Root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        // Same place and look as the list panel it covers.
        NinePatchRect panel = UiKit.Panel(UiKit.PanelTint);
        UiKit.Place(panel, 0.5f, 0.5f, 0.5f, 0.5f, -760, -330, 760, 310);
        Root.AddChild(panel);

        var margin = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 36);
        margin.AddThemeConstantOverride("margin_right", 36);
        margin.AddThemeConstantOverride("margin_top", 22);
        margin.AddThemeConstantOverride("margin_bottom", 24);
        panel.AddChild(margin);

        var column = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 6);
        margin.AddChild(column);

        _title = UiKit.Label("", UiKit.BoldFont, 34, UiKit.Cream, minSize: 20, outline: 8, outlineColor: new Color(0, 0, 0, 0.45f));
        _title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        column.AddChild(_title);

        _facts = UiKit.Label("", UiKit.RegularFont, 22, UiKit.Muted, minSize: 14, outline: 6, outlineColor: new Color(0, 0, 0, 0.45f));
        _facts.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        column.AddChild(_facts);

        // The players' ascension unlocks (#58): "Players: Ironside A10 · Moonfox A3 · lower unlocks welcome".
        // #77: each player as a name tag (language, flag); the line wraps rather than cutting names off.
        _members = new HFlowContainer { Name = "Members", MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        _members.AddThemeConstantOverride("h_separation", 10);
        _members.AddThemeConstantOverride("v_separation", 2);
        column.AddChild(_members);

        // The host's character rule (#31): "Host's rule: Silent only", and for fixed seats the seat this player would take.
        _rule = UiKit.Label("", UiKit.RegularFont, 22, UiKit.Gold, minSize: 14, outline: 6, outlineColor: new Color(0, 0, 0, 0.45f));
        _rule.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _rule.Visible = false;
        column.AddChild(_rule);

        column.AddChild(Divider(8));

        _verdict = UiKit.Label("", UiKit.BoldFont, 28, UiKit.Good, minSize: 18, outline: 8, outlineColor: new Color(0, 0, 0, 0.5f));
        _verdict.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(_verdict);

        _hint = UiKit.Label("", UiKit.RegularFont, 22, UiKit.Cream, minSize: 14, outline: 6, outlineColor: new Color(0, 0, 0, 0.45f));
        _hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(_hint);

        // Confirmation only: what to do when the player later leaves the room (remembered in the Lounge settings).
        _policyButton = UiKit.TextButton("", new Vector2(620, 48), primary: false, CyclePolicy, out _policyLabel, fontSize: 22);
        _policyButton.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        _policyButton.Visible = false;
        column.AddChild(_policyButton);

        // The table takes whatever height is left and scrolls; it never pushes the window or the buttons.
        _scroll = new ScrollContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            FollowFocus = true,
            ClipContents = true,
            CustomMinimumSize = new Vector2(0, 120),
            MouseFilter = Control.MouseFilterEnum.Pass,
        };
        // #96 (test-041, French): the open chat window sits over the table's right part; the table makes room beside it
        // (FitBesideChat) instead of hiding its status column under the window.
        _tableMargin = new MarginContainer { Name = "TableMargin", SizeFlagsVertical = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        _tableMargin.AddChild(_scroll);
        column.AddChild(_tableMargin);

        _table = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        _table.AddThemeConstantOverride("separation", 2);
        _scroll.AddChild(_table);

        // Buttons where the list has its buttons, outside the panel: always visible however long the table is.
        Vector2 size = new(315, 78);
        _joinButton = UiKit.TextButton(LoungeText.Get("DETAIL.join"), size, primary: true, () => Later(() => _onJoin(Entry)));
        _syncButton = UiKit.TextButton(LoungeText.Get("DETAIL.sync"), size, primary: true, () => Later(StartConfirm));
        _goButton = UiKit.TextButton(LoungeText.Get("SYNC.go"), size, primary: true, () => Later(StartSync));
        _cancelButton = UiKit.TextButton(LoungeText.Get("SYNC.cancel"), size, primary: false, () => Later(OnCancel));
        _closeButton = UiKit.TextButton(LoungeText.Get("DETAIL.close"), size, primary: false, () => Later(OnClose));
        _sessionButton = UiKit.TextButton(LoungeText.Get("HIDE.session"), size, primary: true, () => Later(() => Hide(BlockScope.Session)));
        _alwaysButton = UiKit.TextButton(LoungeText.Get("HIDE.always"), size, primary: true, () => Later(() => Hide(BlockScope.Always)));
        foreach (NButton b in AllButtons) Root.AddChild(b);

        // [Hide This Host] / [Show This Host] (#26): small, under the panel's right edge, where the list keeps its
        // [Blocked People] button, so it never sits between the player and [Join].
        _hideButton = UiKit.TextButton("", new Vector2(300, 50), primary: false, () => Later(OnHidePressed), out _hideLabel, fontSize: 22);
        UiKit.Place(_hideButton, 0.5f, 0.5f, 0.5f, 0.5f, 460, 316, 760, 364);
        Root.AddChild(_hideButton);

        // [Ask the Host] (#66 B): small, under the panel's left edge, opposite [Hide This Host]. Only for rooms whose host
        // takes questions now; it opens the chat on the room's "ask" tab.
        _askButton = UiKit.TextButton("", new Vector2(300, 50), primary: false, () => Later(OnAskPressed), out _askLabel, fontSize: 22);
        _askButton.Name = AskButtonName;
        UiKit.Place(_askButton, 0.5f, 0.5f, 0.5f, 0.5f, -760, 316, -460, 364);
        _askButton.Visible = false;
        Root.AddChild(_askButton);

        _back = UiKit.Instantiate<NBackButton>(UiKit.BackButtonScene);
        if (_back != null)
        {
            _back.Name = "BackButton";
            _back.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => Later(OnBack)));
            Root.AddChild(_back);
        }

        ChatWindow.WindowMoved += FitBesideChat;
        Root.Connect(Node.SignalName.TreeExiting, Callable.From(() => ChatWindow.WindowMoved -= FitBesideChat));
        Root.Connect(CanvasItem.SignalName.VisibilityChanged, Callable.From(() => Callable.From(FitBesideChat).CallDeferred()));
        _tableMargin.Connect(Control.SignalName.Resized, Callable.From(FitBesideChat));

        Update(entry);
    }

    /// <summary>Room the table leaves at its left and right for the chat window.</summary>
    private (int Left, int Right) _reserved;

    /// <summary>
    /// #96: while the chat window is open over the table, the table ends beside it and its columns narrow
    /// (<see cref="Compact"/>), so every column stays readable. The window folds: the table takes its width back.
    /// #214: beside a window the player dragged, on the side with room (<see cref="TableBesideChat"/>).
    /// </summary>
    private void FitBesideChat()
    {
        if (!GodotObject.IsInstanceValid(_tableMargin) || !_tableMargin.IsInsideTree()) return;
        (int Left, int Right) reserve = (0, 0);
        if (_tableMargin.IsVisibleInTree() && ChatWindow.Instance?.OpenWindowBox is { } w)
        {
            Rect2 t = _tableMargin.GetGlobalRect();
            bool across = w.Position.Y < t.End.Y && w.End.Y > t.Position.Y;
            if (across) reserve = TableBesideChat.Reserve(t.Position.X, t.End.X, w.Position.X, w.End.X);
        }
        if (reserve == _reserved) return;
        _reserved = reserve;
        _tableMargin.AddThemeConstantOverride("margin_left", reserve.Left);
        _tableMargin.AddThemeConstantOverride("margin_right", reserve.Right);
        bool compact = reserve != (0, 0);
        if (Compact == compact) return;
        Compact = compact;
        foreach (Node n in _table.FindChildren("*", "Label", true, false))
        {
            if (n is Label l && l.HasMeta(ColumnMeta)) l.CustomMinimumSize = new Vector2(ColumnWidth(l.GetMeta(ColumnMeta).AsInt32()), 0);
        }
        LoungeLog.Info(compact ? $"room detail: table beside the chat window ({reserve.Left} px left, {reserve.Right} px right)" : "room detail: table at full width");
    }

    /// <summary>Narrower columns beside the chat window (#96); the name column takes what is left.</summary>
    private static bool Compact;

    private const string ColumnMeta = "sl_column_width";

    private static float ColumnWidth(int width) => Compact ? MathF.Round(width * 0.62f) : width;

    /// <summary>Closing frees the button whose signal is running, so act after the signal returns.</summary>
    private static void Later(Action action) => Callable.From(() =>
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            LoungeLog.Error("room detail: " + e);
        }
    }).CallDeferred();

    /// <summary>Call once <see cref="Root"/> is in the tree: slides the back button in and takes over Esc / B.</summary>
    public void Activate() => _back?.Enable();

    /// <summary>
    /// Releases Esc / B before the node goes away, so the Lounge's own back button works again. A match that can
    /// still be cancelled is cancelled (the detail is going away, e.g. another screen opened on top).
    /// </summary>
    public void Deactivate()
    {
        _back?.Disable();
        if (_runner is { CanCancel: true }) _runner.Cancel();
    }

    /// <summary>A match is running: closing this detail would cancel it, so nothing outside the Lounge does (<see cref="LoungeMenu.MenusBusy"/>).</summary>
    public bool Busy => _mode == Mode.Progress;

    /// <summary>The button a controller lands on.</summary>
    public Control DefaultFocus => _mode switch
    {
        Mode.Confirm => _goButton.Visible && _goButton.IsEnabled ? _goButton : _cancelButton,
        Mode.Progress => _cancelButton.Visible ? _cancelButton : _title,
        Mode.Failed => _closeButton,
        Mode.Hide => _sessionButton,
        _ => _joinButton.Visible ? _joinButton : _syncButton.Visible ? _syncButton : _closeButton,
    };

    private NButton[] AllButtons => new[] { _joinButton, _syncButton, _goButton, _cancelButton, _closeButton, _sessionButton, _alwaysButton };

    private ulong HostId => Entry.Room.HostSteamId;

    /// <summary>A host to hide: known, and not this player (the player's own room has no detail anyway).</summary>
    private bool CanHide => HostId != 0 && Entry.Check.Verdict != JoinVerdict.Mine;

    private static bool IsBlockedHost(ulong host) => SpireLounge.Host.BlockListStore.Current.IsBlocked(host);

    private void OnHidePressed()
    {
        if (_mode != Mode.Detail || !CanHide) return;
        if (IsBlockedHost(HostId))
        {
            _onShowHost(Entry);
            Render();
            return;
        }
        SetMode(Mode.Hide);
    }

    private void Hide(BlockScope scope)
    {
        if (_mode != Mode.Hide || !CanHide) return;
        _onHide(Entry, scope);
    }

    /// <summary>[Ask the Host] (#66 B): the chat opens on the room's ask tab.</summary>
    private void OnAskPressed()
    {
        if (_gone || !SpireLounge.Chat.AskSession.CanAsk(Entry.Room)) return;
        SpireLounge.Chat.AskSession.Start(Entry.Room, RoomRow.TitleText(Entry.Room));
        Render();
    }

    public void Update(RoomEntry entry)
    {
        bool modsChanged = entry.Room.ModHash != Entry.Room.ModHash || entry.Check.Verdict != Entry.Check.Verdict;
        if (entry.Room.RoomChat != Entry.Room.RoomChat) LoungeLog.Info($"room detail: room chat {(entry.Room.RoomChat ? "on" : "off")} ({_mode})"); // #151
        Entry = entry;
        LobbyId = entry.Room.LobbyId;
        _gone = false;
        switch (_mode)
        {
            case Mode.Detail:
                Render();
                break;
            case Mode.Confirm when modsChanged:
                // The host changed mods (or someone filled the room) while the player was reading: start over.
                SetMode(Mode.Detail);
                break;
        }
    }

    /// <summary>The room left the list (started its run, closed, or went stale) while the detail was open.</summary>
    public void MarkGone()
    {
        if (_gone) return;
        _gone = true;
        LoungeLog.Info("room detail: the room left the list"); // #151: the facts keep the last listed state
        if (_mode == Mode.Confirm) SetMode(Mode.Detail);
        else if (_mode == Mode.Detail) Render();
        // A running match goes on: after the restart the Lounge says the room is gone.
    }

    /// <summary>A line above the verdict, e.g. "restarted, but the mods still differ" after a resumed join.</summary>
    public void SetNotice(string? text)
    {
        _notice = text;
        if (_mode == Mode.Detail) Render();
    }

    // ───────────────────────────── modes ─────────────────────────────

    private void SetMode(Mode mode)
    {
        Control? focused = Root.GetViewport()?.GuiGetFocusOwner();
        bool hadFocus = focused != null && Root.IsAncestorOf(focused);
        _mode = mode;
        if (mode == Mode.Detail)
        {
            _plan = null;
            _runner = null;
        }
        Render();
        if (hadFocus || focused == null)
        {
            Control target = DefaultFocus;
            Callable.From(() =>
            {
                if (GodotObject.IsInstanceValid(target) && target.IsVisibleInTree()) target.GrabFocus();
            }).CallDeferred();
        }
    }

    private void OnBack()
    {
        switch (_mode)
        {
            case Mode.Detail:
                _onClose();
                break;
            case Mode.Confirm:
            case Mode.Failed:
            case Mode.Hide:
                SetMode(Mode.Detail);
                break;
            case Mode.Progress:
                OnCancel();
                break;
        }
    }

    private void OnClose()
    {
        if (_mode == Mode.Detail) _onClose();
        else if (_mode != Mode.Progress) SetMode(Mode.Detail);
    }

    private void OnCancel()
    {
        if (_mode is Mode.Confirm or Mode.Hide) SetMode(Mode.Detail);
        else if (_mode == Mode.Progress && _runner is { CanCancel: true }) _runner.Cancel();
    }

    /// <summary>[Match Mods]: work out the plan and show it for confirmation (§6.3).</summary>
    private void StartConfirm()
    {
        if (_mode != Mode.Detail || Entry.Check.Verdict != JoinVerdict.NeedsModSync || Entry.Check.Mods == null) return;
        SyncPlanResult result = SyncPlanner.Create(Entry.Room, Entry.Check.Mods, GameFacts.InstalledMods());
        if (result.Plan == null)
        {
            LoungeLog.Info($"sync: no plan for lobby {Entry.Room.LobbyId}: {result.Problem} {result.ProblemModId}");
            UiKit.Popup(LoungeText.Get("POPUP.cantJoin"), result.Problem == SyncPlanProblem.OtherWorkshopItem
                ? LoungeText.Format("SYNC.problem.otherItem", ("id", LoungeText.EscapeBbcode(result.ProblemModId ?? "")))
                : LoungeText.Get("DETAIL.blocked"));
            return;
        }
        _plan = result.Plan;
        _workshop = null;
        _workshopFailed = false;
        SetMode(Mode.Confirm);
        if (_plan.Downloads.Count > 0) LoungeTasks.Run(QueryWorkshopAsync(_plan), "Workshop details");
    }

    private async Task QueryWorkshopAsync(SyncPlan plan)
    {
        IReadOnlyDictionary<ulong, WorkshopItemInfo>? info = null;
        try
        {
            info = await Workshop.QueryAsync(plan.Downloads.Select(d => d.WorkshopId ?? 0).ToList());
        }
        catch (Exception e)
        {
            LoungeLog.Warn("sync: Workshop details failed: " + e.Message);
        }
        if (!GodotObject.IsInstanceValid(Root) || !ReferenceEquals(plan, _plan) || _mode != Mode.Confirm) return;
        _workshop = info;
        _workshopFailed = info == null;
        Render();
    }

    /// <summary>[Match and Join]: run the transaction (§6.4) and follow it live.</summary>
    private void StartSync()
    {
        if (_mode != Mode.Confirm || _plan == null || !GoAllowed()) return;
        _runner = new SyncRunner(_plan, RoomRow.TitleText(Entry.Room));
        _runner.Progress.Changed += () =>
        {
            if (GodotObject.IsInstanceValid(Root) && _mode == Mode.Progress) Render();
        };
        SetMode(Mode.Progress);
        LoungeTasks.Run(RunAsync(_runner), "mod sync");
    }

    private async Task RunAsync(SyncRunner runner)
    {
        SyncOutcome outcome = await runner.RunAsync();
        if (!GodotObject.IsInstanceValid(Root) || !ReferenceEquals(runner, _runner)) return;
        switch (outcome)
        {
            case SyncOutcome.Cancelled:
                SetMode(Mode.Detail);
                break;
            case SyncOutcome.Failed:
                SetMode(Mode.Failed);
                break;
            default:
                Render(); // restarting: the process ends
                break;
        }
    }

    /// <summary>"When you leave this room": ask → always go back → always keep → ask.</summary>
    private void CyclePolicy()
    {
        try
        {
            SpireLounge.Host.LoungeSettings s = SpireLounge.Host.LoungeSettings.Current;
            s.ReturnPolicy = s.ReturnPolicy switch
            {
                RevertPolicy.Ask => RevertPolicy.Always,
                RevertPolicy.Always => RevertPolicy.Never,
                _ => RevertPolicy.Ask,
            };
            s.Save();
            LoungeLog.Info("leaving a matched room: " + s.ReturnPolicy);
            UpdatePolicyLabel();
        }
        catch (Exception e)
        {
            LoungeLog.Error("return policy change failed: " + e);
        }
    }

    private void UpdatePolicyLabel() => UiKit.SetText(_policyLabel,
        LoungeText.Format("SYNC.returnPolicy", ("choice", LoungeText.Get("RETURN." + SpireLounge.Host.LoungeSettings.Current.ReturnPolicy))));

    /// <summary>Every download is on the Workshop (or Steam couldn't say; the download will tell).</summary>
    private bool GoAllowed() => _plan != null && !UnavailableDownloads().Any();

    private IEnumerable<SyncLine> UnavailableDownloads() =>
        _plan == null || _workshop == null
            ? Enumerable.Empty<SyncLine>()
            : _plan.Downloads.Where(d => !_workshop.TryGetValue(d.WorkshopId ?? 0, out WorkshopItemInfo? i) || !i.Available);

    // ───────────────────────────── content ─────────────────────────────

    private void Render()
    {
        RoomInfo r = Entry.Room;
        UiKit.SetText(_title, RoomRow.TitleText(r));
        UiKit.SetText(_facts, Facts(Entry));
        RenderMembers(r);
        string? rule = RoomRuleText.Detail(Entry.Check.Rule);
        _rule.Visible = rule != null;
        UiKit.SetText(_rule, rule ?? "");
        ClearTable();
        _policyButton.Visible = _mode == Mode.Confirm;
        if (_policyButton.Visible) UpdatePolicyLabel();

        switch (_mode)
        {
            case Mode.Detail:
                RenderDetail();
                break;
            case Mode.Confirm:
                RenderConfirm();
                break;
            case Mode.Progress:
                RenderProgress();
                break;
            case Mode.Failed:
                RenderFailed();
                break;
            case Mode.Hide:
                RenderHide();
                break;
        }

        _hideButton.Visible = _mode == Mode.Detail && CanHide;
        RefreshAskButton();
        if (_hideButton.Visible) UiKit.SetText(_hideLabel, LoungeText.Get(IsBlockedHost(HostId) ? "DETAIL.unhide" : "DETAIL.hide"));
    }

    /// <summary>
    /// [Ask the Host] / [Back to Your Question]. #85 (test-037 MC2-noask): also when the ask conversation changes (the
    /// chat's tabs), not only when the list refreshes — sent away, the button goes at once.
    /// </summary>
    public void RefreshAskButton()
    {
        _askButton.Visible = _mode == Mode.Detail && !_gone && SpireLounge.Chat.AskSession.CanAsk(Entry.Room);
        if (_askButton.Visible)
        {
            UiKit.SetText(_askLabel, LoungeText.Get(SpireLounge.Chat.AskSession.IsAsking(Entry.Room.LobbyId) ? "ROOMCHAT.askOpen" : "ROOMCHAT.ask"));
        }
    }

    private void RenderHide()
    {
        string name = RoomRow.HostText(Entry.Room);
        SetVerdict(LoungeText.Format("HIDE.ask", ("name", name)), UiKit.Warn, LoungeText.Get("HIDE.hint"));
        ShowButtons(left: _sessionButton, right: _cancelButton, middle: _alwaysButton);
    }

    private void RenderDetail()
    {
        RoomInfo r = Entry.Room;
        JoinCheck check = Entry.Check;
        (string verdict, Color color, string hint) = _gone
            ? (LoungeText.Get("DETAIL.gone"), UiKit.Dim, "")
            : Verdict(check, r);
        if (!_gone && _notice != null) hint = hint.Length > 0 ? _notice + "\n" + hint : _notice;
        // A room that takes lower unlocks, above this player's (#58): they join and play the host's ascension.
        if (!_gone && AboveMyUnlock(r) is { } above) hint = hint.Length > 0 ? above + "\n" + hint : above;
        // A blocked host room, found by its code (#26, #64).
        if (CanHide && IsBlockedHost(HostId)) hint = hint.Length > 0 ? LoungeText.Get("DETAIL.hiddenNote") + "\n" + hint : LoungeText.Get("DETAIL.hiddenNote");
        SetVerdict(verdict, color, hint);
        if (check.Mods != null && !r.NeedsNewerLounge) FillTable(check.Mods);

        // A friend's room without Lounge data (#24) can only be tried: the game's handshake decides.
        bool canJoin = !_gone && check.Verdict is JoinVerdict.Joinable or JoinVerdict.NoLoungeInfo;
        bool canSync = !_gone && check.Verdict == JoinVerdict.NeedsModSync;
        ShowButtons(left: canJoin ? _joinButton : canSync ? _syncButton : null, right: _closeButton);
    }

    private void RenderConfirm()
    {
        SyncPlan plan = _plan!;
        int count = plan.ChangeCount;
        List<SyncLine> unavailable = UnavailableDownloads().ToList();
        if (unavailable.Count > 0)
        {
            SetVerdict(LoungeText.Get("SYNC.unavailable"), UiKit.Bad, LoungeText.Get("SYNC.unavailableHint"));
        }
        else
        {
            var hint = new List<string> { LoungeText.Get("SYNC.restarting"), LoungeText.Get("SYNC.snapshot") };
            if (plan.Downloads.Count > 0) hint.Add(DownloadSummary(plan));
            SetVerdict(LoungeText.Count("SYNC.lead", count), UiKit.Warn, string.Join("\n", hint));
        }

        _table.AddChild(Section(LoungeText.Get("DETAIL.gameplay")));
        foreach (SyncLine l in plan.Lines)
        {
            (string kind, Color color) = ActionText(l.Action);
            _table.AddChild(Line(kind, color, LineName(l), l.Version, ConfirmNote(l), l.Action == SyncAction.Keep ? UiKit.Dim : UiKit.Muted));
        }

        _goButton.Visible = true;
        if (GoAllowed()) _goButton.Enable();
        else _goButton.Disable();
        ShowButtons(left: _goButton, right: _cancelButton);
    }

    private void RenderProgress()
    {
        SyncProgress p = _runner!.Progress;
        string step = LoungeText.Get("SYNC.step." + p.Step);
        SetVerdict(LoungeText.Format("SYNC.progress", ("step", step), ("percent", p.OverallPercent)), UiKit.Warn,
            p.Step == SyncStep.RestartAndJoin ? LoungeText.Get("SYNC.restarting") : LoungeText.Get("SYNC.keepOpen") + "\n" + LoungeText.Get("SYNC.thenCloses"));
        FillProgressTable(p);
        ShowButtons(left: null, right: _runner.CanCancel ? _cancelButton : null);
    }

    private void RenderFailed()
    {
        SyncProgress? p = _runner?.Progress;
        string reason = p?.StepError is { } key ? LoungeText.Get("SYNC.fail." + key) : LoungeText.Get("SYNC.failedLine");
        bool wrongVersion = p != null && p.Lines.Any(l => l.Error == SyncLineError.WrongVersion);
        string hint = p?.StepError is SyncRunner.Reason.Settings or SyncRunner.Reason.Restart
            ? reason
            : reason + "\n" + LoungeText.Get(wrongVersion ? "SYNC.unchangedVersion" : "SYNC.unchanged");
        SetVerdict(LoungeText.Get("SYNC.failed"), UiKit.Bad, hint);
        if (p != null) FillProgressTable(p);
        ShowButtons(left: null, right: _closeButton);
    }

    private void SetVerdict(string text, Color color, string hint)
    {
        UiKit.SetText(_verdict, text);
        _verdict.AddThemeColorOverride("font_color", color);
        _hint.Visible = hint.Length > 0;
        UiKit.SetText(_hint, hint);
    }

    /// <summary>
    /// Shows the buttons at the bottom: a primary one on the left and the other on the right, or one alone in the
    /// middle; with <paramref name="middle"/>, three in the list's three places.
    /// </summary>
    private void ShowButtons(NButton? left, NButton? right, NButton? middle = null)
    {
        foreach (NButton b in AllButtons)
        {
            b.Visible = b == left || b == right || b == middle;
        }
        if (middle != null && left != null && right != null)
        {
            UiKit.Place(left, 0.5f, 1, 0.5f, 1, -492, -167, -177, -89);
            UiKit.Place(middle, 0.5f, 1, 0.5f, 1, -157, -167, 158, -89);
            UiKit.Place(right, 0.5f, 1, 0.5f, 1, 178, -167, 493, -89);
        }
        else if (left != null && right != null)
        {
            UiKit.Place(left, 0.5f, 1, 0.5f, 1, -335, -167, -20, -89);
            UiKit.Place(right, 0.5f, 1, 0.5f, 1, 20, -167, 335, -89);
        }
        else if ((left ?? right) is { } only)
        {
            UiKit.Place(only, 0.5f, 1, 0.5f, 1, -157, -167, 158, -89);
        }
    }

    /// <summary>"Quillby (friend)", or for someone this player ran with (#27) "Quillby (played together, 3 h ago)".</summary>
    private static string HostFact(RoomEntry e, string host)
    {
        if (e.HostIsFriend) return LoungeText.Format("DETAIL.friendHost", ("name", host));
        if (e.HostIsRecent && SpireLounge.Host.RecentPlayerStore.Current.Find(e.Room.HostSteamId) is { } p)
        {
            string ago = RecentPlayersPanel.AgoText(p.LastUnix, Steamworks.SteamUtils.GetServerRealTime());
            return LoungeText.Format("DETAIL.recentHost", ("name", host), ("ago", ago));
        }
        return host;
    }

    private static string Facts(RoomEntry e)
    {
        RoomInfo r = e.Room;
        string host = RoomRow.HostText(r);
        var parts = new List<string> { HostFact(e, host) };
        // Friends in a room someone else hosts (#24).
        List<string> friends = r.HasLoungeData
            ? r.FriendsInRoom.Where(id => id != r.HostSteamId).Select(LoungeDirectory.PlayerName).Where(n => n.Length > 0).ToList()
            : new List<string>();
        if (friends.Count > 0) parts.Add(LoungeText.Format("DETAIL.friendsIn", ("names", string.Join(", ", friends))));
        if (!r.HasLoungeData)
        {
            parts.Add(RoomDisplay.Players(r.Members, r.MaxMembers));
            return string.Join("  ·  ", parts.Where(p => p.Length > 0));
        }
        // Not listed: code only, or (no code) a friends-only room read through a friend's Steam status (#24).
        if (!r.Listed) parts.Add(LoungeText.Get(r.Code.Length > 0 ? "DETAIL.unlisted" : "DETAIL.friendsOnly"));
        if (!r.NeedsNewerLounge)
        {
            parts.Add(RoomRow.ModeText(r));
            parts.Add("A" + r.Ascension);
        }
        parts.Add(RoomDisplay.Players(r.Members, r.MaxMembers));
        if (!r.NeedsNewerLounge) parts.Add(LoungeText.Get(r.RoomChat ? "DETAIL.chatOn" : "DETAIL.chatOff")); // #151: the room's chat switch
        if (e.PingMs is { } ms && ms >= 0) parts.Add($"{ms} ms");
        if (r.Characters.Count > 0) parts.Add(string.Join(", ", RoomDisplay.ShownCharacters(r.Characters, r.Members).Select(RoomRow.CharacterText))); // #102
        return string.Join("  ·  ", parts.Where(p => p.Length > 0));
    }

    /// <summary>
    /// "Players: Ironside A10 · Moonfox A3" (#58), and whether the host takes lower unlocks; null when the host
    /// published neither (an older Lounge, a saved run's lobby).
    /// </summary>
    private static (string Format, IReadOnlyList<MemberView> Players, string? Lower)? Members(RoomInfo r)
    {
        if (!r.HasLoungeData || r.NeedsNewerLounge) return null;
        IReadOnlyList<MemberView> players = RoomDisplay.MemberViews(r.MemberUnlocks, r.MemberLanguages, r.MemberCountries);
        // #65: "Players: Ironside KO 🇰🇷 A10 · Moonfox EN A3"; a host older than 0.23.0 keeps #58's unlock-only line.
        string format = LoungeText.Get(r.MemberLanguages.Count > 0 || r.MemberCountries.Count > 0 ? "MEMBERS.list" : "ASC.members");
        string? lower = r.AllowsLowerUnlock && r.Stage == RoomStage.Lobby && RoomModes.UsesMultiplayerAscension(r.Mode, r.CustomMode) // #124
            ? LoungeText.Get("DETAIL.allowsLower")
            : null;
        if (players.Count == 0 && lower == null) return null;
        return (format, players, lower);
    }

    private static string MemberName(RoomInfo r, ulong id)
    {
        string name = LoungeDirectory.PlayerName(id);
        if (name.Length == 0 && id == r.HostSteamId) name = RoomRow.HostText(r);
        if (name.Length == 0) Steamworks.SteamFriends.RequestUserInformation(new Steamworks.CSteamID(id), true); // next refresh
        return name.Length > 0 ? name : "?";
    }

    /// <summary>
    /// The "Players:" line (#58, #65, #77): each player as a <see cref="NameTag"/> (name · language · flag) and their
    /// unlock, wrapping onto a second line when long. Rebuilt only when what it shows changed.
    /// </summary>
    private void RenderMembers(RoomInfo r)
    {
        var members = Members(r);
        var names = members?.Players.Select(p => MemberName(r, p.SteamId)).ToList() ?? new List<string>();
        string shown = members is { } m
            ? m.Format + "|" + string.Join(";", m.Players.Select((p, i) => $"{p.SteamId}:{names[i]}:{p.Language}:{p.Country}:{p.Unlock}")) + "|" + m.Lower
            : "";
        _members.Visible = members != null;
        if (shown == _membersShown) return;
        _membersShown = shown;
        foreach (Node child in _members.GetChildren())
        {
            _members.RemoveChild(child);
            child.QueueFree();
        }
        if (members is not { } v) return;

        Label Part(string text, Color color) =>
            UiKit.Label(text, UiKit.RegularFont, 22, color, minSize: 14, outline: 6, outlineColor: new Color(0, 0, 0, 0.45f));

        int at = v.Format.IndexOf("{list}", StringComparison.Ordinal);
        string before = at >= 0 ? v.Format.Substring(0, at) : v.Format + " ";
        string after = at >= 0 ? v.Format.Substring(at + "{list}".Length) : "";
        if (v.Players.Count > 0 && before.Trim().Length > 0) _members.AddChild(Part(before.TrimEnd(), UiKit.Muted));
        for (int i = 0; i < v.Players.Count; i++)
        {
            MemberView p = v.Players[i];
            var tag = new NameTag(Part("", UiKit.Muted), () => Part("", UiKit.Muted), flagHeight: 14); // #72 (test-035): as tall as the letters, like the chat's and the lobby's flags;
            tag.Set(p.SteamId, names[i], p.Language, p.Country);
            if (p.Unlock is { } u) tag.Root.AddChild(Part("A" + u, UiKit.Muted));
            if (i < v.Players.Count - 1) tag.Root.AddChild(Part("·", UiKit.Dim));
            // #72: the tag opens the name menu (profile, add friend, block), with a controller too.
            ulong id = p.SteamId;
            string name = names[i];
            var seen = new PersonTag(id, MemberLanguages.Of(r.MemberLanguages, id), p.Country);
            Vector2 size = tag.Root.GetCombinedMinimumSize() + new Vector2(10, 8);
            _members.AddChild(PlayerMenu.Focusable(tag.Root, new Vector2(Math.Max(size.X, 40), Math.Max(size.Y, 36)),
                () => new PlayerMenuTarget(id, name == "?" ? "" : name, BlockSource.RoomDetail, seen), nodeName: "Member" + i, grow: true));
        }
        if (v.Players.Count > 0 && after.Trim().Length > 0) _members.AddChild(Part(after.Trim(), UiKit.Muted));
        if (v.Lower != null) _members.AddChild(Part((v.Players.Count > 0 ? "·  " : "") + v.Lower, UiKit.Muted));
    }

    /// <summary>The room plays above this player's unlock, and its host takes lower unlocks (#58): what joining means.</summary>
    private static string? AboveMyUnlock(RoomInfo r)
    {
        if (GameFacts.MaxMultiplayerAscension() is not int mine) return null;
        var me = new LocalProfile { SteamId = 0, GameVersion = "", DbHash = 0, MaxAscension = mine };
        return Compatibility.PlaysAboveUnlock(r, me)
            ? LoungeText.Format("DETAIL.aboveUnlock", ("n", r.Ascension), ("mine", mine))
            : null;
    }

    /// <summary>This player's unlock for the room's run: the multiplayer one, Blitz's own in a Blitz run (#124).</summary>
    private static int? MyUnlockFor(RoomInfo r) => Compatibility.MyUnlockFor(r, new LocalProfile
    {
        SteamId = 0, GameVersion = "", DbHash = 0,
        MaxAscension = GameFacts.MaxMultiplayerAscension(),
        MaxBlitzAscension = GameCompat.MyMaxBlitzAscension(),
    });

    private static (string Text, Color Color, string Hint) Verdict(JoinCheck check, RoomInfo r)
    {
        ModDiffResult? mods = check.Mods;
        string order = mods is { OrderDiffers: true } ? LoungeText.Get("DETAIL.order") : "";
        switch (check.Verdict)
        {
            case JoinVerdict.Joinable:
                return (LoungeText.Get("DETAIL.ready"), UiKit.Good, order);
            case JoinVerdict.Full:
                return (LoungeText.Get("POPUP.full"), UiKit.Dim, order);
            case JoinVerdict.NeedsModSync:
                return (LoungeText.Count("DETAIL.needSync", check.ChangeCount), UiKit.Warn, LoungeText.Get("DETAIL.needSyncHint"));
            case JoinVerdict.ModsIncompatible:
                return (LoungeText.Get("DETAIL.blocked"), UiKit.Bad, mods is { ListKnown: false } ? LoungeText.Get("DETAIL.unknown") : "");
            case JoinVerdict.ContentDiffers:
                return (LoungeText.Get("POPUP.cantJoin"), UiKit.Bad, LoungeText.Get("POPUP.content"));
            case JoinVerdict.GameVersionDiffers:
                return (LoungeText.Get("POPUP.cantJoin"), UiKit.Bad,
                    LoungeText.Format("POPUP.version", ("host", BranchText.Version(r.Branch, r.GameVersion)), ("mine", BranchText.Mine)));
            case JoinVerdict.NeedsNewerLounge:
                return (LoungeText.Get("POPUP.cantJoin"), UiKit.Bad, LoungeText.Get("POPUP.protocol"));
            case JoinVerdict.NoLoungeInfo:
                return (LoungeText.Get("DETAIL.noInfo"), UiKit.Cream, LoungeText.Get("DETAIL.noInfoHint"));
            case JoinVerdict.CharacterLocked:
                return (LoungeText.Get("POPUP.cantJoin"), UiKit.Bad, RoomRuleText.Block(check.Rule));
            case JoinVerdict.AscensionLocked:
                return (LoungeText.Get("POPUP.cantJoin"), UiKit.Bad, LoungeText.Format("DETAIL.ascensionLocked",
                    ("n", r.Ascension), ("mine", MyUnlockFor(r) ?? 0)));
            case JoinVerdict.ModeLocked: // #124; #182: and what opens it
                return (LoungeText.Get("POPUP.cantJoin"), UiKit.Bad, RoomRow.ModeLockedText(r.Mode));
            case JoinVerdict.Kicked:
                return (LoungeText.Get("POPUP.cantJoin"), UiKit.Bad, LoungeText.Get("KICK.popup")); // the words the game's popup used (#65)
            default:
                return ("", UiKit.Dim, "");
        }
    }

    /// <summary>Things to do first (what blocks, then what the Lounge would change), then what already matches; then convenience mods.</summary>
    private void FillTable(ModDiffResult mods)
    {
        if (mods.ListKnown)
        {
            _table.AddChild(Section(LoungeText.Get("DETAIL.gameplay")));
            if (mods.Gameplay.Count == 0)
            {
                _table.AddChild(Note(LoungeText.Get("DETAIL.noGameplay")));
            }
            foreach (ModChange c in mods.Gameplay.OrderBy(c => SortKey(c.Kind)))
            {
                (string kind, Color color) = KindText(c.Kind);
                string version = c.Kind == ModChangeKind.Disable ? c.MyVersion ?? "" : c.HostVersion ?? "";
                _table.AddChild(Line(kind, color, c.Id, version, NoteText(c)));
            }
        }

        List<HostOtherMod> other = mods.HostOtherMods.Where(o => o.Mod.Id != LoungeModId).ToList();
        if (other.Count > 0)
        {
            _table.AddChild(Section(LoungeText.Get("DETAIL.other")));
            foreach (HostOtherMod o in other)
            {
                // #92 (test-039): no empty kind column in front, and a word where I don't have it (the cell was blank).
                _table.AddChild(Line(null, UiKit.Dim, o.Mod.Id, o.Mod.Version, LoungeText.Get(o.IHaveIt ? "DIFF.note.haveIt" : "DIFF.note.notMine"), o.IHaveIt ? UiKit.Good : UiKit.Muted));
            }
        }
    }

    private void FillProgressTable(SyncProgress p)
    {
        _table.AddChild(Section(LoungeText.Get("DETAIL.gameplay")));
        foreach (SyncLineProgress l in p.Lines)
        {
            (string kind, Color color) = ActionText(l.Line.Action);
            (string status, Color statusColor) = StatusText(l);
            _table.AddChild(Line(kind, color, LineName(l.Line), l.Line.Version, status, statusColor));
        }
    }

    private void ClearTable()
    {
        foreach (Node child in _table.GetChildren())
        {
            _table.RemoveChild(child);
            child.QueueFree();
        }
    }

    private static int SortKey(ModChangeKind k) => k switch
    {
        ModChangeKind.ManualInstall => 0,
        ModChangeKind.HostOutdated => 1,
        ModChangeKind.Download => 2,
        ModChangeKind.Update => 3,
        ModChangeKind.Enable => 4,
        ModChangeKind.Disable => 5,
        _ => 6,
    };

    public static (string Text, Color Color) KindText(ModChangeKind k) => k switch
    {
        ModChangeKind.Match => (LoungeText.Get("DIFF.match"), UiKit.Good),
        ModChangeKind.Enable => (LoungeText.Get("DIFF.enable"), UiKit.Warn),
        ModChangeKind.Disable => (LoungeText.Get("DIFF.disable"), UiKit.Warn),
        ModChangeKind.Download => (LoungeText.Get("DIFF.download"), UiKit.Warn),
        ModChangeKind.Update => (LoungeText.Get("DIFF.update"), UiKit.Warn),
        ModChangeKind.HostOutdated => (LoungeText.Get("DIFF.hostOutdated"), UiKit.Bad),
        ModChangeKind.ManualInstall => (LoungeText.Get("DIFF.manual"), UiKit.Bad),
        _ => ("", UiKit.Dim),
    };

    private static (string Text, Color Color) ActionText(SyncAction a) => a switch
    {
        SyncAction.Download => (LoungeText.Get("DIFF.download"), UiKit.Warn),
        SyncAction.Update => (LoungeText.Get("DIFF.update"), UiKit.Warn),
        SyncAction.Enable => (LoungeText.Get("DIFF.enable"), UiKit.Warn),
        SyncAction.Disable => (LoungeText.Get("DIFF.disable"), UiKit.Warn),
        _ => (LoungeText.Get("DIFF.match"), UiKit.Good),
    };

    private static string NoteText(ModChange c) => c.Kind switch
    {
        ModChangeKind.Enable => LoungeText.Get("DIFF.note.enable"),
        ModChangeKind.Disable => LoungeText.Get("DIFF.note.disable"),
        ModChangeKind.Download => LoungeText.Get("DIFF.note.download"),
        ModChangeKind.Update => LoungeText.Format("DIFF.note.update", ("mine", c.MyVersion ?? "")),
        ModChangeKind.HostOutdated => LoungeText.Format("DIFF.note.hostOutdated", ("mine", c.MyVersion ?? "")),
        ModChangeKind.ManualInstall => c.MyVersion != null
            ? LoungeText.Format("DIFF.note.manualMine", ("mine", c.MyVersion))
            : LoungeText.Get("DIFF.note.manual"),
        _ => "",
    };

    /// <summary>The mod id, with the Workshop title when Steam gave one and it says something else.</summary>
    private string LineName(SyncLine l)
    {
        if (l.WorkshopId is { } ws && _workshop != null && _workshop.TryGetValue(ws, out WorkshopItemInfo? info)
            && info.Title.Length > 0 && !string.Equals(info.Title, l.Id, StringComparison.OrdinalIgnoreCase))
        {
            return l.Id + "  (" + info.Title + ")";
        }
        return l.Id;
    }

    private string ConfirmNote(SyncLine l)
    {
        switch (l.Action)
        {
            case SyncAction.Download:
            case SyncAction.Update:
            {
                string mine = l.Action == SyncAction.Update ? LoungeText.Format("DIFF.note.update", ("mine", l.MyVersion ?? "")) + "  ·  " : "";
                if (_workshopFailed || _workshop == null) return mine + LoungeText.Get(_workshopFailed ? "DIFF.note.download" : "SYNC.note.asking");
                if (!_workshop.TryGetValue(l.WorkshopId ?? 0, out WorkshopItemInfo? info) || !info.Available) return LoungeText.Get("SYNC.err.Unavailable");
                return mine + LoungeText.Format("SYNC.note.size", ("size", Size(info.SizeBytes)));
            }
            case SyncAction.Enable:
                return LoungeText.Get("DIFF.note.enable");
            case SyncAction.Disable:
                return LoungeText.Get("DIFF.note.disable");
            default:
                return "";
        }
    }

    private string DownloadSummary(SyncPlan plan)
    {
        if (_workshop == null) return LoungeText.Format("SYNC.downloads", ("count", plan.Downloads.Count), ("size", "..."));
        ulong total = 0;
        foreach (SyncLine d in plan.Downloads)
        {
            if (_workshop.TryGetValue(d.WorkshopId ?? 0, out WorkshopItemInfo? i)) total += i.SizeBytes;
        }
        return LoungeText.Format("SYNC.downloads", ("count", plan.Downloads.Count), ("size", total > 0 ? Size(total) : "?"));
    }

    private static (string Text, Color Color) StatusText(SyncLineProgress l) => l.Status switch
    {
        SyncLineStatus.Waiting => (LoungeText.Get(l.Line.NeedsDownload ? "SYNC.line.waiting" : "SYNC.line.later"), UiKit.Dim),
        SyncLineStatus.Subscribing => (LoungeText.Get("SYNC.line.subscribing"), UiKit.Cream),
        SyncLineStatus.Downloading => (l.BytesTotal > 0
            ? LoungeText.Format("SYNC.line.downloadingSize", ("percent", l.Percent), ("done", Size(l.BytesDone)), ("total", Size(l.BytesTotal)))
            : LoungeText.Format("SYNC.line.downloading", ("percent", l.Percent)), UiKit.Cream),
        SyncLineStatus.Installed => (LoungeText.Get("SYNC.line.installed"), UiKit.Good),
        SyncLineStatus.WillEnable => (LoungeText.Get("SYNC.line.willEnable"), UiKit.Good),
        SyncLineStatus.WillDisable => (LoungeText.Get("SYNC.line.willDisable"), UiKit.Good),
        SyncLineStatus.Kept => (LoungeText.Get("SYNC.line.kept"), UiKit.Dim),
        SyncLineStatus.Failed => (l.Error == SyncLineError.WrongVersion
            ? LoungeText.Format("SYNC.err.WrongVersion", ("found", l.FoundVersion ?? "?"), ("host", l.Line.Version))
            : LoungeText.Get("SYNC.err." + l.Error), UiKit.Bad),
        _ => ("", UiKit.Dim),
    };

    /// <summary>"12.4 MB", "830 KB".</summary>
    private static string Size(ulong bytes)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (bytes >= 1024UL * 1024 * 1024) return (bytes / (1024.0 * 1024 * 1024)).ToString("0.0", inv) + " GB";
        if (bytes >= 1024UL * 1024) return (bytes / (1024.0 * 1024)).ToString("0.0", inv) + " MB";
        return Math.Max(1, bytes / 1024).ToString(inv) + " KB";
    }

    // ───────────────────────────── building blocks ─────────────────────────────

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

    private static Control Section(string text)
    {
        var box = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        box.AddThemeConstantOverride("margin_top", 12);
        box.AddThemeConstantOverride("margin_bottom", 2);
        box.AddChild(UiKit.Label(text, UiKit.BoldFont, 22, UiKit.Gold, minSize: 14, outline: 8, outlineColor: UiKit.GoldOutline));
        return box;
    }

    private static Label Note(string text) =>
        UiKit.Label(text, UiKit.RegularFont, 21, UiKit.Muted, minSize: 14, outline: 6, outlineColor: new Color(0, 0, 0, 0.45f));

    /// <summary>
    /// One table row. It takes focus (with a faint highlight), so a controller or the arrow keys move through the
    /// table and the scroll container follows; the mouse wheel scrolls it as usual.
    /// </summary>
    private static Control Line(string? kind, Color kindColor, string id, string version, string note, Color? noteColor = null)
    {
        var style = new StyleBoxFlat { BgColor = new Color(0, 0, 0, 0), ContentMarginLeft = 6, ContentMarginRight = 6 };
        var holder = new PanelContainer
        {
            FocusMode = Control.FocusModeEnum.All,
            MouseFilter = Control.MouseFilterEnum.Pass,
            CustomMinimumSize = new Vector2(0, 36),
        };
        holder.AddThemeStyleboxOverride("panel", style);
        holder.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        holder.Connect(Control.SignalName.FocusEntered, Callable.From(() => style.BgColor = new Color(UiKit.RowHoverTint, 0.45f)));
        holder.Connect(Control.SignalName.FocusExited, Callable.From(() => style.BgColor = new Color(0, 0, 0, 0)));

        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 12);
        if (kind != null) row.AddChild(Cell(kind, UiKit.BoldFont, kindColor, KindWidth)); // null: a table without the kind column
        Label name = Cell(id, UiKit.RegularFont, UiKit.Cream, 0);
        name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(name);
        row.AddChild(Cell(version, UiKit.RegularFont, UiKit.Cream, VersionWidth));
        row.AddChild(Cell(note, UiKit.RegularFont, noteColor ?? UiKit.Muted, NoteWidth));
        holder.AddChild(row);
        return holder;
    }

    private static Label Cell(string text, Font? font, Color color, int width)
    {
        Label l = UiKit.Label(text, font, 22, color, minSize: 14, outline: 6, outlineColor: new Color(0, 0, 0, 0.45f));
        l.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        l.MouseFilter = Control.MouseFilterEnum.Ignore;
        if (width > 0)
        {
            l.SetMeta(ColumnMeta, width);
            l.CustomMinimumSize = new Vector2(ColumnWidth(width), 0);
        }
        return l;
    }
}
