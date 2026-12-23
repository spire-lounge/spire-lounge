using SpireLounge.Core;
using SpireLounge.Core.Chat;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#172: where the seat bar sits — the usual rooms as before (#122), the beta's Blitz room under its title.</summary>
public class SeatBarLayoutTests
{
    [Fact]
    public void Usual_RoomsKeepTheirPlaces()
    {
        Assert.Equal(new ScreenBox(600, 8, 1320, 84), SeatBarLayout.Place(SeatBarScreen.Usual, host: false));
        Assert.Equal(new ScreenBox(600, 90, 1320, 146), SeatBarLayout.Place(SeatBarScreen.Usual, host: true));
        Assert.Equal(60, SeatBarLayout.Cell(host: false));
        Assert.Equal(44, SeatBarLayout.Cell(host: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Blitz_UnderTheTitle_ClearOfItsGlyphs(bool host)
    {
        ScreenBox bar = SeatBarLayout.Place(SeatBarScreen.Blitz, host);
        Assert.Equal(SeatBarLayout.Width, bar.X2 - bar.X1);
        for (float x = bar.X1; x <= bar.X2; x += 10)
        {
            Assert.True(SeatBarLayout.BlitzTitleGlyphsBottom(x) + 8 <= bar.Y1, $"title glyphs reach y {SeatBarLayout.BlitzTitleGlyphsBottom(x)} at x {x}, bar from {bar.Y1}");
        }
        // The usual places lie on the title: what #172 fixed.
        ScreenBox usual = SeatBarLayout.Place(SeatBarScreen.Usual, host);
        float left = SeatBarLayout.BlitzTitleGlyphs.Left;
        Assert.True(usual.X1 <= left && SeatBarLayout.BlitzTitleGlyphsBottom(left) > usual.Y1);
    }

    /// <summary>Blitz's own controls (blitz_screen.tscn) and the chat's folded button, preview and open window.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Blitz_ClearOfTheScreensControlsAndTheChat(bool host)
    {
        ScreenBox bar = SeatBarLayout.Place(SeatBarScreen.Blitz, host);
        ScreenBox grown = bar with { Y2 = bar.Y2 + SeatBarLayout.AnswerHeight }; // while a swap is asked
        foreach (ScreenBox control in ChatScreens.Lobby["Blitz"])
        {
            Assert.False(grown.Overlaps(control), $"bar {grown} covers {control}");
        }
        // The host's [Hosting Settings] bar at its widest (HostPanel, x 600–1480 · y 8–84).
        Assert.False(bar.Overlaps(HostBarLayout.Place(HostBarLayout.MaxWidth)));

        foreach (ChatWidth width in new[] { ChatWidth.Narrow, ChatWidth.Medium })
        foreach (int lines in ChatSettings.LineChoices)
        foreach (int size in ChatSettings.FontSizeChoices)
        {
            ChatPlacement p = ChatLayout.Place(new ChatSettings { Width = width, Lines = lines, FontSize = size }, ChatContext.Lobby);
            foreach (ChatRect r in new[] { p.Button, p.Window, p.Preview })
            {
                Assert.False(!r.OnScreen.IsEmpty && grown.Overlaps(r.OnScreen), $"chat {r.OnScreen} ({width} {lines}x{size}) covers the bar {grown}");
            }
        }
    }
}
