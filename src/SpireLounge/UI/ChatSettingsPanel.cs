using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using SpireLounge.Chat;
using SpireLounge.Core;
using SpireLounge.Core.Chat;
using SpireLounge.Host;
using SpireLounge.Localization;

namespace SpireLounge.UI;

/// <summary>
/// Chat Settings (#64): how see-through the window is, font, font size and every other chat option. The Lounge has no
/// settings screen, so the chat window's [Settings] opens this panel in the middle of the screen. Every change is saved and shows on the chat window at once (it stays visible in its corner), so the panel
/// is its own preview. Rows use the game's ◀ value ▶ paginator and tickbox, named "ChatSet…" for the autotest kit; the long
/// lists (languages, countries) are a [value ▾] that opens a list window (#125, <see cref="ListPickButton"/>).
/// </summary>
internal sealed class ChatSettingsPanel
{
    public const string PanelName = "SpireLoungeChatSettings";

    public Control Root { get; }

    private readonly Action _onClose;
    private readonly VBoxContainer _rows;

    /// <summary>The [Position] row: "Custom" while the window is where the player dragged it (#214).</summary>
    private HostSettingsPaginator? _corner;

    /// <summary>The hint under it: which screens the listed places are for. Blank meanwhile: a dragged place can be on any.</summary>
    private Hint? _cornerHint;

    public ChatSettingsPanel(Action onClose)
    {
        _onClose = onClose;
        Root = new Control { Name = PanelName, MouseFilter = Control.MouseFilterEnum.Stop };
        UiKit.Place(Root, 0.5f, 0.5f, 0.5f, 0.5f, -500, -440, 500, 440);

        NinePatchRect bg = UiKit.Panel(new Color(0.07f, 0.16f, 0.19f, 0.97f));
        bg.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        Root.AddChild(bg);

        var margin = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 32);
        margin.AddThemeConstantOverride("margin_right", 32);
        margin.AddThemeConstantOverride("margin_top", 20);
        margin.AddThemeConstantOverride("margin_bottom", 20);
        Root.AddChild(margin);

        var column = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 8);
        margin.AddChild(column);

        // #77: the panel also holds "About Me" (language, country), so it is the Lounge's settings, opened from the
        // chat's [Settings] and from the Lounge screen's [Settings].
        Label title = UiKit.Label(LoungeText.Get("PROFILE.settingsTitle"), UiKit.BoldFont, 32, UiKit.Gold, minSize: 18, outline: 8, outlineColor: UiKit.GoldOutline);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(title);
        // #90: no subtitle ("changes take effect at once"): a changed control shows its new value at once.

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            MouseFilter = Control.MouseFilterEnum.Pass,
            FollowFocus = true, // #96: the pad's focus stays in view
        };
        column.AddChild(scroll);
        _rows = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        _rows.AddThemeConstantOverride("separation", 4);
        scroll.AddChild(_rows);

        var buttons = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
        buttons.AddThemeConstantOverride("separation", 24);
        column.AddChild(buttons);
        NButton reset = UiKit.TextButton(LoungeText.Get("CHATSET.reset"), new Vector2(260, 64), primary: false, () => Later(Reset), out _, fontSize: 26);
        reset.Name = "ChatSetReset";
        reset.FocusMode = Control.FocusModeEnum.All; // #96: on the pad's path
        buttons.AddChild(reset);
        NButton close = UiKit.TextButton(LoungeText.Get("CHATSET.close"), new Vector2(260, 64), primary: true, () => Later(_onClose), out _, fontSize: 26);
        close.Name = "ChatSetClose";
        close.FocusMode = Control.FocusModeEnum.All; // #96: on the pad's path
        buttons.AddChild(close);
        // #96 (test-043 run 3 D7: [Close] was out of the pad's reach — right from [Defaults] found nothing): the two are linked.
        reset.FocusNeighborRight = new NodePath("../ChatSetClose");
        close.FocusNeighborLeft = new NodePath("../ChatSetReset");

        Fill();

        // #96: a pad reaches the panel: the focus moves in when it opens (it stayed on the list behind the shade), and
        // B closes the panel only (TakeInput — it left the whole Lounge, test-043 D7).
        _current = this;
        ChatSession.SettingsChanged += ShowMoved; // #214: the window can be dragged beside the open panel
        Root.Connect(Node.SignalName.TreeExiting, Callable.From(() =>
        {
            if (_current == this) _current = null;
            ChatSession.SettingsChanged -= ShowMoved;
        }));
        Root.Connect(Node.SignalName.Ready, Callable.From(() => Callable.From(FocusFirst).CallDeferred()));
    }

    private static ChatSettingsPanel? _current;

    /// <summary>#96: a settings panel is open (the Lounge's or the chat's).</summary>
    public static bool IsOpen => _current != null && GodotObject.IsInstanceValid(_current.Root) && _current.Root.IsVisibleInTree();
    private static long _swallowBackUntil;
    private const long SwallowBackMs = 250;

    private static long NowMs => (long)Time.GetTicksMsec();

    private static bool PadMode => NControllerManager.Instance?.IsUsingDirectionalNavigation == true;

    /// <summary>With a pad, the first option takes the focus.</summary>
    private void FocusFirst()
    {
        if (!PadMode || !GodotObject.IsInstanceValid(_rows) || !_rows.IsVisibleInTree()) return;
        foreach (Node n in _rows.FindChildren("*", "Control", true, false))
        {
            if (n is Control { FocusMode: Control.FocusModeEnum.All } c && c.IsVisibleInTree())
            {
                c.GrabFocus();
                return;
            }
        }
    }

    /// <summary>
    /// #96: Esc / B while the panel is open closes it, and only it (patch #11 asks first). True = taken. A press reaches
    /// the game twice (the key or button, then the game's back action): the second one is swallowed too.
    /// </summary>
    public static bool TakeInput(InputEvent e)
    {
        bool back = e.IsActionPressed(MegaInput.cancel) || e.IsActionPressed(MegaInput.pauseAndBack);
        if (!back) return false;
        if (NowMs < _swallowBackUntil) return true;
        if (_current is not { } panel || !GodotObject.IsInstanceValid(panel.Root) || !panel.Root.IsVisibleInTree()) return false;
        if (panel.Root.GetViewport()?.GuiGetFocusOwner() is LineEdit { } edit && edit.IsEditing()) return false; // the field stops editing first
        _swallowBackUntil = NowMs + SwallowBackMs;
        Later(panel._onClose);
        return true;
    }

    private static void Later(Action action) => Callable.From(() =>
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            LoungeLog.Error("chat settings: " + e);
        }
    }).CallDeferred();

    private static void Change(Action<ChatSettings> set)
    {
        ChatSettings s = ChatSession.Settings.Copy();
        set(s);
        ChatSession.SaveSettings(s);
    }

    private void ShowMoved()
    {
        if (_corner == null || !GodotObject.IsInstanceValid(_corner)) return;
        bool moved = ChatSession.Settings.Moved;
        _corner.ShowInstead(moved ? LoungeText.Get("CHATSET.corner.custom") : null);
        if (_cornerHint != null && GodotObject.IsInstanceValid(_cornerHint.Root)) _cornerHint.Blank = moved;
    }

    private void Reset()
    {
        ChatSession.SaveSettings(new ChatSettings());
        Fill();
    }

    private void Fill()
    {
        // #96: Fill builds the rows again (a typed country code, [Defaults]); a pad's focus goes to the new row of the same name.
        string? focused = _rows.IsInsideTree() && _rows.GetViewport()?.GuiGetFocusOwner() is { } f && _rows.IsAncestorOf(f) ? f.Name.ToString() : null;
        foreach (Node child in _rows.GetChildren())
        {
            _rows.RemoveChild(child);
            child.QueueFree();
        }
        ChatSettings s = ChatSession.Settings;

        FillProfile();

        // #132: streamer mode — room codes ●●●●●●, [Copy] only. Not a chat option: "Defaults" leaves it alone.
        Section("STREAM.section");
        TickBox("LoungeStreamerMode", "STREAM.mode", StreamerMode.On, StreamerMode.Set);
        Note("STREAM.modeHint");

        // #199: waiting for a room. Not a chat option either.
        Section("WAIT.section");
        TickBox("LoungeWaitSound", "WAIT.sound", LoungeSettings.Current.WaitSound, on =>
        {
            LoungeSettings.Current.WaitSound = on;
            LoungeSettings.Current.Save();
        });

        Section("CHATSET.section.general");
        Tick("ChatSetEnabled", "CHATSET.enabled", s.Enabled, (c, v) => c.Enabled = v);
        Note("CHATSET.enabledHint");
        Tick("ChatSetInRun", "CHATSET.inRun", s.InRun, (c, v) => c.InRun = v);
        Choice("ChatSetKey", "CHATSET.key", Enum.GetValues<ChatKey>(), s.OpenKey,
            k => k == ChatKey.None ? LoungeText.Get("CHATSET.key.none") : ChatWindow.KeyText(k), (c, v) => c.OpenKey = v);

        // #66: the Lounge chat room (C).
        Section("CHATSET.section.rooms");
        Tick("ChatSetLoungeRoom", "CHATSET.loungeRoom", s.LoungeRoom, (c, v) => c.LoungeRoom = v);
        Note("CHATSET.loungeRoomHint");
        // #125: a list window (17 languages); one pick moves the room at once (#121).
        var roomLanguages = new List<PickItem>
        {
            new(MainLanguageKey, LoungeText.Format("CHATSET.roomLanguage.main", ("lang", MemberLanguages.Label(ProfileStore.MyLanguage))), Special: true),
        };
        roomLanguages.AddRange(MemberLanguages.Known.Select(Names.LanguageItem));
        PickRow("ChatSetRoomLanguage", "CHATSET.roomLanguage", PickList.Order(roomLanguages, Names.Compare()), s.RoomLanguage ?? MainLanguageKey, item =>
        {
            Change(c => c.RoomLanguage = item.Key == MainLanguageKey ? null : item.Key);
            LoungeChatSession.SettleNow();
        }, flag: null);
        // #151: "take questions" was here; the room's own chat switch (room setup, hosting settings) decides now.

        Section("CHATSET.section.look");
        Choice("ChatSetOpacity", "CHATSET.opacity", ChatSettings.OpacityChoices, s.Opacity, OpacityText, (c, v) => c.Opacity = v);
        Choice("ChatSetFontSize", "CHATSET.fontSize", ChatSettings.FontSizeChoices, s.FontSize, n => n.ToString(System.Globalization.CultureInfo.InvariantCulture), (c, v) => c.FontSize = v);
        Choice("ChatSetFont", "CHATSET.font", Enum.GetValues<ChatFont>(), s.Font, f => LoungeText.Get("CHATSET.font." + f.ToString().ToLowerInvariant()), (c, v) => c.Font = v);
        Note("CHATSET.fontHint");
        Tick("ChatSetOutline", "CHATSET.outline", s.Outline, (c, v) => c.Outline = v);
        Choice("ChatSetMyColor", "CHATSET.myColor", Enum.GetValues<ChatColor>(), s.MyColor, k => LoungeText.Get("CHATSET.color." + k.ToString().ToLowerInvariant()), (c, v) => c.MyColor = v);
        Tick("ChatSetTimestamps", "CHATSET.timestamps", s.Timestamps, (c, v) => c.Timestamps = v);
        Tick("ChatSetMarkFriends", "CHATSET.markFriends", s.MarkFriends, (c, v) => c.MarkFriends = v);
        Tick("ChatSetMarkHost", "CHATSET.markHost", s.MarkHost, (c, v) => c.MarkHost = v);
        Tick("ChatSetNameTags", "CHATSET.nameTags", s.NameTags, (c, v) => c.NameTags = v); // #77
        Choice("ChatSetEmoji", "CHATSET.emoji", Enum.GetValues<ChatEmoji>(), s.Emoji, e => LoungeText.Get("CHATSET.emoji." + e.ToString().ToLowerInvariant()), (c, v) => c.Emoji = v);

        Section("CHATSET.section.place");
        _corner = Choice("ChatSetCorner", "CHATSET.corner", Enum.GetValues<ChatCorner>(), s.Corner, k => LoungeText.Get("CHATSET.corner." + char.ToLowerInvariant(k.ToString()[0]) + k.ToString().Substring(1)), (c, v) =>
        {
            c.Corner = v;
            c.ClearSpots(); // #214: every screen's window back in its place
        });
        _cornerHint = Note("CHATSET.cornerHint"); // #72: in the waiting room the chat has its own place
        ShowMoved();
        Choice("ChatSetWidth", "CHATSET.width", Enum.GetValues<ChatWidth>(), s.Width, w => LoungeText.Get("CHATSET.width." + w.ToString().ToLowerInvariant()), (c, v) => c.Width = v);
        Choice("ChatSetLines", "CHATSET.lines", ChatSettings.LineChoices, s.Lines, n => LoungeText.Format("CHATSET.linesValue", ("n", n)), (c, v) => c.Lines = v);

        Section("CHATSET.section.alerts");
        Choice("ChatSetPreview", "CHATSET.preview", ChatSettings.PreviewChoices, s.PreviewLines,
            n => n == 0 ? LoungeText.Get("CHATSET.preview.none") : LoungeText.Format("CHATSET.linesValue", ("n", n)), (c, v) => c.PreviewLines = v);
        Choice("ChatSetFade", "CHATSET.fade", ChatSettings.FadeChoices, s.FadeSeconds,
            n => n == 0 ? LoungeText.Get("CHATSET.fade.never") : LoungeText.Format("CHATSET.fadeValue", ("n", n)), (c, v) => c.FadeSeconds = v);
        Tick("ChatSetSound", "CHATSET.sound", s.Sound, (c, v) => c.Sound = v);
        Tick("ChatSetFlash", "CHATSET.flash", s.Flash, (c, v) => c.Flash = v);
        Tick("ChatSetMentions", "CHATSET.mentions", s.HighlightMentions, (c, v) => c.HighlightMentions = v);

        Section("CHATSET.section.safety");
        Tick("ChatSetFilter", "CHATSET.filter", s.Filter, (c, v) => c.Filter = v);
        Note(ChatSteam.FilterAvailable(LoungeText.Language) ? "CHATSET.filterHint" : "CHATSET.filterNone");
        if (focused != null) Callable.From(() => { if (_rows.FindChild(focused, true, false) is Control { } again && again.IsVisibleInTree()) again.GrabFocus(); }).CallDeferred();
    }

    // ───────────────────────────── about me (#77) ─────────────────────────────

    /// <summary>
    /// "About Me": the main language and the country shown next to this player's name to other Lounge players. Saved in
    /// the profile (not the chat options); "Defaults" leaves it alone. #125: both are list windows (17 languages,
    /// 250 countries — ◀ ▶ was too slow to find one in), so the country search replaced the "country code" field.
    /// </summary>
    private void FillProfile()
    {
        ProfileSettings p = ProfileStore.Current;
        Section("PROFILE.section");
        Note("PROFILE.hint");

        // Main language: the game's (default), or one of the game's languages.
        var languages = new List<PickItem>
        {
            new(GameLanguageKey, LoungeText.Format("PROFILE.language.game", ("lang", MemberLanguages.Label(LoungeText.Language))), Special: true),
        };
        languages.AddRange(MemberLanguages.Known.Select(Names.LanguageItem));
        PickRow("ProfileLanguage", "PROFILE.language", PickList.Order(languages, Names.Compare()), p.Language ?? GameLanguageKey, item =>
        {
            ChangeProfile(c => c.Language = item.Key == GameLanguageKey ? null : item.Key);
            LoungeChatSession.SettleNow(); // #121: one pick, the chat room moves at once
            Later(Fill); // the chat room language's "Main language (XX)" follows
        }, flag: null);

        // Country: auto (Steam's), don't show, or a country with a flag.
        string? steam = ProfileStore.SteamCountry();
        IReadOnlyList<string> codes = Names.Table.Countries.Count > 0 ? Names.Table.Countries
            : Flags.Index.Codes.Count > 0 ? Flags.Index.Codes : new[] { "KR", "US", "JP", "CN", "TW", "DE", "FR", "GB" };
        var countries = new List<PickItem>
        {
            new(AutoCountryKey, steam != null ? LoungeText.Format("PROFILE.country.auto", ("code", steam)) : LoungeText.Get("PROFILE.country.autoNone"),
                Special: true, Flag: steam),
            new(HiddenCountryKey, LoungeText.Get("PROFILE.country.hidden"), Special: true),
        };
        countries.AddRange(codes.Select(Names.CountryItem));
        string countryKey = p.CountryChoice switch
        {
            CountryChoice.Hidden => HiddenCountryKey,
            CountryChoice.Chosen when p.Country != null && codes.Contains(p.Country) => p.Country,
            _ => AutoCountryKey,
        };
        TextureRect? flag = Flags.Icon("KR", 30);
        PickRow("ProfileCountry", "PROFILE.country", PickList.Order(countries, Names.Compare()), countryKey, item =>
        {
            ChangeProfile(c =>
            {
                c.CountryChoice = item.Key switch
                {
                    AutoCountryKey => CountryChoice.Auto,
                    HiddenCountryKey => CountryChoice.Hidden,
                    _ => CountryChoice.Chosen,
                };
                if (c.CountryChoice == CountryChoice.Chosen) c.Country = item.Key;
            });
            if (flag != null && GodotObject.IsInstanceValid(flag)) Flags.Set(flag, ProfileStore.MyCountry, 30);
        }, flag);
        if (flag != null) Flags.Set(flag, ProfileStore.MyCountry, 30);
    }

    // #125: the special rows' keys (never a language — three lowercase letters — nor a country — two capitals).
    private const string GameLanguageKey = "game";
    private const string MainLanguageKey = "main";
    private const string AutoCountryKey = "auto";
    private const string HiddenCountryKey = "hidden";

    private static void ChangeProfile(Action<ProfileSettings> set)
    {
        ProfileSettings p = ProfileStore.Current.Copy();
        set(p);
        ProfileStore.Save(p);
    }

    /// <summary>
    /// #125: a [value ▾] row that opens the list window (<see cref="ListPickButton"/>); with <paramref name="flag"/> a flag
    /// after it that follows the choice (named "…Flag", as before).
    /// </summary>
    private void PickRow(string name, string key, IReadOnlyList<PickItem> items, string chosen, Action<PickItem> onPicked, TextureRect? flag)
    {
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(0, 64) };
        row.AddThemeConstantOverride("separation", 16);
        Label label = UiKit.Label(LoungeText.Get(key), UiKit.BoldFont, 22, UiKit.Cream, minSize: 14, outline: 6, outlineColor: new Color(0, 0, 0, 0.45f));
        label.CustomMinimumSize = new Vector2(420, 0);
        row.AddChild(label);
        var pick = new ListPickButton(name, LoungeText.Get(key), items, chosen, onPicked);
        pick.Button.FocusMode = Control.FocusModeEnum.All; // #96: on the pad's path
        row.AddChild(pick.Button);
        if (flag != null)
        {
            flag.Name = name + "Flag";
            row.AddChild(flag);
        }
        _rows.AddChild(row);
    }

    public static string OpacityText(int n) => n <= 0
        ? LoungeText.Get("CHATSET.opacity.transparent")
        : n >= 100 ? LoungeText.Get("CHATSET.opacity.opaque") : LoungeText.Format("CHATSET.opacity.translucent", ("n", n));

    private void Section(string key)
    {
        Label label = UiKit.Label(LoungeText.Get(key), UiKit.BoldFont, 24, UiKit.Gold, minSize: 14, outline: 8, outlineColor: UiKit.GoldOutline);
        label.CustomMinimumSize = new Vector2(0, 44);
        label.VerticalAlignment = VerticalAlignment.Bottom;
        _rows.AddChild(label);
    }

    /// <summary>
    /// A short muted tag under the control it belongs to (#90: a phrase, never a sentence), indented so it reads as part
    /// of that control rather than as a paragraph of its own.
    /// </summary>
    private Hint Note(string key)
    {
        var indent = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        indent.AddThemeConstantOverride("margin_left", NoteIndent);
        // #92: the hint part, one line (a "?" with a hover tip when the words don't fit), near the 22 px option text.
        var hint = new Hint("Hint_" + key.Replace('.', '_'), 860 - NoteIndent, fontSize: 22);
        hint.Show(LoungeText.Get(key));
        hint.Icon.FocusMode = Control.FocusModeEnum.All; // #96: the pad shows the tip too
        indent.AddChild(hint.Root);
        _rows.AddChild(indent);
        return hint;
    }

    private const int NoteIndent = 56;

    private void Tick(string name, string key, bool value, Action<ChatSettings, bool> set) =>
        TickBox(name, key, value, on => Change(c => set(c, on)));

    private void TickBox(string name, string key, bool value, Action<bool> set)
    {
        NTickbox box = UiKit.Tickbox(LoungeText.Get(key), new Vector2(880, 52), fontSize: 22);
        box.Name = name;
        box.FocusMode = Control.FocusModeEnum.All; // #96: on the pad's path
        // IsTicked draws the art only once the tickbox is ready; connect before it can become ready.
        box.Connect(Node.SignalName.Ready, Callable.From(() => box.IsTicked = value));
        _rows.AddChild(box);
        box.Connect(NTickbox.SignalName.Toggled, Callable.From<NTickbox>(t => set(t.IsTicked)));
    }

    private HostSettingsPaginator? Choice<T>(string name, string key, IReadOnlyList<T> values, T current, Func<T, string> text, Action<ChatSettings, T> set)
    {
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(0, 64) };
        row.AddThemeConstantOverride("separation", 16);
        Label label = UiKit.Label(LoungeText.Get(key), UiKit.BoldFont, 22, UiKit.Cream, minSize: 14, outline: 6, outlineColor: new Color(0, 0, 0, 0.45f));
        label.CustomMinimumSize = new Vector2(420, 0);
        row.AddChild(label);

        int index = Math.Max(0, values.ToList().IndexOf(current));
        var labels = values.Select(text).ToList();
        HostSettingsPaginator? paginator = HostSettingsPaginator.Create(labels, index, i => Change(c => set(c, values[i])), name);
        if (paginator != null)
        {
            paginator.FocusMode = Control.FocusModeEnum.All; // #96: on the pad's path
            row.AddChild(paginator);
        }
        _rows.AddChild(row);
        return paginator;
    }
}
