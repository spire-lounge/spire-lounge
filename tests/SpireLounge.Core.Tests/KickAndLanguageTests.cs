using System;
using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#65: sending players away (kick list, gate) and players' game languages (sl.lang / sl.pl).</summary>
public class KickAndLanguageTests
{
    private const ulong Host = 76561190000000001;
    private const ulong Guest = 76561190000000002;
    private const ulong Third = 76561190000000003;

    // ───────────── kick list ─────────────

    [Fact]
    public void KickList_AddsOnce_AndIgnoresZero()
    {
        var list = new KickList();
        Assert.True(list.Add(Guest));
        Assert.False(list.Add(Guest));
        Assert.False(list.Add(0));
        Assert.True(list.Contains(Guest));
        Assert.False(list.Contains(Third));
        Assert.False(list.Contains(0));
        Assert.Equal(1, list.Count);
    }

    [Fact]
    public void KickList_ForgetsTheOldest_PastTheLimit()
    {
        var list = new KickList();
        for (ulong i = 1; i <= KickList.Max + 1; i++) list.Add(i);
        Assert.Equal(KickList.Max, list.Count);
        Assert.False(list.Contains(1));
        Assert.True(list.Contains(KickList.Max + 1));
    }

    [Fact]
    public void ANewRoom_StartsWithAnEmptyList()
    {
        // HostSession makes one list per lobby: opening the room again lets everyone back in.
        Assert.Equal(0, new KickList().Count);
    }

    [Theory]
    [InlineData(RoomStage.Lobby, Guest, true)]
    [InlineData(RoomStage.Loaded, Guest, false)] // a saved run needs its players
    [InlineData(RoomStage.Lobby, Host, false)] // never the host
    [InlineData(RoomStage.Lobby, 0ul, false)]
    public void CanKick_OnlyOthers_InANewRunsLobby(RoomStage stage, ulong target, bool expected)
    {
        Assert.Equal(expected, Kicks.CanKick(stage, target, Host));
    }

    // ───────────── gate ─────────────

    [Fact]
    public void Gate_KeepsKickedPlayersOut()
    {
        var room = new KickList();
        room.Add(76561190000000150);
        Assert.Equal(GateDecision.Kicked, LoungeGate.Decide(room.Contains(76561190000000150), blocked: false));
        Assert.Equal(GateDecision.LetIn, LoungeGate.Decide(room.Contains(76561190000009999), blocked: false));
    }

    // ───────────── language codes ─────────────

    [Theory]
    [InlineData("kor", "kor")]
    [InlineData("eng", "eng")]
    [InlineData("xyz", "xyz")] // a later game's language: kept
    [InlineData("KOR", null)]
    [InlineData("ko", null)]
    [InlineData("kore", null)]
    [InlineData("k0r", null)]
    [InlineData("k r", null)]
    [InlineData("한국어", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("[b]x", null)]
    public void Normalize_TakesThreeLowercaseLetters(string? raw, string? expected)
    {
        Assert.Equal(expected, MemberLanguages.Normalize(raw));
    }

    [Theory]
    [InlineData("kor", "KO")]
    [InlineData("eng", "EN")]
    [InlineData("jpn", "JA")]
    [InlineData("zhs", "ZH")]
    [InlineData("zht", "ZH-TW")]
    [InlineData("esp", "ES-LA")]
    [InlineData("spa", "ES")]
    [InlineData("ptb", "PT-BR")]
    [InlineData("xyz", "XYZ")]
    [InlineData("bad!", "")]
    [InlineData(null, "")]
    public void Label_IsShortLatin(string? code, string expected)
    {
        Assert.Equal(expected, MemberLanguages.Label(code));
    }

    [Fact]
    public void EveryGameLanguage_HasALabel_InAsciiCapitals()
    {
        Assert.Equal(16, MemberLanguages.Known.Count);
        foreach (string code in MemberLanguages.Known)
        {
            Assert.True(MemberLanguages.IsKnown(code));
            string label = MemberLanguages.Label(code);
            Assert.NotEmpty(label);
            Assert.All(label, c => Assert.True(c is >= 'A' and <= 'Z' or '-'));
        }
    }

    // ───────────── sl.pl ─────────────

    [Fact]
    public void Codec_RoundTrips_Languages()
    {
        HostSnapshot s = LobbyCodecTests.Snapshot() with
        {
            MemberLanguages = new[] { new MemberLanguage(Host, "kor"), new MemberLanguage(Guest, "eng") },
        };
        Dictionary<string, string> data = LobbyCodec.Encode(s);
        Assert.Equal($"{Host}:kor,{Guest}:eng", data[LobbyKeys.MemberLanguages]);
        RoomInfo r = LobbyCodec.Decode(9, data)!;
        Assert.Equal(new[] { new MemberLanguage(Host, "kor"), new MemberLanguage(Guest, "eng") }, r.MemberLanguages);
    }

    [Fact]
    public void Codec_NoLanguages_NoKey()
    {
        Dictionary<string, string> data = LobbyCodec.Encode(LobbyCodecTests.Snapshot());
        Assert.False(data.ContainsKey(LobbyKeys.MemberLanguages));
        Assert.Empty(LobbyCodec.Decode(9, data)!.MemberLanguages);
    }

    [Fact]
    public void Encode_LeavesOutBadEntries()
    {
        string? text = MemberLanguages.Encode(new[]
        {
            new MemberLanguage(Host, "kor"), new MemberLanguage(0, "eng"), new MemberLanguage(Guest, "EN"),
            new MemberLanguage(Third, "jpn"), new MemberLanguage(Third, "eng"),
        });
        Assert.Equal($"{Host}:kor,{Third}:jpn", text);
        Assert.Null(MemberLanguages.Encode(new[] { new MemberLanguage(Guest, "bad") with { Language = "x" } }));
        Assert.Null(MemberLanguages.Encode(null));
    }

    [Theory]
    [InlineData("76561190000000002:eng,garbage,:kor,0:kor,76561190000000002:kor,76561190000000003:KOR,76561190000000001:jpn")]
    public void Decode_DoesNotTrustTheHost(string text)
    {
        IReadOnlyList<MemberLanguage> list = MemberLanguages.Decode(text, 4);
        Assert.Equal(new[] { new MemberLanguage(Guest, "eng"), new MemberLanguage(Host, "jpn") }, list);
    }

    [Fact]
    public void Decode_TakesAtMostTheMaxPlayers_AndIgnoresHugeValues()
    {
        string four = string.Join(",", Enumerable.Range(1, 4).Select(i => $"{i}:eng"));
        Assert.Equal(2, MemberLanguages.Decode(four, 2).Count);
        Assert.Empty(MemberLanguages.Decode(new string('1', MemberLanguages.MaxEncodedChars + 1), 4));
        Assert.Empty(MemberLanguages.Decode(null, 4));
    }

    // ───────────── display ─────────────

    private static string Name(ulong id) => id switch { Host => "Ironside", Guest => "Moonfox", _ => "" };

    [Fact]
    public void Members_ShowsLanguageAndUnlock()
    {
        string text = RoomDisplay.Members(
            new[] { new MemberUnlock(Host, 10), new MemberUnlock(Guest, 3) },
            new[] { new MemberLanguage(Guest, "eng"), new MemberLanguage(Host, "kor") },
            Name);
        Assert.Equal("Ironside KO A10 · Moonfox EN A3", text);
    }

    [Fact]
    public void Members_LeavesOutWhatNobodyWrote()
    {
        // An older player (no sl.lang), a saved run's lobby (no unlocks), a name Steam hasn't sent.
        Assert.Equal("Ironside KO A10 · Moonfox A3",
            RoomDisplay.Members(new[] { new MemberUnlock(Host, 10), new MemberUnlock(Guest, 3) }, new[] { new MemberLanguage(Host, "kor") }, Name));
        Assert.Equal("Ironside KO · ? JA",
            RoomDisplay.Members(Array.Empty<MemberUnlock>(), new[] { new MemberLanguage(Host, "kor"), new MemberLanguage(Third, "jpn") }, Name));
        Assert.Equal("", RoomDisplay.Members(Array.Empty<MemberUnlock>(), Array.Empty<MemberLanguage>(), Name));
    }

    [Fact]
    public void Members_SameAsUnlockLine_WithoutLanguages()
    {
        var unlocks = new[] { new MemberUnlock(Host, 10), new MemberUnlock(Guest, 3) };
        Assert.Equal(RoomDisplay.MemberUnlocks(unlocks, Name), RoomDisplay.Members(unlocks, Array.Empty<MemberLanguage>(), Name));
    }
}
