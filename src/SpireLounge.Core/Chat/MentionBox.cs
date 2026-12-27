using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SpireLounge.Core.Chat;

/// <summary>
/// Someone the "@" list can offer: a person in the tab's lobby. <paramref name="LastSpoke"/>: their newest line's number, 0 = none.
/// <paramref name="Id"/>: their Steam id, 0 = a stand-in without one.
/// </summary>
public sealed record MentionPerson(string Name, bool Host = false, bool Friend = false, long LastSpoke = 0, ulong Id = 0);

/// <summary>A key the "@" list may want while the text field has the cursor.</summary>
public enum MentionKey
{
    Up,
    Down,

    /// <summary>Enter, Tab, or a pad's A.</summary>
    Accept,

    /// <summary>Esc, or a pad's B.</summary>
    Close,
}

/// <summary>What <see cref="MentionBox.Key"/> did with a key.</summary>
public enum MentionStep
{
    /// <summary>Nothing: the key is the text field's (Enter sends, Esc folds).</summary>
    Pass,

    /// <summary>Another row is selected.</summary>
    Moved,

    /// <summary>The selected row was chosen: the caller puts it in with <see cref="MentionBox.Pick"/>.</summary>
    Pick,

    Closed,
}

/// <summary>
/// The list of people that opens on "@" in the chat's text field (#215): when it shows, who is in it and in what order,
/// which keys it takes, and what a choice puts into the text. The window only draws it (<c>ChatMentionList</c>).
/// <list type="bullet">
/// <item>It looks at the word before the cursor. "@" right after a Latin letter or a digit is a mail address, not a name;
/// one inside somebody's name is a letter of it.</item>
/// <item>Letters an input method is still composing narrow the list too, but no key is taken meanwhile: Enter, Tab, the
/// arrows and Esc are the input method's then.</item>
/// <item>A name typed to its end closes the list when nobody else fits, so Enter sends at once.</item>
/// <item>A name in the text is one piece of it (<see cref="FieldNames"/>), and the list doesn't open on it again. More typed
/// after one that was typed by hand can be the rest of a longer name; after one from the list it never is.</item>
/// <item>At most <see cref="MaxNames"/> names in a line come from the list: it doesn't open for the next "@". (The send
/// limit counts lines, not names.)</item>
/// </list>
/// </summary>
public sealed class MentionBox
{
    /// <summary>Rows shown at most: more letters bring the others up.</summary>
    public const int Rows = 6;

    public const int MaxNames = 5;

    private int _dismissed = -1;

    /// <summary>The sign nearest to the cursor, whether a name starts there or not: what <see cref="Dismiss()"/> goes by.</summary>
    private int _near = -1;

    /// <summary>The sign of the name being typed: a choice goes in from here.</summary>
    private int _at = -1;
    private string _query = "";

    /// <summary>The rows, best first; empty = closed.</summary>
    public IReadOnlyList<MentionPerson> Shown { get; private set; } = Array.Empty<MentionPerson>();

    public int Selected { get; private set; }

    public bool IsOpen => Shown.Count > 0;

    /// <summary>The names in the text: colored, and each one piece of it.</summary>
    public FieldNames Names { get; } = new();

    /// <summary>What was typed after "@" (the letters being composed too); "" while closed.</summary>
    public string Query => IsOpen ? _query : "";

    /// <summary>
    /// The text, the cursor or the people may have changed. Doing it again changes nothing. <paramref name="composing"/>: the
    /// letters the input method shows at the cursor, not in the text yet. Both kinds of people are asked only when there is an
    /// "@" to look at.
    /// </summary>
    /// <param name="people">Whom the list offers.</param>
    /// <param name="everyone">Whom the text can call: everyone there, me too.</param>
    /// <param name="open">The field has the cursor and nothing is selected: the list may be open.</param>
    /// <param name="undone">The text may be an earlier one, by undo or redo.</param>
    public void Look(string text, int caret, string composing, Func<IReadOnlyList<MentionPerson>> people, Func<IEnumerable<ChatPerson>> everyone, bool open = true, bool undone = false)
    {
        caret = Math.Clamp(caret, 0, text.Length);
        Names.Follow(text, undone);
        Names.Find(caret, composing, everyone);
        if (open) LookForList(text, caret, composing, people);
        else Close();
        Names.Keep();
    }

    private void LookForList(string text, int caret, string composing, Func<IReadOnlyList<MentionPerson>> people)
    {
        _near = SignBefore(text, caret);
        if (_near < 0 || _near != _dismissed) _dismissed = -1;
        if (_near < 0 || _near == _dismissed)
        {
            Close();
            return;
        }
        IReadOnlyList<MentionPerson> all = people();
        List<string> names = all.Select(p => p.Name).ToList();
        int at = SignOf(text, caret, composing, names);
        if (at < 0 || ChatNames.Called(text, at, names) >= MaxNames)
        {
            Close();
            return;
        }
        string query = Typed(text, at, caret, composing);
        Show(at, caret, query, Fitting(all, query));
    }

    /// <summary>A key while the text field has the cursor. <paramref name="composing"/>: the input method is composing.</summary>
    public MentionStep Key(MentionKey key, bool composing)
    {
        if (!IsOpen || composing) return MentionStep.Pass;
        switch (key)
        {
            case MentionKey.Up:
                Selected = (Selected + Shown.Count - 1) % Shown.Count;
                return MentionStep.Moved;
            case MentionKey.Down:
                Selected = (Selected + 1) % Shown.Count;
                return MentionStep.Moved;
            case MentionKey.Accept:
                return MentionStep.Pick;
            default:
                Dismiss();
                return MentionStep.Closed;
        }
    }

    /// <summary>The mouse is on <paramref name="row"/>.</summary>
    public void Select(int row)
    {
        if (row >= 0 && row < Shown.Count) Selected = row;
    }

    /// <summary>
    /// Puts <paramref name="row"/>'s name in for what was typed from the "@" to the cursor (<see cref="Put"/>). The list
    /// closes. Null when nothing is put in: no such row, or no room left in the line.
    /// </summary>
    public ChatTyped? Pick(string text, int caret, int row)
    {
        if (row < 0 || row >= Shown.Count || _at < 0 || _at >= text.Length) return null;
        ChatTyped? made = Put(text, _at, Math.Clamp(caret, _at + 1, text.Length), Shown[row].Name);
        if (made != null) Close();
        else Dismiss();
        return made;
    }

    /// <summary>
    /// "@Name" as one piece in the place of [<paramref name="from"/>, <paramref name="to"/>), a space on both sides: one
    /// that is there already is enough, and none goes before it at the line's start. Null when the line has no room for it;
    /// the space after it can do without.
    /// </summary>
    public ChatTyped? Put(string text, int from, int to, string name)
    {
        bool before = from > 0 && !char.IsWhiteSpace(text[from - 1]);
        bool after = to >= text.Length || !char.IsWhiteSpace(text[to]);
        string put = (before ? " @" : "@") + name;
        ChatTyped? made = ChatTyped.Replace(text, from, to, after ? put + " " : put);
        if (made is { } m && !after) made = m with { Caret = m.Caret + 1 };
        if (made == null && after) made = ChatTyped.Replace(text, from, to, put);
        if (made is not { } done) return null;
        Names.Follow(text, undone: false);
        Names.Replaced(done.Text, from, to, (before ? from + 1 : from, name.Length + 1));
        return done;
    }

    /// <summary>Closed by the player: it stays closed until another "@".</summary>
    public void Dismiss()
    {
        _dismissed = _near;
        Close();
    }

    /// <summary>Another window takes the place of the list for the "@" at the cursor (open or not): it stays closed until another "@".</summary>
    public void Dismiss(string text, int caret)
    {
        _dismissed = SignBefore(text, Math.Clamp(caret, 0, text.Length));
        Close();
    }

    /// <summary>The line was sent or taken away: the next one starts new.</summary>
    public void Forget()
    {
        Names.Forget();
        _dismissed = -1;
        Close();
    }

    /// <summary>Closed because the field lost the cursor or the window folded; the same "@" opens it again.</summary>
    public void Close() => Show(-1, -1, "", Array.Empty<MentionPerson>());

    private void Show(int at, int caret, string query, IReadOnlyList<MentionPerson> rows)
    {
        Names.Choosing = rows.Count > 0 ? (at, caret) : null;
        // The same letters, other people (someone left): the selection stays on its person.
        string? selected = at == _at && query == _query && Selected < Shown.Count ? Shown[Selected].Name : null;
        _at = at;
        _query = query;
        Shown = rows;
        Selected = selected == null ? 0 : Math.Max(0, rows.ToList().FindIndex(p => p.Name == selected));
    }

    /// <summary>The nearest "@" before the cursor that can start a name; -1 = none.</summary>
    private static int SignBefore(string text, int caret)
    {
        for (int i = caret - 1; i >= 0 && caret - i <= LobbyLimits.HostNameMaxChars * 2 + 1; i--)
        {
            if (ChatNames.Calls(text, i)) return i;
        }
        return -1;
    }

    /// <summary>
    /// The "@" of the name the cursor is in; -1 = none, or that name is one piece and stays as it is. Usually the nearest one.
    /// A name can hold an "@" itself ("@kim", "김@민"): one inside a name that stands there whole is passed over, and an
    /// earlier one counts when a name goes on like the text from there to the cursor.
    /// </summary>
    private int SignOf(string text, int caret, string composing, IReadOnlyList<string> names)
    {
        var signs = new List<int>();
        for (int i = 0; i < caret; i++)
        {
            if (!ChatNames.Calls(text, i) || ChatNames.InName(text, i, names)) continue;
            int closed = Names.ClosedAt(i, caret, composing.Length > 0);
            if (closed > 0) signs.Clear();
            else signs.Add(i);
            i += closed > 0 ? closed - 1 : ChatNames.LengthAt(text, i + 1, names);
        }
        if (signs.Count == 0) return -1;
        foreach (int at in signs.SkipLast(1))
        {
            string typed = Fold(Typed(text, at, caret, composing));
            if (names.Any(name => Fold(name).StartsWith(typed, StringComparison.Ordinal))) return at;
        }
        return signs[^1];
    }

    private static string Typed(string text, int at, int caret, string composing) => text.Substring(at + 1, caret - at - 1) + composing;

    /// <summary>
    /// Who fits <paramref name="query"/>, best first: the whole name, its start, the start of a word in it, anywhere in it;
    /// then the one who spoke last, the host, friends, by name. Two people of one name are one row: both get the same text.
    /// </summary>
    public static IReadOnlyList<MentionPerson> Fitting(IReadOnlyList<MentionPerson> people, string query)
    {
        if (query.Length > 0 && char.IsWhiteSpace(query[0])) return Array.Empty<MentionPerson>(); // "@ " is not a name
        string q = Fold(query);
        bool ended = query.Length > 0 && char.IsWhiteSpace(query[^1]);
        var fits = new List<(int Rank, MentionPerson Person)>();
        foreach (MentionPerson p in people)
        {
            if (p.Name.Length == 0) continue;
            string name = Fold(p.Name);
            if (ended && IsWhole(p.Name, query)) return Array.Empty<MentionPerson>(); // the whole name and a space: done
            int rank = Rank(name, ended ? q + " " : q);
            if (rank >= 0) fits.Add((rank, p));
        }
        List<MentionPerson> rows = fits
            .OrderBy(f => f.Rank)
            .ThenByDescending(f => f.Person.LastSpoke)
            .ThenByDescending(f => f.Person.Host)
            .ThenByDescending(f => f.Person.Friend)
            .ThenBy(f => f.Person.Name, StringComparer.OrdinalIgnoreCase)
            .Select(f => f.Person)
            .DistinctBy(p => p.Name)
            .Take(Rows)
            .ToList();
        // Typed to its end, and nobody else fits: nothing left to choose.
        return rows.Count == 1 && IsWhole(rows[0].Name, query) ? Array.Empty<MentionPerson>() : rows;
    }

    /// <summary>Typed as it is, the case aside: the line then names them (<see cref="ChatNames.Mentions"/>). "cafe" is not yet "Café".</summary>
    private static bool IsWhole(string name, string query) =>
        string.Equals(ChatNames.Composed(name), ChatNames.Composed(query.TrimEnd()), StringComparison.OrdinalIgnoreCase);

    private static int Rank(string name, string query)
    {
        if (query.Length == 0) return 1;
        if (name == query) return 0;
        if (name.StartsWith(query, StringComparison.Ordinal)) return 1;
        if (name.Contains(" " + query, StringComparison.Ordinal)) return 2;
        return name.Contains(query, StringComparison.Ordinal) ? 3 : -1;
    }

    /// <summary>
    /// The Lounge's search form (<see cref="RoomSearch.Fold"/>), and a Hangul syllable's last consonant as a first one:
    /// on the way to "하나" the input method shows "한".
    /// </summary>
    private static string Fold(string text)
    {
        string fold = RoomSearch.Fold(text);
        var sb = new StringBuilder(fold.Length);
        foreach (char c in fold)
        {
            if (c is >= '\u11A8' and <= '\u11C2') sb.Append(LastAsFirst[c - '\u11A8']);
            else sb.Append(c);
        }
        return sb.ToString();
    }

    // ᆨ ᆩ ᆪ ᆫ ᆬ ᆭ ᆮ ᆯ ᆰ ᆱ ᆲ ᆳ ᆴ ᆵ ᆶ ᆷ ᆸ ᆹ ᆺ ᆻ ᆼ ᆽ ᆾ ᆿ ᇀ ᇁ ᇂ
    private static readonly string[] LastAsFirst =
    {
        "\u1100", "\u1101", "\u1100\u1109", "\u1102", "\u1102\u110C", "\u1102\u1112", "\u1103", "\u1105", "\u1105\u1100",
        "\u1105\u1106", "\u1105\u1107", "\u1105\u1109", "\u1105\u1110", "\u1105\u1111", "\u1105\u1112", "\u1106", "\u1107",
        "\u1107\u1109", "\u1109", "\u110A", "\u110B", "\u110C", "\u110E", "\u110F", "\u1110", "\u1111", "\u1112",
    };
}
