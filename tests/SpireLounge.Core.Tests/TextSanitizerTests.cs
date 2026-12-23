using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

public class TextSanitizerTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData("plain", "plain")]
    [InlineData("  a   b  ", "a b")]
    [InlineData("line1\nline2\r\nline3", "line1 line2 line3")]
    [InlineData("tab\there", "tab here")]
    [InlineData("bell\u0007", "bell")]
    [InlineData("rlo‮evil", "rloevil")]          // bidi override
    [InlineData("zero​width", "zerowidth")]      // zero-width space (format)
    [InlineData("puax", "puax")]                // private use
    [InlineData("[url=x]link[/url]", "[url=x]link[/url]")] // kept: rendered as plain text, never as BBCode
    [InlineData("한글 제목 ✓", "한글 제목 ✓")]
    public void CleanText(string? input, string expected)
    {
        Assert.Equal(expected, TextSanitizer.CleanText(input, 40));
    }

    [Fact]
    public void CleanText_DropsLoneSurrogates()
    {
        Assert.Equal("ab", TextSanitizer.CleanText("a\uD800b", 40));
        Assert.Equal("ab", TextSanitizer.CleanText("a\uDC00b", 40));
    }

    [Fact]
    public void CleanText_TruncatesByTextElement_NotByCodeUnit()
    {
        string emoji = "😀"; // 2 UTF-16 code units
        string s = string.Concat(System.Linq.Enumerable.Repeat(emoji, 50));
        string r = TextSanitizer.CleanText(s, 40);
        Assert.Equal(40, TextSanitizer.TextLength(r));
        Assert.Equal(80, r.Length);
    }

    [Fact]
    public void CleanText_TruncationDoesNotLeaveTrailingSpace()
    {
        Assert.Equal("abc", TextSanitizer.CleanText("abc def", 4));
    }

    [Theory]
    [InlineData("BaseLib", true)]
    [InlineData("my.mod-name_2", true)]
    [InlineData("", false)]
    [InlineData("has space", false)]
    [InlineData("semi;colon", false)]
    [InlineData("pipe|char", false)]
    [InlineData("한글", false)]
    public void ModIds(string id, bool valid)
    {
        Assert.Equal(valid, TextSanitizer.IsValidModId(id));
    }

    [Theory]
    [InlineData("v0.111.1", true)]
    [InlineData("0.115.0-beta+3", true)]
    [InlineData("v1 x", false)]
    [InlineData("", false)]
    public void GameVersions(string v, bool valid)
    {
        Assert.Equal(valid, TextSanitizer.IsValidGameVersion(v));
    }
}
