using System;
using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core.Chat;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>The names in the chat's text field: colored, and each of them one piece (#215).</summary>
public class FieldNamesTests
{
    private static readonly string[] Room = { "Moonfox", "Ann", "Ann Lee", "호랑", "하나", "호랑😀" };

    /// <summary>The text field: "|" is the cursor. <see cref="Pick"/> puts a name in as the list and the name menu do.</summary>
    private sealed class Field
    {
        public readonly MentionBox Box = new();
        public string Text = "";
        public int Caret;
        public List<string> There = Room.ToList();

        public Field Put(string marked, string composing = "", bool undone = false)
        {
            Caret = marked.IndexOf('|');
            Text = marked.Remove(Caret, 1);
            Box.Look(Text, Caret, composing, () => There.Select(n => new MentionPerson(n)).ToList(), () => There.Select(n => new ChatPerson(n)), undone: undone);
            return this;
        }

        public Field Pick(string name)
        {
            ChatTyped made = Box.Put(Text, Caret, Caret, name) ?? throw new InvalidOperationException("no room");
            return Put(made.Text.Insert(made.Caret, "|"));
        }

        /// <summary>People came, left or spoke; the field is as it was.</summary>
        public Field Again() => Put(Marked);

        public Field Esc()
        {
            Assert.Equal(MentionStep.Closed, Box.Key(MentionKey.Close, composing: false));
            return this;
        }

        public Field Type(string letters)
        {
            foreach (char c in letters) Put(Text.Insert(Caret, c + "|"));
            return this;
        }

        /// <summary>The key as the window handles it: the piece's, or else the field's own on one letter.</summary>
        public Field Press(PieceKey key)
        {
            if (Box.Names.Key(key, Caret, () => WordStop(key == PieceKey.BackspaceWord)) is { } made) return Put(made.Text.Insert(made.Caret, "|"));
            return key switch
            {
                PieceKey.Backspace => Put(Text.Remove(Caret - 1, 1).Insert(Caret - 1, "|")),
                PieceKey.Delete => Put(Text.Remove(Caret, 1).Insert(Caret, "|")),
                PieceKey.Left => Put(Text.Insert(Caret - 1, "|")),
                PieceKey.Right => Put(Text.Insert(Caret + 1, "|")),
                PieceKey.BackspaceWord => Put(Text.Remove(WordStop(true), Caret - WordStop(true)).Insert(WordStop(true), "|")),
                PieceKey.DeleteWord => Put(Text.Remove(Caret, WordStop(false) - Caret).Insert(Caret, "|")),
                _ => throw new InvalidOperationException("the field goes over a word"),
            };
        }

        /// <summary>As the field finds it: a word is letters and digits, whatever is around them.</summary>
        private int WordStop(bool left)
        {
            var words = new List<int>();
            for (int i = 0; i < Text.Length; i++)
            {
                if (!char.IsLetterOrDigit(Text[i])) continue;
                words.Add(i);
                while (i < Text.Length && char.IsLetterOrDigit(Text[i])) i++;
                words.Add(i);
            }
            return ChatTyped.WordStop(words, Caret, Text.Length, left);
        }

        public string Marked => Text.Insert(Caret, "|");
        public string Pieces => string.Join(",", Box.Names.All.Select(p => Text.Substring(p.Start, p.Length)));
    }

    private static Field With(params string[] names)
    {
        var f = new Field();
        foreach (string name in names) f.Pick(name);
        return f;
    }

    // ───────────── one piece ─────────────

    [Theory]
    [InlineData("Moonfox")]
    [InlineData("호랑")]
    [InlineData("Ann Lee")]  // a space in it
    [InlineData("호랑😀")]   // a surrogate pair
    public void Backspace_TakesTheSpace_ThenTheWholeName(string name)
    {
        Field f = new Field().Put("hi |").Pick(name);
        Assert.Equal($"hi @{name} |", f.Marked);
        Assert.Equal($"hi @{name}|", f.Press(PieceKey.Backspace).Marked);
        Assert.Equal("@" + name, f.Pieces);
        Assert.False(f.Box.IsOpen);
        Assert.Equal("hi |", f.Press(PieceKey.Backspace).Marked);
        Assert.Equal("", f.Pieces);
        Assert.Equal("hi|", f.Press(PieceKey.Backspace).Marked); // the field's own again
    }

    [Fact]
    public void Delete_BeforeIt_TakesItWhole()
    {
        Field f = With("Ann Lee").Put("|@Ann Lee ");
        Assert.Equal("| ", f.Press(PieceKey.Delete).Marked);
    }

    [Fact]
    public void Arrows_GoOverIt()
    {
        Field f = With("Ann Lee").Type("x");
        Assert.Equal("@Ann Lee |x", f.Press(PieceKey.Left).Marked);
        Assert.Equal("@Ann Lee| x", f.Press(PieceKey.Left).Marked);
        Assert.Equal("|@Ann Lee x", f.Press(PieceKey.Left).Marked);
        Assert.Equal("@Ann Lee| x", f.Press(PieceKey.Right).Marked);
        Assert.Equal("@Ann Lee |x", f.Press(PieceKey.Right).Marked);
        Assert.Equal("@Ann Lee", f.Pieces);
    }

    [Theory]
    [InlineData(PieceKey.BackspaceWord, "go @Ann Lee |", "go |")]
    [InlineData(PieceKey.BackspaceWord, "go @Ann Lee| ", "go | ")]
    [InlineData(PieceKey.DeleteWord, "go| @Ann Lee ", "go| ")]
    [InlineData(PieceKey.WordLeft, "go @Ann Lee |", "go |@Ann Lee ")]
    [InlineData(PieceKey.WordRight, "go| @Ann Lee ", "go @Ann Lee| ")]
    public void AKeyThatTakesAWord_TakesThePiece(PieceKey key, string before, string after) =>
        Assert.Equal(after, new Field().Put("go |").Pick("Ann Lee").Put(before).Press(key).Marked);

    [Theory]
    [InlineData(PieceKey.Backspace, "go| @Ann go")]
    [InlineData(PieceKey.Left, "go| @Ann go")]
    [InlineData(PieceKey.BackspaceWord, "go| @Ann go")]
    [InlineData(PieceKey.WordLeft, "go| @Ann go")]
    [InlineData(PieceKey.Delete, "go @Ann |go")]
    [InlineData(PieceKey.Right, "go @Ann |go")]
    [InlineData(PieceKey.DeleteWord, "go @Ann |go")]
    [InlineData(PieceKey.BackspaceWord, "go @Ann go|")]
    [InlineData(PieceKey.DeleteWord, "|go @Ann go")]
    public void AwayFromIt_KeysAreTheFields(PieceKey key, string field)
    {
        Field f = new Field().Put(field);
        Assert.Equal("@Ann", f.Pieces);
        Assert.Null(f.Box.Names.Key(key, f.Caret, () => field.StartsWith('|') ? 2 : field.EndsWith('|') ? 8 : throw new InvalidOperationException("nothing on that side")));
    }

    [Theory]
    [InlineData(PieceKey.BackspaceWord, "@Ann Lee님|", "@Ann Lee|")]
    [InlineData(PieceKey.BackspaceWord, "@Ann Lee, |", "@Ann Lee|")]
    [InlineData(PieceKey.BackspaceWord, "@Ann Lee!!|", "@Ann Lee|")]
    [InlineData(PieceKey.BackspaceWord, "@Ann Lee, go|", "@Ann Lee, |")]
    [InlineData(PieceKey.BackspaceWord, "@호랑😀님|", "@호랑😀|")]
    [InlineData(PieceKey.DeleteWord, "|, @Ann Lee", "|@Ann Lee")]
    [InlineData(PieceKey.DeleteWord, "|!!@Ann Lee x", "|@Ann Lee x")]
    [InlineData(PieceKey.DeleteWord, "|go, @Ann Lee", "|, @Ann Lee")]
    public void AWordNextToIt_IsErasedUpToIt(PieceKey key, string before, string after)
    {
        Field f = new Field().Put(before);
        string pieces = f.Pieces;
        Assert.NotEqual("", pieces);
        Assert.Equal(after, f.Press(key).Marked);
        Assert.Equal(pieces, f.Pieces);
    }

    [Theory]
    [InlineData(1, null, 0)]  // a click goes to the nearer end
    [InlineData(3, null, 0)]
    [InlineData(5, null, 8)]
    [InlineData(7, null, 8)]
    [InlineData(7, 9, 0)]     // a key goes on the way it came
    [InlineData(1, 0, 8)]
    [InlineData(0, null, 0)]
    [InlineData(8, null, 8)]
    [InlineData(9, null, 9)]
    public void TheCursorDoesNotStayInIt(int caret, int? was, int to) => Assert.Equal(to, With("Ann Lee").Box.Names.Settle(caret, was));

    // ───────────── the text around it changes ─────────────

    [Fact]
    public void WhatFollowsIt_LeavesItAPiece()
    {
        // The space goes, "님" comes: still the piece, and the list stays closed.
        Field f = With("Moonfox").Press(PieceKey.Backspace);
        Assert.False(f.Put(f.Marked, composing: "니").Box.IsOpen);
        Assert.False(f.Type("님").Box.IsOpen);
        Assert.Equal("@Moonfox", f.Pieces);
        Assert.Equal("@Moonfox|", f.Press(PieceKey.Backspace).Marked); // "님" by letter
        Assert.Equal("|", f.Press(PieceKey.Backspace).Marked);
    }

    [Fact]
    public void ALongerNameInTheRoom_DoesNotOpenTheListOnIt()
    {
        // "Ann Lee" is there too.
        Field f = With("Ann");
        Assert.False(f.Press(PieceKey.Backspace).Box.IsOpen);
        Assert.Equal("@Ann|", f.Marked);
        Assert.False(f.Put(f.Marked, composing: " l").Box.IsOpen);
        // By hand it does, and there is no name yet.
        f = new Field().Type("@Ann");
        Assert.True(f.Box.IsOpen);
        Assert.Equal("", f.Pieces);
    }

    [Fact]
    public void ALetterThatJoinsIt_MakesItNobodysName_UntilItGoes()
    {
        Field f = With("Ann").Press(PieceKey.Backspace).Type("2");
        Assert.Equal("", f.Pieces);
        Assert.Equal("@Ann|", f.Press(PieceKey.Backspace).Marked);
        Assert.Equal("@Ann", f.Pieces);
        // A mail address calls nobody.
        Assert.Equal("", f.Put("me|@Ann").Pieces);
        Assert.Equal("@Ann", f.Put("me |@Ann").Pieces);
    }

    [Fact]
    public void TextBeforeIt_MovesIt()
    {
        Field f = With("Ann", "하나").Put("|@Ann @하나 ").Type("😀 go ");
        Assert.Equal("@Ann,@하나", f.Pieces);
        Assert.Equal("😀 go | @하나 ", f.Press(PieceKey.Delete).Marked);
        Assert.Equal("@하나", f.Pieces);
        f.Put("| @하나 "); // cut
        Assert.Equal("@하나", f.Pieces);
    }

    [Fact]
    public void APartOfItGone_TheRestIsWhatItSays()
    {
        Field f = With("Ann Lee", "Ann").Put("@Ann| @Ann "); // " Lee" selected and deleted
        Assert.True(f.Box.IsOpen); // "@Ann" can be Ann or Ann Lee
        Assert.Equal(5, f.Box.Names.All.Single().Start);
        Assert.Equal("@An| @Ann ", f.Press(PieceKey.Backspace).Marked);
        // Something typed into it: what is left is somebody else's name.
        Assert.Equal("@Ann", With("Ann Lee").Put("@Ann x| Lee ").Pieces);
    }

    [Fact]
    public void TheSameNameTwice_AreTwoPieces()
    {
        Field f = With("Ann", "Ann");
        Assert.Equal("@Ann @Ann |", f.Marked);
        f.Press(PieceKey.Backspace).Press(PieceKey.Backspace);
        Assert.Equal("@Ann |", f.Marked);
        Assert.Equal("@Ann", f.Pieces);
        // The first of the two goes: the other is still one.
        f = With("Ann", "Ann").Put("|@Ann @Ann ").Press(PieceKey.Delete);
        Assert.Equal("| @Ann ", f.Marked);
        Assert.Equal("@Ann", f.Pieces);
    }

    [Fact]
    public void TwoPiecesSideBySide()
    {
        Field f = With("호랑", "하나").Put("@호랑|@하나 "); // the space between taken out
        Assert.Equal("@호랑,@하나", f.Pieces);
        Assert.Equal("|@하나 ", f.Press(PieceKey.Backspace).Marked);
        Assert.Equal("@하나", f.Pieces);
        Assert.Equal("| ", f.Press(PieceKey.Delete).Marked);
    }

    [Fact]
    public void BeforeAnotherName_BothAreNames()
    {
        // The name menu puts one in right before a name: the same one, or a longer one.
        Assert.Equal("@Ann,@Ann", With("Ann").Put("|@Ann ").Pick("Ann").Pieces);
        Field f = With("Ann").Put("|@Ann ").Pick("Ann Lee");
        Assert.Equal("@Ann Lee |@Ann ", f.Marked);
        Assert.Equal("@Ann Lee,@Ann", f.Pieces);
        // Neither opens the list again, though "@Ann" could go on to "@Ann Lee".
        Assert.False(f.Put("@Ann Lee @Ann|").Box.IsOpen);
        // One of two that begin alike goes.
        f = new Field { There = { "호랑이" } }.Pick("호랑").Press(PieceKey.Backspace).Pick("호랑이").Put("|@호랑@호랑이 ");
        Assert.Equal("@호랑,@호랑이", f.Pieces);
        Assert.Equal("|@호랑이 ", f.Press(PieceKey.Delete).Marked);
        Assert.Equal("@호랑이", f.Pieces);
    }

    [Fact]
    public void Pasted_IsANameToo()
    {
        Assert.Equal("@Ann,@Ann", With("Ann").Put("@Ann @Ann |").Pieces);
        Assert.Equal("@하나,@Ann", With("Ann").Put("@하나 @Ann|").Esc().Pieces);
    }

    // ───────────── typed by hand ─────────────

    [Theory]
    [InlineData("@Moonfox")]
    [InlineData("@moonfox")]
    [InlineData("@Ann Lee")]
    [InlineData("@Ann Lee Jr")] // two spaces in it
    [InlineData("@호랑😀")]
    public void TypedToItsEnd_ItIsOneToo(string name)
    {
        Field f = new Field { There = { "Ann Lee Jr" } }.Type("hi " + name);
        if (f.Box.IsOpen) f.Esc().Again(); // "Ann Lee" can still go on
        Assert.Equal(name, f.Pieces);
        Assert.Equal(name, f.Type(" 님").Pieces);
        Assert.Equal($"hi {name}|", f.Press(PieceKey.Backspace).Press(PieceKey.Backspace).Marked);
        Assert.False(f.Box.IsOpen); // as after one from the list
        Assert.Equal("hi |", f.Press(PieceKey.Left).Marked[..4]);
        Assert.Equal($"hi {name}|", f.Press(PieceKey.Right).Marked);
        Assert.Equal("hi |", f.Press(PieceKey.Backspace).Marked);
    }

    [Fact]
    public void WhileTheListIsOpenForIt_ItIsLetters()
    {
        Field f = new Field().Type("@Ann"); // or Ann Lee
        Assert.True(f.Box.IsOpen);
        Assert.Equal("", f.Pieces);
        Assert.Equal(2, f.Box.Names.Settle(2, null));
        Assert.Equal("@An|", f.Press(PieceKey.Backspace).Marked);
        // Closed: by Esc at once, by the next letter.
        Assert.Equal("@Ann", f.Type("n").Esc().Pieces);
        Assert.Equal("|", f.Again().Press(PieceKey.Backspace).Marked);
        Assert.Equal("@Ann", f.Type("@Ann ").Pieces);
        Assert.Equal("@Ann", f.Type("go").Pieces);
    }

    [Fact]
    public void GoingOnToALongerName_ThereIsOne()
    {
        Field f = new Field().Type("@Ann ");
        Assert.Equal("@Ann", f.Pieces);
        f.Type("L");
        Assert.True(f.Box.IsOpen); // Ann Lee
        Assert.Equal("", f.Pieces);
        f.Type("ee");
        Assert.False(f.Box.IsOpen);
        Assert.Equal("@Ann Lee", f.Pieces);
        Assert.Equal("|", f.Press(PieceKey.Backspace).Marked);
        // From the list the shorter one was meant; typed on to the longer one the line calls that one.
        f = With("Ann").Type("Le");
        Assert.False(f.Box.IsOpen);
        Assert.Equal("@Ann", f.Pieces);
        Assert.Equal("@Ann Lee", f.Type("e").Pieces);
        // No name any more.
        Assert.Equal("", f.Type("x").Put("@Annx|").Pieces);
    }

    [Theory]
    [InlineData("@호|", "랑", "")]            // the name ends in the letters on their way
    [InlineData("@호랑|", "이", "")]          // a longer one does
    [InlineData("@호랑 |", "a", "@호랑")]
    [InlineData("@Moonfox|", "님", "@Moonfox")]
    [InlineData("@Moonfox|", "ni", "@Moonfox")] // on the way to "你"
    [InlineData("|@Moonfox", "ㅎ", "@Moonfox")]
    [InlineData("go| @Moonfox", "가", "@Moonfox")]
    public void WhileAnInputMethodIsAtIt_ItIsLetters(string marked, string composing, string pieces)
    {
        Field f = new Field { There = { "호랑이" } }.Put(marked, composing);
        Assert.Equal(pieces, f.Pieces);
        // As the field shows it, the letters on their way in it.
        string shown = f.Text.Insert(f.Caret, composing);
        Assert.Equal(pieces, string.Join(",", f.Box.Names.Shown(f.Caret, composing.Length).Select(s => shown.Substring(s.Start, s.Length))));
    }

    // ───────────── who is there ─────────────

    [Fact]
    public void SomeoneWhoLeaves_KeepsTheirName()
    {
        foreach (Field f in new[] { With("Moonfox"), new Field().Type("@Moonfox ") })
        {
            f.There.Remove("Moonfox");
            Assert.Equal("@Moonfox", f.Again().Pieces);
            Assert.Equal("@Moonfox", f.Type("2").Press(PieceKey.Backspace).Press(PieceKey.Backspace).Type("님").Pieces);
            Assert.Equal("@Moonfox|", f.Press(PieceKey.Backspace).Marked);
            Assert.Equal("|", f.Press(PieceKey.Backspace).Marked);
            Assert.Equal("", f.Type("@Moonfox ").Pieces); // nobody there has that name now
        }
    }

    [Fact]
    public void SomeoneWhoComes_CanMakeANameOfLetters()
    {
        Field f = new Field().Type("@Quill ");
        Assert.Equal("", f.Pieces);
        f.There.Add("Quill");
        Assert.Equal("@Quill", f.Again().Pieces);
    }

    // ───────────── undo, a new line ─────────────

    [Fact]
    public void Undo_BringsThePieceBack()
    {
        Field f = With("Ann").Press(PieceKey.Backspace).Press(PieceKey.Backspace);
        Assert.Equal("|", f.Marked);
        Assert.Equal("@Ann", f.Put("@Ann|", undone: true).Pieces);
        // Typed again the list opens for it.
        Assert.True(With("Ann").Put("|").Put("@Ann|").Box.IsOpen);
    }

    [Fact]
    public void Undo_ToBeforeThePick_AndRedo()
    {
        Field f = new Field().Type("@an");
        f.Box.Select(0);
        ChatTyped made = f.Box.Pick(f.Text, f.Caret, 0)!.Value;
        f.Put(made.Text.Insert(made.Caret, "|"));
        Assert.Equal("@Ann", f.Pieces);
        f.Put("@an|", undone: true);
        Assert.Equal("", f.Pieces);
        Assert.True(f.Box.IsOpen);
        Assert.Equal("@Ann", f.Put("@Ann |", undone: true).Pieces);
    }

    [Fact]
    public void Forget_NothingIsKnownOfIt()
    {
        // Sent, or the text goes to another tab, where others are.
        Field f = With("Ann");
        f.Box.Forget();
        Assert.Equal("", f.Pieces);
        f.There.Remove("Ann");
        Assert.Equal("", f.Put("@Ann |").Pieces);
        Assert.Equal("", f.Put("|").Put("@Ann |", undone: true).Pieces);
    }

    // ───────────── putting it in ─────────────

    [Theory]
    [InlineData("|", "@호랑 |")]
    [InlineData("안녕|", "안녕 @호랑 |")]
    [InlineData("안녕 |", "안녕 @호랑 |")]
    [InlineData("안녕|하세요", "안녕 @호랑 |하세요")]
    [InlineData("안녕 | 하세요", "안녕 @호랑 |하세요")]
    [InlineData("(|)", "( @호랑 |)")]
    [InlineData("👋|", "👋 @호랑 |")]
    public void ASpaceOnBothSides_OnceEach(string before, string after)
    {
        Field f = new Field().Put(before).Pick("호랑");
        Assert.Equal(after, f.Marked);
        Assert.Equal("@호랑", f.Pieces);
    }

    [Fact]
    public void TheSpacesCountTowardTheLimit()
    {
        var box = new MentionBox();
        string x(int n) => new('x', n);
        Assert.Equal(ChatWire.MaxChars, box.Put(x(ChatWire.MaxChars - 6), ChatWire.MaxChars - 6, ChatWire.MaxChars - 6, "Ann")!.Value.Text.Length);
        string full = box.Put(x(ChatWire.MaxChars - 5), ChatWire.MaxChars - 5, ChatWire.MaxChars - 5, "Ann")!.Value.Text; // no room for the space after it
        Assert.EndsWith("x @Ann", full);
        box.Look(full, full.Length, "", () => Array.Empty<MentionPerson>(), () => new[] { new ChatPerson("Ann") });
        Assert.Equal(new NameSpan(ChatWire.MaxChars - 4, 4), box.Names.All.Single());
        Assert.Null(box.Put(x(ChatWire.MaxChars - 4), ChatWire.MaxChars - 4, ChatWire.MaxChars - 4, "Ann")); // nor for the one before it
    }

    // ───────────── color and piece are the same ─────────────

    [Fact]
    public void WhatIsColored_IsOnePiece_AndNothingElseIs()
    {
        // Whatever is typed, pasted, picked and closed, and whoever comes and goes: the keys and the cursor treat as one
        // piece what the field colors, to the letter.
        var random = new Random(215);
        string[] bits = { "a", "님", " ", "@", "😀", "@Ann", "Ann Lee", ", ", "2", "@호랑", "이" };
        int seen = 0;
        for (int run = 0; run < 400; run++)
        {
            var f = new Field();
            for (int step = 0; step < 25; step++)
            {
                int from = random.Next(f.Text.Length + 1), to = Math.Min(f.Text.Length, from + random.Next(4));
                string composing = "";
                switch (random.Next(6))
                {
                    case 0 when f.Text.Length < 120:
                        f.Put(f.Text.Insert(from, "|")).Pick(Room[random.Next(Room.Length)]);
                        break;
                    case 1:
                        string who = Room[random.Next(Room.Length)];
                        if (!f.There.Remove(who)) f.There.Add(who);
                        f.Again();
                        break;
                    case 2:
                        if (f.Again().Box.IsOpen) f.Esc(); // nothing on its way any more: until then Esc is the input method's
                        break;
                    case 3:
                        composing = random.Next(2) == 0 ? "이" : "n";
                        f.Put(f.Text.Insert(from, "|"), composing);
                        break;
                    default:
                        f.Put(f.Text[..from] + (random.Next(2) == 0 ? "" : bits[random.Next(bits.Length)]) + "|" + f.Text[to..]);
                        break;
                }
                IReadOnlyList<NameSpan> colored = f.Box.Names.Shown(f.Caret, composing.Length)
                    .Select(s => s.Start >= f.Caret + composing.Length ? s with { Start = s.Start - composing.Length } : s).ToList();
                seen += colored.Count;
                string why = $"\"{f.Marked}\" + \"{composing}\", there: {string.Join(",", f.There)}, colored: {f.Pieces}";
                for (int at = 0; at <= f.Text.Length; at++)
                {
                    NameSpan? inside = colored.Where(s => at > s.Start && at < s.End).Select(s => (NameSpan?)s).FirstOrDefault();
                    NameSpan? ends = colored.Where(s => at == s.End).Select(s => (NameSpan?)s).FirstOrDefault();
                    NameSpan? starts = colored.Where(s => at == s.Start).Select(s => (NameSpan?)s).FirstOrDefault();
                    int settled = f.Box.Names.Settle(at, null);
                    Assert.True(inside is { } i ? settled == i.Start || settled == i.End : settled == at, why);
                    if (inside != null) continue;
                    Assert.True(f.Box.Names.Key(PieceKey.Left, at, () => 0)?.Caret == ends?.Start, why);
                    Assert.True(f.Box.Names.Key(PieceKey.Right, at, () => 0)?.Caret == starts?.End, why);
                }
                Assert.All(colored, s => Assert.True(Room.Contains(f.Text.Substring(s.Start + 1, s.Length - 1), StringComparer.OrdinalIgnoreCase), why));
                // Everyone still there, no list, nothing on its way: just whom the line will call.
                if (!f.Box.IsOpen && composing == "" && Room.All(f.There.Contains))
                {
                    IReadOnlyList<NameSpan> called = ChatNames.Named(f.Text, () => f.There.Select(n => new ChatPerson(n)));
                    Assert.True(called.SequenceEqual(colored), $"{why}, called: {string.Join(",", called)}");
                }
            }
        }
        Assert.True(seen > 1000);
    }
}
