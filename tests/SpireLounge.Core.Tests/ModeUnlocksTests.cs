using System;
using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core;
using SpireLounge.Localization;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#182: what opens Blitz and Dread, read the way the game decides it at a run's end, and its words.</summary>
public class ModeUnlocksTests
{
    private static readonly int[] SixNone = { 0, 0, 0, 0, 0, 0 };

    [Fact]
    public void Dread_counts_characters_with_an_ascension_10_win()
    {
        ModeLock l = ModeUnlocks.Dread(revealed: false, obtained: false, new[] { 10, 3, 10, 9, 0, 2 })!;
        Assert.Equal(RoomGameMode.Dread, l.Mode);
        Assert.Equal(ModeUnlockStep.Play, l.Step);
        Assert.Equal(2, l.Done);
        Assert.Equal(6, l.Total);
        Assert.Equal(0, ModeUnlocks.Dread(false, false, SixNone)!.Done);
    }

    [Fact]
    public void Dread_takes_a_win_above_10_too()
    {
        // The game: HighestAscensionWon >= 10.
        Assert.Equal(1, ModeUnlocks.Dread(false, false, new[] { 11, 0 })!.Done);
    }

    [Fact]
    public void Dread_with_every_win_but_no_epoch_waits_for_the_next_run()
    {
        // The game checks only when a run ends (UpdateEpochsPostRun), and never after a daily or custom one.
        ModeLock l = ModeUnlocks.Dread(false, false, new[] { 10, 10, 10, 10, 10, 10 })!;
        Assert.Equal(ModeUnlockStep.NextRun, l.Step);
        Assert.Equal(6, l.Done);
    }

    [Fact]
    public void Earned_but_not_revealed_points_to_the_timeline()
    {
        Assert.Equal(ModeUnlockStep.Timeline, ModeUnlocks.Dread(false, obtained: true, SixNone)!.Step);
        Assert.Equal(ModeUnlockStep.Timeline, ModeUnlocks.Blitz(false, obtained: true)!.Step);
    }

    [Fact]
    public void Revealed_is_no_lock()
    {
        Assert.Null(ModeUnlocks.Dread(revealed: true, obtained: true, SixNone));
        Assert.Null(ModeUnlocks.Blitz(revealed: true, obtained: true));
    }

    [Fact]
    public void Blitz_has_no_count()
    {
        ModeLock l = ModeUnlocks.Blitz(false, false)!;
        Assert.Equal(ModeUnlockStep.Play, l.Step);
        Assert.Equal("LOCK.blitz", ModeUnlocks.Key(l));
    }

    [Fact]
    public void Keys_by_step()
    {
        Assert.Equal("LOCK.dread", ModeUnlocks.Key(new ModeLock(RoomGameMode.Dread, ModeUnlockStep.Play, 2, 6)));
        Assert.Equal("LOCK.nextRun", ModeUnlocks.Key(new ModeLock(RoomGameMode.Dread, ModeUnlockStep.NextRun, 6, 6)));
        Assert.Equal("LOCK.timeline", ModeUnlocks.Key(new ModeLock(RoomGameMode.Blitz, ModeUnlockStep.Timeline)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ModeUnlocks.Key(new ModeLock(RoomGameMode.Standard, ModeUnlockStep.Play)));
    }

    [Fact]
    public void Unlocked_leaves_out_the_locked()
    {
        var locks = new[] { new ModeLock(RoomGameMode.Dread, ModeUnlockStep.Play, 0, 6) };
        Assert.Equal(new[] { RoomGameMode.Blitz }, ModeUnlocks.Unlocked(new[] { RoomGameMode.Blitz, RoomGameMode.Dread }, locks));
        Assert.Equal(2, ModeUnlocks.Unlocked(new[] { RoomGameMode.Blitz, RoomGameMode.Dread }, Array.Empty<ModeLock>()).Count);
        Assert.Same(locks[0], ModeUnlocks.For(locks, RoomGameMode.Dread));
        Assert.Null(ModeUnlocks.For(locks, RoomGameMode.Blitz));
        Assert.Null(ModeUnlocks.For(null, RoomGameMode.Dread));
    }

    private static IEnumerable<(string Language, IReadOnlyDictionary<string, string> Table)> Languages() =>
        new[] { ("eng", Strings.Eng) }.Concat(Strings.ByLanguage.Select(kv => (kv.Key, kv.Value)));

    [Fact]
    public void Every_language_says_every_step()
    {
        var missing = new List<string>();
        foreach (var (language, table) in Languages())
        {
            foreach (string key in new[] { "LOCK.dread", "LOCK.blitz", "LOCK.nextRun", "LOCK.timeline" })
            {
                if (!table.TryGetValue(key, out string? text) || text.Trim().Length == 0) missing.Add($"{language} {key}");
            }
            // Dread's count is the progress the lock's text shows ("2 / 6").
            if (table.TryGetValue("LOCK.dread", out string? dread) && !(dread.Contains("{done}") && dread.Contains("{total}"))) missing.Add($"{language} LOCK.dread without {{done}}/{{total}}");
        }
        Assert.Equal(16, Languages().Count());
        Assert.True(missing.Count == 0, string.Join("\n", missing));
    }

    [Fact]
    public void Dread_condition_names_ascension_10_in_every_language()
    {
        foreach (var (language, table) in Languages()) Assert.Contains("10", table["LOCK.dread"]);
    }
}
