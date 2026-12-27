using System;
using System.Collections.Generic;
using SpireLounge.Core.Chat;

namespace SpireLounge.Core;

/// <summary>What is on screen, as far as the wait's marker and notice care (#199): most menu screens leave the same two places free.</summary>
public enum WaitScreen
{
    /// <summary>The main menu, the Lounge, the settings and every menu screen not named below.</summary>
    Menu,

    /// <summary>A single-player waiting room: standard, custom, daily. The folded chat has the marker's corner there.</summary>
    Lobby,

    /// <summary>The beta's Dread room: the game's best streak is in the bottom-left corner.</summary>
    Dread,

    /// <summary>The beta's Blitz room: its title is across the top.</summary>
    Blitz,

    /// <summary>The card library (its filters fill the left side) and the bestiary ([View Stats] and its pad button are in that corner).</summary>
    LeftFilled,

    /// <summary>
    /// Statistics and the run history: their tabs and facts are across the top. The statistics have no free place for a
    /// notice this wide: 40 above the tabs, 370 left of the list, 345 right of its bar. At the bottom it lies on the list
    /// for its few seconds; the list scrolls, and its end stays above the notice.
    /// </summary>
    TopFilled,
}

/// <summary>
/// Where the wait's marker ("Waiting", at the edge while it goes on) and its notice (a room opened) go (#199), so that
/// neither covers the game's words or buttons (<see cref="WaitScreens"/>, read from the scenes of both game versions).
/// <list type="bullet">
/// <item><b>Menus</b>: the marker in the bottom-left corner, the notice at the top in the middle. Screens that use
/// those places get another one, or no marker (the wait goes on; the marker is back on the next screen).</item>
/// <item><b>Run</b>: both under the relic bar at the left, where a multiplayer run lists the other players: free in a
/// single-player run, the only one a wait goes on in. They follow the bar as it grows, and never take the mouse.</item>
/// </list>
/// </summary>
public static class WaitLayout
{
    public const float MarkerWidth = 276;
    public const float MarkerHeight = 50;
    public const float NoticeWidth = 760;
    public const float NoticeHeight = 60;

    /// <summary>x 24–300: left of the daily and custom run's note (x 313).</summary>
    private static readonly ChatRect MarkerCorner = new(0, 1, ChatLayout.Side, -20 - MarkerHeight, MarkerWidth, MarkerHeight);

    /// <summary>Dread's bottom-right corner is free: right of the character buttons (x 1410), under Embark (y 880).</summary>
    private static readonly ChatRect MarkerRight = new(1, 1, -ChatLayout.Side - MarkerWidth, -20 - MarkerHeight, MarkerWidth, MarkerHeight);

    // y 6–66: above the names on the settings' tabs (y 67). The daily and custom run's titles sit at the bottom of their 180-tall boxes.
    private static readonly ChatRect NoticeTop = new(0.5f, 0, -NoticeWidth / 2, 6, NoticeWidth, NoticeHeight);
    private static readonly ChatRect NoticeBottom = new(0.5f, 1, -NoticeWidth / 2, -8 - NoticeHeight, NoticeWidth, NoticeHeight);

    /// <summary>Blitz: over the character art, under the title's tilted line and right of the character's facts (x 909).</summary>
    private static readonly ChatRect NoticeBlitz = new(0.5f, 0, -20, 250, NoticeWidth, NoticeHeight);

    /// <param name="chatShown">The chat is on screen: in a waiting room it has the marker's place.</param>
    /// <returns>Null: no marker on this screen.</returns>
    public static ChatRect? Marker(WaitScreen screen, bool chatShown) => screen switch
    {
        WaitScreen.LeftFilled => null,
        WaitScreen.Lobby or WaitScreen.Blitz => chatShown ? null : MarkerCorner,
        WaitScreen.Dread => chatShown ? null : MarkerRight,
        _ => MarkerCorner,
    };

    public static ChatRect Notice(WaitScreen screen) => screen switch
    {
        WaitScreen.TopFilled => NoticeBottom,
        WaitScreen.Blitz => NoticeBlitz,
        _ => NoticeTop,
    };

    // ── the menus' notice, from left to right: the title, what the room is (mode, "A5 · 2/4 · +1"), its marks, the button ──

    public const float NoticeLeft = 20, NoticeRight = 8, NoticeGap = 16;
    public const float JoinWidth = 170;

    /// <summary>What the title, the facts and the marks share.</summary>
    public const float NoticeRoom = NoticeWidth - NoticeLeft - NoticeRight - 2 * NoticeGap - JoinWidth;

    /// <summary>A long title keeps this much: about 20 letters.</summary>
    public const float TitleLeast = 220;

    /// <summary>Less than this shows no mode's name: three small letters and the "…".</summary>
    public const float ModeLeast = 36;

    /// <summary>
    /// The widths in the menus' notice when a room has more to say than fits (Russian and Polish: a custom run, Match Mods,
    /// a far room). The title keeps <see cref="TitleLeast"/>, or all of a shorter one; the marks (mods, ping) are never cut.
    /// The mode's name gives way first, then the end of the facts: the players come before "+1".
    /// </summary>
    /// <param name="title">The width of the whole title; so are the others.</param>
    /// <param name="dot">Between the mode and the facts; it goes with the mode.</param>
    /// <param name="marks">The marks with the gaps before them.</param>
    public static NoticeWidths ShareNotice(float title, float mode, float dot, float facts, float marks)
    {
        float least = Math.Min(title, TitleLeast);
        float left = Math.Max(0, NoticeRoom - least - marks);
        float forMode = Math.Min(mode, left - dot - facts);
        return forMode >= Math.Min(mode, ModeLeast)
            ? new NoticeWidths(least, forMode, facts)
            : new NoticeWidths(least, 0, Math.Min(facts, left));
    }

    // ── the run ──

    public const float RunLeft = 18;
    public const float RunNoticeWidth = 430;
    public const float RunNoticeHeight = 80;
    public const float RunMarkerHeight = 30;

    /// <summary>The relic bar's bottom with no relics, and as far down as the two follow it (the energy counter starts at y 750).</summary>
    private const float RunHighest = 100, RunLowest = 560;

    /// <param name="relicBottom">Where the relic bar ends (game units from the top).</param>
    public static ChatRect RunMarker(float relicBottom) => new(0, 0, RunLeft, RunTop(relicBottom), RunNoticeWidth, RunMarkerHeight);

    /// <summary>The notice takes the marker's place for its few seconds.</summary>
    public static ChatRect RunNotice(float relicBottom) => new(0, 0, RunLeft, RunTop(relicBottom), RunNoticeWidth, RunNoticeHeight);

    private static float RunTop(float relicBottom) =>
        Math.Clamp(float.IsFinite(relicBottom) ? relicBottom : RunHighest, RunHighest, RunLowest) + 6;
}

/// <param name="Title">At least this; the title also takes what the others leave.</param>
/// <param name="Mode">0: no mode's name, and no dot after it.</param>
public readonly record struct NoticeWidths(float Title, float Mode, float Facts);

/// <summary>
/// The game's screens as the wait sees them (#199): each one's class name (the beta's are not in the public game, so
/// names, not types) and its words and buttons near the two places, on a 1920 × 1080 screen.
/// </summary>
public static class WaitScreens
{
    /// <summary>The kind of the screen on top of the main menu; null = the main menu itself.</summary>
    public static WaitScreen Of(string? screenType) => screenType switch
    {
        "NDreadScreen" => WaitScreen.Dread,
        "NBlitzScreen" => WaitScreen.Blitz,
        "NCharacterSelectScreen" or "NCustomRunScreen" or "NCustomRunLoadScreen" or "NDailyRunScreen" or "NDailyRunLoadScreen"
            or "NMultiplayerLoadGameScreen" => WaitScreen.Lobby,
        "NCardLibrary" or "NBestiary" => WaitScreen.LeftFilled,
        "NStatsScreen" or "NRunHistory" => WaitScreen.TopFilled,
        _ => WaitScreen.Menu,
    };

    /// <summary>
    /// Boxes from the scenes: v0.111 and v0.115 have the same ones except where noted. A centred line of words counts
    /// from where its longest text starts, a title at the bottom of its box from where the letters start.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<ScreenBox>> Controls = new Dictionary<string, IReadOnlyList<ScreenBox>>
    {
        ["NCharacterSelectScreen"] = new[] { new ScreenBox(0, 710, 215, 880), new ScreenBox(510, 860, 1410, 1040), new ScreenBox(1500, 20, 1900, 100) },
        ["NCustomRunScreen"] = new[] { new ScreenBox(32, 110, 928, 180), new ScreenBox(984, 113, 1829, 164), new ScreenBox(313, 993, 1607, 1080), new ScreenBox(160, 730, 850, 895) },
        ["NDailyRunScreen"] = new[] { new ScreenBox(0, 110, 960, 180), new ScreenBox(313, 993, 1607, 1080) },
        // The tabs are at y 72–162; the boxes of their names are 5 taller at both ends.
        ["NSettingsScreen"] = new[] { new ScreenBox(338, 67, 1582, 167), new ScreenBox(1603, 201, 1651, 1021) },
        ["NCardLibrary"] = new[] { new ScreenBox(0, 0, 292, 1080), new ScreenBox(1796, 1018, 1898, 1049) },
        // Without the list (x 370–1420, the whole height): it scrolls under the notice (WaitScreen.TopFilled).
        ["NStatsScreen"] = new[] { new ScreenBox(442, 35, 1478, 144), new ScreenBox(1700, 968, 1872, 1032) },
        ["NRunHistory"] = new[] { new ScreenBox(0, 0, 1920, 180), new ScreenBox(1700, 968, 1872, 1032) },
        // The dialogue line; [View Stats] and its pad button; the list.
        ["NBestiary"] = new[] { new ScreenBox(560, 946, 1360, 1024), new ScreenBox(94, 956, 354, 1014), new ScreenBox(310, 979, 358, 1027), new ScreenBox(1520, 0, 1920, 1080) },
        ["NTimelineScreen"] = new[] { new ScreenBox(400, 977, 1520, 1017) },
        // The beta's: the title's three words tilted 6° (96 px letters), the character's facts, the buttons, (i).
        ["NBlitzScreen"] = new[] { new ScreenBox(600, 0, 1330, 240), new ScreenBox(209, 298, 909, 723), new ScreenBox(510, 860, 1410, 1040), new ScreenBox(1832, 16, 1896, 80), new ScreenBox(1705, 710, 1920, 880) },
        ["NDreadScreen"] = new[] { ChatScreens.DreadBestStreak, new ScreenBox(48, 36, 566, 435), new ScreenBox(510, 860, 1410, 1040), new ScreenBox(1832, 16, 1896, 80), new ScreenBox(1705, 710, 1920, 880) },
    };

    /// <summary>
    /// A single-player run, near the relic bar's left end: the top bar, combat's own controls, and the titles and cards
    /// of the rest site, events and the shop, and the map's legend.
    /// </summary>
    public static readonly IReadOnlyList<ScreenBox> Run = new[]
    {
        new ScreenBox(0, 0, 1920, 100),
        new ScreenBox(20, 750, 180, 900),    // energy
        new ScreenBox(0, 970, 110, 1080),    // draw pile
        new ScreenBox(460, 154, 1460, 234),  // rest site title
        new ScreenBox(922, 100, 1920, 900),  // event title and options
        new ScreenBox(1518, 100, 1920, 900), // map legend
    };
}
