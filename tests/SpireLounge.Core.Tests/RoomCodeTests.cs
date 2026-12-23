using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

public class RoomCodeTests
{
    [Fact]
    public void Alphabet_Has32DistinctSymbols_WithoutLookAlikes()
    {
        Assert.Equal(32, RoomCode.Alphabet.Length);
        Assert.Equal(32, RoomCode.Alphabet.Distinct().Count());
        foreach (char c in "OILU") Assert.DoesNotContain(c, RoomCode.Alphabet);
    }

    [Fact]
    public void Generate_MakesCanonicalCodes_ThatDiffer()
    {
        var seen = new HashSet<string>();
        for (int i = 0; i < 500; i++)
        {
            string code = RoomCode.Generate();
            Assert.Equal(RoomCode.Length, code.Length);
            Assert.True(RoomCode.IsCanonical(code), code);
            seen.Add(code);
        }
        Assert.True(seen.Count > 495); // 32^6 codes: a repeat in 500 is ~1 in 10,000
    }

    [Fact]
    public void Generate_UsesEverySymbol()
    {
        var used = new HashSet<char>();
        for (int i = 0; i < 400; i++) used.UnionWith(RoomCode.Generate());
        Assert.Equal(32, used.Count);
    }

    [Theory]
    [InlineData("K7Q2MX", "K7Q2MX")]
    [InlineData("k7q2mx", "K7Q2MX")]
    [InlineData(" k7q-2mx ", "K7Q2MX")]
    [InlineData("O0OIL1", "000111")]
    [InlineData("oil   000", "011000")]
    [InlineData("Ｋ７Ｑ２ＭＸ", "K7Q2MX")] // full-width input
    public void Normalize_FoldsCaseAndLookAlikes(string typed, string expected) =>
        Assert.Equal(expected, RoomCode.Normalize(typed));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("K7Q2M")]      // too short
    [InlineData("K7Q2MXA")]    // too long
    [InlineData("K7Q2MU")]     // U is no code symbol
    [InlineData("K7Q2M!")]
    [InlineData("K7Q2Mé")]
    [InlineData("한글코드입니")]
    public void Normalize_RejectsWhatIsNoCode(string? typed) => Assert.Null(RoomCode.Normalize(typed));

    [Theory]
    [InlineData("k7", "K7")]
    [InlineData("k7q2mx99", "K7Q2MX")]   // the field never holds more than six
    [InlineData("k!7?u", "K7")]           // unknown symbols disappear while typing
    [InlineData("o-i-l", "011")]
    [InlineData(null, "")]
    public void CleanInput_ShowsOnlyCodeSymbols(string? typed, string expected) =>
        Assert.Equal(expected, RoomCode.CleanInput(typed));

    [Theory]
    [InlineData("K7Q2MX", true)]
    [InlineData("k7q2mx", false)]
    [InlineData("K7Q2MO", false)]
    [InlineData("K7Q2M", false)]
    [InlineData(null, false)]
    public void IsCanonical(string? code, bool expected) => Assert.Equal(expected, RoomCode.IsCanonical(code));

    [Fact]
    public void Visibility_PublicAndListed()
    {
        Assert.False(RoomVisibility.FriendsOnly.IsPublic());
        Assert.False(RoomVisibility.FriendsOnly.IsListed());
        Assert.True(RoomVisibility.Lounge.IsPublic());
        Assert.True(RoomVisibility.Lounge.IsListed());
        Assert.True(RoomVisibility.CodeOnly.IsPublic());
        Assert.False(RoomVisibility.CodeOnly.IsListed());
    }

    // ───────────────────────────── protocol ─────────────────────────────

    [Fact]
    public void Codec_WritesAndReadsTheCode()
    {
        HostSnapshot s = LobbyCodecTests.Snapshot() with { Code = "K7Q2MX" };
        Dictionary<string, string> data = LobbyCodec.Encode(s);
        Assert.Equal("K7Q2MX", data[LobbyKeys.Code]);
        Assert.Equal("1", data[LobbyKeys.Protocol]); // the code is an added key, not a new protocol
        RoomInfo r = LobbyCodec.Decode(1, data)!;
        Assert.Equal("K7Q2MX", r.Code);
        Assert.True(r.Listed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("k7q2mx")]
    [InlineData("TOOLONGCODE")]
    public void Codec_LeavesOutCodesThatAreNotCanonical(string? code)
    {
        Dictionary<string, string> data = LobbyCodec.Encode(LobbyCodecTests.Snapshot() with { Code = code });
        Assert.False(data.ContainsKey(LobbyKeys.Code));
    }

    [Fact]
    public void Codec_DropsAMalformedCodeFromAnotherPlayer()
    {
        Dictionary<string, string> data = LobbyCodec.Encode(LobbyCodecTests.Snapshot());
        data[LobbyKeys.Code] = "[url]x";
        Assert.Equal("", LobbyCodec.Decode(1, data)!.Code);
    }

    [Fact]
    public void Codec_CodeOnlyRoom_IsLeftOutOfTheList_ButFoundByCode()
    {
        HostSnapshot s = LobbyCodecTests.Snapshot() with { Code = "K7Q2MX", Listed = false };
        Dictionary<string, string> data = LobbyCodec.Encode(s);
        Assert.Equal("0", data[LobbyKeys.Listed]);

        Assert.Null(LobbyCodec.Decode(1, data)); // the room list (and 0.1.x / 0.2.x readers) never show it
        RoomInfo r = LobbyCodec.Decode(1, data, requireListed: false)!;
        Assert.False(r.Listed);
        Assert.Equal("K7Q2MX", r.Code);
        Assert.Equal("10승 노모 3~4인 ✓", r.Title);
    }

    [Fact]
    public void Codec_RoomFromAnOlderLounge_HasNoCode()
    {
        Dictionary<string, string> data = LobbyCodec.Encode(LobbyCodecTests.Snapshot());
        Assert.False(data.ContainsKey(LobbyKeys.Code));
        Assert.Equal("", LobbyCodec.Decode(1, data)!.Code);
    }

    // ───────────────────────────── lookup ─────────────────────────────

    private const long Now = 1_797_310_100;

    private static RoomInfo Room(ulong lobby, string code, long heartbeat, bool listed = false) =>
        LobbyCodec.Decode(lobby, LobbyCodec.Encode(LobbyCodecTests.Snapshot() with { Code = code, Listed = listed, HeartbeatUnix = heartbeat }), requireListed: false)!;

    [Fact]
    public void Lookup_NothingFound()
    {
        CodeLookupResult r = RoomCodeLookup.Choose(new RoomInfo[0], "K7Q2MX", Now);
        Assert.Equal(CodeLookupOutcome.NotFound, r.Outcome);
        Assert.Null(r.Room);
    }

    [Fact]
    public void Lookup_OneRoom_ListedOrNot()
    {
        Assert.Equal(1UL, RoomCodeLookup.Choose(new[] { Room(1, "K7Q2MX", Now - 5) }, "K7Q2MX", Now).Room!.LobbyId);
        Assert.Equal(2UL, RoomCodeLookup.Choose(new[] { Room(2, "K7Q2MX", Now - 5, listed: true) }, "K7Q2MX", Now).Room!.LobbyId);
    }

    [Fact]
    public void Lookup_SeveralRooms_AllOffered_NewestFirst()
    {
        RoomInfo older = Room(1, "K7Q2MX", Now - 90);
        RoomInfo newer = Room(2, "K7Q2MX", Now - 3);
        RoomInfo middle = Room(3, "K7Q2MX", Now - 40);
        CodeLookupResult r = RoomCodeLookup.Choose(new[] { older, newer, middle }, "K7Q2MX", Now);
        Assert.Equal(CodeLookupOutcome.Several, r.Outcome);
        Assert.Equal(new ulong[] { 2, 3, 1 }, r.Rooms.Select(x => x.LobbyId));
        Assert.Equal(2UL, r.Room!.LobbyId);
    }

    [Fact]
    public void Lookup_OneLiveRoomAmongAbandoned_IsFound_NotSeveral()
    {
        CodeLookupResult r = RoomCodeLookup.Choose(new[] { Room(1, "K7Q2MX", Now - 1000), Room(2, "K7Q2MX", Now - 3) }, "K7Q2MX", Now);
        Assert.Equal(CodeLookupOutcome.Found, r.Outcome);
        Assert.Single(r.Rooms);
    }

    [Fact]
    public void Lookup_SameLobbyTwice_CountsOnce_AndChoicesAreCapped()
    {
        Assert.Equal(CodeLookupOutcome.Found, RoomCodeLookup.Choose(new[] { Room(7, "K7Q2MX", Now), Room(7, "K7Q2MX", Now) }, "K7Q2MX", Now).Outcome);
        IEnumerable<RoomInfo> many = Enumerable.Range(1, 9).Select(i => Room((ulong)i, "K7Q2MX", Now - i));
        Assert.Equal(RoomCodeLookup.MaxChoices, RoomCodeLookup.Choose(many, "K7Q2MX", Now).Rooms.Count);
    }

    // ───────────────────────────── host side: unique codes (#16) ─────────────────────────────

    private const ulong Me = 76561190000000001; // the host of LobbyCodecTests.Snapshot()

    private static RoomInfo RoomOf(ulong lobby, ulong host, string code, long heartbeat) =>
        Room(lobby, code, heartbeat) with { HostSteamId = host };

    [Fact]
    public void IsTaken_OnlyByAnotherHostsLiveRoom()
    {
        const ulong other = 76561190000000002;
        Assert.False(RoomCodeLookup.IsTaken(new RoomInfo[0], "K7Q2MX", 10, Me, Now));
        Assert.True(RoomCodeLookup.IsTaken(new[] { RoomOf(11, other, "K7Q2MX", Now) }, "K7Q2MX", 10, Me, Now));
        // My own lobby, and an older lobby of mine still listed (restart that keeps the code, #15), never count.
        Assert.False(RoomCodeLookup.IsTaken(new[] { RoomOf(10, Me, "K7Q2MX", Now) }, "K7Q2MX", 10, Me, Now));
        Assert.False(RoomCodeLookup.IsTaken(new[] { RoomOf(9, Me, "K7Q2MX", Now) }, "K7Q2MX", 10, Me, Now));
        // Abandoned rooms and other codes don't either.
        Assert.False(RoomCodeLookup.IsTaken(new[] { RoomOf(11, other, "K7Q2MX", Now - 1000) }, "K7Q2MX", 10, Me, Now));
        Assert.False(RoomCodeLookup.IsTaken(new[] { RoomOf(11, other, "AAAAAA", Now) }, "K7Q2MX", 10, Me, Now));
    }

    [Fact]
    public async Task Claim_FreeCode_IsKept_AfterOneCheck()
    {
        CodeClaim c = await RoomCodeClaim.ClaimAsync("K7Q2MX", () => "ZZZZZZ", _ => Task.FromResult<bool?>(false));
        Assert.Equal(new CodeClaim("K7Q2MX", CodeClaimOutcome.Free, 1), c);
    }

    [Fact]
    public async Task Claim_TakenCode_DrawsAgain_UntilFree()
    {
        var taken = new HashSet<string> { "K7Q2MX", "AAAAAA" };
        var draws = new Queue<string>(new[] { "AAAAAA", "BBBBBB" });
        var asked = new List<string>();
        CodeClaim c = await RoomCodeClaim.ClaimAsync("K7Q2MX", draws.Dequeue, code =>
        {
            asked.Add(code);
            return Task.FromResult<bool?>(taken.Contains(code));
        });
        Assert.Equal(new CodeClaim("BBBBBB", CodeClaimOutcome.Free, 3), c);
        Assert.Equal(new[] { "K7Q2MX", "AAAAAA", "BBBBBB" }, asked);
    }

    [Fact]
    public async Task Claim_RedrawsTheSameCode_IsSkipped()
    {
        var draws = new Queue<string>(new[] { "K7Q2MX", "K7Q2MX", "CCCCCC" });
        CodeClaim c = await RoomCodeClaim.ClaimAsync("K7Q2MX", draws.Dequeue, code => Task.FromResult<bool?>(code == "K7Q2MX"));
        Assert.Equal("CCCCCC", c.Code);
        Assert.Equal(2, c.Checks);
    }

    [Fact]
    public async Task Claim_SteamUnavailable_KeepsTheCodeUnchecked()
    {
        CodeClaim c = await RoomCodeClaim.ClaimAsync("K7Q2MX", () => "ZZZZZZ", _ => Task.FromResult<bool?>(null));
        Assert.Equal(new CodeClaim("K7Q2MX", CodeClaimOutcome.Unchecked, 1), c);
    }

    [Fact]
    public async Task Claim_GivesUp_AfterMaxChecks_WithTheLastCode()
    {
        int n = 0;
        CodeClaim c = await RoomCodeClaim.ClaimAsync("K7Q2MX", () => "NEW00" + (++n), _ => Task.FromResult<bool?>(true));
        Assert.Equal(CodeClaimOutcome.GaveUp, c.Outcome);
        Assert.Equal(RoomCodeClaim.MaxChecks, c.Checks);
        Assert.Equal("NEW00" + (RoomCodeClaim.MaxChecks - 1), c.Code);
    }

    [Fact]
    public void Lookup_IgnoresOtherCodesAndAbandonedRooms()
    {
        RoomInfo other = Room(1, "AAAAAA", Now);
        RoomInfo stale = Room(2, "K7Q2MX", Now - 1000);
        RoomInfo none = Room(3, "", Now);
        Assert.Equal(CodeLookupOutcome.NotFound, RoomCodeLookup.Choose(new[] { other, stale, none }, "K7Q2MX", Now).Outcome);
    }

    [Fact]
    public void Throttle_LetsOneThroughPerInterval()
    {
        var t = new Throttle(3);
        Assert.True(t.TryEnter(100));
        Assert.False(t.TryEnter(101));
        Assert.Equal(1.5, t.WaitSeconds(101.5), 3);
        Assert.False(t.TryEnter(102.9));
        Assert.True(t.TryEnter(103));
        Assert.False(t.TryEnter(104));
    }
}
