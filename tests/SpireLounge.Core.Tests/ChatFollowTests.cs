using System;
using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core.Chat;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>
/// #204: the chat stays at its newest line, or at the line the player scrolled up to. <see cref="Window"/> stands in for
/// Godot's scroll container and does things in its order (4.5.1, measured in a headless run): new wrapping labels are
/// first sorted at no width, so very tall; then the range changes, and the value is pulled into it and reported before
/// the range is; then the lines get their real places.
/// </summary>
public class ChatFollowTests
{
    private const double RowHeight = 28;
    private const double Gap = 2;

    private sealed class Window
    {
        private readonly ChatFollow _follow = new();
        private readonly HashSet<ulong> _blocked = new();
        private List<ChatEntry> _drawn = new();
        private List<double> _tops = new();
        private double _max;

        public ChatLog Log { get; } = new();
        public double Page { get; private set; } = 244;
        public double Value { get; private set; }
        public double End => Math.Max(0, _max - Page);
        public bool Following => _follow.Following;
        public bool ShowsNewest => Math.Abs(Value - End) < 0.5;

        /// <summary>The line at the window's top edge.</summary>
        public string TopText => _drawn[_tops.FindLastIndex(t => t <= Value)].Text;

        /// <summary>How far into that line the edge is.</summary>
        public double Into => Value - _tops.FindLast(t => t <= Value);

        public void Add(string text, bool mine = false, ulong from = 7)
        {
            Log.Add(ChatEntryKind.Message, mine ? 1UL : from, "", text, 0, default, folded: false, mine: mine);
            if (mine) ToEnd();
            Redraw();
        }

        public void Fill(int count, string name = "line")
        {
            for (int i = 1; i <= count; i++) Add($"{name} {i}");
        }

        public void Block(ulong who)
        {
            _blocked.Add(who);
            Redraw();
        }

        public void Open()
        {
            ToEnd();
            Redraw();
        }

        /// <summary>What Enter does before the line is sent; the line itself may never come.</summary>
        public void ToEnd() => _follow.ToEnd(SetValue);

        public void Redraw(bool layout = true)
        {
            _follow.Redrawing(Value, _max, Page);
            _drawn = Log.Visible(_blocked.Contains).ToList();
            _tops = _drawn.Select(_ => 0.0).ToList();
            if (layout) Layout();
        }

        public void Layout()
        {
            Sort(e => 8 * Height(e));
            double height = _drawn.Sum(e => Height(e) + Gap) - (_drawn.Count > 0 ? Gap : 0);
            SetRange(height, Page);
            Sort(Height);
        }

        public void Resize(double page) => SetRange(_max, page);

        /// <summary>The player's wheel, scroll bar or pad.</summary>
        public void Scroll(double by) => SetValue(Value + by);

        // "long" lines wrap to three rows.
        private static double Height(ChatEntry e) => e.Text.Contains("long") ? 3 * RowHeight : RowHeight;

        private void Sort(Func<ChatEntry, double> height)
        {
            double y = 0;
            for (int i = 0; i < _drawn.Count; i++)
            {
                _tops[i] = y;
                y += height(_drawn[i]) + Gap;
            }
            Place();
        }

        private void SetRange(double max, double page)
        {
            if (max != _max)
            {
                _max = max;
                SetValue(Value);
                Changed();
            }
            if (page != Page)
            {
                Page = page;
                SetValue(Value);
                Changed();
            }
        }

        private void Changed()
        {
            _follow.RangeChanged(_max, Page);
            Place();
        }

        private void Place() => _follow.Place(_drawn.Select(e => e.Seq).ToList(), i => _tops[i], SetValue);

        private void SetValue(double value)
        {
            value = Math.Max(0, Math.Min(value, _max - Page));
            if (value == Value) return;
            Value = value;
            _follow.ValueChanged(Value, _max, Page, _drawn.Select(e => e.Seq).ToList(), i => _tops[i]);
        }
    }

    private static Window Filled(int lines = 30)
    {
        var w = new Window();
        w.Resize(244.5); // the first range is reported before any line comes
        w.Fill(lines);
        return w;
    }

    [Fact]
    public void EveryNewLineShows()
    {
        var w = new Window();
        for (int i = 1; i <= 40; i++)
        {
            w.Add("line " + i);
            Assert.True(w.ShowsNewest, "line " + i);
        }
        Assert.True(w.End > 0);
    }

    [Fact]
    public void ALongWrappedLineShows()
    {
        Window w = Filled();
        w.Add("a long line");
        Assert.True(w.ShowsNewest);
        w.Add("a short one after it");
        Assert.True(w.ShowsNewest);
    }

    [Fact]
    public void SeveralRedrawsBeforeALayout()
    {
        Window w = Filled();
        w.Log.Add(ChatEntryKind.Message, 7, "", "one", 0, default, folded: false);
        w.Redraw(layout: false);
        w.Log.Add(ChatEntryKind.Message, 7, "", "a long one", 0, default, folded: false);
        w.Redraw(layout: false);
        w.Layout();
        Assert.True(w.ShowsNewest);
    }

    [Fact]
    public void ReadingOlderLines_OthersLinesLeaveThePlace()
    {
        Window w = Filled();
        w.Scroll(-200);
        Assert.False(w.Following);
        (string top, double into, double value) = (w.TopText, w.Into, w.Value);
        w.Add("another's line");
        w.Add("another's long line");
        Assert.Equal((top, into, value), (w.TopText, w.Into, w.Value));
        Assert.False(w.ShowsNewest);
    }

    [Fact]
    public void OneNotchUpIsReading_BackDownFollows()
    {
        Window w = Filled();
        w.Scroll(-30);
        w.Add("not followed");
        Assert.False(w.ShowsNewest);
        w.Scroll(+30);
        Assert.False(w.Following); // the end moved on by a line
        w.Scroll(+30);
        Assert.True(w.Following);
        w.Add("followed");
        Assert.True(w.ShowsNewest);
    }

    [Fact]
    public void MyOwnLineGoesToTheEnd()
    {
        Window w = Filled();
        w.Scroll(-300);
        w.Add("mine", mine: true);
        Assert.True(w.ShowsNewest);
        w.Add("and the answer");
        Assert.True(w.ShowsNewest);
    }

    /// <summary>Sent, but no line comes of it (nothing left of the text): it goes down now, not at someone's next line.</summary>
    [Fact]
    public void SendingWithoutALineGoesToTheEndAtOnce()
    {
        Window w = Filled();
        w.Scroll(-300);
        w.ToEnd();
        Assert.True(w.Following);
        Assert.True(w.ShowsNewest);
        w.Add("another's line");
        Assert.True(w.ShowsNewest);
        w.Scroll(-300); // and scrolling up after it is reading again
        string top = w.TopText;
        w.Add("one more");
        Assert.False(w.Following);
        Assert.Equal(top, w.TopText);
    }

    [Fact]
    public void ToTheEndWhileTheLinesHaveNoPlacesYet()
    {
        Window w = Filled();
        w.Scroll(-300);
        w.Redraw(layout: false);
        w.ToEnd();
        w.Layout();
        Assert.True(w.ShowsNewest);
    }

    [Fact]
    public void OpeningStartsAtTheEnd()
    {
        Window w = Filled();
        w.Scroll(-300);
        w.Open();
        Assert.True(w.ShowsNewest);
    }

    [Fact]
    public void AtTheCap_OldLinesGo_FollowingStays()
    {
        Window w = Filled(ChatLog.Capacity);
        for (int i = 0; i < 5; i++)
        {
            w.Add(i % 2 == 0 ? "a long line" : "short");
            Assert.True(w.ShowsNewest);
        }
    }

    [Fact]
    public void AtTheCap_TheLineBeingReadKeepsItsPlace()
    {
        Window w = Filled(ChatLog.Capacity);
        w.Scroll(-1000);
        (string top, double into, double value) = (w.TopText, w.Into, w.Value);
        for (int i = 0; i < 6; i++) w.Add("more " + i); // the range stays: as much goes as comes
        Assert.Equal((top, into), (w.TopText, w.Into));
        Assert.Equal(value - 6 * (RowHeight + Gap), w.Value, 3);
        w.Add("mine", mine: true);
        Assert.True(w.ShowsNewest);
    }

    [Fact]
    public void TheLineBeingReadGoes_TheNextOneTakesItsPlace()
    {
        Window w = Filled(ChatLog.Capacity);
        w.Scroll(-100_000);
        w.Scroll(+10);
        Assert.Equal("line 1", w.TopText);
        w.Add("one more");
        Assert.Equal(("line 2", 0.0), (w.TopText, w.Into));
        w.Add("and one more");
        Assert.Equal(("line 3", 0.0), (w.TopText, w.Into));
        Assert.False(w.Following);
    }

    [Fact]
    public void BlockingSomeoneTakesTheirLines()
    {
        var w = new Window();
        for (int i = 0; i < 60; i++) w.Add("line " + i, from: i % 2 == 0 ? 7UL : 8UL);
        w.Block(8);
        Assert.True(w.ShowsNewest); // following

        w = new Window();
        for (int i = 0; i < 60; i++) w.Add("line " + i, from: i % 2 == 0 ? 7UL : 8UL);
        w.Scroll(-900);
        (string top, double into) = (w.TopText, w.Into);
        bool even = int.Parse(top.Split(' ')[1]) % 2 == 0;
        w.Block(even ? 8UL : 7UL);
        Assert.Equal((top, into), (w.TopText, w.Into)); // reading: the lines above it went, it stays
    }

    [Fact]
    public void AWindowThatChangesSizeStaysAtTheEnd_AndIsNoScroll()
    {
        Window w = Filled();
        foreach (double page in new[] { 120.0, 500, 244, 60, 2000, 244 })
        {
            w.Resize(page);
            Assert.True(w.Following);
            Assert.True(w.ShowsNewest, "page " + page);
        }
    }

    [Fact]
    public void AShrinkingRangeIsNoScroll()
    {
        Window w = Filled();
        w.Scroll(-60);
        string top = w.TopText;
        w.Resize(300); // taller: Godot pulls the value to the end
        Assert.False(w.Following);
        w.Resize(244.5);
        Assert.Equal(top, w.TopText);
    }

    [Fact]
    public void WhoSeesTheEndAgainFollows()
    {
        Window w = Filled();
        w.Scroll(-60);
        w.Resize(2000); // everything fits: nothing to scroll back down
        w.Add("new");
        w.Resize(244);
        Assert.True(w.Following);
        Assert.True(w.ShowsNewest);
    }

    [Fact]
    public void ScrollingBeforeTheLinesHavePlaces_KeepsTheValue()
    {
        Window w = Filled();
        w.Redraw(layout: false);
        w.Scroll(-200);
        double value = w.Value;
        w.Layout();
        Assert.False(w.Following);
        Assert.Equal(value, w.Value);
    }

    [Fact]
    public void AnEmptyLogIsAtTheEnd()
    {
        var w = new Window();
        w.Redraw();
        Assert.True(w.Following);
        Assert.Equal(0, w.Value);
    }
}
