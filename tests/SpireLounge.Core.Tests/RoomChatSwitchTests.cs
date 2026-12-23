using System.Collections.Generic;
using SpireLounge.Core;
using SpireLounge.Core.Chat;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>
/// #151: the room's chat switch (<c>sl.rc</c>) — one switch for the room chat and "ask the host", off for a new room,
/// on for a room of an older Lounge, and judged by the receiver.
/// </summary>
public class RoomChatSwitchTests
{
    private const ulong Lobby = 109775241000000001;
    private const ulong Host = 76561190000000001;
    private const ulong Me = 76561190000000002;
    private const ulong AskLobby = 109775241000000777;

    // ───────────── the key ─────────────

    [Theory]
    [InlineData("1", true)]
    [InlineData("0", false)]
    [InlineData("", true)]       // no key: a host older than #151
    [InlineData(null, true)]
    [InlineData("garbage", true)]
    [InlineData("00", true)]     // only the exact "0" turns it off
    public void Read_OnlyZeroIsOff(string? value, bool on) => Assert.Equal(on, RoomChat.Read(value));

    [Fact]
    public void Wire_IsOneOrZero_AndReadsBack()
    {
        Assert.Equal("1", RoomChat.Wire(true));
        Assert.Equal("0", RoomChat.Wire(false));
        Assert.True(RoomChat.Read(RoomChat.Wire(true)));
        Assert.False(RoomChat.Read(RoomChat.Wire(false)));
        Assert.Equal("sl.rc", LobbyKeys.RoomChat);
    }

    [Theory]
    [InlineData(true, "1")]
    [InlineData(false, "0")]
    public void Codec_WritesTheSwitch_AndReadsItBack(bool on, string wire)
    {
        Dictionary<string, string> data = LobbyCodec.Encode(LobbyCodecTests.Snapshot() with { RoomChat = on });
        Assert.Equal(wire, data[LobbyKeys.RoomChat]);
        Assert.Equal(on, LobbyCodec.Decode(5, data)!.RoomChat);
    }

    [Fact]
    public void Codec_NewRoomSnapshot_IsOff()
    {
        Dictionary<string, string> data = LobbyCodec.Encode(LobbyCodecTests.Snapshot());
        Assert.Equal("0", data[LobbyKeys.RoomChat]);
        Assert.False(LobbyCodec.Decode(5, data)!.RoomChat);
    }

    [Fact]
    public void Codec_OldRoomWithoutTheKey_ChatsAsBefore()
    {
        Dictionary<string, string> data = LobbyCodec.Encode(LobbyCodecTests.Snapshot());
        data.Remove(LobbyKeys.RoomChat);
        Assert.True(LobbyCodec.Decode(5, data)!.RoomChat);
        Assert.True(new RoomInfo { LobbyId = 5, Protocol = 1 }.RoomChat); // a friend's room without Lounge data too
    }

    // ───────────── new room, setup, reopen ─────────────

    [Fact]
    public void NewRoom_IsOff_Everywhere()
    {
        Assert.False(RoomChat.NewRoom);
        Assert.False(new RoomSetup(RoomVisibility.Lounge, "").RoomChat);
        Assert.False(RoomSetups.Plan(new RoomSetup(RoomVisibility.Lounge, ""), RoomGameMode.Standard, RoomStage.Lobby).RoomChat);
        Assert.False(new RoomReopen(RoomGameMode.Standard, RoomVisibility.Lounge, "").RoomChat);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Setup_CarriesTheSwitch_IntoTheLobby(bool on)
    {
        RoomSetupPlan plan = RoomSetups.Plan(new RoomSetup(RoomVisibility.FriendsOnly, "", RoomChat: on), RoomGameMode.Daily, RoomStage.Lobby);
        Assert.Equal(on, plan.RoomChat);
    }

    [Fact]
    public void Reopen_KeepsTheSwitch_ThroughTheNoteAndTheSetup()
    {
        var reopen = new RoomReopen(RoomGameMode.Standard, RoomVisibility.Lounge, "Night run", "K7QM2X", RoomChat: true);
        RoomReopen back = RoomReopens.Parse(RoomReopens.Serialize(reopen))!;
        Assert.True(back.RoomChat);
        Assert.True(RoomSetups.FromReopen(back).RoomChat);
        Assert.True(RoomSetups.Plan(RoomSetups.FromReopen(back), RoomGameMode.Standard, RoomStage.Lobby).RoomChat);
    }

    [Fact]
    public void Reopen_NoteFromAnOlderLounge_IsOff()
    {
        // 0.47.x wrote no RoomChat: the reopened room starts like any new room.
        RoomReopen? r = RoomReopens.Parse("{\"Mode\":\"Standard\",\"Visibility\":\"Lounge\",\"Title\":\"x\",\"Code\":\"K7QM2X\",\"RandomMatch\":true}");
        Assert.NotNull(r);
        Assert.False(r!.RoomChat);
        Assert.False(RoomSetups.FromReopen(r).RoomChat);
    }

    // ───────────── who sees the tab, which lines count ─────────────

    [Theory]
    [InlineData(0UL, null, "1", false)]     // no lobby: off
    [InlineData(Lobby, null, "1", true)]
    [InlineData(Lobby, null, "0", false)]
    [InlineData(Lobby, null, "", true)]     // an older host's room
    [InlineData(Lobby, true, "0", true)]    // the host's own value wins (no wait for Steam's echo)
    [InlineData(Lobby, false, "1", false)]
    public void IsOn_HostValueElseLobbyData(ulong lobby, bool? host, string data, bool on) =>
        Assert.Equal(on, RoomChat.IsOn(lobby, host, data));

    [Theory]
    [InlineData(Lobby, true, false, false, true)]   // waiting room, on
    [InlineData(Lobby, false, false, true, false)]  // waiting room, the host turned it off
    [InlineData(Lobby, true, true, true, true)]     // run, on, chat during runs
    [InlineData(Lobby, true, true, false, false)]   // run, the player's own "chat during runs" off
    [InlineData(Lobby, false, true, true, false)]   // run, the room's switch off
    [InlineData(0UL, true, false, true, false)]
    public void TabShows_NeedsTheSwitchAndThePlayersOwnOptions(ulong lobby, bool on, bool inRun, bool chatInRuns, bool shows) =>
        Assert.Equal(shows, RoomChat.TabShows(lobby, on, inRun, chatInRuns));

    [Fact]
    public void Accepts_DropsRoomLines_OnlyInARoomWhoseChatIsOff()
    {
        Assert.False(RoomChat.Accepts(ChatChannelKind.Room, switchOn: false));
        Assert.True(RoomChat.Accepts(ChatChannelKind.Room, switchOn: true));
        // The Lounge chat rooms are outside any room; the ask lobby closes with the switch (its own check).
        Assert.True(RoomChat.Accepts(ChatChannelKind.Lounge, switchOn: false));
        Assert.True(RoomChat.Accepts(ChatChannelKind.Ask, switchOn: false));
    }

    // ───────────── ask the host ─────────────

    [Theory]
    [InlineData(true, true, RoomVisibility.Lounge, true)]
    [InlineData(true, false, RoomVisibility.Lounge, false)]   // #151: the room's switch off: no questions
    [InlineData(false, true, RoomVisibility.Lounge, false)]   // the host doesn't use chat
    [InlineData(true, true, RoomVisibility.FriendsOnly, false)]
    [InlineData(true, true, RoomVisibility.CodeOnly, true)]
    public void HostTakesQuestions_FollowsTheSwitch(bool chat, bool on, RoomVisibility v, bool open) =>
        Assert.Equal(open, RoomChat.HostTakesQuestions(chat, on, v, inRun: false, lobbyAlive: true));

    [Fact]
    public void HostTakesQuestions_NeverInARun()
    {
        Assert.False(RoomChat.HostTakesQuestions(true, true, RoomVisibility.Lounge, inRun: true, lobbyAlive: true));
        Assert.False(RoomChat.HostTakesQuestions(true, true, RoomVisibility.Lounge, inRun: false, lobbyAlive: false));
    }

    [Fact]
    public void ClosedLine_CountsFromTheRoomsHost_EvenAfterTheyLeft()
    {
        // The host sends Closed and leaves; Steam may already name the guest as the owner when it arrives.
        Assert.True(AskChat.FromRoomHost(Host, Host));
        Assert.False(AskChat.FromOwner(Host, owner: Me));     // the old check dropped it ("Host left" instead)
        Assert.False(AskChat.FromRoomHost(Me, Host));         // nobody else can close or send away
        Assert.False(AskChat.FromRoomHost(0, Host));
        Assert.False(AskChat.FromRoomHost(Host, 0));
    }

    [Theory]
    [InlineData(-1L, 100_000L, false)]   // the host owns the ask lobby
    [InlineData(10_000L, 10_000L, false)] // just seen: wait for a Closed line
    [InlineData(10_000L, 12_999L, false)]
    [InlineData(10_000L, 13_000L, true)]  // no Closed line came: the host left
    public void HostGone_OnlyAfterTheGrace(long lostAt, long now, bool gone) =>
        Assert.Equal(gone, AskChat.HostGone(lostAt, now));

    private static RoomInfo AskRoom(bool on) => new() { LobbyId = Lobby, Protocol = 1, HostSteamId = Host, ChatLobby = AskLobby, RoomChat = on };

    [Fact]
    public void CanAsk_OnlyWhenTheRoomsSwitchIsOn()
    {
        Assert.True(RoomChat.CanAsk(AskRoom(true), Me, sentMeAway: false, chatEnabled: true));
        Assert.False(RoomChat.CanAsk(AskRoom(false), Me, sentMeAway: false, chatEnabled: true)); // a stale sl.chat with the switch off
        Assert.False(RoomChat.CanAsk(AskRoom(true) with { ChatLobby = 0 }, Me, false, true));
        Assert.False(RoomChat.CanAsk(AskRoom(true), Host, false, true));       // my own room
        Assert.False(RoomChat.CanAsk(AskRoom(true), Me, true, true));          // the host sent me away
        Assert.False(RoomChat.CanAsk(AskRoom(true), Me, false, false));        // I don't use chat
        Assert.False(RoomChat.CanAsk(AskRoom(true) with { HostSteamId = 0 }, Me, false, true));
    }
}
