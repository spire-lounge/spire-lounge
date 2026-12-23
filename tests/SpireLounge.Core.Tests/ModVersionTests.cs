using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

public class ModVersionTests
{
    [Theory]
    [InlineData("1.0.0", "1.0.1", -1)]
    [InlineData("1.10.0", "1.9.0", 1)]           // numeric, not text
    [InlineData("0.115.0.3", "0.115.0.2", 1)]    // four parts (UndoAndRestart; the game's SemanticVersion rejects these)
    [InlineData("0.115.0.3", "0.115.1", -1)]
    [InlineData("1.2", "1.2.0", 0)]              // missing parts are 0 (but the handshake still sees two different mods)
    [InlineData("v1.2.0", "1.2.0", 0)]
    [InlineData("1.2.0+build7", "1.2.0+build9", 0)] // build metadata ignored
    [InlineData("1.0.0-beta", "1.0.0", -1)]      // pre-release before release
    [InlineData("1.0.0", "1.0.0-rc.1", 1)]
    [InlineData("1.0.0-alpha", "1.0.0-beta", -1)]
    [InlineData("1.0.0-beta.2", "1.0.0-beta.11", -1)]
    [InlineData("1.0.0-1", "1.0.0-alpha", -1)]   // numbers before words
    [InlineData("1.0.0-alpha", "1.0.0-alpha.1", -1)]
    public void Orders(string a, string b, int expected)
    {
        Assert.Equal(expected, ModVersion.Compare(a, b));
        Assert.Equal(-expected, ModVersion.Compare(b, a));
    }

    [Theory]
    [InlineData("")]
    [InlineData("latest")]
    [InlineData("1.x")]
    [InlineData("1..2")]
    [InlineData("1.0.0-")]
    public void Unreadable_CannotBeOrdered(string v)
    {
        Assert.False(ModVersion.CanOrder(v));
        Assert.Null(ModVersion.Compare(v, "1.0.0"));
        Assert.Null(ModVersion.Compare("1.0.0", v));
    }
}
