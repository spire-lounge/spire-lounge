using System;
using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>
/// #71: the host's language on the list and as a quick-join condition, and the room's sent-away marks that
/// show a player sent away the room as ✖ before they try.
/// </summary>
public class HostLanguageAndKickMarkTests
{
    private const ulong Host = 76561190000000001;
    private const ulong Guest = 76561190000000002;
    private const ulong Third = 76561190000000003;
    private const ulong Lobby = 109775241000000001;

    private static RoomInfo Room(ulong id, string? hostLang, int asc = 0, RoomGameMode mode = RoomGameMode.Standard, params MemberLanguage[] others) => new()
    {
        LobbyId = id,
        Protocol = LobbyKeys.ProtocolVersion,
        Mode = mode,
        Ascension = asc,
        Members = 1 + others.Length,
        MaxMembers = 4,
        HostSteamId = 1000 + id,
        MemberLanguages = (hostLang != null ? new[] { new MemberLanguage(1000 + id, hostLang) } : Array.Empty<MemberLanguage>()).Concat(others).ToList(),
    };

    private static RoomEntry Entry(RoomInfo r, JoinVerdict v = JoinVerdict.Joinable, int? ping = 40) => new(r, new JoinCheck(v), ping);

    private static LocalProfile Me(ulong id = Guest) => new() { SteamId = id, GameVersion = "v0.111.1", DbHash = 7 };

    private static RoomInfo Joinable(ulong lobby) => new()
    {
        LobbyId = lobby,
        Protocol = LobbyKeys.ProtocolVersion,
        HostSteamId = Host,
        GameVersion = "v0.111.1",
        DbHash = 7,
        ModHash = LobbyCodec.ComputeModHash(Array.Empty<ModEntry>(), 7),
        Members = 1,
        MaxMembers = 4,
        HeartbeatUnix = 1000,
    };

    // ───────────── host language ─────────────

    [Fact]
    public void HostLanguage_IsTheHostsEntry_NotTheFirstPlayers()
    {
        RoomInfo r = Room(1, null, others: new[] { new MemberLanguage(Guest, "eng") });
        Assert.Null(r.HostLanguage); // only a guest published one: the host's is unknown
        RoomInfo withHost = r with { MemberLanguages = new[] { new MemberLanguage(Guest, "eng"), new MemberLanguage(1001, "kor") } };
        Assert.Equal("kor", withHost.HostLanguage);
    }

    [Fact]
    public void HostLanguage_ComesThroughTheLobbyData()
    {
        HostSnapshot s = LobbyCodecTests.Snapshot() with
        {
            MemberLanguages = new[] { new MemberLanguage(LobbyCodecTests.Snapshot().HostSteamId, "jpn"), new MemberLanguage(Guest, "eng") },
        };
        RoomInfo r = LobbyCodec.Decode(9, LobbyCodec.Encode(s))!;
        Assert.Equal("jpn", r.HostLanguage);
        Assert.Equal("JA", MemberLanguages.Label(r.HostLanguage));
    }

    [Fact]
    public void HostLanguage_OlderHost_None()
    {
        RoomInfo r = LobbyCodec.Decode(9, LobbyCodec.Encode(LobbyCodecTests.Snapshot()))!;
        Assert.Null(r.HostLanguage);
        Assert.Equal("", MemberLanguages.Label(r.HostLanguage)); // the row shows nothing
    }

    // ───────────── quick join: language condition ─────────────

    [Fact]
    public void Language_Any_TakesEveryRoom_EvenWithoutALanguage()
    {
        Assert.True(RoomMatch.Matches(Room(1, "kor"), MatchConditions.Any));
        Assert.True(RoomMatch.Matches(Room(2, null), MatchConditions.Any));
    }

    [Fact]
    public void Language_OrInsideTheKind()
    {
        var c = new MatchConditions { Languages = new[] { "kor", "jpn" } };
        Assert.True(RoomMatch.Matches(Room(1, "kor"), c));
        Assert.True(RoomMatch.Matches(Room(2, "jpn"), c));
        Assert.False(RoomMatch.Matches(Room(3, "eng"), c));
        Assert.False(RoomMatch.Matches(Room(4, null), c)); // an older host: nothing says it speaks Korean
    }

    [Fact]
    public void Language_ComparesTheHost_NotThePlayers()
    {
        var c = new MatchConditions { Languages = new[] { "kor" } };
        Assert.False(RoomMatch.Matches(Room(1, "eng", others: new MemberLanguage(Guest, "kor")), c));
    }

    [Fact]
    public void Language_AndWithTheOtherKinds()
    {
        var c = new MatchConditions { Languages = new[] { "kor" }, Modes = new[] { RoomGameMode.Custom }, MinAscension = 3 };
        Assert.True(RoomMatch.Matches(Room(1, "kor", 4, RoomGameMode.Custom), c));
        Assert.False(RoomMatch.Matches(Room(2, "kor", 4, RoomGameMode.Standard), c));
        Assert.False(RoomMatch.Matches(Room(3, "kor", 2, RoomGameMode.Custom), c));
        Assert.False(RoomMatch.Matches(Room(4, "eng", 4, RoomGameMode.Custom), c));
    }

    [Fact]
    public void Language_NotAny()
    {
        Assert.False(new MatchConditions { Languages = new[] { "kor" } }.IsAny);
    }

    [Fact]
    public void Normalize_KeepsTheGamesLanguages_InItsOrder_OnceEach()
    {
        MatchConditions n = RoomMatch.Normalize(new MatchConditions { Languages = new[] { "kor", "xyz", "eng", "kor", "KOR", "" } }, 10);
        Assert.Equal(new[] { "eng", "kor" }, n.Languages);
        Assert.Empty(RoomMatch.Normalize(new MatchConditions { Languages = null! }, 10).Languages); // an edited settings file
    }

    [Fact]
    public void Equality_SeesTheLanguages()
    {
        var a = new MatchConditions { Languages = new[] { "kor" } };
        Assert.Equal(a, new MatchConditions { Languages = new[] { "kor" } });
        Assert.NotEqual(a, new MatchConditions { Languages = new[] { "eng" } });
        Assert.NotEqual(a, MatchConditions.Any);
    }

    [Fact]
    public void Remembered_LanguagesSurviveJson()
    {
        var c = new MatchConditions { Languages = new[] { "kor", "jpn" }, MinAscension = 2 };
        string json = System.Text.Json.JsonSerializer.Serialize(c);
        MatchConditions back = System.Text.Json.JsonSerializer.Deserialize<MatchConditions>(json)!;
        Assert.Equal(c, back);
        // A file from before #71 has no languages: any.
        MatchConditions old = System.Text.Json.JsonSerializer.Deserialize<MatchConditions>("{\"MinAscension\":1}")!;
        Assert.Empty(RoomMatch.Normalize(old, 10).Languages);
    }

    [Fact]
    public void Pick_LeavesOutOtherLanguages_AndCountsOnlyTheFitting()
    {
        var rows = new[]
        {
            Entry(Room(1, "eng"), ping: 10),
            Entry(Room(2, "kor"), ping: 50),
            Entry(Room(3, null), ping: 20),
            Entry(Room(4, "kor"), JoinVerdict.Kicked, ping: 5), // sent away: never a candidate
        };
        QuickJoinPick p = QuickJoin.Pick(rows, new MatchConditions { Languages = new[] { "kor" } }, draw: _ => 0);
        Assert.Equal(1, p.Candidates);
        Assert.Equal(2ul, p.Room!.Room.LobbyId);
        Assert.Equal(3, QuickJoin.Pick(rows, MatchConditions.Any, draw: _ => 0).Candidates);
    }

    [Fact]
    public void HostingWithTheConditions_IgnoresTheLanguage()
    {
        // "Host one like this" opens in the player's own game language whatever was asked for.
        var c = new MatchConditions { Languages = new[] { "jpn" }, Modes = new[] { RoomGameMode.Standard } };
        Assert.Equal(RoomGameMode.Standard, RoomMatch.HostMode(c));
        Assert.Null(RoomMatch.HostRule(c, "RANDOM_CHARACTER"));
    }

    // ───────────── sent-away marks ─────────────

    [Fact]
    public void Mark_IsEightHex_AndDependsOnTheLobby()
    {
        string a = KickMarks.Mark(Lobby, Guest);
        Assert.Matches("^[0-9a-f]{8}$", a);
        Assert.Equal(a, KickMarks.Mark(Lobby, Guest));
        Assert.NotEqual(a, KickMarks.Mark(Lobby + 1, Guest)); // another room: another mark
        Assert.NotEqual(a, KickMarks.Mark(Lobby, Third));
        Assert.DoesNotContain(Guest.ToString(), KickMarks.Encode(Lobby, new[] { Guest })!);
    }

    [Fact]
    public void Encode_NewestOnes_UpToTheCap()
    {
        Assert.Null(KickMarks.Encode(Lobby, Array.Empty<ulong>()));
        Assert.Null(KickMarks.Encode(Lobby, null));
        Assert.Null(KickMarks.Encode(0, new[] { Guest })); // no lobby id: no marks
        Assert.Null(KickMarks.Encode(Lobby, new ulong[] { 0 }));

        List<ulong> many = Enumerable.Range(1, KickMarks.MaxPublished + 4).Select(i => (ulong)i).ToList();
        string text = KickMarks.Encode(Lobby, many)!;
        IReadOnlyList<string> marks = KickMarks.Decode(text);
        Assert.Equal(KickMarks.MaxPublished, marks.Count);
        Assert.DoesNotContain(KickMarks.Mark(Lobby, 1), marks); // the oldest go first
        Assert.Contains(KickMarks.Mark(Lobby, (ulong)many.Count), marks);
        Assert.True(text.Length <= KickMarks.MaxEncodedChars);
    }

    [Theory]
    [InlineData("zzzzzzzz")]
    [InlineData("ABCDEF12")] // capitals: not what a host writes
    [InlineData("abc")]
    [InlineData("abcdef123")]
    public void Decode_DoesNotTrustTheHost(string text)
    {
        Assert.Empty(KickMarks.Decode(text));
    }

    [Fact]
    public void Decode_DropsRepeats_AndTooLong()
    {
        Assert.Single(KickMarks.Decode("0123abcd,0123abcd,,"));
        Assert.Empty(KickMarks.Decode(string.Join(",", Enumerable.Repeat("0123abcd", 40))));
        Assert.Empty(KickMarks.Decode(null));
    }

    [Fact]
    public void Codec_CarriesTheMarks()
    {
        HostSnapshot s = LobbyCodecTests.Snapshot() with { LobbyId = Lobby, Kicked = new[] { Guest } };
        Dictionary<string, string> data = LobbyCodec.Encode(s);
        Assert.True(data.ContainsKey(LobbyKeys.Kicked));
        RoomInfo r = LobbyCodec.Decode(Lobby, data)!;
        Assert.True(KickMarks.SentAway(r, Guest));
        Assert.False(KickMarks.SentAway(r, Third));
        Assert.False(KickMarks.SentAway(r, 0));
        Assert.False(LobbyCodec.Encode(LobbyCodecTests.Snapshot()).ContainsKey(LobbyKeys.Kicked)); // nobody sent away: no key
    }

    [Fact]
    public void Verdict_SentAway_BlocksBeforeEverythingButOwnRoom()
    {
        RoomInfo r = Joinable(Lobby) with { KickedMarks = new[] { KickMarks.Mark(Lobby, Guest) } };
        Assert.Equal(JoinVerdict.Kicked, Compatibility.Evaluate(r, Me()).Verdict);
        Assert.Equal(JoinVerdict.Joinable, Compatibility.Evaluate(r, Me(Third)).Verdict);
        Assert.Equal(JoinVerdict.Kicked, Compatibility.Evaluate(r with { GameVersion = "v0.112.0" }, Me()).Verdict);
        Assert.Equal(JoinVerdict.Kicked, Compatibility.Evaluate(r with { Members = 4 }, Me()).Verdict);
        Assert.False(Compatibility.Evaluate(r, Me()).CanJoin);
        Assert.Equal(StatusBadge.Blocked, StatusBadges.Of(JoinVerdict.Kicked));
    }

    [Fact]
    public void Verdict_ANewRoomOfTheSameHost_IsOpenAgain()
    {
        // The marks are for one lobby: the same host's next room (a new lobby id) doesn't match them.
        RoomInfo again = Joinable(Lobby + 7) with { KickedMarks = new[] { KickMarks.Mark(Lobby, Guest) } };
        Assert.Equal(JoinVerdict.Joinable, Compatibility.Evaluate(again, Me()).Verdict);
    }

    [Fact]
    public void List_PutsASentAwayRoom_Last()
    {
        RoomInfo kicked = Joinable(Lobby) with { KickedMarks = new[] { KickMarks.Mark(Lobby, Guest) } };
        RoomInfo other = Joinable(Lobby + 1) with { HostSteamId = Third, GameVersion = "v0.110.0" }; // ✖ other version
        RoomListView view = RoomList.Build(new[] { kicked, other }, Me(), 1000, _ => 30, showOtherVersions: true);
        Assert.Equal(new[] { JoinVerdict.GameVersionDiffers, JoinVerdict.Kicked }, view.Rows.Select(e => e.Check.Verdict));
    }
}
