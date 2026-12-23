using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.CustomRun;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Runs;
using SpireLounge.Core;
using SpireLounge.Game;
using SpireLounge.Host;
using SpireLounge.Localization;
using Steamworks;

namespace SpireLounge.UI;

/// <summary>
/// A player's seats (#122): on a new standard, custom or
/// (beta, #172) Blitz lobby screen this player joined, in a room with a fixed-seat rule, a bar at the top centre — the
/// spot the host has the [Hosting Settings] bar in, free on every lobby screen (<see cref="HostPanel"/>); on Blitz, for
/// the host too, under the game's big title instead (<see cref="SeatBarLayout"/>) — with one cell per seat: its
/// number, the character the rule fixes there, and who sits there. Pressing an empty seat moves there; pressing
/// someone's seat asks them to swap (pressing it again takes the request back). When someone asks this player, the bar
/// becomes "name · Swap seats  ✓ ✕" with the seconds left.
/// Everything goes through the host (<see cref="Host.SeatHost"/>): requests and answers are this player's member data;
/// the table and the swaps shown are the host's lobby data. A host without #122 writes no table: no bar.
/// On every lobby screen, the host's too, this player's Lounge says it knows seats (<see cref="LobbyKeys.MemberSeatAware"/>).
/// The host has the same bar right under its [Hosting Settings] bar (#122), from
/// its own session: pressing works as for a player (empty = move, taken = ask); a forced move without asking is only
/// the hosting settings' ◀ ▶. A swap someone asks of the host is answered here too (the host bar only lights up).
/// </summary>
internal sealed class SeatBar
{
    private const string NodeName = "SpireLoungeSeatBar";
    // Where the bar sits: SeatBarLayout (#172 — on Blitz, under the game's title for the host and a player alike).
    private const float Width = SeatBarLayout.Width;
    private const float HostHeight = SeatBarLayout.HostHeight;
    private const float Height = SeatBarLayout.Height;
    private const float CellHeight = SeatBarLayout.CellHeight;

    private static readonly ConditionalWeakTable<NSubmenu, SeatBar> ByScreen = new();

    private readonly NSubmenu _screen;
    private readonly SeatBarScreen _kind;
    private readonly Control _root;
    private readonly HBoxContainer _row;
    private readonly HBoxContainer _answer;
    private const float AnswerHeight = SeatBarLayout.AnswerHeight;
    private bool _grown;
    private SeatOffer? _focusedFor;
    private CharacterRule? _rule;
    private SeatTable? _table;
    private string? _myCharacter;
    private readonly Godot.Timer _timer;
    private readonly SeatAsk _ask = new();
    private readonly SeatReply _reply = new();
    private readonly List<(int Seat, NButton Button)> _cells = new();
    private CSteamID _awareIn;
    private string _shown = "";

    // #122 (a request sent by the first press was too easy to send by mistake):
    // pressing someone's seat only picks it — the cell turns into a [Swap] button, and that one sends the request. Another
    // press elsewhere, B / Esc, or ArmSeconds untouched put it back. Empty seats still move at once.
    private const double ArmSeconds = 5;
    private const ulong SwallowBackMs = 300;
    private static WeakReference<SeatBar>? _armedBar;
    private static ulong _swallowBackUntil;
    private int? _armedSeat;
    private ulong _armedId;
    private DateTime _armedUntil;

    /// <summary>The seat picked for a swap, showing its [Swap] button (for the autotest kit), or null.</summary>
    public int? ArmedSeat => _armedSeat;
    private HostSession? _host;
    private bool? _placedForHost;
    private float _cellHeight = CellHeight;

    /// <summary>From the stack watcher: a screen came on top.</summary>
    public static void Attach(NSubmenu? screen)
    {
        // #172: the beta's Blitz room too — its rule can fix seats (GameCompat.RuleApplies). Not Dread (no rule) or daily.
        if (screen is not (NCharacterSelectScreen or NCustomRunScreen) && !LobbyScreens.IsBlitz(screen)) return;
        if (ByScreen.TryGetValue(screen, out SeatBar? bar) && GodotObject.IsInstanceValid(bar._root)) return;
        if (bar != null) ByScreen.Remove(screen);
        ByScreen.Add(screen, new SeatBar(screen));
    }

    /// <summary>The bar on <paramref name="screen"/> (for the autotest kit), or null.</summary>
    public static SeatBar? Find(NSubmenu screen) => ByScreen.TryGetValue(screen, out SeatBar? b) && GodotObject.IsInstanceValid(b._root) ? b : null;

    private SeatBar(NSubmenu screen)
    {
        _screen = screen;
        _kind = LobbyScreens.IsBlitz(screen) ? SeatBarScreen.Blitz : SeatBarScreen.Usual;
        _root = new Control { Name = NodeName, MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        PlaceRoot(SeatBarLayout.Place(_kind, host: false));

        NinePatchRect bg = UiKit.Panel(UiKit.PanelTint);
        bg.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        bg.MouseFilter = Control.MouseFilterEnum.Stop; // clicks on the bar don't fall through to the screen
        _root.AddChild(bg);

        var margin = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        foreach (string side in new[] { "margin_left", "margin_right" }) margin.AddThemeConstantOverride(side, 10);
        foreach (string side in new[] { "margin_top", "margin_bottom" }) margin.AddThemeConstantOverride(side, 8);
        _root.AddChild(margin);

        // The seats stay on show while a swap is asked of this player: the answer is a second
        // line under them — what changes, the seconds left, ✓ ✕.
        var stack = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        stack.AddThemeConstantOverride("separation", 6);
        margin.AddChild(stack);
        _row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
        _row.AddThemeConstantOverride("separation", 8);
        stack.AddChild(_row);
        _answer = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center, Visible = false, Name = "SwapAnswer" };
        _answer.AddThemeConstantOverride("separation", 10);
        stack.AddChild(_answer);

        _timer = new Godot.Timer { WaitTime = 0.25, OneShot = false, Autostart = true };
        _timer.Connect(Godot.Timer.SignalName.Timeout, Callable.From(Tick));
        _root.AddChild(_timer);

        // Like the host bar: under the act dropdown and the character-unlock backstop, above the screen's content.
        int index = _screen.GetChildCount();
        foreach (string sibling in new[] { "ActDropdown", "CharacterUnlockAnimationBackstop", "BackButton" })
        {
            if (_screen.GetNodeOrNull(sibling) is { } n) index = Math.Min(index, n.GetIndex());
        }
        _screen.AddChild(_root);
        _screen.MoveChild(_root, index);
    }

    /// <summary>What the bar shows now, for the autotest kit: one entry per seat, or the swap asked of this player.</summary>
    public IReadOnlyList<SeatCell> Cells { get; private set; } = Array.Empty<SeatCell>();

    public SeatOffer? Prompt { get; private set; }

    public bool Showing => _root.Visible;

    /// <summary>Where the bar is drawn (for the autotest kit, #172): its box in the screen's game units.</summary>
    public Rect2 Box => _root.GetGlobalRect();

    // ───────────────────────────── following the lobby ─────────────────────────────

    private void Tick()
    {
        try
        {
            if (!GodotObject.IsInstanceValid(_screen) || !_screen.IsVisibleInTree())
            {
                Hide();
                return;
            }
            Follow();
        }
        catch (Exception e)
        {
            LoungeLog.Warn("seat bar: " + e.Message);
            Hide();
        }
    }

    private void Follow()
    {
        StartRunLobby? lobby = LobbyScreens.FindLobby(_screen) as StartRunLobby;
        if (lobby == null || !GameCompat.RuleApplies(lobby) /* #124: by name — GameMode.Custom is another value in the beta */ || !lobby.NetService.IsConnected
            || PlayerLanguages.SteamLobby(lobby) is not { } id)
        {
            Hide();
            return;
        }
        ulong me = lobby.NetService.NetId;
        MarkAware(id, me);
        // #122: the host has the bar too, under its [Hosting Settings] bar, from
        // its own session instead of the lobby data.
        _host = lobby.NetService.Type == NetGameType.Host
            ? HostSession.Current is { } s && ReferenceEquals(s.Lobby.Lobby, lobby) && s.Lobby.IsAlive ? s : null
            : null;
        if (lobby.NetService.Type is not (NetGameType.Client or NetGameType.Host) || (lobby.NetService.Type == NetGameType.Host && _host == null))
        {
            Hide();
            return;
        }
        Place(_host != null);
        FollowSession(_host);

        CharacterRule? rule = _host != null
            ? CharacterRules.Normalize(_host.CharacterRule, LobbyCharacters.Catalog(lobby))
            : CharacterRuleCodec.ToRule(CharacterRuleCodec.Decode(SteamMatchmaking.GetLobbyData(id, LobbyKeys.CharacterRule)), LobbyCharacters.Catalog(lobby));
        SeatTable? table = _host != null ? _host.Seats.Table : SeatTable.Decode(SteamMatchmaking.GetLobbyData(id, LobbyKeys.Seats));
        if (rule is not { Kind: CharacterRuleKind.Seats } || table == null || !table.Has(me))
        {
            if (_ask.Asking != null)
            {
                string cancel = _ask.Cancel();
                if (_host == null) Write(id, LobbyKeys.MemberSeatWant, cancel);
            }
            Hide();
            return;
        }

        DateTime now = DateTime.UtcNow;
        IReadOnlyList<SeatOffer> offers = _host != null ? _host.Seats.Offers : SeatWire.ParseOffers(SteamMatchmaking.GetLobbyData(id, LobbyKeys.SeatOffers));
        if (_ask.Follow(table, offers, me, now))
        {
            // Not taken: take it back, so a host that handles it late can't still pass it on.
            if (_host != null) _host.Seats.TakeBackMine();
            else Write(id, LobbyKeys.MemberSeatWant, _ask.Cancel());
        }
        var ready = lobby.Players.Where(p => p.isReady).Select(p => p.id).ToHashSet();
        bool locked = ready.Contains(me) || LobbyCharacters.IsBeginningRun(lobby);
        Cells = SeatView.Cells(table, rule, me,
            other => SteamMatchmaking.GetLobbyMemberData(id, new CSteamID(other), LobbyKeys.MemberSeatAware) == "1",
            ready.Contains, _ask.Asking, locked, other => _ask.WaitFor(other, now));
        Prompt = locked ? null : _reply.Prompt(offers, me, now);
        // Someone asking this player outranks this player's own cooldown on them — their cell shows
        // their name, lit, not "can't ask them yet".
        if (Prompt is { } asking)
        {
            Cells = Cells.Select(c => c.Id == asking.From && c.State == SeatCellState.Cooling ? c with { State = SeatCellState.Taken, Wait = 0 } : c).ToList();
        }
        SeatAskOutcome outcome = _ask.Outcome(now);
        // A picked seat stays picked only while its player can still be asked, and not for ever.
        if (_armedSeat is { } armed && (Prompt != null || now >= _armedUntil
            || Cells.FirstOrDefault(c => c.Seat == armed) is not { State: SeatCellState.Taken } ac || ac.Id != _armedId))
        {
            Disarm();
        }

        _rule = rule;
        _table = table;
        _myCharacter = lobby.Players.FirstOrDefault(p => p.id == me).character?.Id.Entry;
        string shown = string.Join(";", Cells.Select(c => $"{c.Seat}|{c.Id}|{c.Fixed}|{c.State}|{c.Wait}|{(c.Id != 0 ? Name(c.Id) : "")}"))
            + $"|{outcome}|{_ask.LastSeat}|{_armedSeat}|{_myCharacter}|{_ask.SecondsLeft(now)}"
            + (Prompt is { } p ? $"|ask|{p.From}|{p.Number}|{(int)Math.Ceiling(_reply.SecondsLeft(now))}" : "");
        if (!_root.Visible)
        {
            _root.Visible = true;
            _shown = "";
        }
        if (shown == _shown) return;
        _shown = shown;
        ShowCells(id, table, outcome);
        ShowAnswer(id, Prompt, now);
    }

    /// <summary>The bar is one line of seats, or two while a swap is asked of this player.</summary>
    private void Grow(bool answer)
    {
        if (_grown == answer) return;
        _grown = answer;
        _root.OffsetBottom = _root.OffsetTop + (_placedForHost == true ? HostHeight : Height) + (answer ? AnswerHeight : 0);
    }

    private void Hide()
    {
        if (!GodotObject.IsInstanceValid(_root) || !_root.Visible) return;
        _root.Visible = false;
        _shown = "";
        Cells = Array.Empty<SeatCell>();
        Prompt = null;
    }

    /// <summary>"I know seats" into this lobby's member data, again after Steam dropped it (left and came back).</summary>
    private void MarkAware(CSteamID lobby, ulong me)
    {
        if (lobby == _awareIn && SteamMatchmaking.GetLobbyMemberData(lobby, new CSteamID(me), LobbyKeys.MemberSeatAware) == "1") return;
        SteamMatchmaking.SetLobbyMemberData(lobby, LobbyKeys.MemberSeatAware, "1");
        _awareIn = lobby;
    }

    private static void Write(CSteamID lobby, string key, string value) => SteamMatchmaking.SetLobbyMemberData(lobby, key, value);

    private HostSession? _following;

    /// <summary>
    /// On the host, redraw as soon as the session's seats change (a swap timed out, was taken back, a player left or
    /// readied), not on the next tick only — test-050 run 3: a timed-out swap's ✓ ✕ outlived the swap for a moment.
    /// </summary>
    private void FollowSession(HostSession? session)
    {
        if (ReferenceEquals(_following, session)) return;
        if (_following != null) _following.Seats.Changed -= OnSeatsChanged;
        _following = session;
        if (session != null) session.Seats.Changed += OnSeatsChanged;
    }

    private void OnSeatsChanged() => Callable.From(() =>
    {
        try
        {
            if (GodotObject.IsInstanceValid(_root) && GodotObject.IsInstanceValid(_screen) && _screen.IsVisibleInTree()) Follow();
            else FollowSession(null);
        }
        catch (Exception e)
        {
            LoungeLog.Warn("seat bar (seats changed): " + e.Message);
        }
    }).CallDeferred();

    /// <summary>
    /// A player's bar sits where the host has its [Hosting Settings] bar; the host's sits right under that bar, a bit
    /// lower in height (the custom screen's title and modifier header start a little further down). On Blitz both sit
    /// under the game's big title instead (#172, <see cref="SeatBarLayout"/>).
    /// </summary>
    private void Place(bool host)
    {
        if (_placedForHost == host) return;
        _placedForHost = host;
        PlaceRoot(SeatBarLayout.Place(_kind, host));
        _cellHeight = SeatBarLayout.Cell(host);
        _grown = false;
        _shown = "";
    }

    /// <summary>Ties the bar to the top centre, at <paramref name="box"/> on a 1920-wide screen.</summary>
    private void PlaceRoot(SpireLounge.Core.Chat.ScreenBox box)
    {
        float centre = SpireLounge.Core.Chat.ChatLayout.ScreenWidth / 2;
        UiKit.Place(_root, 0.5f, 0, 0.5f, 0, box.X1 - centre, box.Y1, box.X2 - centre, box.Y2);
    }

    // ───────────────────────────── drawing ─────────────────────────────

    private void ShowCells(CSteamID lobby, SeatTable table, SeatAskOutcome outcome)
    {
        int focused = FocusedSeat();
        bool hadFocus = _row.GetViewport()?.GuiGetFocusOwner() is { } owner && _row.IsAncestorOf(owner);
        Clear();
        float width = Math.Min(170, (Width - 20 - 8 * (Cells.Count - 1)) / Math.Max(1, Cells.Count));
        foreach (SeatCell cell in Cells)
        {
            bool mine = cell.State == SeatCellState.Mine;
            bool armed = _armedSeat == cell.Seat && cell.State == SeatCellState.Taken; // picked: this cell is the [Swap] button now
            bool asker = Prompt?.From == cell.Id && cell.Id != 0; // the one asking this player: lit up while the answer line shows
            NButton button = UiKit.TextButton("", new Vector2(width, _cellHeight), primary: mine || armed || asker, () => Press(lobby, table, cell), out Label caption, fontSize: 20);
            caption.Visible = false;
            button.Name = armed ? "SeatSwap" : "Seat" + (cell.Seat + 1); // the autotest presses a seat (and the [Swap]) by name
            button.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            if (!cell.Pressable) button.Disable();
            if (cell.State is SeatCellState.Held or SeatCellState.Cooling) button.Modulate = new Color(1, 1, 1, 0.55f); // dim: nothing to press

            var inside = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
            inside.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            inside.OffsetLeft = 6;
            inside.OffsetRight = -6;
            inside.AddThemeConstantOverride("separation", 4);
            button.AddChild(inside);

            // A request that came to nothing: ✕ a moment; one turned down or left unanswered: ✕ and the seconds until
            // this player may ask them again (a press then would come to nothing, so the cell says so).
            // A request that came to nothing: ✕ a moment in place of the number. A cell this player can't ask yet keeps its
            // number and name, with a small "✕ ⏱ 8" at the end instead of the character picture.
            bool cooling = cell.State == SeatCellState.Cooling;
            bool failed = !cooling && outcome == SeatAskOutcome.NotTaken && _ask.LastSeat == cell.Seat;
            Label number = UiKit.Label(failed ? "✕" : (cell.Seat + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                UiKit.BoldFont, _host != null ? 22 : 28, failed ? UiKit.Bad : UiKit.Gold, minSize: 16, outline: 8, outlineColor: UiKit.TealOutline);
            number.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            inside.AddChild(number);

            if (!cooling && cell.State != SeatCellState.Asked && cell.Fixed is { } fixedChar && LobbyCharacters.Model(fixedChar)?.CharacterSelectIcon is { } icon)
            {
                inside.AddChild(new TextureRect
                {
                    Texture = icon,
                    CustomMinimumSize = new Vector2(Math.Max(24, _cellHeight - 26), Math.Max(24, _cellHeight - 26)), // a smaller picture leaves the name room
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                    Name = "Character",
                });
            }

            // test-050: "…" in place of the name read as "1 .." — the name stays, and the asked cell pulses instead.
            // #134: the picked seat's [⇄ Swap], and the asked one keeps the name with a small "⇄ 17" at the end (the
            // seconds it may still wait; test-055 run 1: the name must stay — who swaps with whom), in place of the
            // character picture like the cooldown. A drawn ⇄ (SwapIcon), the same in every language: only the Japanese
            // and Chinese fonts have the letter (test-055).
            bool asked = cell.State == SeatCellState.Asked;
            string who = armed ? LoungeText.Get("SEAT.ask") : cell.Id != 0 ? Name(cell.Id) : "";
            if (armed) inside.AddChild(SwapIcon.Make(22, 18, UiKit.Cream, UiKit.TealOutline));
            Label name = UiKit.Label(who, armed ? UiKit.BoldFont : UiKit.RegularFont, armed ? 20 : 18, mine || armed ? UiKit.Cream : UiKit.Muted, minSize: 12, outline: 6, outlineColor: new Color(0, 0, 0, 0.6f));
            name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            name.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            name.ClipText = true;
            name.Name = "Who";
            inside.AddChild(name);

            if (asked)
            {
                var tail = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Name = "Asking" };
                tail.AddThemeConstantOverride("separation", 2);
                tail.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
                tail.AddChild(SwapIcon.Make(20, 16, UiKit.Gold, UiKit.TealOutline));
                Label secs = UiKit.Label(_ask.SecondsLeft(DateTime.UtcNow).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    UiKit.RegularFont, 15, UiKit.Gold, minSize: 12, outline: 4, outlineColor: new Color(0, 0, 0, 0.6f));
                secs.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
                secs.Name = "SecondsLeft";
                tail.AddChild(secs);
                inside.AddChild(tail);
            }

            if (cooling)
            {
                // Can't ask them yet (a bare countdown read like waiting for an answer).
                var tail = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Name = "Cooldown" };
                tail.AddThemeConstantOverride("separation", 2);
                tail.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
                Label cross = UiKit.Label("✕", UiKit.BoldFont, 16, UiKit.Bad, minSize: 12, outline: 4, outlineColor: new Color(0, 0, 0, 0.6f));
                cross.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
                tail.AddChild(cross);
                if (LoungeIcons.Recent is { } clock)
                {
                    tail.AddChild(new TextureRect
                    {
                        Texture = clock,
                        CustomMinimumSize = new Vector2(16, 16),
                        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                        SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
                        MouseFilter = Control.MouseFilterEnum.Ignore,
                    });
                }
                Label secs = UiKit.Label(cell.Wait.ToString(System.Globalization.CultureInfo.InvariantCulture), UiKit.RegularFont, 15, UiKit.Bad, minSize: 12, outline: 4, outlineColor: new Color(0, 0, 0, 0.6f));
                secs.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
                tail.AddChild(secs);
                inside.AddChild(tail);
            }

            _row.AddChild(button);
            _cells.Add((cell.Seat, button));
            if ((cell.State == SeatCellState.Asked || asker) && inside.IsInsideTree())
            {
                Tween pulse = inside.CreateTween().SetLoops();
                pulse.TweenProperty(inside, "modulate", new Color(1, 1, 1, 0.35f), 0.5);
                pulse.TweenProperty(inside, "modulate", Colors.White, 0.5);
            }
        }
        LinkFocus(_cells.Where(c => c.Button.IsEnabled).Select(c => (Control)c.Button).ToList());
        if (hadFocus)
        {
            // The same seat if it can still be pressed (a seat just moved into is "mine": off), else the first that can.
            var enabled = _cells.Where(c => c.Button.IsEnabled).ToList();
            Refocus(enabled.FirstOrDefault(c => c.Seat == focused).Button ?? enabled.FirstOrDefault().Button);
        }
    }

    /// <summary>
    /// The answer line under the seats while a swap is asked of this player (the old one-line
    /// prompt hid the seats, and who swaps with whom, and what this player would play): "[my seat · my character] ⇄
    /// [their seat · the character I'd play there]", the seconds left, ✓ ✕ — numbers and pictures only (#90). The asking
    /// player's cell above is lit and pulses. On a controller the focus goes to ✓ when the question comes.
    /// </summary>
    private void ShowAnswer(CSteamID lobby, SeatOffer? offer, DateTime now)
    {
        bool hadFocus = _answer.GetViewport()?.GuiGetFocusOwner() is { } f && _answer.IsAncestorOf(f);
        foreach (Node child in _answer.GetChildren())
        {
            _answer.RemoveChild(child);
            child.QueueFree();
        }
        _answer.Visible = offer != null;
        Grow(offer != null);
        if (offer == null || _table == null || _rule == null)
        {
            _focusedFor = null;
            // Answered (or gone) with the focus on ✓ ✕: back onto the seats.
            if (hadFocus) Refocus(_cells.Where(c => c.Button.IsEnabled).Select(c => c.Button).FirstOrDefault());
            return;
        }

        ulong me = SteamUser.GetSteamID().m_SteamID;
        int mySeat = _table.SeatOf(me) ?? -1;
        int theirSeat = _table.SeatOf(offer.From) ?? -1;
        // What I'd play after the swap: their seat's fixed character, or (a free seat) what I play now.
        string? after = CharacterRules.FixedFor(_rule, theirSeat) ?? _myCharacter;
        float icon = Math.Max(28, AnswerHeight - 18);

        // Who asks, first — the line reads "Moonfox  2 [me now] ⇄ 1 [me after]  17  ✓ ✕".
        Label asker = UiKit.Label(Name(offer.From), UiKit.BoldFont, 20, UiKit.Cream, minSize: 12, outline: 6, outlineColor: new Color(0, 0, 0, 0.6f));
        asker.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        asker.CustomMinimumSize = new Vector2(0, 0);
        asker.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        asker.ClipText = true;
        asker.Name = "Asker";
        var askerBox = new MarginContainer { CustomMinimumSize = new Vector2(150, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
        askerBox.AddChild(asker);
        _answer.AddChild(askerBox);
        _answer.AddChild(SeatBadge(mySeat, "MySeat"));
        _answer.AddChild(CharacterIcon(_myCharacter, icon, "Now"));
        _answer.AddChild(SwapIcon.Make(28, 22, UiKit.Gold, UiKit.TealOutline)); // #134: ⇄, drawn
        _answer.AddChild(SeatBadge(theirSeat, "TheirSeat"));
        _answer.AddChild(CharacterIcon(after, icon, "After"));

        Label left = UiKit.Label(((int)Math.Ceiling(_reply.SecondsLeft(now))).ToString(System.Globalization.CultureInfo.InvariantCulture),
            UiKit.RegularFont, 20, UiKit.Muted, minSize: 14);
        left.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        left.CustomMinimumSize = new Vector2(32, 0);
        left.HorizontalAlignment = HorizontalAlignment.Center;
        left.Name = "SecondsLeft";
        _answer.AddChild(left);

        NButton yes = UiKit.TextButton("✓", new Vector2(72, AnswerHeight - 8), primary: true, () => Answer(lobby, true), out _, fontSize: 26);
        yes.Name = "SwapYes";
        NButton no = UiKit.TextButton("✕", new Vector2(72, AnswerHeight - 8), primary: false, () => Answer(lobby, false), out _, fontSize: 26);
        no.Name = "SwapNo";
        foreach (NButton b in new[] { yes, no })
        {
            b.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            _answer.AddChild(b);
        }
        LinkFocus(new List<Control> { yes, no });
        bool controller = MegaCrit.Sts2.Core.Nodes.CommonUi.NControllerManager.Instance?.IsUsingDirectionalNavigation == true;
        if (hadFocus || (controller && _focusedFor != offer)) Refocus(yes);
        _focusedFor = offer;
    }

    private static Label SeatBadge(int seat, string name)
    {
        Label l = UiKit.Label(seat >= 0 ? (seat + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) : "?",
            UiKit.BoldFont, 24, UiKit.Gold, minSize: 16, outline: 8, outlineColor: UiKit.TealOutline);
        l.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        l.Name = name;
        return l;
    }

    private static Control CharacterIcon(string? id, float size, string name)
    {
        Texture2D? texture = id != null ? LobbyCharacters.Model(id)?.CharacterSelectIcon : null;
        return new TextureRect
        {
            Texture = texture,
            CustomMinimumSize = new Vector2(size, size),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Name = name,
        };
    }

    private void Clear()
    {
        foreach (Node child in _row.GetChildren())
        {
            _row.RemoveChild(child);
            child.QueueFree();
        }
        _cells.Clear();
    }

    // ───────────────────────────── pressing ─────────────────────────────

    /// <summary>Puts a picked seat back to its plain look (it redraws on the next look).</summary>
    private void Disarm()
    {
        if (_armedSeat == null) return;
        _armedSeat = null;
        _armedId = 0;
        if (_armedBar != null && _armedBar.TryGetTarget(out SeatBar? bar) && ReferenceEquals(bar, this)) _armedBar = null;
        _shown = "";
    }

    private static ulong NowMs => Godot.Time.GetTicksMsec();

    /// <summary>
    /// From the hotkey patch (#11): B / Esc while a seat is picked puts it back, instead of leaving the waiting room.
    /// The release after it is swallowed too, like the name menu does.
    /// </summary>
    public static bool TakeInput(InputEvent e)
    {
        bool back = e.IsActionPressed(MegaCrit.Sts2.Core.ControllerInput.MegaInput.cancel) || e.IsActionPressed(MegaCrit.Sts2.Core.ControllerInput.MegaInput.pauseAndBack);
        if (!back) return false;
        if (NowMs < _swallowBackUntil) return true;
        if (_armedBar == null || !_armedBar.TryGetTarget(out SeatBar? bar) || bar._armedSeat is not { } seat
            || !GodotObject.IsInstanceValid(bar._root) || !bar._root.IsVisibleInTree())
        {
            return false;
        }
        bar.Disarm();
        bar.Follow();
        Refocus(bar._cells.FirstOrDefault(c => c.Seat == seat).Button);
        _swallowBackUntil = NowMs + SwallowBackMs;
        LoungeLog.Info($"seat: put seat {seat + 1} back (back)");
        return true;
    }

    private void Press(CSteamID lobby, SeatTable table, SeatCell cell)
    {
        try
        {
            ulong me = SteamUser.GetSteamID().m_SteamID;
            bool confirming = cell.State == SeatCellState.Taken && _armedSeat == cell.Seat && _armedId == cell.Id;
            if (!confirming) Disarm(); // a press anywhere else puts a picked seat back
            if (cell.State == SeatCellState.Asked)
            {
                string cancel = _ask.Cancel();
                if (_host != null) _host.Seats.TakeBackMine();
                else Write(lobby, LobbyKeys.MemberSeatWant, cancel);
                LoungeLog.Info($"seat: took back my request for seat {cell.Seat + 1}");
            }
            else if (cell.State == SeatCellState.Taken && !confirming)
            {
                // Someone's seat: pick it first — the cell becomes [Swap], and only that sends the request.
                _armedSeat = cell.Seat;
                _armedId = cell.Id;
                _armedUntil = DateTime.UtcNow.AddSeconds(ArmSeconds);
                _armedBar = new WeakReference<SeatBar>(this);
            }
            else if (cell.State is SeatCellState.Empty or SeatCellState.Taken)
            {
                Disarm();
                // One request per host gap: a press sooner than that does nothing, so the host never holds one back.
                if (_ask.Ask(cell.Seat, table.SeatOf(me), DateTime.UtcNow, cell.Id) is not { } want) return;
                // The host asks through its own session, like a player (no forced move here: that is ◀ ▶ in the settings).
                if (_host != null) _host.Seats.AskMine(cell.Seat, _ask.Number);
                else Write(lobby, LobbyKeys.MemberSeatWant, want);
                LoungeLog.Info($"seat: asked for seat {cell.Seat + 1} ({(cell.State == SeatCellState.Empty ? "empty" : "taken")}, request {_ask.Number})");
            }
            _shown = "";
            Follow();
        }
        catch (Exception e)
        {
            LoungeLog.Error("seat request failed: " + e);
        }
    }

    private void Answer(CSteamID lobby, bool yes)
    {
        try
        {
            if (_reply.Answer(yes) is not { } answer) return;
            if (_host != null) _host.Seats.AnswerMine(new SeatOffer(answer.From, SteamUser.GetSteamID().m_SteamID, answer.Number), yes);
            else Write(lobby, LobbyKeys.MemberSeatAnswer, SeatWire.Answer(answer));
            LoungeLog.Info($"seat: answered {(yes ? "yes" : "no")} to …{answer.From % 10000:D4}");
            _shown = "";
            Follow();
        }
        catch (Exception e)
        {
            LoungeLog.Error("seat answer failed: " + e);
        }
    }

    // ───────────────────────────── focus ─────────────────────────────

    /// <summary>Left / right go around the bar; up and down are Godot's own search (down reaches the character buttons).</summary>
    private static void LinkFocus(List<Control> stops)
    {
        for (int i = 0; i < stops.Count; i++)
        {
            Control c = stops[i];
            c.FocusNeighborLeft = c.GetPathTo(stops[(i + stops.Count - 1) % stops.Count]);
            c.FocusNeighborRight = c.GetPathTo(stops[(i + 1) % stops.Count]);
        }
    }

    private int FocusedSeat()
    {
        Control? focus = _root.GetViewport()?.GuiGetFocusOwner();
        return focus == null ? -1 : _cells.FirstOrDefault(c => c.Button == focus || c.Button.IsAncestorOf(focus)).Button is { } b ? _cells.First(c => c.Button == b).Seat : -1;
    }

    private bool HasFocus() => _root.GetViewport()?.GuiGetFocusOwner() is { } f && _root.IsAncestorOf(f);

    private static void Refocus(Control? next)
    {
        if (next == null) return;
        Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(next) && next.IsVisibleInTree() && next.FocusMode != Control.FocusModeEnum.None) next.GrabFocus();
        }).CallDeferred();
    }

    private static string Name(ulong id) => ParticipantRows.MemberName(id);
}
