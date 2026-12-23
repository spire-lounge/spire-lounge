using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using SpireLounge.Core;
using SpireLounge.Game;
using SpireLounge.Host;
using SpireLounge.Localization;
using SpireLounge.Steam;

namespace SpireLounge.UI;

/// <summary>
/// The players of a new run's lobby in the hosting settings window (#58 unlocks, #65 languages): one line per player
/// above the mods (#170), the first one after the "Players" label — "Ironside  KO  A10  Host", "Moonfox  EN  A3", "Quillby  A0  No Lounge" (#163: no room chat,
/// can't be asked to swap seats). Shown once someone joined.
/// The name tag opens the name menu (#72: profile, add friend, send away, send away and block, block) — a click, a
/// right-click, or a controller's confirm on the focused line. Sending away is only there (#82: no
/// [Send Away] button per line), so the end of the first line says so ("Name → send away · block"). Under the lines: who holds the ascension down (#58), or who was just sent away.
/// Names come from Steam and are only ever shown in plain Labels (design doc §7.1).
/// </summary>
internal sealed class ParticipantRows
{
    private const int LineHeight = 44; // 46 until #170: four players fit the window at 1080p
    private const int RowGap = 16;
    private const int FontSize = 22;
    private const int FlagHeight = 20;

    public Control Root { get; }

    /// <summary>
    /// The autotest kit's <c>pretend members</c> (#117): the lines are padded with stand-in players up to this many, so
    /// a full room can be looked at with one account. On screen only: their names open no menu, and nothing about them
    /// goes into the room's data. 0 = off (always, outside a test run).
    /// </summary>
    internal static int LayoutTestMembers { get; set; }

    private const int MaxStandIns = 8;
    // Steam ids in a range no account has (individual accounts start at 0x0110_0001_0000_0000; these are far above
    // today's account numbers, and apart from the kit's made-up people at …7E57…).
    private const ulong StandInBase = 0x0110_0001_7E59_0000UL;
    private static readonly string[] StandInLanguages = { "eng", "kor", "jpn", "deu", "fra", "zhs", "esp", "ptb" };

    private static bool IsStandIn(ulong id) => id > StandInBase && id <= StandInBase + MaxStandIns;

    /// <summary>The lines came or went: focus has to be linked again.</summary>
    public event Action? LayoutChanged;

    private readonly HostSession _session;
    private readonly float _labelWidth;
    private Hint? _hint; // at the end of the first line, made with it
    private readonly VBoxContainer _lines;
    private readonly Label _note;
    private readonly List<(ulong Id, List<Control> Stops)> _stops = new();
    private string _shown = "";
    private string? _done;
    private DateTime _doneUntil;

    public ParticipantRows(HostSession session, float indent)
    {
        _session = session;
        _labelWidth = indent - RowGap;
        var column = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false, Name = "SpireLoungePlayers" };
        column.AddThemeConstantOverride("separation", 2);
        Root = column;
        _lines = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        _lines.AddThemeConstantOverride("separation", 2);
        column.AddChild(_lines);
        var inset = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        inset.AddThemeConstantOverride("margin_left", (int)indent);
        column.AddChild(inset);
        _note = Text("", UiKit.Muted);
        _note.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _note.Visible = false;
        inset.AddChild(_note);
    }

    /// <summary>Controller stops, one line per player (empty when hidden).</summary>
    public List<List<Control>> FocusRows()
    {
        if (!Root.Visible) return new List<List<Control>>();
        List<List<Control>> rows = _stops.Where(s => s.Stops.Count > 0).Select(s => s.Stops.ToList()).ToList();
        if (rows.Count > 0) _hint?.WithStop(rows[0]); // #92: its "?" when the words don't fit
        return rows;
    }

    /// <summary>Follows the lobby (every second, and after a change): rebuilds the lines only when something on them changed.</summary>
    public void Refresh()
    {
        object lobby = _session.Lobby.Lobby;
        List<MemberUnlock> members = LobbyScreens.MemberUnlocks(lobby);
        ulong me = Steamworks.SteamUser.GetSteamID().m_SteamID;

        // #122: in seat order (the Lounge's seats, where players may have moved), with ◀ seat ▶ under a fixed-seat rule.
        SeatTable? seats = _session.Seats.Table;
        bool movable = _session.Seats.Open;
        HashSet<ulong> ready = LobbyScreens.ReadyPlayers(lobby);
        members = members.OrderBy(m => seats?.SeatOf(m.SteamId) ?? int.MaxValue).ToList();
        var view = members.Select(m => (m.SteamId, Seat: seats?.SeatOf(m.SteamId) ?? -1, Ready: ready.Contains(m.SteamId), Name: MemberName(m.SteamId), Lang: MemberLanguages.Label(PlayerLanguages.Of(_session.Lobby.LobbyId, m.SteamId)),
            Country: PlayerLanguages.CountryOf(_session.Lobby.LobbyId, m.SteamId), // #77
            m.MaxAscension, CanKick: m.SteamId != me && HostKick.CanKick(_session, m.SteamId))).ToList();
        // #117: the kit's stand-in players, after the real ones (on screen only — never in the room's data).
        for (int n = 1; view.Count < Math.Min(LayoutTestMembers, MaxStandIns); n++)
        {
            view.Add((StandInBase + (ulong)n, -1, false, "Stand-in " + n, MemberLanguages.Label(StandInLanguages[n % StandInLanguages.Length]), null, n % (RoomMatch.MaxAscension + 1), false));
        }
        string shown = movable + "/" + string.Join(";", view.Select(v => $"{v.SteamId}|{v.Seat}|{v.Ready}|{(movable && v.Seat >= 0 ? $"{_session.Seats.CanStep(v.SteamId, -1)}{_session.Seats.CanStep(v.SteamId, +1)}" : "")}|{v.Name}|{v.Lang}|{v.Country}|{v.MaxAscension}|{v.CanKick}"));

        bool show = view.Count > 1;
        bool layout = false;
        if (!show) shown = "";
        if (shown != _shown)
        {
            _shown = shown;
            Rebuild(show ? view.Select(v => new Line(v.SteamId, v.Name, v.Lang, v.Country, v.MaxAscension, v.SteamId == me,
                movable && v.Seat >= 0 ? v.Seat : null, v.Ready, seats?.Capacity ?? 0)).ToList() : new List<Line>(),
                hint: view.Any(v => v.CanKick || IsStandIn(v.SteamId)));
            layout = true;
        }
        ShowNote(lobby, members);
        bool visible = show || _note.Visible; // "X was sent away" stays a few seconds after the last player left
        if (Root.Visible != visible)
        {
            Root.Visible = visible;
            layout = true;
        }
        if (layout) LayoutChanged?.Invoke();
    }

    /// <param name="Seat">The Lounge seat (#122) when seats can move (fixed-seat rule), else null: no seat column.</param>
    /// <param name="Seats">How many seats the table has.</param>
    private sealed record Line(ulong Id, string Name, string Lang, string? Country, int Unlock, bool IsHost, int? Seat = null, bool Ready = false, int Seats = 0);

    /// <summary>
    /// #122: "◀ 2 ▶" — the host moves the player one seat left or right; a taken seat swaps without asking.
    /// An arrow with no seat that way, or a ready player, is off.
    /// </summary>
    private IEnumerable<Control> SeatColumn(HBoxContainer row, Line line, int seat)
    {
        var box = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Name = "Seat" };
        box.AddThemeConstantOverride("separation", 4);
        box.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        ulong id = line.Id;
        NButton left = UiKit.TextButton("◀", new Vector2(48, 40), primary: false, () => MoveSeat(id, -1), out _, fontSize: 20);
        left.Name = "SeatLeft";
        Label number = Text((seat + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), UiKit.Gold);
        number.CustomMinimumSize = new Vector2(30, 0);
        number.HorizontalAlignment = HorizontalAlignment.Center;
        number.Name = "SeatNumber";
        NButton right = UiKit.TextButton("▶", new Vector2(48, 40), primary: false, () => MoveSeat(id, +1), out _, fontSize: 20);
        right.Name = "SeatRight";
        // Off when there is no seat that way, or the move can't be made: a ready player on either side, an older Lounge.
        if (!_session.Seats.CanStep(id, -1)) left.Disable();
        if (!_session.Seats.CanStep(id, +1)) right.Disable();
        box.AddChild(left);
        box.AddChild(number);
        box.AddChild(right);
        row.AddChild(box);
        return new Control[] { left, right };
    }

    private void MoveSeat(ulong id, int direction)
    {
        try
        {
            if (!_session.Seats.HostStep(id, direction)) LoungeLog.Info($"seat: host's move of …{id % 10000:D4} not made (ready, or no seat that way)");
            Refresh();
            FocusLine(id);
        }
        catch (Exception e)
        {
            LoungeLog.Error("seat move failed: " + e);
        }
    }

    /// <param name="hint">Someone here can be sent away: the first line ends with how (#82).</param>
    private void Rebuild(List<Line> lines, bool hint)
    {
        Control? focused = Root.GetViewport()?.GuiGetFocusOwner();
        bool hadFocus = focused != null && _lines.IsAncestorOf(focused);
        ulong focusedId = hadFocus ? _stops.FirstOrDefault(s => s.Stops.Contains(focused!)).Id : 0;
        foreach (Node child in _lines.GetChildren())
        {
            _lines.RemoveChild(child);
            child.QueueFree();
        }
        _stops.Clear();
        _hint = null;
        foreach (Line line in lines)
        {
            var row = new HBoxContainer
            {
                MouseFilter = Control.MouseFilterEnum.Ignore,
                CustomMinimumSize = new Vector2(0, LineHeight),
                Name = "Player-" + Mask(line.Id), // the autotest finds a player's line by the last four digits
            };
            row.AddThemeConstantOverride("separation", RowGap);
            // #170: the label is the first line's; the others leave its place, so the names line up with the other values.
            bool first = _stops.Count == 0;
            Label label = UiKit.Label(first ? LoungeText.Get("MEMBERS.title") : "", UiKit.BoldFont, 26, UiKit.Gold, minSize: 16, outline: 8, outlineColor: UiKit.GoldOutline);
            label.CustomMinimumSize = new Vector2(_labelWidth, 0);
            label.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            row.AddChild(label);
            Label name = Text(line.Name, UiKit.Cream);
            name.CustomMinimumSize = new Vector2(380, 0);
            name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            // #77: name · language · flag as one part (NameTag), as wide as the old name and language columns plus a flag.
            var tag = new NameTag(name, () => Text("", UiKit.Gold), FlagHeight, separation: 16);
            var tagSize = new Vector2(380 + 16 + 90 + 8 + FlagHeight * 4 / 3, LineHeight - 6);
            tag.Set(line.Id, null, line.Lang, line.Country);
            // #72/#82: the tag opens the name menu (profile, add friend, send away, block ...), with a controller too —
            // the only way to send someone away from here.
            ulong who = line.Id;
            string whoName = line.Name;
            PersonTag seen = PlayerLanguages.Tag(_session.Lobby.LobbyId, who);
            NButton menu = PlayerMenu.Focusable(tag.Root, tagSize,
                // #117: a stand-in is no person, so no menu.
                () => IsStandIn(who) ? null : PlayerMenu.ForRoomMember(who, whoName, BlockSource.HostSettings, seen, (id, block) => Kick(id, block)),
                nodeName: "PlayerName");
            row.AddChild(menu);
            var stops = new List<Control> { menu };
            if (line.Seat is { } seat) stops.AddRange(SeatColumn(row, line, seat).Where(b => b.FocusMode != Control.FocusModeEnum.None));
            Label unlock = Text("A" + Math.Clamp(line.Unlock, 0, RoomMatch.MaxAscension), UiKit.Muted);
            unlock.CustomMinimumSize = new Vector2(70, 0);
            row.AddChild(unlock);
            if (line.IsHost) row.AddChild(Text(LoungeText.Get("MEMBERS.host"), UiKit.Muted));
            else if (!IsStandIn(line.Id) && JoinGate.HasLounge(_session, line.Id) == false)
            {
                Label none = Text(LoungeText.Get("MEMBERS.noLounge"), UiKit.Muted);
                none.Name = "NoLounge"; // the autotest reads it
                row.AddChild(none);
            }
            if (first && hint)
            {
                _hint = new Hint("PlayersHint", fontSize: 22); // #92
                _hint.Show(LoungeText.Get("MENU.hostHint"));
                _hint.StopChanged += () => LayoutChanged?.Invoke();
                row.AddChild(_hint.Root);
            }
            _lines.AddChild(row);
            _stops.Add((line.Id, stops));
        }
        // Focus stays on the lines: the same player's line, or the first one when theirs is gone.
        if (hadFocus) FocusLine(focusedId);
    }

    /// <summary>Puts focus on <paramref name="id"/>'s line, or the first line when theirs isn't there (after the frame).</summary>
    private void FocusLine(ulong id)
    {
        Control? next = _stops.FirstOrDefault(s => s.Id == id && s.Stops.Count > 0).Stops?.First()
            ?? _stops.SelectMany(s => s.Stops).FirstOrDefault();
        if (next != null) Callable.From(() => { if (GodotObject.IsInstanceValid(next) && next.IsVisibleInTree()) next.GrabFocus(); }).CallDeferred();
    }

    /// <summary>The name menu's [Send Away] / [Send Away and Block] (#82: the only way from here).</summary>
    private void Kick(ulong id, bool hide)
    {
        string name = MemberName(id);
        if (HostKick.Kick(_session, id, hide))
        {
            _done = LoungeText.Format("KICK.done", ("name", name));
            _doneUntil = DateTime.UtcNow.AddSeconds(8);
        }
        Refresh();
        // The menu closed without giving focus back (its name may be gone): keep a controller on the lines.
        FocusLine(id);
    }

    /// <summary>Under the lines: who was just sent away (a few seconds), else who holds the room's ascension down (#58).</summary>
    private void ShowNote(object lobby, List<MemberUnlock> members)
    {
        string? text = null;
        Color color = UiKit.Muted;
        if (_done != null && DateTime.UtcNow <= _doneUntil)
        {
            text = _done;
            color = UiKit.Good;
        }
        else
        {
            _done = null;
            IReadOnlyList<MemberUnlock> heldBy = HostAscensions.HeldDownBy(members, Steamworks.SteamUser.GetSteamID().m_SteamID, _session.AllowLowerUnlock);
            if (heldBy.Count > 0 && LobbyAscension.Max(lobby) < HostAscensions.Top(LobbyAscension.Unlocked(lobby)))
            {
                text = LoungeText.Format("ASC.heldBy", ("names", string.Join(", ", heldBy.Select(m => MemberName(m.SteamId)))), ("max", LobbyAscension.Max(lobby)));
            }
        }
        _note.Visible = text != null;
        if (text != null)
        {
            UiKit.SetText(_note, text);
            _note.AddThemeColorOverride("font_color", color);
        }
    }

    internal static string MemberName(ulong id)
    {
        string name = LoungeDirectory.PlayerName(id);
        if (name.Length == 0) Steamworks.SteamFriends.RequestUserInformation(new Steamworks.CSteamID(id), true); // shown on the next refresh
        return name.Length > 0 ? name : "?";
    }

    private static string Mask(ulong id)
    {
        string s = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return s.Length > 4 ? s[^4..] : s;
    }

    private static Label Text(string text, Color color)
    {
        Label l = UiKit.Label(text, UiKit.RegularFont, FontSize, color, minSize: 14, outline: 8, outlineColor: new Color(0, 0, 0, 0.6f));
        l.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        return l;
    }
}
