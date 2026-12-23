using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpireLounge.Core;
using SpireLounge.Steam;

namespace SpireLounge.Sync;

/// <summary>How a match ended without restarting.</summary>
internal enum SyncOutcome
{
    /// <summary>The game is closing for the restart.</summary>
    Restarting = 0,

    Cancelled,

    /// <summary>Something failed; nothing in the mod settings changed (see the progress for which line and why).</summary>
    Failed,
}

/// <summary>
/// Runs a <see cref="SyncPlan"/> as a transaction (design doc §6.4): snapshot (mod settings + saves) → downloads →
/// check the downloaded versions → write settings → close the game, leaving a note about the room for the next start (#155). Any failure before the settings are
/// written leaves the mod settings untouched; Workshop items already downloaded stay subscribed (never removed).
/// Updates <see cref="SyncProgress"/> as it goes, on the main thread.
/// </summary>
internal sealed class SyncRunner
{
    private static readonly TimeSpan LastStepShown = TimeSpan.FromSeconds(2.5);

    private readonly CancellationTokenSource _cancel = new();
    private readonly string _roomTitle;
    private bool _settingsWritten;

    /// <param name="roomTitle">The room's title as the Lounge shows it: the question at the next start names it.</param>
    public SyncRunner(SyncPlan plan, string roomTitle)
    {
        Progress = new SyncProgress(plan);
        _roomTitle = roomTitle;
    }

    public SyncProgress Progress { get; }

    /// <summary>Cancelling is possible until the settings are written.</summary>
    public bool CanCancel => !_settingsWritten && !_cancel.IsCancellationRequested;

    public void Cancel()
    {
        if (CanCancel) _cancel.Cancel();
    }

    public async Task<SyncOutcome> RunAsync()
    {
        SyncPlan plan = Progress.Plan;
        LoungeLog.Info($"sync: matching lobby {plan.LobbyId}: " + string.Join(", ", plan.Lines.Where(l => l.Action != SyncAction.Keep).Select(l => $"{l.Action} {l.Id} {l.Version}")));
        try
        {
            if (plan.Downloads.Count > 0 && !Workshop.Online) return Fail(Reason.Offline);

            // 1. Snapshot: the settings to go back to, and the saves (§6.4-1, §7.3).
            Progress.SetStep(SyncStep.Snapshot);
            var snapshot = new ModSettingsSnapshot { CreatedUtc = DateTime.UtcNow, LobbyId = plan.LobbyId, Entries = M3Bridge.CurrentSettings() };
            string snapshotFile;
            try
            {
                snapshotFile = SyncFiles.SaveSnapshot(snapshot);
                if (!M3Bridge.BackupSaves("lounge-sync")) throw new InvalidOperationException("save backup failed");
            }
            catch (Exception e)
            {
                LoungeLog.Error("sync: snapshot/backup failed: " + e.Message);
                return Fail(Reason.Backup);
            }
            _cancel.Token.ThrowIfCancellationRequested();

            // 2. Downloads, one at a time (Steam's queue is serial anyway), then the version check.
            if (plan.Downloads.Count > 0)
            {
                Progress.SetStep(SyncStep.Download);
                foreach (SyncLine line in plan.Downloads)
                {
                    if (!await DownloadOne(line)) return SyncOutcome.Failed;
                }
                if (!CheckVersions(plan)) return SyncOutcome.Failed;
            }
            _cancel.Token.ThrowIfCancellationRequested();

            // 3. Settings. From here on there is no cancelling: the way back is the snapshot.
            Progress.SetStep(SyncStep.WriteSettings);
            var session = new SyncSession
            {
                State = SyncSessionState.Restarting,
                LobbyId = plan.LobbyId,
                SnapshotFile = snapshotFile,
                StartedUtc = DateTime.UtcNow,
                ExpectedModHash = plan.ExpectedModHash,
            };
            try
            {
                SyncFiles.SaveSession(session);
                _settingsWritten = true;
                if (!M3Bridge.ApplySettings(plan.Settings)) throw new InvalidOperationException("the settings writer refused");
            }
            catch (Exception e)
            {
                LoungeLog.Error("sync: writing the mod settings failed: " + e.Message);
                RestoreAfterFailedWrite(snapshot);
                return Fail(Reason.Settings);
            }
            Progress.MarkSettingsWritten();
            LoungeLog.Info("sync: mod settings written; closing the game");

            // 4. Close the game; the next start asks about the room (§6.4-4, #155). The note is written before the last
            // step tells the player to start the game again: they may close it themselves while that shows.
            async Task Tell()
            {
                Progress.SetStep(SyncStep.RestartAndJoin);
                await Task.Delay(LastStepShown);
            }
            bool restarting;
            try
            {
                restarting = await M3Bridge.QuitToRestartAsync(plan.LobbyId, plan.ExpectedModHash, _roomTitle, Tell);
            }
            catch (Exception e)
            {
                LoungeLog.Error("sync: restart failed: " + e.Message);
                restarting = false;
            }
            if (!restarting)
            {
                LoungeLog.Error("sync: the game could not be closed for the restart; putting the mod settings back");
                RestoreAfterFailedWrite(snapshot);
                return Fail(Reason.Restart);
            }
            return SyncOutcome.Restarting;
        }
        catch (OperationCanceledException)
        {
            LoungeLog.Info("sync: cancelled; mod settings unchanged");
            return SyncOutcome.Cancelled;
        }
        catch (Exception e)
        {
            LoungeLog.Error("sync: failed: " + e);
            if (_settingsWritten) return Fail(Reason.Restart);
            return Fail(Reason.Unexpected);
        }
    }

    private async Task<bool> DownloadOne(SyncLine line)
    {
        ulong id = line.WorkshopId ?? 0;
        try
        {
            await Workshop.DownloadAsync(id, p => Progress.Update(line.Id, l => l with
            {
                Status = p.Status,
                BytesDone = p.BytesDone,
                BytesTotal = p.BytesTotal == 0 ? l.BytesTotal : p.BytesTotal,
                Percent = p.BytesTotal > 0 ? (int)Math.Min(100, p.BytesDone * 100 / p.BytesTotal) : l.Percent,
            }), _cancel.Token);
            Progress.Update(line.Id, l => l with { Status = SyncLineStatus.Installed, Percent = 100, BytesDone = l.BytesTotal });
            return true;
        }
        catch (WorkshopException e)
        {
            LoungeLog.Warn($"sync: Workshop item {id} ({line.Id}) failed: {e.Message}");
            Progress.Update(line.Id, l => l with { Status = SyncLineStatus.Failed, Error = e.Error });
            return false;
        }
    }

    /// <summary>Steam serves only the latest version; it must be the host's (design doc §6.2).</summary>
    private bool CheckVersions(SyncPlan plan)
    {
        var installed = new Dictionary<ulong, IReadOnlyList<ManifestInfo>>();
        foreach (SyncLine line in plan.Downloads)
        {
            ulong id = line.WorkshopId ?? 0;
            installed[id] = Workshop.ReadManifests(id);
        }
        IReadOnlyList<DownloadMismatch> bad = SyncPlanner.CheckDownloads(plan, installed);
        foreach (DownloadMismatch m in bad)
        {
            LoungeLog.Warn($"sync: Workshop item {m.WorkshopId} has {m.Id} {m.Found ?? "(no manifest)"}, the host uses {m.HostVersion}");
            Progress.Update(m.Id, l => l with
            {
                Status = SyncLineStatus.Failed,
                Error = m.Found == null ? SyncLineError.NoManifest : SyncLineError.WrongVersion,
                FoundVersion = m.Found,
            });
        }
        return bad.Count == 0;
    }

    /// <summary>Writing or restarting failed after the settings may have changed: put the snapshot back.</summary>
    private static void RestoreAfterFailedWrite(ModSettingsSnapshot snapshot)
    {
        try
        {
            if (!M3Bridge.ApplySettings(SyncPlanner.Revert(snapshot, M3Bridge.CurrentSettings()))) throw new InvalidOperationException("the settings writer refused");
            SyncFiles.ClearSession();
            LoungeLog.Info("sync: mod settings put back from the snapshot");
        }
        catch (Exception e)
        {
            LoungeLog.Error("sync: could not put the mod settings back: " + e.Message);
        }
    }

    private SyncOutcome Fail(string reason)
    {
        Progress.FailStep(reason);
        return SyncOutcome.Failed;
    }

    /// <summary>Step failures, as string keys of <c>SYNC.fail.*</c>.</summary>
    public static class Reason
    {
        public const string Offline = "offline";
        public const string Backup = "backup";
        public const string Settings = "settings";
        public const string Restart = "restart";
        public const string Unexpected = "unexpected";
    }
}
