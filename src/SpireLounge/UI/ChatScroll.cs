using System.Collections.Generic;
using Godot;
using SpireLounge.Core.Chat;

namespace SpireLounge.UI;

/// <summary>
/// Keeps the open chat's lines where <see cref="ChatFollow"/> says (#204), by Godot's own signals: the scroll bar's
/// <c>changed</c> comes when the lines' new height is in, however many passes the wrapping takes, and
/// <c>sort_children</c> when the lines have their places. A deferred call after adding a line runs before both.
/// </summary>
internal sealed class ChatScroll
{
    private readonly ScrollContainer _box;
    private readonly VBoxContainer _lines;
    private readonly VScrollBar _bar;
    private readonly ChatFollow _follow = new();

    /// <summary>The drawn lines' numbers, as <see cref="_lines"/>'s children; empty while it holds "No messages".</summary>
    private readonly List<long> _numbers = new();

    public ChatScroll(ScrollContainer box, VBoxContainer lines)
    {
        _box = box;
        _lines = lines;
        _bar = box.GetVScrollBar();
        _follow.RangeChanged(_bar.MaxValue, _bar.Page);
        _bar.Connect(Godot.Range.SignalName.Changed, Callable.From(OnRange));
        _bar.Connect(Godot.Range.SignalName.ValueChanged, Callable.From<double>(OnValue));
        _lines.Connect(Container.SignalName.SortChildren, Callable.From(Place));
    }

    /// <summary>Down to the newest line, now and with the next redraw (<see cref="ChatFollow.ToEnd"/>).</summary>
    public void ToEnd() => _follow.ToEnd(ScrollTo);

    /// <summary>Before the lines are taken out to be drawn again.</summary>
    public void Redrawing() => _follow.Redrawing(_bar.Value, _bar.MaxValue, _bar.Page);

    /// <summary>The lines were drawn again: their numbers, in order.</summary>
    public void Redrawn(IEnumerable<ChatEntry> lines)
    {
        _numbers.Clear();
        foreach (ChatEntry e in lines) _numbers.Add(e.Seq);
    }

    private void OnRange()
    {
        _follow.RangeChanged(_bar.MaxValue, _bar.Page);
        Place();
    }

    private void OnValue(double value) => _follow.ValueChanged(value, _bar.MaxValue, _bar.Page, _numbers, Top);

    private void Place() => _follow.Place(_numbers, Top, ScrollTo);

    private void ScrollTo(double value) => _bar.Value = value;

    private double Top(int index) => _lines.GetChild<Control>(index).Position.Y;

    /// <summary>
    /// For the autotest kit: whether it follows, whether it is at the end, the scroll value and the value at the end,
    /// whether the newest line shows whole, and the number of the line at the top edge (0 = none) and how far into it that is.
    /// </summary>
    public (bool Follows, bool AtEnd, double Value, double End, bool LastShown, long TopLine, double Into) Describe()
    {
        double value = _bar.Value, end = System.Math.Max(0, _bar.MaxValue - _bar.Page);
        bool lastShown = false;
        long topLine = 0;
        double into = 0;
        if (_numbers.Count > 0 && _box.IsVisibleInTree())
        {
            Rect2 last = _lines.GetChild<Control>(_numbers.Count - 1).GetGlobalRect();
            lastShown = last.Size.Y > 0 && _box.GetGlobalRect().Grow(1).Encloses(last);
            for (int i = 0; i < _numbers.Count && Top(i) <= value; i++) (topLine, into) = (_numbers[i], value - Top(i));
        }
        return (_follow.Following, ChatFollow.AtEnd(value, _bar.MaxValue, _bar.Page), value, end, lastShown, topLine, into);
    }
}
