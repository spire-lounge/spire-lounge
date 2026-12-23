using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#16: default titles in the reader's language, and rooms kept through one missed search.</summary>
public class RoomListPolishTests
{
    private static readonly string[] Templates = { "{name}'s room", "{name}의 방", "{name}的房间", "{name}のルーム" };

    // ───────────────────────────── titles ─────────────────────────────

    [Fact]
    public void Display_EmptyTitle_IsTheDefault_InTheReadersLanguage()
    {
        Assert.Equal("Ironside's room", RoomTitle.Display("", "Ironside", "{name}'s room"));
        Assert.Equal("Ironside의 방", RoomTitle.Display("", "Ironside", "{name}의 방"));
    }

    [Fact]
    public void Display_WrittenTitle_IsShownAsWritten()
    {
        Assert.Equal("A20 heart run", RoomTitle.Display("A20 heart run", "Ironside", "{name}'s room"));
    }

    [Fact]
    public void Display_NoTitleAndNoName_IsEmpty()
    {
        Assert.Equal("", RoomTitle.Display("", "", "{name}'s room"));
    }

    [Fact]
    public void Default_IsCutToTheTitleLength()
    {
        string name = new string('x', LobbyLimits.HostNameMaxChars);
        Assert.True(RoomTitle.Default(name, "{name}'s room").Length <= LobbyLimits.TitleMaxChars);
    }

    [Fact]
    public void IsDefault_EmptyOrTheDefaultInAnyLanguage()
    {
        Assert.True(RoomTitle.IsDefault("", "Ironside", Templates));
        Assert.True(RoomTitle.IsDefault("   ", "Ironside", Templates));
        Assert.True(RoomTitle.IsDefault("Ironside's room", "Ironside", Templates));
        Assert.True(RoomTitle.IsDefault("Ironside의 방", "Ironside", Templates));
        Assert.True(RoomTitle.IsDefault("Ironside的房间", "Ironside", Templates));
    }

    [Fact]
    public void IsDefault_NotForOwnTitles_OrSomeoneElsesName()
    {
        Assert.False(RoomTitle.IsDefault("Ironside의 방2222", "Ironside", Templates));
        Assert.False(RoomTitle.IsDefault("Ashwren's room", "Ironside", Templates));
        Assert.False(RoomTitle.IsDefault("Chill run", "Ironside", Templates));
    }

    [Fact]
    public void IsDefault_IgnoresTemplatesWithoutTheName()
    {
        Assert.False(RoomTitle.IsDefault("Room", "Ironside", new[] { "Room" }));
    }

    [Fact]
    public void EmptyTitle_SurvivesTheLobbyCodec()
    {
        var data = LobbyCodec.Encode(LobbyCodecTests.Snapshot() with { Title = "" });
        Assert.Equal("", LobbyCodec.Decode(1, data)!.Title);
    }

    // ───────────────────────────── presence ─────────────────────────────

    private const long Now = 1_797_310_100;

    private static RoomInfo Room(ulong id, long heartbeat = Now - 5) =>
        new() { LobbyId = id, Protocol = 1, HeartbeatUnix = heartbeat };

    private static ulong[] Ids(IEnumerable<RoomInfo> rooms) => rooms.Select(r => r.LobbyId).OrderBy(x => x).ToArray();

    [Fact]
    public void Presence_KeepsARoom_ThroughOneMissedSearch()
    {
        var p = new RoomPresence();
        Assert.Equal(new ulong[] { 1, 2 }, Ids(p.Apply(new[] { Room(1), Room(2) }, Now, out _)));

        List<RoomInfo> second = p.Apply(new[] { Room(1) }, Now + 10, out List<RoomInfo> carried);
        Assert.Equal(new ulong[] { 1, 2 }, Ids(second));
        Assert.Equal(new ulong[] { 2 }, Ids(carried));
    }

    [Fact]
    public void Presence_DropsARoom_MissingTwiceInARow()
    {
        var p = new RoomPresence();
        p.Apply(new[] { Room(1), Room(2) }, Now, out _);
        p.Apply(new[] { Room(1) }, Now + 10, out _);
        List<RoomInfo> third = p.Apply(new[] { Room(1) }, Now + 20, out List<RoomInfo> carried);
        Assert.Equal(new ulong[] { 1 }, Ids(third));
        Assert.Empty(carried);
    }

    [Fact]
    public void Presence_ObservedPattern_ShowsTheRoomEveryTime()
    {
        // test-002: Steam returned 1 → 0 → 1 → 1 → 1 → 0 → 1 → 1 for one public room.
        var p = new RoomPresence();
        bool[] returned = { true, false, true, true, true, false, true, true };
        for (int i = 0; i < returned.Length; i++)
        {
            List<RoomInfo> shown = p.Apply(returned[i] ? new[] { Room(1, Now + i * 10 - 5) } : new RoomInfo[0], Now + i * 10, out _);
            Assert.Equal(new ulong[] { 1 }, Ids(shown));
        }
    }

    [Fact]
    public void Presence_AMissThenBack_ResetsTheCount()
    {
        var p = new RoomPresence();
        p.Apply(new[] { Room(1) }, Now, out _);
        p.Apply(new RoomInfo[0], Now + 10, out _);
        p.Apply(new[] { Room(1) }, Now + 20, out _);
        Assert.Equal(new ulong[] { 1 }, Ids(p.Apply(new RoomInfo[0], Now + 30, out _)));
    }

    [Fact]
    public void Presence_NeverCarries_AStaleRoom_OrOneSeenLongAgo()
    {
        var p = new RoomPresence();
        p.Apply(new[] { Room(1, heartbeat: Now - LobbyLimits.HeartbeatStaleSeconds + 5) }, Now, out _);
        Assert.Empty(p.Apply(new RoomInfo[0], Now + 10, out _)); // heartbeat now older than the stale limit

        var q = new RoomPresence();
        q.Apply(new[] { Room(2) }, Now, out _);
        Assert.Empty(q.Apply(new RoomInfo[0], Now + RoomPresence.MaxCarrySeconds + 1, out _)); // the list was closed meanwhile
    }

    [Fact]
    public void Presence_CarriesTheLastResult_NotAnOlderOne()
    {
        var p = new RoomPresence();
        p.Apply(new[] { Room(1) with { Members = 1 } }, Now, out _);
        p.Apply(new[] { Room(1) with { Members = 3 } }, Now + 10, out _);
        RoomInfo kept = Assert.Single(p.Apply(new RoomInfo[0], Now + 20, out _));
        Assert.Equal(3, kept.Members);
    }

    [Fact]
    public void Presence_Forget_DropsAtOnce()
    {
        var p = new RoomPresence();
        p.Apply(new[] { Room(1) }, Now, out _);
        p.Forget(1);
        Assert.Empty(p.Apply(new RoomInfo[0], Now + 10, out _));
    }
}
