using System;
using System.Globalization;

namespace SpireLounge.Core;

/// <summary>How a hint (the muted tag next to or under a control) is shown.</summary>
public enum HintShape
{
    /// <summary>No hint.</summary>
    None,

    /// <summary>The words themselves, next to or under the control.</summary>
    Text,

    /// <summary>A small "?" at the end of the line; the words in the game's hover tip on mouse-over or focus.</summary>
    Icon,
}

/// <summary>
/// One rule for every hint in the Lounge (#92):
/// a hint that fits its place at the hint size is written out; one that doesn't becomes a "?" with a hover tip. The
/// width is estimated from the characters themselves, so the same rule works in every language (Korean, Chinese and
/// Japanese are full-width; Latin letters about half that), and a language can get the icon where another gets words.
/// </summary>
public static class HintFit
{
    /// <summary>The size hints are written at, in 1080p pixels: close to the game's 28 px control text.</summary>
    public const int FontSize = 24;

    /// <summary>Width of the "?" icon (with its gap), in 1080p pixels.</summary>
    public const float IconWidth = 40f;

    /// <summary>Estimated width of <paramref name="text"/> at <paramref name="fontSize"/> in the game's regular font.</summary>
    public static float Width(string? text, int fontSize = FontSize)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        double em = 0;
        foreach (char c in text) em += Em(c);
        return (float)(em * fontSize);
    }

    /// <summary>
    /// Text when the words fit in <paramref name="room"/> pixels, otherwise the icon. A room of 0 or less is unknown
    /// (not laid out yet): the words are shown until the place is known. Line breaks always make an icon: a hint is one line.
    /// </summary>
    public static HintShape Choose(string? text, float room, int fontSize = FontSize)
    {
        if (string.IsNullOrWhiteSpace(text)) return HintShape.None;
        if (text!.IndexOf('\n') >= 0) return HintShape.Icon;
        if (room <= 0) return HintShape.Text;
        return Width(text, fontSize) <= room ? HintShape.Text : HintShape.Icon;
    }

    /// <summary>
    /// <see cref="Choose(string?, float, int)"/> with the words' width measured in the font they are drawn in
    /// (<paramref name="measured"/>, 1080p pixels, outline included) — #97, test-040: the estimate runs a little wide on
    /// purpose, so a hint with room to spare became a "?". A measured width of 0 or less is unknown: the estimate decides.
    /// </summary>
    public static HintShape ChooseMeasured(string? text, float room, float measured, int fontSize = FontSize)
    {
        if (measured <= 0) return Choose(text, room, fontSize);
        if (string.IsNullOrWhiteSpace(text)) return HintShape.None;
        if (text!.IndexOf('\n') >= 0) return HintShape.Icon;
        if (room <= 0) return HintShape.Text;
        return measured <= room ? HintShape.Text : HintShape.Icon;
    }

    /// <summary>
    /// Width of one character in ems (Kreon regular for Latin; the game's CJK fonts are full-width). Rounded up a
    /// little, so a hint that only just fits becomes an icon rather than a cut-off line.
    /// </summary>
    public static double Em(char c)
    {
        if (c == ' ') return 0.28;
        if (c == '·' || c == '•') return 0.34;
        if (c == '　') return 1.0;
        if (IsWide(c)) return 1.02;
        // #94: Thai vowel and tone marks (and other combining marks) sit on the letter before them: no width of their own.
        if (CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format) return 0;
        if (c >= '0' && c <= '9') return 0.56;
        if (c is 'i' or 'l' or 'j' or 'I' or 't' or 'f' or 'r' or '!' or '|' or '\'' or '.' or ',' or ':' or ';') return 0.32;
        if (c is 'm' or 'w' or 'M' or 'W') return 0.86;
        if (char.IsUpper(c)) return 0.66;
        if (char.IsLower(c)) return 0.52;
        if (c is '(' or ')' or '[' or ']' or '"' or '“' or '”' or '-' or '/') return 0.36;
        if (c is '→' or '←' or '★' or '=' or '+' or '~') return 0.62;
        if (c is >= '\u0E00' and <= '\u0E7F') return 0.56; // Thai letters (CS ChatThai UI)
        if (char.IsLetter(c)) return 0.62; // other alphabets (accented, Cyrillic, ...)
        return 0.5;
    }

    /// <summary>Hangul, CJK ideographs, kana, full-width forms and CJK punctuation.</summary>
    public static bool IsWide(char c) =>
        c is >= 'ᄀ' and <= 'ᇿ' // Hangul Jamo
        || c is >= '⺀' and <= '〿' // CJK radicals, punctuation
        || c is >= '぀' and <= 'ヿ' // kana
        || c is >= '㄰' and <= '㆏' // Hangul compatibility jamo
        || c is >= '㐀' and <= '䶿' // CJK extension A
        || c is >= '一' and <= '鿿' // CJK ideographs
        || c is >= '가' and <= '힯' // Hangul syllables
        || c is >= '豈' and <= '﫿' // CJK compatibility
        || c is >= '＀' and <= '｠'; // full-width forms
}
