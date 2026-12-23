using System;
using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>Core/SyncPlan: a mod difference → the steps and settings that match it (design doc §6.4).</summary>
public class SyncPlanTests
{
    private const ulong WsA = 3500000001;
    private const ulong WsB = 3500000002;

    private static ModEntry Host(string id, string version, ulong? ws = null, bool gameplay = true) => new(id, version, ws, gameplay);

    private static InstalledMod Loaded(string id, string version, ulong? ws = null, bool gameplay = true) =>
        new(id, version, ws, gameplay, ws != null ? ModOrigin.Workshop : ModOrigin.ModsFolder, InstalledState.Loaded);

    private static InstalledMod Off(string id, string version, ulong? ws = null, bool gameplay = true) =>
        new(id, version, ws, gameplay, ws != null ? ModOrigin.Workshop : ModOrigin.ModsFolder, InstalledState.Off);

    private static RoomInfo Room(params ModEntry[] mods) => new()
    {
        LobbyId = 42,
        Protocol = LobbyKeys.ProtocolVersion,
        GameVersion = "v0.111.1",
        HostSteamId = 7,
        Members = 1,
        MaxMembers = 4,
        Mods = mods,
        ModHash = "a1b2c3d4",
    };

    private static SyncPlanResult Plan(RoomInfo room, params InstalledMod[] mine) =>
        SyncPlanner.Create(room, ModDiff.Compute(room, mine), mine);

    private static SyncPlan Ok(RoomInfo room, params InstalledMod[] mine)
    {
        SyncPlanResult r = Plan(room, mine);
        Assert.Equal(SyncPlanProblem.None, r.Problem);
        return r.Plan!;
    }

    private static ModSettingChange E(string id, ModOrigin o, bool on) => new(id, o, on);

    // ───────────────────────────── no plan ─────────────────────────────

    [Fact]
    public void NoPlan_WhenAManualModIsNeeded()
    {
        SyncPlanResult r = Plan(Room(Host("A", "1.0", WsA), Host("Local", "1.0")));
        Assert.False(r.Ok);
        Assert.Equal(SyncPlanProblem.Blocked, r.Problem);
        Assert.Equal("Local", r.ProblemModId);
    }

    [Fact]
    public void NoPlan_WhenTheHostIsBehind()
    {
        SyncPlanResult r = Plan(Room(Host("A", "1.0", WsA)), Loaded("A", "1.1", WsA));
        Assert.Equal(SyncPlanProblem.Blocked, r.Problem);
    }

    [Fact]
    public void NoPlan_WhenTheListIsUnknown()
    {
        RoomInfo room = Room(Host("A", "1.0", WsA)) with { ModListComplete = false };
        Assert.Equal(SyncPlanProblem.ListUnknown, Plan(room).Problem);
    }

    [Fact]
    public void NoPlan_WhenNothingDiffers()
    {
        Assert.Equal(SyncPlanProblem.NothingToDo, Plan(Room(Host("A", "1.0", WsA)), Loaded("A", "1.0", WsA)).Problem);
    }

    [Fact]
    public void NoPlan_WhenMineComesFromAnotherWorkshopItem()
    {
        SyncPlanResult r = Plan(Room(Host("A", "1.1", WsA)), Loaded("A", "1.0", WsB));
        Assert.Equal(SyncPlanProblem.OtherWorkshopItem, r.Problem);
        Assert.Equal("A", r.ProblemModId);
    }

    // ───────────────────────────── steps ─────────────────────────────

    [Fact]
    public void Steps_WithoutDownloads_SkipTheDownloadStep()
    {
        SyncPlan p = Ok(Room(Host("A", "1.0")), Off("A", "1.0"));
        Assert.Equal(new[] { SyncStep.Snapshot, SyncStep.WriteSettings, SyncStep.RestartAndJoin }, p.Steps);
        Assert.Empty(p.Downloads);
    }

    [Fact]
    public void Steps_WithDownloads()
    {
        SyncPlan p = Ok(Room(Host("A", "1.0", WsA)));
        Assert.Equal(new[] { SyncStep.Snapshot, SyncStep.Download, SyncStep.WriteSettings, SyncStep.RestartAndJoin }, p.Steps);
        SyncLine d = Assert.Single(p.Downloads);
        Assert.Equal(WsA, d.WorkshopId);
        Assert.Equal("1.0", d.Version);
    }

    [Fact]
    public void Plan_CarriesTheRoomAndItsHash()
    {
        SyncPlan p = Ok(Room(Host("A", "1.0")), Off("A", "1.0"));
        Assert.Equal(42UL, p.LobbyId);
        Assert.Equal("a1b2c3d4", p.ExpectedModHash);
    }

    // ───────────────────────────── settings ─────────────────────────────

    [Fact]
    public void Enable_TurnsTheCopyOn()
    {
        SyncPlan p = Ok(Room(Host("A", "1.0")), Off("A", "1.0"));
        Assert.Equal(new[] { E("A", ModOrigin.ModsFolder, true) }, p.Settings.Entries);
        Assert.Equal(SyncAction.Enable, Assert.Single(p.Lines).Action);
        Assert.Equal(1, p.ChangeCount);
    }

    [Fact]
    public void Enable_ADuplicate_TurnsTheOtherSourceOff()
    {
        // Workshop 1.1 is loaded, the local 1.0 is the disabled duplicate; the host wants 1.0.
        SyncPlan p = Ok(Room(Host("A", "1.0")), Loaded("A", "1.1", WsA), Off("A", "1.0"));
        Assert.Contains(E("A", ModOrigin.ModsFolder, true), p.Settings.Entries);
        Assert.Contains(E("A", ModOrigin.Workshop, false), p.Settings.Entries);
        Assert.Equal(2, p.Settings.Entries.Count);
    }

    [Fact]
    public void Disable_TurnsEveryCopyOff()
    {
        SyncPlan p = Ok(Room(), Loaded("Mine", "2.0", WsB), Off("Mine", "1.0"));
        Assert.Contains(E("Mine", ModOrigin.Workshop, false), p.Settings.Entries);
        Assert.Contains(E("Mine", ModOrigin.ModsFolder, false), p.Settings.Entries);
        SyncLine l = Assert.Single(p.Lines);
        Assert.Equal(SyncAction.Disable, l.Action);
        Assert.Equal("2.0", l.Version);
    }

    [Fact]
    public void Download_TurnsTheWorkshopCopyOn()
    {
        SyncPlan p = Ok(Room(Host("A", "1.0", WsA)));
        Assert.Equal(new[] { E("A", ModOrigin.Workshop, true) }, p.Settings.Entries);
    }

    [Fact]
    public void Update_OfALocalCopy_TurnsTheLocalCopyOff()
    {
        SyncPlan p = Ok(Room(Host("A", "1.1", WsA)), Loaded("A", "1.0"));
        Assert.Contains(E("A", ModOrigin.Workshop, true), p.Settings.Entries);
        Assert.Contains(E("A", ModOrigin.ModsFolder, false), p.Settings.Entries);
        Assert.Equal(SyncAction.Update, Assert.Single(p.Downloads).Action);
    }

    [Fact]
    public void Update_OfTheSameItem_JustDownloads()
    {
        SyncPlan p = Ok(Room(Host("A", "1.1", WsA)), Loaded("A", "1.0", WsA));
        Assert.Equal(new[] { E("A", ModOrigin.Workshop, true) }, p.Settings.Entries);
    }

    [Fact]
    public void Order_IsTheHostsGameplayModsThenTheRest()
    {
        SyncPlan p = Ok(
            Room(Host("B", "1.0"), Host("A", "1.0"), Host("Ui", "1.0", gameplay: false)),
            Loaded("Ui2", "1.0", gameplay: false), Loaded("A", "1.0"), Off("B", "1.0"), Loaded("Extra", "1.0"));
        Assert.Equal(new[] { "B", "A", "Ui2", "Extra" }, p.Settings.Order);
    }

    [Fact]
    public void Lines_AreInScreenOrder()
    {
        SyncPlan p = Ok(
            Room(Host("Keep", "1.0"), Host("On", "1.0"), Host("Get", "1.0", WsA), Host("Up", "2.0", WsB)),
            Loaded("Keep", "1.0"), Off("On", "1.0"), Loaded("Up", "1.0", WsB), Loaded("Gone", "1.0"));
        Assert.Equal(
            new[] { SyncAction.Download, SyncAction.Update, SyncAction.Enable, SyncAction.Disable, SyncAction.Keep },
            p.Lines.Select(l => l.Action));
        Assert.Equal(4, p.ChangeCount);
    }

    [Fact]
    public void ConvenienceMods_AreNeverTouched()
    {
        SyncPlan p = Ok(Room(Host("A", "1.0", WsA), Host("Ui", "1.0", WsB, gameplay: false)), Loaded("Mine", "1.0", gameplay: false));
        Assert.DoesNotContain(p.Settings.Entries, e => e.Id is "Ui" or "Mine");
        Assert.DoesNotContain(p.Lines, l => l.Id is "Ui" or "Mine");
    }

    // ───────────────────────────── after download ─────────────────────────────

    [Fact]
    public void CheckDownloads_HostVersion_IsFine()
    {
        SyncPlan p = Ok(Room(Host("A", "1.0", WsA)));
        var installed = new Dictionary<ulong, IReadOnlyList<ManifestInfo>> { [WsA] = new[] { new ManifestInfo("A", "1.0") } };
        Assert.Empty(SyncPlanner.CheckDownloads(p, installed));
    }

    [Fact]
    public void CheckDownloads_NewerOnTheWorkshop_IsAMismatch()
    {
        SyncPlan p = Ok(Room(Host("A", "1.0", WsA)));
        var installed = new Dictionary<ulong, IReadOnlyList<ManifestInfo>> { [WsA] = new[] { new ManifestInfo("A", "1.2") } };
        DownloadMismatch m = Assert.Single(SyncPlanner.CheckDownloads(p, installed));
        Assert.Equal("1.2", m.Found);
        Assert.Equal("1.0", m.HostVersion);
    }

    [Fact]
    public void CheckDownloads_SameVersionWrittenDifferently_IsAMismatch()
    {
        // The handshake compares strings: 1.0 and 1.0.0 are different mods.
        SyncPlan p = Ok(Room(Host("A", "1.0", WsA)));
        var installed = new Dictionary<ulong, IReadOnlyList<ManifestInfo>> { [WsA] = new[] { new ManifestInfo("A", "1.0.0") } };
        Assert.Single(SyncPlanner.CheckDownloads(p, installed));
    }

    [Fact]
    public void CheckDownloads_MissingItemOrManifest_IsAMismatch()
    {
        SyncPlan p = Ok(Room(Host("A", "1.0", WsA), Host("B", "1.0", WsB)));
        var installed = new Dictionary<ulong, IReadOnlyList<ManifestInfo>> { [WsB] = new[] { new ManifestInfo("Other", "1.0") } };
        IReadOnlyList<DownloadMismatch> bad = SyncPlanner.CheckDownloads(p, installed);
        Assert.Equal(new[] { "A", "B" }, bad.Select(b => b.Id));
        Assert.All(bad, b => Assert.Null(b.Found));
    }

    [Fact]
    public void CheckDownloads_ItemWithSeveralManifests_UsesTheMatchingId()
    {
        SyncPlan p = Ok(Room(Host("A", "1.0", WsA)));
        var installed = new Dictionary<ulong, IReadOnlyList<ManifestInfo>>
        {
            [WsA] = new[] { new ManifestInfo("Helper", "9.9"), new ManifestInfo("A", "1.0") },
        };
        Assert.Empty(SyncPlanner.CheckDownloads(p, installed));
    }

    // ───────────────────────────── after restart · revert ─────────────────────────────

    [Fact]
    public void LoadedAsExpected_ComparesHashes()
    {
        Assert.True(SyncPlanner.LoadedAsExpected("a1b2c3d4", "A1B2C3D4"));
        Assert.False(SyncPlanner.LoadedAsExpected("a1b2c3d4", "00000000"));
        Assert.False(SyncPlanner.LoadedAsExpected("", ""));
    }

    [Fact]
    public void Revert_RestoresTheSnapshotAndTurnsNewCopiesOff()
    {
        var snapshot = new ModSettingsSnapshot
        {
            CreatedUtc = new DateTime(2026, 12, 15, 1, 2, 3, DateTimeKind.Utc),
            Entries = new[] { E("Mine", ModOrigin.ModsFolder, true), E("A", ModOrigin.ModsFolder, false) },
        };
        var now = new[] { E("A", ModOrigin.ModsFolder, true), E("Mine", ModOrigin.ModsFolder, false), E("Got", ModOrigin.Workshop, true) };
        ModSettingsTarget t = SyncPlanner.Revert(snapshot, now);
        Assert.Equal(new[] { E("Mine", ModOrigin.ModsFolder, true), E("A", ModOrigin.ModsFolder, false), E("Got", ModOrigin.Workshop, false) }, t.Entries);
        Assert.Equal(new[] { "Mine", "A", "Got" }, t.Order);
    }
}
