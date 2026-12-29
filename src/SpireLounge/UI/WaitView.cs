using System;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Audio;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using SpireLounge.Core;
using SpireLounge.Core.Chat;
using SpireLounge.Host;
using SpireLounge.Localization;
using SpireLounge.Wait;

namespace SpireLounge.UI;

/// <summary>
/// The wait on screen (#199), wherever the player goes meanwhile: nodes under the game root next to the chat
/// (<see cref="ChatWindow"/>), below the game's dialogs. Places: <see cref="WaitLayout"/>.
/// <list type="bullet">
/// <item><b>Menus</b>: the marker — the clock and "Waiting for a room", or the green tick and "Rooms: 2" once some fit
/// (gold words without the tick when each of them needs Match Mods, as in the list); a click goes to the Lounge — with ✕,
/// which ends the wait. The notice — the room's title, mode, ascension, players and [Join] — closes by itself and has no ✕,
/// so the only ✕ is the wait's. While no room is open, the marker counts the people who wait ("Waiting: 3") and the
/// notice may say that some of them would come ("1 more waiting", [Host a Room]). Both leave the screen while a run or a
/// lobby is on its way, or the game shows something over the menus: patch notes, a card at full size
/// (<see cref="LoungeMenu.MenusBusy"/>).</item>
/// <item><b>A single-player run</b>: a small line under the relic bar, and the notice in its place for a few seconds.
/// Neither takes the mouse or the focus: it only tells.</item>
/// </list>
/// Nothing runs while no wait does: the timer stops with it.
/// </summary>
internal sealed class WaitView
{
    public const string RootName = "SpireLoungeWait";
    public const string MarkerName = "LoungeWaitMarker";
    public const string StopName = "LoungeWaitStop";
    public const string NoticeName = "LoungeWaitNotice";
    public const string TitleName = "LoungeWaitTitle";
    public const string JoinName = "LoungeWaitJoin";
    public const string RunMarkerName = "LoungeWaitRunMarker";
    public const string RunNoticeName = "LoungeWaitRunNotice";

    /// <summary>The game's own tickbox sound, at the player's sound-effect volume: short, and nothing in a run uses it.</summary>
    private const string NoticeSound = "event:/sfx/ui/clicks/ui_checkbox_on";

    private const double TickSeconds = 0.25;

    /// <summary>Failed ticks in a row that end the wait: two seconds, longer than any change of screens.</summary>
    private const int FailedTicksToEnd = 8;

    private const int MarkerFontSize = 20;
    private const float Gap = 8;
    private const float MarkerCaptionLeft = 46;
    private const float HostWidth = 250;

    public static WaitView? Instance { get; private set; }

    public Control Root { get; }

    /// <summary>For the autotest kit: how often this wait's marker left the screen because the menus were busy.</summary>
    public int BusyHides { get; private set; }

    private int _failedTicks;
    private bool _failureLogged;

    private readonly Timer _timer;
    private readonly Control _marker;
    private readonly NButton _markerButton;
    private readonly Label _markerLabel;
    private readonly TextureRect _markerIcon;
    private readonly NButton _stop;
    private readonly Control _notice;
    private readonly RoomLine _noticeLine;
    private readonly NButton _join;
    private readonly Label _joinLabel;
    private readonly Control _runMarker;
    private readonly Label _runMarkerLabel;
    private readonly TextureRect _runMarkerIcon;
    private readonly Control _runNotice;
    private readonly RoomLine _runNoticeLine;

    /// <summary>Puts it under the game root, once (the first main menu: NGame exists then).</summary>
    public static void Attach()
    {
        if (Instance != null && GodotObject.IsInstanceValid(Instance.Root)) return;
        if (NGame.Instance is not { } game) return;
        Instance = new WaitView();
        game.AddChild(Instance.Root);
        // As the chat: above the reactions, below hover tips, dialogs and transitions.
        if (game.ReactionContainer is { } reactions && GodotObject.IsInstanceValid(reactions) && reactions.GetParent() == game)
        {
            game.MoveChild(Instance.Root, reactions.GetIndex() + 1);
        }
    }

    private WaitView()
    {
        Root = new Control { Name = RootName, MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false, ProcessMode = Node.ProcessModeEnum.Always };
        Root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        // ── menus: the marker ──
        _marker = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        Root.AddChild(_marker);
        float captionWidth = WaitLayout.MarkerWidth - WaitLayout.MarkerHeight - Gap;
        _markerButton = UiKit.TextButton("", new Vector2(captionWidth, WaitLayout.MarkerHeight), primary: false, () => Later(GoToLounge), out _markerLabel, MarkerFontSize);
        _markerButton.Name = MarkerName;
        _markerButton.FocusMode = Control.FocusModeEnum.None;
        _markerLabel.OffsetLeft = MarkerCaptionLeft;
        _markerLabel.OffsetRight = -12;
        _markerIcon = Icon(26);
        UiKit.Place(_markerIcon, 0, 0.5f, 0, 0.5f, 16, -13, 42, 13);
        _markerButton.AddChild(_markerIcon);
        _marker.AddChild(_markerButton);

        _stop = UiKit.TextButton("✕", new Vector2(WaitLayout.MarkerHeight, WaitLayout.MarkerHeight), primary: false, () => Later(() => WaitSession.Stop()), out Label cross, MarkerFontSize);
        _stop.Name = StopName;
        _stop.FocusMode = Control.FocusModeEnum.None;
        cross.OffsetLeft = cross.OffsetRight = 0;
        _stop.Position = new Vector2(captionWidth + Gap, 0);
        _stop.Connect(NClickableControl.SignalName.Focused, Callable.From<NClickableControl>(_ => Hint.ShowTip(_stop, LoungeText.Get("WAIT.stop"))));
        _stop.Connect(NClickableControl.SignalName.Unfocused, Callable.From<NClickableControl>(_ => Hint.HideTip(_stop)));
        _marker.AddChild(_stop);

        // ── menus: the notice ──
        _notice = Box(NoticeName, Control.MouseFilterEnum.Stop);
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", (int)WaitLayout.NoticeGap);
        UiKit.Place(row, 0, 0, 1, 1, WaitLayout.NoticeLeft, 4, -WaitLayout.NoticeRight, -4);
        _notice.AddChild(row);
        _noticeLine = new RoomLine(row, titleSize: 24, factsSize: 20);
        _join = UiKit.TextButton("", new Vector2(WaitLayout.JoinWidth, WaitLayout.NoticeHeight - 10), primary: true, () => Later(PressNotice), out _joinLabel, fontSize: 22);
        _join.Name = JoinName;
        _join.FocusMode = Control.FocusModeEnum.None;
        _join.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        row.AddChild(_join);

        // ── the run ──
        var small = new HBoxContainer { Name = RunMarkerName, MouseFilter = Control.MouseFilterEnum.Ignore };
        small.AddThemeConstantOverride("separation", 6);
        _runMarkerIcon = Icon(20);
        small.AddChild(_runMarkerIcon);
        _runMarkerLabel = UiKit.Label("", UiKit.BoldFont, 18, UiKit.Muted, minSize: 14, outline: 8, outlineColor: new Color(0, 0, 0, 0.6f));
        small.AddChild(_runMarkerLabel);
        _runMarker = small;
        Root.AddChild(_runMarker);

        _runNotice = Box(RunNoticeName, Control.MouseFilterEnum.Ignore);
        var lines = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
        lines.AddThemeConstantOverride("separation", 0);
        UiKit.Place(lines, 0, 0, 1, 1, 16, 6, -12, -6);
        _runNotice.AddChild(lines);
        _runNoticeLine = new RoomLine(lines, titleSize: 22, factsSize: 18, narrow: true);

        _timer = new Timer { WaitTime = TickSeconds, Autostart = false, OneShot = false, ProcessMode = Node.ProcessModeEnum.Always };
        _timer.Connect(Timer.SignalName.Timeout, Callable.From(Tick));
        Root.AddChild(_timer);

        WaitSession.Changed += Show;
        WaitCrowd.Changed += Show;
        WaitSession.Noticed += _ => PlaySound();
        LoungeText.LanguageChanged += Relabel;
    }

    private static TextureRect Icon(float size) => new()
    {
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        CustomMinimumSize = new Vector2(size, size),
        MouseFilter = Control.MouseFilterEnum.Ignore,
    };

    private Control Box(string name, Control.MouseFilterEnum mouse)
    {
        var box = new Control { Name = name, MouseFilter = mouse, Visible = false };
        NinePatchRect bg = UiKit.Panel(new Color(0.07f, 0.16f, 0.19f, 0.97f)); // as the settings panel: no text shows through
        bg.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        box.AddChild(bg);
        Root.AddChild(box);
        return box;
    }

    /// <summary>
    /// The room in a notice: its title, then "Standard · A5 · 2/4", then "+2" for others that opened with it, then what the
    /// list warns of in its own words and colors: "Mods: 3", and the ping of a far room. What gives way when that is too
    /// long: <see cref="WaitLayout.ShareNotice"/>.
    /// </summary>
    private sealed class RoomLine
    {
        private const string Dot = "  ·  ";
        private const int MarkGap = 14;

        private readonly Label _title;
        private readonly Label? _mode;
        private readonly Label? _dot;
        private readonly Label _facts;
        private readonly Label _mods;
        private readonly Label _ping;

        /// <param name="narrow">The title has a line of its own: only the end of the facts goes, not what the list warns of.</param>
        public RoomLine(Container into, int titleSize, int factsSize, bool narrow = false)
        {
            _title = UiKit.Label("", UiKit.BoldFont, titleSize, UiKit.Cream, minSize: 16, outline: 6, outlineColor: new Color(0, 0, 0, 0.45f));
            _title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis; // the host wrote it: any length up to the title's limit
            _title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            into.AddChild(_title);
            var line = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            line.AddThemeConstantOverride("separation", MarkGap);
            into.AddChild(line);
            _facts = Fact("", factsSize);
            _facts.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            if (narrow)
            {
                _facts.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                line.AddChild(_facts);
            }
            else
            {
                _title.Name = TitleName;
                _mode = Fact("", factsSize);
                _mode.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
                _dot = Fact(Dot, factsSize);
                var facts = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
                facts.AddThemeConstantOverride("separation", 0);
                facts.AddChild(_mode);
                facts.AddChild(_dot);
                facts.AddChild(_facts);
                line.AddChild(facts);
            }
            _mods = UiKit.Label("", UiKit.BoldFont, factsSize, UiKit.Warn, minSize: 14, outline: 6, outlineColor: new Color(0, 0, 0, 0.45f));
            line.AddChild(_mods);
            _ping = UiKit.Label("", UiKit.RegularFont, factsSize, UiKit.Bad, minSize: 14, outline: 6, outlineColor: new Color(0, 0, 0, 0.45f));
            line.AddChild(_ping);
        }

        /// <summary>No room: words only, with nothing left of the room before.</summary>
        public void Set(string words)
        {
            UiKit.SetText(_title, words);
            _title.CustomMinimumSize = Vector2.Zero;
            foreach (Label? of in new[] { _mode, _dot, _facts, _mods, _ping })
            {
                if (of != null) of.Visible = false;
            }
        }

        public void Set(WaitNotice n)
        {
            _facts.Visible = true;
            RoomInfo r = n.Room.Room;
            UiKit.SetText(_title, RoomRow.TitleText(r));
            string mode = RoomRow.ModeText(r);
            string facts = $"A{r.Ascension}{Dot}{RoomDisplay.Players(r.Members, r.MaxMembers)}";
            if (n.More > 0) facts += $"{Dot}+{n.More}";
            if (_mode != null) UiKit.SetText(_mode, mode);
            UiKit.SetText(_facts, _mode != null ? facts : mode + Dot + facts);
            Mark(_mods, n.Room.Check.Verdict == JoinVerdict.NeedsModSync ? RoomRow.Status(n.Room.Check) : null);
            Mark(_ping, QuickJoin.IsFar(n.Room.PingMs) ? RoomRow.Ping(n.Room) : null);
            if (_mode != null && _dot != null) Share(_mode, _dot);
        }

        /// <summary>
        /// A container gives a label that can be cut no width of its own, so each gets what is its share. Again with every
        /// text and every language's font: <see cref="Relabel"/> comes through here.
        /// </summary>
        private void Share(Label mode, Label dot)
        {
            float marks = 0;
            foreach (Label mark in new[] { _mods, _ping })
            {
                if (mark.Visible) marks += MarkGap + UiKit.FullWidth(mark);
            }
            NoticeWidths w = WaitLayout.ShareNotice(UiKit.FullWidth(_title), UiKit.FullWidth(mode), UiKit.FullWidth(dot), UiKit.FullWidth(_facts), marks);
            mode.Visible = dot.Visible = w.Mode > 0;
            _title.CustomMinimumSize = new Vector2(w.Title, 0);
            mode.CustomMinimumSize = new Vector2(w.Mode, 0);
            _facts.CustomMinimumSize = new Vector2(w.Facts, 0);
        }

        private static Label Fact(string text, int size) =>
            UiKit.Label(text, UiKit.RegularFont, size, UiKit.Gold, minSize: 14, outline: 6, outlineColor: new Color(0, 0, 0, 0.45f));

        private static void Mark(Label label, (string Text, Color Color)? mark)
        {
            label.Visible = mark != null;
            if (mark is not { } m) return;
            UiKit.SetText(label, m.Text);
            label.AddThemeColorOverride(MegaCrit.Sts2.addons.mega_text.ThemeConstants.Label.FontColor, m.Color);
        }
    }

    // ───────────────────────────── state ─────────────────────────────

    private void Tick()
    {
        try
        {
            WaitSession.Tick();
            if (WaitSession.Request != null) Place();
            _failedTicks = 0;
        }
        catch (Exception e)
        {
            // Four times a second for up to three hours: one line, and an end when it stays that way.
            if (!_failureLogged) LoungeLog.Error("waiting: could not follow the game: " + e);
            _failureLogged = true;
            if (++_failedTicks >= FailedTicksToEnd) WaitSession.Stop(WaitEnd.Failed);
        }
    }

    private void Show()
    {
        if (!GodotObject.IsInstanceValid(Root)) return;
        bool on = WaitSession.Request != null;
        if (!on)
        {
            _timer.Stop();
            Hint.HideTip(_stop);
            Root.Visible = false;
            return;
        }
        if (_timer.IsStopped())
        {
            BusyHides = _failedTicks = 0;
            _failureLogged = false;
            _timer.Start();
        }
        Root.Visible = true;

        int rooms = WaitSession.Open.Count;
        string text = rooms > 0 ? LoungeText.Format("LIST.count", ("count", rooms))
            : WaitCrowd.Others > 0 ? LoungeText.Format("WAIT.people", ("count", WaitCrowd.Everyone))
            : LoungeText.Get("WAIT.on");
        // The list's marks: the green tick for a room to walk into, gold words without a picture for one that needs Match
        // Mods (those come last, so the first room tells whether there is any other).
        bool asIs = rooms > 0 && WaitSession.Open[0].Check.Verdict == JoinVerdict.Joinable;
        Texture2D? icon = rooms == 0 ? LoungeIcons.Recent : asIs ? LoungeIcons.Tick : null;
        Color color = rooms == 0 ? UiKit.Cream : asIs ? UiKit.Good : UiKit.Warn;
        foreach ((Label label, TextureRect image, Color tint) in new[] { (_markerLabel, _markerIcon, color), (_runMarkerLabel, _runMarkerIcon, rooms > 0 ? color : UiKit.Muted) })
        {
            UiKit.SetText(label, text);
            label.AddThemeColorOverride(MegaCrit.Sts2.addons.mega_text.ThemeConstants.Label.FontColor, tint);
            image.Texture = icon;
            image.SelfModulate = tint;
            image.Visible = icon != null;
        }
        _markerLabel.OffsetLeft = icon != null ? MarkerCaptionLeft : 12;
        if (WaitSession.Notice is { } n)
        {
            _noticeLine.Set(n);
            _runNoticeLine.Set(n);
            Caption(n.Room.Check.Verdict == JoinVerdict.NeedsModSync ? "DETAIL.sync" : "DETAIL.join", WaitLayout.JoinWidth);
        }
        else if (WaitSession.MoreWaiting is > 0 and var more)
        {
            _noticeLine.Set(LoungeText.Format("WAIT.more", ("count", more)));
            Caption("LIST.create", HostWidth);
        }
        Place();
    }

    /// <summary>The notice's button: [Join] and [Match Mods] leave the width to the room's title, [Host a Room] has longer words.</summary>
    private void Caption(string key, float width)
    {
        var size = new Vector2(width, WaitLayout.NoticeHeight - 10);
        if (_join.CustomMinimumSize != size)
        {
            _join.CustomMinimumSize = size;
            _join.PivotOffset = size / 2;
        }
        UiKit.SetText(_joinLabel, LoungeText.Get(key));
    }

    private void Relabel()
    {
        if (!GodotObject.IsInstanceValid(Root)) return;
        UiKit.RefreshFonts(Root);
        Show();
    }

    /// <summary>
    /// Shows the menus' pair or the run's, where this screen leaves room (<see cref="WaitLayout"/>). From the timer too:
    /// screens change and the relic bar grows without telling.
    /// </summary>
    private void Place()
    {
        NGame? game = NGame.Instance;
        bool notice = WaitSession.Notice != null;
        ChatRect? marker = null, noticeAt = null, runMarker = null, runNotice = null;
        bool inLounge = false;
        if (game?.CurrentRunNode is { } run)
        {
            // Null while the run is still being built: next tick.
            if (GodotObject.IsInstanceValid(run) && run.GlobalUi?.RelicInventory is { } relics && relics.IsNodeReady())
            {
                float bottom = relics.GetBottomOfInventory().Y;
                if (notice) runNotice = WaitLayout.RunNotice(bottom);
                else runMarker = WaitLayout.RunMarker(bottom);
            }
        }
        else if (LoungeMenu.MenusBusy())
        {
            // No press here could do anything: the screen under them is about to go, or is not what the player looks at.
            if (_marker.Visible) BusyHides++;
        }
        else if (game?.MainMenu is { } menu)
        {
            var top = menu.SubmenuStack.Peek();
            inLounge = top is NLoungeSubmenu;
            WaitScreen screen = WaitScreens.Of(top?.GetType().Name);
            marker = WaitLayout.Marker(screen, chatShown: ChatWindow.Instance is { } chat && GodotObject.IsInstanceValid(chat.Root) && chat.Root.Visible);
            if (notice || WaitSession.MoreWaiting > 0) noticeAt = WaitLayout.Notice(screen);
        }
        Put(_marker, marker);
        Put(_notice, noticeAt);
        Put(_runMarker, runMarker);
        Put(_runNotice, runNotice);
        // A pad reaches ✕ on the Lounge only (from [Join with Code], NLoungeSubmenu); the game's own screens keep their focus to themselves.
        Control.FocusModeEnum focus = inLounge ? Control.FocusModeEnum.All : Control.FocusModeEnum.None;
        if (_stop.FocusMode != focus) _stop.FocusMode = focus;
    }

    private static void Put(Control c, ChatRect? at)
    {
        if (at is { } r && (c.OffsetLeft != r.Left || c.OffsetTop != r.Top || c.AnchorLeft != r.AnchorX || c.AnchorTop != r.AnchorY || c.OffsetRight != r.Right || c.OffsetBottom != r.Bottom))
        {
            UiKit.Place(c, r.AnchorX, r.AnchorY, r.AnchorX, r.AnchorY, r.Left, r.Top, r.Right, r.Bottom);
        }
        if (c.Visible != at.HasValue) c.Visible = at.HasValue;
    }

    /// <summary>✕ while the marker is on screen, for the pad's way there from the Lounge's buttons.</summary>
    public static Control? StopButton => Instance is { } v && GodotObject.IsInstanceValid(v._stop) && WaitSession.Request != null ? v._stop : null;

    private static void PlaySound()
    {
        if (LoungeSettings.Current.WaitSound) NAudioManager.Instance?.PlayOneShot(NoticeSound, 1f);
    }

    // ───────────────────────────── presses ─────────────────────────────

    private static void Later(Action action) => Callable.From(() =>
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            LoungeLog.Error("waiting: " + e);
        }
    }).CallDeferred();

    private static void GoToLounge() => LoungeMenu.OpenLounge()?.GoToWaitedRoom();

    private static void PressNotice()
    {
        if (WaitSession.Notice is { } n) Join(n.Room);
        else if (WaitSession.MoreWaiting > 0) Host();
    }

    /// <summary>[Host a Room]: the Lounge's own room setup. The wait goes on until there is a room.</summary>
    private static void Host()
    {
        if (LoungeMenu.OpenLounge() is not { } lounge)
        {
            LoungeLog.Info("waiting: host a room, not now: a run, a lobby or a dialog comes first"); // #222
            return;
        }
        WaitSession.DismissNotice();
        lounge.HostForTheWaiting();
    }

    /// <summary>[Join]: the Lounge, then its own way in. A room that needs [Match Mods] opens instead: that restarts the game.</summary>
    private static void Join(RoomEntry room)
    {
        if (LoungeMenu.OpenLounge(toJoin: true) is not { } lounge)
        {
            LoungeLog.Info("waiting: not now: a run, a lobby or a dialog comes first"); // the notice stays for its time
            return;
        }
        WaitSession.DismissNotice();
        if (room.Check.Verdict == JoinVerdict.Joinable) LoungeTasks.Run(lounge.JoinWaitedRoomAsync(room.Room.LobbyId), "join the room that opened");
        else lounge.ShowRoom(room, null);
    }
}
