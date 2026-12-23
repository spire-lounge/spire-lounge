using System.Collections.Generic;
using System.Linq;
using SpireLounge.Localization;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#92: one rule for every hint — written out when it fits its place, else a "?" with a hover tip.</summary>
public class HintFitTests
{
    [Fact]
    public void Empty_is_no_hint()
    {
        Assert.Equal(HintShape.None, HintFit.Choose("", 500));
        Assert.Equal(HintShape.None, HintFit.Choose("   ", 500));
        Assert.Equal(HintShape.None, HintFit.Choose(null, 500));
    }

    [Fact]
    public void Fits_is_text_else_icon()
    {
        string hint = "Anyone with SpireLounge";
        float w = HintFit.Width(hint);
        Assert.Equal(HintShape.Text, HintFit.Choose(hint, w + 1));
        Assert.Equal(HintShape.Icon, HintFit.Choose(hint, w - 1));
    }

    [Fact]
    public void Unknown_room_shows_words_until_placed()
    {
        Assert.Equal(HintShape.Text, HintFit.Choose("Anyone with SpireLounge", 0));
    }

    [Fact]
    public void Line_break_is_always_an_icon()
    {
        Assert.Equal(HintShape.Icon, HintFit.Choose("Seats by join order\nmay change", 5000));
    }

    [Fact]
    public void Width_grows_with_size_and_length()
    {
        Assert.True(HintFit.Width("abc", 24) > HintFit.Width("abc", 18));
        Assert.True(HintFit.Width("abcd") > HintFit.Width("abc"));
        Assert.Equal(0, HintFit.Width(""));
    }

    [Fact]
    public void Wide_scripts_are_full_width()
    {
        // A Hangul, Han or kana character is about twice a Latin lower-case letter.
        foreach (char c in "가漢あア")
        {
            Assert.True(HintFit.IsWide(c), c.ToString());
            Assert.InRange(HintFit.Em(c), 0.95, 1.1);
        }
        foreach (char c in "aZ1 ·") Assert.False(HintFit.IsWide(c), c.ToString());
        Assert.True(HintFit.Width("멀티 승천 잠김") > HintFit.Width("ab cd ef"));
    }

    [Fact]
    public void Thai_marks_take_no_width()
    {
        // #94: a Thai vowel or tone mark sits on the consonant before it. "ห้อง" (room) is two letters wide, not four.
        Assert.Equal(0, HintFit.Em('\u0E49')); // tone mark mai tho
        Assert.Equal(0, HintFit.Em('\u0E34')); // vowel sara i (above)
        Assert.Equal(HintFit.Width("หอง"), HintFit.Width("ห้อง"));
    }

    [Fact]
    public void Same_room_can_differ_by_language()
    {
        // The rule is the same for every language; the words decide. In 300 px the short English fits, the long Japanese doesn't.
        Assert.Equal(HintShape.Text, HintFit.Choose("Multiplayer ascension locked", 400));
        Assert.Equal(HintShape.Icon, HintFit.Choose("マルチのアセンション未解放 · ホストのみ対応可", 400));
    }

    [Fact]
    public void Estimate_is_close_to_the_game_font()
    {
        // Kreon regular is a little wider than half an em on average: at 24 px, "Anyone with SpireLounge" (23 characters)
        // should come out around 11-13 em. The estimate may run a little wide (an icon rather than a cut-off line).
        Assert.InRange(HintFit.Width("Anyone with SpireLounge", 24), 250, 330);
    }

    /// <summary>Every hint in the tables is one line (a "?" tip still reads as a list, not a paragraph).</summary>
    [Fact]
    public void Hints_in_the_tables_are_one_line()
    {
        var tables = new (IReadOnlyDictionary<string, string> Eng, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> By)[]
        {
            (Strings.Eng, Strings.ByLanguage), (ChatStrings.Eng, ChatStrings.ByLanguage), (BlockStrings.Eng, BlockStrings.ByLanguage),
            (RoomChatStrings.Eng, RoomChatStrings.ByLanguage), (ProfileStrings.Eng, ProfileStrings.ByLanguage),
        };
        var bad = new List<string>();
        foreach (var (eng, by) in tables)
        {
            foreach (var t in new[] { eng }.Concat(by.Values))
            {
                foreach (var kv in t.Where(kv => kv.Key.EndsWith("Hint", System.StringComparison.Ordinal) || kv.Key.EndsWith(".hint", System.StringComparison.Ordinal)))
                {
                    if (kv.Value.Contains('\n')) bad.Add(kv.Key);
                }
            }
        }
        Assert.Empty(bad);
    }

    [Fact]
    public void Measured_width_decides_when_known()
    {
        // #97 (test-040): the room chat's "Lounge players only" became "?" with room to spare — the estimate runs wide.
        const string hint = "Lounge players only";
        float estimate = HintFit.Width(hint, 20);
        float measured = estimate * 0.85f;
        float room = estimate * 0.9f;
        Assert.Equal(HintShape.Icon, HintFit.Choose(hint, room, 20));
        Assert.Equal(HintShape.Text, HintFit.ChooseMeasured(hint, room, measured, 20));
        Assert.Equal(HintShape.Icon, HintFit.ChooseMeasured(hint, measured - 1, measured, 20));
    }

    [Fact]
    public void Measured_width_keeps_the_other_rules()
    {
        Assert.Equal(HintShape.None, HintFit.ChooseMeasured("", 500, 10));
        Assert.Equal(HintShape.Icon, HintFit.ChooseMeasured("a\nb", 5000, 10));
        Assert.Equal(HintShape.Text, HintFit.ChooseMeasured("words", 0, 999)); // not laid out yet
        // No font to measure with: the estimate decides.
        Assert.Equal(HintFit.Choose("Anyone with SpireLounge", 100), HintFit.ChooseMeasured("Anyone with SpireLounge", 100, 0));
    }

    [Theory]
    [InlineData("eng", RangeMark.Dash)]
    [InlineData("deu", RangeMark.Dash)]
    [InlineData("rus", RangeMark.Dash)]
    [InlineData(null, RangeMark.Dash)]
    [InlineData("kor", RangeMark.Tilde)]
    [InlineData("zhs", RangeMark.Tilde)]
    [InlineData("zht", RangeMark.Tilde)]
    [InlineData("jpn", RangeMark.Tilde)]
    public void Range_mark_follows_the_language(string? language, string mark)
    {
        // #97 (test-040): Kreon's "~" is small and high in English; the CJK fonts draw it in the middle.
        Assert.Equal(mark, RangeMark.For(language));
    }

    [Fact]
    public void Quick_join_locked_matches_the_room_setup()
    {
        // #92 (test-039): the same words, same case, in the quick-join window as in the room setup and hosting settings.
        Assert.Equal(Strings.Eng["ASC.locked"], Strings.Eng["QUICK.asc.none"]);
        foreach (var (lang, t) in Strings.ByLanguage)
        {
            if (t.TryGetValue("QUICK.asc.none", out string? q) && t.TryGetValue("ASC.locked", out string? a)) Assert.True(q == a, lang);
        }
    }
}
