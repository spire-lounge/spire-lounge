using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>The Lounge list's pages (#116).</summary>
public class RoomPagerTests
{
    private static RoomPager Pager(int rows, int perPage, int page = 0)
    {
        var p = new RoomPager();
        p.SetPerPage(perPage);
        p.SetRows(rows);
        for (int i = 0; i < page; i++) p.Next();
        return p;
    }

    // ───────────── counting ─────────────

    [Theory]
    [InlineData(0, 5, 1)]
    [InlineData(1, 5, 1)]
    [InlineData(5, 5, 1)]
    [InlineData(6, 5, 2)]
    [InlineData(30, 5, 6)]
    [InlineData(31, 5, 7)]
    [InlineData(100, 5, 20)]
    [InlineData(3, 0, 3)] // a bad size counts as one row a page
    public void Page_count(int rows, int perPage, int pages) => Assert.Equal(pages, RoomPager.PageCount(rows, perPage));

    [Fact]
    public void One_page_hides_the_arrows()
    {
        Assert.False(Pager(5, 5).Shown);
        Assert.False(Pager(0, 5).Shown);
        Assert.True(Pager(6, 5).Shown);
    }

    [Theory]
    // The list area at 1920 × 1080 and in 16:10 (1920 × 1200 units, the same panel): 96-tall rows 6 apart.
    [InlineData(549, 96, 6, 5)]
    [InlineData(504, 96, 6, 5)] // exactly five rows and four gaps
    [InlineData(503.6, 96, 6, 5)] // float layout: half a pixel short still fits
    [InlineData(503, 96, 6, 4)]
    [InlineData(95, 96, 6, 1)] // never less than one
    [InlineData(0, 96, 6, 1)] // not laid out yet
    [InlineData(600, 0, 6, 1)]
    [InlineData(1000, 120, 0, 8)]
    public void Rows_that_fit_whole(double height, double row, double gap, int fit) => Assert.Equal(fit, RoomPager.RowsThatFit(height, row, gap));

    [Fact]
    public void Label_counts_from_one()
    {
        Assert.Equal("1 / 6", Pager(30, 5).Label);
        Assert.Equal("3 / 6", Pager(30, 5, page: 2).Label);
        Assert.Equal("1 / 1", Pager(0, 5).Label);
    }

    // ───────────── which rows ─────────────

    [Fact]
    public void A_page_shows_its_rows_only()
    {
        RoomPager p = Pager(12, 5, page: 1);
        Assert.Equal(5, p.Start);
        Assert.Equal(5, p.Length);
        Assert.Equal(new[] { 5, 6, 7, 8, 9 }, Enumerable.Range(0, 12).Where(p.IsOn));
    }

    [Fact]
    public void The_last_page_may_be_short()
    {
        RoomPager p = Pager(12, 5, page: 2);
        Assert.True(p.IsLast);
        Assert.Equal(2, p.Length);
        Assert.Equal(new[] { 10, 11 }, Enumerable.Range(0, 15).Where(p.IsOn));
    }

    // ───────────── turning ─────────────

    [Fact]
    public void Arrows_stop_at_the_ends()
    {
        RoomPager p = Pager(12, 5);
        Assert.True(p.IsFirst);
        Assert.False(p.Previous());
        Assert.Equal(0, p.Page);
        Assert.True(p.Next());
        Assert.True(p.Next());
        Assert.True(p.IsLast);
        Assert.False(p.Next()); // no wrap: ▶ on the last page does nothing
        Assert.Equal(2, p.Page);
        Assert.True(p.Previous());
        Assert.Equal(1, p.Page);
    }

    [Fact]
    public void One_page_never_turns()
    {
        RoomPager p = Pager(3, 5);
        Assert.False(p.Next());
        Assert.False(p.Previous());
        Assert.Equal(0, p.Page);
    }

    [Fact]
    public void Show_row_goes_to_its_page()
    {
        RoomPager p = Pager(30, 5);
        Assert.True(p.ShowRow(17));
        Assert.Equal(3, p.Page);
        Assert.True(p.IsOn(17));
        Assert.False(p.ShowRow(15)); // already there
        Assert.False(p.ShowRow(30)); // no such row
        Assert.False(p.ShowRow(-1));
        Assert.Equal(3, p.Page);
    }

    // ───────────── a fetch, a search, a filter ─────────────

    [Fact]
    public void A_fetch_keeps_the_page()
    {
        RoomPager p = Pager(30, 5, page: 3);
        p.SetRows(31); // a new room
        Assert.Equal(3, p.Page);
        p.SetRows(28); // rooms gone, page 4 still there
        Assert.Equal(3, p.Page);
    }

    [Fact]
    public void Fewer_pages_go_to_the_last()
    {
        RoomPager p = Pager(30, 5, page: 5);
        p.SetRows(12);
        Assert.Equal(2, p.Page);
        Assert.True(p.IsLast);
        p.SetRows(0);
        Assert.Equal(0, p.Page);
        Assert.Equal(1, p.Count);
    }

    [Fact]
    public void Search_filter_and_friends_go_to_page_one()
    {
        RoomPager p = Pager(30, 5, page: 4);
        p.Reset();
        p.SetRows(20);
        Assert.Equal(0, p.Page);
    }

    // ───────────── another list size ─────────────

    [Fact]
    public void Another_size_keeps_the_first_row_in_view()
    {
        RoomPager p = Pager(30, 5, page: 3); // rows 15–19
        Assert.True(p.SetPerPage(4)); // a shorter area: row 15 is on page 3 of 4-row pages (12–15)
        Assert.Equal(3, p.Page);
        Assert.True(p.IsOn(15));
        Assert.True(p.SetPerPage(7)); // taller: row 12 on page 1 (7–13)
        Assert.Equal(1, p.Page);
        Assert.True(p.IsOn(12));
        Assert.False(p.SetPerPage(7));
    }

    [Fact]
    public void Another_size_stays_inside_the_pages()
    {
        RoomPager p = Pager(30, 5, page: 5);
        p.SetPerPage(100);
        Assert.Equal(0, p.Page);
        Assert.False(p.Shown);
        p.SetPerPage(0); // a bad size: one row a page
        Assert.Equal(1, p.PerPage);
    }
}
