using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SpireLounge.Core.Chat;

/// <summary>Someone a line can name. <paramref name="Id"/>: their Steam id, 0 = not known (a stand-in of the autotest kit).</summary>
public readonly record struct ChatPerson(string Name, ulong Id = 0, bool Me = false);

/// <summary>
/// "@name" in a line, from the sign to the name's end. <paramref name="Person"/> 0: nobody's menu opens on it — two people
/// there have that name, and a menu that blocks must not be about the wrong one. <paramref name="Me"/>: it calls me.
/// </summary>
public readonly record struct NameSpan(int Start, int Length, ulong Person = 0, bool Me = false)
{
    public int End => Start + Length;
}

/// <summary>
/// People's names in a chat line (#64, #215): whom does it call, does it name me, and how many people does it name. A name is a
/// stranger's text, already cleaned (<see cref="TextSanitizer.CleanText"/>) like the line itself, so both hold the same
/// letters. Nothing in the line says "this is a name": "@Ann " is plain text, which an older Lounge reads as well.
/// </summary>
public static class ChatNames
{
    /// <summary>The sign before a name: "@", or the full-width one a Japanese or Chinese keyboard types.</summary>
    public static bool IsSign(char c) => c is '@' or '＠';

    /// <summary>The sign at <paramref name="i"/> can start a name: right after a Latin letter or a digit it is a mail address.</summary>
    public static bool Calls(string text, int i) =>
        IsSign(text[i]) && (i == 0 || !(char.IsAsciiLetterOrDigit(text[i - 1]) || text[i - 1] is '.' or '_' or '-'));

    /// <summary>
    /// True when <paramref name="text"/> names <paramref name="myName"/>, whatever the case.
    /// <list type="bullet">
    /// <item>In scripts that put spaces between words the name is a word of its own: "Ann" is not in "channel" or "@Anna".
    /// Korean, Japanese, Chinese and Thai put endings right after a name ("호랑님"), so any letter may follow there.</item>
    /// <item>The longest name wins, wherever mine is in it: with an "Ann Lee" in the room, "@Ann Lee" names neither "Ann"
    /// nor "Lee" (<paramref name="others"/>, asked only when my name is in the line).</item>
    /// <item>A mail address names nobody: "me@ann".</item>
    /// <item>A name of one letter counts only after "@": "나" is in half of all Korean lines.</item>
    /// </list>
    /// </summary>
    public static bool Mentions(string? text, string? myName, Func<IEnumerable<string>>? others = null)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrWhiteSpace(myName)) return false;
        string line = Composed(text);
        string name = Composed(myName.Trim());
        if (Find(line, name, 0) < 0) return false;
        // A shorter name can take a sign away as well: "김@민수정" is "김@민" and more, not a call of "민수정".
        List<string> names = (others?.Invoke() ?? Array.Empty<string>()).Select(Composed).Where(n => n.Length > name.Length || n.Any(IsSign)).Append(name).ToList();
        // With the sign: exactly what Named colors.
        if (line.Any(IsSign) && Calling(line, names).Any(c => c.Length == name.Length && StartsAt(line, name, c.At + 1))) return true;
        if (TextSanitizer.TextLength(name) < 2) return false;
        List<(string Name, int At)> longer = Longer(name, names);
        for (int i = Find(line, name, 0); i >= 0; i = Find(line, name, i + 1))
        {
            int at = i;
            if (i > 0 && IsSign(line[i - 1]) || Joined(line, i) || Joined(line, i + name.Length)) continue;
            if (!longer.Exists(o => IsPartOf(line, at, o.Name, o.At))) return true;
        }
        return false;
    }

    /// <summary>
    /// My name at <paramref name="i"/> is the part at <paramref name="at"/> of <paramref name="longer"/>, somebody else's
    /// name: that one stands in the line there, as a word of its own.
    /// </summary>
    private static bool IsPartOf(string line, int i, string longer, int at) =>
        i >= at && StartsAt(line, longer, i - at) && !Joined(line, i - at) && !Joined(line, i - at + longer.Length);

    /// <summary>
    /// How many of <paramref name="names"/> the line calls with "@", the one at <paramref name="except"/> left out. The
    /// same person twice counts twice.
    /// </summary>
    public static int Called(string text, int except, IReadOnlyCollection<string> names) => Calling(text, names).Count(c => c.At != except);

    /// <summary>Every sign that calls one of <paramref name="names"/>, and the length of the longest name there.</summary>
    private static IEnumerable<(int At, int Length)> Calling(string text, IReadOnlyCollection<string> names)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (!Calls(text, i) || InName(text, i, names)) continue;
            int length = LengthAt(text, i + 1, names);
            if (length > 0) yield return (i, length);
            i += length; // a sign in the name is one of its letters
        }
    }

    /// <summary>The sign at <paramref name="i"/> is a letter of a name that stands there whole, without a sign of its own: "김@민" doesn't call "민".</summary>
    public static bool InName(string text, int i, IEnumerable<string> names)
    {
        foreach (string name in names)
        {
            for (int at = 1; at < name.Length; at++)
            {
                if (!IsSign(name[at]) || i < at || !StartsAt(text, name, i - at)) continue;
                if (!Joined(text, i - at) && !Joined(text, i - at + name.Length)) return true;
            }
        }
        return false;
    }

    /// <summary>A line full of names is colored this far; my own name always is, as the line is highlighted for it.</summary>
    public const int MaxNamed = 12;

    /// <summary>
    /// The people <paramref name="text"/> calls, in order: from each "@" to the end of the longest name that stands there
    /// whole. What follows is not a part of it ("@호랑님"), and a name that goes on is another one ("@moonfox2").
    /// <paramref name="people"/>: everyone there, me too; asked only when there is a sign.
    /// </summary>
    public static IReadOnlyList<NameSpan> Named(string? text, Func<IEnumerable<ChatPerson>> people)
    {
        if (string.IsNullOrEmpty(text) || !text.Any(IsSign)) return Array.Empty<NameSpan>();
        (string line, int[]? from) = Mapped(text);
        List<ChatPerson> all = people().Where(p => !string.IsNullOrWhiteSpace(p.Name)).Select(p => p with { Name = Composed(p.Name) }).ToList();
        var spans = new List<NameSpan>();
        foreach ((int at, int length) in Calling(line, all.Select(p => p.Name).ToList()))
        {
            List<ChatPerson> named = all.Where(p => p.Name.Length == length && StartsAt(line, p.Name, at + 1)).ToList();
            List<ulong> ids = named.Select(p => p.Id).Distinct().ToList();
            int start = from?[at] ?? at, end = from?[at + 1 + length] ?? at + 1 + length;
            bool me = named.Exists(p => p.Me);
            if (spans.Count < MaxNamed || me) spans.Add(new NameSpan(start, end - start, ids.Count == 1 ? ids[0] : 0, me));
        }
        return spans;
    }

    /// <summary>
    /// <paramref name="spans"/> of <paramref name="from"/> in <paramref name="to"/>, the same line made ready to show:
    /// Steam's filter put other letters in, one for one; emoji were left out; a word joiner went in before an emoji
    /// (<see cref="ChatText.GlueEmoji"/>). Null when <paramref name="to"/> is none of these.
    /// </summary>
    public static IReadOnlyList<NameSpan>? Moved(IReadOnlyList<NameSpan> spans, string from, string to)
    {
        if (spans.Count == 0 || from.Length == to.Length) return spans;
        var at = new int[from.Length]; // where each letter is now; -1 = left out
        int j = 0;
        for (int i = 0; i < from.Length; i++)
        {
            while (j < to.Length && to[j] == ChatText.WordJoiner && from[i] != ChatText.WordJoiner) j++;
            at[i] = j < to.Length && to[j] == from[i] ? j++ : -1;
        }
        if (j < to.Length) return null;
        var moved = new List<NameSpan>();
        foreach (NameSpan s in spans)
        {
            int start = at[s.Start], end = -1;
            for (int i = s.Start; i < s.End; i++) end = Math.Max(end, at[i] + 1);
            if (start >= 0 && end - start > 1) moved.Add(s with { Start = start, Length = end - start });
        }
        return moved;
    }

    /// <summary>The line with its accents in one form (<see cref="Composed"/>), and where each of its letters was; null = nothing changed.</summary>
    private static (string Line, int[]? From) Mapped(string text)
    {
        if (string.Equals(Composed(text), text, StringComparison.Ordinal)) return (text, null);
        var line = new StringBuilder(text.Length);
        var from = new List<int>(text.Length + 1);
        TextElementEnumerator e = StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext())
        {
            string letter = Composed(e.GetTextElement());
            line.Append(letter);
            for (int i = 0; i < letter.Length; i++) from.Add(e.ElementIndex);
        }
        from.Add(text.Length);
        return (line.ToString(), from.ToArray());
    }

    /// <summary>The length of the longest of <paramref name="names"/> that stands at <paramref name="at"/> to its end; 0 = none does.</summary>
    public static int LengthAt(string text, int at, IEnumerable<string> names)
    {
        int longest = 0;
        foreach (string name in names)
        {
            if (name.Length > longest && StartsAt(text, name, at) && !Joined(text, at + name.Length)) longest = name.Length;
        }
        return longest;
    }

    /// <summary>The others' names with mine in them, and where: once for each time mine is in one.</summary>
    private static List<(string Name, int At)> Longer(string name, List<string> names)
    {
        var longer = new List<(string, int)>();
        foreach (string o in names)
        {
            if (o.Length <= name.Length) continue;
            for (int at = Find(o, name, 0); at >= 0; at = Find(o, name, at + 1)) longer.Add((o, at));
        }
        return longer;
    }

    private static int Find(string line, string name, int from) =>
        from > line.Length - name.Length ? -1 : line.IndexOf(name, from, StringComparison.OrdinalIgnoreCase);

    private static bool StartsAt(string text, string name, int at) =>
        at + name.Length <= text.Length && string.Compare(text, at, name, 0, name.Length, StringComparison.OrdinalIgnoreCase) == 0;

    /// <summary>The letters before and after <paramref name="i"/> belong to one word: both of a script that puts spaces between words.</summary>
    public static bool Joined(string text, int i)
    {
        if (i <= 0 || i >= text.Length) return false;
        int before = i >= 2 && char.IsSurrogatePair(text[i - 2], text[i - 1]) ? i - 2 : i - 1;
        return Rune.TryGetRuneAt(text, before, out Rune b) && IsWordPart(b) && Rune.TryGetRuneAt(text, i, out Rune a) && IsWordPart(a);
    }

    private static bool IsWordPart(Rune r) => (Rune.IsLetterOrDigit(r) && !WithoutSpaces(r.Value)) || r.Value == '_';

    /// <summary>Letters of a script whose words follow each other without a space, or take endings (Hangul).</summary>
    private static bool WithoutSpaces(int c) =>
        c is >= 0x0E00 and <= 0x0EFF                             // Thai, Lao
        || c is >= 0x1000 and <= 0x109F                          // Myanmar
        || c is >= 0x1100 and <= 0x11FF                          // Hangul letters
        || c is >= 0x1780 and <= 0x17FF                          // Khmer
        || c is >= 0x3005 and <= 0x31FF                          // 々, kana, bopomofo, Hangul letters
        || c is >= 0x3400 and <= 0x9FFF                          // Chinese characters
        || c is >= 0xA960 and <= 0xA97F or >= 0xAC00 and <= 0xD7FF // Hangul
        || c is >= 0xF900 and <= 0xFAFF or >= 0xFF66 and <= 0xFFDC // compatibility characters, half-width kana and Hangul
        || c is >= 0x20000 and <= 0x3FFFF;                       // rarer Chinese characters

    /// <summary>The same name in a line, whatever the case.</summary>
    public static bool IsSame(string a, string b) => string.Equals(Composed(a), Composed(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>One form for a letter with an accent (a Steam name or a Mac's text may hold the accent apart).</summary>
    public static string Composed(string text)
    {
        try
        {
            return text.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            return text; // broken surrogates: cleaned text has none, but a line never throws here
        }
    }
}
