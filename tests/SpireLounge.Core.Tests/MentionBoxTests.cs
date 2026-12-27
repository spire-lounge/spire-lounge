using System;
using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core.Chat;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>The list that opens on "@" in the chat's text field (#215).</summary>
public class MentionBoxTests
{
    private static readonly MentionPerson Ann = new("Ann"), AnnLee = new("Ann Lee"), Anna = new("Anna"), Bob = new("Bob"),
        Horang = new("호랑"), Hana = new("하나"), Joanna = new("Joanna");

    private static readonly IReadOnlyList<MentionPerson> Room = new[] { Bob, Joanna, Anna, AnnLee, Ann, Horang, Hana };

    private static string Names(IEnumerable<MentionPerson> people) => string.Join(",", people.Select(p => p.Name));

    /// <summary>The text field as the window drives it: "|" is the cursor.</summary>
    private sealed class Field
    {
        public readonly MentionBox Box = new();
        public IReadOnlyList<MentionPerson> People = Room;
        public string Text = "";
        public int Caret;
        public string Composing = "";
        public readonly List<string> Sent = new();

        public Field Put(string marked, string composing = "")
        {
            Caret = marked.IndexOf('|');
            Text = marked.Remove(Caret, 1);
            Composing = composing;
            Box.Look(Text, Caret, Composing, () => People, () => People.Select(p => new ChatPerson(p.Name)));
            return this;
        }

        public Field Type(string letters)
        {
            foreach (char c in letters) Put(Text.Insert(Caret, c + "|"));
            return this;
        }

        public Field Enter()
        {
            switch (Box.Key(MentionKey.Accept, Composing.Length > 0))
            {
                case MentionStep.Pick:
                    Pick(Box.Selected);
                    break;
                case MentionStep.Pass when Composing.Length == 0:
                    Sent.Add(Text);
                    Put("|");
                    break;
            }
            return this;
        }

        public Field Pick(int row)
        {
            if (Box.Pick(Text, Caret, row) is { } made) Put(made.Text.Insert(made.Caret, "|"));
            return this;
        }

        public string Shown => Names(Box.Shown);
        public string Marked => Text.Insert(Caret, "|");
    }

    // ───────────── when it opens ─────────────

    [Theory]
    [InlineData("@|")]
    [InlineData("hi @|")]
    [InlineData("안녕@|")]
    [InlineData("(@|")]
    [InlineData("＠|")]
    [InlineData("@| later")]
    [InlineData("@Bob @|")]
    public void Opens(string text) => Assert.True(new Field().Put(text).Box.IsOpen);

    [Theory]
    [InlineData("|")]
    [InlineData("hi|")]
    [InlineData("|@")]
    [InlineData("me@|")]            // a mail address
    [InlineData("me@Bo|")]
    [InlineData("a.b-c_@|")]
    [InlineData("@ |")]
    [InlineData("@ Bob|")]
    [InlineData("@nobody|")]
    [InlineData("@Bob |")]          // the whole name and a space
    [InlineData("@Bob how are|")]
    public void StaysClosed(string text) => Assert.False(new Field().Put(text).Box.IsOpen);

    [Fact]
    public void ANameWithSpacesOrASign_IsFollowedToItsEnd()
    {
        Assert.Equal("Ann Lee", new Field().Put("@Ann L|").Shown);
        Assert.Equal("Ann Lee", new Field().Put("@ann l|").Shown);
        var f = new Field { People = new[] { new MentionPerson("Bob@home"), Bob } };
        Assert.Equal("Bob@home", f.Put("@Bob@h|").Shown);
    }

    // ───────────── names with a sign in them ─────────────

    private static readonly IReadOnlyList<MentionPerson> Signs = new[] { new MentionPerson("@kim"), new MentionPerson("Kim Lee"), new MentionPerson("김@민"), new MentionPerson("민") };

    [Theory]
    [InlineData("@ki", 1, "@@kim ")]  // "Kim Lee" is the first row
    [InlineData("@@ki", 0, "@@kim ")] // not "@@@kim "
    [InlineData("@@", 0, "@@kim ")]
    [InlineData("@김", 0, "@김@민 ")]
    [InlineData("@김@", 0, "@김@민 ")]
    [InlineData("@민", 1, "@김@민 ")]
    public void ASignInAName_PickedOnce_AndTheNextEnterSends(string typed, int row, string made)
    {
        Field f = new Field { People = Signs }.Type(typed);
        f.Pick(row);
        Assert.Equal(made + "|", f.Marked);
        Assert.False(f.Box.IsOpen);
        // Closed inside the name too, and for what comes after it.
        for (int i = 1; i <= made.Length; i++) Assert.False(f.Put(made.Insert(i, "|")).Box.IsOpen, $"cursor at {i}");
        Assert.False(f.Type("go").Box.IsOpen);
        f.Enter();
        Assert.Equal(new[] { made + "go" }, f.Sent);
    }

    [Theory]
    [InlineData("@@kim")]
    [InlineData("@@kim ")]
    [InlineData("@@kim go")]
    [InlineData("@김@민")]
    [InlineData("@김@민 ")]
    [InlineData("@김@민님")]
    public void ASignInAName_TypedByHand_EnterSends(string typed) =>
        Assert.Equal(new[] { typed }, new Field { People = Signs }.Type(typed).Enter().Sent);

    [Fact]
    public void AfterSuchAName_TheNextSignOpensAgain()
    {
        Field f = new Field { People = Signs }.Type("@@ki").Enter().Type("@");
        Assert.Equal(4, f.Box.Shown.Count);
        Assert.Equal("Kim Lee,@kim", f.Type("ki").Shown);
        Assert.Equal("Kim Lee", new Field { People = Signs }.Type("@@kim @Kim ").Shown);
        // Nobody's name goes on like "@ki": the nearest sign counts.
        Assert.Equal("Kim Lee", new Field { People = new[] { new MentionPerson("Kim Lee") } }.Type("@@ki").Shown);
    }

    [Fact]
    public void SuchANameCountsOnce_TowardTheFive()
    {
        var f = new Field { People = Signs };
        for (int i = 0; i < MentionBox.MaxNames; i++)
        {
            Assert.True(f.Type("@@k").Box.IsOpen, $"name {i + 1}");
            f.Enter();
        }
        Assert.False(f.Type("@").Box.IsOpen);
    }

    // ───────────── who is in it ─────────────

    [Fact]
    public void Order_LastSpoke_Host_Friends_Name_SixRows()
    {
        var people = new[]
        {
            new MentionPerson("zed"), new MentionPerson("Cara"), new MentionPerson("amy"), new MentionPerson("Fay", Friend: true),
            new MentionPerson("Hal", Host: true), new MentionPerson("Old", LastSpoke: 3), new MentionPerson("New", LastSpoke: 9), new MentionPerson(""),
        };
        Assert.Equal("New,Old,Hal,Fay,amy,Cara", Names(MentionBox.Fitting(people, "")));
    }

    [Fact]
    public void Letters_WholeName_Start_WordStart_Anywhere()
    {
        var people = new[] { new MentionPerson("Joanna", LastSpoke: 9), new MentionPerson("Mary Ann", LastSpoke: 8), new MentionPerson("Anna", LastSpoke: 7), Ann, Bob };
        Assert.Equal("Ann,Anna,Mary Ann,Joanna", Names(MentionBox.Fitting(people, "ann")));
        Assert.Equal("", Names(MentionBox.Fitting(people, "xyz")));
    }

    [Theory]
    [InlineData("cafe", "Café")]
    [InlineData("ＡＢ", "abc")]
    [InlineData("さく", "サクラ")]
    [InlineData("ㅎ", "호랑")]
    [InlineData("호", "호랑")]
    [InlineData("한", "하나")]   // "하ㄴ" on the way to "하나"
    [InlineData("닭", "달걀")]   // "달ㄱ"
    public void LettersOnTheWay_Fit(string query, string name) => Assert.Equal(name, Names(MentionBox.Fitting(new[] { new MentionPerson(name) }, query)));

    [Fact]
    public void TypedToItsEnd_ClosesOnlyWhenNobodyElseFits()
    {
        Assert.Equal("", new Field().Type("@bob").Shown);
        Assert.Equal("Ann,Ann Lee,Anna,Joanna", new Field().Type("@Ann").Shown);
        // "cafe" isn't "Café" yet: sent like that it would name nobody.
        Assert.Equal("Café", Names(MentionBox.Fitting(new[] { new MentionPerson("Café") }, "cafe")));
    }

    [Fact]
    public void TwoPeopleOfOneName_AreOneRow()
    {
        var people = new[] { Bob, new MentionPerson("Bob", LastSpoke: 2), Ann };
        Assert.Equal("Bob,Ann", Names(MentionBox.Fitting(people, "")));
        Assert.Empty(MentionBox.Fitting(people, "Bob"));
    }

    // ───────────── keys ─────────────

    [Fact]
    public void Enter_Picks_AndTheNextEnterSends()
    {
        Field f = new Field().Type("hi @Jo").Enter();
        Assert.Equal("hi @Joanna |", f.Marked);
        Assert.Empty(f.Sent);
        Assert.False(f.Box.IsOpen);
        f.Enter();
        Assert.Equal(new[] { "hi @Joanna " }, f.Sent);
    }

    [Fact]
    public void Enter_AfterAPick_NeverPicksALongerName()
    {
        // "Ann" picked, then a line that goes on like "Ann Lee".
        Field f = new Field().Type("@Ann").Enter();
        Assert.Equal("@Ann |", f.Marked);
        f.Type("l");
        Assert.False(f.Box.IsOpen);
        f.Enter();
        Assert.Equal(new[] { "@Ann l" }, f.Sent);
        // The next line starts new.
        Assert.Equal("Ann Lee", f.Type("@Ann L").Shown);
    }

    [Fact]
    public void Enter_WithTheListClosed_Sends()
    {
        Assert.Equal(new[] { "@Bob" }, new Field().Type("@Bob").Enter().Sent);
        Assert.Equal(new[] { "@nobody" }, new Field().Type("@nobody").Enter().Sent);
        Assert.Equal(new[] { "hello" }, new Field().Type("hello").Enter().Sent);
    }

    [Fact]
    public void WhileComposing_NoKeyIsTaken_ButTheListNarrows()
    {
        Field f = new Field().Put("@|", composing: "호");
        Assert.Equal("호랑", f.Shown);
        foreach (MentionKey key in Enum.GetValues<MentionKey>())
        {
            Assert.Equal(MentionStep.Pass, f.Box.Key(key, composing: true));
            Assert.Equal("호랑", f.Shown);
        }
        f.Enter(); // the input method's
        Assert.Empty(f.Sent);
        Assert.Equal("@|", f.Marked);
        f.Put("@홀|").Enter();
        Assert.Equal("@호랑 |", f.Marked);
    }

    [Fact]
    public void Arrows_GoAround()
    {
        MentionBox box = new Field().Type("@Ann").Box;
        Assert.Equal(0, box.Selected);
        Assert.Equal(MentionStep.Moved, box.Key(MentionKey.Up, false));
        Assert.Equal(3, box.Selected);
        box.Key(MentionKey.Down, false);
        box.Key(MentionKey.Down, false);
        Assert.Equal(1, box.Selected);
        box.Select(2);
        Assert.Equal(2, box.Selected);
        box.Select(9);
        Assert.Equal(2, box.Selected);
    }

    [Fact]
    public void Closed_KeysAreTheFields()
    {
        MentionBox box = new Field().Type("hello").Box;
        foreach (MentionKey key in Enum.GetValues<MentionKey>()) Assert.Equal(MentionStep.Pass, box.Key(key, false));
    }

    [Fact]
    public void Esc_ClosesForThisSignOnly()
    {
        Field f = new Field().Type("@Jo");
        Assert.Equal(MentionStep.Closed, f.Box.Key(MentionKey.Close, false));
        Assert.False(f.Box.IsOpen);
        Assert.False(f.Type("a").Box.IsOpen);
        Assert.Equal(MentionStep.Pass, f.Box.Key(MentionKey.Close, false)); // the next Esc is the chat's
        Assert.True(f.Type(" @").Box.IsOpen);
    }

    [Fact]
    public void AnotherWindowInItsPlace_KeepsItClosedForThisSign()
    {
        // The emoji button takes the cursor out of the field first: the list is closed already when the emoji window opens.
        Field f = new Field().Type("hi @Jo");
        f.Box.Close();
        f.Box.Dismiss(f.Text, f.Caret);
        Assert.False(f.Put("hi @Jo|").Box.IsOpen);
        Assert.True(f.Type(" @").Box.IsOpen);
    }

    [Fact]
    public void Forget_StartsANewLine()
    {
        Field f = new Field().Type("@Ann").Enter();
        f.Box.Forget();
        Assert.Equal("Ann Lee", f.Put("@Ann L|").Shown);
        f.Box.Key(MentionKey.Close, false);
        f.Box.Forget();
        Assert.True(f.Put("@An|").Box.IsOpen);
    }

    [Fact]
    public void AnotherLetter_SelectsTheFirstRow_OtherPeopleKeepThePerson()
    {
        Field f = new Field().Type("@An");
        f.Box.Key(MentionKey.Down, false);
        string second = f.Box.Shown[1].Name;
        f.People = Room.Append(new MentionPerson("Andy", LastSpoke: 5)).ToList(); // someone spoke
        f.Put("@An|");
        Assert.Equal("Andy", f.Box.Shown[0].Name);
        Assert.Equal(second, f.Box.Shown[f.Box.Selected].Name);
        Assert.Equal(0, f.Type("n").Box.Selected);
    }

    [Fact]
    public void PeopleAreAskedOnlyForASign()
    {
        int asked = 0, everyone = 0;
        var box = new MentionBox();
        IReadOnlyList<MentionPerson> People()
        {
            asked++;
            return Room;
        }
        IEnumerable<ChatPerson> Everyone()
        {
            everyone++;
            return Room.Select(p => new ChatPerson(p.Name));
        }
        box.Look("hello", 5, "", People, Everyone);
        Assert.Equal(0, everyone);
        box.Look("me@home", 7, "", People, Everyone);
        Assert.Equal(0, asked);
        box.Look("@h", 2, "", People, Everyone);
        Assert.Equal(1, asked);
    }

    // ───────────── what goes in ─────────────

    [Theory]
    [InlineData("@Bo|", "@Bob |")]
    [InlineData("hey @bo|, go", "hey @Bob |, go")]
    [InlineData("@Bo| go", "@Bob |go")]   // no second space: the cursor goes past the one that is there
    [InlineData("＠bo|", "@Bob |")]
    [InlineData("👋 @bo|", "👋 @Bob |")]
    public void Pick_PutsTheNameIn(string typed, string made) => Assert.Equal(made, new Field().Put(typed).Pick(0).Marked);

    [Fact]
    public void Pick_ThatDoesNotFitTheLine_PutsNothingInAndCloses()
    {
        string text = new string('x', ChatWire.MaxChars - 4) + " @B";
        Field f = new Field().Put(text + "|").Pick(0);
        Assert.Equal(text, f.Text);
        Assert.False(f.Box.IsOpen);
        f.Enter();
        Assert.Equal(new[] { text }, f.Sent);
    }

    [Fact]
    public void Pick_ThatFillsTheLine_LeavesTheSpaceOut()
    {
        string before = new string('x', ChatWire.MaxChars - 5) + " ";
        Field f = new Field().Put(before + "@An|").Pick(0);
        Assert.Equal(before + "@Ann|", f.Marked);
        Assert.Equal(ChatWire.MaxChars, f.Text.Length);
        Assert.False(f.Box.IsOpen); // "Ann Lee" would fit, but the choice is made
        f.Enter();
        Assert.Equal(new[] { before + "@Ann" }, f.Sent);
    }

    [Fact]
    public void Pick_OfNoRow_IsNothing()
    {
        var f = new Field().Put("@B|");
        Assert.Null(f.Box.Pick(f.Text, f.Caret, 7));
        Assert.Null(f.Box.Pick(f.Text, f.Caret, -1));
        Assert.Null(new MentionBox().Pick("@B", 2, 0));
    }

    [Fact]
    public void AfterFiveNames_TheListStaysClosed()
    {
        var f = new Field();
        for (int i = 0; i < MentionBox.MaxNames; i++) f.Type("@Jo").Enter();
        Assert.Equal(string.Concat(Enumerable.Repeat("@Joanna ", MentionBox.MaxNames)), f.Text);
        Assert.False(f.Type("@").Box.IsOpen);
        f.Type("Jo").Enter(); // by hand, as before
        Assert.Single(f.Sent);
        Assert.True(f.Type("@").Box.IsOpen); // the next line
    }

    [Fact]
    public void ANamePickedReadsAsThatPerson()
    {
        string[] names = { "Ann", "Ann Lee", "x_X Pro! X_x", "나", "Ann🔥", "[ACE] Bob", "한글 이름" };
        foreach (string name in names)
        {
            var f = new Field { People = names.Select(n => new MentionPerson(n, LastSpoke: n == name ? 1 : 0)).ToList() }.Put("@|").Pick(0);
            byte[] body = ChatWire.Encode(ChatKind.Message, f.Text + "hi")!;
            string line = ChatWire.Decode(body, body.Length).Text;
            Assert.Equal(new[] { name }, names.Where(me => ChatNames.Mentions(line, me, () => names.Where(n => n != me))).ToArray());
        }
    }
}
