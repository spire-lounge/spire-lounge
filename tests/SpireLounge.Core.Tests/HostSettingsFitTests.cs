using System;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#117, #170: the hosting settings show whole when they fit the window, else scroll and end at a whole line.</summary>
public class HostSettingsFitTests
{
    private static readonly float[] Bottoms = { 64, 136, 208, 280, 352, 424, 490 };

    [Fact]
    public void Settings_that_fit_are_shown_whole()
    {
        Assert.Equal(526, HostSettingsFit.Height(room: 700, content: 526, Bottoms)); // never padded either
        Assert.Equal(700, HostSettingsFit.Height(room: 700, content: 700, Bottoms)); // exactly full is not cut
    }

    [Fact]
    public void Settings_that_dont_fit_end_at_a_whole_line()
    {
        Assert.Equal(424, HostSettingsFit.Height(room: 470, content: 490, Bottoms));
    }

    [Fact]
    public void A_taller_window_shows_more_lines()
    {
        Assert.Equal(352, HostSettingsFit.Height(room: 360, content: 490, Bottoms));
        Assert.Equal(490, HostSettingsFit.Height(room: 360 + 120 + 10, content: 490, Bottoms)); // 16:10
    }

    [Fact]
    public void Unmeasured_is_zero_not_negative()
    {
        Assert.Equal(0, HostSettingsFit.Height(room: -5, content: -1, Array.Empty<float>()));
    }

    // #115 (test-042 run 2, Mac 05): a scrolling settings box ends at a whole line.
    [Fact]
    public void WholeLines_EndsAtTheLastLineThatFits()
    {
        Assert.Equal(424, HostSettingsFit.WholeLines(470, Bottoms));
        Assert.Equal(424, HostSettingsFit.WholeLines(424.3f, Bottoms)); // rounding: still that line
        Assert.Equal(64, HostSettingsFit.WholeLines(100, Bottoms));
    }

    [Fact]
    public void WholeLines_NoLineInside_OrNoLines_KeepsTheHeight()
    {
        Assert.Equal(40, HostSettingsFit.WholeLines(40, new float[] { 64, 136 }));
        Assert.Equal(300, HostSettingsFit.WholeLines(300, Array.Empty<float>()));
        Assert.Equal(300, HostSettingsFit.WholeLines(300, new float[] { 0, -5 })); // before the first layout
    }
}
