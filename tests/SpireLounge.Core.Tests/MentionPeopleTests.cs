using System;
using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core.Chat;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>Who in a lobby the chat's "@" list offers (#215).</summary>
public class MentionPeopleTests
{
    private const ulong Me = 1, Host = 2, Friend = 3, Blocked = 4, SentAway = 5, NoLounge = 6, NoLoungeSeen = 7, Unnamed = 8, Plain = 9;

    private static readonly ulong[] Members = { Me, Host, Friend, Blocked, SentAway, NoLounge, NoLoungeSeen, Unnamed, Plain, 0 };

    private static ChatLog Log(params ulong[] senders)
    {
        var log = new ChatLog();
        foreach (ulong s in senders) log.Add(ChatEntryKind.Message, s, "x", "hi", 0, DateTime.UnixEpoch, folded: false);
        return log;
    }

    private static List<MentionPerson> Of(bool roomTab, ChatLog? log = null, Func<ulong, bool>? hasLounge = null, ulong host = Host) =>
        MentionPeople.Of(Members, Me, host, roomTab, (log ?? new ChatLog()).All,
            muted: id => id is Blocked or SentAway,
            hasLounge ?? (id => id is not (NoLounge or NoLoungeSeen)),
            friend: id => id == Friend,
            name: id => id == Unnamed ? "" : "p" + id);

    private static string Names(IEnumerable<MentionPerson> people) => string.Join(",", people.Select(p => p.Name));

    [Fact]
    public void RoomTab_NotMe_NotTheMuted_NotWhoCantSeeIt() => Assert.Equal("p2,p3,p9", Names(Of(roomTab: true)));

    [Fact]
    public void OtherTabs_AreTheLoungesOwn_NobodyIsAskedForIt() =>
        Assert.Equal("p2,p3,p6,p7,p9", Names(Of(roomTab: false, hasLounge: _ => throw new InvalidOperationException())));

    [Fact]
    public void WhoHasALine_HasTheLounge() => Assert.Equal("p2,p3,p7,p9", Names(Of(roomTab: true, Log(NoLoungeSeen))));

    [Fact]
    public void AMutedOne_StaysOut_WithALineToo()
    {
        Assert.Equal("p2,p3,p9", Names(Of(roomTab: true, Log(Blocked, SentAway))));
        Assert.DoesNotContain("p4", Names(Of(roomTab: false, Log(Blocked))));
        Assert.DoesNotContain("p5", Names(Of(roomTab: false, Log(SentAway))));
    }

    [Fact]
    public void Marks_AndTheNewestLine()
    {
        ChatLog log = Log(Plain, Friend, Plain);
        log.Add(ChatEntryKind.Notice, Host, "x", "joined", 0, DateTime.UnixEpoch, folded: false); // a note is no line of theirs
        Dictionary<string, MentionPerson> people = Of(roomTab: true, log).ToDictionary(p => p.Name);
        Assert.Equal(new MentionPerson("p2", Host: true, Id: Host), people["p2"]);
        Assert.Equal(new MentionPerson("p3", Friend: true, LastSpoke: log.All[1].Seq, Id: Friend), people["p3"]);
        Assert.Equal(new MentionPerson("p9", LastSpoke: log.All[2].Seq, Id: Plain), people["p9"]);
        Assert.DoesNotContain(Of(roomTab: false, host: 0), p => p.Host);
    }
}
