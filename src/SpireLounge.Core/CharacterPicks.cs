using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>How a "pick several characters" line is shown (#104).</summary>
public enum PickShape
{
    /// <summary>A tickbox per character, all on the line (the vanilla game's five fit).</summary>
    Inline,

    /// <summary>[Choose (N)] and the picks in a few words; the tickboxes are in a scrolling window.</summary>
    List,
}

/// <summary>
/// The places that pick several characters — "Ban characters" (hosting settings, room setup) and Quick Join's
/// one-character condition — with many characters (#104: modded games can bring dozens). While every
/// tickbox fits on the line, the line keeps them; once they don't, the line shows [Choose (N)] with the picks in a few
/// words ("The Ironclad · The Silent +2"), and the tickboxes go into a scrolling window. Widths are 1080p pixels,
/// measured in the language's own font where the game has one (<see cref="HintFit.Width"/> otherwise).
/// </summary>
public static class CharacterPicks
{
    /// <summary>The tickbox's art and the gaps around its words, in 1080p pixels (UiKit.Tickbox: words start at 40).</summary>
    public const float TickboxChrome = 56;

    /// <summary>How many names the summary writes out before "+N".</summary>
    public const int SummaryNames = 2;

    /// <summary>A tickbox as wide as its words (<paramref name="words"/>), never under <paramref name="min"/>.</summary>
    public static float TickboxWidth(float words, float min) => Math.Max(min, MathF.Ceiling(TickboxChrome + Math.Max(0, words)));

    /// <summary>Do tickboxes of <paramref name="widths"/>, <paramref name="gap"/> apart, fit in <paramref name="room"/>?</summary>
    public static bool FitsOneLine(IReadOnlyList<float> widths, float room, float gap)
    {
        if (widths.Count == 0) return true;
        float total = widths.Sum() + gap * (widths.Count - 1);
        return total <= room;
    }

    /// <summary>
    /// Tickboxes while they fit on one line, the list window once they don't. An unknown room (0 or less) keeps the
    /// tickboxes: the line is what the window always had.
    /// </summary>
    public static PickShape Choose(IReadOnlyList<float> widths, float room, float gap) =>
        room <= 0 || FitsOneLine(widths, room, gap) ? PickShape.Inline : PickShape.List;

    /// <summary>
    /// The picks in a few words for the line next to [Choose (N)]: up to <paramref name="names"/> names joined by " · ",
    /// then "+N" for the rest ("The Ironclad · The Silent +2"). Empty when nothing is picked.
    /// </summary>
    public static string Summary(IReadOnlyList<string> picked, int names = SummaryNames)
    {
        if (picked.Count == 0) return "";
        int shown = Math.Clamp(names, 1, picked.Count);
        string head = string.Join(" · ", picked.Take(shown));
        int rest = picked.Count - shown;
        return rest > 0 ? head + " +" + rest.ToString(System.Globalization.CultureInfo.InvariantCulture) : head;
    }

    /// <summary>
    /// May <paramref name="id"/> be ticked with <paramref name="ticked"/> already ticked, when at most
    /// <paramref name="max"/> may be (null = no limit)? "Ban characters" keeps one character playable.
    /// </summary>
    public static bool CanTick(IReadOnlyCollection<string> ticked, string id, int? max) =>
        ticked.Contains(id) || max == null || ticked.Count < max.Value;
}
