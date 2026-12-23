using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#48: character names inside sentences, wrapped tickbox lines for the controller, the host's Steam status.</summary>
public class PolishTests
{
    // ───────────── names inside sentences ─────────────

    [Theory]
    [InlineData("The Ironclad", "eng", "the Ironclad")]
    [InlineData("The Necrobinder", "eng", "the Necrobinder")]
    [InlineData("Random", "eng", "Random")]
    [InlineData("Theodore", "eng", "Theodore")] // a modded name that only starts with the letters
    [InlineData("The", "eng", "The")]
    [InlineData("The ", "eng", "The ")]
    [InlineData("the Silent", "eng", "the Silent")]
    [InlineData("The Ironclad", "kor", "The Ironclad")] // a modded character with no translation, in another language
    [InlineData("아이언클래드", "kor", "아이언클래드")]
    [InlineData("铁甲战士", "zhs", "铁甲战士")]
    [InlineData("アイアンクラッド", "jpn", "アイアンクラッド")]
    [InlineData("", "eng", "")]
    public void InSentence_lowers_only_the_english_article(string name, string language, string expected)
    {
        Assert.Equal(expected, CharacterNames.InSentence(name, language));
    }

    // ───────────── wrapped lines ─────────────

    [Fact]
    public void Lines_before_layout_are_one_line()
    {
        List<List<int>> lines = FocusGrid.Lines(new float[] { 0, 0, 0, 0, 0 });
        Assert.Single(lines);
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, lines[0]);
    }

    [Fact]
    public void Ten_characters_four_to_a_line_make_three_lines()
    {
        float[] tops = Enumerable.Range(0, 10).Select(i => (float)(i / 4 * 60)).ToArray();
        List<List<int>> lines = FocusGrid.Lines(tops);
        Assert.Equal(3, lines.Count);
        Assert.Equal(new[] { 0, 1, 2, 3 }, lines[0]);
        Assert.Equal(new[] { 4, 5, 6, 7 }, lines[1]);
        Assert.Equal(new[] { 8, 9 }, lines[2]);
    }

    [Fact]
    public void Lines_allow_small_differences_and_stay_top_to_bottom()
    {
        List<List<int>> lines = FocusGrid.Lines(new float[] { 64, 0.5f, 1, 63 });
        Assert.Equal(2, lines.Count);
        Assert.Equal(new[] { 1, 2 }, lines[0]);
        Assert.Equal(new[] { 0, 3 }, lines[1]);
    }

    [Fact]
    public void Lines_of_nothing_are_none()
    {
        Assert.Empty(FocusGrid.Lines(new float[0]));
    }

    [Theory]
    [InlineData(2, 4, 2)]
    [InlineData(3, 2, 1)] // a shorter last line: its last control
    [InlineData(0, 1, 0)]
    [InlineData(5, 0, 0)]
    [InlineData(-1, 3, 0)]
    public void Column_keeps_the_column_or_the_last_control(int column, int count, int expected)
    {
        Assert.Equal(expected, FocusGrid.Column(column, count));
    }

    // ───────────── Steam status ─────────────

    [Theory]
    [InlineData(SteamPresence.Invisible, true)]
    [InlineData(SteamPresence.Offline, true)]
    [InlineData(SteamPresence.Online, false)]
    [InlineData(SteamPresence.Away, false)]
    [InlineData(SteamPresence.Busy, false)]
    [InlineData(SteamPresence.Snooze, false)]
    [InlineData(SteamPresence.LookingToPlay, false)]
    public void Invisible_and_offline_hide_the_room_from_friends(int state, bool hides)
    {
        Assert.Equal(hides, SteamPresence.HidesFromFriends(state));
    }
}
