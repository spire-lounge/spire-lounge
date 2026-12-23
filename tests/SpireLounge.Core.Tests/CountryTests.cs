using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SpireLounge.Core;
using SpireLounge.Core.Chat;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#77: main language and country — codes, sl.pc, the profile settings, the flag atlas index, last-seen tags.</summary>
public class CountryTests
{
    private const ulong Host = 76561190000000001;
    private const ulong Guest = 76561190000000002;
    private const ulong Third = 76561190000000003;

    // ───────────── codes ─────────────

    [Theory]
    [InlineData("KR", "KR")]
    [InlineData("US", "US")]
    [InlineData("kr", null)]
    [InlineData("K", null)]
    [InlineData("KOR", null)]
    [InlineData("K1", null)]
    [InlineData("ÄB", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Normalize_TakesOnlyTwoCapitalLetters(string? raw, string? expected) =>
        Assert.Equal(expected, MemberCountries.Normalize(raw));

    [Theory]
    [InlineData("KR", "KR")]
    [InlineData(" kr ", "KR")]
    [InlineData("", null)]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    [InlineData("KOR", null)]
    public void FromSteam_CleansSteamsCode(string? raw, string? expected) =>
        Assert.Equal(expected, MemberCountries.FromSteam(raw));

    // ───────────── sl.pc ─────────────

    [Fact]
    public void Encode_KeepsOrder_DropsBadEntries()
    {
        string? text = MemberCountries.Encode(new[]
        {
            new MemberCountry(Host, "KR"),
            new MemberCountry(0, "US"),
            new MemberCountry(Guest, "us"),
            new MemberCountry(Third, "JP"),
            new MemberCountry(Host, "DE"),
        });
        Assert.Equal($"{Host}:KR,{Third}:JP", text);
        Assert.Null(MemberCountries.Encode(Array.Empty<MemberCountry>()));
        Assert.Null(MemberCountries.Encode(null));
    }

    [Fact]
    public void Decode_DoesNotTrustTheValue()
    {
        IReadOnlyList<MemberCountry> list = MemberCountries.Decode($"{Host}:KR,{Guest}:xx,junk,{Third}:JPN,0:US,{Host}:DE,{Third}:JP,{Guest}:US", 4);
        Assert.Equal(new[] { new MemberCountry(Host, "KR"), new MemberCountry(Third, "JP"), new MemberCountry(Guest, "US") }, list);
        Assert.Empty(MemberCountries.Decode(new string('1', MemberCountries.MaxEncodedChars + 1), 4));
        Assert.Single(MemberCountries.Decode($"{Host}:KR,{Guest}:US", 1));
    }

    [Fact]
    public void LobbyData_CarriesCountries_AndOlderHostsHaveNone()
    {
        var snapshot = new HostSnapshot
        {
            GameVersion = "v0.111.1",
            Title = "",
            HostSteamId = Host,
            HostName = "Host",
            MaxMembers = 4,
            Members = 2,
            MemberCountries = new[] { new MemberCountry(Host, "KR"), new MemberCountry(Guest, "AU") },
            MemberLanguages = new[] { new MemberLanguage(Host, "kor"), new MemberLanguage(Guest, "eng") },
        };
        Dictionary<string, string> data = LobbyCodec.Encode(snapshot);
        Assert.Equal($"{Host}:KR,{Guest}:AU", data[LobbyKeys.MemberCountries]);

        RoomInfo room = LobbyCodec.Decode(1, data)!;
        Assert.Equal("KR", room.HostCountry);
        Assert.Equal("AU", MemberCountries.Of(room.MemberCountries, Guest));

        data.Remove(LobbyKeys.MemberCountries);
        RoomInfo older = LobbyCodec.Decode(1, data)!;
        Assert.Empty(older.MemberCountries);
        Assert.Null(older.HostCountry);
        Assert.Equal("kor", older.HostLanguage); // languages unaffected
    }

    [Fact]
    public void NobodyShowingACountry_WritesNoKey()
    {
        var snapshot = new HostSnapshot { GameVersion = "v0.111.1", Title = "", HostSteamId = Host, MaxMembers = 4, Members = 1 };
        Assert.False(LobbyCodec.Encode(snapshot).ContainsKey(LobbyKeys.MemberCountries));
    }

    // ───────────── members line ─────────────

    [Fact]
    public void MemberViews_JoinUnlocksLanguagesAndCountries()
    {
        var unlocks = new[] { new MemberUnlock(Host, 10), new MemberUnlock(Guest, 3) };
        var languages = new[] { new MemberLanguage(Host, "kor"), new MemberLanguage(Guest, "eng") };
        var countries = new[] { new MemberCountry(Guest, "AU"), new MemberCountry(Third, "JP") };
        IReadOnlyList<MemberView> views = RoomDisplay.MemberViews(unlocks, languages, countries);
        Assert.Equal(new[]
        {
            new MemberView(Host, "KO", null, 10),
            new MemberView(Guest, "EN", "AU", 3),
            new MemberView(Third, "", "JP", null),
        }, views);

        var names = new Dictionary<ulong, string> { [Host] = "Ironside", [Guest] = "Moonfox" };
        Assert.Equal("Ironside KO A10 · Moonfox EN AU A3 · ? JP",
            RoomDisplay.Members(unlocks, languages, id => names.GetValueOrDefault(id, ""), countries: countries));
        // Without countries the #65 text is unchanged.
        Assert.Equal("Ironside KO A10 · Moonfox EN A3", RoomDisplay.Members(unlocks, languages, id => names[id]));
    }

    // ───────────── profile settings ─────────────

    [Fact]
    public void Profile_Defaults_GameLanguage_AndSteamCountry()
    {
        var p = new ProfileSettings();
        Assert.Equal(CountryChoice.Auto, ProfileSettings.DefaultCountry); // auto, can be turned off
        Assert.Equal(ProfileSettings.DefaultCountry, p.CountryChoice);
        Assert.Equal("kor", p.MainLanguage("kor"));
        Assert.Equal("KR", p.ShownCountry("KR"));
        Assert.Equal("KR", p.ShownCountry("kr"));
        Assert.Null(p.ShownCountry(""));
        Assert.Null(p.ShownCountry(null));
    }

    [Fact]
    public void Profile_ChosenAndHidden()
    {
        var p = new ProfileSettings { Language = "eng", CountryChoice = CountryChoice.Chosen, Country = "AU" };
        Assert.Equal("eng", p.MainLanguage("kor"));
        Assert.Equal("AU", p.ShownCountry("KR"));
        p.CountryChoice = CountryChoice.Hidden;
        Assert.Null(p.ShownCountry("KR"));
    }

    [Fact]
    public void Profile_Normalized_ChecksEveryValue()
    {
        Assert.Equal(CountryChoice.Auto, ProfileSettings.Normalized(null).CountryChoice);
        ProfileSettings odd = ProfileSettings.Normalized(new ProfileSettings { Language = "xyz", CountryChoice = (CountryChoice)99, Country = "korea" });
        Assert.Null(odd.Language);
        Assert.Equal(ProfileSettings.DefaultCountry, odd.CountryChoice);
        Assert.Null(odd.Country);
        // "Chosen" without a usable code falls back to the default rather than showing nothing by accident.
        Assert.Equal(ProfileSettings.DefaultCountry, ProfileSettings.Normalized(new ProfileSettings { CountryChoice = CountryChoice.Chosen, Country = null }).CountryChoice);
        ProfileSettings ok = ProfileSettings.Normalized(new ProfileSettings { Language = "jpn", CountryChoice = CountryChoice.Chosen, Country = "JP" });
        Assert.Equal("jpn", ok.Language);
        Assert.Equal("JP", ok.ShownCountry(null));
    }

    [Fact]
    public void Profile_LanguageChoices_GameFirst_ThenTheGamesLanguages()
    {
        IReadOnlyList<string?> choices = ProfileSettings.LanguageChoices();
        Assert.Null(choices[0]);
        Assert.Equal(MemberLanguages.Known.Count + 1, choices.Count);
        Assert.Contains("kor", choices);
    }

    [Fact]
    public void Profile_SurvivesTheSettingsFile()
    {
        var p = new ProfileSettings { Language = "eng", CountryChoice = CountryChoice.Hidden, Country = "AU" };
        string json = System.Text.Json.JsonSerializer.Serialize(p);
        ProfileSettings back = ProfileSettings.Normalized(System.Text.Json.JsonSerializer.Deserialize<ProfileSettings>(json));
        Assert.Equal("eng", back.Language);
        Assert.Equal(CountryChoice.Hidden, back.CountryChoice);
        Assert.Equal("AU", back.Country);
        // A file from before #77 has no profile: defaults.
        Assert.Equal(CountryChoice.Auto, ProfileSettings.Normalized(System.Text.Json.JsonSerializer.Deserialize<ProfileSettings>("{}")).CountryChoice);
    }

    [Fact]
    public void ChatNameTags_DefaultOn_AndKeptWhenNormalized()
    {
        Assert.True(new ChatSettings().NameTags);
        Assert.False(ChatSettings.Normalized(new ChatSettings { NameTags = false }).NameTags);
    }

    // ───────────── flag atlas index ─────────────

    [Fact]
    public void AtlasIndex_PlacesCellsRowByRow()
    {
        FlagAtlasIndex index = FlagAtlasIndex.Parse("cell=32x24 pad=1 cols=3\nAD AE AF\nKR US\n");
        Assert.Equal(new FlagCell(1, 1, 32, 24), index.Cell("AD"));
        Assert.Equal(new FlagCell(2 * 34 + 1, 1, 32, 24), index.Cell("AF"));
        Assert.Equal(new FlagCell(1, 26 + 1, 32, 24), index.Cell("KR"));
        Assert.Equal(new FlagCell(34 + 1, 26 + 1, 32, 24), index.Cell("US"));
        Assert.Null(index.Cell("JP"));
        Assert.Null(index.Cell(null));
        Assert.Equal(new[] { "AD", "AE", "AF", "KR", "US" }, index.Codes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("AD AE")]
    [InlineData("cell=32 pad=1 cols=3\nAD")]
    [InlineData("cell=32x24 pad=-1 cols=3\nAD")]
    [InlineData("cell=32x24 pad=1 cols=0\nAD")]
    public void AtlasIndex_UnreadableIsEmpty(string? text) => Assert.Empty(FlagAtlasIndex.Parse(text).Codes);

    [Fact]
    public void AtlasIndex_SkipsBadCodes_ButKeepsTheirCells()
    {
        FlagAtlasIndex index = FlagAtlasIndex.Parse("cell=10x5 pad=0 cols=2\nkr XX1 US\n");
        Assert.False(index.Has("kr"));
        Assert.Equal(new FlagCell(0, 5, 10, 5), index.Cell("US")); // third cell: row 1, column 0
    }

    /// <summary>The atlas the mod carries: every cell inside the picture, the countries people are likely to show.</summary>
    [Fact]
    public void ShippedAtlas_HasTheCountries_AndFitsThePicture()
    {
        string dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "art", "flags", "flags.txt"))) dir = Path.GetDirectoryName(dir)!;
        Assert.NotNull(dir);
        FlagAtlasIndex index = FlagAtlasIndex.Parse(File.ReadAllText(Path.Combine(dir!, "art", "flags", "flags.txt")));
        Assert.True(index.Codes.Count >= 240, $"{index.Codes.Count} flags");
        foreach (string code in new[] { "KR", "US", "JP", "CN", "TW", "HK", "DE", "FR", "GB", "AU", "BR", "RU", "XK" }) Assert.True(index.Has(code), code);
        foreach (string code in new[] { "EU", "UN", "XX" }) Assert.False(index.Has(code), code);

        byte[] png = File.ReadAllBytes(Path.Combine(dir!, "art", "flags", "flags.png"));
        int width = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19]; // IHDR
        int height = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
        Assert.True(png.Length < 64 * 1024, $"{png.Length} bytes");
        foreach (string code in index.Codes)
        {
            FlagCell c = index.Cell(code)!.Value;
            Assert.True(c.X >= 0 && c.Y >= 0 && c.X + c.Width <= width && c.Y + c.Height <= height, code);
        }
    }

    // ───────────── last seen (recent and blocked lists) ─────────────

    [Fact]
    public void PeopleTags_RememberNewestFirst_AndKeepWhatALaterReadMissed()
    {
        var tags = new PeopleTags();
        Assert.True(tags.Remember(Guest, "eng", "AU"));
        Assert.True(tags.Remember(Third, "jpn", null));
        Assert.Equal(Third, tags.All[0].SteamId);
        Assert.True(tags.Remember(Guest, null, null)); // moved to the front, values kept
        Assert.Equal(new PersonTag(Guest, "eng", "AU"), tags.All[0]);
        Assert.False(tags.Remember(Guest, "eng", "AU")); // nothing new
        Assert.True(tags.Remember(Guest, "kor", "KR"));
        Assert.Equal(new PersonTag(Guest, "kor", "KR"), tags.Get(Guest));
        Assert.False(tags.Remember(0, "eng", "US"));
        Assert.False(tags.Remember(Host, "bad!", "usa"));
        Assert.Null(tags.Get(Host));
    }

    [Fact]
    public void PeopleTags_KeepOnly_AndTheCap()
    {
        var tags = new PeopleTags();
        for (ulong i = 1; i <= PeopleTags.Max + 5; i++) tags.Remember(i, "eng", "US");
        Assert.Equal(PeopleTags.Max, tags.All.Count);
        Assert.Null(tags.Get(1)); // the oldest went
        Assert.True(tags.KeepOnly(id => id % 2 == 0));
        Assert.All(tags.All, t => Assert.Equal(0UL, t.SteamId % 2));
    }

    [Fact]
    public void PeopleTags_SettingsFile_RoundTrip_AndChecks()
    {
        var tags = new PeopleTags();
        tags.Remember(Guest, "eng", "AU");
        List<PersonTagRecord> saved = PeopleTags.Format(tags.All);
        saved.Add(new PersonTagRecord { Id = "nope", Lang = "eng", Country = "US" });
        saved.Add(new PersonTagRecord { Id = Third.ToString(), Lang = "<b>", Country = "usa" });
        var back = new PeopleTags(PeopleTags.Parse(saved));
        Assert.Equal(new[] { new PersonTag(Guest, "eng", "AU") }, back.All);
    }
}
