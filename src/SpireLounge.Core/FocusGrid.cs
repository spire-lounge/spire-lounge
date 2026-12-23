using System;
using System.Collections.Generic;

namespace SpireLounge.Core;

/// <summary>
/// Controller focus over controls that wrap onto several lines (#48: the character tickboxes, which a beta or modded
/// game can have eight or more of). A flow container decides the lines when it lays them out; these turn the laid-out
/// positions back into lines, and pick where up / down lands on a line of another length.
/// </summary>
public static class FocusGrid
{
    /// <summary>Two controls whose tops are closer than this are on one line.</summary>
    public const float SameLine = 8;

    /// <summary>
    /// Indices grouped by line, top to bottom, each line in its given (left to right) order. <paramref name="tops"/>
    /// are the controls' tops in the order the container lays them out. Before the first layout every top is the same,
    /// so everything is one line, which is what the window had before wrapping.
    /// </summary>
    public static List<List<int>> Lines(IReadOnlyList<float> tops)
    {
        var lines = new List<List<int>>();
        var lineTops = new List<float>();
        for (int i = 0; i < tops.Count; i++)
        {
            int line = -1;
            for (int l = 0; l < lineTops.Count; l++)
            {
                if (Math.Abs(lineTops[l] - tops[i]) < SameLine)
                {
                    line = l;
                    break;
                }
            }
            if (line < 0)
            {
                // Keep lines top to bottom even if the container hands them over in another order.
                int at = 0;
                while (at < lineTops.Count && lineTops[at] < tops[i]) at++;
                lineTops.Insert(at, tops[i]);
                lines.Insert(at, new List<int>());
                line = at;
            }
            lines[line].Add(i);
        }
        return lines;
    }

    /// <summary>
    /// Where up / down from column <paramref name="column"/> lands on a line of <paramref name="count"/> controls:
    /// the same column, or the line's last control when that line is shorter.
    /// </summary>
    public static int Column(int column, int count) => count <= 0 ? 0 : Math.Clamp(column, 0, count - 1);
}
