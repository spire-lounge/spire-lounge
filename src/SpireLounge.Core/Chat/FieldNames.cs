using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core.Chat;

/// <summary>A key that goes over a name or takes it away, as the text field's own actions name them.</summary>
public enum PieceKey
{
    Backspace,
    BackspaceWord,
    Delete,
    DeleteWord,
    Left,
    WordLeft,
    Right,
    WordRight,
}

/// <summary>
/// The names in the chat's text field (#215): the ones that are colored, and each of them is one piece of the text, sign
/// included. One Backspace after it or Delete before it takes it away whole, the arrows go over it, and the cursor doesn't
/// stay inside it. Color and piece are the same thing, so there is one list for both (<see cref="All"/>). Selecting,
/// cutting and pasting treat a name as letters.
/// <list type="bullet">
/// <item>Whom the text calls is what a sent line calls (<see cref="ChatNames.Named"/>), typed by hand or put in from the
/// "@" list or a name menu.</item>
/// <item>Not yet a name: the one the list is open for (<see cref="Choosing"/>), and one an input method is still at.</item>
/// <item>Someone who leaves after their name was put in keeps it.</item>
/// <item>The field only says what its text is now, so what is remembered of a name follows the text (<see cref="Follow"/>);
/// what is changed here is known to the letter (<see cref="Replaced"/>).</item>
/// </list>
/// </summary>
public sealed class FieldNames
{
    /// <summary>Texts whose names undo and redo can bring back.</summary>
    private const int Remembered = 100;

    /// <summary>
    /// A name that became one piece here. <paramref name="Put"/>: chosen from the list or a menu, so what follows it is
    /// never the rest of a longer name to choose.
    /// </summary>
    private readonly record struct Mark(int Start, int Length, ulong Person, bool Me, bool Put)
    {
        public int End => Start + Length;

        public bool Is(NameSpan s) => s.Start == Start && s.Length == Length;
    }

    private readonly List<(string Text, Mark[] Marks)> _before = new();
    private List<Mark> _marks = new();
    private List<NameSpan> _standing = new();
    private string _text = "";

    /// <summary>The part of the text the "@" list is open for, from the sign to the cursor; null = it is closed.</summary>
    internal (int From, int To)? Choosing { get; set; }

    /// <summary>The names now, in order.</summary>
    public IReadOnlyList<NameSpan> All =>
        Choosing is { } c ? _standing.Where(s => s.End <= c.From || s.Start >= c.To).ToList() : _standing;

    /// <summary>The names in the text as the field shows it, with <paramref name="composing"/> letters of an input method at the cursor.</summary>
    public IReadOnlyList<NameSpan> Shown(int caret, int composing) => composing == 0
        ? All
        : All.Select(s => s.Start >= caret ? s with { Start = s.Start + composing } : s).ToList();

    // ───────────── what the text is ─────────────

    /// <summary>
    /// The field's text is <paramref name="text"/> now. <paramref name="undone"/>: maybe by undo or redo, which bring back
    /// what was known of that text.
    /// </summary>
    internal void Follow(string text, bool undone)
    {
        if (string.Equals(text, _text, StringComparison.Ordinal)) return;
        (string was, _text) = (_text, text);
        if (undone && _before.FindLast(b => b.Text == text) is { Marks: { } marks })
        {
            _marks = marks.ToList();
            return;
        }
        if (_marks.Count == 0) return;
        // What stands before the change, and what after it. The two can meet in the same letters: of "@A@B" without its
        // first name, "@" is left at the start and "@B" at the end.
        int most = Math.Min(was.Length, text.Length), before = 0, after = 0;
        while (before < most && was[before] == text[before]) before++;
        while (after < most && was[^(after + 1)] == text[^(after + 1)]) after++;
        var kept = new List<Mark>();
        foreach (Mark m in _marks)
        {
            if (m.End > before && m.Start < was.Length - after) continue;
            Mark now = m.End <= before ? m : m with { Start = m.Start + text.Length - was.Length };
            if (kept.Count == 0 || now.Start >= kept[^1].End) kept.Add(now);
        }
        _marks = kept;
        Remember();
    }

    /// <summary>
    /// The Lounge itself makes the field's text <paramref name="text"/>: something else stands in the place of
    /// [<paramref name="from"/>, <paramref name="to"/>) of the text followed last. <paramref name="name"/>: a name was put
    /// in there, sign included.
    /// </summary>
    internal void Replaced(string text, int from, int to, (int Start, int Length)? name = null)
    {
        int more = text.Length - _text.Length;
        _text = text;
        _marks = _marks.Where(m => m.End <= from || m.Start >= to).Select(m => m.Start >= to ? m with { Start = m.Start + more } : m).ToList();
        _standing = _standing.Where(s => s.End <= from || s.Start >= to).Select(s => s.Start >= to ? s with { Start = s.Start + more } : s).ToList();
        if (name is { } n) SetMark(new Mark(n.Start, n.Length, 0, false, Put: true));
        Remember();
    }

    /// <summary>The line was sent, or goes to another tab: nothing is known of the field's names.</summary>
    internal void Forget()
    {
        _marks.Clear();
        _standing = new List<NameSpan>();
        _before.Clear();
        _text = "";
    }

    // ───────────── whom it calls ─────────────

    /// <summary>
    /// Finds the names in the text followed last, those of <paramref name="people"/> (everyone there, me too) and of the
    /// ones here who left since. A name <paramref name="composing"/> letters at the cursor make longer isn't there yet:
    /// "@호랑" on the way to "@호랑이".
    /// </summary>
    internal void Find(int caret, string composing, Func<IEnumerable<ChatPerson>> people)
    {
        List<ChatPerson>? all = null;
        List<ChatPerson> Everyone() => all ??= WithThoseWhoLeft(people());
        List<NameSpan> standing = ChatNames.Named(_text, Everyone).ToList();
        if (composing.Length > 0 && standing.Exists(s => s.Start < caret))
        {
            IReadOnlyList<NameSpan> then = ChatNames.Named(_text.Insert(caret, composing), Everyone);
            standing.RemoveAll(s => s.Start < caret && (s.End > caret || then.Any(t => t.Start == s.Start && t.Length > s.Length)));
        }
        _standing = standing;
    }

    private List<ChatPerson> WithThoseWhoLeft(IEnumerable<ChatPerson> people)
    {
        List<ChatPerson> all = people.ToList();
        foreach (Mark m in _marks)
        {
            string name = _text.Substring(m.Start + 1, m.Length - 1);
            if (!all.Exists(p => ChatNames.IsSame(p.Name, name))) all.Add(new ChatPerson(name, m.Person, m.Me));
        }
        return all;
    }

    /// <summary>The list is open or closed now: every name that shows is one piece from here on, until its own letters change.</summary>
    internal void Keep()
    {
        int known = _marks.Count;
        if (Choosing is { } c) _marks.RemoveAll(m => !m.Put && m.End > c.From && m.Start < c.To);
        bool changed = _marks.Count != known;
        foreach (NameSpan s in All)
        {
            int i = _marks.FindIndex(m => m.Is(s));
            Mark mark = new(s.Start, s.Length, s.Person, s.Me, Put: i >= 0 && _marks[i].Put);
            if (i >= 0 && _marks[i] == mark) continue;
            SetMark(mark);
            changed = true;
        }
        if (changed) Remember();
    }

    /// <summary>
    /// The length of the name at <paramref name="start"/> when the list stays closed on it with the cursor at
    /// <paramref name="caret"/>; 0 = it can open. One that was put in never opens it again. One typed by hand does when more
    /// is typed after it: "@Ann L" may become "@Ann Lee".
    /// </summary>
    internal int ClosedAt(int start, int caret, bool composing)
    {
        foreach (Mark m in _marks)
        {
            if (m.Start == start && _standing.Exists(m.Is) && (m.Put || caret < m.End || caret == m.End && !composing)) return m.Length;
        }
        return 0;
    }

    private void SetMark(Mark mark)
    {
        _marks.RemoveAll(m => m.Start < mark.End && mark.Start < m.End);
        _marks.Add(mark);
        _marks.Sort((a, b) => a.Start.CompareTo(b.Start));
    }

    private void Remember()
    {
        _before.RemoveAll(b => b.Text == _text);
        _before.Add((_text, _marks.ToArray()));
        if (_before.Count > Remembered) _before.RemoveAt(0);
    }

    // ───────────── one piece ─────────────

    /// <summary>
    /// A key with nothing selected and no input method composing. Null: the field's own. Else the text and the cursor after
    /// it: a name is gone, or the cursor is on its other side. A key that takes a word sees through the spaces between. With
    /// more than spaces between, erasing a word stops at the name: the field knows no names, and of "@Ann Lee님" it would
    /// leave "@Ann ", somebody else's.
    /// </summary>
    /// <param name="wordStop">Where the field itself would stop erasing (<see cref="ChatTyped.WordStop"/>); asked only when a name is on that side.</param>
    public ChatTyped? Key(PieceKey key, int caret, Func<int> wordStop)
    {
        bool left = key is PieceKey.Backspace or PieceKey.BackspaceWord or PieceKey.Left or PieceKey.WordLeft;
        bool erases = key is PieceKey.Backspace or PieceKey.BackspaceWord or PieceKey.Delete or PieceKey.DeleteWord;
        IReadOnlyList<NameSpan> names = All;
        int at = caret;
        if (key is PieceKey.BackspaceWord or PieceKey.WordLeft)
        {
            while (at > 0 && char.IsWhiteSpace(_text[at - 1])) at--;
        }
        else if (key is PieceKey.DeleteWord or PieceKey.WordRight)
        {
            while (at < _text.Length && char.IsWhiteSpace(_text[at])) at++;
        }
        foreach (NameSpan s in names)
        {
            if (left ? at <= s.Start || at > s.End : at < s.Start || at >= s.End) continue;
            return erases ? Erase(Math.Min(caret, s.Start), Math.Max(caret, s.End)) : new ChatTyped(_text, left ? s.Start : s.End);
        }
        if (key == PieceKey.BackspaceWord && names.Any(s => s.End <= caret))
        {
            int end = names.Where(s => s.End <= caret).Max(s => s.End);
            return wordStop() < end ? Erase(end, caret) : null;
        }
        if (key == PieceKey.DeleteWord && names.Any(s => s.Start >= caret))
        {
            int start = names.Where(s => s.Start >= caret).Min(s => s.Start);
            return wordStop() > start ? Erase(caret, start) : null;
        }
        return null;
    }

    private ChatTyped Erase(int from, int to)
    {
        Replaced(_text.Remove(from, to - from), from, to);
        return new ChatTyped(_text, from);
    }

    /// <summary>
    /// Where the cursor goes when it came to <paramref name="caret"/>, inside a name: on to the name's other side for a key
    /// that brought it from <paramref name="was"/>, to the nearer end for a click (null).
    /// </summary>
    public int Settle(int caret, int? was)
    {
        foreach (NameSpan s in All)
        {
            if (caret <= s.Start || caret >= s.End) continue;
            bool toStart = was is { } w && w != caret ? w > caret : caret - s.Start < s.End - caret;
            return toStart ? s.Start : s.End;
        }
        return caret;
    }
}
