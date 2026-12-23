using System;
using Godot;
using SpireLounge.Core;

namespace SpireLounge.UI;

/// <summary>
/// The seat bar's ⇄ (#134): two arrows drawn on a plain control (<see cref="SwapArrows"/>), an outline under the
/// colour like the bar's numbers, so it looks the same in every language. No letter, so no font can lack it.
/// </summary>
internal static class SwapIcon
{
    public const string NodeName = "SwapIcon";

    /// <summary>A <paramref name="width"/> × <paramref name="height"/> ⇄ that ignores the mouse.</summary>
    public static Control Make(float width, float height, Color color, Color outline)
    {
        var icon = new Control
        {
            Name = NodeName,
            CustomMinimumSize = new Vector2(width, height),
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        icon.Connect(CanvasItem.SignalName.Draw, Callable.From(() => Draw(icon, color, outline)));
        icon.Connect(Control.SignalName.Resized, Callable.From(icon.QueueRedraw));
        return icon;
    }

    private static void Draw(Control icon, Color color, Color outline)
    {
        try
        {
            Vector2 size = icon.Size;
            if (size.X <= 0 || size.Y <= 0) size = icon.CustomMinimumSize;
            float stroke = SwapArrows.Stroke(size.Y);
            float edge = Math.Max(1.5f, stroke * 0.7f); // the outline's width on each side
            foreach (SwapArrow a in SwapArrows.In(size.X, size.Y))
            {
                Vector2[] head = { P(a.Tip), P(a.HeadUp), P(a.HeadDown) };
                // Outline first: a wider shaft and a head grown by the outline width, then the colour on top.
                icon.DrawLine(P(a.Tail), P(a.Neck), outline, stroke + 2 * edge, true);
                icon.DrawPolyline(new[] { P(a.Tip), P(a.HeadUp), P(a.HeadDown), P(a.Tip) }, outline, 2 * edge, true);
                icon.DrawColoredPolygon(head, outline);
            }
            foreach (SwapArrow a in SwapArrows.In(size.X, size.Y))
            {
                icon.DrawLine(P(a.Tail), P(a.Neck), color, stroke, true);
                icon.DrawColoredPolygon(new[] { P(a.Tip), P(a.HeadUp), P(a.HeadDown) }, color);
            }
        }
        catch (Exception e)
        {
            LoungeLog.Warn("swap icon: " + e.Message);
        }
    }

    private static Vector2 P(ArrowPoint p) => new(p.X, p.Y);
}
