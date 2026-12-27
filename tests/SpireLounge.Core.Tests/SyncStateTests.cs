using System;
using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>Core/SyncState and Core/SyncProgress: manifests, snapshot and session files, the revert prompt, progress.</summary>
public class SyncStateTests
{
    // ───────────────────────────── manifest ─────────────────────────────

    [Fact]
    public void Manifest_ReadsIdAndVersion()
    {
        ManifestInfo? m = ManifestInfo.Parse("{ \"id\": \"BaseLib\", \"name\": \"Base\", \"version\": \"3.1.0\", \"affects_gameplay\": true }");
        Assert.Equal(new ManifestInfo("BaseLib", "3.1.0"), m);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [InlineData("{ \"name\": \"no id\" }")]
    [InlineData("{ \"id\": 5 }")]
    [InlineData("{ \"id\": \"\" }")]
    public void Manifest_NotAManifest_IsNull(string json) => Assert.Null(ManifestInfo.Parse(json));

    [Fact]
    public void Manifest_WithoutVersion_ReadsEmpty()
    {
        Assert.Equal("", ManifestInfo.Parse("{ \"id\": \"A\" }")!.Version);
    }

    [Fact]
    public void Manifest_TrailingCommasAndComments_AreFine()
    {
        Assert.Equal("1.0", ManifestInfo.Parse("{ // x\n \"id\": \"A\", \"version\": \"1.0\", }")!.Version);
    }

    // ───────────────────────────── files ─────────────────────────────

    [Fact]
    public void Snapshot_RoundTrips()
    {
        var s = new ModSettingsSnapshot
        {
            CreatedUtc = new DateTime(2026, 12, 15, 9, 8, 7, DateTimeKind.Utc),
            LobbyId = 109775241234567890,
            Entries = new[] { new ModSettingChange("A", ModOrigin.Workshop, true), new ModSettingChange("B", ModOrigin.ModsFolder, false) },
        };
        ModSettingsSnapshot? back = ModSettingsSnapshot.FromJson(s.ToJson());
        Assert.NotNull(back);
        Assert.Equal(s.Entries, back!.Entries);
        Assert.Equal(s.LobbyId, back.LobbyId);
        Assert.Equal("before-20261215-090807.json", s.FileName);
        Assert.Contains("\"Workshop\"", s.ToJson());
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{ \"CreatedUtc\": \"2026-12-15T00:00:00Z\", \"Entries\": [ { \"Id\": \"\", \"Origin\": \"Workshop\", \"Enabled\": true } ] }")]
    public void Snapshot_Broken_IsNull(string json) => Assert.Null(ModSettingsSnapshot.FromJson(json));

    [Fact]
    public void Session_RoundTrips()
    {
        var s = new SyncSession
        {
            State = SyncSessionState.Matched,
            LobbyId = 5,
            SnapshotFile = "before-x.json",
            StartedUtc = DateTime.UtcNow,
            ExpectedModHash = "a1b2c3d4",
        };
        Assert.Equal(s, SyncSession.FromJson(s.ToJson()));
        Assert.Null(SyncSession.FromJson("{ \"State\": \"Matched\" }"));
    }

    // ───────────────────────────── revert prompt ─────────────────────────────

    private static SyncSession Session(SyncSessionState state) => new()
    {
        State = state,
        LobbyId = 5,
        SnapshotFile = "before-x.json",
        StartedUtc = DateTime.UtcNow,
    };

    [Theory]
    [InlineData(RevertPolicy.Ask, RevertStep.Ask)]
    [InlineData(RevertPolicy.Always, RevertStep.Revert)]
    [InlineData(RevertPolicy.Never, RevertStep.Forget)]
    public void Revert_AfterLeavingTheRoom_FollowsThePolicy(RevertPolicy policy, RevertStep expected)
    {
        Assert.Equal(expected, RevertPrompt.Decide(Session(SyncSessionState.Matched), policy, inRoom: false, joinRunning: false));
    }

    [Fact]
    public void Revert_NothingWithoutSessionOrWhileInTheRoom()
    {
        Assert.Equal(RevertStep.Nothing, RevertPrompt.Decide(null, RevertPolicy.Ask, false, false));
        Assert.Equal(RevertStep.Nothing, RevertPrompt.Decide(Session(SyncSessionState.Matched), RevertPolicy.Always, inRoom: true, joinRunning: false));
        Assert.Equal(RevertStep.Nothing, RevertPrompt.Decide(Session(SyncSessionState.Restarting), RevertPolicy.Ask, false, joinRunning: true));
    }

    /// <summary>#199: [Join] on a notice opens the Lounge to join from there: not the moment for a question that closes the game.</summary>
    [Theory]
    [InlineData(RevertPolicy.Ask)]
    [InlineData(RevertPolicy.Always)]
    [InlineData(RevertPolicy.Never)]
    public void Revert_NotOnTheWayIntoAnotherRoom(RevertPolicy policy)
    {
        SyncSession session = Session(SyncSessionState.Matched);
        Assert.Equal(RevertStep.Nothing, RevertPrompt.Decide(session, policy, inRoom: false, joinRunning: true));
        Assert.NotEqual(RevertStep.Nothing, RevertPrompt.Decide(session, policy, inRoom: false, joinRunning: false)); // the next time
    }

    [Theory]
    [InlineData(RevertPolicy.Ask)]
    [InlineData(RevertPolicy.Never)]
    public void Revert_JoinNeverFinished_AlwaysAsks(RevertPolicy policy)
    {
        Assert.Equal(RevertStep.AskAfterFailedJoin, RevertPrompt.Decide(Session(SyncSessionState.Restarting), policy, false, false));
    }

    // ───────────────────────────── progress ─────────────────────────────

    private static SyncPlan TwoDownloadsPlan() => new()
    {
        LobbyId = 1,
        ExpectedModHash = "x",
        Lines = new[]
        {
            new SyncLine(SyncAction.Download, "A", "1.0", null, 1),
            new SyncLine(SyncAction.Download, "B", "1.0", null, 2),
            new SyncLine(SyncAction.Disable, "C", "1.0", "1.0", null),
            new SyncLine(SyncAction.Keep, "D", "1.0", "1.0", null),
        },
        Settings = new ModSettingsTarget(Array.Empty<ModSettingChange>(), Array.Empty<string>()),
    };

    [Fact]
    public void Progress_StartsAtZero_AndDownloadsWeighHalf()
    {
        var p = new SyncProgress(TwoDownloadsPlan());
        Assert.Equal(0, p.OverallPercent);
        p.SetStep(SyncStep.Download);
        Assert.Equal(17, p.OverallPercent); // 1 of 6 units (snapshot), downloads are 3 units
        p.Update("A", l => l with { Status = SyncLineStatus.Downloading, BytesDone = 50, BytesTotal = 100 });
        p.Update("B", l => l with { Status = SyncLineStatus.Downloading, BytesDone = 0, BytesTotal = 300 });
        Assert.Equal(17 + 6, p.OverallPercent); // 50/400 of 3 units = 0.375 → (1.375/6) = 23%
        p.SetStep(SyncStep.WriteSettings);
        Assert.Equal(67, p.OverallPercent);
        p.SetStep(SyncStep.RestartAndJoin);
        Assert.Equal(83, p.OverallPercent);
    }

    [Fact]
    public void Progress_UnknownSizes_CountItems()
    {
        var p = new SyncProgress(TwoDownloadsPlan());
        p.Update("A", l => l with { Status = SyncLineStatus.Installed });
        p.Update("B", l => l with { Status = SyncLineStatus.Downloading, Percent = 50 });
        Assert.Equal(0.75, p.DownloadFraction, 3);
    }

    [Fact]
    public void Progress_SettingsWritten_SaysWhatEachModWillBe()
    {
        var p = new SyncProgress(TwoDownloadsPlan());
        p.MarkSettingsWritten();
        Assert.Equal(
            new[] { SyncLineStatus.WillEnable, SyncLineStatus.WillEnable, SyncLineStatus.WillDisable, SyncLineStatus.Kept },
            p.Lines.Select(l => l.Status));
    }

    [Fact]
    public void Progress_FailedLine_FailsTheWhole()
    {
        var p = new SyncProgress(TwoDownloadsPlan());
        int changes = 0;
        p.Changed += () => changes++;
        p.Update("B", l => l with { Status = SyncLineStatus.Failed, Error = SyncLineError.WrongVersion, FoundVersion = "1.1" });
        Assert.True(p.Failed);
        Assert.Equal(1, changes);
        p.MarkSettingsWritten();
        Assert.Equal(SyncLineStatus.Failed, p.Lines[1].Status);
    }
}
