// Builds the Lounge's language and country names (#125) from CLDR (Unicode License v3, https://cldr.unicode.org),
// the npm package cldr-localenames-full. One text table the mod reads (Core LocaleNames):
//
//   # comment lines
//   ui  eng  zhs  zht  …                 (the game's 16 languages: the columns)
//   L   jpn  Japanese  日语  …            (a game language's name in each language)
//   C   KR   South Korea  韩国  …         (a country's name in each language)
//
// Tab-separated, UTF-8. Countries are only the codes in the flag atlas index (art/flags/flags.txt), so no name is
// shown without its flag. Names come from each language's CLDR locale, falling back along the chain below; a
// language's name in a list starts with a capital letter (CLDR's "uiListOrMenu" use — Spanish "japonés" → "Japonés").
// A few territories take CLDR's short form ("Hong Kong", not "Hong Kong SAR China" — shortForms below).
//
//   dotnet run --project tools/localenames -- CLDR_MAIN_DIR art/flags/flags.txt art/names/names.tsv CLDR_VERSION
using System.Globalization;
using System.Text;
using System.Text.Json;

if (args.Length < 4)
{
    Console.WriteLine("usage: localenames CLDR_MAIN_DIR FLAGS_TXT OUT_TSV CLDR_VERSION");
    return 1;
}
string main = args[0];
string flagsIndex = args[1];
string outPath = args[2];
string version = args[3];

// The game's languages (LocManager, sts2 0.111 — the order of Core MemberLanguages): the CLDR locales their text is
// read from (first found wins), and the CLDR name of the language itself (a dialect name where CLDR has one, else
// "base (script or region)" in the locale's own pattern).
var games = new Lang[]
{
    new("eng", new[] { "en" }, "en", "en", null),
    new("zhs", new[] { "zh" }, "zh-Hans", "zh", "Hans"),
    new("zht", new[] { "zh-Hant" }, "zh-Hant", "zh", "Hant"),
    new("deu", new[] { "de" }, "de", "de", null),
    new("esp", new[] { "es-419", "es" }, "es-419", "es", "419"),
    new("fra", new[] { "fr" }, "fr", "fr", null),
    new("ind", new[] { "id" }, "id", "id", null),
    new("ita", new[] { "it" }, "it", "it", null),
    new("jpn", new[] { "ja" }, "ja", "ja", null),
    new("kor", new[] { "ko" }, "ko", "ko", null),
    new("pol", new[] { "pl" }, "pl", "pl", null),
    new("ptb", new[] { "pt" }, "pt-BR", "pt", "BR"),
    new("rus", new[] { "ru" }, "ru", "ru", null),
    new("spa", new[] { "es" }, "es-ES", "es", "ES"),
    new("tha", new[] { "th" }, "th", "th", null),
    new("tur", new[] { "tr" }, "tr", "tr", null),
};

var cache = new Dictionary<string, JsonElement>(StringComparer.Ordinal);

JsonElement Section(string locale, string file, string name)
{
    string key = locale + "/" + file;
    if (!cache.TryGetValue(key, out JsonElement root))
    {
        string path = Path.Combine(main, locale, file + ".json");
        root = File.Exists(path) ? JsonDocument.Parse(File.ReadAllText(path)).RootElement : default;
        cache[key] = root;
    }
    if (root.ValueKind != JsonValueKind.Object) return default;
    JsonElement names = root.GetProperty("main").GetProperty(locale).GetProperty("localeDisplayNames");
    return names.TryGetProperty(name, out JsonElement s) ? s : default;
}

string? Find(string[] chain, string file, string name, string key)
{
    foreach (string locale in chain)
    {
        JsonElement s = Section(locale, file, name);
        if (s.ValueKind == JsonValueKind.Object && s.TryGetProperty(key, out JsonElement v) && v.GetString() is { Length: > 0 } text) return text;
    }
    return null;
}

// CLDR's short forms that only drop a long tail ("Hong Kong SAR China" → "Hong Kong"); the rest are abbreviations
// ("UK", "US", Polish "Wlk. Bryt.") and are not used.
var shortForms = new HashSet<string>(StringComparer.Ordinal) { "BA", "CC", "HK", "HM", "MM", "MO", "PN", "PS", "SH", "TF" };

string Territory(string[] chain, string code) =>
    (shortForms.Contains(code) ? Find(chain, "territories", "territories", code + "-alt-short") : null)
    ?? Find(chain, "territories", "territories", code)
    ?? throw new InvalidOperationException($"no name for {code} in {chain[0]}");

string LanguageName(string[] chain, Lang lang)
{
    string? name = Find(chain, "languages", "languages", lang.Key);
    if (name == null)
    {
        string baseName = Find(chain, "languages", "languages", lang.Base) ?? throw new InvalidOperationException($"no {lang.Base} in {chain[0]}");
        string sub = lang.Sub!.Length == 4
            ? Find(chain, "scripts", "scripts", lang.Sub + "-alt-stand-alone") ?? Find(chain, "scripts", "scripts", lang.Sub)
              ?? throw new InvalidOperationException($"no {lang.Sub} in {chain[0]}")
            : Territory(chain, lang.Sub);
        string pattern = Find(chain, "localeDisplayNames", "localeDisplayPattern", "localePattern") ?? "{0} ({1})";
        name = pattern.Replace("{0}", baseName).Replace("{1}", sub);
    }
    return char.ToUpper(name[0], CultureInfo.InvariantCulture) + name.Substring(1);
}

static string Clean(string s)
{
    if (s.IndexOfAny(new[] { '\t', '\n', '\r' }) >= 0) throw new InvalidOperationException("tab or line break in " + s);
    return s.Trim();
}

List<string> countries = File.ReadAllLines(flagsIndex).Skip(1)
    .SelectMany(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToList();

var sb = new StringBuilder();
sb.Append("# Language and country names (#125): CLDR ").Append(version)
  .Append(" (cldr-localenames-full, Unicode License v3: art/names/LICENSE-unicode.txt). Made by tools/localenames; don't edit by hand (art/names/README.md).\n");
sb.Append("ui\t").Append(string.Join('\t', games.Select(g => g.Code))).Append('\n');
foreach (Lang lang in games)
{
    sb.Append("L\t").Append(lang.Code);
    foreach (Lang ui in games) sb.Append('\t').Append(Clean(LanguageName(ui.Chain, lang)));
    sb.Append('\n');
}
foreach (string code in countries)
{
    sb.Append("C\t").Append(code);
    foreach (Lang ui in games) sb.Append('\t').Append(Clean(Territory(ui.Chain, code)));
    sb.Append('\n');
}
File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(false));
Console.WriteLine($"{outPath}: {games.Length} languages, {countries.Count} countries, {new FileInfo(outPath).Length} bytes");
return 0;

/// <summary>A game language: its code, the CLDR locales read for text in it, and how CLDR names it.</summary>
internal sealed record Lang(string Code, string[] Chain, string Key, string Base, string? Sub);
