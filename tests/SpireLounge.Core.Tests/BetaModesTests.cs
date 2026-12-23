using System;
using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>
/// #124: the beta's Blitz and Dread (also as a custom run's own mode) ??room data, joining, the ascension and the
/// character rule. A game without them never writes or reads the new values, so every older answer stays.
/// </summary>
public class BetaModesTests
{
    private const ulong Host = 76561190000000001;

    private static LocalProfile Me(int? standard = 10, int? blitz = null, params RoomGameMode[] unlocked) => new()
    {
        SteamId = 2,
        GameVersion = "v0.115.0",
        DbHash = 7,
        MaxAscension = standard,
        MaxBlitzAscension = blitz,
        UnlockedModes = unlocked.Length == 0 ? null : unlocked,
    };

    private static RoomInfo Room(RoomGameMode mode, int asc = 0, RoomGameMode? custom = null, bool allow = false) => new()
    {
        LobbyId = 5,
        Protocol = LobbyKeys.ProtocolVersion,
        GameVersion = "v0.115.0",
        DbHash = 7,
        ModHash = LobbyCodec.ComputeModHash(Array.Empty<ModEntry>(), 7),
        Mode = mode,
        CustomMode = custom,
        Ascension = asc,
        Members = 1,
        MaxMembers = 4,
        HostSteamId = Host,
        AllowsLowerUnlock = allow,
    };

    private static RoomInfo RoundTrip(HostSnapshot s) => LobbyCodec.Decode(9, LobbyCodec.Encode(s))!;

    // ───────────────────────────── room data ─────────────────────────────

    [Theory]
    [InlineData(RoomGameMode.Blitz, "blitz")]
    [InlineData(RoomGameMode.Dread, "dread")]
    public void Codec_NewModes(RoomGameMode mode, string code)
    {
        Dictionary<string, string> data = LobbyCodec.Encode(LobbyCodecTests.Snapshot() with { Mode = mode });
        Assert.Equal(code, data[LobbyKeys.GameMode]);
        Assert.False(data.ContainsKey(LobbyKeys.CustomMode));
        Assert.Equal(mode, LobbyCodec.Decode(9, data)!.Mode);
    }

    [Theory]
    [InlineData(RoomGameMode.Blitz, "blitz")]
    [InlineData(RoomGameMode.Dread, "dread")]
    public void Codec_CustomRunsOwnMode(RoomGameMode own, string code)
    {
        Dictionary<string, string> data = LobbyCodec.Encode(LobbyCodecTests.Snapshot() with { Mode = RoomGameMode.Custom, CustomMode = own });
        Assert.Equal("custom", data[LobbyKeys.GameMode]);
        Assert.Equal(code, data[LobbyKeys.CustomMode]);
        RoomInfo r = LobbyCodec.Decode(9, data)!;
        Assert.Equal(RoomGameMode.Custom, r.Mode);
        Assert.Equal(own, r.CustomMode);
    }

    [Fact]
    public void Codec_StandardCustomRun_WritesNoKey()
    {
        Assert.False(LobbyCodec.Encode(LobbyCodecTests.Snapshot() with { Mode = RoomGameMode.Custom }).ContainsKey(LobbyKeys.CustomMode));
        Assert.False(LobbyCodec.Encode(LobbyCodecTests.Snapshot() with { Mode = RoomGameMode.Custom, CustomMode = RoomGameMode.Standard }).ContainsKey(LobbyKeys.CustomMode));
        Assert.Null(RoundTrip(LobbyCodecTests.Snapshot() with { Mode = RoomGameMode.Custom }).CustomMode);
    }

    [Theory]
    [InlineData("standard", "blitz")] // only with sl.gm=custom
    [InlineData("custom", "daily")] // not a custom run's mode
    [InlineData("custom", "x")]
    public void Codec_CustomMode_TrustsNothingElse(string gm, string gms)
    {
        Dictionary<string, string> data = LobbyCodec.Encode(LobbyCodecTests.Snapshot());
        data[LobbyKeys.GameMode] = gm;
        data[LobbyKeys.CustomMode] = gms;
        Assert.Null(LobbyCodec.Decode(9, data)!.CustomMode);
    }

    // ───────────────────────────── run rules ─────────────────────────────

    [Theory]
    [InlineData(RoomGameMode.Standard, null, true, false, true, true)]
    [InlineData(RoomGameMode.Custom, null, true, false, true, false)]
    [InlineData(RoomGameMode.Daily, null, false, false, false, false)]
    [InlineData(RoomGameMode.Blitz, null, false, true, true, true)]
    [InlineData(RoomGameMode.Dread, null, false, false, false, false)]
    [InlineData(RoomGameMode.Custom, RoomGameMode.Blitz, false, true, true, false)]
    [InlineData(RoomGameMode.Custom, RoomGameMode.Dread, false, false, false, false)]
    public void Rules(RoomGameMode mode, RoomGameMode? custom, bool multiplayerAsc, bool blitzAsc, bool rule, bool random)
    {
        Assert.Equal(multiplayerAsc, RoomModes.UsesMultiplayerAscension(mode, custom));
        Assert.Equal(blitzAsc, RoomModes.UsesBlitzAscension(mode, custom));
        Assert.Equal(rule, RoomModes.RuleApplies(mode, custom));
        Assert.Equal(random, RoomModes.RandomSelectable(mode));
    }

    [Fact]
    public void OnlyBlitzAndDreadNeedTheirUnlock()
    {
        Assert.True(RoomModes.NeedsModeUnlock(RoomGameMode.Blitz));
        Assert.True(RoomModes.NeedsModeUnlock(RoomGameMode.Dread));
        Assert.False(RoomModes.NeedsModeUnlock(RoomGameMode.Custom)); // the game checks nothing in custom runs
        Assert.False(RoomModes.NeedsModeUnlock(RoomGameMode.Standard));
    }

    // ───────────────────────────── joining ─────────────────────────────

    [Fact]
    public void ModeNotUnlocked_IsLocked()
    {
        Assert.Equal(JoinVerdict.ModeLocked, Compatibility.Evaluate(Room(RoomGameMode.Dread, 10), Me(10, 5, RoomGameMode.Blitz)).Verdict);
        Assert.Equal(JoinVerdict.ModeLocked, Compatibility.Evaluate(Room(RoomGameMode.Blitz), Me(10, 0, RoomGameMode.Dread)).Verdict);
    }

    [Fact]
    public void ModeUnlocked_Joins()
    {
        Assert.Equal(JoinVerdict.Joinable, Compatibility.Evaluate(Room(RoomGameMode.Dread, 10), Me(0, 0, RoomGameMode.Dread)).Verdict);
        Assert.Equal(JoinVerdict.Joinable, Compatibility.Evaluate(Room(RoomGameMode.Blitz, 2), Me(0, 2, RoomGameMode.Blitz)).Verdict);
    }

    [Fact]
    public void UnknownUnlocks_OrCustomRuns_BlockNothingForTheMode()
    {
        Assert.Equal(JoinVerdict.Joinable, Compatibility.Evaluate(Room(RoomGameMode.Dread, 10), Me(0)).Verdict); // unknown (no beta)
        Assert.Equal(JoinVerdict.Joinable, Compatibility.Evaluate(Room(RoomGameMode.Custom, 0, RoomGameMode.Dread), Me(0, 0, RoomGameMode.Blitz)).Verdict);
    }

    [Fact]
    public void Blitz_IsCappedByTheBlitzUnlock_NeverTakesLowerUnlocks()
    {
        Assert.Equal(JoinVerdict.AscensionLocked, Compatibility.Evaluate(Room(RoomGameMode.Blitz, 4), Me(10, 3, RoomGameMode.Blitz)).Verdict);
        Assert.Equal(JoinVerdict.AscensionLocked, Compatibility.Evaluate(Room(RoomGameMode.Blitz, 4, allow: true), Me(10, 3, RoomGameMode.Blitz)).Verdict);
        Assert.Equal(JoinVerdict.Joinable, Compatibility.Evaluate(Room(RoomGameMode.Blitz, 3), Me(0, 3, RoomGameMode.Blitz)).Verdict); // the multiplayer unlock doesn't count
        Assert.Equal(JoinVerdict.AscensionLocked, Compatibility.Evaluate(Room(RoomGameMode.Custom, 4, RoomGameMode.Blitz), Me(10, 3)).Verdict);
        Assert.Equal(3, Compatibility.MyUnlockFor(Room(RoomGameMode.Blitz, 4), Me(10, 3)));
    }

    [Fact]
    public void Dread_HasNoAscensionLock()
    {
        Assert.Equal(JoinVerdict.Joinable, Compatibility.Evaluate(Room(RoomGameMode.Dread, 10), Me(0, 0, RoomGameMode.Dread)).Verdict);
        Assert.Null(Compatibility.MyUnlockFor(Room(RoomGameMode.Dread, 10), Me(0, 0)));
    }

    [Fact]
    public void StandardCustomRun_KeepsTheMultiplayerRules()
    {
        Assert.Equal(JoinVerdict.AscensionLocked, Compatibility.Evaluate(Room(RoomGameMode.Custom, 5), Me(3, 10)).Verdict);
        Assert.Equal(JoinVerdict.Joinable, Compatibility.Evaluate(Room(RoomGameMode.Custom, 5, allow: true), Me(3, 10)).Verdict);
        Assert.True(Compatibility.PlaysAboveUnlock(Room(RoomGameMode.Custom, 5, allow: true), Me(3)));
        Assert.False(Compatibility.PlaysAboveUnlock(Room(RoomGameMode.Custom, 5, RoomGameMode.Blitz, allow: true), Me(3, 3)));
    }

    [Fact]
    public void ModeLocked_ComesFirstAmongTheFixableByPlaying()
    {
        const long now = 1_797_310_000L;
        var rooms = new[]
        {
            Room(RoomGameMode.Standard, 9) with { LobbyId = 1, HostSteamId = 11, HeartbeatUnix = now },
            Room(RoomGameMode.Dread, 10) with { LobbyId = 2, HostSteamId = 12, HeartbeatUnix = now },
        };
        RoomListView v = RoomList.Build(rooms, Me(3, 0, RoomGameMode.Blitz), now, _ => 30);
        Assert.Equal(new[] { JoinVerdict.ModeLocked, JoinVerdict.AscensionLocked }, v.Rows.Select(e => e.Check.Verdict));
    }

    // ───────────────────────────── character rule ─────────────────────────────

    [Fact]
    public void CharacterRule_BlitzYes_DreadNo()
    {
        Assert.True(CharacterRuleJoin.Applies(Room(RoomGameMode.Blitz)));
        Assert.False(CharacterRuleJoin.Applies(Room(RoomGameMode.Dread, 10)));
        Assert.False(CharacterRuleJoin.Applies(Room(RoomGameMode.Custom, 0, RoomGameMode.Dread)));
        Assert.True(CharacterRuleJoin.Applies(Room(RoomGameMode.Custom, 0, RoomGameMode.Blitz)));
        var me = new CharacterUnlocks(new[] { "IRONCLAD", "FOOL" }, "RANDOM_CHARACTER", new HashSet<string> { "IRONCLAD" });
        Assert.True(CharacterRuleJoin.Catalog(Room(RoomGameMode.Blitz), me).RandomSelectable);
        Assert.False(CharacterRuleJoin.Catalog(Room(RoomGameMode.Custom, 0, RoomGameMode.Blitz), me).RandomSelectable);
    }

    [Fact]
    public void RoomSetup_DropsTheRuleInDread()
    {
        Assert.True(RoomSetups.RuleApplies(RoomGameMode.Blitz, RoomStage.Lobby));
        Assert.False(RoomSetups.RuleApplies(RoomGameMode.Dread, RoomStage.Lobby));
    }

    // ───────────────────────────── host ascension · reopen · quick join ─────────────────────────────

    [Fact]
    public void HostAscension_ByMode()
    {
        Assert.Equal(AscensionSource.Mode, HostAscensions.Source(RoomGameMode.Dread, RoomStage.Lobby));
        Assert.Equal(AscensionSource.Host, HostAscensions.Source(RoomGameMode.Blitz, RoomStage.Lobby));
        Assert.Null(HostAscensions.ForSetup(4, RoomGameMode.Blitz, 10)); // the setup writes the multiplayer value, not Blitz's
        Assert.Null(HostAscensions.ForSetup(4, RoomGameMode.Dread, 10));
        Assert.Equal(4, HostAscensions.ForSetup(4, RoomGameMode.Custom, 10));
        Assert.Equal(4, HostAscensions.ForSetup(4, null, 10));
        Assert.Null(HostAscensions.ForReopen(RoomGameMode.Blitz, 3));
        Assert.Equal(3, HostAscensions.ForReopen(RoomGameMode.Custom, 3));
    }

    [Fact]
    public void Reopen_NewModes()
    {
        Assert.True(RoomReopens.CanReopen(RoomGameMode.Blitz, RoomStage.Lobby));
        Assert.True(RoomReopens.CanReopen(RoomGameMode.Dread, RoomStage.Lobby));
        var note = new RoomReopen(RoomGameMode.Dread, RoomVisibility.Lounge, "t", Ascension: 10);
        RoomReopen? back = RoomReopens.Parse(RoomReopens.Serialize(note));
        Assert.NotNull(back);
        Assert.Equal(RoomGameMode.Dread, back!.Mode);
        Assert.Null(back.Ascension);
    }

    [Fact]
    public void QuickJoin_KeepsNewModes()
    {
        MatchConditions c = RoomMatch.Normalize(new MatchConditions { Modes = new[] { RoomGameMode.Dread, RoomGameMode.Blitz } }, 10);
        Assert.Equal(new[] { RoomGameMode.Blitz, RoomGameMode.Dread }, c.Modes);
        Assert.True(RoomMatch.Matches(Room(RoomGameMode.Dread, 10), c));
        Assert.False(RoomMatch.Matches(Room(RoomGameMode.Standard), c));
    }
}
