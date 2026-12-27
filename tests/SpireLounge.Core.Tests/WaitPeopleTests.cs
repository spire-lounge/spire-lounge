using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>Waiting players and each other (#199): what they publish, how they are counted, who is told of whom, the early look.</summary>
public class WaitPeopleTests
{
    private const string Beta = "v0.115.0", Public = "v0.111.1", Mods = "a1b2c3d4";

    private static MatchConditions Asc(int min, int? max) => new() { MinAscension = min, MaxAscension = max };

    private static MatchConditions Mode(params RoomGameMode[] modes) => new() { Modes = modes };

    private static WaitAd Ad(MatchConditions? c = null, string version = Beta, int unlocked = 10, string mods = Mods) => new(version, c ?? MatchConditions.Any, unlocked, mods);

    private static WaitHost Me(MatchConditions? c = null, int preferred = 0, int unlocked = 10, string language = "kor", string version = Beta, string mods = Mods, bool canMatch = true) =>
        new(c ?? MatchConditions.Any, version, mods, language, preferred, unlocked, canMatch);

    private static bool Told(MatchConditions theirs, WaitHost me, int? ping = 40, int unlocked = 10, string mods = Mods, string version = Beta) =>
        WaitOverlap.WouldBeTold(Ad(theirs, version, unlocked, mods), me, ping);

    // ───────────── what a waiting player publishes ─────────────

    public static IEnumerable<object[]> SomeConditions() => new[]
    {
        MatchConditions.Any,
        Mode(RoomGameMode.Standard, RoomGameMode.Daily),
        Mode(RoomGameMode.Blitz, RoomGameMode.Dread, RoomGameMode.Custom),
        Asc(3, null),
        Asc(0, 4),
        Asc(10, null),
        new MatchConditions { CharacterRule = CharacterCondition.NoRule },
        new MatchConditions { CharacterRule = CharacterCondition.AllRandom, IncludeModSync = true },
        new MatchConditions { CharacterRule = CharacterCondition.OnlyCharacter },
        new MatchConditions { CharacterRule = CharacterCondition.OnlyCharacter, Characters = new[] { "IRONCLAD", "Mod-Char_2" }, Languages = new[] { "kor", "eng" } },
        new MatchConditions { Languages = MemberLanguages.Known.ToArray() },
    }.Select(c => new object[] { c });

    [Theory]
    [MemberData(nameof(SomeConditions))]
    public void WhatIsPublished_ReadsBackTheSame(MatchConditions c)
    {
        WaitAd ad = Ad(RoomMatch.Normalize(c, 10), unlocked: 7);
        string wire = WaitAdCodec.Encode(ad);
        Assert.InRange(wire.Length, 1, WaitAdCodec.MaxLength);
        Assert.Equal(ad, WaitAdCodec.Decode(wire));
    }

    [Fact]
    public void TheWire_IsAsDocumented()
    {
        var c = new MatchConditions
        {
            Modes = new[] { RoomGameMode.Standard, RoomGameMode.Daily }, MinAscension = 2, MaxAscension = 9, CharacterRule = CharacterCondition.OnlyCharacter,
            Characters = new[] { "IRONCLAD", "SILENT" }, Languages = new[] { "kor", "eng" }, IncludeModSync = true,
        };
        Assert.Equal("1|v0.115.0|standard.daily|2-9|10|only|IRONCLAD.SILENT|eng.kor|m|a1b2c3d4", WaitAdCodec.Encode(Ad(c)));
        Assert.Equal("1|v0.115.0||0-|10|||||a1b2c3d4", WaitAdCodec.Encode(Ad()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("|||||||||")]
    [InlineData("hello")]
    [InlineData("2|v0.115.0||0-|10|||||a1b2c3d4")]              // another format
    [InlineData("1|v0.115.0||0-|10||||")]                       // too few fields
    [InlineData("1|||0-|10|||||a1b2c3d4")]                      // no version
    [InlineData("1|v0.1 15||0-|10|||||a1b2c3d4")]
    [InlineData("1|v0.115.0-with-a-name-that-is-far-too-long||0-|10|||||a1b2c3d4")]
    [InlineData("1|v0.115.0|chess|0-|10|||||a1b2c3d4")]         // narrowed to a mode this build doesn't know: not "any"
    [InlineData("1|v0.115.0|standard..daily|0-|10|||||a1b2c3d4")]
    [InlineData("1|v0.115.0||5|10|||||a1b2c3d4")]
    [InlineData("1|v0.115.0||5-3|10|||||a1b2c3d4")]
    [InlineData("1|v0.115.0||-1-3|10|||||a1b2c3d4")]
    [InlineData("1|v0.115.0||0-99|10|||||a1b2c3d4")]
    [InlineData("1|v0.115.0||0-|٣|||||a1b2c3d4")]               // a digit, but not one of ours
    [InlineData("1|v0.115.0||0-||||||a1b2c3d4")]
    [InlineData("1|v0.115.0||0-|10|seats||||a1b2c3d4")]         // a rule this build doesn't know
    [InlineData("1|v0.115.0||0-|10|only|IRON CLAD|||a1b2c3d4")]
    [InlineData("1|v0.115.0||0-|10|||xyz||a1b2c3d4")]           // a language this build doesn't know
    [InlineData("1|v0.115.0||0-|10||||x|a1b2c3d4")]
    [InlineData("1|v0.115.0||0-|10|||||A1B2C3D4")]
    [InlineData("1|v0.115.0||0-|10|||||")]
    public void WhatCannotBeReadWhole_IsNothing(string? wire) => Assert.Null(WaitAdCodec.Decode(wire));

    [Fact]
    public void ALongValue_IsNotLookedAt_AndNeverWritten()
    {
        Assert.Null(WaitAdCodec.Decode("1|v0.115.0||0-|10|||||a1b2c3d4|" + new string('x', WaitAdCodec.MaxLength)));
        Assert.Null(WaitAdCodec.Decode("1|v0.115.0||0-|10|only|" + string.Join(".", Enumerable.Range(0, 33).Select(i => "C" + i)) + "|||a1b2c3d4"));

        string[] many = Enumerable.Range(0, 60).Select(i => $"MODDED_CHARACTER_WITH_A_LONG_NAME_{i:00}").ToArray();
        string wire = WaitAdCodec.Encode(Ad(new MatchConditions { CharacterRule = CharacterCondition.OnlyCharacter, Characters = many, Languages = MemberLanguages.Known.ToArray() }));
        Assert.InRange(wire.Length, WaitAdCodec.MaxLength - 60, WaitAdCodec.MaxLength);
        WaitAd back = WaitAdCodec.Decode(wire)!;
        Assert.NotEmpty(back.Conditions.Characters);
        Assert.All(back.Conditions.Characters, id => Assert.Contains(id, many));
    }

    [Fact]
    public void ALaterBuildsValue_IsReadAsFarAsItIsKnown()
    {
        WaitAd ad = WaitAdCodec.Decode("1|v0.115.0|chess.daily|0-|10|||xyz.kor||a1b2c3d4|something|new")!;
        Assert.Equal(new[] { RoomGameMode.Daily }, ad.Conditions.Modes);
        Assert.Equal(new[] { "kor" }, ad.Conditions.Languages);
    }

    [Fact]
    public void AModdedGamesVersion_KeepsTheFieldsApart()
    {
        WaitAd ad = Ad(version: "v0.115.0|=, 모드");
        Assert.Equal("v0.115.0______", WaitAdCodec.Decode(WaitAdCodec.Encode(ad))!.GameVersion);
        Assert.Equal("_", WaitAdCodec.CleanVersion(""));
        Assert.Equal("v0.115.0______=1", WaitLobbies.EncodeCounts(new[] { ad.GameVersion }));
        Assert.True(WaitOverlap.WouldBeTold(WaitAdCodec.Decode(WaitAdCodec.Encode(ad))!, Me(version: ad.GameVersion), 40));
    }

    // ───────────── how many wait ─────────────

    private static WaitLobbyFound Lobby(ulong id, int members, string? counts, int protocol = WaitLobbies.Protocol, int max = 250) => new(id, members, max, protocol, counts);

    [Fact]
    public void TheOwnersCounts_ArePerVersion()
    {
        string counts = WaitLobbies.EncodeCounts(new[] { Public, Beta, Beta, Public, Beta });
        Assert.Equal("v0.115.0=3,v0.111.1=2", counts);
        Assert.Equal(3, WaitLobbies.CountOf(Lobby(1, 5, counts), Beta));
        Assert.Equal(2, WaitLobbies.CountOf(Lobby(1, 5, counts), Public));
        Assert.Equal(0, WaitLobbies.CountOf(Lobby(1, 5, counts), "v0.115"));
        Assert.Equal("", WaitLobbies.EncodeCounts(Array.Empty<string>()));
        Assert.Equal(8, WaitLobbies.EncodeCounts(Enumerable.Range(0, 30).Select(i => "v" + i)).Split(',').Length);
    }

    [Theory]
    [InlineData("v0.115.0=99", 5, 5)]              // never more than are in it
    [InlineData("v0.115.0=99999999999999999999", 5, 0)]
    [InlineData("v0.115.0=-3", 5, 0)]
    [InlineData("v0.115.0= 3", 5, 0)]
    [InlineData("v0.115.0", 5, 0)]
    [InlineData("=3", 5, 0)]
    [InlineData(",,v0.115.0=2,", 5, 2)]
    [InlineData("v0.115.0=2,v0.115.0=5", 5, 2)]    // the first one counts, not the sum
    [InlineData("", 5, 0)]
    [InlineData(null, 5, 0)]
    [InlineData("v0.115.0=3", 0, 0)]               // Steam's search still has a lobby that just emptied
    [InlineData("v0.115.0=300", 9999, 250)]
    public void AnOwnersOddCounts_DoNoHarm(string? counts, int members, int expected) =>
        Assert.Equal(expected, WaitLobbies.CountOf(Lobby(1, members, counts), Beta));

    [Fact]
    public void AVeryLongCount_IsNotRead() => Assert.Equal(0, WaitLobbies.CountOf(Lobby(1, 5, "v0.115.0=3," + new string('x', 500)), Beta));

    [Fact]
    public void Lobbies_AddUp_WithoutTheOneIAmIn_OrOnesOfAnotherFormat()
    {
        var found = new[] { Lobby(1, 5, "v0.115.0=3"), Lobby(2, 2, "v0.115.0=2"), Lobby(2, 2, "v0.115.0=2"), Lobby(3, 9, "v0.115.0=9", protocol: 2) };
        Assert.Equal(5, WaitLobbies.Count(found, Beta));
        Assert.Equal(2, WaitLobbies.Count(found, Beta, except: 1));
    }

    [Fact]
    public void EveryoneMeetsInTheSameLobby()
    {
        var found = new[] { Lobby(7, 3, null), Lobby(5, 3, null), Lobby(9, 250, null), Lobby(3, 0, null), Lobby(2, 8, null, protocol: 2) };
        Assert.Equal(5ul, WaitLobbies.Pick(found)!.LobbyId); // the fullest with a free place; as full: the smaller id
        Assert.Null(WaitLobbies.Pick(new[] { Lobby(9, 250, null), Lobby(3, 0, null) }));
        Assert.Equal(5ul, WaitLobbies.MoveTo(7, 3, found)!.LobbyId);
        Assert.Null(WaitLobbies.MoveTo(5, 3, found)); // the other side of the same pair stays
        Assert.Null(WaitLobbies.MoveTo(7, 3, new[] { Lobby(9, 249, null) })); // wouldn't all fit
    }

    [Fact]
    public void TheOthersInMyLobby_AreCountedWithoutMe_Blocked_AndOtherVersions()
    {
        var members = new[]
        {
            new WaitMember(1, Ad()), new WaitMember(2, Ad()), new WaitMember(2, Ad()), new WaitMember(3, Ad(Mode(RoomGameMode.Daily))), new WaitMember(4, Ad()),
            new WaitMember(5, Ad(version: Public)), new WaitMember(6, null), new WaitMember(0, Ad()), new WaitMember(7, Ad(), PingMs: 260),
        };
        WaitPeople people = WaitLobbies.Look(members, me: 1, Me(), blocked: id => id == 4);
        Assert.Equal(3, people.Others); // 2, 3 and 7
        Assert.Equal(new ulong[] { 2 }, people.Matching);
        Assert.Equal(0, WaitLobbies.Look(Array.Empty<WaitMember>(), 1, Me()).Others);
    }

    // ───────────── would they be told of my room ─────────────

    [Fact]
    public void TwoWhoTakeAnything_Meet() => Assert.True(Told(MatchConditions.Any, Me()));

    [Fact]
    public void TheOneWhoAsksForMore_IsTheOneToHost()
    {
        // I take any, they want a daily run: my room would most likely be a standard one. The other way round it fits.
        Assert.False(Told(Mode(RoomGameMode.Daily), Me()));
        Assert.True(Told(MatchConditions.Any, Me(Mode(RoomGameMode.Daily))));
        Assert.False(Told(Asc(8, null), Me(preferred: 2)));
        Assert.True(Told(MatchConditions.Any, Me(Asc(8, null), preferred: 2)));
    }

    [Theory]
    [InlineData(0, null, 5, true)]
    [InlineData(5, null, 5, true)]
    [InlineData(6, null, 5, false)]
    [InlineData(0, 4, 5, false)]
    public void MyRoomsAscension_IsTheOneItWouldStartAt(int min, int? max, int preferred, bool told) =>
        Assert.Equal(told, Told(Asc(min, max), Me(preferred: preferred)));

    [Fact]
    public void MyRange_MovesTheAscension() // A2 last time, now looking for A6–8: the room starts at A6
    {
        Assert.True(Told(Asc(6, 6), Me(Asc(6, 8), preferred: 2)));
        Assert.False(Told(Asc(7, null), Me(Asc(6, 8), preferred: 2)));
        Assert.True(Told(Asc(0, 3), Me(Asc(6, 8), preferred: 2, unlocked: 3))); // I can't open A6 yet
    }

    [Fact]
    public void AnAscensionTheyHaveNotUnlocked_IsLockedForThem()
    {
        Assert.False(Told(MatchConditions.Any, Me(preferred: 6), unlocked: 5));
        Assert.True(Told(MatchConditions.Any, Me(preferred: 5), unlocked: 5));
        Assert.True(Told(MatchConditions.Any, Me(Mode(RoomGameMode.Daily), preferred: 9), unlocked: 0)); // the day picks it, no unlock needed
    }

    [Fact]
    public void Modes_ThatNeedAnUnlock_OnlyForThoseWhoAskedForThem()
    {
        Assert.False(Told(MatchConditions.Any, Me(Mode(RoomGameMode.Dread))));
        Assert.True(Told(Mode(RoomGameMode.Dread, RoomGameMode.Standard), Me(Mode(RoomGameMode.Dread)), unlocked: 0));
        Assert.True(Told(new MatchConditions { Modes = new[] { RoomGameMode.Dread }, MinAscension = 10 }, Me(Mode(RoomGameMode.Dread)))); // always A10
        Assert.False(Told(new MatchConditions { Modes = new[] { RoomGameMode.Dread }, MaxAscension = 5 }, Me(Mode(RoomGameMode.Dread))));
        Assert.True(Told(Mode(RoomGameMode.Blitz), Me(Mode(RoomGameMode.Blitz))));
    }

    [Theory]
    [InlineData(RoomGameMode.Daily)]
    [InlineData(RoomGameMode.Blitz)]
    public void AnAscensionNobodyKnowsYet_IsNoPromise(RoomGameMode mode)
    {
        Assert.False(Told(new MatchConditions { Modes = new[] { mode }, MinAscension = 1 }, Me(Mode(mode))));
        Assert.False(Told(new MatchConditions { Modes = new[] { mode }, MaxAscension = 9 }, Me(Mode(mode))));
    }

    [Fact]
    public void SeveralModes_StandardIfItIsAmongThem()
    {
        Assert.True(Told(Mode(RoomGameMode.Standard), Me(Mode(RoomGameMode.Daily, RoomGameMode.Standard))));
        Assert.False(Told(Mode(RoomGameMode.Daily), Me(Mode(RoomGameMode.Standard, RoomGameMode.Daily))));
        Assert.True(Told(Mode(RoomGameMode.Custom), Me(Mode(RoomGameMode.Custom, RoomGameMode.Daily))));
    }

    [Fact]
    public void TheCharacterRule_OfMyRoom()
    {
        MatchConditions Only(params string[] ids) => new() { CharacterRule = CharacterCondition.OnlyCharacter, Characters = ids };
        var free = new MatchConditions { CharacterRule = CharacterCondition.NoRule };
        var random = new MatchConditions { CharacterRule = CharacterCondition.AllRandom };

        Assert.True(Told(free, Me()));
        Assert.False(Told(free, Me(random)));
        Assert.True(Told(random, Me(random)));
        Assert.False(Told(random, Me()));
        Assert.True(Told(Only("SILENT", "IRONCLAD"), Me(Only("IRONCLAD"))));
        Assert.True(Told(Only(), Me(Only("IRONCLAD"))));
        Assert.False(Told(Only("SILENT"), Me(Only("IRONCLAD", "SILENT")))); // the setup starts with the first one ticked
        Assert.True(Told(free, Me(Only())));                               // none ticked: the setup starts with no rule
        Assert.True(Told(free, Me(random with { Modes = new[] { RoomGameMode.Daily } }))); // the date sets a daily run's characters
    }

    [Fact]
    public void MyLanguage()
    {
        var korean = new MatchConditions { Languages = new[] { "kor" } };
        Assert.True(Told(korean, Me()));
        Assert.False(Told(korean, Me(language: "eng")));
        Assert.False(Told(korean, Me(language: "")));
    }

    [Fact]
    public void Mods_Version_AndDistance()
    {
        Assert.False(Told(MatchConditions.Any, Me(mods: "00000000")));
        Assert.True(Told(new MatchConditions { IncludeModSync = true }, Me(mods: "00000000")));
        Assert.False(Told(MatchConditions.Any, Me(version: Public)));
        Assert.True(Told(MatchConditions.Any, Me(), ping: null));
        Assert.True(Told(MatchConditions.Any, Me(), ping: QuickJoin.MaxPingMs));
        Assert.False(Told(MatchConditions.Any, Me(), ping: QuickJoin.MaxPingMs + 1));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyAWaitFromTheList_IsToldOfRoomsThatNeedMatchMods(bool fromList)
    {
        var request = new WaitRequest(MatchConditions.Any, fromList);
        WaitAd published = WaitAdCodec.Decode(WaitAdCodec.Encode(WaitAd.Of(request, Beta, 10, Mods)))!;
        bool told = WaitOverlap.WouldBeTold(published, Me(mods: "00000000"), 40);
        Assert.Equal(fromList, told);

        // And so does the wait itself.
        var room = new RoomInfo { LobbyId = 9, Protocol = LobbyKeys.ProtocolVersion, HostSteamId = 1, Members = 1, MaxMembers = 4, Mode = RoomGameMode.Standard };
        WaitNotice? notice = new RoomWait(request, 0, 0.5).ListArrived(new[] { new RoomEntry(room, new JoinCheck(JoinVerdict.NeedsModSync), 40) }, 1, 0.5);
        Assert.Equal(told, notice != null);
    }

    [Fact]
    public void AQuickJoinsConditions_ArePublishedAsTheyAre()
    {
        var c = new MatchConditions { Modes = new[] { RoomGameMode.Daily }, IncludeModSync = true };
        Assert.Equal(c, WaitAd.Of(new WaitRequest(c), Beta, 10, Mods).Conditions);
        Assert.Equal(new WaitAd(Beta, Asc(2, 4), 3, Mods), WaitAd.Of(new WaitRequest(Asc(2, 4)), Beta, 3, Mods));
    }

    /// <summary>
    /// The promise behind "1 more waiting": whenever it is made, the room the setup would open is one the other's wait
    /// announces. Over many pairs, against the list's own rules.
    /// </summary>
    [Fact]
    public void WhoeverIsCounted_WouldReallyBeAnnouncedMyRoom()
    {
        MatchConditions[] all = SomeConditions().Select(o => (MatchConditions)o[0]).ToArray();
        int yes = 0;
        foreach (MatchConditions mine in all)
        foreach (MatchConditions theirs in all)
        foreach (int preferred in new[] { 0, 4, 10 })
        {
            if (RoomMatch.HostMode(mine) is RoomGameMode.Daily or RoomGameMode.Blitz || !Told(theirs, Me(mine, preferred))) continue;
            yes++;
            CharacterRule? rule = RoomMatch.HostRule(mine, "RANDOM");
            RoomGameMode mode = RoomMatch.HostMode(mine) ?? (mine.Modes.Count == 0 || mine.Modes.Contains(RoomGameMode.Standard) ? RoomGameMode.Standard : mine.Modes[0]);
            var room = new RoomInfo
            {
                LobbyId = 9, Protocol = LobbyKeys.ProtocolVersion, HostSteamId = 1, Members = 1, MaxMembers = 4, Mode = mode,
                Ascension = RoomMatch.HostAscension(mine, preferred, 10),
                CharacterRule = rule == null ? null : rule.Character == "RANDOM" ? new CharacterRuleWire(true, null, null, false, true) : new CharacterRuleWire(true, new[] { rule.Character! }, null, false),
                MemberLanguages = new[] { new MemberLanguage(1, "kor") },
            };
            var wait = new RoomWait(new WaitRequest(theirs), 0, 0.5);
            Assert.NotNull(wait.ListArrived(new[] { new RoomEntry(room, new JoinCheck(JoinVerdict.Joinable), 40) }, 1, 0.5));
        }
        Assert.InRange(yes, 50, 400);
    }

    private static readonly ModEntry BaseLib = new("BaseLib", "3.1.0", 3500000001, true), Watcher = new("WatcherPlayable", "1.2.0", 3500000002, true),
        ByHand = new("MyOwnCards", "0.1.0", null, true), Overlay = new("MapOverlay", "2.0.0", null, false);

    /// <summary>More than a room can list: the others only see whether theirs are the same.</summary>
    private static readonly ModEntry[] TooMany = Enumerable.Range(0, 400).Select(i => new ModEntry("AModWithQuiteALongName" + i, "1.0.0", 3600000000ul + (ulong)i, true)).ToArray();

    public static IEnumerable<object[]> ModsOfTwo() => new[]
    {
        // mine, theirs, how many of the two ways to wait are told: 0, 1 = only with Match Mods, 2
        new object[] { Array.Empty<ModEntry>(), Array.Empty<ModEntry>(), 2 },
        new object[] { new[] { BaseLib }, new[] { BaseLib, Overlay }, 2 },
        new object[] { new[] { BaseLib, Overlay }, Array.Empty<ModEntry>(), 1 },
        new object[] { Array.Empty<ModEntry>(), new[] { BaseLib, ByHand }, 1 },
        new object[] { new[] { BaseLib, Watcher }, new[] { BaseLib with { Version = "3.0.0" } }, 1 },
        new object[] { new[] { BaseLib, ByHand }, new[] { BaseLib, ByHand }, 2 },
        new object[] { new[] { BaseLib, ByHand }, new[] { BaseLib }, 0 },
        new object[] { new[] { ByHand }, Array.Empty<ModEntry>(), 0 },
        new object[] { TooMany, TooMany, 2 },
        new object[] { TooMany, new[] { BaseLib }, 0 },
    };

    /// <summary>The same promise for the mods, with the verdict their Lounge really reaches on my room.</summary>
    [Theory]
    [MemberData(nameof(ModsOfTwo))]
    public void WhoeverIsCounted_CouldReallyJoinWithTheirMods(ModEntry[] mine, ModEntry[] theirs, int ways)
    {
        const uint db = 0x5d828510;
        HostSnapshot snapshot = LobbyCodecTests.Snapshot(mine) with { GameVersion = Beta, DbHash = db, Ascension = 0, Members = 1 };
        RoomInfo room = LobbyCodec.Decode(9, LobbyCodec.Encode(snapshot))!;
        var them = new LocalProfile { SteamId = 76561190000000002, GameVersion = Beta, DbHash = db, Mods = theirs };
        var entry = new RoomEntry(room, Compatibility.Evaluate(room, them), 40);
        WaitHost host = Me(mods: LobbyCodec.ComputeModHash(mine, db), canMatch: WaitOverlap.OthersCanMatch(mine));

        int told = 0;
        foreach (bool sync in new[] { false, true })
        {
            var request = new WaitRequest(new MatchConditions { IncludeModSync = sync });
            bool counted = WaitOverlap.WouldBeTold(WaitAd.Of(request, Beta, 10, them.ModHash), host, 40);
            Assert.Equal(new RoomWait(request, 0, 0.5).ListArrived(new[] { entry }, 1, 0.5) != null, counted);
            if (counted) told++;
        }
        Assert.Equal(ways, told);
    }

    [Fact]
    public void AModFromTheFolder_WhichTheyHaveToo_IsNotKnown_SoTheyAreNotCounted()
    {
        Assert.False(WaitOverlap.OthersCanMatch(new[] { BaseLib, ByHand }));
        Assert.True(WaitOverlap.OthersCanMatch(new[] { BaseLib, Overlay })); // not a gameplay mod: nobody needs it
        var c = new MatchConditions { IncludeModSync = true };
        Assert.False(Told(c, Me(mods: "00000000", canMatch: false)));
        Assert.True(Told(c, Me(canMatch: false))); // the same mods: nothing to match
    }

    // ───────────── telling of them ─────────────

    [Fact]
    public void EachPersonOnce_AndNotTooOften()
    {
        var news = new WaitPeopleNews();
        Assert.False(news.Arrived(Array.Empty<ulong>(), 0));
        Assert.True(news.Arrived(new ulong[] { 2 }, 1));
        Assert.False(news.Arrived(new ulong[] { 2 }, 2));
        Assert.False(news.Arrived(Array.Empty<ulong>(), 3));     // left
        Assert.False(news.Arrived(new ulong[] { 2 }, 400));      // and came back
        Assert.True(news.Arrived(new ulong[] { 2, 3 }, 401));
        Assert.False(news.Arrived(new ulong[] { 2, 3, 4 }, 402)); // too soon after the last one
        Assert.True(news.Arrived(new ulong[] { 4 }, 401 + WaitPeopleNews.QuietSeconds)); // still there: told then
    }

    [Fact]
    public void SomeoneThePlayerSees_IsNotToldOfLater()
    {
        var news = new WaitPeopleNews();
        news.Seen(new ulong[] { 2 });
        Assert.False(news.Arrived(new ulong[] { 2 }, 1));
        Assert.True(news.Arrived(new ulong[] { 2, 3 }, 2));
    }

    // ───────────── "I opened a room" ─────────────

    private static RoomWait Wait() => new(new WaitRequest(MatchConditions.Any), 0, 0.5);

    [Fact]
    public void ACall_BringsTheNextLookForward()
    {
        RoomWait w = Wait();
        w.LookSoon(2, 12, roll: 0.5);
        Assert.False(w.ShouldLook(13.9)); // Steam's search needs a moment to know the room
        Assert.True(w.ShouldLook(14.1));
        w.LookStarted(14.1);
        Assert.Equal(1, w.EarlyLooks);
        Assert.False(w.ShouldLook(20));
        w.ListArrived(Array.Empty<RoomEntry>(), 15, 0.5);
        Assert.False(w.ShouldLook(44));
        Assert.True(w.ShouldLook(45));
        w.LookStarted(45);
        Assert.Equal(1, w.EarlyLooks); // the usual one is no early one
    }

    [Fact]
    public void Calls_NeverBringLooksCloserThanTenSeconds()
    {
        RoomWait w = Wait();
        w.ListArrived(Array.Empty<RoomEntry>(), 10, 0.5);
        w.LookSoon(2, 11, 0);
        Assert.False(w.ShouldLook(19.9));
        Assert.True(w.ShouldLook(20));

        w.LookStarted(20);
        w.LookSoon(3, 20.5, 0); // while the search runs: one more after it, not beside it
        Assert.False(w.ShouldLook(29));
        w.ListArrived(Array.Empty<RoomEntry>(), 21, 0.5);
        Assert.False(w.ShouldLook(30.9));
        Assert.True(w.ShouldLook(31));
    }

    [Fact]
    public void OnePerson_CannotKeepTheOthersSearching()
    {
        RoomWait w = Wait();
        w.LookSoon(2, 1, 0);
        w.LookStarted(5);
        w.ListArrived(Array.Empty<RoomEntry>(), 6, 0.5);
        for (int t = 7; t < 35; t++) w.LookSoon(2, t, 0);
        Assert.False(w.ShouldLook(35.9));
        Assert.True(w.ShouldLook(36));
    }

    [Fact]
    public void ACall_DoesNotShortenTheWaitAfterFailures_ForLong()
    {
        RoomWait w = Wait();
        for (int i = 0; i < 4; i++) w.LookFailed(i, 0.5);
        Assert.False(w.ShouldLook(100));
        w.LookSoon(2, 100, 0);
        Assert.True(w.ShouldLook(101));
        w.LookStarted(101);
        w.LookFailed(102, 0.5);
        Assert.False(w.ShouldLook(221));
        Assert.True(w.ShouldLook(222));
    }

    [Fact]
    public void ACallAnsweredByTheLoungesOwnList_NeedsNoSearch()
    {
        RoomWait w = Wait();
        w.LookSoon(2, 5, 0);
        w.ListArrived(Array.Empty<RoomEntry>(), 7, 0.5);
        Assert.False(w.ShouldLook(36));
    }

    [Fact]
    public void OnlyTheOneLine_IsACall()
    {
        byte[] line = WaitSignal.Encode();
        Assert.True(WaitSignal.Is(line, line.Length));
        Assert.True(WaitSignal.Is(line.Concat(new byte[100]).ToArray(), line.Length)); // Steam's buffer is longer than the line
        Assert.False(WaitSignal.Is(line, line.Length - 1));
        Assert.False(WaitSignal.Is(line.Concat(new byte[] { 33 }).ToArray(), line.Length + 1));
        Assert.False(WaitSignal.Is(new byte[3], line.Length));
        Assert.False(WaitSignal.Is(Encoding.ASCII.GetBytes("slc1|m|hi"), 9));
        line[0] = 0;
        Assert.True(WaitSignal.Is(WaitSignal.Encode(), WaitSignal.Encode().Length)); // a caller can't spoil it
    }
}
