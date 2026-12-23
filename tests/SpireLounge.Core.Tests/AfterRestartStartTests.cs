using System;
using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#155: the player starts the game by hand, so no argument marks that start; the record is the next start's.</summary>
public class AfterRestartStartTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);

    private static RestartRecord JoinAndReopen() => new()
    {
        RequestedUtc = Now,
        Reason = "mods",
        Notes = new[]
        {
            PendingJoin.Create(5, "aa", "Room", Now).ToNote(),
            new AfterRestartNote(RoomReopens.Kind, "{}", Now + RoomReopens.Lifetime),
        },
    };

    [Fact]
    public void PlainStart_KeepsLiveNotes() =>
        Assert.Equal(new[] { "join", "reopen-room" }, RestartRecords.AtStartup(JoinAndReopen(), null, Now.AddMinutes(1)).Notes.Select(n => n.Kind));

    [Fact]
    public void OldNotesGo_TheRoomReopensForTenMinutes_TheJoinIsAskedForThirty()
    {
        Assert.Equal("join", Assert.Single(RestartRecords.AtStartup(JoinAndReopen(), null, Now.AddMinutes(10)).Notes).Kind);
        Assert.Empty(RestartRecords.AtStartup(JoinAndReopen(), null, Now.AddMinutes(30)).Notes);
    }

    [Fact]
    public void FromASteamInvite_OnlyAJoinToThatRoomStays()
    {
        Assert.Empty(RestartRecords.AtStartup(JoinAndReopen(), 6UL, Now).Notes);
        Assert.Equal("join", Assert.Single(RestartRecords.AtStartup(JoinAndReopen(), 5UL, Now).Notes).Kind);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(null, "--fullscreen")]
    [InlineData(null, "+connect_lobby")]
    [InlineData(null, "+connect_lobby", "x")]
    [InlineData(null, "+connect_lobby", "0")]
    [InlineData(111UL, "--fullscreen", "+connect_lobby", "111", "-x")]
    public void InvitedTo_ReadsSteamsArgument(ulong? lobby, params string[] args) => Assert.Equal(lobby, RestartRecords.InvitedTo(args));

    [Fact]
    public void AnOlderLoungesRecord_IsRead()
    {
        // 0.48.0 and before wrote a token and the old process id too, and no title.
        const string json = """
            {"Token":"abc","PreviousPid":7,"RequestedUtc":"2026-12-19T12:00:00+00:00","Reason":"mods",
             "Notes":[{"Kind":"join","Payload":"{\"Lobby\":\"5\",\"ModHash\":\"aa\"}","ExpiresUtc":"2026-12-19T12:05:00+00:00"}]}
            """;
        RestartRecord? r = RestartRecords.Parse(json);
        PendingJoin? join = PendingJoin.FromNote(Assert.Single(r!.Notes));
        Assert.Equal(5UL, join!.LobbyId);
        Assert.Equal("", join.Title);
    }

    [Fact]
    public void TheRoomTitle_IsAnotherPlayersText_CleanedOnTheWayInAndOut()
    {
        PendingJoin j = PendingJoin.Create(5, "aa", "  two\nlines\u202E " + new string('x', 500), Now);
        Assert.StartsWith("two lines", j.Title);
        Assert.DoesNotContain('\u202E', j.Title);
        Assert.Equal(TextSanitizer.CleanText(j.Title, LobbyLimits.TitleMaxChars), j.Title);
        // A record edited by hand.
        PendingJoin? edited = PendingJoin.FromNote(new AfterRestartNote(PendingJoin.Kind, """{"Lobby":"5","ModHash":"aa","Title":"a\nb"}""", Now));
        Assert.Equal("a b", edited!.Title);
    }
}
