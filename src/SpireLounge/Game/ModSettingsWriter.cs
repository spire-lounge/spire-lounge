using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Saves;
using SpireLounge.Core;

namespace SpireLounge.Game;

/// <summary>
/// Writes mod on/off and load order into the game's own settings (<c>settings.save</c> → <c>mod_settings</c>,
/// design doc §4.4, §6.4-3), through the game's settings object and save function, the same way the game's mods
/// screen does (<c>NModMenuRow.OnTickboxToggled</c> → <c>SaveManager.SaveSettings</c> on quit). Never by editing the
/// file: the game keeps the settings in memory and writes them again when it quits, which would undo a file edit.
/// <para>
/// The game's mods warning (<c>mods_enabled</c>, "PlayerAgreedToModLoading") is never set here. The Lounge only runs
/// after the player agreed — until then the game loads no mod at all — so it is already true whenever this runs;
/// if not, <see cref="Apply"/> refuses.
/// </para>
/// Changes load at the next launch (mods can't load while the game runs: <c>AddedAtRuntime</c>), so callers close the game
/// with <see cref="QuitToRestart"/> next.
/// </summary>
internal static class ModSettingsWriter
{
    /// <summary>
    /// Sets each copy in <paramref name="changes"/> on or off (a copy not in the settings yet gets a row) and, when
    /// <paramref name="order"/> is given, moves those ids to the front of the load order. Saves the settings.
    /// True when the settings were written (also when nothing had to change).
    /// </summary>
    public static bool Apply(IEnumerable<ModSettingChange> changes, IReadOnlyList<string>? order = null)
    {
        try
        {
            SettingsSave settings = SaveManager.Instance.SettingsSave;
            if (settings.ModSettings is not { PlayerAgreedToModLoading: true } modSettings)
            {
                LoungeLog.Warn("mod settings not written: the game's mods warning has not been accepted");
                return false;
            }
            List<ModSettingChange> list = changes.ToList();
            ModSettingsResult result = ModSettingsPlan.Apply(Read(modSettings), list, order);
            if (!result.Changed)
            {
                LoungeLog.Info("mod settings: nothing to change");
                return true;
            }
            modSettings.ModList = result.Rows.Select(r => new SettingsSaveMod { Id = r.Id, Source = ToSource(r.Origin), IsEnabled = r.Enabled }).ToList();
            SaveManager.Instance.SaveSettings();
            LoungeLog.Info("mod settings written: " + string.Join(", ", list.Select(c => $"{c.Id}/{c.Origin}={(c.Enabled ? "on" : "off")}"))
                + (order is { Count: > 0 } ? $"; order {string.Join(" ", order)}" : ""));
            return true;
        }
        catch (Exception e)
        {
            LoungeLog.Error("could not write mod settings: " + e);
            return false;
        }
    }

    /// <summary>The rows as the game has them now, in order.</summary>
    public static List<ModSettingRow> CurrentRows()
    {
        ModSettings? s = SaveManager.Instance.SettingsSave.ModSettings;
        return s == null ? new List<ModSettingRow>() : Read(s);
    }

    /// <summary>Every copy of every mod the game found at startup, for the checklist (failed ones too).</summary>
    public static List<ModListItem> Items()
    {
        ModSettings? s = SaveManager.Instance.SettingsSave.ModSettings;
        var items = new List<ModListItem>();
        foreach (Mod m in ModManager.Mods)
        {
            if (m.manifest?.id is not { } id) continue;
            bool enabled = !(s?.IsModDisabled(id, m.modSource) ?? false);
            items.Add(new ModListItem(
                id,
                string.IsNullOrWhiteSpace(m.manifest.name) ? id : m.manifest.name!,
                m.manifest.version ?? "",
                ToOrigin(m.modSource),
                m.manifest.affectsGameplay,
                m.state switch
                {
                    ModLoadState.Loaded => ModRunState.Loaded,
                    ModLoadState.Disabled => ModRunState.OffInSettings,
                    ModLoadState.DisabledDuplicate => ModRunState.Duplicate,
                    ModLoadState.AddedAtRuntime => ModRunState.AddedAtRuntime,
                    ModLoadState.Failed => ModRunState.Failed,
                    _ => ModRunState.NotLoaded,
                },
                enabled));
        }
        return items;
    }

    public static ModSource ToSource(ModOrigin origin) => origin == ModOrigin.Workshop ? ModSource.SteamWorkshop : ModSource.ModsDirectory;

    public static ModOrigin ToOrigin(ModSource source) => source == ModSource.SteamWorkshop ? ModOrigin.Workshop : ModOrigin.ModsFolder;

    private static List<ModSettingRow> Read(ModSettings s) =>
        (s.ModList ?? new List<SettingsSaveMod>()).Select(m => new ModSettingRow(m.Id, ToOrigin(m.Source), m.IsEnabled)).ToList();
}
