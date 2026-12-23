using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#102: what the host writes into <c>sl.ch</c>.</summary>
public class RoomCharactersTests
{
    private const ulong Host = 76561190000000001, Guest = 76561190000000002, Third = 76561190000000003;

    [Fact]
    public void SeatOrder()
    {
        var seats = new[] { new SeatCharacter(Guest, 1, "SILENT"), new SeatCharacter(Host, 0, "IRONCLAD") };
        Assert.Equal(new[] { "IRONCLAD", "SILENT" }, RoomCharacters.Published(seats, new[] { Host, Guest }));
    }

    [Fact]
    public void PlayerSteamLetGoIsLeftOut()
    {
        var seats = new[] { new SeatCharacter(Host, 0, "IRONCLAD"), new SeatCharacter(Guest, 1, "IRONCLAD") };
        Assert.Equal(new[] { "IRONCLAD" }, RoomCharacters.Published(seats, new[] { Host }));
    }

    [Fact]
    public void SamePlayerTwiceCountsOnce()
    {
        var seats = new[] { new SeatCharacter(Host, 0, "IRONCLAD"), new SeatCharacter(Host, 1, "IRONCLAD") };
        Assert.Equal(new[] { "IRONCLAD" }, RoomCharacters.Published(seats, new[] { Host }));
    }

    [Fact]
    public void MemberWithoutSeatYet()
    {
        var seats = new[] { new SeatCharacter(Host, 0, "IRONCLAD") };
        Assert.Equal(new[] { "IRONCLAD" }, RoomCharacters.Published(seats, new[] { Host, Guest }));
    }

    [Fact]
    public void NoSteamMembersKeepsEverySeat()
    {
        var seats = new[] { new SeatCharacter(Host, 0, "IRONCLAD"), new SeatCharacter(Third, 2, "DEFECT") };
        Assert.Equal(new[] { "IRONCLAD", "DEFECT" }, RoomCharacters.Published(seats, System.Array.Empty<ulong>()));
    }

    [Fact]
    public void NoCharacterLeftOut()
    {
        var seats = new[] { new SeatCharacter(Host, 0, "IRONCLAD"), new SeatCharacter(Guest, 1, "") };
        Assert.Equal(new[] { "IRONCLAD" }, RoomCharacters.Published(seats, new[] { Host, Guest }));
    }
}
