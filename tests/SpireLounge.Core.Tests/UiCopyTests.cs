using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using SpireLounge.Localization;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>
/// #90: the Lounge's text is labels, not a design document. No sentences in any table (all 16 game languages, #94): names
/// are nouns or short phrases, buttons are verbs, several facts are joined with " · ". One exception: the [Lounge]
/// button's description, written like the game's Host / Join beside it (<see cref="GameVoice"/>, #177). The tables are compiled in from
/// src/SpireLounge/Localization (they need nothing from the game).
/// </summary>
public class UiCopyTests
{
    private static readonly (string Name, IReadOnlyDictionary<string, string> Eng, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> ByLanguage)[] Tables =
    {
        (nameof(Strings), Strings.Eng, Strings.ByLanguage),
        (nameof(ModStrings), ModStrings.Eng, ModStrings.ByLanguage),
        (nameof(ChatStrings), ChatStrings.Eng, ChatStrings.ByLanguage),
        (nameof(BlockStrings), BlockStrings.Eng, BlockStrings.ByLanguage),
        (nameof(ProfileStrings), ProfileStrings.Eng, ProfileStrings.ByLanguage),
        (nameof(RoomChatStrings), RoomChatStrings.Eng, RoomChatStrings.ByLanguage),
        (nameof(FilterStrings), FilterStrings.Eng, FilterStrings.ByLanguage), // #107
        (nameof(WaitStrings), WaitStrings.Eng, WaitStrings.ByLanguage), // #199
    };

    /// <summary>Every (table, language, key, text), English included.</summary>
    private static IEnumerable<(string Table, string Language, string Key, string Text)> All()
    {
        foreach (var (name, eng, byLanguage) in Tables)
        {
            foreach (var kv in eng) yield return (name, "eng", kv.Key, kv.Value);
            foreach (var lang in byLanguage)
            {
                foreach (var kv in lang.Value) yield return (name, lang.Key, kv.Key, kv.Value);
            }
        }
    }

    // A text is cut into its items: lines, and the " · " list. Each item is checked on its own.
    private static IEnumerable<string> Items(string text) =>
        text.Split('\n').SelectMany(l => l.Split(" · ")).Select(s => s.Trim().TrimEnd(')', ']', '）', '」', '"')).Where(s => s.Length > 0);

    private static readonly Regex EngEndsWithPeriod = new(@"(^|[^.])\.$");           // "..." (still working) is fine
    private static readonly Regex EngTwoSentences = new(@"[a-z)]\. [A-Z]|[!;](\s|$)");
    private static readonly Regex KorPolite = new(@"(?<!필)요[.!?]?$|요[.!?,] ");      // "~해요" (but "A2 필요" is a noun)
    private static readonly Regex KorPlain = new(@"다[.!?]?$|다[.!?,] ");              // "~합니다 / ~했다" ("둘 다", "마다" sit mid-item)
    private static readonly Regex ZhsSentence = new(@"[。！]|(^|[，,：:（(])请(?![出离])"); // "请出房间" (send away) is a verb, "请…" is please
    private static readonly Regex JpnSentence = new(@"[。！]|(です|ます|ください|ません|でした|ました)[?？]?$");
    private static readonly Regex ZhtSentence = new(@"[。！]|(^|[，,：:（(])請(?![出離])"); // as zhs: "請出房間" (send away) is a verb

    // #94: the other alphabets read like English — no full stop at the end, never two sentences, no "!" — and have no
    // "please" (a request is a sentence; a label names, a button acts).
    private static readonly Regex LatinTwoSentences = new(@"\p{Ll}\)?\. \p{Lu}|[!¡;](\s|$)");
    private static readonly IReadOnlyDictionary<string, Regex> Please = new Dictionary<string, Regex>
    {
        ["deu"] = new(@"\bbitte\b", RegexOptions.IgnoreCase),
        ["fra"] = new(@"\bveuillez\b|s'il (vous|te) pla[iî]t", RegexOptions.IgnoreCase),
        ["esp"] = new(@"\bpor favor\b", RegexOptions.IgnoreCase),
        ["spa"] = new(@"\bpor favor\b", RegexOptions.IgnoreCase),
        ["ita"] = new(@"\bper favore\b|\bsi prega\b", RegexOptions.IgnoreCase),
        ["ptb"] = new(@"\bpor favor\b", RegexOptions.IgnoreCase),
        ["pol"] = new(@"\bprosz[ęe]\b", RegexOptions.IgnoreCase),
        ["rus"] = new(@"пожалуйста", RegexOptions.IgnoreCase),
        ["tur"] = new(@"\blütfen\b", RegexOptions.IgnoreCase),
        ["ind"] = new(@"\b(silakan|mohon|harap|tolong)\b", RegexOptions.IgnoreCase),
        ["tha"] = new(@"กรุณา|โปรด|(ครับ|ค่ะ|คะ|นะ)$"), // please · polite particles
    };

    /// <summary>Why an item reads as a sentence, or null.</summary>
    public static string? Sentence(string language, string item) => language switch
    {
        "eng" when EngEndsWithPeriod.IsMatch(item) => "ends with a period",
        "eng" when EngTwoSentences.IsMatch(item) => "two sentences or an exclamation",
        "kor" when KorPolite.IsMatch(item) || KorPlain.IsMatch(item) => "ends like a sentence (~요 / ~다)",
        "kor" when EngEndsWithPeriod.IsMatch(item) => "ends with a period",
        "zhs" when ZhsSentence.IsMatch(item) => "a sentence (。 or 请)",
        "jpn" when JpnSentence.IsMatch(item) => "a sentence (。 or です/ます)",
        "zht" when ZhtSentence.IsMatch(item) => "a sentence (。 or 請)",
        _ when Please.TryGetValue(language, out Regex? please) && please.IsMatch(item) => "\"please\" or a polite particle",
        "deu" or "esp" or "spa" or "fra" or "ind" or "ita" or "pol" or "ptb" or "rus" or "tur" or "tha" when EngEndsWithPeriod.IsMatch(item) => "ends with a period",
        "deu" or "esp" or "spa" or "fra" or "ind" or "ita" or "pol" or "ptb" or "rus" or "tur" when LatinTwoSentences.IsMatch(item) => "two sentences or an exclamation",
        _ => null,
    };

    /// <summary>
    /// #177: the [Lounge] button's description sits beside the game's Host and Join, whose descriptions are sentences
    /// ("Join a game hosted by a friend."), so it is written like them — the one place the Lounge fills a slot the game made.
    /// </summary>
    private static readonly (string Table, string Key)[] GameVoice = { (nameof(Strings), "description") };

    [Fact]
    public void No_table_holds_a_sentence()
    {
        var found = new List<string>();
        foreach (var (table, language, key, text) in All())
        {
            if (GameVoice.Contains((table, key))) continue;
            foreach (string item in Items(text))
            {
                if (Sentence(language, item) is { } why) found.Add($"{table} {language} {key}: \"{item}\" ({why})");
            }
        }
        Assert.True(found.Count == 0, "Sentences left (#90 — use a phrase, a · list or layout):\n" + string.Join("\n", found));
    }

    /// <summary>
    /// #177: the game-voice text is one sentence that ends like the game's own descriptions do in that language — "." in
    /// the alphabets and Korean, "。" in Chinese and Japanese, nothing in Thai — with no " · " list, and short enough for
    /// the button (the game's longest, Italian Host, is 113 characters and fits).
    /// </summary>
    [Fact]
    public void Game_voice_reads_like_the_games_own_buttons()
    {
        var found = new List<string>();
        foreach (var (table, language, key, text) in All().Where(t => GameVoice.Contains((t.Table, t.Key))))
        {
            string end = language switch { "zhs" or "zht" or "jpn" => "。", "tha" => "", _ => "." };
            string where = $"{table} {language} {key}: \"{text}\"";
            if (text.Contains(" · ") || text.Contains('\n')) found.Add(where + " is a list");
            if (end.Length > 0 && !text.EndsWith(end, System.StringComparison.Ordinal)) found.Add($"{where} does not end with \"{end}\"");
            if (end.Length == 0 && (text.EndsWith('.') || text.EndsWith('。'))) found.Add(where + " ends with a full stop (the game's Thai has none)");
            if (text.TrimEnd('.', '。').IndexOfAny(new[] { '.', '。', '!', '！' }) >= 0) found.Add(where + " has more than one sentence");
            if (text.Length > 90) found.Add($"{where} is {text.Length} characters (90 at most)");
        }
        Assert.True(found.Count == 0, string.Join("\n", found));
    }

    [Theory]
    [InlineData("eng", "This room is full.")]
    [InlineData("eng", "Couldn't send. Steam may be busy: try again")]
    [InlineData("kor", "방이 가득 찼어요")]
    [InlineData("kor", "들어갈 수 없습니다.")]
    [InlineData("kor", "지금은 들어갈 수 없어요, 잠시 뒤에")]
    [InlineData("zhs", "房间已满。")]
    [InlineData("zhs", "请稍后再试")]
    [InlineData("jpn", "参加できません")]
    [InlineData("jpn", "満員です。")]
    [InlineData("zht", "房間已滿。")]
    [InlineData("zht", "請稍後再試")]
    [InlineData("deu", "Der Raum ist voll.")]
    [InlineData("deu", "Bitte später erneut versuchen")]
    [InlineData("fra", "Salle pleine. Réessayez plus tard")]
    [InlineData("fra", "Veuillez patienter")]
    [InlineData("spa", "¡Sala llena!")]
    [InlineData("esp", "Intenta de nuevo, por favor")]
    [InlineData("ita", "Si prega di riprovare")]
    [InlineData("ptb", "A sala está cheia.")]
    [InlineData("pol", "Proszę czekać")]
    [InlineData("rus", "Комната заполнена.")]
    [InlineData("rus", "Подождите, пожалуйста")]
    [InlineData("tur", "Lütfen bekleyin")]
    [InlineData("ind", "Silakan coba lagi")]
    [InlineData("tha", "กรุณารอสักครู่")]
    [InlineData("tha", "ห้องเต็มแล้วครับ")]
    public void Sentences_are_caught(string language, string item)
    {
        Assert.NotNull(Sentence(language, item));
    }

    [Theory]
    [InlineData("eng", "Looking for rooms...")]
    [InlineData("eng", "Room full")]
    [InlineData("eng", "Block {name}?")]
    [InlineData("kor", "A2 필요")]
    [InlineData("kor", "둘 다 게임플레이 모드 없음")]
    [InlineData("kor", "줄마다 시각")]
    [InlineData("kor", "방을 찾는 중...")]
    [InlineData("zhs", "请出房间")]
    [InlineData("zhs", "房间已满")]
    [InlineData("jpn", "参加不可")]
    [InlineData("zht", "請出房間")]
    [InlineData("deu", "Räume werden gesucht...")]
    [InlineData("deu", "{name} blockieren?")]
    [InlineData("fra", "Bloquer {name} ?")]
    [InlineData("spa", "¿Bloquear a {name}?")]
    [InlineData("rus", "Комнаты: {count}")]
    [InlineData("pol", "Pokoje: {count}")]
    [InlineData("tha", "ห้องเต็ม")]
    public void Phrases_pass(string language, string item)
    {
        Assert.Null(Sentence(language, item));
    }

    /// <summary>
    /// #94: every game language has every key. Left out only: the English singular ("….one" — a language without a
    /// singular form uses the plain key) and text with no words ("{host}  ·  {players}", "?", ""), which falls back to
    /// English as it is.
    /// </summary>
    [Fact]
    public void Every_game_language_has_every_key()
    {
        var words = new Regex(@"\p{L}");
        var missing = new List<string>();
        foreach (var (name, eng, byLanguage) in Tables)
        {
            foreach (string language in MemberLanguages.Known.Where(l => l != "eng"))
            {
                if (!byLanguage.TryGetValue(language, out var table))
                {
                    missing.Add($"{name} {language}: no table");
                    continue;
                }
                foreach (var kv in eng)
                {
                    if (kv.Key.EndsWith(".one", System.StringComparison.Ordinal)) continue;
                    if (!words.IsMatch(Regex.Replace(kv.Value, @"\{[A-Za-z]+\}", ""))) continue;
                    if (!table.ContainsKey(kv.Key)) missing.Add($"{name} {language} {kv.Key}");
                }
            }
        }
        Assert.True(missing.Count == 0, $"Missing ({missing.Count}):\n" + string.Join("\n", missing.Take(80)));
    }

    /// <summary>
    /// Keys the game's own formatter reads through the merged table (a LocString): the Lounge button, the "kicked"
    /// popup, the lobby rule tip title, the mod-revert question. A brace there is a format error in the game.
    /// </summary>
    private static readonly string[] ReadByTheGame =
    {
        "title", "description", "LOCKED.description", "KICK.popup", "RULE.lobby.title",
        "REVERT.header", "REVERT.body", "REVERT.failed.header", "REVERT.failed.body", "REVERT.keep", "REVERT.later", "REVERT.goBack",
    };

    [Fact]
    public void Text_the_game_formats_has_no_braces()
    {
        Assert.All(ReadByTheGame, key => Assert.True(All().Any(t => t.Language == "eng" && t.Key == key), key + " is not an English key"));
        var found = All().Where(t => ReadByTheGame.Contains(t.Key) && (t.Text.Contains('{') || t.Text.Contains('}')))
            .Select(t => $"{t.Table} {t.Language} {t.Key}").ToList();
        Assert.Empty(found);
    }

    [Fact]
    public void Translations_keep_the_placeholders_of_english()
    {
        var placeholder = new Regex(@"\{[A-Za-z]+\}");
        var found = new List<string>();
        foreach (var (name, eng, byLanguage) in Tables)
        {
            foreach (var lang in byLanguage)
            {
                foreach (var kv in lang.Value)
                {
                    if (!eng.TryGetValue(kv.Key, out string? english))
                    {
                        found.Add($"{name} {lang.Key} {kv.Key}: no English");
                        continue;
                    }
                    var want = placeholder.Matches(english).Select(m => m.Value).OrderBy(s => s).Distinct();
                    var have = placeholder.Matches(kv.Value).Select(m => m.Value).OrderBy(s => s).Distinct();
                    if (!want.SequenceEqual(have)) found.Add($"{name} {lang.Key} {kv.Key}: {string.Join(",", have)} vs {string.Join(",", want)}");
                }
            }
        }
        Assert.True(found.Count == 0, string.Join("\n", found));
    }

    /// <summary>
    /// #96 (test-041): the Lounge is a name. Languages in the Latin and Cyrillic alphabets write it "Lounge" (fra and tur
    /// had "Salon"); the others write it in their own script (라운지, ラウンジ, 大厅, 交誼廳, เลานจ์).
    /// </summary>
    [Fact]
    public void TheLoungeIsCalledLoungeInLatinAndCyrillic()
    {
        string[] own = { "kor", "jpn", "zhs", "zht", "tha" };
        foreach (var lang in Strings.ByLanguage.Where(l => !own.Contains(l.Key)))
        {
            Assert.Equal("Lounge", lang.Value["title"]);
            Assert.Equal("Lounge", lang.Value["HOST.vis.lounge"]);
        }
        var salon = All().Where(t => t.Text.Contains("Salon")).Select(t => $"{t.Language} {t.Key}: {t.Text}").ToList();
        Assert.True(salon.Count == 0, string.Join("\n", salon));
    }
}
