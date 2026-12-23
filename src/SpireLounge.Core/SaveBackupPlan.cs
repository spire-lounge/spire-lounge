using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace SpireLounge.Core;

/// <summary>What one backup folder holds (<c>backup.json</c> next to the copied files).</summary>
public sealed record SaveBackupManifest
{
    public required string Id { get; init; }
    public required string Reason { get; init; }
    public DateTimeOffset CreatedUtc { get; init; }
    public string Account { get; init; } = "";

    /// <summary>Paths relative to the account's save folder (<c>user://steam/&lt;id&gt;/</c>), "/" separated.</summary>
    public IReadOnlyList<string> Files { get; init; } = Array.Empty<string>();

    public static string Serialize(SaveBackupManifest m) => JsonSerializer.Serialize(m, new JsonSerializerOptions { WriteIndented = true });

    public static SaveBackupManifest? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            SaveBackupManifest? m = JsonSerializer.Deserialize<SaveBackupManifest>(text);
            return m == null || string.IsNullOrEmpty(m.Id) ? null : m with { Files = m.Files ?? Array.Empty<string>() };
        }
        catch (Exception)
        {
            return null;
        }
    }
}

/// <summary>One file to put back: copy <see cref="From"/> (in the backup) to <see cref="To"/> (live).</summary>
public sealed record SaveRestoreStep(string From, string To);

/// <summary>
/// Save protection (design doc §7.3), pure part: which files a backup copies, how backup folders are named and
/// pruned, and what to restore when the cloud sync deleted the modded copies (<c>Game/SaveGuard</c> tells how that happens).
/// The save layout (game v0.111.1): <c>settings.save</c>, <c>profile.save</c>, <c>profileN/saves/*.save</c> under the
/// account folder, and the same under <c>modded/</c> for modded play (<c>UserDataPathProvider</c>).
/// </summary>
public static class SaveBackupPlan
{
    public const string ModdedDir = "modded/";

    /// <summary>Backups made when the Lounge is in the very first modded launch: never pruned.</summary>
    public const string FirstModdedLaunchReason = "first-modded-launch";

    /// <summary>How many other backups to keep.</summary>
    public const int Keep = 20;

    public const int ProfileSlots = 3;

    private static readonly string[] ProfileFiles = { "progress.save", "prefs.save", "current_run.save", "current_run_mp.save" };

    /// <summary>
    /// Every file a backup copies when it exists: settings, profiles, progress, prefs and runs in progress, vanilla
    /// and modded, each with the game's ".backup" twin. Run history is left out (it is only ever added to).
    /// </summary>
    public static IReadOnlyList<string> Candidates()
    {
        var list = new List<string> { "settings.save", "settings.save.backup" };
        foreach (string prefix in new[] { "", ModdedDir })
        {
            list.Add(prefix + "profile.save");
            list.Add(prefix + "profile.save.backup");
            for (int i = 1; i <= ProfileSlots; i++)
            {
                foreach (string f in ProfileFiles)
                {
                    list.Add($"{prefix}profile{i}/saves/{f}");
                    list.Add($"{prefix}profile{i}/saves/{f}.backup");
                }
            }
        }
        return list;
    }

    /// <summary>A sortable folder name for <paramref name="now"/>: "20261215-173012", "-2", "-3" … if taken.</summary>
    public static string FolderName(DateTimeOffset now, ICollection<string> existing)
    {
        string baseName = now.UtcDateTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string name = baseName;
        for (int n = 2; existing.Contains(name); n++) name = baseName + "-" + n.ToString(CultureInfo.InvariantCulture);
        return name;
    }

    /// <summary>Backups to delete: all but the newest <paramref name="keep"/>, never a first-modded-launch backup.</summary>
    public static IReadOnlyList<string> Prune(IEnumerable<SaveBackupManifest> backups, int keep = Keep) =>
        backups
            .Where(b => b.Reason != FirstModdedLaunchReason)
            .OrderByDescending(b => b.CreatedUtc)
            .ThenByDescending(b => b.Id, StringComparer.Ordinal)
            .Skip(Math.Max(0, keep))
            .Select(b => b.Id)
            .ToList();

    /// <summary>
    /// Modded files that matter enough to offer a restore when they are missing: the account profile and each
    /// slot's progress and prefs. Runs in progress are not restored automatically (an old run would come back after
    /// a finished one); they stay in the backup. <paramref name="slot"/> limits it to the profile slot in use.
    /// </summary>
    public static IReadOnlyList<string> RestoreTargets(int? slot = null)
    {
        var list = new List<string> { ModdedDir + "profile.save" };
        for (int i = 1; i <= ProfileSlots; i++)
        {
            if (slot is { } only && only != i) continue;
            list.Add($"{ModdedDir}profile{i}/saves/progress.save");
            list.Add($"{ModdedDir}profile{i}/saves/prefs.save");
        }
        return list;
    }

    /// <summary>
    /// What to put back from <paramref name="backup"/>: each missing modded target, from the backup's modded copy if
    /// it has one, else from its vanilla copy (what the game's own first-time copy would have used). Nothing that
    /// exists is overwritten. Empty when the backup has nothing for the missing files.
    /// </summary>
    public static IReadOnlyList<SaveRestoreStep> Restore(SaveBackupManifest backup, Func<string, bool> liveExists, int? slot = null)
    {
        var have = new HashSet<string>(backup.Files, StringComparer.Ordinal);
        var steps = new List<SaveRestoreStep>();
        foreach (string target in RestoreTargets(slot))
        {
            if (liveExists(target)) continue;
            if (have.Contains(target)) steps.Add(new SaveRestoreStep(target, target));
            else if (have.Contains(Vanilla(target))) steps.Add(new SaveRestoreStep(Vanilla(target), target));
        }
        return steps;
    }

    /// <summary>
    /// Whether to ask: something worth restoring is missing (the profile or a slot's progress — prefs alone is not
    /// worth a question) and the newest backup that can fill it. Backups are tried newest first.
    /// </summary>
    public static (SaveBackupManifest Backup, IReadOnlyList<SaveRestoreStep> Steps)? FindRestore(IEnumerable<SaveBackupManifest> backups, Func<string, bool> liveExists, int? slot = null)
    {
        foreach (SaveBackupManifest b in backups.OrderByDescending(b => b.CreatedUtc).ThenByDescending(b => b.Id, StringComparer.Ordinal))
        {
            IReadOnlyList<SaveRestoreStep> steps = Restore(b, liveExists, slot);
            if (steps.Any(s => !s.To.EndsWith("prefs.save", StringComparison.Ordinal))) return (b, steps);
        }
        return null;
    }

    private static string Vanilla(string moddedPath) =>
        moddedPath.StartsWith(ModdedDir, StringComparison.Ordinal) ? moddedPath.Substring(ModdedDir.Length) : moddedPath;
}
