using System;
using System.Threading.Tasks;

namespace SpireLounge.UI;

/// <summary>Fire-and-forget for UI handlers: a failing Lounge task is logged, never thrown into the game.</summary>
internal static class LoungeTasks
{
    public static async void Run(Task task, string what)
    {
        try
        {
            await task;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            LoungeLog.Error($"{what} failed: {e}");
        }
    }
}
