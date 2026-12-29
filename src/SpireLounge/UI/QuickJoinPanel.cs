using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using SpireLounge.Core;
using SpireLounge.Game;
using SpireLounge.Localization;

namespace SpireLounge.UI;

/// <summary>
/// [Quick Join]'s conditions (#25), the same ones as when hosting: game
/// modes, an ascension range (up to this player's unlock), the character rule and the host's language (#71), AND
/// between kinds and OR inside one.
/// The line under them counts the rooms that fit right now, following every list refresh. [Find] goes to one of the
/// best (<see cref="QuickJoin.Pick"/>). Built like the room setup (#36): it takes the list's place on the Lounge screen,
/// with its own back button (Esc / B = [Cancel]); the controller's X (keyboard W) is [Find], as it opened the panel.
/// <para>#107: the same window is the list's [Filter] (<see cref="ForFilter"/>): the same conditions over the whole
/// ascension range, a "Join" line (◀ all rooms / joinable only / joinable · Match Mods too ▶, in place of the Match Mods
/// line) and "free seat only", every change applied to the list at once; [Done] and [Reset] instead of [Find] and [Cancel].</para>
/// <para>#199: when [Find] finds nothing, the ways on take its place: [Wait for a Room] (or [Stop Waiting], while the
/// player waits with these conditions) and [Host One Like This], next to [Cancel]. [Find] comes back when a condition
/// changes or a room fits.</para>
/// </summary>
internal sealed class QuickJoinPanel
{
    private const float PanelHalfWidth = 770; // as wide as the room setup: room for the character tickboxes
    private const float PanelTop = -390; // 1080p: y 150-900 — the room setup's bottom, 50 taller for the language line (#71)
    private const float PanelBottom = 360;
    private const float Indent = 300;

    /// <summary>The mode tickboxes: Blitz and Dread only in a game that has them (#124).</summary>
    private static RoomGameMode[] ModeOptions => Game.GameCompat.HasNewModes
        ? new[] { RoomGameMode.Standard, RoomGameMode.Custom, RoomGameMode.Daily, RoomGameMode.Blitz, RoomGameMode.Dread }
        : new[] { RoomGameMode.Standard, RoomGameMode.Custom, RoomGameMode.Daily };

    private static readonly CharacterCondition[] CharacterOptions =
        { CharacterCondition.Any, CharacterCondition.NoRule, CharacterCondition.OnlyCharacter, CharacterCondition.AllRandom }; // #131: everyone random

    /// <summary>The language line's choice (#71): any, or the ticked languages.</summary>
    private const int LanguageAny = 0, LanguagePick = 1;

    /// <summary>#107 [Filter]'s "Join" line: all rooms, joinable only, joinable or after Match Mods.</summary>
    private const int JoinAll = 0, JoinOnly = 1, JoinWithSync = 2;

    public Control Root { get; }

    /// <summary>The conditions as chosen now (normalized).</summary>
    public MatchConditions Conditions { get; private set; }

    /// <summary>#107: the list's filter as chosen now (conditions + the "Join" line + "free seat only"); null on Quick Join.</summary>
    public RoomFilter? Filter { get; private set; }

    private readonly int _top;
    private readonly Func<MatchConditions, QuickJoinPick>? _evaluate;
    private readonly Action<MatchConditions>? _onFind;

    // #107: the filter's own parts.
    private readonly bool _isFilter;
    private readonly Func<RoomFilter, int>? _countShown;
    private readonly Action<RoomFilter>? _onFilterChanged;
    private readonly HostSettingsPaginator? _joinKind;
    private readonly NTickbox? _freeSeat;
    private readonly List<(RoomGameMode Mode, NTickbox Box)> _modes = new();
    private readonly Hint _modesNote;
    private readonly HostSettingsPaginator? _minAsc;
    private readonly HostSettingsPaginator? _maxAsc;
    private readonly Hint _ascNote;
    private readonly HostSettingsPaginator? _charKind;
    private readonly CharacterPickLine _charRow;
    private readonly Hint _charNote;
    private readonly HostSettingsPaginator? _langKind;
    private readonly TickboxFlow _langRow;
    private readonly List<(string Code, NTickbox Box)> _langs = new();
    private readonly Hint _langNote;
    private bool _pickLanguages;
    private readonly NTickbox? _sync; // Quick Join only (#107: the filter has its "Join" line)
    private readonly Label _count;
    private readonly Label _left;
    private readonly NButton _findButton;
    private readonly NButton _cancelButton;

    // #199: in [Find]'s place after it found nothing. Null on the filter.
    private readonly NButton? _waitButton;
    private readonly Label? _waitLabel;
    private readonly NButton? _hostButton;
    private bool _foundNothing;
    private readonly NBackButton? _back;

    /// <param name="conditions">The conditions to start with (the last ones used).</param>
    /// <param name="myMaxAscension">This player's highest multiplayer ascension; the range stops there.</param>
    /// <param name="evaluate">Counts the rooms that fit, from the list as it is now.</param>
    /// <param name="onWait">[Wait for a Room] / [Stop Waiting] (#199).</param>
    /// <param name="onHost">[Host One Like This]: the room setup, filled from the conditions.</param>
    public QuickJoinPanel(MatchConditions conditions, int myMaxAscension, Func<MatchConditions, QuickJoinPick> evaluate,
        Action<MatchConditions> onFind, Action<MatchConditions> onWait, Action<MatchConditions> onHost, Action onCancel)
        : this(conditions, myMaxAscension, evaluate, onFind, onCancel, filter: null, null, null, null)
    {
        _waitButton = UiKit.TextButton("", new Vector2(310, 78), primary: true, () => Later(() => onWait(Conditions)), out _waitLabel);
        _waitButton.Name = "QuickWait";
        UiKit.Place(_waitButton, 0.5f, 1, 0.5f, 1, -530, -167, -220, -89);
        Root.AddChild(_waitButton);
        _hostButton = UiKit.TextButton(LoungeText.Get("QUICK.none.host"), new Vector2(410, 78), primary: true, () => Later(() => onHost(Conditions)), out Label hostLabel);
        _hostButton.Name = "QuickHost";
        UiKit.Place(_hostButton, 0.5f, 1, 0.5f, 1, -205, -167, 205, -89);
        Root.AddChild(_hostButton);
        UiKit.FitTogether(_waitLabel, hostLabel);
        ShowButtons();
    }

    /// <summary>
    /// The list's [Filter] (#107): <paramref name="filter"/> to start with; every change goes to <paramref name="onChanged"/>
    /// at once; <paramref name="countShown"/> counts the rows the list would show. The range is the game's whole
    /// ascension range: the list may look above this player's unlock.
    /// </summary>
    public static QuickJoinPanel ForFilter(RoomFilter filter, Func<RoomFilter, int> countShown, Action<RoomFilter> onChanged, Action onDone, Action onReset) =>
        new(filter.Conditions, RoomMatch.MaxAscension, null, null, onDone, filter, countShown, onChanged, onReset);

    private QuickJoinPanel(MatchConditions conditions, int myMaxAscension, Func<MatchConditions, QuickJoinPick>? evaluate,
        Action<MatchConditions>? onFind, Action onCancel, RoomFilter? filter, Func<RoomFilter, int>? countShown,
        Action<RoomFilter>? onFilterChanged, Action? onReset)
    {
        _top = Math.Clamp(myMaxAscension, 0, RoomMatch.MaxAscension);
        Conditions = RoomMatch.Normalize(conditions, _top);
        _evaluate = evaluate;
        _onFind = onFind;
        _isFilter = filter != null;
        _countShown = countShown;
        _onFilterChanged = onFilterChanged;
        if (filter != null) Filter = filter with { Conditions = Conditions };

        Root = new Control { Name = _isFilter ? "SpireLoungeFilter" : "SpireLoungeQuickJoin", MouseFilter = Control.MouseFilterEnum.Stop };
        Root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        NinePatchRect panel = UiKit.Panel(UiKit.PanelTint);
        UiKit.Place(panel, 0.5f, 0.5f, 0.5f, 0.5f, -PanelHalfWidth, PanelTop, PanelHalfWidth, PanelBottom);
        panel.MouseFilter = Control.MouseFilterEnum.Stop;
        Root.AddChild(panel);

        var margin = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 40);
        margin.AddThemeConstantOverride("margin_right", 40);
        margin.AddThemeConstantOverride("margin_top", 22);
        margin.AddThemeConstantOverride("margin_bottom", 24);
        panel.AddChild(margin);

        var column = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 6);
        margin.AddChild(column);

        Label title = UiKit.Label(LoungeText.Get(_isFilter ? "FILTER.title" : "QUICK.title"), UiKit.TitleFont, 40, UiKit.Gold, minSize: 24, outline: 12, outlineColor: UiKit.GoldOutline);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(title);
        column.AddChild(RoomSetupPanel.Divider(4));

        // Game modes: a tickbox each; none ticked = any.
        HBoxContainer modeRow = RoomSetupPanel.Row(LoungeText.Get("QUICK.mode"));
        foreach (RoomGameMode m in ModeOptions)
        {
            NTickbox t = UiKit.Tickbox(ModeName(m), new Vector2(180, 56), fontSize: 24, hug: true); // #92: the "any" hint right after the last one
            t.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            t.Name = "QuickJoinMode_" + m; // #182: the kit ticks a mode in any language
            RoomGameMode mode = m;
            t.Connect(NTickbox.SignalName.Toggled, Callable.From<NTickbox>(_ => Changed()));
            t.Connect(Node.SignalName.Ready, Callable.From(() => t.IsTicked = Conditions.Modes.Contains(mode)));
            modeRow.AddChild(t);
            _modes.Add((m, t));
        }
        _modesNote = Note("QuickJoinModesHint");
        modeRow.AddChild(_modesNote.Root);
        column.AddChild(modeRow);

        // Ascension: lowest and highest, up to what this player unlocked (the game would lower a higher room for everyone).
        HBoxContainer ascRow = RoomSetupPanel.Row(LoungeText.Get("QUICK.ascension"));
        List<string> levels = Enumerable.Range(0, _top + 1).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();
        _minAsc = HostSettingsPaginator.Create(levels, Conditions.MinAscension, _ => Changed(fromMin: true), "QuickJoinMinAscension");
        _maxAsc = HostSettingsPaginator.Create(levels, Conditions.MaxAscension ?? _top, _ => Changed(fromMin: false), "QuickJoinMaxAscension");
        if (_minAsc != null)
        {
            _minAsc.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            ascRow.AddChild(_minAsc);
        }
        // #92: as big as the values. #97 (test-040): Kreon's "~" is small and sits high, so the Latin-font languages get
        // an en dash; Korean, Chinese and Japanese keep their "~" (their fonts draw it in the middle).
        Label to = UiKit.Label(RangeMark.For(LoungeText.Language), UiKit.BoldFont, 32, UiKit.Cream, outline: 8, outlineColor: new Color(0, 0, 0, 0.6f));
        to.Name = "QuickJoinAscensionTo";
        to.VerticalAlignment = VerticalAlignment.Center;
        to.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        ascRow.AddChild(to);
        if (_maxAsc != null)
        {
            _maxAsc.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            ascRow.AddChild(_maxAsc);
        }
        _ascNote = Note("QuickJoinAscensionHint");
        ascRow.AddChild(_ascNote.Root);
        column.AddChild(ascRow);

        // Characters: any / rooms without a rule / one-character rooms (of the ticked characters) / everyone random (#131).
        HBoxContainer charRow = RoomSetupPanel.Row(LoungeText.Get("QUICK.characters"));
        _charKind = HostSettingsPaginator.Create(CharacterOptions.Select(c => LoungeText.Get(CharacterKey(c))).ToList(),
            Array.IndexOf(CharacterOptions, Conditions.CharacterRule), _ => Changed(), "QuickJoinCharacterRule");
        if (_charKind != null)
        {
            _charKind.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            charRow.AddChild(_charKind);
        }
        _charNote = Note("QuickJoinCharacterHint");
        charRow.AddChild(_charNote.Root);
        column.AddChild(charRow);

        // A tickbox each while they fit on the line, else [Choose (N)] and a list window (#104: modded games bring dozens).
        // #97 (test-040: "The Necrobinder" shrank to fit 200 px): a tickbox is as wide as the name. The autotest's
        // stand-ins pad a long list (#48).
        _charRow = new CharacterPickLine(LobbyCharacters.WithStandIns(LobbyCharacters.StandardCatalog(randomSelectable: false).All),
            CharacterRuleSection.Name, LoungeText.Get("QUICK.characters"), max: null, Indent, room: PanelHalfWidth * 2 - 80 - Indent - 16,
            minWidth: 200, "QuickJoinCharacters", visible: true);
        _charRow.SetPicked(Conditions.Characters);
        _charRow.Relaid += LinkFocus;
        _charRow.Changed += () => Changed();
        column.AddChild(_charRow.Root);

        // The host's language (#71): any, or the ticked ones (OR). The codes are the list's ("KO"), in the game's order.
        _pickLanguages = Conditions.Languages.Count > 0;
        HBoxContainer langRow = RoomSetupPanel.Row(LoungeText.Get("QUICK.language"));
        _langKind = HostSettingsPaginator.Create(new[] { LoungeText.Get("QUICK.lang.any"), LoungeText.Get("QUICK.lang.pick") },
            _pickLanguages ? LanguagePick : LanguageAny, i => LanguageKindChanged(i == LanguagePick), "QuickJoinLanguage");
        if (_langKind != null)
        {
            _langKind.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            langRow.AddChild(_langKind);
        }
        _langNote = Note("QuickJoinLanguageHint");
        langRow.AddChild(_langNote.Root);
        column.AddChild(langRow);

        _langRow = new TickboxFlow(Indent);
        _langRow.Relaid += LinkFocus;
        foreach (string code in MemberLanguages.Known)
        {
            string label = MemberLanguages.Label(code);
            // #72 (test-033): a longer code ("ZH-TW") gets a wider box, so it doesn't run into the next one.
            NTickbox t = UiKit.Tickbox(label, new Vector2(Math.Max(125, 64 + label.Length * 24), 56), fontSize: 24);
            t.Name = "QuickJoinLanguage_" + code;
            string language = code;
            t.Connect(NTickbox.SignalName.Toggled, Callable.From<NTickbox>(_ => Changed()));
            t.Connect(Node.SignalName.Ready, Callable.From(() => t.IsTicked = Conditions.Languages.Contains(language)));
            _langRow.Add(t);
            _langs.Add((code, t));
        }
        column.AddChild(_langRow.Root);

        if (_isFilter)
        {
            // #107: ◀ all rooms / joinable only / joinable · Match Mods too ▶ and "free seat only", one line (the window
            // is as tall as Quick Join's: this line takes the Match Mods line's place).
            HBoxContainer joinRow = RoomSetupPanel.Row(LoungeText.Get("FILTER.join"));
            RoomFilter start = Filter!;
            int join = start.JoinableOnly ? Conditions.IncludeModSync ? JoinWithSync : JoinOnly : JoinAll;
            _joinKind = HostSettingsPaginator.Create(
                new[] { LoungeText.Get("FILTER.join.all"), LoungeText.Get("FILTER.joinable"), LoungeText.Get("FILTER.joinableSync") },
                join, _ => Changed(), "FilterJoin");
            if (_joinKind != null)
            {
                _joinKind.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
                joinRow.AddChild(_joinKind);
            }
            NTickbox free = UiKit.Tickbox(LoungeText.Get("FILTER.freeSeat"), new Vector2(200, 56), fontSize: 24, hug: true);
            free.Name = "FilterFreeSeat";
            free.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            free.Connect(NTickbox.SignalName.Toggled, Callable.From<NTickbox>(_ => Changed()));
            free.Connect(Node.SignalName.Ready, Callable.From(() => free.IsTicked = start.FreeSeatOnly));
            joinRow.AddChild(free);
            _freeSeat = free;
            column.AddChild(joinRow);
        }
        else
        {
            // ⟳ rooms too? Joining them means Match Mods and a restart, so [Find] then opens the room instead of joining.
            HBoxContainer syncRow = RoomSetupPanel.Row(LoungeText.Get("QUICK.syncLabel"));
            NTickbox sync = UiKit.Tickbox(LoungeText.Get("QUICK.sync"), new Vector2(760, 56), fontSize: 24);
            sync.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            sync.Connect(NTickbox.SignalName.Toggled, Callable.From<NTickbox>(_ => Changed()));
            sync.Connect(Node.SignalName.Ready, Callable.From(() => sync.IsTicked = Conditions.IncludeModSync));
            syncRow.AddChild(sync);
            _sync = sync;
            column.AddChild(syncRow);
        }

        column.AddChild(RoomSetupPanel.Divider(6));

        // How many rooms fit, live.
        _count = UiKit.Label("", UiKit.BoldFont, 30, UiKit.Good, minSize: 18, outline: 10, outlineColor: new Color(0, 0, 0, 0.6f));
        _count.Name = "QuickCount";
        _count.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(_count);
        _left = RoomSetupPanel.Text("", 22, UiKit.Muted);
        _left.HorizontalAlignment = HorizontalAlignment.Center;
        _left.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _left.Visible = !_isFilter; // #107: the filter leaves nothing out on the way to a join
        column.AddChild(_left);

        // [Find] and [Cancel] where the list has its middle buttons, so the eye and the controller stay in the same place.
        // #107: the filter's [Done] (closes; every change is already on the list) and [Reset] stand there instead.
        if (_isFilter)
        {
            _findButton = UiKit.TextButton(LoungeText.Get("FILTER.done"), new Vector2(315, 78), primary: true, () => Later(onCancel));
            _findButton.Name = "FilterDone";
        }
        else
        {
            _findButton = UiKit.TextButton(LoungeText.Get("QUICK.find"), new Vector2(315, 78), primary: true, () => Later(Find));
        }
        UiKit.Place(_findButton, 0.5f, 1, 0.5f, 1, -335, -167, -20, -89);
        Root.AddChild(_findButton);
        if (!_isFilter) HotkeyGlyph.Add(_findButton, QuickJoinHotkey.Action);

        _cancelButton = _isFilter
            ? UiKit.TextButton(LoungeText.Get("FILTER.reset"), new Vector2(315, 78), primary: false, () => Later(onReset!))
            : UiKit.TextButton(LoungeText.Get("SETUP.cancel"), new Vector2(315, 78), primary: false, () => Later(onCancel));
        if (_isFilter) _cancelButton.Name = "FilterReset";
        UiKit.Place(_cancelButton, 0.5f, 1, 0.5f, 1, 20, -167, 335, -89);
        Root.AddChild(_cancelButton);

        _back = UiKit.Instantiate<NBackButton>(UiKit.BackButtonScene);
        if (_back != null)
        {
            _back.Name = "BackButton";
            _back.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => Later(onCancel)));
            Root.AddChild(_back);
        }

        ShowConditions();
        ShowCount();
    }

    private static void Later(Action action) => Callable.From(action).CallDeferred();

    public Control DefaultFocus => _foundNothing && _waitButton != null ? _waitButton : _findButton;

    /// <summary>#199: [Find] found nothing: [Wait for a Room] · [Host One Like This] in its place.</summary>
    public void FoundNothing()
    {
        if (_foundNothing || !GodotObject.IsInstanceValid(Root)) return;
        _foundNothing = true;
        ShowButtons();
        LinkFocus();
    }

    /// <summary>
    /// [Find] · [Cancel], or the three after a search that found nothing. A pad's focus on a button that goes moves to
    /// the one that takes its place.
    /// </summary>
    private void ShowButtons()
    {
        if (_waitButton == null || _hostButton == null || _waitLabel == null) return;
        bool waiting = Wait.WaitSession.Request is { FromList: false } r && r.Conditions.Equals(Conditions);
        UiKit.SetText(_waitLabel, LoungeText.Get(waiting ? "WAIT.stop" : "WAIT.start"));
        bool focusGoes = (_foundNothing ? _findButton.HasFocus() : _waitButton.HasFocus() || _hostButton.HasFocus());
        _findButton.Visible = !_foundNothing;
        _waitButton.Visible = _hostButton.Visible = _foundNothing;
        if (_foundNothing) UiKit.Place(_cancelButton, 0.5f, 1, 0.5f, 1, 220, -167, 530, -89);
        else UiKit.Place(_cancelButton, 0.5f, 1, 0.5f, 1, 20, -167, 335, -89);
        if (focusGoes) DefaultFocus.GrabFocus();
    }

    /// <summary>#199: the wait started or ended elsewhere (the marker's ✕): [Wait for a Room] or [Stop Waiting].</summary>
    public void WaitChanged()
    {
        if (_foundNothing && GodotObject.IsInstanceValid(Root)) ShowButtons();
    }

    /// <summary>The conditions changed or a room fits now: [Find] again.</summary>
    private void FindAgain()
    {
        if (!_foundNothing) return;
        _foundNothing = false;
        ShowButtons();
        LinkFocus();
    }

    /// <summary>Call once <see cref="Root"/> is in the tree, and again when the Lounge comes back on top with the panel open.</summary>
    public void Activate()
    {
        _back?.Enable();
        LinkFocus();
    }

    /// <summary>Releases Esc / B: another screen is on top, or the panel is going away.</summary>
    public void Deactivate()
    {
        if (GodotObject.IsInstanceValid(_back)) _back!.Disable(); // #222: as the room setup's
    }

    /// <summary>Set by the autotest kit (#222, <c>pretend quickFails</c>): [Quick Join]'s window fails once it is on screen. False outside a test run.</summary>
    internal static bool PretendBroken { get; set; }

    /// <summary>[Find], also from the controller's X.</summary>
    public void Find()
    {
        try
        {
            if (_onFind == null || !GodotObject.IsInstanceValid(Root) || !Root.IsVisibleInTree()) return;
            _onFind(Conditions);
        }
        catch (Exception e)
        {
            LoungeLog.Error("quick join: find failed: " + e);
        }
    }

    /// <summary>The list changed (a refresh): count again.</summary>
    public void ShowCount()
    {
        if (!GodotObject.IsInstanceValid(_count)) return;
        if (_isFilter)
        {
            // #107: the rows the list shows with this filter (and the search box).
            int shown = _countShown!(Filter!);
            UiKit.SetText(_count, shown > 0 ? LoungeText.Count("FILTER.count", shown, ("count", shown)) : LoungeText.Get("LIST.noMatch"));
            _count.AddThemeColorOverride("font_color", shown > 0 ? UiKit.Good : UiKit.Cream);
            return;
        }
        QuickJoinPick pick = _evaluate!(Conditions);
        if (pick.Candidates > 0)
        {
            FindAgain(); // #199
            UiKit.SetText(_count, LoungeText.Count("QUICK.count", pick.Candidates, ("count", pick.Candidates)));
            _count.AddThemeColorOverride("font_color", UiKit.Good);
        }
        else
        {
            // #199: with the people who wait for one, a reason to host.
            string none = LoungeText.Get("QUICK.countNone");
            int people = Wait.WaitCrowd.Others;
            UiKit.SetText(_count, people > 0 ? $"{none}  ·  {LoungeText.Format("WAIT.people", ("count", people))}" : none);
            _count.AddThemeColorOverride("font_color", UiKit.Cream);
        }
        UiKit.SetText(_left, LeftOut(pick));
    }

    /// <summary>"Also: 2 need Match Mods · 1 too far …" — what fits but is left out, so the player knows what to change.</summary>
    public static string LeftOut(QuickJoinPick pick)
    {
        var parts = new List<string>();
        if (pick.NeedsModSync > 0) parts.Add(LoungeText.Format("QUICK.left.sync", ("count", pick.NeedsModSync)));
        if (pick.TooHigh > 0) parts.Add(LoungeText.Format("QUICK.left.high", ("count", pick.TooHigh)));
        if (pick.TooFar > 0) parts.Add(LoungeText.Format("QUICK.left.far", ("count", pick.TooFar), ("ms", QuickJoin.MaxPingMs)));
        if (pick.RecentlyFailed > 0) parts.Add(LoungeText.Format("QUICK.left.failed", ("count", pick.RecentlyFailed)));
        return string.Join("  ·  ", parts);
    }

    // ───────────────────────────── values ─────────────────────────────

    private void Changed(bool? fromMin = null)
    {
        try
        {
            int min = _minAsc?.Index ?? Conditions.MinAscension;
            int max = _maxAsc?.Index ?? (Conditions.MaxAscension ?? _top);
            // Moving one end past the other drags the other along (so A10 only is two presses, not four).
            if (min > max)
            {
                if (fromMin == true) max = min;
                else min = max;
            }
            CharacterCondition kind = _charKind != null ? CharacterOptions[Math.Clamp(_charKind.Index, 0, CharacterOptions.Length - 1)] : Conditions.CharacterRule;
            Conditions = RoomMatch.Normalize(new MatchConditions
            {
                Modes = _modes.Where(m => m.Box.IsTicked).Select(m => m.Mode).ToList(),
                MinAscension = min,
                MaxAscension = max,
                CharacterRule = kind,
                Characters = _charRow.Picked.ToList(),
                Languages = _pickLanguages ? _langs.Where(l => l.Box.IsTicked).Select(l => l.Code).ToList() : Array.Empty<string>(),
                IncludeModSync = _isFilter ? (_joinKind != null ? _joinKind.Index == JoinWithSync : Conditions.IncludeModSync) : _sync?.IsTicked == true,
            }, _top);
            if (_isFilter)
            {
                // #107: the list follows every change at once (the window covers it, the count line shows the result).
                Filter = new RoomFilter
                {
                    Conditions = Conditions,
                    JoinableOnly = _joinKind != null ? _joinKind.Index != JoinAll : Filter!.JoinableOnly,
                    FreeSeatOnly = _freeSeat?.IsTicked == true,
                };
                _onFilterChanged!(Filter);
            }
            FindAgain(); // #199: other conditions, not searched for yet
            ShowConditions();
            ShowCount();
        }
        catch (Exception e)
        {
            LoungeLog.Error("quick join: condition change failed: " + e);
        }
    }

    /// <summary>
    /// ◀ Any / Choose ▶ on the language line (#71). Choosing with nothing ticked ticks this player's own game language
    /// first, the usual wish ("rooms that speak my language"); back to any keeps the ticks for the next time.
    /// </summary>
    private void LanguageKindChanged(bool pick)
    {
        _pickLanguages = pick;
        if (pick && !_langs.Any(l => l.Box.IsTicked))
        {
            string mine = SpireLounge.Host.ProfileStore.MyLanguage; // #77: the main language, the game's unless chosen
            foreach (var (code, box) in _langs)
            {
                if (code == mine && box.IsNodeReady()) box.IsTicked = true;
            }
        }
        Changed();
    }

    private void ShowConditions()
    {
        _modesNote.Show(Conditions.Modes.Count == 0 ? LoungeText.Get("QUICK.anyMode") : LockedModesNote(Conditions.Modes));

        int max = Conditions.MaxAscension ?? _top;
        if (_minAsc != null && _minAsc.Index != Conditions.MinAscension) _minAsc.Show(Conditions.MinAscension);
        if (_maxAsc != null && _maxAsc.Index != max) _maxAsc.Show(max);
        string asc = _top == 0 ? LoungeText.Get("QUICK.asc.none")
            : Conditions.MinAscension == 0 && Conditions.MaxAscension == null ? (_isFilter ? LoungeText.Get("FILTER.asc.any") : LoungeText.Format("QUICK.asc.any", ("max", _top)))
            : Conditions.MinAscension == max ? LoungeText.Format("QUICK.asc.exact", ("n", max))
            : LoungeText.Format("QUICK.asc.range", ("min", Conditions.MinAscension), ("max", max));
        _ascNote.Show(asc);

        bool only = Conditions.CharacterRule == CharacterCondition.OnlyCharacter;
        bool wasShown = _charRow.Visible;
        _charRow.Visible = only;
        _charNote.Show(only ? LoungeText.Get(Conditions.Characters.Count == 0 ? "QUICK.char.onlyAny" : "QUICK.char.onlyHint") : "");

        bool langsWereShown = _langRow.Root.Visible;
        _langRow.Root.Visible = _pickLanguages;
        _langNote.Show(_pickLanguages ? LoungeText.Get(Conditions.Languages.Count == 0 ? "QUICK.lang.none" : "QUICK.lang.hint") : "");
        if (wasShown != only || langsWereShown != _pickLanguages) LinkFocus();
    }

    private static string ModeName(RoomGameMode m) => RoomRow.ModeName(m);

    /// <summary>
    /// #182: a ticked mode this player hasn't unlocked finds no room it can join — the note says so, and what opens it
    /// ("Dread locked · Solo Ascension 10 win · all characters 2/6"); in the "?" tip when it doesn't fit (<see cref="Hint"/>).
    /// </summary>
    private static string LockedModesNote(IEnumerable<RoomGameMode> ticked)
    {
        IReadOnlyList<ModeLock>? locks = GameCompat.MyModeLocks();
        if (locks == null) return "";
        return string.Join("\n", ticked.Where(m => ModeUnlocks.For(locks, m) != null).Select(RoomRow.ModeLockedText));
    }

    private static string CharacterKey(CharacterCondition c) => c switch
    {
        CharacterCondition.NoRule => "QUICK.char.noRule",
        CharacterCondition.OnlyCharacter => "QUICK.char.only",
        CharacterCondition.AllRandom => "QUICK.char.allRandom",
        _ => "QUICK.char.any",
    };

    // #92: one hint part per line (words, or "?" with the words in a hover tip when they don't fit).
    private Hint Note(string name)
    {
        var hint = new Hint(name);
        hint.StopChanged += LinkFocus;
        return hint;
    }

    // ───────────────────────────── focus ─────────────────────────────

    /// <summary>
    /// Top to bottom: modes, ascension (min / max), character kind, the characters while shown, language kind, the
    /// languages while shown, Match Mods, then
    /// [Find] / [Cancel]. Every neighbour is set, so a controller never wanders onto the hidden list below.
    /// </summary>
    private void LinkFocus()
    {
        if (!Root.IsInsideTree()) return;
        // #92: each line's hint "?" (when shown) is its last stop.
        var lines = new List<List<Control>> { _modesNote.WithStop(_modes.Select(m => (Control)m.Box).ToList()) };
        var asc = new List<Control>();
        if (_minAsc != null) asc.Add(_minAsc);
        if (_maxAsc != null) asc.Add(_maxAsc);
        if (asc.Count > 0) lines.Add(_ascNote.WithStop(asc));
        if (_charKind != null) lines.Add(_charNote.WithStop(new List<Control> { _charKind }));
        if (_charRow.Visible) lines.AddRange(_charRow.Lines());
        if (_langKind != null) lines.Add(_langNote.WithStop(new List<Control> { _langKind }));
        if (_langRow.Root.Visible) lines.AddRange(_langRow.Lines());
        if (_sync != null) lines.Add(new List<Control> { _sync });
        if (_isFilter) // #107: the "Join" line
        {
            var join = new List<Control>();
            if (_joinKind != null) join.Add(_joinKind);
            if (_freeSeat != null) join.Add(_freeSeat);
            if (join.Count > 0) lines.Add(join);
        }
        FocusLines.Link(lines, _foundNothing && _waitButton != null && _hostButton != null
            ? new List<Control> { _waitButton, _hostButton, _cancelButton } // #199
            : new List<Control> { _findButton, _cancelButton });
    }
}
