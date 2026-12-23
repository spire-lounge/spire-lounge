using System;

namespace SpireLounge.Core;

/// <summary>
/// The Lounge list's pages (#116): the rows on screen (after the search and the filter, #107) cut into pages of as many
/// rows as the list area shows whole, so the list never scrolls. Only the 100 rooms Steam gave are paged — paging finds
/// no more rooms.
/// <list type="bullet">
/// <item>A fetch (refresh, a room gone, a new room) keeps the page; when there are fewer pages now, the last one.</item>
/// <item>A new search, filter or "friends' rooms only" goes back to the first page (<see cref="Reset"/>).</item>
/// <item>A taller or shorter list area keeps the first row on screen in view (<see cref="SetPerPage"/>).</item>
/// </list>
/// Pages are counted from 0 here; the screen shows them from 1 ("2 / 3").
/// </summary>
public sealed class RoomPager
{
    public int Page { get; private set; }
    public int PerPage { get; private set; } = 1;
    public int Rows { get; private set; }

    /// <summary>At least one page, also with no rows (the "no room" message stands on page 1).</summary>
    public int Count => PageCount(Rows, PerPage);

    /// <summary>Whether the arrows show: only with more than one page.</summary>
    public bool Shown => Count > 1;

    public bool IsFirst => Page == 0;
    public bool IsLast => Page >= Count - 1;

    /// <summary>The first row of the page, an index into the rows on screen.</summary>
    public int Start => Page * PerPage;

    /// <summary>How many rows the page shows (the last page may be short).</summary>
    public int Length => Math.Max(0, Math.Min(PerPage, Rows - Start));

    /// <summary>Whether row <paramref name="index"/> (of the rows on screen) is on the page.</summary>
    public bool IsOn(int index) => index >= Start && index < Start + PerPage && index < Rows;

    /// <summary>The rows after a fetch, a search or a filter: the same page, or the last one when it is gone.</summary>
    public void SetRows(int rows)
    {
        Rows = Math.Max(0, rows);
        Page = Math.Clamp(Page, 0, Count - 1);
    }

    /// <summary>Back to the first page (a new search, filter or "friends' rooms only").</summary>
    public void Reset() => Page = 0;

    /// <returns>Whether the page changed.</returns>
    public bool Next() => Go(Page + 1);

    /// <returns>Whether the page changed.</returns>
    public bool Previous() => Go(Page - 1);

    /// <summary>The page with row <paramref name="index"/> on it (e.g. the room whose detail the player comes back from).</summary>
    /// <returns>Whether the page changed.</returns>
    public bool ShowRow(int index) => index >= 0 && index < Rows && Go(index / PerPage);

    /// <summary>
    /// Rows per page from the list area: a different size (another resolution or aspect, a taller row) keeps the first
    /// row of the page in view.
    /// </summary>
    /// <returns>Whether the rows per page changed.</returns>
    public bool SetPerPage(int perPage)
    {
        perPage = Math.Max(1, perPage);
        if (perPage == PerPage) return false;
        int first = Start;
        PerPage = perPage;
        Page = Math.Clamp(first / perPage, 0, Count - 1);
        return true;
    }

    private bool Go(int page)
    {
        page = Math.Clamp(page, 0, Count - 1);
        if (page == Page) return false;
        Page = page;
        return true;
    }

    /// <summary>Pages for <paramref name="rows"/> rows, at least one.</summary>
    public static int PageCount(int rows, int perPage) => rows <= 0 ? 1 : (rows + Math.Max(1, perPage) - 1) / Math.Max(1, perPage);

    /// <summary>
    /// How many rows of <paramref name="rowHeight"/>, <paramref name="separation"/> apart, fit whole in
    /// <paramref name="height"/> (at least one). Half a pixel of slack: Godot lays out in floats.
    /// </summary>
    public static int RowsThatFit(double height, double rowHeight, double separation)
    {
        if (rowHeight <= 0 || height <= 0) return 1;
        return Math.Max(1, (int)Math.Floor((height + Math.Max(0, separation) + 0.5) / (rowHeight + Math.Max(0, separation))));
    }

    /// <summary>"2 / 3" under the list: numbers and a slash only (#90 — no words to translate).</summary>
    public string Label => $"{Page + 1} / {Count}";
}
