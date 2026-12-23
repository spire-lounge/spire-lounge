using System;
using SpireLounge.Core.Chat;

namespace SpireLounge.Core;

/// <summary>The lobby screens the seat bar is placed on differently.</summary>
public enum SeatBarScreen
{
    /// <summary>The standard and custom waiting rooms: the top centre (a player), or right under the host's bar.</summary>
    Usual,

    /// <summary>The beta's Blitz waiting room (#172): under the big "Blitz" title, the same for the host and a player.</summary>
    Blitz,
}

/// <summary>
/// Where the seat bar (<c>UI/SeatBar</c>, #122) sits, tied to the top centre of the screen (game units, 1920 × 1080).
/// <list type="bullet">
/// <item><b>Standard · custom</b>: a player's bar in the spot the host has its [Hosting Settings] bar in (y 8–84); the
/// host's right under that bar (y 90–146), a little lower in height.</item>
/// <item><b>Blitz</b> (#172): the game's title "000 Blitz 000" (<c>BlitzPlaceholder</c>, blitz_screen.tscn — Spectral 96,
/// centred in x 384–1541 · y −17–183, turned 6° about (534, 83)) runs down from about (609, 53) at its left end to
/// (1320, 197) at its right end (<see cref="BlitzTitleGlyphs"/> — the glyphs, not the label's box). The usual places lie
/// right on it. So on Blitz both bars sit under it, from y <see cref="BlitzTop"/>, a little left of the centre: clear of
/// the players' list (x 36–554 · y 45–399) on the left and of the chat's open window (from x 1316 at the usual width)
/// on the right. The game's nodes are not moved.</item>
/// </list>
/// </summary>
public static class SeatBarLayout
{
    public const float Width = 720; // test-050 run 3: names were cut beside the character picture at 640
    public const float Top = 8;
    public const float Height = 76;
    public const float CellHeight = 60;
    public const float HostTop = 90; // under the host bar (8 + 76) and a small gap
    public const float HostHeight = 56;
    public const float HostCellHeight = 44;

    /// <summary>The second line while a swap is asked of this player: the bar grows down by this much.</summary>
    public const float AnswerHeight = 50;

    /// <summary>Blitz: the bar's top, under the title's lowest glyphs (about y 197 at its right end) and a gap.</summary>
    public const float BlitzTop = 210;

    /// <summary>Blitz: the bar's left edge from the screen's centre (x 580 at 1920 wide; the players' list ends at 554).</summary>
    public const float BlitzLeftFromCentre = -380;

    /// <summary>The bar's box on a 1920 × 1080 screen, without the answer line.</summary>
    public static ScreenBox Place(SeatBarScreen screen, bool host)
    {
        float half = ChatLayout.ScreenWidth / 2;
        float height = host ? HostHeight : Height;
        if (screen == SeatBarScreen.Blitz)
        {
            float left = half + BlitzLeftFromCentre;
            return new ScreenBox(left, BlitzTop, left + Width, BlitzTop + height);
        }
        float top = host ? HostTop : Top;
        return new ScreenBox(half - Width / 2, top, half + Width / 2, top + height);
    }

    /// <summary>The seat buttons' height in that bar.</summary>
    public static float Cell(bool host) => host ? HostCellHeight : CellHeight;

    /// <summary>
    /// The Blitz title's glyphs (#172), from the scene: a band 70 high (the digits' and capitals' height at 96), its
    /// top from y 53 at x 609 down at 6° (tan 0.105) to its right end at x 1320 — wide enough for any of the scrambled
    /// digits. An estimate from the font's size, not a measurement: the test-072 screenshots show the real one.
    /// </summary>
    public static float BlitzTitleGlyphsBottom(float x)
    {
        const float left = 609, right = 1320, topAtLeft = 53, height = 70;
        float slope = MathF.Tan(0.10490303f);
        float at = Math.Clamp(x, left, right);
        return topAtLeft + height + (at - left) * slope;
    }

    /// <summary>The Blitz title's glyphs' x range (<see cref="BlitzTitleGlyphsBottom"/>).</summary>
    public static (float Left, float Right) BlitzTitleGlyphs => (609, 1320);
}
