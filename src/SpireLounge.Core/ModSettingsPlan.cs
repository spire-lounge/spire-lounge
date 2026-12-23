using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>
/// One row of the game's <c>settings.save</c> → <c>mod_settings.mod_list</c>: a copy of a mod is turned off by
/// id + source (<c>ModSettings.IsModDisabled</c>, design doc §4.4), so the local copy and the Workshop copy of the
/// same mod have rows of their own.
/// </summary>
public sealed record ModSettingRow(string Id, ModOrigin Origin, bool Enabled);

/// <summary>"This copy of this mod should be on / off after the restart." A copy the game has not seen yet
/// (a Workshop item downloaded a moment ago) is fine: it gets a new row.</summary>
public sealed record ModSettingChange(string Id, ModOrigin Origin, bool Enabled);

/// <summary>The rows to write back, and whether anything differs from what was there.</summary>
public sealed record ModSettingsResult(IReadOnlyList<ModSettingRow> Rows, bool Changed);

/// <summary>
/// Plans the new <c>mod_list</c> (M3, design doc §6.4-3). Pure: the game layer reads the rows, calls this, writes
/// the result with the game's own settings save.
/// </summary>
public static class ModSettingsPlan
{
    /// <summary>
    /// Applies <paramref name="changes"/> to <paramref name="current"/> and, when <paramref name="order"/> is given,
    /// moves those ids to the front in that order (the game's manual load order is the row order; ids not in
    /// <paramref name="order"/> keep their relative order after them).
    /// <para>
    /// Rows of the same id are kept together with the enabled copy first. The game rebuilds the list at startup and
    /// gives every copy of an id the flag of the <b>first</b> row with that id (<c>ModManager.Initialize</c>), so
    /// "local off, Workshop on" written as [local:off, workshop:on] would turn both off one launch later.
    /// Enabled-first keeps the mod on; which copy then loads follows the game's duplicate rule (higher version).
    /// </para>
    /// </summary>
    public static ModSettingsResult Apply(IReadOnlyList<ModSettingRow> current, IEnumerable<ModSettingChange> changes, IReadOnlyList<string>? order = null)
    {
        var rows = current.ToList();
        foreach (ModSettingChange c in changes)
        {
            if (string.IsNullOrEmpty(c.Id)) continue;
            int i = rows.FindIndex(r => r.Id == c.Id && r.Origin == c.Origin);
            if (i >= 0) rows[i] = rows[i] with { Enabled = c.Enabled };
            else rows.Add(new ModSettingRow(c.Id, c.Origin, c.Enabled));
        }

        if (order is { Count: > 0 })
        {
            var rank = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < order.Count; i++) rank.TryAdd(order[i], i);
            rows = rows
                .Select((r, i) => (r, i))
                .OrderBy(x => rank.TryGetValue(x.r.Id, out int k) ? k : int.MaxValue)
                .ThenBy(x => x.i)
                .Select(x => x.r)
                .ToList();
        }

        // Same id together, at the place of its first row, enabled copies first (stable otherwise).
        var grouped = new List<ModSettingRow>(rows.Count);
        foreach (string id in rows.Select(r => r.Id).Distinct(StringComparer.Ordinal))
        {
            List<ModSettingRow> same = rows.Where(r => r.Id == id).ToList();
            grouped.AddRange(same.Where(r => r.Enabled));
            grouped.AddRange(same.Where(r => !r.Enabled));
        }

        bool changed = grouped.Count != current.Count || grouped.Where((r, i) => r != current[i]).Any();
        return new ModSettingsResult(grouped, changed);
    }
}
