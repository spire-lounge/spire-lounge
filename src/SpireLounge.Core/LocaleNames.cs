using System;
using System.Collections.Generic;

namespace SpireLounge.Core;

/// <summary>
/// Language and country names in each of the game's languages (#125), read from <c>art/names/names.tsv</c> — CLDR
/// names made once by <c>tools/localenames</c> (art/names/README.md):
/// <code>
/// # comment
/// ui  eng  zhs  …            the columns: the game's language codes
/// L   jpn  Japanese  日语 …   a game language's name in each column's language
/// C   KR   South Korea  韩国 … a country's name (only codes with a flag)
/// </code>
/// Tab-separated. A name missing in a language falls back to English, then to nothing (the caller shows the code).
/// The table is the Lounge's own file, but it is still read without trusting its shape: a short or broken line is
/// skipped, never thrown on.
/// </summary>
public sealed class LocaleNames
{
    private readonly Dictionary<string, int> _columns = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string[]> _languages = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string[]> _countries = new(StringComparer.Ordinal);
    private readonly List<string> _countryCodes = new();

    private LocaleNames()
    {
    }

    public static LocaleNames Empty { get; } = new();

    /// <summary>The countries with a name, in the table's order (A to Z by code).</summary>
    public IReadOnlyList<string> Countries => _countryCodes;

    /// <summary>Reads the table; anything unreadable gives an empty table (codes only).</summary>
    public static LocaleNames Parse(string? text)
    {
        var names = new LocaleNames();
        if (string.IsNullOrEmpty(text)) return names;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#') continue;
            string[] f = line.Split('\t');
            if (f[0] == "ui")
            {
                names._columns.Clear();
                for (int i = 1; i < f.Length; i++) names._columns[f[i]] = i - 1;
                continue;
            }
            if (f.Length < 3 || names._columns.Count == 0) continue;
            string[] values = new string[names._columns.Count];
            for (int i = 0; i < values.Length; i++) values[i] = i + 2 < f.Length ? f[i + 2].Trim() : "";
            switch (f[0])
            {
                case "L":
                    if (MemberLanguages.Normalize(f[1]) is { } lang) names._languages[lang] = values;
                    break;
                case "C":
                    if (MemberCountries.Normalize(f[1]) is { } country && !names._countries.ContainsKey(country))
                    {
                        names._countries[country] = values;
                        names._countryCodes.Add(country);
                    }
                    break;
            }
        }
        return names;
    }

    /// <summary>The game language <paramref name="code"/>'s name in <paramref name="ui"/> ("Japanese", "일본어"), or null.</summary>
    public string? Language(string? code, string? ui) =>
        code != null && _languages.TryGetValue(code, out string[]? row) ? In(row, ui) : null;

    /// <summary>The country <paramref name="code"/>'s name in <paramref name="ui"/> ("South Korea", "대한민국"), or null.</summary>
    public string? Country(string? code, string? ui) =>
        code != null && _countries.TryGetValue(code, out string[]? row) ? In(row, ui) : null;

    private string? In(string[] row, string? ui)
    {
        if (ui != null && _columns.TryGetValue(ui, out int i) && row[i].Length > 0) return row[i];
        return _columns.TryGetValue("eng", out int e) && row[e].Length > 0 ? row[e] : null;
    }

    /// <summary>
    /// The .NET culture whose sort order fits a game language (for sorting names in it), or null: "kor" → "ko-KR".
    /// </summary>
    public static string? CultureOf(string? language) => language switch
    {
        "eng" => "en-US",
        "zhs" => "zh-CN",
        "zht" => "zh-TW",
        "deu" => "de-DE",
        "esp" => "es-MX",
        "fra" => "fr-FR",
        "ind" => "id-ID",
        "ita" => "it-IT",
        "jpn" => "ja-JP",
        "kor" => "ko-KR",
        "pol" => "pl-PL",
        "ptb" => "pt-BR",
        "rus" => "ru-RU",
        "spa" => "es-ES",
        "tha" => "th-TH",
        "tur" => "tr-TR",
        _ => null,
    };
}
