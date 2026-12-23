using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

public class AscensionGateTests
{
    [Theory]
    [InlineData(10, 3, true)]   // the issue's case: A3 into an A10 room
    [InlineData(2, 0, true)]    // test-032: the Mac (0) into the desktop's A2 room
    [InlineData(2, 1, true)]
    [InlineData(2, 2, false)]   // unlocked exactly the room's ascension
    [InlineData(2, 5, false)]
    [InlineData(0, 0, false)]   // an A0 room takes everyone
    public void RoomWithoutLowerUnlocks_TurnsAwayBelowItsAscension(int room, int unlock, bool turnedAway)
    {
        Assert.Equal(turnedAway, AscensionGate.TurnsAway(allowLower: false, room, unlock));
    }

    [Theory]
    [InlineData(10, 3)]
    [InlineData(2, 0)]
    [InlineData(0, 0)]
    public void RoomThatTakesLowerUnlocks_TurnsNobodyAway(int room, int unlock)
    {
        Assert.False(AscensionGate.TurnsAway(allowLower: true, room, unlock));
    }

    [Fact]
    public void OddValuesAreBounded()
    {
        Assert.False(AscensionGate.TurnsAway(false, -1, 0));  // no room below 0
        Assert.True(AscensionGate.TurnsAway(false, 1, -5));   // a broken unlock counts as 0
        Assert.False(AscensionGate.TurnsAway(false, 25, 10)); // the game stops at 10
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(10)]
    public void RejectText_RoundTrips(int room)
    {
        Assert.Equal(room, AscensionGate.ReadRejectText(AscensionGate.RejectText(room)));
    }

    [Fact]
    public void RejectText_IsAnEnglishSentence()
    {
        Assert.Equal("This room plays Ascension 10. Unlock multiplayer Ascension 10 to join.", AscensionGate.RejectText(10));
        Assert.Equal(AscensionGate.RejectText(10), AscensionGate.RejectText(99)); // bounded
    }

    [Fact]
    public void RejectText_FitsSteamsCloseText()
    {
        for (int a = 0; a <= RoomMatch.MaxAscension; a++) Assert.True(AscensionGate.FitsCloseText(a), "A" + a);
    }

    [Fact]
    public void ReadsTheTextInsideTheGamesErrorString()
    {
        // NetErrorInfo.GetErrorString for a Steam close: "{reason} - {close text}"; 1107 has no enum name.
        Assert.Equal(10, AscensionGate.ReadRejectText("1107 - " + AscensionGate.RejectText(10)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1107 - This room requires the SpireLounge mod.")] // #32's text is not this one
    [InlineData("This room plays Ascension 10. Unlock multiplayer Ascension 3 to join.")] // the two numbers differ
    [InlineData("This room plays Ascension 11. Unlock multiplayer Ascension 11 to join.")] // above the game's 10
    [InlineData("This room plays Ascension x. Unlock multiplayer Ascension x to join.")]
    public void OtherTextsAreNotAnAscensionTurnAway(string? text)
    {
        Assert.Null(AscensionGate.ReadRejectText(text));
    }

    [Fact]
    public void Tag()
    {
        Assert.Equal("A3", AscensionGate.Tag(3));
        Assert.Equal("A0", AscensionGate.Tag(-2));
        Assert.Equal("A10", AscensionGate.Tag(12));
    }
}
