using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Steamworks;

namespace SpireLounge.Steam;

/// <summary>Turns a Steamworks async call into a Task. Steam runs callbacks on the game's main thread.</summary>
internal static class SteamCall
{
    // A CallResult that gets garbage-collected never fires; keep each one alive until it does.
    private static readonly HashSet<object> KeepAlive = new();

    public static async Task<T> Await<T>(SteamAPICall_t call, TimeSpan timeout) where T : struct
    {
        if (call == SteamAPICall_t.Invalid) throw new IOException($"Steam refused to start {typeof(T).Name}");

        var tcs = new TaskCompletionSource<T>();
        CallResult<T>? result = null;
        result = CallResult<T>.Create((value, ioFailure) =>
        {
            KeepAlive.Remove(result!);
            if (ioFailure) tcs.TrySetException(new IOException($"Steam call {typeof(T).Name} failed"));
            else tcs.TrySetResult(value);
        });
        result.Set(call);
        KeepAlive.Add(result);

        Task done = await Task.WhenAny(tcs.Task, Task.Delay(timeout));
        if (done != tcs.Task)
        {
            KeepAlive.Remove(result);
            result.Cancel();
            throw new TimeoutException($"Steam call {typeof(T).Name} timed out");
        }
        return await tcs.Task;
    }
}
