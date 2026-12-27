using System;
using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core.Chat;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>Who a chat line names (#64, #215).</summary>
public class ChatNamesTests
{
    [Theory]
    [InlineData("hey Moonfox, ready?", "moonfox")]
    [InlineData("달토끼 준비됐어요?", "달토끼")]
    [InlineData("@Ann hi", "Ann")]
    [InlineData("hi @ann", "Ann")]
    [InlineData("Ann", "Ann")]
    [InlineData("Ann, go", "Ann")]
    [InlineData("(Ann)", "Ann")]
    [InlineData("channel for Ann", "Ann")]           // the second place counts too
    [InlineData("Ann님 안녕하세요", "Ann")]             // an ending right after the name
    [InlineData("안녕Ann", "Ann")]
    [InlineData("호랑님 가요", "호랑")]
    [InlineData("민수야", "민수")]
    [InlineData("さくらさん", "さくら")]
    [InlineData("สมชายครับ", "สมชาย")]
    [InlineData("＠Ann hi", "Ann")]                   // the full-width sign
    [InlineData("@x_X Pro! X_x go", "x_X Pro! X_x")] // signs and spaces in a name
    [InlineData("gg [ACE] *Bob*!", "[ACE] *Bob*")]
    [InlineData("@Ann🔥 hi", "Ann🔥")]
    [InlineData("Cafe\u0301 hi", "Café")]            // the accent apart
    [InlineData("ПРИВЕТ, Иван", "иван")]
    public void Names(string text, string me) => Assert.True(ChatNames.Mentions(text, me));

    [Theory]
    [InlineData("hello", "bob")]
    [InlineData("hello", null)]
    [InlineData("hello", "  ")]
    [InlineData("", "bob")]
    [InlineData("which channel?", "Ann")]
    [InlineData("planning", "Ann")]
    [InlineData("@Anna hi", "Ann")]
    [InlineData("@Ann2 hi", "Ann")]
    [InlineData("@Ann_ hi", "Ann")]
    [InlineData("Joanne", "Ann")]
    [InlineData("Иванов", "Иван")]
    [InlineData("write me@ann please", "Ann")] // a mail address
    [InlineData("a.b@Ann", "Ann")]
    public void DoesNotName(string text, string? me) => Assert.False(ChatNames.Mentions(text, me));

    [Theory]
    [InlineData("나는 준비됐어", "나", false)]
    [InlineData("@나 준비됐어?", "나", true)]
    [InlineData("왕을 잡자", "왕", false)]
    [InlineData("@왕 가자", "왕", true)]
    [InlineData("一起玩", "一", false)]
    [InlineData("@一 你好", "一", true)]
    [InlineData("ก็ได้", "ก", false)]
    [InlineData("a b c", "a", false)]
    [InlineData("@a hi", "a", true)]
    [InlineData("@all hi", "a", false)]
    [InlineData("🔥 nice", "🔥", false)]
    [InlineData("@🔥 nice", "🔥", true)]
    public void OneLetterName_OnlyAfterTheSign(string text, string me, bool named) => Assert.Equal(named, ChatNames.Mentions(text, me));

    [Theory]
    [InlineData("@Ann Lee hi", "Ann", false)]
    [InlineData("@Ann Lee hi", "Ann Lee", true)]
    [InlineData("@Ann hi", "Ann", true)]
    [InlineData("@Ann Lee and @Ann", "Ann", true)]
    [InlineData("@Ann Leeds", "Ann", true)]  // "Ann Lee" isn't there whole; the color says the same
    [InlineData("@Ann Leeds", "Ann Lee", false)]
    [InlineData("민수정 가자", "민수", false)]
    [InlineData("민수 가자", "민수", true)]
    public void TheLongestNameInTheRoomWins(string text, string me, bool named)
    {
        string[] room = { "Ann", "Ann Lee", "민수", "민수정", "Bob" };
        Assert.Equal(named, ChatNames.Mentions(text, me, () => room.Where(n => n != me)));
    }

    [Theory]
    [InlineData("@김민수 가자", "민수", false)]
    [InlineData("김민수 가자", "민수", false)]
    [InlineData("김민수님 @민수 가자", "민수", true)]
    [InlineData("@Ann Lee hi", "Lee", false)]
    [InlineData("Ann Lee, hi", "Lee", false)]
    [InlineData("@Lee hi", "Lee", true)]
    [InlineData("Joann Lee hi", "Lee", true)]         // no "Ann Lee" there: it would start inside a word
    [InlineData("@Mary Ann Smith hi", "Ann", false)]  // in the middle
    [InlineData("@Mary Ann hi", "Ann", true)]
    [InlineData("@Bo Lee Bo Li hi", "Bo", false)]     // twice in one name
    [InlineData("@Bo Lee Bo Li, Bo", "Bo", true)]
    [InlineData("@나나 가자", "나", false)]
    [InlineData("@kim hi", "kim", true)]              // "@kim" is somebody's name too, called "@@kim"
    [InlineData("@@kim hi", "kim", false)]
    [InlineData("@@kim hi", "@kim", true)]
    public void TheLongestNameWins_AlsoWithMineAtItsEndOrInside(string text, string me, bool named)
    {
        string[] room = { "민수", "김민수", "Lee", "Ann", "Ann Lee", "Mary Ann Smith", "Bo", "Bo Lee Bo Li", "나", "나나", "kim", "@kim" };
        Assert.Equal(named, ChatNames.Mentions(text, me, () => room.Where(n => n != me)));
    }

    [Fact]
    public void TheRoomIsAskedOnlyWhenMyNameIsThere()
    {
        int asked = 0;
        IEnumerable<string> Room()
        {
            asked++;
            return new[] { "Anna" };
        }
        Assert.False(ChatNames.Mentions("no names here", "Ann", Room));
        Assert.Equal(0, asked);
        Assert.True(ChatNames.Mentions("Ann Ann Ann", "Ann", Room));
        Assert.Equal(1, asked);
    }

    [Fact]
    public void BrokenLetters_NeverThrow()
    {
        foreach (string text in new[] { "\uD83D", "a\uD83D", "\uDE00Ann", "Ann\uD83D", "@\uDE00" })
        {
            ChatNames.Mentions(text, "Ann", () => new[] { "\uD83D", "Ann\uD83D" });
            ChatNames.Called(text, -1, new[] { "Ann", "\uDE00" });
        }
    }

    [Fact]
    public void Called_CountsNamesAfterTheSign()
    {
        string[] room = { "Ann", "Ann Lee", "Bob", "민수" };
        Assert.Equal(0, ChatNames.Called("Ann Bob 민수", -1, room));
        Assert.Equal(3, ChatNames.Called("@Ann @bob @민수님", -1, room));
        Assert.Equal(2, ChatNames.Called("@Bob @Bob", -1, room));
        Assert.Equal(1, ChatNames.Called("@Ann Lee", -1, room));
        Assert.Equal(0, ChatNames.Called("@Annabel me@home @", -1, room));
        Assert.Equal(1, ChatNames.Called("@Ann @Bob", 5, room));
        Assert.Equal(0, ChatNames.Called("me@Ann", -1, room));
        // A sign inside a name is a letter of it.
        string[] signs = { "@kim", "kim", "김@민", "민" };
        Assert.Equal(2, ChatNames.Called("@@kim @김@민", -1, signs));
        Assert.Equal(1, ChatNames.Called("@@kim @김@민", 0, signs));
    }

    // ───────────── whom a line calls: what is colored and pressed ─────────────

    private const ulong MeId = 1;

    private static readonly ChatPerson[] People =
    {
        new("Moonfox", MeId, Me: true), new("호랑이", 2), new("Ann", 3), new("Ann Lee", 4), new("[color=red]", 5), new("Twin", 6), new("Twin", 7), new("Café", 8), new("[url]", 9),
    };

    private static IReadOnlyList<NameSpan> Named(string text) => ChatNames.Named(text, () => People);

    private static string Parts(string text, IEnumerable<NameSpan> spans) => string.Join("|", spans.Select(s => text.Substring(s.Start, s.Length)));

    [Theory]
    [InlineData("@Moonfox 님", "@Moonfox")]
    [InlineData("@Moonfox님", "@Moonfox")]
    [InlineData("@moonfox님", "@moonfox")]
    [InlineData("@호랑이님 안녕", "@호랑이")]
    [InlineData("안녕 @Moonfox, 가자", "@Moonfox")]
    [InlineData("@Moonfox's", "@Moonfox")]
    [InlineData("@Moonfo", "")]
    [InlineData("@Moonfox2", "")]
    [InlineData("@Moonfox @호랑이님", "@Moonfox|@호랑이")]
    [InlineData("＠호랑이", "＠호랑이")]
    [InlineData("@Ann Lee", "@Ann Lee")]
    [InlineData("@Ann Leen", "@Ann")]
    [InlineData("me@Ann Ann", "")]
    [InlineData("👋@Ann👋", "@Ann")]
    [InlineData("@Ann@호랑이@하나", "@Ann")]     // right after a Latin letter: a mail address
    [InlineData("@호랑이@Ann", "@호랑이|@Ann")]
    [InlineData("@@Ann", "@Ann")]
    [InlineData("", "")]
    public void Named_FromTheSignToTheNamesEnd(string text, string parts) => Assert.Equal(parts, Parts(text, Named(text)));

    [Theory]
    [InlineData("[color=red]@Ann[/color]", "@Ann")]
    [InlineData("@[color=red] [url]x[/url]", "@[color=red]")]
    [InlineData("@[url]@Ann", "@[url]|@Ann")]
    [InlineData("[url=http://x]@Moonfox[/url]", "@Moonfox")]
    public void Named_ALineAndANameThatLookLikeMarkup_AreLetters(string text, string parts) => Assert.Equal(parts, Parts(text, Named(text)));

    [Fact]
    public void Named_KnowsWhoItIs()
    {
        IReadOnlyList<NameSpan> spans = Named("@moonfox @Ann @Twin");
        Assert.Equal(new NameSpan(0, 8, MeId, true), spans[0]);
        Assert.Equal(new NameSpan(9, 4, 3), spans[1]);
        Assert.Equal(new NameSpan(14, 5, 0), spans[2]); // two people: no menu to open, but both are called
        // Somebody took my name: the line calls me as well.
        Assert.Equal(new NameSpan(0, 8, 0, true), ChatNames.Named("@Moonfox", () => People.Append(new ChatPerson("Moonfox", 66))).Single());
    }

    [Fact]
    public void Named_AnAccentKeptApart_CountsAsItsLetter()
    {
        const string apart = "a\u0301 @Cafe\u0301님"; // as a Mac's text may hold it
        NameSpan span = Named(apart).Single();
        Assert.Equal("@Cafe\u0301", apart.Substring(span.Start, span.Length));
        Assert.Equal(8UL, span.Person);
        Assert.Equal("@Café", Parts("@Café", ChatNames.Named("@Café", () => new[] { new ChatPerson("Cafe\u0301") })));
    }

    [Fact]
    public void Named_AsksOnlyForASign_AndStopsInALineFullOfNames()
    {
        Assert.Empty(ChatNames.Named("hello Ann", () => throw new InvalidOperationException()));
        Assert.Empty(ChatNames.Named(null, () => throw new InvalidOperationException()));
        string full = string.Concat(Enumerable.Repeat("@Ann ", 14));
        Assert.Equal(ChatNames.MaxNamed, Named(full).Count);
        // I am colored wherever I am: the line is highlighted for it.
        IReadOnlyList<NameSpan> spans = Named(full + "@Moonfox @Ann");
        Assert.Equal(ChatNames.MaxNamed + 1, spans.Count);
        Assert.Equal(new NameSpan(full.Length, 8, MeId, true), spans[^1]);
        Assert.Empty(ChatNames.Named("@ @", () => new[] { new ChatPerson(""), new ChatPerson(" ") }));
    }

    [Fact]
    public void TheHighlight_AndTheColor_AgreeOnWhoIsCalled()
    {
        var random = new Random(215);
        string[] bits = { "@", "@", "Ann", "Ann Lee", "Lee", "김@민", "민", "민수정", "수정", "@kim", "kim", " ", "님", "2", "." };
        string[] names = { "Ann", "Ann Lee", "Lee", "김@민", "민", "민수정", "@kim", "kim" };
        for (int run = 0; run < 40000; run++)
        {
            string text = string.Concat(Enumerable.Range(0, random.Next(1, 7)).Select(_ => bits[random.Next(bits.Length)]));
            string me = names[random.Next(names.Length)];
            bool colored = ChatNames.Named(text, () => names.Select(n => new ChatPerson(n, 1, n == me))).Any(s => s.Me);
            bool named = ChatNames.Mentions(text, me, () => names.Where(n => n != me));
            Assert.True(!colored || named, $"\"{text}\" is colored for {me}, but doesn't count");
            // The other way round only a name without its "@" counts and has no color.
            bool bare = Enumerable.Range(0, text.Length).Any(i => string.CompareOrdinal(text, i, me, 0, me.Length) == 0 && (i == 0 || text[i - 1] != '@'));
            Assert.True(!named || colored || bare, $"\"{text}\" counts for {me}, but nothing is colored");
        }
        // A shorter name with the sign in it takes the sign away.
        Assert.False(ChatNames.Mentions("김@민수정", "민수정", () => new[] { "김@민" }));
        Assert.True(ChatNames.Mentions("김@민수정", "민수정"));
    }

    // ───────────── in the line as it is shown ─────────────

    [Fact]
    public void Moved_IntoTheLineAsItIsShown()
    {
        const string sent = "ㅋㅋ😀 @호랑이님 😀 @Ann";
        IReadOnlyList<NameSpan> spans = Named(sent);
        // Emoji left out, the spaces around them made one.
        string without = ChatText.StripEmoji(sent);
        Assert.Equal("@호랑이|@Ann", Parts(without, ChatNames.Moved(spans, sent, without)!));
        // A word joiner before an emoji.
        string glued = ChatText.GlueEmoji(sent);
        Assert.NotEqual(sent, glued);
        Assert.Equal("@호랑이|@Ann", Parts(glued, ChatNames.Moved(spans, sent, glued)!));
        // Steam's filter: other letters, one for one.
        Assert.Equal("@**이|@Ann", Parts("ㅋㅋ😀 @**이님 😀 @Ann", ChatNames.Moved(spans, sent, "ㅋㅋ😀 @**이님 😀 @Ann")!));
        // A line that isn't this one.
        Assert.Null(ChatNames.Moved(spans, sent, "something else entirely, longer"));
        Assert.Same(spans, ChatNames.Moved(spans, sent, sent));
    }

    [Fact]
    public void Moved_ANameWithAnEmoji()
    {
        var people = new[] { new ChatPerson("호랑😀", 2), new ChatPerson("😀", 3) };
        const string sent = "@호랑😀 @😀 go";
        IReadOnlyList<NameSpan> spans = ChatNames.Named(sent, () => people);
        Assert.Equal("@호랑😀|@😀", Parts(sent, spans));
        string glued = ChatText.GlueEmoji(sent);
        Assert.Equal("@호랑" + ChatText.WordJoiner + "😀", Parts(glued, ChatNames.Moved(spans, sent, glued)!.Take(1)));
        string without = ChatText.StripEmoji(sent);
        Assert.Equal("@호랑", Parts(without, ChatNames.Moved(spans, sent, without)!)); // of "@😀" only the sign is left
    }

    // ───────────── what changed in the field ─────────────

    [Theory]
    [InlineData("", "", 0, 0, "")]
    [InlineData("ab", "axb", 1, 1, "x")]
    [InlineData("axb", "ab", 1, 2, "")]
    [InlineData("@ho", "@호랑 ", 1, 3, "호랑 ")]
    [InlineData("a😀b", "a😁b", 1, 3, "😁")] // the two share their first half
    [InlineData("aa", "aaa", 2, 2, "a")]
    public void Change_IsWhatDiffers(string was, string now, int from, int to, string put)
    {
        Assert.Equal((from, to, put), ChatTyped.Change(was, now));
        Assert.Equal(now, was[..from] + put + was[to..]);
    }
}
