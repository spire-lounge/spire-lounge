using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Platform.Steam;
using MegaCrit.Sts2.Core.Saves;
using SpireLounge.Core;
using SpireLounge.Localization;
using SpireLounge.UI;

namespace SpireLounge.Game;

/// <summary>
/// The cloud-deletion guard (design doc §7.3). On the first modded launch the game copies the
/// vanilla saves to <c>modded/</c> but only locally; the Steam Cloud sync that follows finds no cloud copy and
/// deletes them (seen on two accounts). The Lounge:
/// <list type="number">
/// <item>backs up the vanilla saves when it finds itself in the first modded launch (before the game copies);</item>
/// <item>after a launch where the loss can happen (that one, or the first one after the Lounge closed the game, or one where the game
/// copied saves), checks the current profile's modded files at the main menu and, if a backup can fill what is
/// missing, asks whether to restore;</item>
/// <item>restores through the game's own save store (local file + Steam Cloud, <c>CloudSaveStore</c>), so the next
/// sync keeps the files, then closes the game without letting the game write its empty in-memory progress over them.</item>
/// </list>
/// "Don't Restore" is remembered per backup.
/// </summary>
internal static class SaveGuard
{
    private static bool _firstModdedLaunch;
    private static TaskCompletionSource? _started;
    private static readonly TaskCompletionSource Done = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static string DeclinedFile => Path.Combine(OS.GetUserDataDir(), "mod_configs", "SpireLounge", "save_guard.json");

    /// <summary>At mod load (inside the game's mod loading, before its first-time save copy and the cloud sync).</summary>
    public static void OnModInit()
    {
        try
        {
            string account = SaveBackup.AccountDir;
            if (Directory.Exists(Path.Combine(account, "modded")) || !File.Exists(Path.Combine(account, "profile.save"))) return;
            _firstModdedLaunch = true;
            LoungeLog.Info("first modded launch: backing up the vanilla saves before the game copies them");
            SaveBackup.Create(SaveBackupPlan.FirstModdedLaunchReason);
        }
        catch (Exception e)
        {
            LoungeLog.Warn("first-launch save check failed: " + e.Message);
        }
    }

    /// <summary>Checks the saves at the first main menu of this launch.</summary>
    public static void WatchMainMenu()
    {
        _started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        MainMenuWatch.OnFirstMainMenu(OnMainMenu);
    }

    /// <summary>
    /// Completes when the saves are checked and the restore question, if there is one, is answered (#155). Whatever else
    /// asks or opens something at startup waits for this: the game shows one popup at a time and drops the next, and a
    /// normal quit before the answer writes over the missing progress.
    /// </summary>
    public static async Task SettledAsync()
    {
        if (_started == null) return;
        // The check starts a second after the main menu; one that never starts must not hold everything up.
        if (await Task.WhenAny(_started.Task, Task.Delay(TimeSpan.FromSeconds(15))) != _started.Task) return;
        await Done.Task;
    }

    private static void OnMainMenu()
    {
        _started!.TrySetResult();
        bool asking = false;
        try
        {
            asking = Check();
        }
        finally
        {
            if (!asking) Done.TrySetResult();
        }
    }

    /// <summary>True when a question is on its way (<see cref="Done"/> follows its answer).</summary>
    private static bool Check()
    {
        bool risky = _firstModdedLaunch || AfterRestartStore.Startup != null || ModManager.UnmoddedSavesWereCopied;
        if (!risky || !ModManager.IsRunningModded() || !SaveManager.Instance.IsProfileInitialized) return false;

        string account = SaveBackup.AccountDir;
        int slot = SaveManager.Instance.CurrentProfileId;
        HashSet<string> declined = Declined();
        var found = SaveBackupPlan.FindRestore(
            SaveBackup.List().Where(b => !declined.Contains(b.Id)),
            rel => File.Exists(Path.Combine(account, rel)),
            slot);
        if (found is not { } f)
        {
            LoungeLog.Info($"save check: modded saves of profile {slot} are in place");
            return false;
        }
        LoungeLog.Warn($"save check: modded files missing ({string.Join(", ", f.Steps.Select(s => s.To))}); backup {f.Backup.Id} can restore them");
        LoungeTasks.Run(AskAndSettleAsync(f.Backup, f.Steps), "save restore question");
        return true;
    }

    private static async Task AskAndSettleAsync(SaveBackupManifest backup, IReadOnlyList<SaveRestoreStep> steps)
    {
        try
        {
            await AskAsync(backup, steps);
        }
        finally
        {
            Done.TrySetResult();
        }
    }

    private static async Task AskAsync(SaveBackupManifest backup, IReadOnlyList<SaveRestoreStep> steps)
    {
        string time = backup.CreatedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
        bool? yes = await LoungeDialogs.AskWhenFreeAsync(
            LoungeText.Get("SAVE.restore.title"),
            LoungeText.Format("SAVE.restore.body", ("time", time)),
            LoungeText.Get("SAVE.restore.yes"),
            LoungeText.Get("SAVE.restore.no"));
        if (yes == null)
        {
            LoungeLog.Warn("save restore: the question could not be shown; asked again at the next risky start");
            return;
        }
        if (yes == false)
        {
            LoungeLog.Info($"save restore declined for backup {backup.Id}");
            Decline(backup.Id);
            return;
        }
        if (!Restore(backup, steps))
        {
            UiKit.Popup(LoungeText.Get("SAVE.restore.title"), LoungeText.Get("SAVE.restore.failed"));
            return;
        }
        if (!await QuitToRestart.QuitWithoutSaving("save-restore"))
        {
            UiKit.Popup(LoungeText.Get("RESTART.failed.title"), LoungeText.Get("RESTART.failed"));
        }
    }

    private static bool Restore(SaveBackupManifest backup, IReadOnlyList<SaveRestoreStep> steps)
    {
        try
        {
            string basePath = UserDataPathProvider.GetAccountScopedBasePath(null);
            var local = new GodotFileIo(basePath);
            ISaveStore store = SteamInitializer.Initialized ? new CloudSaveStore(local, new SteamRemoteSaveStore()) : local;
            string account = SaveBackup.AccountDir;
            foreach (SaveRestoreStep step in steps)
            {
                byte[] bytes = File.ReadAllBytes(SaveBackup.FileOf(backup.Id, step.From));
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(account, step.To))!);
                store.WriteFile(step.To, bytes);
                LoungeLog.Info($"restored {step.To} from backup {backup.Id} ({step.From}, {bytes.Length} bytes)");
            }
            return true;
        }
        catch (Exception e)
        {
            LoungeLog.Error("save restore failed: " + e);
            return false;
        }
    }

    private static HashSet<string> Declined()
    {
        try
        {
            if (File.Exists(DeclinedFile)) return JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(DeclinedFile)) ?? new HashSet<string>();
        }
        catch (Exception e)
        {
            LoungeLog.Warn("could not read save_guard.json: " + e.Message);
        }
        return new HashSet<string>();
    }

    private static void Decline(string backupId)
    {
        try
        {
            HashSet<string> set = Declined();
            set.Add(backupId);
            Directory.CreateDirectory(Path.GetDirectoryName(DeclinedFile)!);
            File.WriteAllText(DeclinedFile, JsonSerializer.Serialize(set));
        }
        catch (Exception e)
        {
            LoungeLog.Warn("could not write save_guard.json: " + e.Message);
        }
    }
}
