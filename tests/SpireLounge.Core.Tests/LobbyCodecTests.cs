using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

public class LobbyCodecTests
{
    internal static HostSnapshot Snapshot(params ModEntry[] mods) => new()
    {
        GameVersion = "v0.111.1",
        Branch = "Production",
        Title = "10승 노모 3~4인 ✓",
        HostSteamId = 76561190000000001,
        HostName = "Ashwren",
        Mode = RoomGameMode.Standard,
        Ascension = 10,
        Stage = RoomStage.Lobby,
        Members = 2,
        MaxMembers = 4,
        Characters = new[] { "IRONCLAD", "SILENT" },
        PingLocation = "fra=12+1,ams=15+1/14+0",
        DbHash = 0x5d828510,
        Mods = mods,
        HeartbeatUnix = 1_797_310_000,
    };

    private static RoomInfo RoundTrip(HostSnapshot s, ulong lobbyId = 109775241000000001)
    {
        Dictionary<string, string> data = LobbyCodec.Encode(s);
        RoomInfo? room = LobbyCodec.Decode(lobbyId, data);
        Assert.NotNull(room);
        return room!;
    }

    [Fact]
    public void RoundTrip_KeepsEveryField()
    {
        var baseLib = new ModEntry("BaseLib", "3.1.0", 3500000001, true);
        var undo = new ModEntry("UndoAndRestart", "0.115.0.3", null, false);
        RoomInfo r = RoundTrip(Snapshot(baseLib, undo));

        Assert.Equal(LobbyKeys.ProtocolVersion, r.Protocol);
        Assert.Equal("v0.111.1", r.GameVersion);
        Assert.Equal("Production", LobbyCodec.Encode(Snapshot())[LobbyKeys.Branch]); // the format every Lounge version reads
        Assert.Equal(GameBranch.Public, r.Branch);
        Assert.Equal("10승 노모 3~4인 ✓", r.Title);
        Assert.Equal(76561190000000001UL, r.HostSteamId);
        Assert.Equal("Ashwren", r.HostName);
        Assert.Equal(RoomGameMode.Standard, r.Mode);
        Assert.Equal(10, r.Ascension);
        Assert.Equal(RoomStage.Lobby, r.Stage);
        Assert.Equal(2, r.Members);
        Assert.Equal(4, r.MaxMembers);
        Assert.Equal(new[] { "IRONCLAD", "SILENT" }, r.Characters);
        Assert.Equal("fra=12+1,ams=15+1/14+0", r.PingLocation);
        Assert.Equal(0x5d828510u, r.DbHash);
        Assert.Equal(new[] { baseLib, undo }, r.Mods);
        Assert.True(r.ModListComplete);
        Assert.Equal(1_797_310_000L, r.HeartbeatUnix);
        Assert.Equal(LobbyCodec.ComputeModHash(new[] { baseLib, undo }, 0x5d828510), r.ModHash);
    }

    [Theory]
    [InlineData(RoomGameMode.Standard)]
    [InlineData(RoomGameMode.Daily)]
    [InlineData(RoomGameMode.Custom)]
    public void RoundTrip_GameModes(RoomGameMode mode)
    {
        Assert.Equal(mode, RoundTrip(Snapshot() with { Mode = mode }).Mode);
    }

    [Fact]
    public void RoundTrip_LoadedStage()
    {
        Assert.Equal(RoomStage.Loaded, RoundTrip(Snapshot() with { Stage = RoomStage.Loaded }).Stage);
    }

    [Fact]
    public void Encode_GameplayModsComeFirst_InLoadOrder()
    {
        var o1 = new ModEntry("Cosmetic", "1.0", null, false);
        var g1 = new ModEntry("Zeta", "1.0", null, true);
        var g2 = new ModEntry("Alpha", "2.0", null, true);
        RoomInfo r = RoundTrip(Snapshot(o1, g1, g2));
        Assert.Equal(new[] { "Zeta", "Alpha", "Cosmetic" }, r.Mods.Select(m => m.Id));
    }

    [Fact]
    public void Encode_StaysWithinSteamLimits_WithManyMods()
    {
        var mods = Enumerable.Range(0, 400)
            .Select(i => new ModEntry($"SomeRatherLongModIdentifier_{i:D3}", "12.34.56-beta.7", 3_000_000_000UL + (ulong)i, i % 3 == 0))
            .ToArray();
        Dictionary<string, string> data = LobbyCodec.Encode(Snapshot(mods));

        int modBytes = data.Where(kv => kv.Key.StartsWith("sl.m") && char.IsDigit(kv.Key[^1]))
            .Sum(kv => Encoding.UTF8.GetByteCount(kv.Value));
        Assert.True(modBytes <= LobbyLimits.ModListMaxBytes, $"mod list {modBytes} bytes");
        Assert.All(data.Values, v => Assert.True(Encoding.UTF8.GetByteCount(v) <= 4096));

        int total = data.Sum(kv => Encoding.UTF8.GetByteCount(kv.Key) + Encoding.UTF8.GetByteCount(kv.Value));
        Assert.True(total < 8000, $"lobby data {total} bytes");
    }

    [Fact]
    public void Encode_TooManyGameplayMods_MarksListIncomplete_ButHashStillMatches()
    {
        var mods = Enumerable.Range(0, 200)
            .Select(i => new ModEntry($"GameplayModWithAVeryLongName_{i:D3}", "1.0.0", 3_000_000_000UL + (ulong)i, true))
            .ToArray();
        RoomInfo r = RoundTrip(Snapshot(mods));
        Assert.False(r.ModListComplete);
        Assert.Equal(LobbyCodec.ComputeModHash(mods, 0x5d828510), r.ModHash);
    }

    [Fact]
    public void Encode_OtherModsOverflow_DoesNotMarkIncomplete()
    {
        var gameplay = new ModEntry("BaseLib", "3.1.0", null, true);
        var others = Enumerable.Range(0, 300).Select(i => new ModEntry($"CosmeticModNumber_{i:D3}", "1.0.0", null, false));
        RoomInfo r = RoundTrip(Snapshot(others.Prepend(gameplay).ToArray()));
        Assert.True(r.ModListComplete);
        Assert.Equal("BaseLib", r.Mods[0].Id);
    }

    [Fact]
    public void Encode_UnencodableGameplayMod_MarksIncomplete()
    {
        RoomInfo r = RoundTrip(Snapshot(new ModEntry("has space", "1.0", null, true)));
        Assert.False(r.ModListComplete);
    }

    [Fact]
    public void Encode_SanitizesTitle()
    {
        RoomInfo r = RoundTrip(Snapshot() with { Title = "  hello\n\t world‮\u0000 " });
        Assert.Equal("hello world", r.Title);
    }

    [Fact]
    public void ModHash_IgnoresOrderAndOtherMods()
    {
        var a = new ModEntry("A", "1", null, true);
        var b = new ModEntry("B", "2", null, true);
        var o = new ModEntry("O", "3", null, false);
        Assert.Equal(LobbyCodec.ComputeModHash(new[] { a, b }, 1), LobbyCodec.ComputeModHash(new[] { o, b, a }, 1));
        Assert.NotEqual(LobbyCodec.ComputeModHash(new[] { a, b }, 1), LobbyCodec.ComputeModHash(new[] { a, b }, 2));
        Assert.NotEqual(LobbyCodec.ComputeModHash(new[] { a }, 1), LobbyCodec.ComputeModHash(new[] { a, b }, 1));
    }

    // ───────────────────────────── hostile input ─────────────────────────────

    private static Dictionary<string, string> Minimal() => new()
    {
        [LobbyKeys.Protocol] = "1",
        [LobbyKeys.Listed] = "1",
    };

    [Fact]
    public void Decode_RejectsLobbiesThatAreNotLoungeRooms()
    {
        Assert.Null(LobbyCodec.Decode(1, new Dictionary<string, string>()));
        Assert.Null(LobbyCodec.Decode(1, new Dictionary<string, string> { [LobbyKeys.Protocol] = "0", [LobbyKeys.Listed] = "1" }));
        Assert.Null(LobbyCodec.Decode(1, new Dictionary<string, string> { [LobbyKeys.Protocol] = "x", [LobbyKeys.Listed] = "1" }));
        Assert.Null(LobbyCodec.Decode(1, new Dictionary<string, string> { [LobbyKeys.Protocol] = "1", [LobbyKeys.Listed] = "0" }));
    }

    [Fact]
    public void Decode_MinimalRoom_HasSafeDefaults()
    {
        RoomInfo? r = LobbyCodec.Decode(7, Minimal());
        Assert.NotNull(r);
        Assert.Equal("", r!.Title);
        Assert.Equal("", r.GameVersion);
        Assert.Equal(RoomGameMode.Unknown, r.Mode);
        Assert.Equal(4, r.MaxMembers);
        Assert.Empty(r.Mods);
        Assert.False(r.ModListComplete); // no chunk count: we can't vouch for the mod list
    }

    [Fact]
    public void Decode_NewerProtocol_KeepsOnlyDisplayFields()
    {
        var d = Minimal();
        d[LobbyKeys.Protocol] = "9";
        d[LobbyKeys.Title] = "future room";
        d[LobbyKeys.GameVersion] = "v9.9.9";
        RoomInfo r = LobbyCodec.Decode(1, d)!;
        Assert.True(r.NeedsNewerLounge);
        Assert.Equal("future room", r.Title);
        Assert.Equal("", r.GameVersion);
    }

    [Fact]
    public void Decode_ClampsNumbers_AndDropsGarbage()
    {
        var d = Minimal();
        d[LobbyKeys.Ascension] = "-5";
        d[LobbyKeys.Members] = "1000";
        d[LobbyKeys.MaxMembers] = "0";
        d[LobbyKeys.GameVersion] = "v1 <script>";
        d[LobbyKeys.Characters] = "IRONCLAD,bad id!,SILENT";
        d[LobbyKeys.DbHash] = "nothex";
        d[LobbyKeys.ModHash] = "ABCDEF12"; // upper case is not what we write
        RoomInfo r = LobbyCodec.Decode(1, d)!;
        Assert.Equal(0, r.Ascension);
        Assert.Equal(99, r.Members);
        Assert.Equal(1, r.MaxMembers);
        Assert.Equal("", r.GameVersion);
        Assert.Equal(new[] { "IRONCLAD", "SILENT" }, r.Characters);
        Assert.Null(r.DbHash);
        Assert.Equal("", r.ModHash);
    }

    [Fact]
    public void Decode_BadModEntries_MakeListIncomplete()
    {
        var d = Minimal();
        d[LobbyKeys.ModChunkCount] = "1";
        d[LobbyKeys.ModChunk(0)] = "Good|1.0||g;Bad Id|1.0||g;Other|2.0|notanumber|o";
        RoomInfo r = LobbyCodec.Decode(1, d)!;
        Assert.False(r.ModListComplete);
        Assert.Equal(new[] { "Good" }, r.Mods.Select(m => m.Id));
    }

    [Fact]
    public void Decode_MissingChunk_MakesListIncomplete()
    {
        var d = Minimal();
        d[LobbyKeys.ModChunkCount] = "2";
        d[LobbyKeys.ModChunk(0)] = "A|1||g";
        Assert.False(LobbyCodec.Decode(1, d)!.ModListComplete);
    }

    [Fact]
    public void Decode_AbsurdChunkCount_IsIgnored()
    {
        var d = Minimal();
        d[LobbyKeys.ModChunkCount] = "100000";
        RoomInfo r = LobbyCodec.Decode(1, d)!;
        Assert.False(r.ModListComplete);
        Assert.Empty(r.Mods);
    }

    [Fact]
    public void Decode_TruncatedFlag_MakesListIncomplete()
    {
        var d = Minimal();
        d[LobbyKeys.ModChunkCount] = "1";
        d[LobbyKeys.ModChunk(0)] = "A|1||g";
        d[LobbyKeys.ModsTruncated] = "1";
        Assert.False(LobbyCodec.Decode(1, d)!.ModListComplete);
    }

    [Fact]
    public void Decode_OverlongPingLocation_IsDropped()
    {
        var d = Minimal();
        d[LobbyKeys.PingLocation] = new string('x', 5000);
        Assert.Null(LobbyCodec.Decode(1, d)!.PingLocation);
    }
}
