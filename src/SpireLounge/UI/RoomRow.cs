using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using SpireLounge.Core;
using SpireLounge.Game;
using SpireLounge.Localization;

namespace SpireLounge.UI;

/// <summary>Column widths shared by the header and the rows (1920×1080 layout). The room title takes the rest.</summary>
internal static class RoomColumns
{
    /// <summary>#97 (test-040: "name KO 🇰🇷" ran up to the Type column): wider, and <see cref="HostGap"/> kept free at its end.</summary>
    public const int Host = 290;

    /// <summary>Room the host's name, language and flag leave free before the Type column (#97).</summary>
    public const int HostGap = 16;
    public const int Mode = 170;
    /// <summary>#102 (test-041: "Ascensione" "Giocatori" met in the header): 10 wider each, see <see cref="HeaderInset"/>.</summary>
    public const int Ascension = 140;
    public const int Players = 130;
    public const int Status = 230;
    public const int Ping = 120;
    public const int Separation = 12;

    /// <summary>
    /// Kept free on each side of a centred header (#102): a long header shrinks to the column less this, so two
    /// neighbours stay at least 2 × inset + <see cref="Separation"/> apart in every language.
    /// </summary>
    public const int HeaderInset = 10;
    public const int SidePadding = 18;

    /// <summary>Lays out title + the six fixed columns in one row.</summary>
    public static HBoxContainer Row(Control title, Control host, Control mode, Control ascension, Control players, Control status, Control ping)
    {
        var box = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        box.AddThemeConstantOverride("separation", Separation);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        title.CustomMinimumSize = new Vector2(120, 0);
        box.AddChild(title);
        Add(box, host, Host);
        Add(box, mode, Mode);
        Add(box, ascension, Ascension);
        Add(box, players, Players);
        Add(box, status, Status);
        Add(box, ping, Ping);
        return box;
    }

    private static void Add(HBoxContainer box, Control c, int width)
    {
        c.CustomMinimumSize = new Vector2(width, 0);
        c.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        box.AddChild(c);
    }
}

/// <summary>
/// One room in the list: a game NButton (the game's click/hover sounds and controller "select"), a panel
/// background that lights up on hover/focus, and plain Labels. Room titles and names come from other players,
/// so they only ever go into Labels (no rich text, design doc §7.1).
/// </summary>
internal sealed class RoomRow
{
    public const int Height = 96;
    // #16: about the size of the game's other lists (its Join Friend buttons use 40 at 100 tall), a little smaller for seven columns.
    public const int TitleFontSize = 32;
    public const int SubFontSize = 22;
    public const int CellFontSize = 28;
    private const int StatusIconSize = 34;
    private const int HostIconSize = 30;

    public NButton Button { get; }
    public RoomEntry Entry { get; private set; }

    private readonly NinePatchRect _bg;
    private readonly Label _title;
    private readonly Label _sub;
    private readonly Label _ruleTag;
    private readonly Label _host;
    private readonly TextureRect _hostIcon;
    private readonly Label _hostLang;
    private readonly HBoxContainer _hostBox;
    private readonly NameTag _hostTag; // #77: the host's language and flag after the name
    private readonly Label _mode;
    private readonly Label _ascension;
    private readonly Label _players;
    private readonly Label _status;
    private readonly TextureRect _statusIcon;
    private readonly Label _ping;
    private Tween? _tween;
    private bool _lit;

    public ulong LobbyId => Entry.Room.LobbyId;

    public RoomRow(RoomEntry entry, Action<RoomRow> onPressed)
    {
        Entry = entry;
        Button = new NButton
        {
            Name = "Room" + entry.Room.LobbyId,
            CustomMinimumSize = new Vector2(0, Height),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            FocusMode = Control.FocusModeEnum.All,
            MouseFilter = Control.MouseFilterEnum.Stop,
        };

        _bg = UiKit.Panel(UiKit.RowTint);
        _bg.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        Button.AddChild(_bg);

        _title = Cell(UiKit.BoldFont, TitleFontSize, UiKit.Cream, 18);
        _sub = Cell(UiKit.RegularFont, SubFontSize, UiKit.Muted, 14);
        var titleBox = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
        titleBox.AddThemeConstantOverride("separation", -2);
        titleBox.AddChild(_title);
        // The host's character rule (#31) goes first on the second line, in gold: "Silent only  ·  No duplicates".
        _ruleTag = Cell(UiKit.BoldFont, SubFontSize, UiKit.Gold, 14);
        _ruleTag.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
        _ruleTag.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        _sub.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        var subRow = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        subRow.AddThemeConstantOverride("separation", 14);
        subRow.AddChild(_ruleTag);
        subRow.AddChild(_sub);
        titleBox.AddChild(subRow);

        _host = Cell(UiKit.RegularFont, CellFontSize, UiKit.Cream, 14);
        _host.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _hostIcon = new TextureRect
        {
            CustomMinimumSize = new Vector2(HostIconSize, HostIconSize),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            SelfModulate = UiKit.Friend,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
        };
        // The host's game language (#71), small after the name ("KO"): the name gives way (ellipsis), the code never does.
        _hostLang = Cell(UiKit.BoldFont, SubFontSize, UiKit.Muted, 14);
        _hostLang.Name = "HostLanguage";
        _hostLang.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
        _hostLang.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
        var hostBox = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        hostBox.AddThemeConstantOverride("separation", 6);
        hostBox.AddChild(_hostIcon);
        hostBox.AddChild(_host);
        hostBox.AddChild(_hostLang);
        Label hostCountry = Cell(UiKit.BoldFont, SubFontSize, UiKit.Muted, 14); // a country without a flag picture, as text
        hostCountry.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
        hostCountry.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
        _hostTag = NameTag.Around(hostBox, _host, _hostLang, hostCountry, flagHeight: 18);
        // #72 (test-035: "KO 🇰🇷" sat at the column's right end, under the Type header): the language and flag follow
        // the name; the name keeps its own width (FitHostName) and the room left over goes to the end.
        _host.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        _hostBox = hostBox;
        hostBox.AddChild(new Control { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        // #97: the language's width is known only once it is laid out in its own font: fit the name again then.
        _hostLang.Connect(Control.SignalName.Resized, Callable.From(FitHostName));
        hostCountry.Connect(Control.SignalName.Resized, Callable.From(FitHostName));
        _mode = Cell(UiKit.RegularFont, CellFontSize, UiKit.Cream, 14);
        _ascension = Cell(UiKit.RegularFont, CellFontSize, UiKit.Cream, 14, center: true);
        _players = Cell(UiKit.RegularFont, CellFontSize, UiKit.Cream, 14, center: true);
        _status = Cell(UiKit.BoldFont, CellFontSize, UiKit.Good, 14);
        _status.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming; // sized by its text inside the centered status box
        _status.Name = "RoomStatus"; // autotest targets (#112: test-057 reads a full row's word and that it has no icon)
        _statusIcon = new TextureRect
        {
            Name = "RoomStatusIcon",
            CustomMinimumSize = new Vector2(StatusIconSize, StatusIconSize),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        var statusBox = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
        statusBox.AddThemeConstantOverride("separation", 8);
        statusBox.AddChild(_statusIcon);
        statusBox.AddChild(_status);
        _ping = Cell(UiKit.RegularFont, CellFontSize, UiKit.Cream, 14, center: true);

        var margin = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", RoomColumns.SidePadding);
        margin.AddThemeConstantOverride("margin_right", RoomColumns.SidePadding);
        margin.AddThemeConstantOverride("margin_top", 4);
        margin.AddThemeConstantOverride("margin_bottom", 4);
        margin.AddChild(RoomColumns.Row(titleBox, hostBox, _mode, _ascension, _players, statusBox, _ping));
        Button.AddChild(margin);
        UiKit.IgnoreMouseRecursive(Button);

        Button.Connect(NClickableControl.SignalName.Focused, Callable.From<NClickableControl>(_ => Light(true)));
        Button.Connect(NClickableControl.SignalName.Unfocused, Callable.From<NClickableControl>(_ => Light(false)));
        Button.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => onPressed(this)));

        Update(entry);
    }

    /// <summary>
    /// The host's name takes its text's width, at most what the column leaves after the icon, language and flag (#72):
    /// a long name gives way (ellipsis), the language and flag stay right after it.
    /// </summary>
    private void FitHostName()
    {
        int separation = _hostBox.GetThemeConstant("separation");
        float others = 0;
        foreach (Node child in _hostBox.GetChildren())
        {
            if (child == _host || child is not Control c || !c.Visible || c.SizeFlagsHorizontal.HasFlag(Control.SizeFlags.Expand)) continue;
            others += Math.Max(c.CustomMinimumSize.X, c.GetCombinedMinimumSize().X) + separation;
        }
        Font font = _host.GetThemeFont(MegaCrit.Sts2.addons.mega_text.ThemeConstants.Label.Font);
        int size = _host.GetThemeFontSize(MegaCrit.Sts2.addons.mega_text.ThemeConstants.Label.FontSize);
        float text = font.GetStringSize(_host.Text, HorizontalAlignment.Left, -1, size).X + 6;
        var fitted = new Vector2(Math.Max(24, Math.Min(text, RoomColumns.Host - RoomColumns.HostGap - others)), 0);
        if (_host.CustomMinimumSize != fitted) _host.CustomMinimumSize = fitted;
    }

    private static Label Cell(Font? font, int size, Color color, int minSize, bool center = false)
    {
        Label l = UiKit.Label("", font, size, color, minSize: minSize, outline: 6, outlineColor: new Color(0, 0, 0, 0.45f));
        l.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        l.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        if (center) l.HorizontalAlignment = HorizontalAlignment.Center;
        return l;
    }

    public void Update(RoomEntry entry)
    {
        Entry = entry;
        RoomInfo r = entry.Room;

        UiKit.SetText(_title, TitleText(r));
        string sub = Subtitle(r);
        _sub.Visible = sub.Length > 0;
        UiKit.SetText(_sub, sub);
        string? rule = RoomRuleText.Tag(entry.Check.Rule);
        _ruleTag.Visible = rule != null;
        UiKit.SetText(_ruleTag, rule ?? "");
        UiKit.SetText(_host, HostText(r));
        // A friend's room: the host's name in friend blue, after the game's player icon (text only if the icon is gone).
        // Someone this player ran with (#27), not a friend: lilac after the run timer's clock. A friend shows as a friend.
        (Color hostColor, Texture2D? hostIcon) = entry.HostIsFriend ? (UiKit.Friend, LoungeIcons.Friend)
            : entry.HostIsRecent ? (UiKit.Recent, LoungeIcons.Recent)
            : (UiKit.Cream, null);
        _host.AddThemeColorOverride("font_color", hostColor);
        _hostIcon.Texture = hostIcon;
        _hostIcon.SelfModulate = hostColor;
        _hostIcon.Visible = hostIcon != null;
        // "" / null for a host that published none (older Lounge, "don't show"): that part is hidden.
        _hostTag.Set(r.HostSteamId, null, MemberLanguages.Label(r.HostLanguage), r.HostCountry);
        FitHostName();
        UiKit.SetText(_mode, r.HasLoungeData ? ModeText(r) : NoValue);
        UiKit.SetText(_ascension, !r.HasLoungeData ? NoValue : r.NeedsNewerLounge ? "" : "A" + r.Ascension);
        UiKit.SetText(_players, RoomDisplay.Players(r.Members, r.MaxMembers));

        (string status, Color color) = Status(entry.Check);
        UiKit.SetText(_status, status);
        _status.AddThemeColorOverride("font_color", color);
        Texture2D? icon = IconTexture(StatusBadges.IconOf(StatusBadges.Of(entry.Check.Verdict)));
        _statusIcon.Texture = icon;
        _statusIcon.Visible = icon != null;
        _statusIcon.SelfModulate = color;

        (string ping, Color pingColor) = Ping(entry);
        UiKit.SetText(_ping, ping);
        _ping.AddThemeColorOverride("font_color", pingColor);
    }

    private void Light(bool on)
    {
        if (_lit == on) return;
        _lit = on;
        if (!GodotObject.IsInstanceValid(_bg)) return;
        _tween?.Kill();
        _tween = Button.CreateTween();
        _tween.TweenProperty(_bg, "self_modulate", on ? UiKit.RowHoverTint : UiKit.RowTint, on ? 0.08 : 0.3)
            .SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Cubic);
    }

    /// <summary>
    /// The room's title for this player: what the host wrote, or "&lt;host&gt;'s room" in this player's language when
    /// the host left the default (#16, <see cref="RoomTitle"/>). Also for the room detail and the code chooser.
    /// </summary>
    public static string TitleText(RoomInfo r)
    {
        string host = HostName(r);
        string title = RoomTitle.Display(r.Title, host, LoungeText.Get("HOST.defaultTitle"));
        return title.Length > 0 ? title : host;
    }

    /// <summary>A cell the room can't fill: a friend's room without Lounge data (#24).</summary>
    private const string NoValue = "—";

    /// <summary>The host's name; for a friend's room without Lounge data, the friend standing in for the host (#24).</summary>
    internal static string HostName(RoomInfo r) => // #107: the search looks in what the row shows
        r.HostName.Length > 0 || r.HasLoungeData ? r.HostName : SpireLounge.Steam.LoungeDirectory.PlayerName(r.HostSteamId);

    /// <summary>
    /// The host cell: the host's name, or for a friend's room without Lounge data the friends in it ("Quillby +1"),
    /// since Steam doesn't say who owns a lobby one isn't in (#24).
    /// </summary>
    public static string HostText(RoomInfo r)
    {
        if (r.HasLoungeData || r.FriendsInRoom.Count <= 1) return HostName(r);
        IEnumerable<string> others = r.FriendsInRoom.Where(id => id != r.HostSteamId).Select(SpireLounge.Steam.LoungeDirectory.PlayerName);
        return RoomDisplay.NameWithOthers(new[] { HostName(r) }.Concat(others));
    }

    private static string Subtitle(RoomInfo r)
    {
        if (!r.HasLoungeData) return LoungeText.Get("LIST.noInfo");
        if (r.Stage != RoomStage.Lobby || r.NeedsNewerLounge) return "";
        if (r.Characters.Count == 0) return LoungeText.Get("LIST.noCharacters");
        IEnumerable<string> names = RoomDisplay.ShownCharacters(r.Characters, r.Members).Select(CharacterText); // #102
        return string.Join(", ", names);
    }

    /// <summary>"IRONCLAD" → "Ironclad", for characters this game doesn't know (e.g. from a mod).</summary>
    public static string CharacterText(string id) => LobbyScreens.CharacterName(id) ?? Pretty(id);

    private static string Pretty(string id) =>
        id.Length == 0 ? id : char.ToUpperInvariant(id[0]) + id.Substring(1).ToLowerInvariant().Replace('_', ' ');

    public static string ModeText(RoomInfo r)
    {
        string mode = ModeName(r.Mode);
        // #124: a custom Blitz / Dread run says both ("Custom · Blitz").
        if (r.Mode == RoomGameMode.Custom && r.CustomMode is { } own) mode += " · " + ModeName(own);
        return r.Stage == RoomStage.Loaded ? LoungeText.Format("MODE.loaded", ("mode", mode)) : mode;
    }

    /// <summary>A game mode's name: the Lounge's words, Blitz and Dread in the game's own when it has them (#124).</summary>
    /// <summary>
    /// "{mode} locked", and what opens it for this player (#182): "Dread locked · Solo Ascension 10 win · all characters
    /// 2/6", "… · Reveal in the Timeline". The room detail and the Quick Join conditions say it; the list's status cell
    /// keeps the short "Mode locked" (one word in a narrow column, like every other status).
    /// </summary>
    public static string ModeLockedText(RoomGameMode mode)
    {
        string locked = LoungeText.Format("DETAIL.modeLocked", ("mode", ModeName(mode)));
        return GameCompat.MyModeLock(mode) is { } l ? locked + " · " + LockText(l) : locked;
    }

    /// <summary>What is left before <paramref name="l"/>'s mode opens (#182).</summary>
    public static string LockText(ModeLock l) => LoungeText.Format(ModeUnlocks.Key(l), ("done", l.Done), ("total", l.Total));

    public static string ModeName(RoomGameMode m) => m switch
    {
        RoomGameMode.Standard => LoungeText.Get("MODE.standard"),
        RoomGameMode.Daily => LoungeText.Get("MODE.daily"),
        RoomGameMode.Custom => LoungeText.Get("MODE.custom"),
        RoomGameMode.Blitz => GameModeName("BLITZ") ?? LoungeText.Get("MODE.blitz"),
        RoomGameMode.Dread => GameModeName("DREAD") ?? LoungeText.Get("MODE.dread"),
        _ => LoungeText.Get("MODE.unknown"),
    };

    /// <summary>The game's title of its multiplayer menu button for a mode (<c>main_menu_ui</c> "BLITZ_MP.title" …), if it has one.</summary>
    private static string? GameModeName(string key)
    {
        try
        {
            LocString? s = LocString.GetIfExists("main_menu_ui", key + "_MP.title") ?? LocString.GetIfExists("main_menu_ui", key + ".title");
            string? text = s?.GetFormattedText();
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// ✔ / ⟳N / ✖ of design doc §3.2, drawn with the game's own icons instead of glyphs (the game's fonts may lack
    /// ✔⟳✖): the confirm-button tick for ✔, the lock for ✖, and gold text "Mods: N" for ⟳N. Tinted with the text color
    /// (a tint only darkens the green tick, so a full room gets no icon at all — <see cref="StatusBadges.IconOf"/>, #112).
    /// </summary>
    private static Texture2D? IconTexture(StatusIcon icon) => icon switch
    {
        StatusIcon.Tick => LoungeIcons.Tick,
        StatusIcon.Lock => LoungeIcons.Lock,
        _ => null,
    };

    public static (string, Color) Status(JoinCheck check) => check.Verdict switch
    {
        JoinVerdict.Joinable => (LoungeText.Get("STATUS.join"), UiKit.Good),
        JoinVerdict.Full => (LoungeText.Get("STATUS.full"), UiKit.Dim),
        JoinVerdict.NeedsModSync => (LoungeText.Format("STATUS.sync", ("count", check.ChangeCount)), UiKit.Warn),
        JoinVerdict.ModsIncompatible => (LoungeText.Get("STATUS.mods"), UiKit.Bad),
        JoinVerdict.ContentDiffers => (LoungeText.Get("STATUS.content"), UiKit.Bad),
        JoinVerdict.GameVersionDiffers => (LoungeText.Get("STATUS.version"), UiKit.Bad),
        JoinVerdict.NeedsNewerLounge => (LoungeText.Get("STATUS.protocol"), UiKit.Bad),
        JoinVerdict.Mine => (LoungeText.Get("STATUS.mine"), UiKit.Gold),
        JoinVerdict.NoLoungeInfo => (LoungeText.Get("STATUS.noInfo"), UiKit.Muted),
        JoinVerdict.CharacterLocked => (LoungeText.Get("STATUS.locked"), UiKit.Bad),
        JoinVerdict.AscensionLocked => (LoungeText.Get("STATUS.ascension"), UiKit.Bad),
        JoinVerdict.ModeLocked => (LoungeText.Get("STATUS.modeLocked"), UiKit.Bad), // #124
        JoinVerdict.Kicked => (LoungeText.Get("STATUS.kicked"), UiKit.Bad),
        _ => ("", UiKit.Dim),
    };

    internal static (string, Color) Ping(RoomEntry e)
    {
        PingTier tier = e.Check.Verdict == JoinVerdict.Mine ? PingTier.Unknown : RoomDisplay.Ping(e.PingMs);
        return tier switch
        {
            PingTier.Good => ($"{e.PingMs} ms", UiKit.Good),
            PingTier.Fair => ($"{e.PingMs} ms", UiKit.Warn),
            PingTier.Poor => ($"{e.PingMs} ms", UiKit.Bad),
            _ => ("—", UiKit.Dim),
        };
    }
}
