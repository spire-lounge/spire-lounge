using System;
using System.Collections.Generic;

namespace SpireLounge.Core;

/// <summary>A point of <see cref="SwapArrows"/>, in pixels from the box's top left.</summary>
public readonly record struct ArrowPoint(float X, float Y);

/// <summary>One arrow of <see cref="SwapArrows"/>: a shaft from <see cref="Tail"/> to where the head starts, and the head.</summary>
public sealed record SwapArrow(ArrowPoint Tail, ArrowPoint Neck, ArrowPoint Tip, ArrowPoint HeadUp, ArrowPoint HeadDown);

/// <summary>
/// The seat bar's ⇄ (#134), drawn by the Lounge itself: an arrow to the right above an arrow to the left. Not the
/// U+21C4 letter: only the Japanese and Chinese game fonts have it (Kreon, Korean, Russian · Polish and Thai don't),
/// so it would be a system font's ⇄ on one machine and a box on another, and the fonts that have it each draw it
/// their own way. Drawn, it looks the same in every language and on every machine. Plain numbers here; the UI draws
/// them (<c>UI/SwapIcon</c>).
/// </summary>
public static class SwapArrows
{
    /// <summary>The shaft's thickness for a box <paramref name="height"/> high (at least 1.5 px).</summary>
    public static float Stroke(float height) => Math.Max(1.5f, height * 0.11f);

    /// <summary>
    /// The two arrows in a <paramref name="width"/> × <paramref name="height"/> box: the top one points right, the bottom
    /// one left, each head a filled triangle. Everything stays inside the box (leaving room for the stroke).
    /// </summary>
    public static IReadOnlyList<SwapArrow> In(float width, float height)
    {
        if (width <= 0 || height <= 0) return Array.Empty<SwapArrow>();
        float pad = Stroke(height) / 2 + Math.Max(0.5f, width * 0.04f);
        float left = pad, right = width - pad;
        float head = Math.Min(height * 0.28f, (right - left) * 0.4f); // the head's length (and its half-height)
        float topY = height * 0.31f, bottomY = height * 0.69f;
        return new[]
        {
            new SwapArrow(new ArrowPoint(left, topY), new ArrowPoint(right - head, topY), new ArrowPoint(right, topY),
                new ArrowPoint(right - head, topY - head * 0.62f), new ArrowPoint(right - head, topY + head * 0.62f)),
            new SwapArrow(new ArrowPoint(right, bottomY), new ArrowPoint(left + head, bottomY), new ArrowPoint(left, bottomY),
                new ArrowPoint(left + head, bottomY - head * 0.62f), new ArrowPoint(left + head, bottomY + head * 0.62f)),
        };
    }
}
