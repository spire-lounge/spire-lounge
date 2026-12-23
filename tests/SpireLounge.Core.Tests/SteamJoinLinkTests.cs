using System.Linq;
using SpireLounge.Core;
using SpireLounge.Localization;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#163: the hosting settings' and the lobby bar's [Copy Link].</summary>
public class SteamJoinLinkTests
{
    [Fact]
    public void TheLinkIsSteamsOwnJoinLink_AndNothingElse()
    {
        Assert.Equal("steam://joinlobby/2868840/109775243200006491/76561190000000150", SteamJoinLink.For(109775243200006491, 76561190000000150));
    }

    [Fact]
    public void NoLobbyOrNoHost_NoLink()
    {
        Assert.Null(SteamJoinLink.For(0, 76561190000000150));
        Assert.Null(SteamJoinLink.For(109775243200006491, 0));
    }

    /// <summary>The two copy buttons never read the same, written out or as the bar's one word, in any language.</summary>
    [Fact]
    public void CodeAndLinkReadDifferently_InEveryLanguage()
    {
        Assert.Equal(15, Strings.ByLanguage.Count);
        foreach (var table in Strings.ByLanguage.Values.Append(Strings.Eng))
        {
            Assert.NotEqual(table["HOST.copyCode"], table["HOST.copyLink"]);
            Assert.NotEqual(table["HOST.word.code"], table["HOST.word.link"]);
            Assert.True(table["HOST.word.link"].Length <= 8, table["HOST.word.link"]); // the bar: one short word after the picture
            Assert.False(string.IsNullOrWhiteSpace(table["HOST.link"]));
        }
    }
}
