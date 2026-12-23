using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>How the game treated a copy of a mod at this launch (<c>ModLoadState</c>).</summary>
public enum ModRunState
{
    Loaded = 0,

    /// <summary>Turned off in the game's mod settings.</summary>
    OffInSettings,

    /// <summary>The other copy of the same id loaded (the game keeps the higher version).</summary>
    Duplicate,

    /// <summary>Installed while the game was running; can load only after a restart.</summary>
    AddedAtRuntime,

    /// <summary>The game tried and failed (missing dependency, too new for the game, broken DLL …).</summary>
    Failed,

    /// <summary>Not tried (no state yet).</summary>
    NotLoaded,
}

/// <summary>One copy of one mod, as the game found it.</summary>
public sealed record ModListItem(
    string Id, string Name, string Version, ModOrigin Origin, bool AffectsGameplay, ModRunState State, bool EnabledInSettings);

/// <summary>The line of text a row shows next to its tickbox.</summary>
public enum ModItemStatus
{
    On = 0,
    Off,
    TurnsOnAfterRestart,
    TurnsOffAfterRestart,

    /// <summary>Wanted on, but the game could not load it.</summary>
    Failed,

    /// <summary>The Lounge itself: the checklist can't turn it off (the game's own mods screen can).</summary>
    Locked,
}

/// <summary>
/// The "my mods" checklist, pure part (M3): which mods are on, what the player ticked, what that means after a
/// restart, and the settings changes to write. The UI (<c>UI/ModChecklist</c>) only draws it.
/// <para>
/// One row per mod (#170): a mod installed twice (mods folder and Workshop) shows the copy the game loaded, and
/// <see cref="Row.AlsoIn"/> says where the other one is. A tick is about the mod, not the copy: off turns every copy
/// off (else the other one would load at the next start), on turns on the copy the row shows.
/// </para>
/// </summary>
public sealed class ModChecklistModel
{
    public sealed class Row
    {
        private readonly IReadOnlyList<ModListItem> _copies;

        internal Row(ModListItem item, IReadOnlyList<ModListItem> copies, bool locked, bool readOnly)
        {
            Item = item;
            _copies = copies;
            Locked = locked;
            ReadOnly = readOnly;
            Wanted = Before;
        }

        /// <summary>The copy shown: the one the game loaded, else the one that would load.</summary>
        public ModListItem Item { get; }

        /// <summary>Where another copy of the same mod is; null when this is the only one.</summary>
        public ModOrigin? AlsoIn
        {
            get
            {
                List<ModListItem> others = _copies.Where(c => !ReferenceEquals(c, Item)).ToList();
                return others.Count == 0 ? null : (others.Find(c => c.Origin != Item.Origin) ?? others[0]).Origin;
            }
        }

        public bool Locked { get; }
        internal bool ReadOnly { get; }
        public bool Wanted { get; internal set; }

        /// <summary>The mod is on in the settings: some copy of it is.</summary>
        private bool Enabled => _copies.Any(c => c.EnabledInSettings);

        /// <summary>The tick before the player touched it. A read-only list says what is loaded.</summary>
        internal bool Before => ReadOnly ? Item.State == ModRunState.Loaded : Locked || Enabled;

        internal IEnumerable<ModSettingChange> Changes()
        {
            if (Locked || Wanted == Enabled) return Array.Empty<ModSettingChange>();
            return Wanted
                ? new[] { new ModSettingChange(Item.Id, Item.Origin, true) }
                : _copies.Where(c => c.EnabledInSettings).Select(c => new ModSettingChange(c.Id, c.Origin, false)).Distinct();
        }
    }

    private readonly List<Row> _rows;

    /// <summary>Only shows what is loaded.</summary>
    public bool ReadOnly { get; }

    /// <param name="items">Every copy the game found, in the game's order.</param>
    /// <param name="selfId">The Lounge's own id: its row can't be unticked here.</param>
    /// <param name="readOnly">Only shows what is loaded; no row can be ticked (a lobby that continues a saved run).</param>
    public ModChecklistModel(IEnumerable<ModListItem> items, string selfId, bool readOnly = false)
    {
        ReadOnly = readOnly;
        List<ModListItem> all = items.ToList();
        ILookup<string, ModListItem> copies = all.ToLookup(i => i.Id, StringComparer.Ordinal);
        Dictionary<string, ModListItem> shown = copies.ToDictionary(g => g.Key, Shown, StringComparer.Ordinal);
        _rows = all.Where(i => ReferenceEquals(shown[i.Id], i))
            .Select(i => new Row(i, copies[i.Id].ToList(), readOnly || i.Id == selfId, readOnly))
            .ToList();
    }

    /// <summary>
    /// The copy that stands for the mod: the loaded one; with none loaded, the one that would load — on in the settings,
    /// not the one the game passed over, then the game's own rule (<c>ModManager.RemoveDisabledMods</c>): the higher
    /// version, the mods folder when they are the same or can't be told.
    /// </summary>
    private static ModListItem Shown(IEnumerable<ModListItem> copies)
    {
        ModListItem? best = null;
        foreach (ModListItem c in copies)
            if (best == null || Before(c, best)) best = c;
        return best!;

        static bool Before(ModListItem a, ModListItem b)
        {
            if ((a.State == ModRunState.Loaded) != (b.State == ModRunState.Loaded)) return a.State == ModRunState.Loaded;
            if (a.EnabledInSettings != b.EnabledInSettings) return a.EnabledInSettings;
            if ((a.State == ModRunState.Duplicate) != (b.State == ModRunState.Duplicate)) return b.State == ModRunState.Duplicate;
            int order = ModVersion.Compare(a.Version, b.Version) ?? 0;
            return order != 0 ? order > 0 : a.Origin == ModOrigin.ModsFolder && b.Origin != ModOrigin.ModsFolder;
        }
    }

    public IReadOnlyList<Row> Rows => _rows;

    /// <summary>How many mods are loaded now.</summary>
    public int LoadedCount => _rows.Count(r => r.Item.State == ModRunState.Loaded);

    /// <summary>Sets what the player wants for row <paramref name="index"/>. False when the row is locked.</summary>
    public bool Set(int index, bool wanted)
    {
        if (index < 0 || index >= _rows.Count) return false;
        Row r = _rows[index];
        if (r.Locked) return false;
        r.Wanted = wanted;
        return true;
    }

    /// <summary>Back to what the settings say now.</summary>
    public void Reset()
    {
        foreach (Row r in _rows) r.Wanted = r.Before;
    }

    public static ModItemStatus StatusOf(Row r)
    {
        if (r.ReadOnly)
        {
            return r.Item.State switch
            {
                ModRunState.Loaded => ModItemStatus.On,
                ModRunState.Failed => ModItemStatus.Failed,
                _ => ModItemStatus.Off,
            };
        }
        if (r.Locked) return ModItemStatus.Locked;
        if (!r.Wanted) return r.Item.State == ModRunState.Loaded ? ModItemStatus.TurnsOffAfterRestart : ModItemStatus.Off;
        return r.Item.State switch
        {
            ModRunState.Loaded => ModItemStatus.On,
            ModRunState.Failed => ModItemStatus.Failed,
            _ => ModItemStatus.TurnsOnAfterRestart,
        };
    }

    /// <summary>Settings rows to write: every copy whose on / off has to change for what the player wants.</summary>
    public IReadOnlyList<ModSettingChange> Changes => _rows.SelectMany(r => r.Changes()).ToList();

    /// <summary>
    /// True when a restart would change what is loaded: a tick changed, or the settings already differ from this
    /// launch (changed in the game's own mods screen without a restart).
    /// </summary>
    public bool NeedsRestart => Pending.Count > 0;

    /// <summary>Rows that will change at the restart, for the confirmation text.</summary>
    public IReadOnlyList<Row> Pending =>
        _rows.Where(r => StatusOf(r) is ModItemStatus.TurnsOnAfterRestart or ModItemStatus.TurnsOffAfterRestart).ToList();

    /// <summary>True when a gameplay mod would change: rooms the player can join change too.</summary>
    public bool GameplayChanges => Pending.Any(r => r.Item.AffectsGameplay);
}
