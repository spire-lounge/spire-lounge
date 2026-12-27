using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using SpireLounge.Core.Chat;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#214: the open chat window dragged with the mouse: its place, the drag itself, and the presses kept from a run.</summary>
public class ChatSpotTests
{
    // The game's own screens in game units (NGame): 16:9, 16:10 (Steam Deck), 21:9 and 4:3; a wider or a taller one has bars.
    public static readonly (float W, float H)[] Screens = { (1920, 1080), (1920, 1200), (2580, 1080), (1680, 1260) };

    public static IEnumerable<ChatSettings> Sizes() =>
        from width in Enum.GetValues<ChatWidth>()
        from lines in ChatSettings.LineChoices
        from font in ChatSettings.FontSizeChoices
        select new ChatSettings { Width = width, Lines = lines, FontSize = font };

    private static readonly ChatSpot[] Spots = { new(0, 0), new(1, 1), new(0, 1), new(1, 0), new(0.5, 0.5), new(0.3333, 0.8), new(0.9999, 0.0001) };

    // ── the place ──

    [Fact]
    public void TheListAndTheEmoji_AreOnTheScreen_WhereverTheWindowIs()
    {
        // #215: six people in the "@" list, and every emoji with a row of recent ones; by the text field, never on it.
        (float W, float H, bool AtRight)[] popups = { (380, 280, false), (464, 417, true) };
        foreach (ChatContext context in Enum.GetValues<ChatContext>())
        foreach (ChatSettings s in Sizes())
        foreach (ChatSpot spot in Spots)
        foreach ((float w, float h) in Screens)
        {
            s.SetSpot(context, spot);
            ScreenBox window = ChatLayout.Place(s, context).Window.On(w, h);
            var field = new ScreenBox(window.X1 + ChatLayout.Padding, window.Y2 - ChatLayout.Padding - ChatLayout.InputHeight + 8, window.X2 - ChatLayout.Padding, window.Y2 - ChatLayout.Padding);
            foreach ((float pw, float ph, bool atRight) in popups)
            {
                ScreenBox at = ChatPopupPlace.Place(field, pw, ph, w, h, atRight);
                string where = $"{context} {s.Width} {s.Lines} {spot} on {w}x{h}: {at} by {field}";
                Assert.True(at.X1 >= 0 && at.Y1 >= 0 && at.X2 <= w && at.Y2 <= h, where);
                Assert.True(Math.Abs(at.X2 - at.X1 - pw) < 0.1 && Math.Abs(at.Y2 - at.Y1 - ph) < 0.1, where);
                Assert.False(at.Overlaps(field), where);
            }
        }
    }

    [Fact]
    public void Window_IsWhollyOnTheScreen_WhateverItsSizeAndTheScreen()
    {
        foreach (ChatContext context in Enum.GetValues<ChatContext>())
        foreach (ChatSettings s in Sizes())
        foreach (ChatSpot spot in Spots)
        {
            s.SetSpot(context, spot);
            ChatRect window = ChatLayout.Place(s, context).Window;
            foreach ((float w, float h) in Screens)
            {
                ScreenBox at = window.On(w, h);
                Assert.True(at.X1 >= -0.1f && at.Y1 >= -0.1f && at.X2 <= w + 0.1f && at.Y2 <= h + 0.1f, $"{context} {s.Width} {s.Lines} {spot} on {w}x{h}: {at}");
            }
        }
    }

    [Theory]
    [InlineData(-300, -50, 0, 0)]           // past the left and the top edge
    [InlineData(5000, 5000, 1, 1)]          // past the right and the bottom one
    [InlineData(670, 330, 0.5, 0.5)]        // (1920 - 580) / 2, (1080 - 420) / 2
    [InlineData(float.NaN, float.PositiveInfinity, 0, 0)]
    public void At_StopsAtTheEdges(float left, float top, double x, double y) =>
        Assert.Equal(new ChatSpot(x, y), ChatSpot.At(left, top, 580, 420, 1920, 1080));

    [Fact]
    public void At_AWindowAsBigAsTheScreen_StaysAtTheCorner() =>
        Assert.Equal(new ChatSpot(0, 0), ChatSpot.At(50, 50, 1920, 1200, 1920, 1080));

    [Fact]
    public void SavedAndReadBack_TheWindowIsWhereItWasDropped()
    {
        foreach ((float w, float h) in Screens)
        foreach ((float left, float top) in new[] { (0f, 0f), (123.4f, 456.7f), (900.5f, 11.25f), (w - 580, h - 420) })
        {
            ChatSpot? saved = ChatSpot.Parse(ChatSpot.At(left, top, 580, 420, w, h).ToString());
            ScreenBox at = saved!.Value.Rect(580, 420).On(w, h);
            Assert.InRange(at.X1, left - 0.3f, left + 0.3f);
            Assert.InRange(at.Y1, top - 0.3f, top + 0.3f);
        }
    }

    [Fact]
    public void AtAnEdge_ItStaysThere_WhenTheScreenOrTheWindowChanges()
    {
        var s = new ChatSettings { Width = ChatWidth.Narrow };
        s.SetSpot(ChatContext.Run, new ChatSpot(1, 1));
        foreach (ChatWidth width in Enum.GetValues<ChatWidth>())
        foreach ((float w, float h) in Screens)
        {
            s.Width = width;
            ScreenBox at = ChatLayout.Place(s, ChatContext.Run).Window.On(w, h);
            Assert.Equal((w, h), (MathF.Round(at.X2, 1), MathF.Round(at.Y2, 1)));
        }
    }

    [Fact]
    public void OnlyTheWindowMoves_InItsUsualSize_OnThatScreenAlone()
    {
        var plain = new ChatSettings();
        var moved = new ChatSettings();
        moved.SetSpot(ChatContext.Lobby, new ChatSpot(0.25, 0.75));
        foreach (LobbyScreenKind kind in Enum.GetValues<LobbyScreenKind>())
        {
            ChatPlacement was = ChatLayout.Place(plain, ChatContext.Lobby, kind), now = ChatLayout.Place(moved, ChatContext.Lobby, kind);
            Assert.Equal((was.Button, was.Preview, was.PreviewAbove), (now.Button, now.Preview, now.PreviewAbove));
            Assert.Equal((was.Window.Width, was.Window.Height), (now.Window.Width, now.Window.Height));
            Assert.NotEqual(was.Window, now.Window);
        }
        Assert.Equal(ChatLayout.Place(plain, ChatContext.Lounge), ChatLayout.Place(moved, ChatContext.Lounge));
        Assert.Equal(ChatLayout.Place(plain, ChatContext.Run), ChatLayout.Place(moved, ChatContext.Run));
    }

    // ── what is saved ──

    [Theory]
    [InlineData("0.25 1", "0.25 1")]
    [InlineData("0 0", "0 0")]
    [InlineData("0.123456 0.5", "0.1235 0.5")]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("0.5", null)]
    [InlineData("0.5 0.5 0.5", null)]
    [InlineData("0,5 0,5", null)]
    [InlineData("NaN 0.5", null)]
    [InlineData("-0.1 0.5", null)]
    [InlineData("0.5 1.01", null)]
    [InlineData("1e3 0", null)]
    [InlineData("left top", null)]
    [InlineData(" 0.5 0.5", null)]
    public void ABadSavedPlace_IsTheUsualPlace(string? saved, string? kept)
    {
        ChatSettings s = ChatSettings.Normalized(new ChatSettings { LoungeSpot = saved, LobbySpot = saved, RunSpot = saved });
        Assert.Equal((kept, kept, kept), (s.LoungeSpot, s.LobbySpot, s.RunSpot));
        Assert.Equal(kept != null, s.Moved);
        if (kept == null) Assert.Equal(ChatLayout.Place(new ChatSettings(), ChatContext.Run), ChatLayout.Place(s, ChatContext.Run));
    }

    [Fact]
    public void Settings_KeepThePlaces_AndAFileWithoutThemHasNone()
    {
        var s = new ChatSettings();
        Assert.False(s.Moved);
        s.SetSpot(ChatContext.Lounge, new ChatSpot(0.1, 0.2));
        s.SetSpot(ChatContext.Lobby, new ChatSpot(0.3, 0.4));
        s.SetSpot(ChatContext.Run, new ChatSpot(0.5, 0.6));
        string json = JsonSerializer.Serialize(s);
        ChatSettings back = ChatSettings.Normalized(JsonSerializer.Deserialize<ChatSettings>(json)).Copy();
        Assert.Equal(new ChatSpot(0.1, 0.2), back.SpotOn(ChatContext.Lounge));
        Assert.Equal(new ChatSpot(0.3, 0.4), back.SpotOn(ChatContext.Lobby));
        Assert.Equal(new ChatSpot(0.5, 0.6), back.SpotOn(ChatContext.Run));
        Assert.DoesNotContain("Moved", json);

        back.ClearSpots();
        Assert.False(back.Moved);
        Assert.Null(back.SpotOn(ChatContext.Lounge));
        Assert.False(ChatSettings.Normalized(JsonSerializer.Deserialize<ChatSettings>("{\"Corner\":1}")).Moved);
    }

    // ── the Lounge's windows (#85) ──

    [Fact]
    public void ListAndDetail_NeverFoldAMovedWindow()
    {
        var s = new ChatSettings();
        foreach (ChatSpot spot in Spots)
        foreach ((float w, float h) in Screens)
        {
            s.SetSpot(ChatContext.Lounge, spot);
            Assert.True(ChatLayout.LoungeWindowFits(s, LoungeView.List, w, h));
            Assert.True(ChatLayout.LoungeWindowFits(s, LoungeView.Detail, w, h));
        }
    }

    [Fact]
    public void OtherLoungeWindows_FoldIt_OnlyWhenItLiesOnThem()
    {
        // The code entry is a narrow panel in the middle; the back button is at the left edge.
        ChatSettings At(double x, double y)
        {
            var s = new ChatSettings { Width = ChatWidth.Narrow };
            s.SetSpot(ChatContext.Lounge, new ChatSpot(x, y));
            return s;
        }
        Assert.True(ChatLayout.LoungeWindowFits(At(1, 0.5), LoungeView.CodeEntry));
        Assert.False(ChatLayout.LoungeWindowFits(At(0.5, 0.5), LoungeView.CodeEntry));
        Assert.False(ChatLayout.LoungeWindowFits(At(0, 0.8), LoungeView.CodeEntry)); // on the back button
        // On a very wide screen the panels stay in the middle and the back button at the edge: the same share is beside both.
        Assert.False(ChatLayout.LoungeWindowFits(At(0.15, 0.8), LoungeView.CodeEntry));
        Assert.True(ChatLayout.LoungeWindowFits(At(0.15, 0.8), LoungeView.CodeEntry, 2580, 1080));
    }

    [Fact]
    public void OnATallerScreen_TheBackButtonAndTheButtonRow_AreAtItsBottom()
    {
        // 1920 x 1200: the back button is at y 830..1000 (710..880 on 1080), [Find] [Close] at 1033..1111, the panel 60 lower.
        IReadOnlyList<ScreenBox> controls = ChatScreens.LoungeControls(LoungeView.CodeEntry, 1920, 1200);
        Assert.Equal(new[] { new ScreenBox(0, 830, 215, 1000), new ScreenBox(520, 210, 1400, 960), new ScreenBox(625, 1033, 1295, 1111) }, controls);

        // A small window in the bottom-left corner (y 942..1200) lies on the back button there; right above it (562..820), it doesn't.
        var s = new ChatSettings { Width = ChatWidth.Narrow, Lines = 4 };
        s.SetSpot(ChatContext.Lounge, new ChatSpot(0, 1));
        Assert.Equal(942, ChatLayout.Place(s, ChatContext.Lounge).Window.On(1920, 1200).Y1);
        Assert.False(ChatLayout.LoungeWindowFits(s, LoungeView.CodeEntry, 1920, 1200));
        s.SetSpot(ChatContext.Lounge, new ChatSpot(0, 562 / 942.0));
        Assert.True(ChatLayout.LoungeWindowFits(s, LoungeView.CodeEntry, 1920, 1200));
        Assert.False(ChatLayout.LoungeWindowFits(s, LoungeView.CodeEntry));
    }

    [Fact]
    public void OnATallerScreen_AWindowAtTheTop_LiesOnTheRoomSetup()
    {
        // 1920 x 1200: [Host a Room]'s panel is at y 230..966 (RoomSetupPanel: 170..906 on 1080), a small window at 0..258.
        var s = new ChatSettings { Width = ChatWidth.Narrow, Lines = 4 };
        foreach (double x in new[] { 0.15, 0.5, 0.85 })
        {
            s.SetSpot(ChatContext.Lounge, new ChatSpot(x, 0));
            Assert.Equal(258, ChatLayout.Place(s, ChatContext.Lounge).Window.On(1920, 1200).Y2);
            Assert.False(ChatLayout.LoungeWindowFits(s, LoungeView.Setup, 1920, 1200));
        }
    }

    [Fact]
    public void AWindowInItsUsualPlace_FitsAsBefore_OnEveryScreen()
    {
        foreach (ChatSettings s in Sizes())
        foreach (LoungeView view in Enum.GetValues<LoungeView>())
        foreach ((float w, float h) in Screens)
        {
            Assert.Equal(ChatLayout.LoungeWindowFits(s, view), ChatLayout.LoungeWindowFits(s, view, w, h));
        }
    }

    // ── the room detail's table (#96) ──

    private const float TableHalf = 760 - 36; // RoomDetail: the panel is -760..760 around the middle, its margin 36

    [Fact]
    public void Table_BesideTheUsualWindow_IsAsBefore()
    {
        foreach (ChatSettings s in Sizes())
        foreach ((float w, float h) in Screens)
        {
            float left = w / 2 - TableHalf, right = w / 2 + TableHalf;
            ScreenBox window = ChatLayout.Place(s, ChatContext.Lounge).Window.On(w, h);
            int before = window.X1 < right ? (int)Math.Ceiling(Math.Min(right - window.X1 + 12, right - left - 720)) : 0;
            Assert.Equal((0, Math.Max(0, before)), TableBesideChat.Reserve(left, right, window.X1, window.X2));
        }
    }

    [Theory]
    [InlineData(1200, 1640, 0, 496)]  // at the right
    [InlineData(300, 740, 516, 0)]    // at the left
    [InlineData(740, 1180, 0, 0)]     // in the middle: no side with 720 left, it lies over the table
    [InlineData(0, 230, 0, 0)]        // beside the table
    [InlineData(1690, 1900, 0, 0)]
    public void Table_MakesRoom_OnTheSideOfTheWindow(float windowLeft, float windowRight, int left, int right) =>
        Assert.Equal((left, right), TableBesideChat.Reserve(236, 1684, windowLeft, windowRight));

    // ── the drag ──

    [Fact]
    public void AClick_DoesNotMoveTheWindow()
    {
        var d = new ChatDrag();
        d.Press(100, 100, 40, 60);
        Assert.True(d.Held);
        Assert.Null(d.Move(103, 104)); // 5 away
        Assert.False(d.End());
        Assert.False(d.Held);
        Assert.Null(d.Move(300, 300)); // the button is up
    }

    [Fact]
    public void ADrag_KeepsTheGrabbedPointUnderTheMouse()
    {
        var d = new ChatDrag();
        d.Press(100, 100, 40, 60);
        Assert.Equal((46f, 60f), d.Move(106, 100));
        Assert.True(d.Moving);
        Assert.Equal((41f, 60f), d.Move(101, 100)); // back near the start: still the same drag
        Assert.Equal((-160f, 960f), d.Move(-100, 1000)); // ChatSpot.At keeps it on the screen
        Assert.True(d.End());
        Assert.False(d.End()); // told once
    }

    [Fact]
    public void ANewPress_StartsOver()
    {
        var d = new ChatDrag();
        d.Press(0, 0, 0, 0);
        d.Move(50, 50);
        d.Press(500, 500, 10, 10);
        Assert.Null(d.Move(502, 502));
        Assert.False(d.End());
    }

    // ── what a run's card play, targeting and map pencil don't get ──

    [Fact]
    public void APressInsideTheChat_IsKeptToItsRelease()
    {
        var h = new ChatMouseHold();
        Assert.False(h.Motion(1, leftDown: false));
        Assert.True(h.Button(2, pressed: true, insideChat: true));
        Assert.True(h.Motion(3, leftDown: true));
        Assert.True(h.Button(4, pressed: false, insideChat: false)); // released outside the window: still its own
        Assert.False(h.Motion(5, leftDown: false));
        Assert.False(h.Button(6, pressed: true, insideChat: false));
    }

    [Fact]
    public void APressOutside_IsTheGames_AlsoOverTheChatAndReleasedOnIt()
    {
        // A card dragged from the hand over the chat window and let go there: nothing of it is kept.
        var h = new ChatMouseHold();
        Assert.False(h.Button(1, pressed: true, insideChat: false));
        for (ulong id = 2; id < 20; id++) Assert.False(h.Motion(id, leftDown: true));
        Assert.False(h.Button(20, pressed: false, insideChat: true));
        Assert.False(h.Held);
    }

    [Fact]
    public void EveryNodeThatAsksAboutAnEvent_GetsTheSameAnswer()
    {
        var h = new ChatMouseHold();
        for (int asks = 0; asks < 3; asks++) Assert.True(h.Button(1, pressed: true, insideChat: true));
        for (int asks = 0; asks < 3; asks++) Assert.True(h.Motion(2, leftDown: true));
        for (int asks = 0; asks < 3; asks++) Assert.True(h.Button(3, pressed: false, insideChat: true)); // the first ends the hold
        for (int asks = 0; asks < 3; asks++) Assert.False(h.Button(4, pressed: false, insideChat: true));
    }

    [Fact]
    public void TheHoldEnds_WithAMoveThatHasTheButtonUp_AndWithTheNextPress()
    {
        var h = new ChatMouseHold();
        Assert.True(h.Button(1, pressed: true, insideChat: true));
        Assert.False(h.Motion(2, leftDown: false));
        Assert.False(h.Held);
        Assert.False(h.Motion(3, leftDown: true)); // a press the chat never saw
        // Another window came in front with the button down: Godot sends no release here and counts it as down on.
        Assert.True(h.Button(4, pressed: true, insideChat: true));
        Assert.True(h.Motion(7, leftDown: true));
        Assert.False(h.Button(5, pressed: true, insideChat: false)); // the next press starts over
        Assert.False(h.Motion(6, leftDown: true));
    }
}
