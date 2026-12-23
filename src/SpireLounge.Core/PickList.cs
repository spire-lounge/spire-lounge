using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>
/// One row of a list window (#125).
/// </summary>
/// <param name="Key">What the row stands for (a language code, a country code, or the caller's own key for a special value).</param>
/// <param name="Name">The name on screen, in the game's language ("Japanese", "일본어").</param>
/// <param name="Code">The code after the name ("JA"), or null.</param>
/// <param name="Special">A value like "Game language" or "Steam (KR)": at the top, in the caller's order.</param>
/// <param name="Also">More words the search finds the row by, not shown (the English name).</param>
/// <param name="Flag">The country whose flag goes before the name, or null.</param>
public sealed record PickItem(string Key, string Name, string? Code = null, bool Special = false, string? Also = null, string? Flag = null);

/// <summary>
/// The rows of a list window (#125: languages, countries and other long lists open in a window that scrolls, like the
/// character list): what a row says, their order, and the search over them. Pure, so it is tested here.
/// </summary>
public static class PickList
{
    /// <summary>A list this long gets a search box (the countries, not the 17 languages).</summary>
    public const int SearchFrom = 30;

    /// <summary>"Japanese (JA)"; a row without a code is its name alone.</summary>
    public static string Text(PickItem item) =>
        string.IsNullOrEmpty(item.Code) ? item.Name : item.Name + " (" + item.Code + ")";

    public static bool NeedsSearch(int count) => count >= SearchFrom;

    /// <summary>
    /// The special rows first, as given; then the rest by name in <paramref name="compare"/> (the game language's
    /// order), the code breaking a tie.
    /// </summary>
    public static IReadOnlyList<PickItem> Order(IEnumerable<PickItem> items, Comparison<string> compare)
    {
        var list = items.ToList();
        var special = list.Where(i => i.Special).ToList();
        var rest = list.Where(i => !i.Special).ToList();
        rest.Sort((a, b) =>
        {
            int c = compare(a.Name, b.Name);
            return c != 0 ? c : string.CompareOrdinal(a.Code ?? a.Key, b.Code ?? b.Key);
        });
        special.AddRange(rest);
        return special;
    }

    /// <summary>
    /// The rows a search finds, best first: a code typed exactly ("kr" → South Korea), then names that start with what
    /// was typed, then the rest in the list's order. Every word must be in the name, the code or the hidden words,
    /// folded as the Lounge list's search folds them (<see cref="RoomSearch.Fold"/>: case, accents, widths, kana, a
    /// Hangul syllable being typed). An empty search finds every row, in order.
    /// </summary>
    public static IReadOnlyList<int> Find(IReadOnlyList<PickItem> items, string? typed)
    {
        RoomSearch search = RoomSearch.Parse(typed);
        var all = Enumerable.Range(0, items.Count).ToList();
        if (search.IsEmpty) return all;
        string whole = string.Join(" ", search.Terms);
        var exact = new List<int>();
        var starts = new List<int>();
        var inside = new List<int>();
        foreach (int i in all)
        {
            PickItem item = items[i];
            string name = RoomSearch.Fold(item.Name);
            string code = RoomSearch.Fold(item.Code ?? "");
            string also = RoomSearch.Fold(item.Also ?? "");
            if (!search.Terms.All(t => name.Contains(t, StringComparison.Ordinal) || code.Contains(t, StringComparison.Ordinal) || also.Contains(t, StringComparison.Ordinal))) continue;
            if (code.Length > 0 && code == whole) exact.Add(i);
            else if (name.StartsWith(whole, StringComparison.Ordinal) || also.StartsWith(whole, StringComparison.Ordinal)) starts.Add(i);
            else inside.Add(i);
        }
        exact.AddRange(starts);
        exact.AddRange(inside);
        return exact;
    }

    /// <summary>Where <paramref name="key"/> is in <paramref name="items"/>, or -1.</summary>
    public static int IndexOf(IReadOnlyList<PickItem> items, string? key)
    {
        if (key == null) return -1;
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].Key == key) return i;
        }
        return -1;
    }
}
