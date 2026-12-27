using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using SpireLounge.Core;
using SpireLounge.Game;
using SpireLounge.Host;
using SpireLounge.Localization;
using Steamworks;

namespace SpireLounge.UI;

/// <summary>
/// The "Characters" part of the hosting settings window (#30) and of the Lounge's room setup (#36, through
/// <see cref="ICharacterRuleTarget"/>): the rule kind (free / one character / fixed seats /
/// banned characters) on the game's paginator, the choice that kind needs, and "no duplicates". Every change is in
/// effect at once (<see cref="HostSession.SetCharacterRule"/>): no restart, and the lobby's current picks are turned
/// back to fit. Daily and continued-run lobbies show why there is no rule instead.
///
/// The section keeps its own choices per kind, so switching kinds back and forth keeps them, and a kind whose
/// choice says nothing yet (fixed seats all free, nothing banned) stays on screen while the rule is free.
/// </summary>
internal sealed class CharacterRuleSection
{
    private static readonly CharacterRuleKind[] Kinds =
        { CharacterRuleKind.Free, CharacterRuleKind.Single, CharacterRuleKind.Seats, CharacterRuleKind.Banned };

    /// <summary>A line's width in the hosting settings and the room setup: both are 1540 wide with 40 margins.</summary>
    private const float LineWidth = 1540 - 80;

    public Control Root { get; }

    /// <summary>Raised when controls appeared or disappeared (the window links controller focus again).</summary>
    public event Action? LayoutChanged;

    private readonly ICharacterRuleTarget _target;
    private readonly bool _applies;
    private readonly CharacterCatalog _catalog;
    private readonly HostSettingsPaginator? _kind;
    private readonly Control _singleRow;
    private readonly HostSettingsPaginator? _single;
    private readonly Control _seatsBox;
    private readonly List<HostSettingsPaginator> _seats = new();
    private readonly CharacterPickLine? _bannedRow;
    private readonly NTickbox? _unique;
    private readonly Hint _note;
    private readonly Control? _noteRow;

    // The choices on screen, per kind.
    private CharacterRuleKind _kindValue;
    private string _singleValue;
    private readonly string?[] _seatValues = new string?[CharacterRules.MaxSeats];
    private readonly HashSet<string> _bannedValues = new();
    private bool _uniqueValue;
    private bool _loading;
    private bool _kindPending;
    private readonly Timer? _kindTimer;

    /// <summary>How long the kind ◀ ▶ must rest before the rule follows it (#104).</summary>
    private const double KindSettleSeconds = 0.6;

    public CharacterRuleSection(ICharacterRuleTarget target, Func<string, HBoxContainer> row, Func<string, int, Color, Label> text, float indent)
    {
        _target = target;
        _applies = target.Applies;
        _catalog = target.Catalog;
        _singleValue = FirstCharacter;

        var box = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        box.AddThemeConstantOverride("separation", 4);
        Root = box;

        HBoxContainer kindRow = row(LoungeText.Get("HOST.char"));
        box.AddChild(kindRow);
        _note = new Hint("CharacterRuleHint"); // #92
        _note.StopChanged += () => LayoutChanged?.Invoke();

        _singleRow = Indented(indent);
        _seatsBox = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        if (!_applies)
        {
            // Daily: the date picks everyone's character. Continuing a saved run: the save has them.
            Label why = text(LoungeText.Get(target.NoRuleKey), 22, UiKit.Muted);
            why.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            why.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            kindRow.AddChild(why);
            return;
        }

        _kindTimer = new Timer { Name = "KindSettle", WaitTime = KindSettleSeconds, OneShot = true };
        _kindTimer.Connect(Timer.SignalName.Timeout, Callable.From(Flush));
        box.AddChild(_kindTimer);
        _kind = HostSettingsPaginator.Create(Kinds.Select(k => LoungeText.Get(KindKey(k))).ToList(), 0, OnKindChanged, "CharacterRuleKind");
        if (_kind != null)
        {
            _kind.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            kindRow.AddChild(_kind);
        }
        _unique = UiKit.Tickbox(LoungeText.Get("HOST.char.unique"), new Vector2(360, 56), fontSize: 24);
        _unique.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        _unique.Connect(NTickbox.SignalName.Toggled, Callable.From<NTickbox>(t => Changed(() => _uniqueValue = t.IsTicked)));
        _unique.Connect(Node.SignalName.Ready, Callable.From(() => _unique.IsTicked = _uniqueValue));
        kindRow.AddChild(_unique);

        // One character: a paginator of characters, random last where it can be picked ("everyone random", #131).
        List<string> singleOptions = _catalog.All.Select(Name).ToList();
        if (_catalog.RandomSelectable) singleOptions.Add(LoungeText.Get("HOST.char.random"));
        _single = HostSettingsPaginator.Create(singleOptions, 0, i => Changed(() =>
        {
            _singleValue = i < _catalog.All.Count ? _catalog.All[i] : _catalog.RandomId;
            ShowKind(); // "no duplicates" comes and goes with random
        }), "CharacterRuleSingle");
        if (_single != null) _singleRow.AddChild(_single);
        box.AddChild(_singleRow);

        // Fixed seats: four paginators, two to a line (free, each character, random where it can be picked).
        List<string> seatOptions = new[] { LoungeText.Get("HOST.char.seatFree") }.Concat(_catalog.All.Select(Name)).ToList();
        if (_catalog.RandomSelectable) seatOptions.Add(LoungeText.Get("HOST.char.random"));
        for (int line = 0; line < CharacterRules.MaxSeats / 2; line++)
        {
            Control seatLine = Indented(indent);
            for (int s = line * 2; s < line * 2 + 2; s++)
            {
                int seat = s;
                Label label = text(LoungeText.Format("HOST.char.seat", ("n", seat + 1)), 24, UiKit.Cream);
                label.CustomMinimumSize = new Vector2(110, 0);
                seatLine.AddChild(label);
                HostSettingsPaginator? p = HostSettingsPaginator.Create(seatOptions, 0, i => Changed(() => _seatValues[seat] = SeatValue(i)), $"CharacterRuleSeat{seat + 1}");
                if (p == null) continue;
                seatLine.AddChild(p);
                _seats.Add(p);
            }
            seatLine.Visible = true;
            _seatsBox.AddChild(seatLine);
        }
        box.AddChild(_seatsBox);

        // Banned characters (ticked = banned): a tickbox each while they fit on the line, else [Choose (N)] and a list
        // window (#104: modded games bring dozens). At least one character stays playable. The autotest's stand-ins
        // pad the list to look at a long one (#48).
        var banned = new CharacterPickLine(LobbyCharacters.WithStandIns(_catalog.All), Name, LoungeText.Get("HOST.char.kind.banned"),
            max: Math.Max(0, _catalog.All.Count - 1), indent, room: LineWidth - indent - 16, minWidth: 160, "CharacterRuleBanned", visible: false);
        banned.Relaid += () => LayoutChanged?.Invoke();
        banned.Changed += () => Changed(() =>
        {
            _bannedValues.Clear();
            foreach (string id in banned.Picked) _bannedValues.Add(id);
        });
        box.AddChild(banned.Root);
        _bannedRow = banned;

        Control noteRow = Indented(indent);
        noteRow.CustomMinimumSize = new Vector2(0, 32);
        noteRow.AddChild(_note.Root);
        box.AddChild(noteRow);
        _noteRow = noteRow;

        Load(_target.Rule);
        ShowKind();
        Refresh();
    }

    /// <summary>Controller focus, top to bottom; controls on one line share a list (left / right between them).</summary>
    public List<List<Control>> FocusRows()
    {
        var rows = new List<List<Control>>();
        if (!_applies) return rows;
        if (_kind != null) rows.Add(new List<Control> { _kind });
        if (_unique is { Visible: true }) rows.Add(new List<Control> { _unique });
        if (_singleRow.Visible && _single != null) rows.Add(new List<Control> { _single });
        if (_seatsBox.Visible) rows.AddRange(_seats.Select(p => new List<Control> { p }));
        if (_bannedRow != null) rows.AddRange(_bannedRow.Lines()); // none while hidden
        if (_note.FocusStop is { } stop) rows.Add(new List<Control> { stop }); // #92: the note's "?"
        return rows;
    }

    public Control? DefaultFocus => _kind;

    /// <summary>
    /// Follows the session: a rule set elsewhere (the room reopened after a restart) shows up here; the note under the
    /// choices says who starts with a locked character or that duplicates can't be avoided. Called every second.
    /// </summary>
    public void Refresh()
    {
        if (!_applies) return;
        if (!_kindPending && !_target.Rule.Equals(Normalized(BuildRule())) && !AnyFocused())
        {
            Load(_target.Rule);
            ShowKind();
        }
        ShowNote();
    }

    private string FirstCharacter => _catalog.All.FirstOrDefault() ?? "";

    /// <summary>
    /// True while the choices on screen are the free ones: no kind (even one that says nothing yet), no "no duplicates".
    /// </summary>
    public bool ShowsFree => _kindValue == CharacterRuleKind.Free && !_uniqueValue;

    /// <summary>
    /// Shows the target's rule as if this section had just opened (#205: [Reset]): a kind still waiting to settle is
    /// dropped, and so are the characters picked under the other kinds, which <see cref="Load"/> keeps.
    /// </summary>
    public void Reload()
    {
        if (!_applies) return;
        _kindPending = false;
        _kindTimer?.Stop();
        _singleValue = FirstCharacter;
        Array.Clear(_seatValues);
        _bannedValues.Clear();
        Load(_target.Rule);
        ShowKind();
        ShowNote();
    }

    // ───────────────────────────── choices → rule ─────────────────────────────

    /// <summary>
    /// #104 (test-045 Mac): the kind takes effect once the host stops on it (<see cref="KindSettleSeconds"/> without
    /// another turn, or <see cref="Flush"/> when the window closes or the room opens) — turning ◀ Free ▶ to "Ban" went
    /// through "One character", which at once set every player to that character ("seat 1 IRONCLAD -> SILENT"). The
    /// lines under it follow at once; only the rule waits.
    /// </summary>
    private void OnKindChanged(int index)
    {
        if (_loading) return;
        _kindValue = Kinds[Math.Clamp(index, 0, Kinds.Length - 1)];
        ShowKind();
        _kindPending = true;
        _kindTimer?.Start(); // (re)starts the wait
        ShowNote();
    }

    /// <summary>Applies a kind still waiting to settle (the window closes, the room opens).</summary>
    public void Flush()
    {
        if (_kindPending) Changed(() => { });
    }

    private void Changed(Action update)
    {
        if (_loading) return;
        // Any change applies the whole rule, a kind still waiting to settle included.
        _kindPending = false;
        _kindTimer?.Stop();
        try
        {
            update();
            _target.SetRule(BuildRule());
            Refresh();
        }
        catch (Exception e)
        {
            LoungeLog.Error("character rule change failed: " + e);
        }
    }

    private CharacterRule BuildRule() => _kindValue switch
    {
        CharacterRuleKind.Single => new CharacterRule { Kind = CharacterRuleKind.Single, Character = _singleValue, Unique = _uniqueValue }, // kept only for random
        CharacterRuleKind.Seats => new CharacterRule { Kind = CharacterRuleKind.Seats, Seats = _seatValues.ToArray(), Unique = _uniqueValue },
        CharacterRuleKind.Banned => new CharacterRule { Kind = CharacterRuleKind.Banned, Banned = _bannedValues.ToList(), Unique = _uniqueValue },
        _ => new CharacterRule { Unique = _uniqueValue },
    };

    private CharacterRule Normalized(CharacterRule rule) => CharacterRules.Normalize(rule, _catalog);

    private string? SeatValue(int option)
    {
        if (option <= 0) return null;
        if (option <= _catalog.All.Count) return _catalog.All[option - 1];
        return _catalog.RandomId;
    }

    private int SingleOption(string value)
    {
        if (value == _catalog.RandomId && _catalog.RandomSelectable) return _catalog.All.Count;
        return Math.Max(0, IndexOf(_catalog.All, value));
    }

    private int SeatOption(string? value)
    {
        if (value == null) return 0;
        int i = IndexOf(_catalog.All, value);
        if (i >= 0) return i + 1;
        return value == _catalog.RandomId && _catalog.RandomSelectable ? _catalog.All.Count + 1 : 0;
    }

    // ───────────────────────────── rule → choices ─────────────────────────────

    /// <summary>Puts <paramref name="rule"/> on screen without applying it again.</summary>
    private void Load(CharacterRule rule)
    {
        _loading = true;
        try
        {
            _kindValue = rule.Kind;
            _uniqueValue = rule.Unique;
            if (rule.Kind == CharacterRuleKind.Single && rule.Character != null) _singleValue = rule.Character;
            if (rule.Kind == CharacterRuleKind.Seats)
            {
                for (int i = 0; i < _seatValues.Length; i++) _seatValues[i] = CharacterRules.FixedFor(rule, i);
            }
            if (rule.Kind == CharacterRuleKind.Banned)
            {
                _bannedValues.Clear();
                foreach (string b in rule.Banned) _bannedValues.Add(b);
            }

            _kind?.Show(Array.IndexOf(Kinds, _kindValue));
            _single?.Show(SingleOption(_singleValue));
            for (int i = 0; i < _seats.Count; i++) _seats[i].Show(SeatOption(_seatValues[i]));
            _bannedRow?.SetPicked(_bannedValues);
            if (_unique != null && _unique.IsNodeReady()) _unique.IsTicked = _uniqueValue;
        }
        finally
        {
            _loading = false;
        }
    }

    private void ShowKind()
    {
        bool single = _kindValue == CharacterRuleKind.Single;
        // One character for everyone can't be "no duplicates"; everyone random can (#131).
        bool unique = !single || _singleValue == _catalog.RandomId;
        bool changed = _singleRow.Visible != single
            || _seatsBox.Visible != (_kindValue == CharacterRuleKind.Seats)
            || (_bannedRow != null && _bannedRow.Visible) != (_kindValue == CharacterRuleKind.Banned)
            || (_unique != null && _unique.Visible != unique);
        _singleRow.Visible = single;
        _seatsBox.Visible = _kindValue == CharacterRuleKind.Seats;
        if (_bannedRow != null) _bannedRow.Visible = _kindValue == CharacterRuleKind.Banned;
        if (_unique != null) _unique.Visible = unique;
        if (changed) LayoutChanged?.Invoke();
    }

    // ───────────────────────────── note ─────────────────────────────

    /// <summary>The line under the choices; gone while there is nothing to say (#170: other lines follow the rule now).</summary>
    private void ShowNote()
    {
        (string text, Color color) = Note();
        if (_noteRow != null) _noteRow.Visible = text.Length > 0;
        _note.Show(text, color);
    }

    private (string Text, Color Color) Note()
    {
        CharacterRule rule = _target.Rule;
        if (_target.Lobby is { } lobby && !rule.IsFree)
        {
            List<RulePlayer> players = LobbyCharacters.Players(lobby, HostSession.Current is { } s ? s.Seats.SeatOf : null); // #122
            List<string> locked = players
                .Where(p => p.Character != _catalog.RandomId && p.Character.Length > 0 && !p.HasUnlocked(p.Character))
                .OrderBy(p => p.Seat)
                .Select(p => PlayerName(p.Id))
                .ToList();
            if (locked.Count > 0) return (LoungeText.Format("HOST.char.locked", ("names", string.Join(", ", locked))), UiKit.Warn);
            if (rule.Unique && CharacterRules.Resolve(rule, players, _catalog).UniqueBroken) return (LoungeText.Get("HOST.char.tooFew"), UiKit.Warn);
        }
        if (_kindValue == CharacterRuleKind.Seats) return (LoungeText.Get(_target.SeatsHintKey), UiKit.Muted);
        return rule.IsFree ? ("", UiKit.Muted) : (LoungeText.Get(_target.HintKey), UiKit.Muted);
    }

    private static string PlayerName(ulong id)
    {
        try
        {
            string name = SteamFriends.GetFriendPersonaName(new CSteamID(id));
            return string.IsNullOrEmpty(name) ? id.ToString() : TextSanitizer.CleanText(name, LobbyLimits.HostNameMaxChars);
        }
        catch (Exception)
        {
            return id.ToString();
        }
    }

    // ───────────────────────────── summary (the bar next to the button) ─────────────────────────────

    /// <summary>The rule in a few words for the state next to [Hosting Settings]: "Ironclad only", "No duplicates". Empty when free.</summary>
    /// <param name="shorter">One banned character as "1 banned", without its name (#189).</param>
    public static IReadOnlyList<string> SummaryParts(HostSession session, bool shorter) =>
        CharacterRuleHost.Applies(session) ? SummaryParts(session.CharacterRule, shorter) : Array.Empty<string>();

    /// <summary>"Ironclad only  ·  No duplicates": the room list's rule tag (#31). Null when free.</summary>
    public static string? Summary(CharacterRule rule) => rule.IsFree ? null : string.Join("  ·  ", SummaryParts(rule, shorter: false));

    private static IReadOnlyList<string> SummaryParts(CharacterRule rule, bool shorter)
    {
        var parts = new List<string>();
        switch (rule.Kind)
        {
            case CharacterRuleKind.Single when rule.Character == LobbyCharacters.RandomId:
                parts.Add(LoungeText.Get("HOST.char.sum.allRandom")); // #131
                break;
            case CharacterRuleKind.Single:
                parts.Add(LoungeText.Format("HOST.char.sum.single", ("name", Name(rule.Character!))));
                break;
            case CharacterRuleKind.Seats:
                parts.Add(LoungeText.Get("HOST.char.sum.seats"));
                break;
            case CharacterRuleKind.Banned:
                parts.Add(rule.Banned.Count == 1 && !shorter
                    ? LoungeText.Format("HOST.char.sum.bannedOne", ("name", Name(rule.Banned[0])))
                    : LoungeText.Format("HOST.char.sum.banned", ("count", rule.Banned.Count)));
                break;
        }
        if (rule.Unique) parts.Add(LoungeText.Get("HOST.char.sum.unique"));
        return parts;
    }

    // ───────────────────────────── helpers ─────────────────────────────

    /// <summary>A character's name as the game writes it ("The Ironclad"): on its own, or starting a phrase.</summary>
    internal static string Name(string id)
    {
        if (id == LobbyCharacters.RandomId) return LoungeText.Get("HOST.char.random");
        if (LobbyCharacters.IsStandIn(id)) return LobbyCharacters.StandInName(id, Name);
        return LobbyScreens.CharacterName(id) ?? id;
    }

    /// <summary>A character's name inside a sentence (#48): "the Ironclad" in English, so "The host banned the Ironclad".</summary>
    internal static string NameInText(string id) => CharacterNames.InSentence(Name(id), LoungeText.Language);

    private static string KindKey(CharacterRuleKind k) => k switch
    {
        CharacterRuleKind.Single => "HOST.char.kind.single",
        CharacterRuleKind.Seats => "HOST.char.kind.seats",
        CharacterRuleKind.Banned => "HOST.char.kind.banned",
        _ => "HOST.char.kind.free",
    };

    private static int IndexOf(IReadOnlyList<string> list, string value)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] == value) return i;
        }
        return -1;
    }

    private bool AnyFocused()
    {
        Control? focused = Root.GetViewport()?.GuiGetFocusOwner();
        return focused != null && Root.IsAncestorOf(focused);
    }

    private static HBoxContainer Indented(float indent)
    {
        var line = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false, CustomMinimumSize = new Vector2(0, 60) };
        line.AddThemeConstantOverride("separation", 16);
        line.AddChild(new Control { CustomMinimumSize = new Vector2(indent, 0), MouseFilter = Control.MouseFilterEnum.Ignore });
        return line;
    }
}
