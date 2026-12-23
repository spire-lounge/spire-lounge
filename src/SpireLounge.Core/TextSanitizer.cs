using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SpireLounge.Core;

/// <summary>
/// Lobby data is written by strangers: treat every value as untrusted text (design doc §7.1).
/// </summary>
public static partial class TextSanitizer
{
    /// <summary>
    /// Makes free text (titles, names) safe for a plain label: drops control and format characters
    /// (including bidi overrides), repairs broken surrogates, collapses whitespace and limits the
    /// length in user-perceived characters so an emoji or a Hangul syllable is never cut in half.
    /// </summary>
    public static string CleanText(string? value, int maxChars)
    {
        if (string.IsNullOrEmpty(value) || maxChars <= 0) return "";

        var sb = new StringBuilder(value.Length);
        bool pendingSpace = false;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];

            if (char.IsHighSurrogate(c))
            {
                if (i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
                {
                    FlushSpace(sb, ref pendingSpace);
                    sb.Append(c).Append(value[i + 1]);
                    i++;
                }
                continue; // lone high surrogate: drop
            }
            if (char.IsLowSurrogate(c)) continue; // lone low surrogate: drop

            if (char.IsWhiteSpace(c))
            {
                pendingSpace = sb.Length > 0;
                continue;
            }

            UnicodeCategory cat = CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat is UnicodeCategory.Control or UnicodeCategory.Format
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
                or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned)
            {
                continue;
            }

            FlushSpace(sb, ref pendingSpace);
            sb.Append(c);
        }

        string cleaned = sb.ToString();
        return TruncateTextElements(cleaned, maxChars);
    }

    private static void FlushSpace(StringBuilder sb, ref bool pendingSpace)
    {
        if (pendingSpace && sb.Length > 0) sb.Append(' ');
        pendingSpace = false;
    }

    /// <summary>Cuts to at most <paramref name="maxElements"/> text elements (grapheme clusters).</summary>
    public static string TruncateTextElements(string value, int maxElements)
    {
        if (value.Length <= maxElements) return value;
        var e = StringInfo.GetTextElementEnumerator(value);
        int count = 0;
        int end = 0;
        while (e.MoveNext())
        {
            if (count == maxElements) break;
            count++;
            end = e.ElementIndex + ((string)e.Current).Length;
        }
        return value.Substring(0, end).TrimEnd();
    }

    /// <summary>Number of user-perceived characters.</summary>
    public static int TextLength(string value) => new StringInfo(value).LengthInTextElements;

    [GeneratedRegex("^[A-Za-z0-9_.\\-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex ModIdRegex();

    [GeneratedRegex("^[A-Za-z0-9_.+\\-]{1,32}$", RegexOptions.CultureInvariant)]
    private static partial Regex ModVersionRegex();

    [GeneratedRegex("^[A-Za-z0-9_.\\-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex CharacterIdRegex();

    [GeneratedRegex("^[A-Za-z0-9_.+\\-]{1,32}$", RegexOptions.CultureInvariant)]
    private static partial Regex GameVersionRegex();

    public static bool IsValidModId(string? s) => s != null && ModIdRegex().IsMatch(s);
    public static bool IsValidModVersion(string? s) => s != null && ModVersionRegex().IsMatch(s);
    public static bool IsValidCharacterId(string? s) => s != null && CharacterIdRegex().IsMatch(s);
    public static bool IsValidGameVersion(string? s) => s != null && GameVersionRegex().IsMatch(s);
}
