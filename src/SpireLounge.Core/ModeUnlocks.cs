using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>What is left to do before a locked mode opens (#182).</summary>
public enum ModeUnlockStep
{
    /// <summary>The game's condition is not met yet: <see cref="ModeLock.Done"/> of <see cref="ModeLock.Total"/> for Dread.</summary>
    Play,

    /// <summary>Dread: every character has its win, but the game checks only at a run's end — the next run opens it.</summary>
    NextRun,

    /// <summary>Earned (the epoch is obtained), but the game opens the mode only once the Timeline reveals it.</summary>
    Timeline,
}

/// <summary>A mode this player has not unlocked, and how far along they are (#182).</summary>
public sealed record ModeLock(RoomGameMode Mode, ModeUnlockStep Step, int Done = 0, int Total = 0);

/// <summary>
/// The game's own rules for opening Blitz and Dread (#182, beta v0.115.0 <c>ProgressSaveManager.UpdateEpochsPostRun</c>),
/// read when a run ends. Neither counts a daily or custom run (<c>GameModeHelper.AreAchievementsAndEpochsLocked</c>).
/// <list type="bullet">
/// <item><b>Dread</b> (<c>DreadEpoch</c>): every character (<c>ModelDb.AllCharacters</c>) has
/// <c>CharacterStats.HighestAscensionWon &gt;= 10</c> — set by singleplayer wins only.</item>
/// <item><b>Blitz</b> (<c>BlitzEpoch</c>): any run at ascension 1 or more ends, won or lost, single or multiplayer.</item>
/// </list>
/// Then the epoch is obtained, and the mode opens once the Timeline reveals it (<c>IsEpochRevealed</c>, what the host
/// menu and the host's join check read).
/// </summary>
public static class ModeUnlocks
{
    /// <summary>The ascension every character must win at for Dread (the game's "&gt;= 10").</summary>
    public const int DreadWinAscension = 10;

    /// <summary>
    /// Dread's lock from the save: whether its epoch is obtained, and each character's highest ascension won.
    /// Null when it is already revealed (no lock).
    /// </summary>
    public static ModeLock? Dread(bool revealed, bool obtained, IReadOnlyCollection<int> highestWonPerCharacter)
    {
        if (revealed) return null;
        int total = highestWonPerCharacter.Count;
        int done = highestWonPerCharacter.Count(a => a >= DreadWinAscension);
        ModeUnlockStep step = obtained ? ModeUnlockStep.Timeline
            : total > 0 && done >= total ? ModeUnlockStep.NextRun
            : ModeUnlockStep.Play;
        return new ModeLock(RoomGameMode.Dread, step, done, total);
    }

    /// <summary>Blitz's lock from the save; null when it is already revealed.</summary>
    public static ModeLock? Blitz(bool revealed, bool obtained) =>
        revealed ? null : new ModeLock(RoomGameMode.Blitz, obtained ? ModeUnlockStep.Timeline : ModeUnlockStep.Play);

    /// <summary>The lock for <paramref name="mode"/> among <paramref name="locks"/>, if any.</summary>
    public static ModeLock? For(IEnumerable<ModeLock>? locks, RoomGameMode mode) => locks?.FirstOrDefault(l => l.Mode == mode);

    /// <summary>The modes of <paramref name="modes"/> (Blitz · Dread) that <paramref name="locks"/> leaves open.</summary>
    public static IReadOnlyCollection<RoomGameMode> Unlocked(IEnumerable<RoomGameMode> modes, IReadOnlyCollection<ModeLock> locks) =>
        modes.Where(m => locks.All(l => l.Mode != m)).ToList();

    /// <summary>
    /// The text key for what is left (<c>LOCK.*</c>): Dread's condition carries <c>{done}</c> / <c>{total}</c>.
    /// </summary>
    public static string Key(ModeLock l) => l.Step switch
    {
        ModeUnlockStep.Timeline => "LOCK.timeline",
        ModeUnlockStep.NextRun => "LOCK.nextRun",
        _ => l.Mode switch
        {
            RoomGameMode.Dread => "LOCK.dread",
            RoomGameMode.Blitz => "LOCK.blitz",
            _ => throw new ArgumentOutOfRangeException(nameof(l), l.Mode, "only Blitz and Dread have their own unlock"),
        },
    };
}
