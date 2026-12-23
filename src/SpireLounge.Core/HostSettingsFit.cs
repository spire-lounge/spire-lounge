using System;
using System.Collections.Generic;

namespace SpireLounge.Core;

/// <summary>
/// #117, #170: how tall the hosting settings window's scroll box is. Until 0.50.1 the mod list lay under the settings and
/// always kept four lines, which pushed the character rule under the fold; now the settings (who can join … players,
/// mods) have the window to themselves, and scroll only when they don't fit.
/// </summary>
public static class HostSettingsFit
{
    /// <summary>
    /// The box's height, given <paramref name="room"/> (the window's inside less the title and the button) and the
    /// settings' full height <paramref name="content"/>: all of them when they fit, else <see cref="WholeLines"/>.
    /// </summary>
    public static float Height(float room, float content, IEnumerable<float> lineBottoms)
    {
        content = Math.Max(content, 0);
        room = Math.Max(room, 0);
        return content <= room ? content : WholeLines(room, lineBottoms);
    }

    /// <summary>
    /// #115 (test-042 run 2, 05): a settings box that scrolls ends at the bottom of its last whole line, so no line
    /// shows cut in half. <paramref name="lineBottoms"/> are the lines' bottoms inside the settings (unscrolled). With no
    /// line ending inside <paramref name="height"/>, the height stays.
    /// </summary>
    public static float WholeLines(float height, IEnumerable<float> lineBottoms)
    {
        float best = 0;
        foreach (float b in lineBottoms)
            if (b > best && b <= height + 0.5f) best = b;
        return best > 0 ? Math.Min(best, height) : height;
    }
}
