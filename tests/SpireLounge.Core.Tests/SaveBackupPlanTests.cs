using System;
using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

public class SaveBackupPlanTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 17, 30, 12, TimeSpan.Zero);

    private static SaveBackupManifest Backup(string id, DateTimeOffset at, string reason = "mod-toggle", params string[] files) => new()
    {
        Id = id,
        Reason = reason,
        CreatedUtc = at,
        Files = files,
    };

    [Fact]
    public void Candidates_CoverVanillaAndModdedRunsAndProgress_NotHistory()
    {
        IReadOnlyList<string> c = SaveBackupPlan.Candidates();
        Assert.Contains("settings.save", c);
        Assert.Contains("profile.save", c);
        Assert.Contains("modded/profile.save", c);
        Assert.Contains("profile1/saves/current_run.save", c);
        Assert.Contains("modded/profile3/saves/current_run_mp.save", c);
        Assert.Contains("modded/profile2/saves/progress.save.backup", c);
        Assert.DoesNotContain(c, p => p.Contains("history"));
        Assert.Equal(c.Count, c.Distinct().Count());
    }

    [Fact]
    public void FolderName_IsSortableAndUnique()
    {
        Assert.Equal("20261215-173012", SaveBackupPlan.FolderName(Now, new List<string>()));
        Assert.Equal("20261215-173012-2", SaveBackupPlan.FolderName(Now, new List<string> { "20261215-173012" }));
        Assert.Equal("20261215-173012-3", SaveBackupPlan.FolderName(Now, new List<string> { "20261215-173012", "20261215-173012-2" }));
    }

    [Fact]
    public void Prune_KeepsNewest_AndEveryFirstLaunchBackup()
    {
        var backups = Enumerable.Range(0, 25).Select(i => Backup($"b{i:00}", Now.AddMinutes(i))).ToList();
        backups.Add(Backup("first", Now.AddDays(-30), SaveBackupPlan.FirstModdedLaunchReason));
        IReadOnlyList<string> gone = SaveBackupPlan.Prune(backups, keep: 20);
        Assert.Equal(new[] { "b04", "b03", "b02", "b01", "b00" }, gone);
        Assert.DoesNotContain("first", gone);
    }

    [Fact]
    public void Restore_MissingModdedFiles_FromModdedCopyFirst_ElseVanilla()
    {
        SaveBackupManifest b = Backup("x", Now, "mod-toggle",
            "profile.save", "modded/profile.save", "profile1/saves/progress.save", "profile1/saves/prefs.save");
        IReadOnlyList<SaveRestoreStep> steps = SaveBackupPlan.Restore(b, _ => false);
        Assert.Contains(new SaveRestoreStep("modded/profile.save", "modded/profile.save"), steps);
        Assert.Contains(new SaveRestoreStep("profile1/saves/progress.save", "modded/profile1/saves/progress.save"), steps);
        Assert.Contains(new SaveRestoreStep("profile1/saves/prefs.save", "modded/profile1/saves/prefs.save"), steps);
        Assert.Equal(3, steps.Count);
    }

    [Fact]
    public void Restore_NeverOverwrites()
    {
        SaveBackupManifest b = Backup("x", Now, "mod-toggle", "profile.save", "profile1/saves/progress.save");
        IReadOnlyList<SaveRestoreStep> steps = SaveBackupPlan.Restore(b, p => p == "modded/profile.save");
        Assert.Equal(new[] { new SaveRestoreStep("profile1/saves/progress.save", "modded/profile1/saves/progress.save") }, steps);
    }

    [Fact]
    public void Restore_NeverBringsBackARunInProgress()
    {
        SaveBackupManifest b = Backup("x", Now, "mod-toggle", "modded/profile1/saves/current_run.save");
        Assert.Empty(SaveBackupPlan.Restore(b, _ => false));
    }

    [Fact]
    public void FindRestore_NothingMissing_IsNull()
    {
        SaveBackupManifest b = Backup("x", Now, "mod-toggle", "profile.save", "profile1/saves/progress.save");
        Assert.Null(SaveBackupPlan.FindRestore(new[] { b }, _ => true));
    }

    [Fact]
    public void FindRestore_OnlyPrefsMissing_IsNotWorthAsking()
    {
        SaveBackupManifest b = Backup("x", Now, "mod-toggle", "profile1/saves/prefs.save");
        Assert.Null(SaveBackupPlan.FindRestore(new[] { b }, p => !p.EndsWith("prefs.save")));
    }

    [Fact]
    public void FindRestore_UsesTheNewestBackupThatCanHelp()
    {
        SaveBackupManifest old = Backup("old", Now.AddHours(-2), SaveBackupPlan.FirstModdedLaunchReason, "profile.save", "profile1/saves/progress.save");
        SaveBackupManifest empty = Backup("new", Now, "mod-toggle", "settings.save");
        var found = SaveBackupPlan.FindRestore(new[] { empty, old }, _ => false);
        Assert.NotNull(found);
        Assert.Equal("old", found!.Value.Backup.Id);
    }

    [Fact]
    public void FindRestore_LooksOnlyAtTheSlotInUse()
    {
        // Modded profile 2 was never made; the player is on slot 1 and its files are there.
        SaveBackupManifest b = Backup("x", Now, "mod-toggle", "profile2/saves/progress.save");
        Assert.Null(SaveBackupPlan.FindRestore(new[] { b }, p => !p.Contains("profile2"), slot: 1));
        Assert.NotNull(SaveBackupPlan.FindRestore(new[] { b }, p => !p.Contains("profile2"), slot: 2));
    }

    [Fact]
    public void Manifest_RoundTrips()
    {
        SaveBackupManifest b = Backup("20261215-173012", Now, "mod-toggle", "profile.save") with { Account = "7656" };
        SaveBackupManifest? back = SaveBackupManifest.Parse(SaveBackupManifest.Serialize(b));
        Assert.NotNull(back);
        Assert.Equal(b.Id, back!.Id);
        Assert.Equal(b.Account, back.Account);
        Assert.Equal(b.Files, back.Files);
        Assert.Null(SaveBackupManifest.Parse("nope"));
    }
}
