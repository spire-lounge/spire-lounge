using System;
using System.Collections.Generic;
using System.Globalization;

namespace SpireLounge.Core;

/// <summary>Where one flag sits in the atlas picture, in pixels.</summary>
public readonly record struct FlagCell(int X, int Y, int Width, int Height);

/// <summary>
/// The index of the flag atlas (#77, <c>art/flags/flags.txt</c>, made by <c>tools/flagatlas</c>):
/// <code>
/// cell=32x24 pad=1 cols=16
/// AD AE AF …     (row by row)
/// </code>
/// Each flag is <c>cell</c> pixels with <c>pad</c> transparent pixels around it. A code not in the index has no flag
/// (the Lounge then shows the code as text).
/// </summary>
public sealed class FlagAtlasIndex
{
    private readonly Dictionary<string, FlagCell> _cells = new(StringComparer.Ordinal);
    private readonly List<string> _codes = new();

    private FlagAtlasIndex()
    {
    }

    /// <summary>Codes in the atlas, A to Z.</summary>
    public IReadOnlyList<string> Codes => _codes;

    public int CellWidth { get; private set; }
    public int CellHeight { get; private set; }

    public static FlagAtlasIndex Empty { get; } = new();

    /// <summary>Reads the index; anything unreadable gives an empty index (no flags, codes as text).</summary>
    public static FlagAtlasIndex Parse(string? text)
    {
        var index = new FlagAtlasIndex();
        if (string.IsNullOrEmpty(text)) return index;
        string[] lines = text.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0) return index;
        int w = 0, h = 0, pad = -1, cols = 0;
        foreach (string field in lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] kv = field.Split('=');
            if (kv.Length != 2) continue;
            switch (kv[0])
            {
                case "cell":
                    string[] wh = kv[1].Split('x');
                    if (wh.Length == 2) { Int(wh[0], out w); Int(wh[1], out h); }
                    break;
                case "pad":
                    Int(kv[1], out pad);
                    break;
                case "cols":
                    Int(kv[1], out cols);
                    break;
            }
        }
        if (w <= 0 || h <= 0 || pad < 0 || cols <= 0) return index;
        index.CellWidth = w;
        index.CellHeight = h;
        int i = 0;
        for (int line = 1; line < lines.Length; line++)
        {
            foreach (string code in lines[line].Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                int at = i++;
                if (MemberCountries.Normalize(code) is not { } c || index._cells.ContainsKey(c)) continue;
                int col = at % cols, row = at / cols;
                index._cells[c] = new FlagCell(col * (w + 2 * pad) + pad, row * (h + 2 * pad) + pad, w, h);
                index._codes.Add(c);
            }
        }
        index._codes.Sort(StringComparer.Ordinal);
        return index;
    }

    /// <summary>The flag's place in the picture, or null when the atlas has no flag for <paramref name="code"/>.</summary>
    public FlagCell? Cell(string? code) =>
        code != null && _cells.TryGetValue(code, out FlagCell cell) ? cell : null;

    public bool Has(string? code) => code != null && _cells.ContainsKey(code);

    private static void Int(string s, out int value)
    {
        if (!int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out value)) value = -1;
    }
}
