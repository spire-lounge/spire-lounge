using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SpireLounge.Core;

/// <summary>
/// The Lounge list's search box (#107): words looked for in a room's title and its host's name. Both sides are folded
/// the same way (<see cref="Fold"/>), so case, full-width and half-width forms, accents, hiragana and katakana, and a
/// Hangul syllable still being typed don't matter. Every word must appear (in the title or the host's name); the
/// words are found anywhere, not only at a word's start (Korean, Chinese and Japanese have no spaces between words).
/// </summary>
public sealed class RoomSearch
{
    /// <summary>The longest search kept, in user-perceived characters (the room titles are 40 at most).</summary>
    public const int MaxChars = 40;

    public static RoomSearch None { get; } = new("", Array.Empty<string>());

    /// <summary>The search as the player typed it, cleaned (<see cref="TextSanitizer.CleanText"/>).</summary>
    public string Text { get; }

    /// <summary>The folded words, each non-empty.</summary>
    public IReadOnlyList<string> Terms { get; }

    /// <summary>True when nothing is looked for: every room fits.</summary>
    public bool IsEmpty => Terms.Count == 0;

    private RoomSearch(string text, IReadOnlyList<string> terms)
    {
        Text = text;
        Terms = terms;
    }

    /// <summary>The search for what the player typed; whitespace only is no search.</summary>
    public static RoomSearch Parse(string? typed)
    {
        string text = TextSanitizer.CleanText(typed, MaxChars);
        if (text.Length == 0) return None;
        string[] terms = Fold(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return terms.Length == 0 ? None : new RoomSearch(text, terms.Distinct(StringComparer.Ordinal).ToList());
    }

    /// <summary>
    /// Every word is in the title or the host's name. The title and name are the room's, already cleaned when its
    /// lobby data was read (<see cref="LobbyCodec"/>); they are only read here.
    /// </summary>
    public bool Fits(string? title, string? host)
    {
        if (IsEmpty) return true;
        string t = Fold(title ?? "");
        string h = Fold(host ?? "");
        foreach (string term in Terms)
        {
            if (!t.Contains(term, StringComparison.Ordinal) && !h.Contains(term, StringComparison.Ordinal)) return false;
        }
        return true;
    }

    /// <summary>
    /// The form both sides are compared in:
    /// compatibility forms folded (NFKC: "ＡＢＣ" → "ABC", "ｱｲ" → "アイ", "ㄱ" → the leading consonant),
    /// lower case (invariant), accents off Latin, Greek and Cyrillic letters ("Café" → "cafe", Turkish "İ" and "ı" → "i"), katakana as hiragana,
    /// Hangul syllables as their letters (so "아이ㅇ", typed on the way to "아이언", is found in "아이언클래드"), and any
    /// run of whitespace as one space. Other scripts (Chinese, Thai …) are compared as they are.
    /// </summary>
    public static string Fold(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        string nfkc;
        try
        {
            nfkc = text.Normalize(NormalizationForm.FormKC);
        }
        catch (ArgumentException)
        {
            nfkc = text; // broken surrogates: cleaned text never has them, but never throw on a search
        }

        var sb = new StringBuilder(nfkc.Length * 2);
        bool space = false;
        foreach (char raw in nfkc)
        {
            if (char.IsWhiteSpace(raw))
            {
                space = sb.Length > 0;
                continue;
            }
            if (space)
            {
                sb.Append(' ');
                space = false;
            }
            char c = char.ToLowerInvariant(raw);
            if (c is >= HangulFirst and <= HangulLast)
            {
                AppendHangulLetters(sb, c);
                continue;
            }
            if (c is >= KatakanaFirst and <= KatakanaLast)
            {
                sb.Append((char)(c - KatakanaToHiragana));
                continue;
            }
            if (c == 'ı') // Turkish dotless i: found by "i" (the dotted capital İ folds to "i" below)
            {
                sb.Append('i');
                continue;
            }
            if (c is >= 'À' and <= 'ӿ') // Latin-1 to Cyrillic: drop the accents
            {
                AppendWithoutMarks(sb, c);
                continue;
            }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private const char HangulFirst = '가', HangulLast = '힣';
    private const int LeadBase = 0x1100, VowelBase = 0x1161, TailBase = 0x11A7, VowelCount = 21, TailCount = 28;
    private const char KatakanaFirst = 'ァ', KatakanaLast = 'ヶ';
    private const int KatakanaToHiragana = 0x60;

    /// <summary>A Hangul syllable as its leading consonant, vowel and (when it has one) final consonant (Unicode §3.12).</summary>
    private static void AppendHangulLetters(StringBuilder sb, char syllable)
    {
        int s = syllable - HangulFirst;
        sb.Append((char)(LeadBase + s / (VowelCount * TailCount)));
        sb.Append((char)(VowelBase + s % (VowelCount * TailCount) / TailCount));
        int tail = s % TailCount;
        if (tail != 0) sb.Append((char)(TailBase + tail));
    }

    /// <summary>
    /// The letter without its marks, lower-cased again: the invariant lower case leaves a few capitals as they are
    /// (Turkish "İ" is I + a dot above), so the base letter left after the mark is dropped is lowered here.
    /// </summary>
    private static void AppendWithoutMarks(StringBuilder sb, char c)
    {
        string d = c.ToString().Normalize(NormalizationForm.FormD);
        foreach (char part in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(part) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(part));
        }
    }
}

/// <summary>
/// The Lounge list's [Filter] (#107): the same conditions as [Quick Join] (<see cref="MatchConditions"/>, #25 · #71 —
/// game mode, ascension range, character rule, host language, rooms that need Match Mods), plus "joinable only" (✔
/// rows) and "free seat only". Kept apart from Quick Join's conditions (<c>LoungeSettings.ListFilter</c> and
/// <c>LoungeSettings.QuickJoin</c>): the list is for looking around, Quick Join for one room now. Both are a
/// <see cref="MatchConditions"/>, so the two can become one by pointing one setting at the other.
/// <para><see cref="MatchConditions.IncludeModSync"/> widens "joinable only" to ⟳ rooms with a free seat (as Quick Join
/// takes them); without "joinable only" it changes nothing.</para>
/// </summary>
public sealed record RoomFilter
{
    public MatchConditions Conditions { get; init; } = MatchConditions.Any;

    /// <summary>Only ✔ rows (<see cref="JoinVerdict.Joinable"/>), and ⟳ rows with a free seat when <see cref="MatchConditions.IncludeModSync"/>.</summary>
    public bool JoinableOnly { get; init; }

    /// <summary>Only rooms with a free seat.</summary>
    public bool FreeSeatOnly { get; init; }

    public static RoomFilter None { get; } = new();

    /// <summary>How many kinds narrow the list: the "(N)" on [Filter]. Match Mods alone widens, so it doesn't count.</summary>
    public int ActiveCount =>
        (Conditions.Modes.Count > 0 ? 1 : 0)
        + (Conditions.MinAscension > 0 || Conditions.MaxAscension != null ? 1 : 0)
        + (Conditions.CharacterRule != CharacterCondition.Any ? 1 : 0)
        + (Conditions.Languages.Count > 0 ? 1 : 0)
        + (JoinableOnly ? 1 : 0)
        + (FreeSeatOnly ? 1 : 0);

    public bool IsNone => ActiveCount == 0;
}

/// <summary>What the list shows after the search and the filter (#107): the rows, and how many there were.</summary>
/// <param name="Rows">The rows that fit, in the list's order.</param>
/// <param name="Total">The rows before the search and the filter.</param>
public sealed record FilteredRooms(IReadOnlyList<RoomEntry> Rows, int Total)
{
    /// <summary>Rows the search or the filter left out.</summary>
    public int Hidden => Total - Rows.Count;
}

/// <summary>Applies the search box and [Filter] to the list (#107). The list's order is kept.</summary>
public static class RoomFilters
{
    /// <summary>
    /// A filter as this build can use it (a remembered file may be old or edited): the conditions normalized over the
    /// whole ascension range (<see cref="RoomMatch.MaxAscension"/>: the list may show rooms above this player's unlock,
    /// unlike Quick Join).
    /// </summary>
    public static RoomFilter Normalize(RoomFilter? f) =>
        f == null ? RoomFilter.None : f with { Conditions = RoomMatch.Normalize(f.Conditions, RoomMatch.MaxAscension) };

    /// <summary>
    /// The room fits the filter. This player's own room always does (as with "friends' rooms only"). A friend's room
    /// without Lounge data (#24) publishes no mode, ascension, rule or language, so it fits only conditions that narrow
    /// none of those; it has no verdict either, so "joinable only" leaves it out.
    /// </summary>
    public static bool Fits(RoomEntry e, RoomFilter f)
    {
        if (e.Check.Verdict == JoinVerdict.Mine) return true;
        RoomInfo r = e.Room;
        if (f.JoinableOnly)
        {
            bool ok = e.Check.Verdict == JoinVerdict.Joinable
                || f.Conditions.IncludeModSync && e.Check.Verdict == JoinVerdict.NeedsModSync && r.FreeSlots > 0;
            if (!ok) return false;
        }
        if (f.FreeSeatOnly && r.FreeSlots <= 0) return false;
        if (f.Conditions.IsAny) return true;
        return r.HasLoungeData && RoomMatch.Matches(r, f.Conditions);
    }

    /// <summary>The search fits the room's title or its host's name (this player's own room always fits).</summary>
    /// <param name="hostName">The host's name as the row shows it (a friend's room without Lounge data, #24, has it from Steam).</param>
    public static bool Fits(RoomEntry e, RoomSearch search, Func<RoomInfo, string>? hostName = null) =>
        search.IsEmpty || e.Check.Verdict == JoinVerdict.Mine || search.Fits(e.Room.Title, hostName?.Invoke(e.Room) ?? e.Room.HostName);

    public static FilteredRooms Apply(IReadOnlyList<RoomEntry> rows, RoomSearch search, RoomFilter filter, Func<RoomInfo, string>? hostName = null)
    {
        if (search.IsEmpty && filter.IsNone && !filter.Conditions.IncludeModSync) return new FilteredRooms(rows, rows.Count);
        var kept = new List<RoomEntry>(rows.Count);
        foreach (RoomEntry e in rows)
        {
            if (Fits(e, filter) && Fits(e, search, hostName)) kept.Add(e);
        }
        return new FilteredRooms(kept, rows.Count);
    }
}
