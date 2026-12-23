using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SpireLounge.Core;
using SpireLounge.Game;
using SpireLounge.Localization;

namespace SpireLounge.UI;

/// <summary>
/// "Apply and Quit" for a <see cref="ModChecklist"/>: ask, back up the saves (§7.3), write the mod settings,
/// close the game (§6.4-3·4; the player starts it again, #155). Any window that shows a checklist (the Lounge's My Mods, #15's hosting settings) calls this;
/// <paramref name="notes"/> makes the things for the next start (e.g. #15's "reopen-room"), once the player said yes (they expire); <paramref name="warning"/> is one more
/// line for the question (the hosting settings: "the room closes"), <paramref name="again"/> replaces
/// "start again from Steam" (the hosting settings: "… → room reopens"); our own text, not other players'.
/// </summary>
internal static class ModChangeFlow
{
    public static async Task ApplyAndQuitAsync(ModChecklistModel model, Func<IReadOnlyList<AfterRestartNote>>? notes = null, string reason = "mod-toggle",
        string? warning = null, string? again = null)
    {
        if (QuitToRestart.Quitting) return;
        if (!model.NeedsRestart)
        {
            UiKit.Popup(LoungeText.Get("MODS.title"), LoungeText.Get("MODS.noChanges"));
            return;
        }

        if (await LoungeDialogs.ConfirmAsync(LoungeText.Get("MODS.confirm.title"), ConfirmText(model, warning, again),
                LoungeText.Get("MODS.confirm.yes"), LoungeText.Get("MODS.confirm.no")) != true)
        {
            return;
        }

        SaveBackup.Create(reason);
        IReadOnlyList<ModSettingChange> changes = model.Changes;
        if (changes.Count > 0 && !ModSettingsWriter.Apply(changes))
        {
            UiKit.Popup(LoungeText.Get("MODS.title"), LoungeText.Get("MODS.writeFailed"));
            return;
        }
        if (!await QuitToRestart.Quit(null, notes?.Invoke(), reason))
        {
            UiKit.Popup(LoungeText.Get("RESTART.failed.title"), LoungeText.Get("RESTART.failed"));
        }
    }

    private static string ConfirmText(ModChecklistModel model, string? warning, string? again)
    {
        var lines = new List<string>();
        string Names(IEnumerable<ModChecklistModel.Row> rows) =>
            LoungeText.EscapeBbcode(string.Join(", ", rows.Select(r => r.Item.Name)));
        List<ModChecklistModel.Row> on = model.Pending.Where(r => r.Wanted).ToList();
        List<ModChecklistModel.Row> off = model.Pending.Where(r => !r.Wanted).ToList();
        if (on.Count > 0) lines.Add(LoungeText.Format("MODS.confirm.on", ("list", Names(on))));
        if (off.Count > 0) lines.Add(LoungeText.Format("MODS.confirm.off", ("list", Names(off))));
        if (model.GameplayChanges) lines.Add(LoungeText.Get("MODS.confirm.gameplay"));
        lines.Add("");
        if (warning is { Length: > 0 }) lines.Add(warning);
        lines.Add(LoungeText.Get("MODS.confirm.footer"));
        lines.Add(again ?? LoungeText.Get("MODS.confirm.again"));
        return string.Join("\n", lines);
    }
}
