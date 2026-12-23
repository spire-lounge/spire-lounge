using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpireLounge.Core;
using Steamworks;

namespace SpireLounge.Steam;

/// <summary>What the Workshop says about an item before downloading it.</summary>
/// <param name="Available">Exists, is an item of this game, is not banned, and this player may see it.</param>
/// <param name="Title">The item's title (written by its author: plain labels only).</param>
internal sealed record WorkshopItemInfo(ulong Id, bool Available, string Title, ulong SizeBytes);

/// <summary>Why a Workshop step failed; mapped to a reason on the mod's line.</summary>
internal sealed class WorkshopException : Exception
{
    public WorkshopException(SyncLineError error, string message) : base(message) => Error = error;

    public SyncLineError Error { get; }
}

/// <summary>One step of a download, for the progress line.</summary>
internal readonly record struct WorkshopProgress(SyncLineStatus Status, ulong BytesDone, ulong BytesTotal);

/// <summary>
/// Steam Workshop for matching (design doc §6.4-2): look items up, subscribe, download with progress, read their
/// manifests. Only ever by Workshop id, which Steam checks; nothing a lobby sends is opened as a URL or a file (§6.5).
/// Nothing here unsubscribes or deletes.
/// </summary>
internal static class Workshop
{
    private const uint GameAppId = SteamJoinLink.GameAppId;
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(90);

    /// <summary>When Steam already shows an item as installed and current, how long to still wait for its download result.</summary>
    private static readonly TimeSpan SettleWait = TimeSpan.FromSeconds(5);

    /// <summary>Steam is running and logged on (downloads need the Steam servers).</summary>
    public static bool Online
    {
        get
        {
            try
            {
                return SteamUser.BLoggedOn();
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>Title, size and availability for the confirmation screen. Items Steam does not answer for are left out.</summary>
    public static async Task<IReadOnlyDictionary<ulong, WorkshopItemInfo>> QueryAsync(IReadOnlyCollection<ulong> ids)
    {
        var result = new Dictionary<ulong, WorkshopItemInfo>();
        if (ids.Count == 0) return result;
        PublishedFileId_t[] files = ids.Distinct().Select(i => new PublishedFileId_t(i)).ToArray();
        UGCQueryHandle_t handle = SteamUGC.CreateQueryUGCDetailsRequest(files, (uint)files.Length);
        if (handle == UGCQueryHandle_t.Invalid) throw new IOException("Steam refused the Workshop details query");
        try
        {
            SteamUGCQueryCompleted_t done = await SteamCall.Await<SteamUGCQueryCompleted_t>(SteamUGC.SendQueryUGCRequest(handle), TimeSpan.FromSeconds(20));
            if (done.m_eResult != EResult.k_EResultOK) throw new IOException("Workshop details query failed: " + done.m_eResult);
            for (uint i = 0; i < done.m_unNumResultsReturned; i++)
            {
                if (!SteamUGC.GetQueryUGCResult(handle, i, out SteamUGCDetails_t d)) continue;
                bool available = d.m_eResult == EResult.k_EResultOK
                    && !d.m_bBanned
                    && d.m_nConsumerAppID.m_AppId == GameAppId;
                ulong size = d.m_ulTotalFilesSize > 0 ? d.m_ulTotalFilesSize : (ulong)Math.Max(0, d.m_nFileSize);
                result[d.m_nPublishedFileId.m_PublishedFileId] = new WorkshopItemInfo(
                    d.m_nPublishedFileId.m_PublishedFileId, available, TextSanitizer.CleanText(d.m_rgchTitle ?? "", 80), size);
            }
        }
        finally
        {
            SteamUGC.ReleaseQueryUGCRequest(handle);
        }
        return result;
    }

    /// <summary>
    /// Subscribes (if needed) and downloads one item at high priority until Steam reports it installed and current.
    /// Cancelling stops waiting; the subscription stays (the Lounge never unsubscribes).
    /// </summary>
    public static async Task DownloadAsync(ulong id, Action<WorkshopProgress> report, CancellationToken cancel)
    {
        if (!Online) throw new WorkshopException(SyncLineError.DownloadFailed, "Steam is offline");
        var file = new PublishedFileId_t(id);

        if ((State(file) & EItemState.k_EItemStateSubscribed) == 0)
        {
            report(new WorkshopProgress(SyncLineStatus.Subscribing, 0, 0));
            RemoteStorageSubscribePublishedFileResult_t sub;
            try
            {
                sub = await SteamCall.Await<RemoteStorageSubscribePublishedFileResult_t>(SteamUGC.SubscribeItem(file), TimeSpan.FromSeconds(30));
            }
            catch (Exception e) when (e is IOException or TimeoutException)
            {
                throw new WorkshopException(SyncLineError.SubscribeFailed, e.Message);
            }
            if (sub.m_eResult != EResult.k_EResultOK) throw new WorkshopException(SyncLineError.SubscribeFailed, "subscribe: " + sub.m_eResult);
            LoungeLog.Info($"sync: subscribed to Workshop item {id}");
            cancel.ThrowIfCancellationRequested();
        }

        var finished = new TaskCompletionSource<EResult>();
        using Callback<DownloadItemResult_t> callback = Callback<DownloadItemResult_t>.Create(r =>
        {
            if (r.m_unAppID.m_AppId == GameAppId && r.m_nPublishedFileId.m_PublishedFileId == id) finished.TrySetResult(r.m_eResult);
        });

        report(new WorkshopProgress(SyncLineStatus.Downloading, 0, 0));
        if (!SteamUGC.DownloadItem(file, true)) throw new WorkshopException(SyncLineError.DownloadFailed, "Steam refused to download the item");
        LoungeLog.Info($"sync: downloading Workshop item {id}");

        DateTime started = DateTime.UtcNow;
        DateTime lastMove = started;
        ulong lastBytes = 0;
        while (true)
        {
            cancel.ThrowIfCancellationRequested();
            if (finished.Task.IsCompleted)
            {
                EResult r = finished.Task.Result;
                if (r != EResult.k_EResultOK) throw new WorkshopException(SyncLineError.DownloadFailed, "download: " + r);
                break;
            }

            EItemState state = State(file);
            bool busy = (state & (EItemState.k_EItemStateDownloading | EItemState.k_EItemStateDownloadPending | EItemState.k_EItemStateNeedsUpdate)) != 0;
            bool installed = (state & EItemState.k_EItemStateInstalled) != 0;
            if (installed && !busy && DateTime.UtcNow - started > SettleWait) break; // already current: Steam may not post a result

            if (SteamUGC.GetItemDownloadInfo(file, out ulong done, out ulong total) && total > 0)
            {
                report(new WorkshopProgress(SyncLineStatus.Downloading, done, total));
                if (done != lastBytes)
                {
                    lastBytes = done;
                    lastMove = DateTime.UtcNow;
                }
            }
            if (!Online) throw new WorkshopException(SyncLineError.DownloadFailed, "Steam went offline");
            if (DateTime.UtcNow - lastMove > StallTimeout) throw new WorkshopException(SyncLineError.TimedOut, "no download progress for " + StallTimeout.TotalSeconds + " s");
            await Task.Delay(PollInterval, cancel);
        }
        LoungeLog.Info($"sync: Workshop item {id} installed in {(DateTime.UtcNow - started).TotalSeconds:0.0} s");
    }

    /// <summary>
    /// The mod manifests in an installed item's folder, like the game finds them (any .json with an "id").
    /// Bounded: a few levels deep, small files only.
    /// </summary>
    public static IReadOnlyList<ManifestInfo> ReadManifests(ulong id)
    {
        var found = new List<ManifestInfo>();
        if (!SteamUGC.GetItemInstallInfo(new PublishedFileId_t(id), out _, out string folder, 1024, out _)) return found;
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return found;
        Collect(folder, 0, found);
        return found;
    }

    private static void Collect(string folder, int depth, List<ManifestInfo> found)
    {
        if (depth > 4 || found.Count > 32) return;
        foreach (string path in Directory.EnumerateFiles(folder, "*.json"))
        {
            try
            {
                if (new FileInfo(path).Length > 256 * 1024) continue;
                if (ManifestInfo.Parse(File.ReadAllText(path)) is { } m) found.Add(m);
            }
            catch (Exception e)
            {
                LoungeLog.Warn($"sync: could not read {Path.GetFileName(path)}: {e.Message}");
            }
        }
        foreach (string sub in Directory.EnumerateDirectories(folder)) Collect(sub, depth + 1, found);
    }

    private static EItemState State(PublishedFileId_t file) => (EItemState)SteamUGC.GetItemState(file);
}
