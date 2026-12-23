using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using SpireLounge.Core;

namespace SpireLounge.Localization;

/// <summary>
/// Language and country names in the game's language (#125): the CLDR table <c>art/names/names.tsv</c> embedded in this
/// DLL (<see cref="LocaleNames"/>, source and license art/names/README.md), read once when a name is first asked for —
/// the Lounge settings opening. A name the table lacks shows as its code.
/// </summary>
internal static class Names
{
    public const string Resource = "SpireLounge.Art.names.tsv";

    private static LocaleNames? _table;

    public static LocaleNames Table
    {
        get
        {
            if (_table != null) return _table;
            _table = LocaleNames.Empty;
            try
            {
                var watch = Stopwatch.StartNew();
                using Stream? s = typeof(Names).Assembly.GetManifestResourceStream(Resource);
                if (s == null)
                {
                    LoungeLog.Warn("names: the table is not in the DLL; codes only");
                    return _table;
                }
                using var reader = new StreamReader(s, System.Text.Encoding.UTF8);
                _table = LocaleNames.Parse(reader.ReadToEnd());
                LoungeLog.Info($"names: {_table.Countries.Count} countries read in {watch.ElapsedMilliseconds} ms");
            }
            catch (Exception e)
            {
                LoungeLog.Warn("names: could not read the table: " + e.Message);
            }
            return _table;
        }
    }

    /// <summary>"Japanese" for "jpn" in English, "일본어" in Korean; the label ("JA") when the table lacks it.</summary>
    public static string Language(string code) => Table.Language(code, LoungeText.Language) ?? MemberLanguages.Label(code);

    /// <summary>"South Korea" for "KR" in English, "대한민국" in Korean; the code when the table lacks it.</summary>
    public static string Country(string code) => Table.Country(code, LoungeText.Language) ?? code;

    /// <summary>A game language as a list row: "Japanese (JA)", found by its English name too.</summary>
    public static PickItem LanguageItem(string code) =>
        new(code, Language(code), MemberLanguages.Label(code), Also: Table.Language(code, "eng"));

    /// <summary>A country as a list row: its flag, "South Korea (KR)", found by its English name too.</summary>
    public static PickItem CountryItem(string code) =>
        new(code, Country(code), code, Also: Table.Country(code, "eng"), Flag: code);

    /// <summary>
    /// Names compared in the game language's order (Korean 가나다, Turkish ç after c …). When .NET has no culture data
    /// (a game build without ICU), the folded names in code-point order: still case- and accent-blind.
    /// </summary>
    public static Comparison<string> Compare()
    {
        try
        {
            if (LocaleNames.CultureOf(LoungeText.Language) is { } name)
            {
                CompareInfo info = CultureInfo.GetCultureInfo(name).CompareInfo;
                return (a, b) => info.Compare(a, b, CompareOptions.IgnoreCase);
            }
        }
        catch (Exception e) when (e is CultureNotFoundException or ArgumentException or PlatformNotSupportedException)
        {
            // fall through
        }
        return (a, b) => string.CompareOrdinal(RoomSearch.Fold(a), RoomSearch.Fold(b));
    }
}
