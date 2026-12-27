using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core.Chat;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#199: the wait's marker and notice stay off the game's words and buttons, on every screen and in a run.</summary>
public class WaitLayoutTests
{
    private static readonly WaitScreen[] AllScreens = System.Enum.GetValues<WaitScreen>();

    private static void OnScreen(string what, ScreenBox b) =>
        Assert.True(b.X1 >= 0 && b.Y1 >= 0 && b.X2 <= ChatLayout.ScreenWidth && b.Y2 <= ChatLayout.ScreenHeight, $"{what} {b} is off screen");

    [Fact]
    public void MarkerAndNotice_CoverNothing_OnEveryKnownScreen()
    {
        foreach ((string screen, IReadOnlyList<ScreenBox> controls) in WaitScreens.Controls)
        foreach (bool chat in new[] { false, true })
        {
            WaitScreen kind = WaitScreens.Of(screen);
            var parts = new List<(string, ScreenBox)> { ("notice", WaitLayout.Notice(kind).OnScreen) };
            if (WaitLayout.Marker(kind, chat) is { } marker) parts.Add(("marker", marker.OnScreen));
            foreach ((string part, ScreenBox box) in parts)
            {
                OnScreen($"{screen}: {part}", box);
                foreach (ScreenBox control in controls)
                    Assert.False(box.Overlaps(control), $"{screen}: {part} {box} covers {control}");
            }
        }
    }

    /// <summary>The marker shows in the Lounge too (its ✕ is the way to stop), the notice also while a panel is open.</summary>
    [Fact]
    public void MarkerAndNotice_CoverNoControl_OnAnyLoungeWindow_NorTheFoldedChat()
    {
        ScreenBox marker = WaitLayout.Marker(WaitScreen.Menu, chatShown: true)!.Value.OnScreen;
        ScreenBox notice = WaitLayout.Notice(WaitScreen.Menu).OnScreen;
        ChatPlacement chat = ChatLayout.Place(new ChatSettings { PreviewLines = 5, FontSize = 30 }, ChatContext.Lounge);
        foreach (LoungeView view in System.Enum.GetValues<LoungeView>())
        foreach (ScreenBox control in ChatScreens.LoungeControls(view))
        {
            Assert.False(marker.Overlaps(control), $"{view}: marker {marker} covers {control}");
            Assert.False(notice.Overlaps(control), $"{view}: notice {notice} covers {control}");
        }
        foreach (ChatRect part in new[] { chat.Button, chat.Preview, chat.Window })
        {
            Assert.False(marker.Overlaps(part.OnScreen));
            Assert.False(notice.Overlaps(part.OnScreen));
        }
    }

    /// <summary>In a waiting room the folded chat has the bottom-left corner (Dread: the bottom-right one): no marker while it shows.</summary>
    [Fact]
    public void InAWaitingRoom_TheChatKeepsItsPlace()
    {
        foreach (WaitScreen s in new[] { WaitScreen.Lobby, WaitScreen.Blitz, WaitScreen.Dread })
        {
            Assert.Null(WaitLayout.Marker(s, chatShown: true));
            Assert.NotNull(WaitLayout.Marker(s, chatShown: false));
        }
        // Why: without the rule they would lie on each other.
        ScreenBox usual = ChatLayout.Place(new ChatSettings(), ChatContext.Lobby).Button.OnScreen;
        Assert.True(WaitLayout.Marker(WaitScreen.Lobby, false)!.Value.OnScreen.Overlaps(usual));
        ScreenBox dread = ChatLayout.Place(new ChatSettings(), ChatContext.Lobby, LobbyScreenKind.Dread).Button.OnScreen;
        Assert.True(WaitLayout.Marker(WaitScreen.Dread, false)!.Value.OnScreen.Overlaps(dread));
    }

    /// <summary>The card library and the bestiary have their own buttons in the marker's corner: no marker there, and no other free corner.</summary>
    [Fact]
    public void WhereTheGameHasTheCorner_NoMarker()
    {
        foreach (string screen in new[] { "NCardLibrary", "NBestiary" })
        {
            foreach (bool chat in new[] { false, true }) Assert.Null(WaitLayout.Marker(WaitScreens.Of(screen), chat));
            ScreenBox left = WaitLayout.Marker(WaitScreen.Menu, false)!.Value.OnScreen;
            Assert.Contains(WaitScreens.Controls[screen], left.Overlaps);
            ScreenBox right = WaitLayout.Marker(WaitScreen.Dread, false)!.Value.OnScreen;
            Assert.Contains(WaitScreens.Controls[screen], right.Overlaps);
        }
    }

    [Fact]
    public void MarkerAndNotice_NeverMeet()
    {
        foreach (WaitScreen s in AllScreens)
        foreach (bool chat in new[] { false, true })
            if (WaitLayout.Marker(s, chat) is { } marker)
                Assert.False(marker.OnScreen.Overlaps(WaitLayout.Notice(s).OnScreen), s.ToString());
    }

    [Fact]
    public void AnUnknownScreen_AndTheMainMenu_UseTheUsualPlaces()
    {
        Assert.Equal(WaitScreen.Menu, WaitScreens.Of(null));
        Assert.Equal(WaitScreen.Menu, WaitScreens.Of("NSomethingNew"));
        Assert.Equal(WaitScreen.Menu, WaitScreens.Of("NLoungeSubmenu"));
        // Every screen with a rule of its own is one the table knows.
        foreach (WaitScreen s in AllScreens.Where(s => s != WaitScreen.Menu))
            Assert.Contains(WaitScreens.Controls.Keys, k => WaitScreens.Of(k) == s);
    }

    // ── the line in the menus' notice ──

    private static float FullWidth(string text, int size = 20) => (float)System.Math.Ceiling(HintFit.Width(text, size)) + 6; // with the outline

    private static float Marks(params string[] marks) => marks.Sum(m => 14 + FullWidth(m));

    private static NoticeWidths Share(string title, string mode, string facts, float marks) =>
        WaitLayout.ShareNotice(FullWidth(title, 24), FullWidth(mode), Dot, FullWidth(facts), marks);

    private static readonly float Dot = FullWidth("  ·  ");
    private const string LongTitle = "Slow and steady, any character, no hurry"; // 40 letters: the longest a room can have

    private static float Total(NoticeWidths w, float marks) => w.Title + w.Mode + (w.Mode > 0 ? Dot : 0) + w.Facts + marks;

    [Fact]
    public void ANoticeThatFits_IsWrittenOut()
    {
        NoticeWidths w = Share("Climb", "Standard", "A5  ·  2/4", 0);
        Assert.Equal(new NoticeWidths(FullWidth("Climb", 24), FullWidth("Standard"), FullWidth("A5  ·  2/4")), w);
        Assert.True(w.Title < WaitLayout.TitleLeast); // a short title asks for no more than itself
        Assert.True(Total(w, 0) < WaitLayout.NoticeRoom);
    }

    /// <summary>The two languages the notice is longest in, two more long ones, and two in full-width letters.</summary>
    [Theory]
    [InlineData("Нестандартная", "{0} (продолжение)", "Моды: {0}")]
    [InlineData("Tryb Dowolny", "{0} (kontynuacja)", "Mody: {0}")]
    [InlineData("Personnalisée", "{0} (reprise)", "Mods : {0}")]
    [InlineData("Personalizzata", "{0} (ripresa)", "Mod: {0}")]
    [InlineData("커스텀", "{0} (이어하기)", "모드 {0}개")]
    [InlineData("カスタム", "{0}（続きから）", "MOD {0}件")]
    public void ALongNotice_KeepsTheTitle_ThePlayers_AndTheMarks(string custom, string loaded, string mods)
    {
        foreach (string mode in new[] { custom, string.Format(loaded, custom), string.Format(loaded, custom + " · " + custom) })
        foreach (string facts in new[] { "A10  ·  3/4", "A10  ·  3/4  ·  +1", "A10  ·  3/4  ·  +12" })
        foreach (string[] marks in new[] { new string[0], new[] { string.Format(mods, 3) }, new[] { "240 ms" }, new[] { string.Format(mods, 12), "240 ms" } })
        {
            float marked = Marks(marks);
            NoticeWidths w = Share(LongTitle, mode, facts, marked);
            string what = $"{mode} | {facts} | {string.Join(" | ", marks)}: {w}";
            Assert.Equal(WaitLayout.TitleLeast, w.Title);
            Assert.True(Total(w, marked) <= WaitLayout.NoticeRoom, what);
            Assert.True(w.Mode == 0 || w.Facts == FullWidth(facts), what); // the mode's name goes first
            Assert.True(w.Facts >= FullWidth("A10  ·  3/4", 14), what); // the smallest letters before the "…"
        }
    }

    [Fact]
    public void TheModesName_IsCut_ThenGone_NeverAFewPixelsOfIt()
    {
        const float title = 500, mode = 150, dot = 30, facts = 100;
        float free = WaitLayout.NoticeRoom - WaitLayout.TitleLeast;
        float whole = free - mode - dot - facts;
        Assert.Equal(new NoticeWidths(220, mode, facts), WaitLayout.ShareNotice(title, mode, dot, facts, whole));
        Assert.Equal(new NoticeWidths(220, mode - 1, facts), WaitLayout.ShareNotice(title, mode, dot, facts, whole + 1));
        float least = whole + mode - WaitLayout.ModeLeast;
        Assert.Equal(new NoticeWidths(220, WaitLayout.ModeLeast, facts), WaitLayout.ShareNotice(title, mode, dot, facts, least));
        Assert.Equal(new NoticeWidths(220, 0, facts), WaitLayout.ShareNotice(title, mode, dot, facts, least + 1)); // and its place is free again
        Assert.Equal(new NoticeWidths(220, 0, facts - 1), WaitLayout.ShareNotice(title, mode, dot, facts, free - facts + 1));
        Assert.Equal(new NoticeWidths(220, 0, 0), WaitLayout.ShareNotice(title, mode, dot, facts, 5000));
        // A name shorter than that least is shown when it fits.
        Assert.Equal(new NoticeWidths(220, 30, facts), WaitLayout.ShareNotice(title, 30, dot, facts, 0));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(160)]
    [InlineData(228)] // two rows of relics
    [InlineData(296)] // three
    [InlineData(5000)]
    [InlineData(float.NaN)]
    public void InARun_UnderTheRelicBar_OffEveryControl(float relicBottom)
    {
        foreach (ChatRect r in new[] { WaitLayout.RunNotice(relicBottom), WaitLayout.RunMarker(relicBottom) })
        {
            OnScreen("run", r.OnScreen);
            if (relicBottom is >= 100 and < 600) Assert.True(r.OnScreen.Y1 >= relicBottom);
            foreach (ScreenBox control in WaitScreens.Run)
                Assert.False(r.OnScreen.Overlaps(control), $"{r.OnScreen} covers {control}");
        }
    }
}
