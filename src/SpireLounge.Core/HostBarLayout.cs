using System;
using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core.Chat;

namespace SpireLounge.Core;

/// <summary>The words on the host's bar: one line or two (<c>\n</c>), their size, and how wide the bar is for them.</summary>
public sealed record HostBarText(string Text, int FontSize, float Width);

/// <summary>
/// The host's bar (<c>UI/HostPanel</c>): where it sits and how its words fit (#189; game units, 1920 × 1080). With two
/// copy buttons on the bar (#163) the words had 158–252 px left, and "Lounge · W0JSD9 · Fixed seats" ended in "…"
/// before the rule. So the words break between parts only, onto two lines, and the bar grows to the right as far as they
/// need: its left edge stays in line with the seat bar's under it, and right of it the top edge is free up to the act
/// choice (x 1500, character select) on every lobby screen.
/// </summary>
public static class HostBarLayout
{
    public const float Left = 600;
    public const float Top = 8;
    public const float Height = 76;
    public const float MinWidth = SeatBarLayout.Width;
    public const float MaxWidth = 880;

    /// <summary>Between the bar's edges and what is on it, and between those.</summary>
    public const float MarginLeft = 8, MarginRight = 12, Gap = 10;

    /// <summary>Above and below the words: two lines of the Chinese and Japanese fonts at 24 px are about 71 high.</summary>
    public const float MarginY = 2;

    public const int FontSize = 24;

    /// <summary>Words that would have to be smaller than this are said shorter instead, while there is a shorter way.</summary>
    public const int GoodFontSize = 20;

    /// <summary>
    /// Better small than cut off. With the game's fonts and characters no state gets below 18 px in any language, and a
    /// room with one rule stays at 24 px.
    /// </summary>
    public const int MinFontSize = 16;

    /// <summary>The bar's box on a 1920 × 1080 screen.</summary>
    public static ScreenBox Place(float width) => new(Left, Top, Left + width, Top + Height);

    /// <summary>What the bar's buttons, margins and gaps take of its width; the rest is for the words.</summary>
    public static float Taken(params float[] buttons) => MarginLeft + MarginRight + buttons.Sum() + Gap * buttons.Length;

    /// <summary>
    /// Fits the words: the first of <paramref name="choices"/> (the same state said in full, then shorter) that is
    /// readable in the widest bar; the last one if none is. On one line when that fits the usual bar.
    /// </summary>
    /// <param name="measure">Width and height of a text (its lines, at a font size) in the bar's font, outline included.</param>
    /// <param name="taken">See <see cref="Taken"/>.</param>
    public static HostBarText Arrange(IReadOnlyList<IReadOnlyList<string>> choices, Func<string, int, (float Width, float Height)> measure, float taken)
    {
        var fitted = new HostBarText("", FontSize, MinWidth);
        foreach (IReadOnlyList<string> parts in choices)
        {
            string text = StatusLine.Arrange(parts, line => measure(line, FontSize).Width, MinWidth - taken);
            float width = Math.Clamp(MathF.Ceiling(taken + measure(text, FontSize).Width), MinWidth, MaxWidth);
            int size = FontSize;
            while (size > MinFontSize && !Fits(measure(text, size), width - taken)) size--;
            fitted = new HostBarText(text, size, width);
            if (size >= GoodFontSize) break;
        }
        return fitted;
    }

    private static bool Fits((float Width, float Height) words, float room) => words.Width <= room && words.Height <= Height - 2 * MarginY;
}
