using System;
using System.Collections.Generic;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

public class AfterRestartTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    private static RestartRecord Record(params AfterRestartNote[] notes) => new()
    {
        RequestedUtc = Now,
        Reason = "mods",
        Notes = notes,
    };

    [Fact]
    public void Record_RoundTrips()
    {
        RestartRecord r = Record(PendingJoin.Create(109775243200000736UL, "1a2b3c4d", "Room", Now).ToNote(), new AfterRestartNote("reopen-room", "{\"x\":1}", Now.AddMinutes(2)));
        RestartRecord? back = RestartRecords.Parse(RestartRecords.Serialize(r));
        Assert.NotNull(back);
        Assert.Equal(Now, back!.RequestedUtc);
        Assert.Equal("mods", back.Reason);
        Assert.Equal(2, back.Notes.Count);
        Assert.Equal("reopen-room", back.Notes[1].Kind);
        Assert.Equal("{\"x\":1}", back.Notes[1].Payload);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"Reason\":\"mods\"}")]
    [InlineData("[1,2]")]
    public void Parse_Garbage_IsNull(string? text) => Assert.Null(RestartRecords.Parse(text));

    [Fact]
    public void Take_ReturnsOnceAndKeepsOtherKinds()
    {
        RestartRecord r = Record(PendingJoin.Create(5, "aa", "Room", Now).ToNote(), new AfterRestartNote("reopen-room", "{}", Now.AddMinutes(5)));
        (AfterRestartNote? note, RestartRecord rest) = RestartRecords.Take(r, PendingJoin.Kind, Now.AddSeconds(10));
        Assert.NotNull(note);
        Assert.Single(rest.Notes);
        Assert.Equal("reopen-room", rest.Notes[0].Kind);
        (AfterRestartNote? again, _) = RestartRecords.Take(rest, PendingJoin.Kind, Now.AddSeconds(11));
        Assert.Null(again);
    }

    [Fact]
    public void Take_Expired_IsNullAndDropped()
    {
        RestartRecord r = Record(PendingJoin.Create(5, "aa", "Room", Now).ToNote(), new AfterRestartNote("other", "{}", Now.AddMinutes(1)));
        (AfterRestartNote? note, RestartRecord rest) = RestartRecords.Take(r, PendingJoin.Kind, Now.AddMinutes(30));
        Assert.Null(note);
        Assert.Empty(rest.Notes); // "other" expired too
    }

    [Fact]
    public void PendingJoin_RoundTripsThroughANote()
    {
        PendingJoin j = PendingJoin.Create(109775243200000736UL, "deadbeef", "Room", Now);
        Assert.Equal(Now + PendingJoin.Lifetime, j.ExpiresUtc);
        PendingJoin? back = PendingJoin.FromNote(j.ToNote());
        Assert.Equal(j, back);
        Assert.False(j.IsExpired(Now.AddMinutes(29)));
        Assert.True(j.IsExpired(Now.AddMinutes(30)));
    }

    [Fact]
    public void PendingJoin_FromOtherNotes_IsNull()
    {
        Assert.Null(PendingJoin.FromNote(null));
        Assert.Null(PendingJoin.FromNote(new AfterRestartNote("reopen-room", "{}", Now)));
        Assert.Null(PendingJoin.FromNote(new AfterRestartNote(PendingJoin.Kind, "garbage", Now)));
        Assert.Null(PendingJoin.FromNote(new AfterRestartNote(PendingJoin.Kind, "{\"Lobby\":\"0\"}", Now)));
        Assert.Null(PendingJoin.FromNote(new AfterRestartNote(PendingJoin.Kind, "{\"Lobby\":\"-5\"}", Now)));
    }
}
