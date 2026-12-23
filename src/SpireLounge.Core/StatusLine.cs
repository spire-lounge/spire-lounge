using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>The line under the room list ("Beta v0.115.0 · Rooms: 3 · …"): one line, or two when one is too long (#161).</summary>
public static class StatusLine
{
    public const string Separator = "  ·  ";

    /// <summary>
    /// All parts on one line when <paramref name="width"/> of it fits in <paramref name="room"/>; else on two, broken
    /// between parts where the longer line is shortest.
    /// </summary>
    public static string Arrange(IReadOnlyList<string> parts, Func<string, float> width, float room)
    {
        string one = string.Join(Separator, parts);
        if (parts.Count < 2 || room <= 0 || width(one) <= room) return one;
        string best = one;
        float bestWidth = float.MaxValue;
        for (int i = 1; i < parts.Count; i++)
        {
            string first = string.Join(Separator, parts.Take(i)), second = string.Join(Separator, parts.Skip(i));
            float longer = Math.Max(width(first), width(second));
            if (longer >= bestWidth) continue;
            bestWidth = longer;
            best = first + "\n" + second;
        }
        return best;
    }
}
