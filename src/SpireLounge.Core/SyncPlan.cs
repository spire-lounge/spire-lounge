using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>
/// What the mod settings should say after a change: the lines to write (others are left as they are; a copy is
/// turned off by id + source, see <see cref="ModSettingChange"/>) and the wanted load order (the game sorts by
/// dependencies first, then by this order). Written with #13's <c>ModSettingsWriter.Apply(Entries, Order)</c>.
/// </summary>
public sealed record ModSettingsTarget(IReadOnlyList<ModSettingChange> Entries, IReadOnlyList<string> Order);

/// <summary>What matching does to one gameplay mod, as the confirmation and progress screens list it (design doc §6.3).</summary>
public enum SyncAction
{
    Download = 0,
    Update,
    Enable,
    Disable,

    /// <summary>Already the host's version and loaded: nothing to do.</summary>
    Keep,
}

/// <summary>One line of a sync plan, in the order the screens show it: downloads, updates, turn on, turn off, unchanged.</summary>
/// <param name="Version">The version the line ends at (the host's), or for <see cref="SyncAction.Disable"/> the version turned off.</param>
/// <param name="MyVersion">The version installed now, if any.</param>
public sealed record SyncLine(SyncAction Action, string Id, string Version, string? MyVersion, ulong? WorkshopId)
{
    public bool NeedsDownload => Action is SyncAction.Download or SyncAction.Update;
}

/// <summary>The steps of the match-and-join transaction (design doc §6.4), in order.</summary>
public enum SyncStep
{
    /// <summary>Keep the current mod settings (to go back later) and back up the saves (§7.3).</summary>
    Snapshot = 0,

    /// <summary>Subscribe and download the Workshop items; check that each one is the host's version.</summary>
    Download,

    /// <summary>Write the host's mods and order into the game's mod settings.</summary>
    WriteSettings,

    /// <summary>Close the game; when the player starts it again, the Lounge checks the mods and asks to join the room (#155).</summary>
    RestartAndJoin,
}

/// <summary>Why no plan could be made.</summary>
public enum SyncPlanProblem
{
    None = 0,

    /// <summary>The host could not list every gameplay mod, so there is nothing to match against.</summary>
    ListUnknown,

    /// <summary>A mods-folder mod or a host behind on a Workshop mod (§6.2): no button can fix it.</summary>
    Blocked,

    /// <summary>
    /// This player has the mod from a different Workshop item than the host. The game's settings tell copies apart only
    /// by id + source, so two Workshop copies of one id can't be chosen between.
    /// </summary>
    OtherWorkshopItem,

    /// <summary>The gameplay mods already match.</summary>
    NothingToDo,
}

/// <summary>Everything matching a room needs, worked out before anything is touched.</summary>
public sealed record SyncPlan
{
    public required ulong LobbyId { get; init; }

    /// <summary>The room's <c>sl.mh</c>: after the restart this player's mod hash must equal it (§6.4-5).</summary>
    public required string ExpectedModHash { get; init; }

    /// <summary>Every gameplay mod of the room plus the ones turned off, in screen order.</summary>
    public required IReadOnlyList<SyncLine> Lines { get; init; }

    public required ModSettingsTarget Settings { get; init; }

    public IReadOnlyList<SyncLine> Downloads => Lines.Where(l => l.NeedsDownload).ToList();

    /// <summary>The N of "⟳N": lines that change something.</summary>
    public int ChangeCount => Lines.Count(l => l.Action != SyncAction.Keep);

    public IReadOnlyList<SyncStep> Steps => Downloads.Count > 0
        ? new[] { SyncStep.Snapshot, SyncStep.Download, SyncStep.WriteSettings, SyncStep.RestartAndJoin }
        : new[] { SyncStep.Snapshot, SyncStep.WriteSettings, SyncStep.RestartAndJoin };
}

/// <summary>A plan, or why there is none.</summary>
public sealed record SyncPlanResult(SyncPlan? Plan, SyncPlanProblem Problem, string? ProblemModId = null)
{
    public bool Ok => Plan != null;
}

/// <summary>A downloaded Workshop item that did not turn out to be what the host has.</summary>
/// <param name="Found">The version in the downloaded manifest; null when the item has no manifest with that id.</param>
public sealed record DownloadMismatch(string Id, ulong WorkshopId, string HostVersion, string? Found);

/// <summary>
/// Turns a room's mod difference (<see cref="ModDiff"/>) into the steps that match it (design doc §6.4):
/// snapshot → download/update → write settings (host order, turn on/off) → restart and rejoin.
/// Pure: the game layer runs the steps.
/// </summary>
public static class SyncPlanner
{
    public static SyncPlanResult Create(RoomInfo room, ModDiffResult diff, IReadOnlyList<InstalledMod> mine)
    {
        if (!diff.ListKnown) return new SyncPlanResult(null, SyncPlanProblem.ListUnknown);
        ModChange? blocker = diff.Gameplay.FirstOrDefault(c => c.IsBlocker);
        if (blocker != null) return new SyncPlanResult(null, SyncPlanProblem.Blocked, blocker.Id);
        if (diff.ChangeCount == 0) return new SyncPlanResult(null, SyncPlanProblem.NothingToDo);

        ILookup<string, InstalledMod> copies = mine.ToLookup(m => m.Id, StringComparer.Ordinal);
        var entries = new List<ModSettingChange>();
        var lines = new List<SyncLine>();

        foreach (ModChange c in diff.Gameplay)
        {
            List<InstalledMod> mineOfId = copies[c.Id].ToList();
            switch (c.Kind)
            {
                case ModChangeKind.Match:
                    lines.Add(new SyncLine(SyncAction.Keep, c.Id, c.HostVersion!, c.MyVersion, c.WorkshopId));
                    break;

                case ModChangeKind.Enable:
                {
                    // The copy that has the host's version (a duplicate may hold another version under the other source).
                    InstalledMod copy = mineOfId.First(m => !m.IsLoaded && m.Version == c.HostVersion);
                    UseOnly(entries, c.Id, copy.Origin, mineOfId);
                    lines.Add(new SyncLine(SyncAction.Enable, c.Id, c.HostVersion!, copy.Version, c.WorkshopId));
                    break;
                }

                case ModChangeKind.Download:
                case ModChangeKind.Update:
                {
                    InstalledMod? otherItem = mineOfId.FirstOrDefault(m =>
                        m.Origin == ModOrigin.Workshop && m.WorkshopId != null && m.WorkshopId != c.WorkshopId);
                    if (otherItem != null) return new SyncPlanResult(null, SyncPlanProblem.OtherWorkshopItem, c.Id);
                    UseOnly(entries, c.Id, ModOrigin.Workshop, mineOfId);
                    SyncAction action = c.Kind == ModChangeKind.Download ? SyncAction.Download : SyncAction.Update;
                    lines.Add(new SyncLine(action, c.Id, c.HostVersion!, c.MyVersion, c.WorkshopId));
                    break;
                }

                case ModChangeKind.Disable:
                    // Every copy goes off; turning off only the loaded one would let a duplicate load instead.
                    foreach (ModOrigin origin in mineOfId.Select(m => m.Origin).Distinct())
                    {
                        Set(entries, new ModSettingChange(c.Id, origin, false));
                    }
                    lines.Add(new SyncLine(SyncAction.Disable, c.Id, c.MyVersion ?? "", c.MyVersion, c.WorkshopId));
                    break;
            }
        }

        // Host's gameplay mods first, in the host's order; then everything else in the current order.
        var order = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (ModChange c in diff.Gameplay.Where(c => c.Kind != ModChangeKind.Disable))
        {
            if (seen.Add(c.Id)) order.Add(c.Id);
        }
        foreach (InstalledMod m in mine)
        {
            if (seen.Add(m.Id)) order.Add(m.Id);
        }

        var plan = new SyncPlan
        {
            LobbyId = room.LobbyId,
            ExpectedModHash = room.ModHash,
            Lines = lines.OrderBy(l => (int)l.Action).ToList(),
            Settings = new ModSettingsTarget(entries, order),
        };
        return new SyncPlanResult(plan, SyncPlanProblem.None);
    }

    /// <summary>Turns <paramref name="origin"/>'s copy on and every other installed copy of the id off.</summary>
    private static void UseOnly(List<ModSettingChange> entries, string id, ModOrigin origin, IEnumerable<InstalledMod> copies)
    {
        Set(entries, new ModSettingChange(id, origin, true));
        foreach (ModOrigin other in copies.Select(m => m.Origin).Where(o => o != origin).Distinct())
        {
            Set(entries, new ModSettingChange(id, other, false));
        }
    }

    private static void Set(List<ModSettingChange> entries, ModSettingChange entry)
    {
        entries.RemoveAll(e => e.Id == entry.Id && e.Origin == entry.Origin);
        entries.Add(entry);
    }

    /// <summary>
    /// After the downloads: is every item now the host's version? Steam only serves an item's latest version, which
    /// may differ from the host's (design doc §6.2). <paramref name="installed"/> maps a Workshop id to the
    /// (id, version) manifests found in its folder; a missing key means the item is not installed.
    /// </summary>
    public static IReadOnlyList<DownloadMismatch> CheckDownloads(
        SyncPlan plan, IReadOnlyDictionary<ulong, IReadOnlyList<ManifestInfo>> installed)
    {
        var bad = new List<DownloadMismatch>();
        foreach (SyncLine line in plan.Downloads)
        {
            ulong item = line.WorkshopId ?? 0;
            string? found = installed.TryGetValue(item, out IReadOnlyList<ManifestInfo>? manifests)
                ? manifests.FirstOrDefault(m => m.Id == line.Id)?.Version
                : null;
            if (!string.Equals(found, line.Version, StringComparison.Ordinal))
            {
                bad.Add(new DownloadMismatch(line.Id, item, line.Version, found));
            }
        }
        return bad;
    }

    /// <summary>
    /// The settings that bring back a snapshot. Copies that were not in the snapshot (e.g. downloaded by matching)
    /// are turned off: the game would load a new copy by default. Nothing is unsubscribed or deleted.
    /// </summary>
    public static ModSettingsTarget Revert(ModSettingsSnapshot snapshot, IReadOnlyList<ModSettingChange> now)
    {
        var entries = new List<ModSettingChange>(snapshot.Entries);
        foreach (ModSettingChange e in now)
        {
            if (!snapshot.Entries.Any(s => s.Id == e.Id && s.Origin == e.Origin)) Set(entries, e with { Enabled = false });
        }
        var order = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string id in snapshot.Entries.Select(e => e.Id).Concat(now.Select(e => e.Id)))
        {
            if (seen.Add(id)) order.Add(id);
        }
        return new ModSettingsTarget(entries, order);
    }

    /// <summary>True when the mods loaded after the restart are the ones the room expects (§6.4-5).</summary>
    public static bool LoadedAsExpected(string expectedModHash, string myModHash) =>
        expectedModHash.Length > 0 && string.Equals(expectedModHash, myModHash, StringComparison.OrdinalIgnoreCase);
}
