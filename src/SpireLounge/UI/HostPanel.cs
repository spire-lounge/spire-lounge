using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using SpireLounge.Core;
using SpireLounge.Host;
using SpireLounge.Localization;

namespace SpireLounge.UI;

/// <summary>
/// The Lounge's bar on a lobby screen this player hosts over Steam (design doc §3.4, issue #15): a [Hosting Settings]
/// button that opens <see cref="HostSettingsWindow"/>, and next to it the room's state in a few words
/// ("Lounge · K7Q2MX"), so the host knows who can join without opening the window.
///
/// Until 0.2.x this was a small panel with the "List in the Lounge" tickbox and the title edit; those moved into
/// the window, which has room for the third visibility, the code and the mod list.
///
/// It sits at the top centre of the screen (1080p x 600-1320, y 8-84; #189: to x 1480 at most when its words need it,
/// <see cref="HostBarLayout"/>), which is free on all six lobby screens (character select, daily, custom and their
/// "continue" variants). The nearest game UI
/// below it is the custom run's modifier header with its "Randomize" button (y 113 and down, x 984 and right), the
/// custom-run title (y 125 and down, left half) and the daily titles (y 125 and down). The top-right corner is not
/// free: the act dropdown, the daily leaderboard title and the custom-run modifier header live there.
/// The beta's Blitz screen has its title across this spot, drawn over the bar: its letters touch only the bar's lower
/// edge, and <see cref="Game.BlitzTitle"/> lets the mouse through it (#169).
///
/// While the bar is visible it keeps the lobby data current once a second (only changed keys are written).
/// </summary>
internal sealed class HostPanel
{
    private const string NodeName = "SpireLoungeHostPanel";

    private static readonly ConditionalWeakTable<NSubmenu, HostPanel> ByScreen = new();

    private readonly NSubmenu _screen;
    private readonly Control _root;
    private readonly NButton _button;
    private readonly Label _state;
    private int _fontSize;
    private float _width;
    private readonly CopyButton _codeCopy;
    private readonly CopyButton _linkCopy;
    private readonly Timer _timer;
    private HostSession? _session;
    private HostSettingsWindow? _window;

    // #122: a swap a player asked of the host (answered on the seat bar under this one; this bar lights up once).
    private readonly NinePatchRect _bg;
    private SeatOffer? _offer;
    private HostSession? _seatsFrom;

    public static HostPanel? Find(NSubmenu screen) => ByScreen.TryGetValue(screen, out HostPanel? p) ? p : null;

    public static HostPanel For(NSubmenu screen)
    {
        if (ByScreen.TryGetValue(screen, out HostPanel? panel) && GodotObject.IsInstanceValid(panel._root)) return panel;
        if (panel != null) ByScreen.Remove(screen);
        panel = new HostPanel(screen);
        ByScreen.Add(screen, panel);
        return panel;
    }

    private HostPanel(NSubmenu screen)
    {
        _screen = screen;
        _root = new Control { Name = NodeName, MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        PlaceRoot(HostBarLayout.MinWidth);

        NinePatchRect bg = _bg = UiKit.Panel(UiKit.PanelTint);
        bg.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        bg.MouseFilter = Control.MouseFilterEnum.Stop; // clicks on the bar don't fall through to the screen
        _root.AddChild(bg);

        var margin = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", (int)HostBarLayout.MarginLeft);
        margin.AddThemeConstantOverride("margin_right", (int)HostBarLayout.MarginRight);
        margin.AddThemeConstantOverride("margin_top", (int)HostBarLayout.MarginY); // the buttons are centred: this is the words' room
        margin.AddThemeConstantOverride("margin_bottom", (int)HostBarLayout.MarginY);
        _root.AddChild(margin);

        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", (int)HostBarLayout.Gap);
        margin.AddChild(row);

        // #132: as wide as its words (was 300), so the state and [Copy] fit beside it.
        _button = UiKit.HugButton(LoungeText.Get("HOST.button"), 64, 220, 300, primary: true,
            () => Callable.From(OpenWindow).CallDeferred(), out _, fontSize: 26);
        _button.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        row.AddChild(_button);

        // A dark outline so it reads on the translucent bar.
        _state = UiKit.Label("", UiKit.RegularFont, HostBarLayout.FontSize, UiKit.Cream, outline: 8, outlineColor: new Color(0, 0, 0, 0.7f));
        _state.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        // The full bar height, not ShrinkCenter (#42): Godot draws only the lines whose shaped height fits the rect. A
        // line shaped with a taller fallback glyph ("·", Korean) is taller than a font line, so a shrunk label drew
        // nothing at all: the bar looked empty whenever it had more than "Friends only" (0.9.0–0.13.0). The text is
        // centred inside the full height instead, at a size whose shaped lines fit it (HostBarLayout.Arrange).
        _state.SizeFlagsVertical = Control.SizeFlags.Fill;
        _state.VerticalAlignment = VerticalAlignment.Center;
        _state.HorizontalAlignment = HorizontalAlignment.Center;
        // #30, #189: one line or two ("Lounge · K7Q2MX" / "Ironclad only"), broken by HostBarLayout and never wrapped here;
        // the "…" is only for words too long for the widest bar (a mod's character).
        _state.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        row.AddChild(_state);

        // #132: the room code, on the bar too (in streamer mode the bar shows ●●●●●● and this is the way to the code), and
        // #163: the Steam link, for a post on a board. Neither is ever drawn here.
        _codeCopy = new CopyButton("BarCodeCopy", LoungeText.Get("HOST.word.code"), CopyCode);
        _codeCopy.Root.Visible = false;
        row.AddChild(_codeCopy.Root);
        _linkCopy = new CopyButton("BarLinkCopy", LoungeText.Get("HOST.word.link"), () => _session is { } s && StreamerMode.CopyLink(s, "lobby bar"));
        row.AddChild(_linkCopy.Root);

        _timer = new Timer { WaitTime = 1.0, OneShot = false, Autostart = false };
        _timer.Connect(Timer.SignalName.Timeout, Callable.From(Tick));
        _root.AddChild(_timer);
        _root.Connect(Node.SignalName.Ready, Callable.From(Refresh)); // the words and buttons have the language's font from now on

        // Draw under the act dropdown and the character-unlock backstop, above the screen's own content.
        int index = _screen.GetChildCount();
        foreach (string sibling in new[] { "ActDropdown", "CharacterUnlockAnimationBackstop", "BackButton" })
        {
            if (_screen.GetNodeOrNull(sibling) is { } n) index = Math.Min(index, n.GetIndex());
        }
        _screen.AddChild(_root);
        _screen.MoveChild(_root, index);

        _screen.Connect(CanvasItem.SignalName.VisibilityChanged, Callable.From(OnScreenVisibilityChanged));
    }

    /// <summary>Shows the bar for <paramref name="session"/> (the lobby the screen hosts right now).</summary>
    public void Show(HostSession session)
    {
        // A new lobby already started with its room setup, if it had one (HostSession.Bind: #36, and #15's reopen).
        if (!ReferenceEquals(_session, session)) CloseWindow();
        _session = session;
        FollowSeats(session);
        _root.Visible = true;
        Refresh();
        if (_screen.IsVisibleInTree()) _timer.Start();
    }

    public void Hide()
    {
        CloseWindow();
        _session = null;
        FollowSeats(null);
        _root.Visible = false;
        _timer.Stop();
    }

    private void OnScreenVisibilityChanged()
    {
        if (!GodotObject.IsInstanceValid(_timer)) return;
        if (_screen.IsVisibleInTree() && _session != null && _root.Visible)
        {
            _timer.Start();
        }
        else
        {
            _timer.Stop();
            CloseWindow();
        }
    }

    private void Tick()
    {
        try
        {
            if (_session == null || !_session.Lobby.IsAlive)
            {
                Hide();
                return;
            }
            _session.Sync();
            Refresh();
        }
        catch (Exception e)
        {
            LoungeLog.Error("host panel update failed: " + e);
        }
    }

    private void Refresh()
    {
        if (_session == null) return;
        (IReadOnlyList<IReadOnlyList<string>> status, Color color) = HostSettingsWindow.Status(_session);
        // #122: a swap asked of the host is answered on the seat bar under this bar (SeatBar); this bar lights up once.
        ulong me = Steamworks.SteamUser.GetSteamID().m_SteamID;
        SeatOffer? offer = _session.Seats.Offers.FirstOrDefault(o => o.To == me);
        if (offer != _offer)
        {
            _offer = offer;
            if (offer != null) Flash();
        }
        _state.AddThemeColorOverride("font_color", color);
        // #132: only a public room has a code to give; none while a new one is being checked.
        // The Steam link (#163) is there for every room.
        _codeCopy.Root.Visible = _session.Published;
        _codeCopy.Root.Modulate = _session.RenewingCode ? new Color(1, 1, 1, 0.45f) : Colors.White;
        ShowStatus(status);
        if (_window is { IsOpen: true }) _window.Refresh();
    }

    /// <summary>#189: the state in words, all of it readable: the bar as wide as they need beside the buttons shown now.</summary>
    private void ShowStatus(IReadOnlyList<IReadOnlyList<string>> choices)
    {
        float taken = HostBarLayout.Taken(new[] { _button, _codeCopy.Root, _linkCopy.Root }.Where(b => b.Visible).Select(b => b.CustomMinimumSize.X).ToArray());
        HostBarText fitted = HostBarLayout.Arrange(choices, Measure, taken);
        if (_state.Text == fitted.Text && _fontSize == fitted.FontSize && _width == fitted.Width) return;
        _fontSize = fitted.FontSize;
        _width = fitted.Width;
        if (_state is MegaLabel mega) mega.MinFontSize = mega.MaxFontSize = fitted.FontSize; // UiKit.FitText keeps to it
        _state.AddThemeFontSizeOverride("font_size", fitted.FontSize);
        _state.Text = fitted.Text;
        PlaceRoot(fitted.Width);
    }

    private (float Width, float Height) Measure(string text, int size)
    {
        int lines = text.Count(c => c == '\n') + 1;
        float outline = _state.GetThemeConstant("outline_size"), gaps = (lines - 1) * _state.GetThemeConstant("line_spacing");
        if (_state.GetThemeFont("font") is not { } font) return (text.Split('\n').Max(l => HintFit.Width(l, size)) + outline, lines * size * 1.3f + gaps);
        Vector2 box = font.GetMultilineStringSize(text, HorizontalAlignment.Left, -1, size);
        return (box.X + outline, box.Y + gaps);
    }

    /// <summary>Ties the bar to the top centre, at its place on a 1920-wide screen (<see cref="HostBarLayout"/>).</summary>
    private void PlaceRoot(float width)
    {
        SpireLounge.Core.Chat.ScreenBox box = HostBarLayout.Place(width);
        float centre = SpireLounge.Core.Chat.ChatLayout.ScreenWidth / 2;
        UiKit.Place(_root, 0.5f, 0, 0.5f, 0, box.X1 - centre, box.Y1, box.X2 - centre, box.Y2);
    }

    /// <summary>#132: the room code to the clipboard; not while a new one is being checked.</summary>
    private bool CopyCode()
    {
        if (_session is not { Published: true, RenewingCode: false } s || !s.Lobby.IsAlive) return false;
        StreamerMode.Copy(s.Code, "lobby bar");
        return true;
    }

    /// <summary>The bar lights up once when a swap is asked of the host (the text alone is easy to miss).</summary>
    private void Flash()
    {
        if (!GodotObject.IsInstanceValid(_bg)) return;
        Tween tween = _bg.CreateTween();
        tween.TweenProperty(_bg, "self_modulate", UiKit.PrimaryButtonHoverTint, 0.2);
        tween.TweenProperty(_bg, "self_modulate", UiKit.PanelTint, 0.5);
    }

    /// <summary>Redraws when the session's seats change (a swap asked, answered, or a move), not only every second.</summary>
    private void FollowSeats(HostSession? session)
    {
        if (ReferenceEquals(_seatsFrom, session)) return;
        if (_seatsFrom != null) _seatsFrom.Seats.Changed -= OnSeatsChanged;
        _seatsFrom = session;
        if (session != null) session.Seats.Changed += OnSeatsChanged;
    }

    private void OnSeatsChanged() => Callable.From(() =>
    {
        try
        {
            if (GodotObject.IsInstanceValid(_root) && _root.Visible) Refresh();
        }
        catch (Exception e)
        {
            LoungeLog.Error("host panel seat refresh failed: " + e);
        }
    }).CallDeferred();

    // ───────────────────────────── the window ─────────────────────────────

    private void OpenWindow()
    {
        try
        {
            if (_session == null || !_session.Lobby.IsAlive || _window is { IsOpen: true }) return;
            _window = HostSettingsWindow.Open(_screen, _session, OnWindowClosed);
        }
        catch (Exception e)
        {
            LoungeLog.Error("could not open the hosting settings: " + e);
        }
    }

    private void OnWindowClosed()
    {
        _window = null;
        Refresh();
        // A controller lands back on the button; a mouse user would only see it stuck in its hover look.
        bool controller = MegaCrit.Sts2.Core.Nodes.CommonUi.NControllerManager.Instance?.IsUsingDirectionalNavigation == true;
        if (controller && GodotObject.IsInstanceValid(_button) && _button.IsVisibleInTree()) _button.GrabFocus();
    }

    private void CloseWindow()
    {
        HostSettingsWindow? window = _window;
        _window = null;
        if (window is { IsOpen: true })
        {
            try
            {
                window.Close();
            }
            catch (Exception e)
            {
                LoungeLog.Error("could not close the hosting settings: " + e);
            }
        }
    }
}
