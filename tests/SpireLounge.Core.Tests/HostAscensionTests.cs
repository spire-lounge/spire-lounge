using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

public class HostAscensionTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(5, 5)]
    [InlineData(10, 10)]
    [InlineData(20, 10)] // the game stops at 10
    [InlineData(-1, 0)]
    public void Top_IsTheUnlockWithinTheGamesRange(int unlocked, int top)
    {
        Assert.Equal(top, HostAscensions.Top(unlocked));
    }

    [Theory]
    [InlineData(3, 10, 3)]  // the last choice
    [InlineData(7, 4, 4)]   // capped by the unlock, like NAscensionPanel.Initialize: min(max, preferred)
    [InlineData(5, 0, 0)]   // nothing unlocked
    [InlineData(-2, 10, 0)] // a broken save value
    public void Start_IsTheLastChoiceCappedByTheUnlock(int preferred, int unlocked, int start)
    {
        Assert.Equal(start, HostAscensions.Start(preferred, unlocked));
    }

    [Theory]
    [InlineData(RoomGameMode.Standard, RoomStage.Lobby, AscensionSource.Host)]
    [InlineData(RoomGameMode.Custom, RoomStage.Lobby, AscensionSource.Host)] // the custom screen has the same panel
    [InlineData(RoomGameMode.Daily, RoomStage.Lobby, AscensionSource.Daily)]
    [InlineData(RoomGameMode.Standard, RoomStage.Loaded, AscensionSource.Save)]
    [InlineData(RoomGameMode.Daily, RoomStage.Loaded, AscensionSource.Save)]
    [InlineData(RoomGameMode.Custom, RoomStage.Loaded, AscensionSource.Save)]
    public void Source_HostPicksOnlyInNewStandardAndCustomRuns(RoomGameMode mode, RoomStage stage, AscensionSource source)
    {
        Assert.Equal(source, HostAscensions.Source(mode, stage));
    }

    [Fact]
    public void ForSetup_DailyHasNone_OthersKeepTheChoiceWithinTheUnlock()
    {
        Assert.Null(HostAscensions.ForSetup(5, RoomGameMode.Daily, 10));
        Assert.Equal(5, HostAscensions.ForSetup(5, null, 10)); // mode chosen next: daily ignores it there
        Assert.Equal(5, HostAscensions.ForSetup(5, RoomGameMode.Custom, 10));
        Assert.Equal(2, HostAscensions.ForSetup(5, RoomGameMode.Standard, 2));
        Assert.Equal(0, HostAscensions.ForSetup(-1, RoomGameMode.Standard, 2));
    }

    [Fact]
    public void ForReopen_OnlyWhenTheHostSetIt()
    {
        Assert.Equal(7, HostAscensions.ForReopen(RoomGameMode.Standard, 7));
        Assert.Equal(10, HostAscensions.ForReopen(RoomGameMode.Custom, 15));
        Assert.Null(HostAscensions.ForReopen(RoomGameMode.Daily, 3));
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(1, "A1")]
    [InlineData(10, "A10")]
    public void StatusTag_ShowsOnlyAboveZero(int ascension, string? tag)
    {
        Assert.Equal(tag, HostAscensions.StatusTag(ascension));
    }

    [Fact]
    public void Reopen_CarriesTheAscension()
    {
        var reopen = new RoomReopen(RoomGameMode.Standard, RoomVisibility.Lounge, "", Ascension: 6);
        RoomReopen? back = RoomReopens.Parse(RoomReopens.Serialize(reopen));
        Assert.Equal(6, back?.Ascension);
        Assert.Equal(6, RoomSetups.FromReopen(back!).Ascension);
    }

    [Fact]
    public void Reopen_OldNoteWithoutAscension_KeepsTheLastChoice()
    {
        // A note written by 0.17 has no Ascension: the game's own last choice decides, as before.
        RoomReopen? r = RoomReopens.Parse("{\"Mode\":\"Standard\",\"Visibility\":\"Lounge\",\"Title\":\"a\"}");
        Assert.NotNull(r);
        Assert.Null(r!.Ascension);
        Assert.Null(RoomSetups.FromReopen(r).Ascension);
    }

    [Theory]
    [InlineData("{\"Mode\":\"Standard\",\"Visibility\":\"Lounge\",\"Title\":\"a\",\"Ascension\":40}", 10)]
    [InlineData("{\"Mode\":\"Custom\",\"Visibility\":\"Lounge\",\"Title\":\"a\",\"Ascension\":-3}", 0)]
    [InlineData("{\"Mode\":\"Daily\",\"Visibility\":\"Lounge\",\"Title\":\"a\",\"Ascension\":4}", null)]
    public void Reopen_OddAscension_IsBounded(string payload, int? ascension)
    {
        Assert.Equal(ascension, RoomReopens.Parse(payload)?.Ascension);
    }
}
