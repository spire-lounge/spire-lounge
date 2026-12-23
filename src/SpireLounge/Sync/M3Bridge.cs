using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SpireLounge.Core;
using SpireLounge.Game;

namespace SpireLounge.Sync;

/// <summary>
/// The only place matching touches the M3 foundation of issue #13: backing up saves (<see cref="SaveBackup"/>),
/// writing the game's mod settings (<see cref="ModSettingsWriter"/>), closing the game (<see cref="QuitToRestart"/>) and
/// the join kept across the restart (<see cref="PendingJoin"/>). Kept as one seam so the sync code reads as the
/// transaction of design doc §6.4 and the foundation can change underneath it.
/// </summary>
internal static class M3Bridge
{
    /// <summary>The foundation is there (it was missing while #13 and #14 were built side by side).</summary>
    public static bool Available => true;

    /// <summary>Copies the run and progress saves aside before the mods change (design doc §7.3). False on failure.</summary>
    public static bool BackupSaves(string reason) => SaveBackup.Create(reason) != null;

    /// <summary>Writes the given lines (new id + source lines are added) and puts <c>Order</c> first. False on failure.</summary>
    public static bool ApplySettings(ModSettingsTarget target) => ModSettingsWriter.Apply(target.Entries, target.Order);

    /// <summary>The game's mod settings as they are now: every line in order (for the snapshot).</summary>
    public static IReadOnlyList<ModSettingChange> CurrentSettings() =>
        ModSettingsWriter.CurrentRows().Select(r => new ModSettingChange(r.Id, r.Origin, r.Enabled)).ToList();

    /// <summary>
    /// Closes the game for a restart by the player; with a lobby, the room is recorded so the next start can ask about it.
    /// <paramref name="tell"/> runs once that note is written. True: the game ends on the next frame. False: it keeps running.
    /// </summary>
    public static Task<bool> QuitToRestartAsync(ulong? lobbyId, string expectedModHash, string title, Func<Task>? tell = null) =>
        lobbyId is { } id
            ? QuitToRestart.Quit(PendingJoin.Create(id, expectedModHash, title, DateTimeOffset.UtcNow), reason: "lounge-sync", tell: tell)
            : QuitToRestart.Quit(reason: "lounge-revert");

    /// <summary>The room the last session left to ask about; null when there is none or it expired. It stays until <see cref="ForgetPendingJoin"/>.</summary>
    public static PendingJoin? PeekPendingJoin() => PendingJoin.Peek();

    public static void ForgetPendingJoin() => PendingJoin.Forget();
}
