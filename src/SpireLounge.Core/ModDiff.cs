using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>Where an installed copy of a mod came from (the game's ModSource).</summary>
public enum ModOrigin
{
    /// <summary>The game's mods folder: installed by hand, Steam can't update it.</summary>
    ModsFolder = 0,

    /// <summary>A subscribed Steam Workshop item.</summary>
    Workshop,
}

/// <summary>Whether the game loaded an installed copy (the game's ModLoadState, reduced to what a diff needs).</summary>
public enum InstalledState
{
    /// <summary>Loaded now: it is in this player's handshake.</summary>
    Loaded = 0,

    /// <summary>
    /// On disk and loadable after a restart: turned off in the game's mod settings, the other copy of a mod installed
    /// twice (DisabledDuplicate), or a Workshop item installed while the game was running (AddedAtRuntime).
    /// </summary>
    Off,
}

/// <summary>
/// One copy of a mod on this machine. The same id can be installed twice (mods folder and Workshop);
/// the game loads at most one of them.
/// </summary>
public sealed record InstalledMod(string Id, string Version, ulong? WorkshopId, bool AffectsGameplay, ModOrigin Origin, InstalledState State)
{
    public bool IsLoaded => State == InstalledState.Loaded;

    public ModEntry ToEntry() => new(Id, Version, WorkshopId, AffectsGameplay);
}

/// <summary>What has to happen to one gameplay mod before this player can join a room (design doc §6.2).</summary>
public enum ModChangeKind
{
    /// <summary>Same id and version, loaded. Nothing to do.</summary>
    Match = 0,

    /// <summary>The host's version is installed here but not loaded: turn it on in the mod settings.</summary>
    Enable,

    /// <summary>A gameplay mod only this player has loaded: turn it off (never deleted).</summary>
    Disable,

    /// <summary>Not installed here, and the host's copy is a Workshop item: subscribe and download.</summary>
    Download,

    /// <summary>Installed here in an older (or unorderable) version, and the host's copy is a Workshop item: let Steam update it.</summary>
    Update,

    /// <summary>This player's copy is newer than the host's. Steam can't serve an older version, so only the host can fix it.</summary>
    HostOutdated,

    /// <summary>The host's copy is not from the Workshop (mods folder), so it can't be fetched. Name and version only (§6.5).</summary>
    ManualInstall,
}

/// <summary>One line of the difference table.</summary>
/// <param name="HostVersion">The room's version; null for <see cref="ModChangeKind.Disable"/>.</param>
/// <param name="MyVersion">The version installed here that the change starts from; null when nothing is installed.</param>
/// <param name="WorkshopId">The host's Workshop item (or, for Disable, mine).</param>
public sealed record ModChange(ModChangeKind Kind, string Id, string? HostVersion, string? MyVersion, ulong? WorkshopId)
{
    /// <summary>Something the Lounge can do for the player (and counts in "⟳N").</summary>
    public bool IsFixable => Kind is ModChangeKind.Enable or ModChangeKind.Disable or ModChangeKind.Download or ModChangeKind.Update;

    /// <summary>Something no button can fix (the room shows ✖).</summary>
    public bool IsBlocker => Kind is ModChangeKind.HostOutdated or ModChangeKind.ManualInstall;
}

/// <summary>A non-gameplay mod of the host: shown as "the host's convenience mods", never part of the verdict (§6.6).</summary>
public sealed record HostOtherMod(ModEntry Mod, bool IHaveIt);

/// <summary>The difference between a room's mods and this player's, and what it would take to match.</summary>
public sealed record ModDiffResult
{
    /// <summary>False when the host could not list every gameplay mod: no table, only "same or not" from the hash.</summary>
    public bool ListKnown { get; init; } = true;

    /// <summary>One line per gameplay mod: the room's mods in the host's load order, then the ones only this player has.</summary>
    public IReadOnlyList<ModChange> Gameplay { get; init; } = Array.Empty<ModChange>();

    /// <summary>
    /// Same gameplay mods, different load order. The handshake ignores order, so this is only a
    /// recommendation and the verdict stays ✔; it is only reported when nothing else differs.
    /// </summary>
    public bool OrderDiffers { get; init; }

    public IReadOnlyList<HostOtherMod> HostOtherMods { get; init; } = Array.Empty<HostOtherMod>();

    /// <summary>The N of "⟳N": how many mods the Lounge would turn on, off, download or update.</summary>
    public int ChangeCount => Gameplay.Count(c => c.IsFixable);

    public bool HasBlocker => Gameplay.Any(c => c.IsBlocker);

    /// <summary>The gameplay mod sets are known and equal (order aside).</summary>
    public bool SameGameplayMods => ListKnown && Gameplay.All(c => c.Kind == ModChangeKind.Match);

    public static ModDiffResult Unknown(IReadOnlyList<HostOtherMod> other) => new() { ListKnown = false, HostOtherMods = other };
}

/// <summary>
/// Compares a room's published mod list with the mods on this machine, locally and without connecting
/// (design doc §6.2). Pure: the game layer supplies <see cref="InstalledMod"/>s from the game's ModManager.
/// </summary>
public static class ModDiff
{
    public static ModDiffResult Compute(RoomInfo room, IReadOnlyList<InstalledMod> mine)
    {
        IReadOnlyList<HostOtherMod> other = OtherMods(room.Mods, mine);
        if (!room.ModListComplete) return ModDiffResult.Unknown(other);

        // Decoding keeps the first entry of an id; do the same here so a hostile list can't count twice.
        var hostGameplay = new List<ModEntry>();
        var hostIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (ModEntry m in room.Mods)
        {
            if (m.AffectsGameplay && hostIds.Add(m.Id)) hostGameplay.Add(m);
        }

        ILookup<string, InstalledMod> copies = mine.ToLookup(m => m.Id, StringComparer.Ordinal);
        var lines = new List<ModChange>(hostGameplay.Count);
        foreach (ModEntry host in hostGameplay) lines.Add(Classify(host, copies[host.Id].ToList()));

        var seenExtra = new HashSet<string>(StringComparer.Ordinal);
        foreach (InstalledMod m in mine)
        {
            if (!m.IsLoaded || !m.AffectsGameplay || hostIds.Contains(m.Id) || !seenExtra.Add(m.Id)) continue;
            lines.Add(new ModChange(ModChangeKind.Disable, m.Id, null, m.Version, m.WorkshopId));
        }

        bool orderDiffers = false;
        if (lines.All(c => c.Kind == ModChangeKind.Match))
        {
            IEnumerable<string> myOrder = mine.Where(m => m.IsLoaded && m.AffectsGameplay).Select(m => m.Id).Distinct(StringComparer.Ordinal);
            orderDiffers = !hostGameplay.Select(m => m.Id).SequenceEqual(myOrder, StringComparer.Ordinal);
        }

        return new ModDiffResult { Gameplay = lines, OrderDiffers = orderDiffers, HostOtherMods = other };
    }

    private static ModChange Classify(ModEntry host, List<InstalledMod> copies)
    {
        InstalledMod? loaded = copies.FirstOrDefault(c => c.IsLoaded);
        if (loaded != null && Same(loaded.Version, host.Version))
        {
            return new ModChange(ModChangeKind.Match, host.Id, host.Version, loaded.Version, host.WorkshopId);
        }

        InstalledMod? offButRight = copies.FirstOrDefault(c => !c.IsLoaded && Same(c.Version, host.Version));
        if (offButRight != null)
        {
            return new ModChange(ModChangeKind.Enable, host.Id, host.Version, offButRight.Version, host.WorkshopId);
        }

        // The copy whose version matters: the one the game loads, else the one tied to the host's Workshop item, else any.
        InstalledMod? mineNow = loaded
            ?? copies.FirstOrDefault(c => host.WorkshopId != null && c.WorkshopId == host.WorkshopId)
            ?? copies.FirstOrDefault();

        if (host.WorkshopId == null)
        {
            return new ModChange(ModChangeKind.ManualInstall, host.Id, host.Version, mineNow?.Version, null);
        }
        if (mineNow == null)
        {
            return new ModChange(ModChangeKind.Download, host.Id, host.Version, null, host.WorkshopId);
        }

        // Steam only ever serves the latest version. If mine is newer, downloading can't bring the host's back.
        int? order = ModVersion.Compare(mineNow.Version, host.Version);
        ModChangeKind kind = order > 0 ? ModChangeKind.HostOutdated : ModChangeKind.Update;
        return new ModChange(kind, host.Id, host.Version, mineNow.Version, host.WorkshopId);
    }

    private static IReadOnlyList<HostOtherMod> OtherMods(IReadOnlyList<ModEntry> roomMods, IReadOnlyList<InstalledMod> mine) =>
        roomMods
            .Where(m => !m.AffectsGameplay)
            .Select(m => new HostOtherMod(m, mine.Any(x => x.IsLoaded && x.Id == m.Id && Same(x.Version, m.Version))))
            .ToList();

    /// <summary>The handshake compares "{id}-{version}" strings, so the same version means the same string.</summary>
    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.Ordinal);
}
