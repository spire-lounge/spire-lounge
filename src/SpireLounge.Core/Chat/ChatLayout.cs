using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core.Chat;

/// <summary>Where the chat is: the waiting room screens or a run. They keep different parts of the screen free.</summary>
public enum ChatContext
{
    Lobby,
    Run,

    /// <summary>The Lounge's room list (#66): the chat room and "ask the host" tabs.</summary>
    Lounge,
}

/// <summary>
/// Which waiting room the chat is on (#172): the beta's Dread room has the game's best-streak lines in the bottom-left
/// corner, where the folded [Chat] goes on every other one.
/// </summary>
public enum LobbyScreenKind
{
    Usual,

    /// <summary>The Dread waiting room: the folded button and the preview in the bottom-right corner instead.</summary>
    Dread,
}

/// <summary>Which of the Lounge's windows is on top (#85): each keeps different parts of the screen free.</summary>
public enum LoungeView
{
    List,
    Detail,
    Setup,
    QuickJoin,
    CodeEntry,
    BlockedPeople,
    RecentPlayers,

    /// <summary>The Lounge settings (about me, the chat options), over a shade.</summary>
    Settings,

    /// <summary>The list's [Filter] (#107): Quick Join's window, used for the list.</summary>
    Filter,
}

/// <summary>
/// A rectangle tied to a screen point: <see cref="AnchorX"/> / <see cref="AnchorY"/> are 0, 0.5 or 1 of the screen (any
/// share of it for a window the player dragged, <see cref="ChatSpot"/>), and <see cref="Left"/> / <see cref="Top"/> the offset from there (game units, 1920 × 1080). Ultra-wide screens keep the
/// chat in its corner.
/// </summary>
public readonly record struct ChatRect(float AnchorX, float AnchorY, float Left, float Top, float Width, float Height)
{
    public float Right => Left + Width;
    public float Bottom => Top + Height;

    /// <summary>Where it lands on a 1920 × 1080 screen.</summary>
    public ScreenBox OnScreen => On(ChatLayout.ScreenWidth, ChatLayout.ScreenHeight);

    /// <summary>Where it lands on a screen of this size (game units).</summary>
    public ScreenBox On(float width, float height) => new(
        AnchorX * width + Left, AnchorY * height + Top,
        AnchorX * width + Right, AnchorY * height + Bottom);
}

/// <summary>A box on the 1920 × 1080 screen (game units): left, top, right, bottom.</summary>
public readonly record struct ScreenBox(float X1, float Y1, float X2, float Y2)
{
    public bool Overlaps(ScreenBox o) => X1 < o.X2 && o.X1 < X2 && Y1 < o.Y2 && o.Y1 < Y2;

    public bool IsEmpty => X2 <= X1 || Y2 <= Y1;

    public override string ToString() => $"({X1:0},{Y1:0})–({X2:0},{Y2:0})";
}

/// <summary>The three parts of the chat on screen.</summary>
public readonly record struct ChatPlacement(ChatRect Button, ChatRect Window, ChatRect Preview, bool PreviewAbove);

/// <summary>
/// Sizes and places the chat (#64, #72) so it stays off the game's controls (<see cref="ChatScreens"/>, read from the
/// game's scenes):
/// <list type="bullet">
/// <item><b>Waiting room</b> (all six lobby screens, #72 after test-029): the screens differ, but each keeps its back
/// button (left) and Embark / Ready (right) at y 710–880, the players' list top left, character buttons and panels in
/// the middle and bottom. So the chat has one place there whatever the corner option says: the folded button and the
/// new-line preview below the back button (bottom left), and the open window at the right, between the top and Embark
/// (y 172–620). It covers the character art (standard), the right part of the modifier list (custom) or the
/// leaderboard (daily) — never a button — and its background is opaque enough that no text shows through.
/// <b>Dread</b> (#172): the game's best streak (<c>ScoreContainer</c>, x 48–334 · y 986–1040) is where the folded
/// button and the preview go, so there they take the bottom-right corner instead — free on that screen, right of the
/// character buttons and under Embark — like on the Lounge's room list. The open window stays at the right.</item>
/// <item><b>Run</b>: the corner option. The draw pile and energy (bottom left), the discard pile and End Turn (bottom
/// right) take the bottom <see cref="RunBottom"/>; the top bar takes the top <see cref="RunTop"/>. The folded button
/// sits in the chosen corner; the open window takes the button's place and grows away from the edge; the folded
/// preview lines stack on the side of the button away from the edge.</item>
/// </list>
/// A window the player dragged on that screen (#214) is where they put it, in the size it has in its usual place; the
/// folded button and the preview don't move with it.
/// </summary>
public static class ChatLayout
{
    public const float ScreenWidth = 1920;
    public const float ScreenHeight = 1080;
    public const float Side = 24;
    public const float RunBottom = 340;
    public const float RunTop = 110;
    public const float ButtonWidth = 170;
    public const float ButtonHeight = 52;
    public const float HeaderHeight = 52;
    public const float InputHeight = 58;
    public const float Padding = 14;
    public const float Gap = 8;

    // ── the waiting room (#72) ──

    /// <summary>The open window's band at the right: below the act choice and the custom run's [Randomize] (y 164), above the daily score warning (y 632) and Embark / Ready (y 710).</summary>
    public const float LobbyWindowTop = 172;

    public const float LobbyWindowBottom = 620;

    /// <summary>The folded button: the bottom-left corner, under the back button (which ends at y 880).</summary>
    public const float LobbyButtonBottom = 24;

    /// <summary>The preview lines stay below the back button and the custom run's character buttons (y 895).</summary>
    public const float LobbyPreviewTop = 898;

    /// <summary>The preview stays left of the character buttons (they start at x 510 with eight characters).</summary>
    public const float LobbyPreviewWidth = 480;

    public static float WindowWidth(ChatWidth width) => width switch
    {
        ChatWidth.Narrow => 440,
        ChatWidth.Wide => 760,
        _ => 580,
    };

    /// <summary>One line's height at <paramref name="fontSize"/> (the label plus room for an outline).</summary>
    public static float LineHeight(int fontSize) => MathF.Round(fontSize * 1.5f);

    /// <summary>The open window's height for <paramref name="s"/>, at most <paramref name="available"/>.</summary>
    private static float WindowHeight(ChatSettings s, float available) =>
        MathF.Min(available, HeaderHeight + s.Lines * LineHeight(s.FontSize) + Padding * 2 + InputHeight);

    /// <summary>True when the corner option decides the place here (in a run); the waiting room has its own (#72).</summary>
    public static bool CornerApplies(ChatContext context) => context == ChatContext.Run;

    public static ChatPlacement Place(ChatSettings s, ChatContext context, LobbyScreenKind lobby = LobbyScreenKind.Usual)
    {
        ChatPlacement usual = context switch
        {
            ChatContext.Lobby => PlaceInLobby(s, lobby),
            ChatContext.Lounge => PlaceInLounge(s),
            _ => PlaceInRun(s),
        };
        return s.SpotOn(context) is { } spot ? usual with { Window = spot.Rect(usual.Window.Width, usual.Window.Height) } : usual;
    }

    // ── the Lounge's room list (#66, #85) ──

    /// <summary>
    /// The Lounge screen's free band at the bottom right: right of [Refresh] (which ends at x 1570, y 991) and below
    /// [Blocked People] (which ends at y 904). The folded button sits in the corner, the preview lines above it.
    /// </summary>
    public const float LoungePreviewTop = 910;

    public const float LoungePreviewLeft = 1580;

    /// <summary>
    /// #85 (test-037): the open window covers the right part of the list or a room's detail (the player opened it) but
    /// no control: below the detail's head (title, facts, the players' name tags — they open a name menu — and the
    /// host's rule, which end by y 356) and above the small buttons under the panel ([Recent Players] ·
    /// [Blocked People], the detail's [Ask the Host] · [Block This Person], which start at y 856).
    /// </summary>
    public const float LoungeWindowTop = 360;

    public const float LoungeWindowBottom = 848;

    /// <summary>
    /// #85: whether the open window has a place on this Lounge window that covers none of its controls
    /// (<see cref="ChatScreens.LoungeViews"/>). The list and a room's detail always do; the full panels (room setup,
    /// quick join, blocked people, recent players, the Lounge settings) never do — the chat folds while one is open
    /// (<see cref="LoungeChatFold"/>). The code entry is narrow: a narrow window fits beside it.
    /// #214: over the list and the detail a window the player dragged stays wherever they put it; it folds only for a
    /// panel it would lie on, on the screen they have (<paramref name="width"/> × <paramref name="height"/>).
    /// </summary>
    public static bool LoungeWindowFits(ChatSettings s, LoungeView view, float width = ScreenWidth, float height = ScreenHeight)
    {
        if (s.SpotOn(ChatContext.Lounge) == null) (width, height) = (ScreenWidth, ScreenHeight); // the usual place: one answer for every screen
        else if (view is LoungeView.List or LoungeView.Detail) return true;
        ScreenBox window = Place(s, ChatContext.Lounge).Window.On(width, height);
        foreach (ScreenBox control in ChatScreens.LoungeControls(view, width, height))
        {
            if (window.Overlaps(control)) return false;
        }
        return true;
    }

    private static ChatPlacement PlaceInLounge(ChatSettings s)
    {
        float width = WindowWidth(s.Width);
        var button = new ChatRect(1, 1, -Side - ButtonWidth, -LobbyButtonBottom - ButtonHeight, ButtonWidth, ButtonHeight);
        float windowHeight = WindowHeight(s, LoungeWindowBottom - LoungeWindowTop);
        // #96: tied to the screen's middle like the Lounge's panels and the detail (NLoungeSubmenu, RoomDetail: anchors 0.5), so on a
        // taller screen (Steam Deck 16:10: 1920 × 1200 game units) it stays between the same controls.
        var window = new ChatRect(1, 0.5f, -Side - width, LoungeWindowBottom - windowHeight - ScreenHeight / 2, width, windowHeight);

        float previewBottom = button.Top - Gap; // from the screen bottom
        float room = previewBottom + ScreenHeight - LoungePreviewTop;
        float previewHeight = MathF.Max(0, MathF.Min(room, Math.Max(0, s.PreviewLines) * LineHeight(s.FontSize) + Padding));
        float previewWidth = ScreenWidth - Side - LoungePreviewLeft;
        var preview = new ChatRect(1, 1, -Side - previewWidth, previewBottom - previewHeight, previewWidth, previewHeight);
        return new ChatPlacement(button, window, preview, PreviewAbove: true);
    }

    private static ChatPlacement PlaceInLobby(ChatSettings s, LobbyScreenKind lobby)
    {
        float width = WindowWidth(s.Width);
        float windowHeight = WindowHeight(s, LobbyWindowBottom - LobbyWindowTop);
        var window = new ChatRect(1, 0, -Side - width, LobbyWindowBottom - windowHeight, width, windowHeight);

        // #172: on Dread the bottom-left corner is the game's best streak; the bottom-right one is free there.
        bool right = lobby == LobbyScreenKind.Dread;
        float ax = right ? 1 : 0;
        float previewWidth = MathF.Min(width, LobbyPreviewWidth);
        var button = new ChatRect(ax, 1, right ? -Side - ButtonWidth : Side, -LobbyButtonBottom - ButtonHeight, ButtonWidth, ButtonHeight);
        float previewBottom = button.Top - Gap; // from the screen bottom
        float room = previewBottom + ScreenHeight - LobbyPreviewTop;
        float previewHeight = MathF.Min(room, Math.Max(0, s.PreviewLines) * LineHeight(s.FontSize) + Padding);
        var preview = new ChatRect(ax, 1, right ? -Side - previewWidth : Side, previewBottom - previewHeight, previewWidth, previewHeight);
        return new ChatPlacement(button, window, preview, PreviewAbove: true);
    }

    private static ChatPlacement PlaceInRun(ChatSettings s)
    {
        const float top = RunTop;
        const float bottom = RunBottom;
        float available = ScreenHeight - top - bottom;

        float width = WindowWidth(s.Width);
        float line = LineHeight(s.FontSize);
        float windowHeight = WindowHeight(s, available);
        float previewHeight = MathF.Min(available - ButtonHeight - Gap, Math.Max(0, s.PreviewLines) * line + Padding);

        bool right = s.Corner is ChatCorner.BottomRight or ChatCorner.MiddleRight or ChatCorner.TopRight;
        float ax = right ? 1 : 0;
        float buttonLeft = right ? -Side - ButtonWidth : Side;
        float windowLeft = right ? -Side - width : Side;

        switch (s.Corner)
        {
            case ChatCorner.TopLeft:
            case ChatCorner.TopRight:
            {
                var button = new ChatRect(ax, 0, buttonLeft, top, ButtonWidth, ButtonHeight);
                var window = new ChatRect(ax, 0, windowLeft, top, width, windowHeight);
                var preview = new ChatRect(ax, 0, windowLeft, top + ButtonHeight + Gap, width, previewHeight);
                return new ChatPlacement(button, window, preview, PreviewAbove: false);
            }
            case ChatCorner.MiddleLeft:
            case ChatCorner.MiddleRight:
            {
                // Centered in the free band, not the screen, so it never slides under the bottom controls.
                float center = top + available / 2 - ScreenHeight / 2;
                var button = new ChatRect(ax, 0.5f, buttonLeft, center - ButtonHeight / 2, ButtonWidth, ButtonHeight);
                var window = new ChatRect(ax, 0.5f, windowLeft, center - windowHeight / 2, width, windowHeight);
                float previewRoom = MathF.Min(previewHeight, button.Top - (top - ScreenHeight / 2) - Gap);
                var preview = new ChatRect(ax, 0.5f, windowLeft, button.Top - Gap - previewRoom, width, previewRoom);
                return new ChatPlacement(button, window, preview, PreviewAbove: true);
            }
            default:
            {
                var button = new ChatRect(ax, 1, buttonLeft, -bottom - ButtonHeight, ButtonWidth, ButtonHeight);
                var window = new ChatRect(ax, 1, windowLeft, -bottom - windowHeight, width, windowHeight);
                var preview = new ChatRect(ax, 1, windowLeft, button.Top - Gap - previewHeight, width, previewHeight);
                return new ChatPlacement(button, window, preview, PreviewAbove: true);
            }
        }
    }
}

/// <summary>
/// The game's controls the chat must stay off, per screen (#72), on a 1920 × 1080 screen. Read from the game's scenes
/// (v0.111): each box is the control with its outline and shadow, a little wider where the game
/// adds more (character buttons grow with the number of characters: eight are allowed for). Only controls are here:
/// text panels (character description, modifiers, leaderboard) may be covered by the open window, whose background
/// hides them.
/// </summary>
public static class ChatScreens
{
    // The back button (left) and Embark / Ready / Unready (right) of every lobby screen: back_button.tscn, confirm_button.tscn.
    private static readonly ScreenBox Back = new(0, 710, 215, 880);
    private static readonly ScreenBox Embark = new(1705, 710, 1920, 880);

    public static readonly IReadOnlyDictionary<string, IReadOnlyList<ScreenBox>> Lobby = new Dictionary<string, IReadOnlyList<ScreenBox>>
    {
        // character_select_screen.tscn (standard) — multiplayer_load_game_screen.tscn has the same layout.
        ["CharacterSelect"] = new[]
        {
            Back, Embark,
            new ScreenBox(36, 45, 554, 399),     // players and [Invite] (remote_player_container.tscn)
            new ScreenBox(510, 860, 1410, 1040), // character buttons
            new ScreenBox(643, 738, 1277, 855),  // ascension arrows
            new ScreenBox(1500, 20, 1900, 100),  // act label and choice (top right)
        },
        ["LoadRun"] = new[]
        {
            Back, Embark,
            new ScreenBox(36, 45, 554, 399),
            new ScreenBox(643, 738, 1277, 855),
        },
        // custom_run/custom_run_screen.tscn
        ["CustomRun"] = new[]
        {
            Back, Embark,
            new ScreenBox(263, 235, 888, 500),   // players and [Invite]
            new ScreenBox(273, 538, 711, 614),   // seed field
            new ScreenBox(186, 603, 820, 720),   // ascension arrows
            new ScreenBox(160, 730, 850, 895),   // character buttons
            new ScreenBox(984, 113, 1829, 164),  // [Randomize]
        },
        // custom_run/custom_run_load_screen.tscn
        ["CustomLoad"] = new[]
        {
            Back, Embark,
            new ScreenBox(274, 230, 753, 496),   // players
            new ScreenBox(273, 538, 711, 614),   // seed
        },
        // daily_run/daily_run_screen.tscn, daily_run_load_screen.tscn
        ["Daily"] = new[]
        {
            Back, Embark,
            new ScreenBox(36, 45, 554, 399),     // players and [Invite]
            new ScreenBox(1804, 632, 1898, 711), // score warning
        },
        // blitz/blitz_screen.tscn (beta, #172) — its title "Blitz" is words the mouse goes through (#169).
        ["Blitz"] = new[]
        {
            Back, Embark,
            new ScreenBox(36, 45, 554, 399),     // players and [Invite]
            new ScreenBox(510, 860, 1410, 1040), // character buttons
            new ScreenBox(643, 738, 1277, 855),  // ascension arrows
            new ScreenBox(1832, 16, 1896, 80),   // (i)
        },
    };

    /// <summary>Dread's "Best Streak" lines (<c>ScoreContainer</c>, x 48–334 · y 986–1040), with room to grow up and right in other languages.</summary>
    public static readonly ScreenBox DreadBestStreak = new(40, 930, 520, 1048);

    /// <summary>
    /// The Dread waiting room (dread/dread_screen.tscn, beta — #172), for <see cref="LobbyScreenKind.Dread"/>: its
    /// controls, and its best streak — words, but the folded chat must not hide them.
    /// </summary>
    public static readonly IReadOnlyList<ScreenBox> Dread = new[]
    {
        Back, Embark,
        new ScreenBox(48, 36, 566, 435),     // players and [Invite]
        new ScreenBox(774, 781, 1148, 845),  // the rotating characters' tickbox
        new ScreenBox(510, 860, 1410, 1040), // character buttons
        new ScreenBox(1832, 16, 1896, 80),   // (i)
        DreadBestStreak,
    };

    // The Lounge's own controls (NLoungeSubmenu and its panels, #66 · #85), from their UiKit.Place offsets.
    // Each is written as it lies on 1920 × 1080 and tied to what its node is anchored to, so it is right on the other
    // screens too (#214: Steam Deck's is 120 taller): the screen's top or bottom edge, or its middle.
    private static readonly ChatRect LoungeBack = Tied(0, 1, 0, 710, 215, 880);    // the game's back button: bottom left
    private static readonly ChatRect LoungeTwoButtons = Bottom(625, 913, 1295, 991); // [Find] / [Next] and [Cancel] / [Close]
    private static readonly ChatRect LoungeOneButton = Bottom(803, 913, 1118, 991);  // [Close] alone

    private static ChatRect Top(float x1, float y1, float x2, float y2) => Tied(0.5f, 0, x1, y1, x2, y2);

    private static ChatRect Middle(float x1, float y1, float x2, float y2) => Tied(0.5f, 0.5f, x1, y1, x2, y2);

    private static ChatRect Bottom(float x1, float y1, float x2, float y2) => Tied(0.5f, 1, x1, y1, x2, y2);

    private static ChatRect Tied(float anchorX, float anchorY, float x1, float y1, float x2, float y2) =>
        new(anchorX, anchorY, x1 - anchorX * ChatLayout.ScreenWidth, y1 - anchorY * ChatLayout.ScreenHeight, x2 - x1, y2 - y1);

    /// <summary>
    /// What the chat must stay off on each Lounge window (#85): the folded button and the preview on all of them, the
    /// open window too (<see cref="ChatLayout.LoungeWindowFits"/>). The list's rows and the detail's table are not here:
    /// the open window may cover their right part (the player opened it), as decided for #66. A full panel counts as one
    /// control: its tickboxes and fields fill it.
    /// </summary>
    public static readonly IReadOnlyDictionary<LoungeView, IReadOnlyList<ChatRect>> LoungeViews = new Dictionary<LoungeView, IReadOnlyList<ChatRect>>
    {
        [LoungeView.List] = new[]
        {
            LoungeBack,
            Top(200, 79, 612, 201),         // [Settings] · [My Mods]
            Top(480, 143, 1340, 199),       // the search box and [Filter] (#107)
            Top(1450, 151, 1750, 191),      // "Friends' rooms only"
            Middle(1140, 856, 1750, 904),   // [Recent Players] · [Blocked People]
            Middle(770, 856, 1110, 904),    // "◀ 2 / 3 ▶" and the LB / RB glyphs beside it (#116)
            Bottom(350, 913, 1570, 991),    // [Join with Code] [Quick Join] [Host a Room] [Refresh]
        },
        [LoungeView.Detail] = new[]
        {
            LoungeBack,
            Middle(200, 210, 1720, 356),    // title, facts, the players' name tags, the host's rule
            Middle(236, 356, 856, 850),     // the left column: the leave policy button, the mods' tickboxes
            Middle(200, 856, 500, 904),     // [Ask the Host]
            Middle(1420, 856, 1720, 904),   // [Block This Person]
            Bottom(467, 913, 1453, 991),    // [Join] / [Match Mods] / [Close] (three at most)
        },
        [LoungeView.Setup] = new[] { LoungeBack, Middle(190, 170, 1730, 906), LoungeTwoButtons },
        [LoungeView.QuickJoin] = new[] { LoungeBack, Middle(190, 150, 1730, 900), Bottom(430, 913, 1490, 991) }, // #199: three buttons after a search that found nothing
        [LoungeView.Filter] = new[] { LoungeBack, Middle(190, 150, 1730, 900), LoungeTwoButtons }, // #107: the same window
        // Grows with rooms sharing a code: downward to the buttons, then upward.
        [LoungeView.CodeEntry] = new[] { LoungeBack, Middle(520, 150, 1400, 900), LoungeTwoButtons },
        [LoungeView.BlockedPeople] = new[] { LoungeBack, Middle(240, 210, 1680, 850), LoungeOneButton },
        [LoungeView.RecentPlayers] = new[] { LoungeBack, Middle(340, 210, 1580, 850), LoungeOneButton },
        [LoungeView.Settings] = new[] { Middle(460, 100, 1460, 980) }, // ChatSettingsPanel, over a shade
    };

    /// <summary>Where they are on a screen of this size (game units).</summary>
    public static IReadOnlyList<ScreenBox> LoungeControls(LoungeView view, float width = ChatLayout.ScreenWidth, float height = ChatLayout.ScreenHeight) =>
        (LoungeViews.TryGetValue(view, out IReadOnlyList<ChatRect>? controls) ? controls : LoungeViews[LoungeView.List]).Select(c => c.On(width, height)).ToList();

    /// <summary>Combat (combat_ui.tscn, combat_piles_container.tscn, end_turn_button.tscn, top_bar.tscn) and the map (map_screen.tscn).</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<ScreenBox>> Run = new Dictionary<string, IReadOnlyList<ScreenBox>>
    {
        ["Combat"] = new[]
        {
            new ScreenBox(0, 0, 1920, 100),      // top bar
            new ScreenBox(20, 750, 180, 900),    // energy
            new ScreenBox(0, 970, 110, 1080),    // draw pile
            new ScreenBox(1590, 840, 1830, 945), // End Turn
            new ScreenBox(1810, 970, 1920, 1080),// discard pile
            new ScreenBox(1820, 790, 1920, 890), // exhaust pile
        },
        ["Map"] = new[]
        {
            new ScreenBox(0, 0, 1920, 100),
            new ScreenBox(56, 972, 264, 1040),   // drawing tools
        },
    };
}

/// <summary>
/// #85: when a Lounge window with no place for the open chat comes on top (<see cref="ChatLayout.LoungeWindowFits"/>),
/// the chat folds by itself, and opens again when a window with a place comes back — unless the player opened or
/// folded it by hand meanwhile. It acts only when the window on top changes: a player who opens the chat by hand over
/// a full panel keeps it open. Not thread-safe: the main thread owns it.
/// </summary>
public sealed class LoungeChatFold
{
    private LoungeView? _view;
    private bool _reopen;

    public enum Step
    {
        None,
        Fold,
        Open,
    }

    /// <summary>
    /// The Lounge window on top is <paramref name="view"/> (null: not on the Lounge screen); <paramref name="fits"/>
    /// whether the open window has a place there; <paramref name="open"/> whether the chat is open now.
    /// </summary>
    public Step OnView(LoungeView? view, bool fits, bool open)
    {
        if (view == null)
        {
            _view = null;
            _reopen = false;
            return Step.None;
        }
        if (view == _view) return Step.None;
        _view = view;
        if (!fits)
        {
            if (!open) return Step.None;
            _reopen = true;
            return Step.Fold;
        }
        if (!_reopen) return Step.None;
        _reopen = false;
        return open ? Step.None : Step.Open;
    }

    /// <summary>The player opened or folded the chat by hand: it stays as they left it.</summary>
    public void PlayerChose() => _reopen = false;
}
