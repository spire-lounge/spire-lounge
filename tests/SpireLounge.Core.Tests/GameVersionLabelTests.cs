using System;
using System.Collections.Generic;
using System.Linq;
using SpireLounge.Localization;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#161: the game's branch and version in words — what another host's data may say, and which rooms were hidden.</summary>
public class GameVersionLabelTests
{
    private const long Now = 1_800_000_000;

    private static LocalProfile Me(GameBranch branch) => new() { SteamId = 1, GameVersion = "v0.115.0", DbHash = 7, Branch = branch };

    private static RoomInfo Room(int n, string version, string branch)
    {
        var s = new HostSnapshot
        {
            GameVersion = version, Branch = branch, Title = "t" + n, HostSteamId = 100UL + (ulong)n, HostName = "h" + n,
            Members = 1, MaxMembers = 4, HeartbeatUnix = Now, DbHash = 7, LobbyId = 1000UL + (ulong)n,
        };
        return LobbyCodec.Decode(s.LobbyId, LobbyCodec.Encode(s), requireListed: true)!;
    }

    private static RoomListView List(GameBranch mine, params RoomInfo[] rooms) => RoomList.Build(rooms, Me(mine), Now, _ => 10);

    [Theory]
    [InlineData("Production", GameBranch.Public)] // the game's enum names, as every Lounge since 0.1 writes them
    [InlineData("PublicBeta", GameBranch.Beta)]
    [InlineData("PrivateBeta", GameBranch.Unknown)]
    [InlineData("None", GameBranch.Unknown)]
    [InlineData("", GameBranch.Unknown)]
    [InlineData("production", GameBranch.Unknown)]
    [InlineData("1", GameBranch.Unknown)]
    [InlineData("[b]Beta[/b] join evil.example", GameBranch.Unknown)]
    public void OnlyTheGamesOwnBranchNamesAreRead(string written, GameBranch read)
    {
        Assert.Equal(read, Room(1, "v0.111.1", written).Branch);
    }

    [Fact]
    public void HiddenRooms_AllOnTheOtherBranch_SayWhich()
    {
        RoomListView v = List(GameBranch.Beta, Room(1, "v0.111.1", "Production"), Room(2, "v0.111.0", "Production"), Room(3, "v0.115.0", "PublicBeta"));
        Assert.Equal((1, 2, GameBranch.Public), (v.Rows.Count, v.HiddenOtherVersion, v.HiddenVersionBranch));
        v = List(GameBranch.Public, Room(1, "v0.116.0", "PublicBeta"));
        Assert.Equal((1, GameBranch.Beta), (v.HiddenOtherVersion, v.HiddenVersionBranch));
        v = List(GameBranch.Unknown, Room(1, "v0.116.0", "PublicBeta")); // mine unknown: theirs still says something
        Assert.Equal(GameBranch.Beta, v.HiddenVersionBranch);
    }

    [Fact]
    public void HiddenRooms_MixedUnknownOrMyOwnBranch_AreOtherVersions()
    {
        RoomInfo pub = Room(1, "v0.111.1", "Production"), beta = Room(2, "v0.114.0", "PublicBeta"), none = Room(3, "v0.110.0", "None");
        Assert.Equal(GameBranch.Unknown, List(GameBranch.Beta, pub, beta).HiddenVersionBranch);
        Assert.Equal(GameBranch.Unknown, List(GameBranch.Beta, pub, none).HiddenVersionBranch);
        Assert.Equal(GameBranch.Unknown, List(GameBranch.Beta, none).HiddenVersionBranch);
        Assert.Equal(GameBranch.Unknown, List(GameBranch.Beta, beta).HiddenVersionBranch);
        Assert.Equal((0, GameBranch.Unknown), (List(GameBranch.Beta).HiddenOtherVersion, List(GameBranch.Beta).HiddenVersionBranch));
    }

    [Fact]
    public void TheBranchNeverDecidesWhoCanJoin()
    {
        RoomListView v = List(GameBranch.Public, Room(1, "v0.115.0", "PublicBeta")); // the beta went public: one version, two names
        Assert.Equal(0, v.HiddenOtherVersion);
        Assert.Single(v.Rows);
    }

    [Theory]
    [InlineData("Beta", "v0.115.0", "Beta v0.115.0")]
    [InlineData("", "v0.115.0", "v0.115.0")]
    [InlineData("Beta", "", "Beta")]
    [InlineData("", "", "?")]
    public void Labels(string word, string version, string label) => Assert.Equal(label, GameBranches.Label(word, version));

    private static string Acf(string? mounted, string? wanted) =>
        "\"AppState\"\n{\n\t\"appid\"\t\t\"2868840\"\n\t\"UserConfig\"\n\t{\n" + (wanted == null ? "" : $"\t\t\"BetaKey\"\t\t\"{wanted}\"\n")
        + "\t}\n\t\"MountedConfig\"\n\t{\n" + (mounted == null ? "" : $"\t\t\"BetaKey\"\t\t\"{mounted}\"\n") + "\t}\n}\n";

    [Theory]
    [InlineData("public-beta", "public-beta", "PublicBeta")]
    [InlineData(null, null, "Production")]
    [InlineData("", "", "Production")]
    [InlineData("public", null, "Production")]
    [InlineData("public-beta", "public", "PublicBeta")] // being switched: what is on the disk counts
    [InlineData(null, "public-beta", "PublicBeta")]
    [InlineData("private-qa", null, "PrivateBeta")]
    [InlineData("old-build", null, "None")]
    public void SteamCmdManifest_SaysTheBranch(string? mounted, string? wanted, string name)
    {
        Assert.Equal(name, SteamManifest.BranchName(Acf(mounted, wanted)));
        Assert.Equal(name, SteamManifest.BranchName(Acf(mounted, wanted).Replace("\n", "\r\n")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a manifest")]
    public void NoManifest_SaysNothing(string text) => Assert.Null(SteamManifest.BranchName(text));

    private static string Arrange(float room, params string[] parts) => StatusLine.Arrange(parts, s => s.Length, room);

    [Fact]
    public void StatusLine_OneLineWhenItFits()
    {
        Assert.Equal("Beta v1  ·  Rooms: 3", Arrange(20, "Beta v1", "Rooms: 3"));
        Assert.Equal("Beta v1", Arrange(3, "Beta v1")); // nowhere to break
        Assert.Equal("", Arrange(3));
        Assert.Equal("a  ·  b", Arrange(0, "a", "b")); // not laid out yet
    }

    [Fact]
    public void StatusLine_TwoLines_BrokenBetweenParts_AsEvenAsPossible()
    {
        Assert.Equal("aaaa  ·  bbbb\ncccc  ·  dddd", Arrange(20, "aaaa", "bbbb", "cccc", "dddd"));
        Assert.Equal("aaaa\nbbbbbbbbbbbbbbbbbbbbbb", Arrange(20, "aaaa", "bbbbbbbbbbbbbbbbbbbbbb"));
    }

    /// <summary>The words for both branches differ in every language, and every count says how many.</summary>
    [Fact]
    public void Words_InEveryLanguage()
    {
        var tables = Strings.ByLanguage.Append(new KeyValuePair<string, IReadOnlyDictionary<string, string>>("eng", Strings.Eng)).ToList();
        Assert.Equal(16, tables.Count);
        foreach (var (language, t) in tables)
        {
            Assert.True(t["BRANCH.public"] != t["BRANCH.beta"], language);
            string[] hidden = { t["LIST.hiddenVersion"], t["LIST.hiddenPublic"], t["LIST.hiddenBeta"] };
            Assert.True(hidden.Distinct().Count() == 3, language);
            Assert.All(hidden, h => Assert.Contains("{count}", h));
        }
    }
}
