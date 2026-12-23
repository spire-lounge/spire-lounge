using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>Where one mod of a running match is (the window shows a live status per mod).</summary>
public enum SyncLineStatus
{
    /// <summary>Not started yet.</summary>
    Waiting = 0,

    /// <summary>Asked Steam to subscribe.</summary>
    Subscribing,

    /// <summary>Steam is downloading (see <see cref="SyncLineProgress.Percent"/>).</summary>
    Downloading,

    /// <summary>Downloaded and checked: it is the host's version.</summary>
    Installed,

    /// <summary>Will be on after the restart (written to the settings).</summary>
    WillEnable,

    /// <summary>Will be off after the restart.</summary>
    WillDisable,

    /// <summary>Unchanged.</summary>
    Kept,

    /// <summary>Failed; <see cref="SyncLineProgress.Error"/> says why.</summary>
    Failed,
}

/// <summary>Why one line failed.</summary>
public enum SyncLineError
{
    None = 0,
    SubscribeFailed,
    DownloadFailed,
    TimedOut,

    /// <summary>The item is gone from the Workshop, hidden, or banned.</summary>
    Unavailable,

    /// <summary>The Workshop's latest version is not the host's (see <see cref="SyncLineProgress.FoundVersion"/>).</summary>
    WrongVersion,

    /// <summary>Downloaded, but no manifest with this mod id in it.</summary>
    NoManifest,
}

public sealed record SyncLineProgress(SyncLine Line)
{
    public SyncLineStatus Status { get; init; }
    public SyncLineError Error { get; init; }

    /// <summary>0–100 while downloading.</summary>
    public int Percent { get; init; }

    public ulong BytesDone { get; init; }
    public ulong BytesTotal { get; init; }
    public string? FoundVersion { get; init; }
}

/// <summary>
/// The live state of a running match: one entry per plan line plus the overall step. The game layer updates it;
/// the progress screen draws it. Pure, so the arithmetic (overall percent) is tested.
/// </summary>
public sealed class SyncProgress
{
    private readonly List<SyncLineProgress> _lines;

    public SyncProgress(SyncPlan plan)
    {
        Plan = plan;
        _lines = plan.Lines.Select(l => new SyncLineProgress(l)).ToList();
    }

    public SyncPlan Plan { get; }
    public SyncStep Step { get; private set; } = SyncStep.Snapshot;
    public IReadOnlyList<SyncLineProgress> Lines => _lines;

    public bool Failed => _lines.Any(l => l.Status == SyncLineStatus.Failed) || StepError != null;

    /// <summary>A failure that belongs to a step, not a mod (e.g. Steam offline, settings could not be written).</summary>
    public string? StepError { get; private set; }

    public event Action? Changed;

    public void SetStep(SyncStep step)
    {
        Step = step;
        Changed?.Invoke();
    }

    public void FailStep(string reason)
    {
        StepError = reason;
        Changed?.Invoke();
    }

    public void Update(string id, Func<SyncLineProgress, SyncLineProgress> change)
    {
        int i = _lines.FindIndex(l => l.Line.Id == id);
        if (i < 0) return;
        _lines[i] = change(_lines[i]);
        Changed?.Invoke();
    }

    /// <summary>After the settings are written: what every line will be after the restart.</summary>
    public void MarkSettingsWritten()
    {
        for (int i = 0; i < _lines.Count; i++)
        {
            SyncLineProgress l = _lines[i];
            if (l.Status == SyncLineStatus.Failed) continue;
            _lines[i] = l with
            {
                Status = l.Line.Action switch
                {
                    SyncAction.Disable => SyncLineStatus.WillDisable,
                    SyncAction.Keep => SyncLineStatus.Kept,
                    _ => SyncLineStatus.WillEnable,
                },
            };
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Overall progress 0–100. Each step counts the same, except downloading, which counts as much as all the others
    /// together and moves with the bytes (or the item count when Steam doesn't know sizes yet).
    /// </summary>
    public int OverallPercent
    {
        get
        {
            IReadOnlyList<SyncStep> steps = Plan.Steps;
            int index = Math.Max(0, IndexOf(steps, Step));
            double weightDownload = steps.Contains(SyncStep.Download) ? steps.Count - 1 : 0;
            double total = steps.Count - (steps.Contains(SyncStep.Download) ? 1 : 0) + weightDownload;
            double done = 0;
            for (int i = 0; i < index; i++) done += steps[i] == SyncStep.Download ? weightDownload : 1;
            if (Step == SyncStep.Download) done += weightDownload * DownloadFraction;
            return (int)Math.Clamp(Math.Round(100 * done / total), 0, 100);
        }
    }

    /// <summary>0–1 over all downloads: bytes when every size is known, else finished items.</summary>
    public double DownloadFraction
    {
        get
        {
            List<SyncLineProgress> dl = _lines.Where(l => l.Line.NeedsDownload).ToList();
            if (dl.Count == 0) return 1;
            if (dl.All(l => l.BytesTotal > 0 || l.Status == SyncLineStatus.Installed))
            {
                ulong total = 0, done = 0;
                foreach (SyncLineProgress l in dl)
                {
                    if (l.Status == SyncLineStatus.Installed)
                    {
                        ulong size = Math.Max(l.BytesTotal, 1);
                        total += size;
                        done += size;
                    }
                    else
                    {
                        total += l.BytesTotal;
                        done += Math.Min(l.BytesDone, l.BytesTotal);
                    }
                }
                return total == 0 ? 0 : (double)done / total;
            }
            double sum = dl.Sum(l => l.Status == SyncLineStatus.Installed ? 1.0 : l.Percent / 100.0);
            return sum / dl.Count;
        }
    }

    private static int IndexOf(IReadOnlyList<SyncStep> steps, SyncStep step)
    {
        for (int i = 0; i < steps.Count; i++)
        {
            if (steps[i] == step) return i;
        }
        return -1;
    }
}
