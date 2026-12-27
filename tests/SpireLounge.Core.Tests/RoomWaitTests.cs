using System;
using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>Waiting for a room (#199): which rooms count, which are announced, when the next look is, when it ends.</summary>
public class RoomWaitTests
{
    private const double Mid = 0.5; // the middle of the spread: exactly LookSeconds

    private static RoomInfo Room(ulong id, RoomGameMode mode = RoomGameMode.Standard, int asc = 0, bool random = true, bool listed = true,
        RoomStage stage = RoomStage.Lobby, ulong? host = null, string? language = null, int members = 1) => new()
    {
        LobbyId = id,
        Protocol = LobbyKeys.ProtocolVersion,
        Mode = mode,
        Ascension = asc,
        AllowsRandomMatch = random,
        Listed = listed,
        Stage = stage,
        Members = members,
        MaxMembers = 4,
        HostSteamId = host ?? 1000 + id,
        MemberLanguages = language == null ? Array.Empty<MemberLanguage>() : new[] { new MemberLanguage(host ?? 1000 + id, language) },
    };

    private static RoomEntry Entry(RoomInfo r, JoinVerdict v = JoinVerdict.Joinable, int? ping = 40) => new(r, new JoinCheck(v), ping);

    private static RoomEntry Entry(ulong id, JoinVerdict v = JoinVerdict.Joinable, int? ping = 40) => Entry(Room(id), v, ping);

    private static RoomWait Wait(MatchConditions? c = null, bool fromList = false) => new(new WaitRequest(c ?? MatchConditions.Any, fromList), 0, Mid);

    private static RoomEntry[] None => Array.Empty<RoomEntry>();

    // ───────────── which rooms ─────────────

    [Fact]
    public void AnnouncesARoomThatFits()
    {
        RoomWait w = Wait(new MatchConditions { Modes = new[] { RoomGameMode.Daily } });
        Assert.Null(w.ListArrived(new[] { Entry(Room(1)) }, 10, Mid));
        Assert.Empty(w.Open);
        WaitNotice? n = w.ListArrived(new[] { Entry(Room(1)), Entry(Room(2, RoomGameMode.Daily)) }, 40, Mid);
        Assert.Equal(2ul, n!.Room.Room.LobbyId);
        Assert.Equal(0, n.More);
        Assert.Single(w.Open);
    }

    [Theory]
    [InlineData(JoinVerdict.Mine)]
    [InlineData(JoinVerdict.Full)]
    [InlineData(JoinVerdict.AscensionLocked)]
    [InlineData(JoinVerdict.CharacterLocked)]
    [InlineData(JoinVerdict.ModsIncompatible)]
    [InlineData(JoinVerdict.GameVersionDiffers)]
    [InlineData(JoinVerdict.NoLoungeInfo)]
    public void RoomsThePlayerCannotJoin_AreNotAnnounced(JoinVerdict v)
    {
        RoomWait w = Wait(fromList: true);
        Assert.Null(w.ListArrived(new[] { Entry(1, v) }, 10, Mid));
        Assert.Empty(w.Open);
    }

    [Fact]
    public void ModSyncRooms_OnlyWhenAskedFor_AndAfterTheOthers()
    {
        RoomWait w = Wait(new MatchConditions { IncludeModSync = true });
        WaitNotice? n = w.ListArrived(new[] { Entry(1, JoinVerdict.NeedsModSync), Entry(2) }, 10, Mid);
        Assert.Equal(2ul, n!.Room.Room.LobbyId);
        Assert.Equal(1, n.More);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SavedRunRooms_AreLeftOut(bool fromList)
    {
        RoomWait w = Wait(fromList: fromList);
        Assert.Null(w.ListArrived(new[] { Entry(Room(2, stage: RoomStage.Loaded)) }, 10, Mid));
        Assert.Empty(w.Open);
    }

    /// <summary>The list shows a far room, with its ping; [Quick Join] sends nobody there.</summary>
    [Fact]
    public void AFarRoom_IsAnnouncedToAWaitFromTheListOnly()
    {
        RoomEntry[] rows = { Entry(1, ping: QuickJoin.MaxPingMs + 1) };
        RoomWait fromList = Wait(fromList: true), fromQuickJoin = Wait();
        Assert.Equal(QuickJoin.MaxPingMs + 1, fromList.ListArrived(rows, 10, Mid)!.Room.PingMs);
        Assert.Single(fromList.Open);
        Assert.Null(fromQuickJoin.ListArrived(rows, 10, Mid));
        Assert.Empty(fromQuickJoin.Open);
    }

    /// <summary>The first room tells the marker whether any can be walked into, so the nearer ones come first within their kind.</summary>
    [Fact]
    public void FarRooms_ComeAfterTheNearerOnesOfTheirKind()
    {
        const int far = QuickJoin.MaxPingMs + 50;
        RoomWait w = Wait(fromList: true);
        WaitNotice? n = w.ListArrived(new[]
        {
            Entry(1, ping: far), Entry(2, JoinVerdict.NeedsModSync, far), Entry(3, JoinVerdict.NeedsModSync), Entry(4), Entry(5, ping: null),
        }, 10, Mid);
        Assert.Equal(new ulong[] { 4, 5, 1, 3, 2 }, w.Open.Select(e => e.Room.LobbyId));
        Assert.Equal(4ul, n!.Room.Room.LobbyId);
        Assert.Equal(4, n.More);
    }

    [Theory]
    [InlineData(QuickJoin.MaxPingMs, false)]
    [InlineData(QuickJoin.MaxPingMs + 1, true)]
    [InlineData(null, false)]
    public void WhatIsFar(int? ping, bool far) => Assert.Equal(far, QuickJoin.IsFar(ping));

    public static TheoryData<string, RoomInfo, JoinVerdict> RoomsOnlyTheListShows() => new()
    {
        { "a friend's friends-only room", Room(1, listed: false), JoinVerdict.Joinable },
        { "random matching off", Room(1, random: false), JoinVerdict.Joinable },
        { "needs Match Mods", Room(1), JoinVerdict.NeedsModSync },
        { "all three", Room(1, listed: false, random: false), JoinVerdict.NeedsModSync },
    };

    /// <summary>A wait from the empty list is for whatever would end "No open rooms"; [Quick Join] sends nobody to these.</summary>
    [Theory]
    [MemberData(nameof(RoomsOnlyTheListShows))]
    public void WhatOnlyTheListShows_CountsForAWaitFromTheList(string what, RoomInfo room, JoinVerdict verdict)
    {
        RoomEntry[] rows = { Entry(room, verdict) };
        RoomWait fromList = Wait(fromList: true), fromQuickJoin = Wait();
        Assert.True(fromList.ListArrived(rows, 10, Mid) is { More: 0 }, what);
        Assert.Single(fromList.Open);
        Assert.Null(fromQuickJoin.ListArrived(rows, 10, Mid));
        Assert.Empty(fromQuickJoin.Open);
        Assert.Null(QuickJoin.Pick(rows, MatchConditions.Any).Room);
    }

    [Fact]
    public void AFullRoomThatNeedsMods_IsNotAnnounced()
    {
        RoomWait w = Wait(fromList: true);
        Assert.Null(w.ListArrived(new[] { Entry(Room(1, members: 4), JoinVerdict.NeedsModSync) }, 10, Mid));
        Assert.Empty(w.Open);
    }

    [Fact]
    public void AModSyncRoom_ComesAfterTheOthers_FromTheListToo()
    {
        WaitNotice? n = Wait(fromList: true).ListArrived(new[] { Entry(1, JoinVerdict.NeedsModSync), Entry(Room(2, listed: false)) }, 10, Mid);
        Assert.Equal(2ul, n!.Room.Room.LobbyId);
        Assert.Equal(1, n.More);
    }

    [Fact]
    public void ARoomWithoutAHostLanguage_DoesNotFitALanguageCondition()
    {
        RoomWait w = Wait(new MatchConditions { Languages = new[] { "kor" } });
        Assert.Null(w.ListArrived(new[] { Entry(Room(1)), Entry(Room(2, language: "eng")) }, 10, Mid));
        Assert.NotNull(w.ListArrived(new[] { Entry(Room(3, language: "kor")) }, 40, Mid));
    }

    [Fact]
    public void ARoomAJoinJustFailedInto_IsSkipped()
    {
        RoomWait w = Wait();
        Assert.Null(w.ListArrived(new[] { Entry(1) }, 10, Mid, id => id == 1));
        Assert.NotNull(w.ListArrived(new[] { Entry(1) }, 400, Mid, _ => false)); // never announced, so it is news now
    }

    // ───────────── once per room ─────────────

    [Fact]
    public void ARoomIsAnnouncedOnce_ButStaysOpen()
    {
        RoomWait w = Wait();
        Assert.NotNull(w.ListArrived(new[] { Entry(1) }, 10, Mid));
        Assert.Null(w.ListArrived(new[] { Entry(1) }, 40, Mid));
        Assert.Single(w.Open);
    }

    [Fact]
    public void ARoomThatFilledUpOrWentMissing_IsNotAnnouncedAgain()
    {
        RoomWait w = Wait();
        w.ListArrived(new[] { Entry(1) }, 10, Mid);
        Assert.Null(w.ListArrived(new[] { Entry(1, JoinVerdict.Full) }, 1000, Mid));
        Assert.Empty(w.Open);
        Assert.Null(w.ListArrived(None, 2000, Mid));
        Assert.Null(w.ListArrived(new[] { Entry(1) }, 3000, Mid));
        Assert.Single(w.Open);
    }

    [Fact]
    public void ARoomThatOpensUpLater_IsAnnouncedThen()
    {
        RoomWait w = Wait();
        Assert.Null(w.ListArrived(new[] { Entry(1, JoinVerdict.Full) }, 10, Mid));
        Assert.NotNull(w.ListArrived(new[] { Entry(1) }, 40, Mid));
    }

    [Fact]
    public void AHostReopeningTheirRoom_IsQuietForAWhile()
    {
        RoomWait w = Wait();
        w.ListArrived(new[] { Entry(Room(1, host: 7)) }, 10, Mid);
        Assert.Null(w.ListArrived(new[] { Entry(Room(2, host: 7)) }, 40, Mid));
        Assert.Single(w.Open);
        Assert.NotNull(w.ListArrived(new[] { Entry(Room(3, host: 7)) }, 10 + RoomWait.SameHostQuietSeconds, Mid));
    }

    [Fact]
    public void RoomsWithoutAKnownHost_DoNotSilenceEachOther()
    {
        RoomWait w = Wait();
        w.ListArrived(new[] { Entry(Room(1, host: 0)) }, 10, Mid);
        Assert.NotNull(w.ListArrived(new[] { Entry(Room(2, host: 0)) }, 70, Mid));
    }

    /// <summary>The host's id is what the room's data says: rooms with a new one (or none) every time must not ring every time.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RoomsOpenedOverAndOver_RingOnceAMinuteAtMost(bool otherHostEveryTime)
    {
        RoomWait w = Wait();
        var at = new System.Collections.Generic.List<int>();
        for (int t = 10; t <= 610; t += 10)
        {
            if (w.ListArrived(new[] { Entry(Room((ulong)t, host: otherHostEveryTime ? 5000 + (ulong)t : 0)) }, t, Mid) != null) at.Add(t);
        }
        Assert.Equal(11, at.Count); // 10, 70, 130 … 610
        Assert.All(at.Zip(at.Skip(1)), p => Assert.True(p.Second - p.First >= RoomWait.NoticeGapSeconds));
    }

    [Fact]
    public void RoomsThatOpenBetweenNotices_AreInTheNextOne()
    {
        RoomWait w = Wait();
        Assert.NotNull(w.ListArrived(new[] { Entry(1) }, 10, Mid));
        Assert.Null(w.ListArrived(new[] { Entry(1), Entry(2) }, 40, Mid));
        Assert.Equal(2, w.Open.Count);                                                                  // counted at once
        Assert.Null(w.ListArrived(new[] { Entry(1), Entry(3), Entry(2, JoinVerdict.Full) }, 65, Mid));
        WaitNotice? n = w.ListArrived(new[] { Entry(1), Entry(3), Entry(4), Entry(2, JoinVerdict.Full) }, 75, Mid);
        Assert.Equal(3ul, n!.Room.Room.LobbyId);
        Assert.Equal(1, n.More);
        Assert.Null(w.ListArrived(new[] { Entry(1), Entry(3), Entry(4) }, 200, Mid));                    // told
        Assert.Equal(2ul, w.ListArrived(new[] { Entry(1), Entry(2) }, 230, Mid)!.Room.Room.LobbyId); // never told: a seat freed again
    }

    [Fact]
    public void ABlockedHostsRooms_GoAtOnce()
    {
        RoomWait w = Wait();
        w.ListArrived(new[] { Entry(Room(1, host: 7)), Entry(Room(2, host: 8)) }, 10, Mid);
        Assert.False(w.Drop(e => e.Room.HostSteamId == 9));
        Assert.True(w.Drop(e => e.Room.HostSteamId == 7));
        Assert.Equal(2ul, w.Open.Single().Room.LobbyId);
    }

    /// <summary>What the notice says and what its button does are the room's of the last list, not of the one that rang.</summary>
    [Fact]
    public void TheNoticeOnScreen_FollowsItsRoom()
    {
        RoomWait w = Wait(fromList: true);
        WaitNotice shown = w.ListArrived(new[] { Entry(1), Entry(2) }, 10, Mid)!;
        Assert.Null(w.ListArrived(new[] { Entry(2), Entry(Room(1, members: 3), JoinVerdict.NeedsModSync) }, 20, Mid)); // no news
        WaitNotice now = w.Current(shown)!;
        Assert.Equal(1ul, now.Room.Room.LobbyId); // still the room it told of, though another is better now
        Assert.Equal((3, JoinVerdict.NeedsModSync, 1), (now.Room.Room.Members, now.Room.Check.Verdict, now.More));
    }

    [Fact]
    public void TheNoticeOnScreen_GoesWithItsRoom()
    {
        RoomWait w = Wait();
        WaitNotice shown = w.ListArrived(new[] { Entry(1), Entry(2) }, 10, Mid)!;
        w.ListArrived(new[] { Entry(1, JoinVerdict.Full), Entry(2) }, 20, Mid);
        Assert.Null(w.Current(shown)); // full
        w.ListArrived(new[] { Entry(1, JoinVerdict.NeedsModSync), Entry(2) }, 30, Mid);
        Assert.Null(w.Current(shown)); // needs mods, which this wait didn't ask for
        w.ListArrived(new[] { Entry(1), Entry(2) }, 40, Mid);
        Assert.NotNull(w.Current(shown));
        w.Drop(e => e.Room.LobbyId == 1);
        Assert.Null(w.Current(shown)); // blocked
    }

    [Fact]
    public void SeveralNewRooms_AreOneNotice()
    {
        RoomWait w = Wait();
        w.ListArrived(new[] { Entry(1) }, 10, Mid);
        WaitNotice? n = w.ListArrived(new[] { Entry(1), Entry(2), Entry(3), Entry(4) }, 70, Mid);
        Assert.Equal(2ul, n!.Room.Room.LobbyId);
        Assert.Equal(2, n.More);
        Assert.Equal(4, w.Open.Count);
    }

    // ───────────── when to look ─────────────

    [Fact]
    public void LooksAboutEveryThirtySeconds_SpreadOut()
    {
        Assert.Equal(25, RoomWait.Pause(0, 0));
        Assert.Equal(30, RoomWait.Pause(0, 0.5));
        Assert.Equal(35, RoomWait.Pause(0, 1));
        Assert.Equal(25, RoomWait.Pause(0, -3)); // a bad roll stays inside the spread
        Assert.Equal(35, RoomWait.Pause(0, 9));

        RoomWait w = Wait();
        Assert.False(w.ShouldLook(29));
        Assert.True(w.ShouldLook(30));
    }

    [Fact]
    public void OneSearchAtATime_AndALostAnswerDoesNotEndTheLooking()
    {
        RoomWait w = Wait();
        w.LookStarted(30);
        Assert.False(w.ShouldLook(60));
        Assert.True(w.ShouldLook(30 + RoomWait.SlowestLookSeconds));
    }

    [Fact]
    public void FailuresSlowItDown_AndAnAnswerSpeedsItUpAgain()
    {
        RoomWait w = Wait();
        w.LookFailed(100, Mid);
        Assert.False(w.ShouldLook(159));
        Assert.True(w.ShouldLook(160));
        w.LookFailed(200, Mid);
        Assert.True(w.ShouldLook(320));
        for (int i = 0; i < 50; i++) w.LookFailed(1000, Mid);
        Assert.True(w.ShouldLook(1000 + RoomWait.SlowestLookSeconds));
        w.ListArrived(None, 2000, Mid);
        Assert.True(w.ShouldLook(2030));
    }

    [Fact]
    public void AFailedSearch_KeepsWhatWasOpen()
    {
        RoomWait w = Wait();
        w.ListArrived(new[] { Entry(1) }, 10, Mid);
        w.LookFailed(40, Mid);
        Assert.Single(w.Open);
    }

    [Fact]
    public void WhileTheLoungeListRefreshes_TheWaitDoesNotSearch()
    {
        RoomWait w = Wait();
        for (int t = 10; t <= 600; t += 10)
        {
            Assert.False(w.ShouldLook(t));
            w.ListArrived(None, t, 0); // even with the shortest pause
        }
    }

    // ───────────── when it ends ─────────────

    [Fact]
    public void EndsInALobby_AndAfterThreeHours()
    {
        RoomWait w = new(new WaitRequest(MatchConditions.Any), 100, Mid);
        Assert.Equal(WaitEnd.None, w.EndNow(100, together: false));
        Assert.Equal(WaitEnd.Together, w.EndNow(100, together: true));
        Assert.Equal(WaitEnd.None, w.EndNow(100 + RoomWait.MaxSeconds - 1, together: false));
        Assert.Equal(WaitEnd.TimeUp, w.EndNow(100 + RoomWait.MaxSeconds, together: false));
        Assert.Equal(WaitEnd.Together, w.EndNow(100 + RoomWait.MaxSeconds, together: true));
    }

    // ───────────── the split of QuickJoin.Pick ─────────────

    [Fact]
    public void FittingCountsWhatPickCounts()
    {
        RoomEntry[] rows =
        {
            Entry(1), Entry(2, JoinVerdict.NeedsModSync), Entry(3, JoinVerdict.AscensionLocked), Entry(4, ping: 500), Entry(5), Entry(6, JoinVerdict.Full),
        };
        QuickJoinRooms found = QuickJoin.Fitting(rows, MatchConditions.Any, id => id == 5);
        QuickJoinPick pick = QuickJoin.Pick(rows, MatchConditions.Any, id => id == 5);
        Assert.Equal(new QuickJoinPick(rows[0], found.Count, found.NeedsModSync, found.TooFar, found.TooHigh, found.RecentlyFailed), pick);
        Assert.Equal((1, 1, 1, 1, 1), (found.Count, found.NeedsModSync, found.TooFar, found.TooHigh, found.RecentlyFailed));
        Assert.Equal(1ul, found.Joinable.Single().Room.LobbyId);
    }
}
