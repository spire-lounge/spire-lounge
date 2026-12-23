using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#125: the list window's rows, search and order, and the CLDR name table it reads.</summary>
public class PickListTests
{
    private const string Table =
        "# comment\n" +
        "ui\teng\tkor\tjpn\n" +
        "L\tjpn\tJapanese\t일본어\t日本語\n" +
        "L\tkor\tKorean\t한국어\t韓国語\n" +
        "L\tbad!\tX\tX\tX\n" +
        "C\tKR\tSouth Korea\t대한민국\t韓国\n" +
        "C\tJP\tJapan\t\t日本\n" +
        "C\tkr\tlower\tlower\tlower\n" +
        "C\tUS\n";

    [Fact]
    public void Names_ReadInTheGameLanguage_FallingBackToEnglish()
    {
        LocaleNames names = LocaleNames.Parse(Table);
        Assert.Equal("일본어", names.Language("jpn", "kor"));
        Assert.Equal("Japanese", names.Language("jpn", "eng"));
        Assert.Equal("Japanese", names.Language("jpn", "tha")); // a column the table lacks
        Assert.Equal("대한민국", names.Country("KR", "kor"));
        Assert.Equal("Japan", names.Country("JP", "kor")); // empty cell
        Assert.Null(names.Country("FR", "kor"));
        Assert.Null(names.Language(null, "kor"));
        Assert.Equal(new[] { "KR", "JP" }, names.Countries); // "kr" and the short line are skipped
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("garbage\nmore\tgarbage")]
    [InlineData("L\tjpn\tJapanese")] // a row before the header
    public void Names_NeverThrowOnABrokenTable(string? text)
    {
        LocaleNames names = LocaleNames.Parse(text);
        Assert.Null(names.Language("jpn", "eng"));
        Assert.Empty(names.Countries);
    }

    [Fact]
    public void Row_IsNameAndCode()
    {
        Assert.Equal("일본어 (JA)", PickList.Text(new PickItem("jpn", "일본어", "JA")));
        Assert.Equal("Don't show", PickList.Text(new PickItem("hidden", "Don't show", Special: true)));
    }

    private static readonly IReadOnlyList<PickItem> Countries = PickList.Order(new[]
    {
        new PickItem("auto", "Steam (KR)", Special: true),
        new PickItem("hidden", "Don't show", Special: true),
        new PickItem("UA", "Ukraine", "UA", Flag: "UA"),
        new PickItem("KR", "대한민국", "KR", Also: "South Korea", Flag: "KR"),
        new PickItem("KP", "북한", "KP", Also: "North Korea", Flag: "KP"),
        new PickItem("JP", "일본", "JP", Also: "Japan", Flag: "JP"),
        new PickItem("CI", "Côte d’Ivoire", "CI", Flag: "CI"),
    }, string.CompareOrdinal);

    [Fact]
    public void Order_SpecialFirst_ThenByName()
    {
        Assert.Equal(new[] { "auto", "hidden", "CI", "UA", "KR", "KP", "JP" }, Countries.Select(c => c.Key));
    }

    private static string[] Found(string typed) => PickList.Find(Countries, typed).Select(i => Countries[i].Key).ToArray();

    [Fact]
    public void Search_FindsByNameCodeAndHiddenWords()
    {
        Assert.Equal(Countries.Select(c => c.Key), Found(""));
        Assert.Equal(Countries.Select(c => c.Key), Found("   "));
        // The code typed exactly comes first; then "Steam (KR)" and "ukraine", in the list's order.
        Assert.Equal(new[] { "KR", "auto", "UA" }, Found("kr"));
        Assert.Equal(new[] { "KR", "KP" }, Found("korea"));
        Assert.Equal(new[] { "KR", "KP" }, Found("한")); // 대한민국 · 북한
        Assert.Equal(new[] { "KR" }, Found("대ㅎ")); // a Hangul syllable being typed (#107 fold)
        Assert.Equal(new[] { "CI" }, Found("cote")); // accents folded
        Assert.Equal(new[] { "JP" }, Found("ＪＰ")); // full width
        Assert.Equal(new[] { "KP" }, Found("north korea"));
        Assert.Empty(Found("zz"));
    }

    [Fact]
    public void Search_PutsNameStartsBeforeNameInsides()
    {
        var items = new[] { new PickItem("A", "Papua New Guinea", "PG"), new PickItem("B", "Guinea", "GN") };
        Assert.Equal(new[] { 1, 0 }, PickList.Find(items, "guinea"));
    }

    [Fact]
    public void Search_OnlyForLongLists()
    {
        Assert.False(PickList.NeedsSearch(17)); // the languages and "game language"
        Assert.True(PickList.NeedsSearch(252)); // the countries and two special values
    }

    [Fact]
    public void IndexOf_FindsTheCurrentValue()
    {
        Assert.Equal(4, PickList.IndexOf(Countries, "KR"));
        Assert.Equal(-1, PickList.IndexOf(Countries, "FR"));
        Assert.Equal(-1, PickList.IndexOf(Countries, null));
    }

    /// <summary>
    /// The table the mod carries: every game language names every game language and every flag's country, so no row
    /// falls back to a code or to English; the file stays small (read once, when a list first opens).
    /// </summary>
    [Fact]
    public void ShippedTable_NamesEveryLanguageAndFlagInEveryLanguage()
    {
        string dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "art", "names", "names.tsv"))) dir = Path.GetDirectoryName(dir)!;
        Assert.NotNull(dir);
        string path = Path.Combine(dir!, "art", "names", "names.tsv");
        Assert.True(new FileInfo(path).Length < 96 * 1024, $"{new FileInfo(path).Length} bytes");
        string text = File.ReadAllText(path);
        LocaleNames names = LocaleNames.Parse(text);
        FlagAtlasIndex flags = FlagAtlasIndex.Parse(File.ReadAllText(Path.Combine(dir!, "art", "flags", "flags.txt")));

        Assert.Equal(flags.Codes, names.Countries);
        string[] header = text.Split('\n').First(l => l.StartsWith("ui\t", StringComparison.Ordinal)).TrimEnd('\r').Split('\t').Skip(1).ToArray();
        Assert.Equal(MemberLanguages.Known.OrderBy(c => c, StringComparer.Ordinal), header.OrderBy(c => c, StringComparer.Ordinal));
        foreach (string ui in MemberLanguages.Known)
        {
            var languageNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (string lang in MemberLanguages.Known)
            {
                string? name = names.Language(lang, ui);
                Assert.False(string.IsNullOrWhiteSpace(name), $"{lang} in {ui}");
                Assert.True(languageNames.Add(name!), $"two languages named {name} in {ui}"); // es-419 and es-ES apart
            }
            foreach (string country in names.Countries) Assert.False(string.IsNullOrWhiteSpace(names.Country(country, ui)), $"{country} in {ui}");
        }
        Assert.Equal("일본어", names.Language("jpn", "kor"));
        Assert.Equal("Japanese", names.Language("jpn", "eng"));
        Assert.Equal("대한민국", names.Country("KR", "kor"));
        Assert.Equal("Hong Kong", names.Country("HK", "eng")); // the short form, not "Hong Kong SAR China"
        Assert.Equal("United Kingdom", names.Country("GB", "eng")); // not the abbreviation "UK"
        Assert.Equal("Japonés", names.Language("jpn", "spa")); // a capital at a list row's start
    }

    [Fact]
    public void Cultures_ForEveryGameLanguage()
    {
        foreach (string lang in MemberLanguages.Known) Assert.NotNull(LocaleNames.CultureOf(lang));
        Assert.Null(LocaleNames.CultureOf("xyz"));
    }
}
