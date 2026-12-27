using System;
using System.Collections.Generic;

namespace SpireLounge.Core.Chat;

/// <summary>
/// The chat's text field: its text and the cursor, both in C#'s UTF-16 units. Godot counts a <c>LineEdit</c>'s columns
/// in code points (an emoji is one there, two here), so the window converts with <see cref="FromColumn"/> and
/// <see cref="Column"/>.
/// </summary>
public readonly record struct ChatTyped(string Text, int Caret)
{
    /// <summary>
    /// <paramref name="put"/> in the place of [<paramref name="from"/>, <paramref name="to"/>), with the cursor after it.
    /// Null when the line would be longer than <see cref="ChatWire.MaxChars"/>: the end would be cut without a word when
    /// it is sent.
    /// </summary>
    public static ChatTyped? Replace(string text, int from, int to, string put)
    {
        from = Math.Clamp(from, 0, text.Length);
        to = Math.Clamp(to, from, text.Length);
        string made = string.Concat(text.AsSpan(0, from), put, text.AsSpan(to));
        return TextSanitizer.TextLength(made) > ChatWire.MaxChars ? null : new ChatTyped(made, from + put.Length);
    }

    /// <summary>
    /// What makes <paramref name="now"/> of <paramref name="was"/>: <paramref name="now"/>'s [From, From + Put.Length) in
    /// the place of <paramref name="was"/>'s [From, To). No emoji is cut in half.
    /// </summary>
    public static (int From, int To, string Put) Change(string was, string now)
    {
        int most = Math.Min(was.Length, now.Length), from = 0, tail = 0;
        while (from < most && was[from] == now[from]) from++;
        if (from > 0 && char.IsHighSurrogate(was[from - 1])) from--;
        while (tail < most - from && was[^(tail + 1)] == now[^(tail + 1)]) tail++;
        if (tail > 0 && char.IsLowSurrogate(was[^tail])) tail--;
        return (from, was.Length - tail, now[from..(now.Length - tail)]);
    }

    /// <summary>
    /// The column where the text field itself stops when Ctrl+Backspace (<paramref name="left"/>) or Ctrl+Delete erases a
    /// word (Godot 4.5.1, <c>LineEdit::_backspace</c> and <c>_delete</c>): a word's start or end, or the line's when there is
    /// no word on that side. <paramref name="words"/>: the starts and ends of the text's words, as its text server has them.
    /// </summary>
    public static int WordStop(IReadOnlyList<int> words, int caret, int columns, bool left)
    {
        if (left)
        {
            for (int i = words.Count - 2; i >= 0; i -= 2)
            {
                if (words[i] < caret) return words[i];
            }
            return 0;
        }
        for (int i = 1; i < words.Count; i += 2)
        {
            if (words[i] > caret) return words[i];
        }
        return columns;
    }

    /// <summary>Godot's column (code points) as an index into <paramref name="text"/>.</summary>
    public static int FromColumn(string text, int column)
    {
        int i = 0;
        for (; column > 0 && i < text.Length; column--) i += IsPair(text, i) ? 2 : 1;
        return i;
    }

    /// <summary>An index into <paramref name="text"/> as Godot's column (code points).</summary>
    public static int Column(string text, int index)
    {
        int column = 0;
        for (int i = 0; i < text.Length && i < index; column++) i += IsPair(text, i) ? 2 : 1;
        return column;
    }

    private static bool IsPair(string text, int i) =>
        char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]);
}
