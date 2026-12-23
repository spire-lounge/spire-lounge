using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#134: the seat bar's drawn ⇄ — an arrow to the right above an arrow to the left, inside its box.</summary>
public class SwapArrowsTests
{
    public static IEnumerable<object[]> Sizes => new[]
    {
        new object[] { 22f, 18f }, // a seat cell's
        new object[] { 28f, 22f }, // the answer line's
        new object[] { 8f, 6f },
        new object[] { 200f, 40f },
    };

    [Theory]
    [MemberData(nameof(Sizes))]
    public void Top_points_right_bottom_points_left(float w, float h)
    {
        IReadOnlyList<SwapArrow> arrows = SwapArrows.In(w, h);
        Assert.Equal(2, arrows.Count);
        SwapArrow top = arrows[0], bottom = arrows[1];
        Assert.True(top.Tip.Y < bottom.Tip.Y);
        Assert.True(top.Tip.X > top.Tail.X && top.Tip.X > top.Neck.X && top.Neck.X > top.Tail.X);
        Assert.True(bottom.Tip.X < bottom.Tail.X && bottom.Tip.X < bottom.Neck.X && bottom.Neck.X < bottom.Tail.X);
        // Mirror images: the same length, the heads at opposite ends.
        Assert.Equal(top.Tip.X - top.Tail.X, bottom.Tail.X - bottom.Tip.X, 3);
        Assert.Equal(top.Tip.X, bottom.Tail.X, 3);
        Assert.Equal(top.Tail.X, bottom.Tip.X, 3);
    }

    [Theory]
    [MemberData(nameof(Sizes))]
    public void Everything_stays_inside_the_box(float w, float h)
    {
        float half = SwapArrows.Stroke(h) / 2;
        foreach (SwapArrow a in SwapArrows.In(w, h))
        {
            foreach (ArrowPoint p in new[] { a.Tail, a.Neck, a.Tip, a.HeadUp, a.HeadDown })
            {
                Assert.InRange(p.X, half, w - half);
                Assert.InRange(p.Y, 0, h);
            }
            Assert.True(a.HeadUp.Y < a.Tip.Y && a.HeadDown.Y > a.Tip.Y); // a head, not a flat line
        }
        // The two shafts don't touch, and the heads sit at opposite ends.
        SwapArrow[] two = SwapArrows.In(w, h).ToArray();
        Assert.True(two[0].Tail.Y + SwapArrows.Stroke(h) < two[1].Tail.Y);
        Assert.True(two[1].HeadUp.X < two[0].HeadUp.X);
    }

    [Theory]
    [InlineData(0f, 18f)]
    [InlineData(22f, 0f)]
    [InlineData(-1f, 10f)]
    public void No_box_no_arrows(float w, float h) => Assert.Empty(SwapArrows.In(w, h));
}
