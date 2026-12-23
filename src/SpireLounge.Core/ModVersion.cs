using System;
using System.Collections.Generic;
using System.Globalization;

namespace SpireLounge.Core;

/// <summary>
/// Orders mod versions, to tell "my copy is older" (Steam can update it) from "my copy is newer"
/// (the host has to update; Steam never serves an old version).
///
/// Rules, chosen to read what mod authors actually write (design doc §6.2):
/// <list type="bullet">
/// <item>Sameness is never decided here. The game's handshake compares "{id}-{version}" strings, so two versions
/// are the same only when the strings are equal. <c>1.0</c> and <c>1.0.0</c> are different mods to the game,
/// even though they compare as equal here.</item>
/// <item>A leading <c>v</c> is ignored, and so is build metadata after <c>+</c> (as in SemVer).</item>
/// <item>The release part is any number of dot-separated numbers: <c>0.115.0.3</c> (four parts, which the game's
/// own SemanticVersion rejects) and <c>1.2</c> both work. Missing parts count as 0.</item>
/// <item>A pre-release after the first <c>-</c> sorts before the release, and pre-release parts compare as in
/// SemVer (numbers numerically and before words, words by ordinal).</item>
/// <item>Anything else (a word in the release part, an empty part) cannot be ordered: <see cref="Compare"/> returns null.</item>
/// </list>
/// </summary>
public static class ModVersion
{
    private const int MaxParts = 8;

    /// <summary>Negative when <paramref name="a"/> is older, positive when newer, 0 when they order the same; null when either can't be read.</summary>
    public static int? Compare(string? a, string? b)
    {
        if (!TryParse(a, out long[] ra, out string[] pa) || !TryParse(b, out long[] rb, out string[] pb)) return null;

        for (int i = 0; i < Math.Max(ra.Length, rb.Length); i++)
        {
            long x = i < ra.Length ? ra[i] : 0;
            long y = i < rb.Length ? rb[i] : 0;
            if (x != y) return x < y ? -1 : 1;
        }

        // A release sorts after any of its pre-releases.
        if (pa.Length == 0 && pb.Length == 0) return 0;
        if (pa.Length == 0) return 1;
        if (pb.Length == 0) return -1;
        for (int i = 0; i < Math.Min(pa.Length, pb.Length); i++)
        {
            int c = ComparePrerelease(pa[i], pb[i]);
            if (c != 0) return c;
        }
        return pa.Length.CompareTo(pb.Length);
    }

    public static bool CanOrder(string? version) => TryParse(version, out _, out _);

    private static int ComparePrerelease(string x, string y)
    {
        bool nx = long.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out long ix);
        bool ny = long.TryParse(y, NumberStyles.None, CultureInfo.InvariantCulture, out long iy);
        if (nx && ny) return Math.Sign(ix.CompareTo(iy));
        if (nx != ny) return nx ? -1 : 1;
        return Math.Sign(string.CompareOrdinal(x, y));
    }

    private static bool TryParse(string? text, out long[] release, out string[] prerelease)
    {
        release = Array.Empty<long>();
        prerelease = Array.Empty<string>();
        if (string.IsNullOrWhiteSpace(text)) return false;

        string s = text.Trim();
        if (s[0] is 'v' or 'V') s = s.Substring(1);
        int plus = s.IndexOf('+');
        if (plus >= 0) s = s.Substring(0, plus);
        int dash = s.IndexOf('-');
        string core = dash >= 0 ? s.Substring(0, dash) : s;

        string[] parts = core.Split('.');
        if (parts.Length > MaxParts) return false;
        var numbers = new List<long>(parts.Length);
        foreach (string p in parts)
        {
            if (p.Length == 0 || p.Length > 18) return false;
            if (!long.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out long n)) return false;
            numbers.Add(n);
        }

        if (dash >= 0)
        {
            string[] pre = s.Substring(dash + 1).Split('.');
            foreach (string p in pre)
            {
                if (p.Length == 0) return false;
            }
            prerelease = pre;
        }
        release = numbers.ToArray();
        return true;
    }
}
