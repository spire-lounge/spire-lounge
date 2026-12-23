using System.Collections.Generic;
using Godot;
using SpireLounge.Core;

namespace SpireLounge.UI;

/// <summary>
/// Controller focus for the Lounge's windows and panels (hosting settings, room setup, Quick Join): lines of controls
/// top to bottom, then the bottom buttons. Left / right go around a line; up / down keep the column where the next
/// line has one (#48: wrapped character tickboxes), else land on that line's last control. Every neighbour is set, so a
/// controller never leaves for the screen underneath.
/// </summary>
internal static class FocusLines
{
    public static void Link(List<List<Control>> lines, List<Control> bottom)
    {
        lines = lines.FindAll(l => l.Count > 0);
        if (bottom.Count == 0 && lines.Count == 0) return;
        Control first = lines.Count > 0 ? lines[0][0] : bottom[0];
        for (int i = 0; i < lines.Count; i++)
        {
            List<Control> line = lines[i];
            List<Control>? above = i > 0 ? lines[i - 1] : null;
            List<Control>? below = i + 1 < lines.Count ? lines[i + 1] : null;
            for (int j = 0; j < line.Count; j++)
            {
                Control up = above != null ? above[FocusGrid.Column(j, above.Count)] : bottom.Count > 0 ? bottom[0] : line[j];
                Control down = below != null ? below[FocusGrid.Column(j, below.Count)] : bottom.Count > 0 ? bottom[0] : first;
                Control left = line[(j + line.Count - 1) % line.Count];
                Control right = line[(j + 1) % line.Count];
                Set(line[j], up, down, left, right);
            }
        }
        for (int i = 0; i < bottom.Count; i++)
        {
            Control up = lines.Count > 0 ? lines[^1][0] : bottom[i];
            Set(bottom[i], up, first, bottom[(i + bottom.Count - 1) % bottom.Count], bottom[(i + 1) % bottom.Count]);
        }
    }

    public static void Set(Control c, Control up, Control down, Control left, Control right)
    {
        c.FocusNeighborTop = c.GetPathTo(up);
        c.FocusNeighborBottom = c.GetPathTo(down);
        c.FocusNeighborLeft = c.GetPathTo(left);
        c.FocusNeighborRight = c.GetPathTo(right);
        c.FocusPrevious = c.FocusNeighborTop;
        c.FocusNext = c.FocusNeighborBottom;
    }
}
