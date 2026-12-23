using System;
using System.Globalization;
using System.Text;

namespace SpireLounge.Core.Chat;

/// <summary>Who may be heard (#64, design doc §7.2): the reason a line from someone is not shown.</summary>
public enum ChatSenderVerdict
{
    Show,

    /// <summary>This player blocked them in the Lounge ("Blocked People", <see cref="BlockList"/>, this session or always).</summary>
    Blocked,

    /// <summary>This player blocked them on Steam.</summary>
    SteamBlocked,
}

/// <summary>Text decisions for chat lines: blocking, Steam's text filter, emoji, and mentions of my name.</summary>
public static class ChatText
{
    /// <summary>
    /// Blocked people's lines (Lounge or Steam) are not shown at all: no "a blocked person said something" line in their
    /// place (that would still pull the eye and invite "what did they say?"). The chat header says how many blocked people
    /// are in the room instead. My own lines always show.
    /// </summary>
    public static ChatSenderVerdict Sender(ulong sender, ulong me, Func<ulong, bool> isBlocked, Func<ulong, bool> isSteamBlocked)
    {
        if (sender == me) return ChatSenderVerdict.Show;
        if (isSteamBlocked(sender)) return ChatSenderVerdict.SteamBlocked;
        if (isBlocked(sender)) return ChatSenderVerdict.Blocked;
        return ChatSenderVerdict.Show;
    }

    /// <summary>
    /// The text to show after Steam's filter (<c>ISteamUtils::FilterText</c>, chat context, the player's own Steam
    /// settings). <paramref name="filtered"/> is Steam's output, or null when the filter is off, unavailable for the
    /// language (<c>InitFilterText</c> false) or failed (-1): then the cleaned original shows. Steam's output is cleaned
    /// again and cut to the same length, since it comes back through a native buffer.
    /// </summary>
    public static (string Text, bool Changed) AfterFilter(string original, string? filtered, int replaced)
    {
        if (filtered == null || replaced <= 0) return (original, false);
        string clean = TextSanitizer.CleanText(filtered, ChatWire.MaxChars);
        if (clean.Length == 0) return (original, false);
        return (clean, !string.Equals(clean, original, StringComparison.Ordinal));
    }

    /// <summary>
    /// Takes out pictographs (emoji) and what only builds them (variation selectors, zero-width joiners, skin tones,
    /// keycaps, tag characters, regional indicators) for the "no emoji" option. Letters, digits, punctuation and CJK stay.
    /// Spaces left doubled are collapsed. Returns "" when nothing else was there.
    /// </summary>
    public static string StripEmoji(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            int cp;
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                cp = char.ConvertToUtf32(text[i], text[i + 1]);
                if (!IsEmojiPart(cp)) sb.Append(text[i]).Append(text[i + 1]);
                i++;
                continue;
            }
            cp = text[i];
            if (!IsEmojiPart(cp)) sb.Append(text[i]);
        }
        return TextSanitizer.CleanText(sb.ToString(), ChatWire.MaxChars);
    }

    /// <summary>U+2060 WORD JOINER: no line break here, draws nothing.</summary>
    public const char WordJoiner = '⁠';

    /// <summary>
    /// For drawing a line (#72, test-029): an emoji written right after a word ("안녕하세요😀") stays with it when
    /// the line wraps. The line-break rules allow a break before an emoji, so a long Korean line ended with the emoji
    /// alone on the next line. A word joiner goes between the last letter and the emoji; nothing else changes. Only for
    /// the screen: the log and the wire keep the text as sent.
    /// </summary>
    public static string GlueEmoji(string text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        StringBuilder? sb = null;
        for (int i = 0; i < text.Length; i++)
        {
            int cp = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])
                ? char.ConvertToUtf32(text[i], text[i + 1])
                : text[i];
            if (i > 0 && IsEmojiPart(cp) && AfterLetter(text, i))
            {
                sb ??= new StringBuilder(text, 0, i, text.Length + 8);
                sb.Append(WordJoiner);
            }
            if (sb != null)
            {
                sb.Append(text[i]);
                if (cp > 0xFFFF) sb.Append(text[i + 1]);
            }
            if (cp > 0xFFFF) i++;
        }
        return sb?.ToString() ?? text;
    }

    // True when what comes before index i is text: not a space, not a joiner, and not part of an emoji (so a skin tone,
    // a flag's second half or a ZWJ sequence is never split).
    private static bool AfterLetter(string text, int i)
    {
        char prev = text[i - 1];
        if (char.IsWhiteSpace(prev) || prev == WordJoiner) return false;
        int cp = char.IsLowSurrogate(prev) && i >= 2 && char.IsHighSurrogate(text[i - 2]) ? char.ConvertToUtf32(text[i - 2], prev) : prev;
        return !IsEmojiPart(cp);
    }

    /// <summary>Code points that are emoji or only make emoji (approximate Extended_Pictographic plus joiners).</summary>
    public static bool IsEmojiPart(int cp) =>
        cp is 0x200D or 0x20E3 or 0xFE0E or 0xFE0F                 // ZWJ, keycap, variation selectors
        || cp is >= 0x1F000 and <= 0x1FAFF                          // mahjong … symbols & pictographs extended-A (incl. flags, skin tones)
        || cp is >= 0x2600 and <= 0x27BF                            // misc symbols, dingbats
        || cp is >= 0x2B05 and <= 0x2B07 or 0x2B1B or 0x2B1C or 0x2B50 or 0x2B55 // ⬅ ⬛ ⬜ ⭐ ⭕
        || cp is >= 0xE0020 and <= 0xE007F                          // tag characters (subdivision flags)
        || cp is 0x2300 or 0x2328 or 0x23CF or (>= 0x23E9 and <= 0x23FA) // ⌚ ⌨ ⏏ ⏩…⏺
        || cp is 0x00A9 or 0x00AE or 0x203C or 0x2049 or 0x2122 or 0x2139 or 0x3030 or 0x303D or 0x3297 or 0x3299;

    /// <summary>
    /// True when <paramref name="text"/> mentions <paramref name="myName"/> (Steam name, case-insensitive, at least two
    /// characters so one-letter names don't light up every line).
    /// </summary>
    public static bool Mentions(string text, string? myName)
    {
        if (string.IsNullOrWhiteSpace(myName)) return false;
        string name = myName!.Trim();
        if (TextSanitizer.TextLength(name) < 2) return false;
        return CultureInfo.InvariantCulture.CompareInfo.IndexOf(text, name, CompareOptions.IgnoreCase) >= 0;
    }
}
