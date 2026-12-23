using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Saves;
using SpireLounge.Core;

namespace SpireLounge.Game;

/// <summary>
/// Closes the game so that changed mod settings load at the next start, and leaves a note for that start (design doc
/// §6.4-4). <b>The player starts the game again</b>: Workshop mods may not start any program
/// (https://megacrit.com/sts2-mod-rules/ rule 2, #155), so there is no relaunch here and there must never be one. Every
/// screen that leads here says that the game closes and what the next start will ask.
/// <list type="number">
/// <item>Writes the restart record (<see cref="AfterRestartStore"/>): the pending join and any other notes.</item>
/// <item>Lets the caller show what the next start will do.</item>
/// <item>Waits for a run save in progress, then quits through the game's own <c>NGame.Quit</c> (it saves settings, prefs,
/// progress and profile first).</item>
/// </list>
/// The order is <see cref="QuitFlow"/>'s.
/// </summary>
internal static class QuitToRestart
{
    /// <summary>The game is on its way out; nothing else may start a change of mods.</summary>
    public static bool Quitting { get; private set; }

    /// <summary>
    /// Quits. <paramref name="join"/>: room to ask about at the next start (read there with <c>PendingJoin.Peek()</c>).
    /// <paramref name="notes"/>: more things for the next start, each read with <see cref="AfterRestartStore.Take"/>
    /// by its kind (e.g. #15's "reopen-room"). <paramref name="tell"/>: shown after the notes are written, before the game
    /// closes. False when the notes could not be written; the game keeps running then.
    /// </summary>
    public static Task<bool> Quit(PendingJoin? join = null, IReadOnlyList<AfterRestartNote>? notes = null, string reason = "mods", Func<Task>? tell = null)
    {
        var all = new List<AfterRestartNote>();
        if (join != null) all.Add(join.ToNote());
        if (notes != null) all.AddRange(notes);
        return QuitCore(all, noteMatters: all.Count > 0, reason, saveGame: true, tell);
    }

    /// <summary>
    /// Quit without the game's own save: only for a save restore, where the files on disk are newer than what the game
    /// holds in memory and must not be overwritten. Notes this start has not used yet go on to the next one. A record that
    /// can't be written is only logged: staying open would end in a normal quit, which writes over the restored files.
    /// </summary>
    internal static Task<bool> QuitWithoutSaving(string reason) =>
        QuitCore(AfterRestartStore.Unread(), noteMatters: false, reason, saveGame: false, null);

    private static async Task<bool> QuitCore(IReadOnlyList<AfterRestartNote> notes, bool noteMatters, string reason, bool saveGame, Func<Task>? tell)
    {
        if (Quitting) return false;
        Quitting = true;
        bool closing = await QuitFlow.RunAsync(
            leaveNote: () => Leave(notes, reason),
            noteMatters,
            tell: tell ?? (() => Task.CompletedTask),
            quit: async () =>
            {
                await WaitForRunSave();
                LoungeLog.Info($"closing the game ({reason}); the player starts it again");
                Callable.From(() => QuitNow(saveGame)).CallDeferred();
            },
            takeNoteBack: AfterRestartStore.Withdraw);
        if (!closing) LoungeLog.Error($"could not close the game for a restart ({reason}); it keeps running");
        Quitting = closing;
        return closing;
    }

    private static bool Leave(IReadOnlyList<AfterRestartNote> notes, string reason)
    {
        try
        {
            AfterRestartStore.WriteForNextStart(new RestartRecord { RequestedUtc = DateTimeOffset.UtcNow, Reason = reason, Notes = notes });
            return true;
        }
        catch (Exception e)
        {
            LoungeLog.Error("could not write the restart record: " + e);
            return false;
        }
    }

    private static async Task WaitForRunSave()
    {
        Task? save = SaveManager.Instance.CurrentRunSaveTask;
        if (save == null || save.IsCompleted) return;
        LoungeLog.Info("closing the game: waiting for the run save to finish");
        await Task.WhenAny(save, Task.Delay(TimeSpan.FromSeconds(10)));
    }

    private static void QuitNow(bool saveGame)
    {
        try
        {
            if (saveGame && NGame.Instance is { } game)
            {
                game.Quit();
                return;
            }
            SaveManager.Instance.SaveSettings();
            ((SceneTree)Engine.GetMainLoop()).Quit();
        }
        catch (Exception e)
        {
            LoungeLog.Error("quit for a restart failed: " + e);
            ((SceneTree)Engine.GetMainLoop()).Quit();
        }
    }
}
