using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Saves;
using SpireLounge.Core;

namespace SpireLounge.Game;

/// <summary>
/// Save protection (design doc §7.3): copies of the player's saves before the Lounge changes the mod setup, in
/// <c>mod_configs/SpireLounge/backups/&lt;yyyyMMdd-HHmmss&gt;/</c> (game user folder). Only copies: the game's files
/// are never moved or deleted. Each backup holds the files under their paths relative to the account folder
/// (<c>steam/&lt;id&gt;/</c>) plus <c>backup.json</c>. The newest <see cref="SaveBackupPlan.Keep"/> are kept, and
/// the one from the very first modded launch always.
/// </summary>
internal static class SaveBackup
{
    public static string BackupsDir => Path.Combine(OS.GetUserDataDir(), "mod_configs", "SpireLounge", "backups");

    /// <summary>The account's save folder, e.g. <c>…/SlayTheSpire2/steam/7656…</c>.</summary>
    public static string AccountDir =>
        ProjectSettings.GlobalizePath(UserDataPathProvider.GetAccountScopedBasePath(null));

    /// <summary>
    /// Copies the saves now. Returns the backup, or null when it failed (logged) or there was nothing to copy.
    /// <paramref name="reason"/> is a short tag stored with it ("mod-toggle", "match-mods", …).
    /// </summary>
    public static SaveBackupManifest? Create(string reason)
    {
        try
        {
            string account = AccountDir;
            if (!Directory.Exists(account))
            {
                LoungeLog.Warn("save backup skipped: no save folder at " + account);
                return null;
            }
            Directory.CreateDirectory(BackupsDir);
            var existing = new HashSet<string>(Directory.GetDirectories(BackupsDir).Select(Path.GetFileName).OfType<string>(), StringComparer.Ordinal);
            DateTimeOffset now = DateTimeOffset.UtcNow;
            string id = SaveBackupPlan.FolderName(now, existing);
            string dir = Path.Combine(BackupsDir, id);

            var copied = new List<string>();
            foreach (string rel in SaveBackupPlan.Candidates())
            {
                string from = Path.Combine(account, rel);
                if (!File.Exists(from)) continue;
                string to = Path.Combine(dir, "files", rel);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(from, to, overwrite: false);
                copied.Add(rel);
            }
            if (copied.Count == 0)
            {
                LoungeLog.Info("save backup skipped: no save files yet");
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
                return null;
            }

            var manifest = new SaveBackupManifest
            {
                Id = id,
                Reason = reason,
                CreatedUtc = now,
                Account = Path.GetFileName(account.TrimEnd('/', '\\')),
                Files = copied,
            };
            File.WriteAllText(Path.Combine(dir, "backup.json"), SaveBackupManifest.Serialize(manifest));
            LoungeLog.Info($"saves backed up ({reason}): {copied.Count} files in {dir}");
            Prune();
            return manifest;
        }
        catch (Exception e)
        {
            LoungeLog.Error($"save backup ({reason}) failed: {e}");
            return null;
        }
    }

    /// <summary>All readable backups of the current account.</summary>
    public static List<SaveBackupManifest> List()
    {
        var list = new List<SaveBackupManifest>();
        try
        {
            if (!Directory.Exists(BackupsDir)) return list;
            string account = Path.GetFileName(AccountDir.TrimEnd('/', '\\'));
            foreach (string dir in Directory.GetDirectories(BackupsDir))
            {
                string file = Path.Combine(dir, "backup.json");
                if (!File.Exists(file)) continue;
                SaveBackupManifest? m = SaveBackupManifest.Parse(File.ReadAllText(file));
                if (m != null && m.Id == Path.GetFileName(dir) && m.Account == account) list.Add(m);
            }
        }
        catch (Exception e)
        {
            LoungeLog.Warn("could not list save backups: " + e.Message);
        }
        return list;
    }

    /// <summary>The copied file <paramref name="relativePath"/> of backup <paramref name="id"/>.</summary>
    public static string FileOf(string id, string relativePath) => Path.Combine(BackupsDir, id, "files", relativePath);

    private static void Prune()
    {
        foreach (string id in SaveBackupPlan.Prune(List()))
        {
            try
            {
                Directory.Delete(Path.Combine(BackupsDir, id), recursive: true);
                LoungeLog.Info("old save backup removed: " + id);
            }
            catch (Exception e)
            {
                LoungeLog.Warn($"could not remove old save backup {id}: {e.Message}");
            }
        }
    }
}
