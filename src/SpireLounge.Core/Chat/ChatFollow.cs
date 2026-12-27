using System;
using System.Collections.Generic;

namespace SpireLounge.Core.Chat;

/// <summary>
/// Where the chat's lines are scrolled to (#204): the newest line, or the older one the player scrolled up to. It is
/// remembered here and changes only when the player scrolls, sends a line or opens another conversation. Until 1.0.1
/// it was guessed from the scroll bar at each redraw, from a value set before the new line had its height: one line
/// short, so "not at the end", so never followed again.
/// <para>
/// The window reports what its scroll bar says (<see cref="RangeChanged"/>, <see cref="ValueChanged"/>) and calls
/// <see cref="Place"/> whenever the lines or the range changed. Godot lays out in several passes; each one places again,
/// so nothing here waits for a frame.
/// </para>
/// </summary>
public sealed class ChatFollow
{
    /// <summary>This close to the end is the end (pixels; one wheel notch is an eighth of the window).</summary>
    public const double Slack = 4;

    private double _max;
    private double _page;
    private bool _placing;

    // Reading: the line at the window's top edge, and how far into it the edge is.
    private long? _line;
    private double _into;

    /// <summary>At the newest line, and staying there as lines come. False while the player reads older lines.</summary>
    public bool Following { get; private set; } = true;

    public static bool AtEnd(double value, double max, double page) => value >= max - page - Slack;

    /// <summary>
    /// To the newest line: the window opened, another conversation, or a line of the player's own. It scrolls right away,
    /// to the end as it is now: a line that was sent may never come (nothing left of its text), and then the next one of
    /// somebody else's must not be what moves the window.
    /// </summary>
    public void ToEnd(Action<double> scrollTo)
    {
        Follow();
        Scroll(scrollTo, End);
    }

    private double End => Math.Max(0, _max - _page);

    private void Follow()
    {
        Following = true;
        _line = null;
    }

    /// <summary>
    /// The lines are about to be drawn again. Someone reading whose window came to show the end by itself (lines went
    /// away, the window got taller) follows from here on: what they see is the newest line.
    /// </summary>
    public void Redrawing(double value, double max, double page)
    {
        if (!Following && AtEnd(value, max, page)) Follow();
    }

    /// <summary>The scroll bar's range changed (Godot's <c>changed</c>): the lines' height or the window's.</summary>
    public void RangeChanged(double max, double page)
    {
        _max = max;
        _page = page;
    }

    /// <summary>
    /// The scroll bar moved (Godot's <c>value_changed</c>). Only the player's own scrolling counts — wheel, bar, pad or
    /// touch: not <see cref="Place"/>, and not Godot pulling the value into a new range, which it does before it reports
    /// that range.
    /// </summary>
    /// <param name="lines">The drawn lines' numbers (<see cref="ChatEntry.Seq"/>), oldest first.</param>
    /// <param name="top">A drawn line's top edge, by its index.</param>
    public void ValueChanged(double value, double max, double page, IReadOnlyList<long> lines, Func<int, double> top)
    {
        if (_placing || max != _max || page != _page) return;
        Follow();
        if (AtEnd(value, max, page)) return;
        Following = false;
        // Lines drawn but not laid out yet all lie at 0: no line to hold on to, the value stays as the player left it.
        if (lines.Count == 0 || (lines.Count > 1 && top(lines.Count - 1) <= 0)) return;
        int low = 0, high = lines.Count - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (top(middle) <= value) low = middle;
            else high = middle - 1;
        }
        _line = lines[low];
        _into = Math.Max(0, value - top(low));
    }

    /// <summary>
    /// Scrolls to where the window belongs now: the end, or the line being read. That line keeps its place when older
    /// ones are dropped or hidden above it; once it is gone itself, the next one takes its place.
    /// </summary>
    public void Place(IReadOnlyList<long> lines, Func<int, double> top, Action<double> scrollTo)
    {
        if (Following)
        {
            Scroll(scrollTo, End);
            return;
        }
        if (_line is not { } line || lines.Count == 0) return;
        int i = 0;
        while (i < lines.Count - 1 && lines[i] < line) i++;
        Scroll(scrollTo, top(i) + (lines[i] == line ? _into : 0));
    }

    private void Scroll(Action<double> scrollTo, double to)
    {
        _placing = true;
        try
        {
            scrollTo(to);
        }
        finally
        {
            _placing = false;
        }
    }
}
