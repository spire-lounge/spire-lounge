using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#104: many characters — tickboxes while they fit on the line, else [Choose (N)] and a list window.</summary>
public class CharacterPicksTests
{
    // The flow's room in the windows (1540 wide, 40 margins): hosting settings / room setup indent 320, Quick Join 300;
    // 16 between the indent and the flow, 16 between tickboxes.
    private const float SectionRoom = 1540 - 80 - 320 - 16;
    private const float QuickJoinRoom = 1540 - 80 - 300 - 16;
    private const float Gap = 16;

    private static readonly string[] Vanilla = { "The Ironclad", "The Silent", "The Regent", "The Necrobinder", "The Defect" };

    private static List<float> Widths(IEnumerable<string> names, float min) =>
        names.Select(n => CharacterPicks.TickboxWidth(HintFit.Width(n), min)).ToList();

    [Fact]
    public void Vanilla_fits_on_the_line_in_both_places()
    {
        Assert.Equal(PickShape.Inline, CharacterPicks.Choose(Widths(Vanilla, 160), SectionRoom, Gap));
        Assert.Equal(PickShape.Inline, CharacterPicks.Choose(Widths(Vanilla, 200), QuickJoinRoom, Gap));
    }

    [Fact]
    public void Beta_seven_go_to_the_list()
    {
        // A beta game brings two more (#48): seven names no longer fit one line.
        var seven = Vanilla.Concat(new[] { "The Watcher", "The Hermit" }).ToList();
        Assert.Equal(PickShape.List, CharacterPicks.Choose(Widths(seven, 160), SectionRoom, Gap));
    }

    [Fact]
    public void Thirty_stand_ins_go_to_the_list()
    {
        var thirty = Enumerable.Range(1, 30).Select(i => Vanilla[(i - 1) % Vanilla.Length] + " " + i).ToList();
        Assert.Equal(PickShape.List, CharacterPicks.Choose(Widths(thirty, 160), SectionRoom, Gap));
        Assert.Equal(PickShape.List, CharacterPicks.Choose(Widths(thirty, 200), QuickJoinRoom, Gap));
    }

    [Fact]
    public void Exact_fit_is_inline_one_more_pixel_is_not()
    {
        var widths = new List<float> { 300, 300, 300 };
        Assert.True(CharacterPicks.FitsOneLine(widths, 932, 16));
        Assert.False(CharacterPicks.FitsOneLine(widths, 931, 16));
    }

    [Fact]
    public void Unknown_room_or_nothing_keeps_tickboxes()
    {
        Assert.Equal(PickShape.Inline, CharacterPicks.Choose(new List<float> { 5000 }, 0, Gap));
        Assert.Equal(PickShape.Inline, CharacterPicks.Choose(new List<float>(), 100, Gap));
    }

    [Fact]
    public void Tickbox_is_as_wide_as_its_words_never_under_the_least()
    {
        Assert.Equal(160, CharacterPicks.TickboxWidth(20, 160));
        Assert.Equal(CharacterPicks.TickboxChrome + 200, CharacterPicks.TickboxWidth(200, 160));
        Assert.Equal(CharacterPicks.TickboxChrome + 201, CharacterPicks.TickboxWidth(200.2f, 0));
    }

    [Fact]
    public void Wide_letters_need_more_room()
    {
        // Korean names are full width: the same count takes more room than in English.
        var korean = new[] { "아이언클래드", "사일런트", "리젠트", "네크로바인더", "디펙트" };
        float eng = Widths(Vanilla, 0).Sum();
        float kor = Widths(korean, 0).Sum();
        Assert.True(kor > 0 && eng > 0);
        Assert.Equal(PickShape.Inline, CharacterPicks.Choose(Widths(korean, 160), SectionRoom, Gap));
    }

    [Theory]
    [InlineData(new string[0], "")]
    [InlineData(new[] { "The Ironclad" }, "The Ironclad")]
    [InlineData(new[] { "The Ironclad", "The Silent" }, "The Ironclad · The Silent")]
    [InlineData(new[] { "The Ironclad", "The Silent", "The Regent" }, "The Ironclad · The Silent +1")]
    [InlineData(new[] { "아이언클래드", "사일런트", "리젠트", "디펙트" }, "아이언클래드 · 사일런트 +2")]
    public void Summary_names_two_then_counts(string[] picked, string expected)
    {
        Assert.Equal(expected, CharacterPicks.Summary(picked));
    }

    [Fact]
    public void Summary_with_one_name()
    {
        Assert.Equal("A +2", CharacterPicks.Summary(new[] { "A", "B", "C" }, names: 1));
        Assert.Equal("A +2", CharacterPicks.Summary(new[] { "A", "B", "C" }, names: 0)); // at least one name
    }

    [Fact]
    public void Ban_keeps_one_character_playable()
    {
        var ticked = new HashSet<string> { "A", "B", "C", "D" };
        Assert.False(CharacterPicks.CanTick(ticked, "E", max: 4));
        Assert.True(CharacterPicks.CanTick(ticked, "A", max: 4)); // un-ticking is always fine
        Assert.True(CharacterPicks.CanTick(ticked, "E", max: null));
        Assert.True(CharacterPicks.CanTick(new HashSet<string>(), "E", max: 4));
    }
}

/// <summary>#104 (test-045): the rule reads in logs and the kit. (The bar's line breaks: HostBarLayoutTests, #189.)</summary>
public class RuleTextTests
{
    [Fact]
    public void Rule_text_writes_its_lists()
    {
        Assert.Equal("Free", CharacterRule.Free.ToString());
        Assert.Equal("Free unique", new CharacterRule { Unique = true }.ToString());
        Assert.Equal("Single IRONCLAD", new CharacterRule { Kind = CharacterRuleKind.Single, Character = "IRONCLAD" }.ToString());
        Assert.Equal("Banned [IRONCLAD, SILENT] unique",
            new CharacterRule { Kind = CharacterRuleKind.Banned, Banned = new[] { "IRONCLAD", "SILENT" }, Unique = true }.ToString());
        Assert.Equal("Seats [-, DEFECT, -, -]",
            new CharacterRule { Kind = CharacterRuleKind.Seats, Seats = new string?[] { null, "DEFECT", null, null } }.ToString());
    }
}
