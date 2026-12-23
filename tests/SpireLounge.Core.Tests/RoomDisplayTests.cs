using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

public class RoomDisplayTests
{
    [Theory]
    [InlineData(null, PingTier.Unknown)]
    [InlineData(-1, PingTier.Unknown)]
    [InlineData(0, PingTier.Good)]
    [InlineData(60, PingTier.Good)]
    [InlineData(61, PingTier.Fair)]
    [InlineData(120, PingTier.Fair)]
    [InlineData(121, PingTier.Poor)]
    [InlineData(900, PingTier.Poor)]
    public void PingTiers(int? ms, PingTier expected) => Assert.Equal(expected, RoomDisplay.Ping(ms));

    [Theory]
    [InlineData(2, 4, "2/4")]
    [InlineData(-1, 4, "0/4")]
    [InlineData(1, 0, "")]
    public void Players(int members, int max, string expected) => Assert.Equal(expected, RoomDisplay.Players(members, max));

    [Fact]
    public void ListWithOverflow_ShortListUnchanged() =>
        Assert.Equal("a, b", RoomDisplay.ListWithOverflow(new[] { "a", "b" }, 2));

    [Fact]
    public void ListWithOverflow_CountsTheRest() =>
        Assert.Equal("a, b, ... (+3)", RoomDisplay.ListWithOverflow(new[] { "a", "b", "c", "d", "e" }, 2));

    [Fact]
    public void ListWithOverflow_Empty() => Assert.Equal("", RoomDisplay.ListWithOverflow(System.Array.Empty<string>(), 3));

    // #102: test-041 showed "Ironclad, Ironclad" on a 1/4 row.
    [Fact]
    public void ShownCharacters_NoMoreThanPlayers() =>
        Assert.Equal(new[] { "IRONCLAD" }, RoomDisplay.ShownCharacters(new[] { "IRONCLAD", "IRONCLAD" }, 1));

    [Fact]
    public void ShownCharacters_KeepsFewerThanPlayers() =>
        Assert.Equal(new[] { "IRONCLAD" }, RoomDisplay.ShownCharacters(new[] { "IRONCLAD" }, 3)); // someone still joining

    [Fact]
    public void ShownCharacters_UnknownCountKeepsAll() =>
        Assert.Equal(new[] { "IRONCLAD", "SILENT" }, RoomDisplay.ShownCharacters(new[] { "IRONCLAD", "SILENT" }, 0));

    [Fact]
    public void ShownCharacters_SeatOrderKept() =>
        Assert.Equal(new[] { "SILENT", "IRONCLAD" }, RoomDisplay.ShownCharacters(new[] { "SILENT", "IRONCLAD", "DEFECT" }, 2));
}
