using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>What this player brings to a room: the same facts the game's handshake sends (design doc §4.3), plus what else is installed.</summary>
public sealed record LocalProfile
{
    public required ulong SteamId { get; init; }
    public required string GameVersion { get; init; }
    public required uint DbHash { get; init; }

    /// <summary>This game's Steam branch (#161): only for words, never for a verdict.</summary>
    public GameBranch Branch { get; init; }

    /// <summary>Loaded mods in load order: exactly what the handshake sends.</summary>
    public IReadOnlyList<ModEntry> Mods { get; init; } = Array.Empty<ModEntry>();

    /// <summary>
    /// Every usable copy on this machine, loaded or not, in the game's order. When empty, <see cref="Mods"/>
    /// is taken as the whole picture (all loaded, origin from the Workshop id).
    /// </summary>
    public IReadOnlyList<InstalledMod> Installed { get; init; } = Array.Empty<InstalledMod>();

    /// <summary>
    /// This player's characters and unlocks, for rooms with a character rule (#31). Null when unknown: rules are then
    /// neither shown as blocking nor checked.
    /// </summary>
    public CharacterUnlocks? Characters { get; init; }

    /// <summary>
    /// The highest multiplayer ascension this player has unlocked (#25). Null when unknown: then no room is blocked for
    /// its ascension (block only on what is known, as with #31).
    /// </summary>
    public int? MaxAscension { get; init; }

    /// <summary>The highest Blitz ascension this player has unlocked (#124, game 0.113+). Null when unknown or the game has no Blitz.</summary>
    public int? MaxBlitzAscension { get; init; }

    /// <summary>
    /// The modes that need their own unlock which this player has (#124: <see cref="RoomGameMode.Blitz"/>,
    /// <see cref="RoomGameMode.Dread"/>). Null when unknown (a game without them): then no room is locked for its mode.
    /// </summary>
    public IReadOnlyCollection<RoomGameMode>? UnlockedModes { get; init; }

    public string ModHash => LobbyCodec.ComputeModHash(Mods, DbHash);

    public IReadOnlyList<InstalledMod> InstalledOrLoaded => Installed.Count > 0
        ? Installed
        : Mods.Select(m => new InstalledMod(m.Id, m.Version, m.WorkshopId, m.AffectsGameplay,
            m.WorkshopId != null ? ModOrigin.Workshop : ModOrigin.ModsFolder, InstalledState.Loaded)).ToList();
}

/// <summary>Whether a room can be joined as things are, and if not, why. Ordered by how the list ranks them.</summary>
public enum JoinVerdict
{
    /// <summary>✔ Same version, same gameplay mods, same content, a free slot.</summary>
    Joinable = 0,

    /// <summary>✔ but no free slot right now.</summary>
    Full,

    /// <summary>⟳N Gameplay mods differ, and every difference is one the Lounge can fix (turn on/off, download, update).</summary>
    NeedsModSync,

    /// <summary>✖ Gameplay mods differ in a way no button fixes (a mods-folder mod, the host's copy is older, or the list is unknown).</summary>
    ModsIncompatible,

    /// <summary>✖ Same mod list, different model database (VersionMismatch with equal versions): a hidden build difference.</summary>
    ContentDiffers,

    /// <summary>✖ Different game version (handshake would fail with VersionMismatch).</summary>
    GameVersionDiffers,

    /// <summary>✖ The room uses a newer Lounge protocol.</summary>
    NeedsNewerLounge,

    /// <summary>This player's own room.</summary>
    Mine,

    /// <summary>
    /// A friend's room without Lounge data (#24): nothing to compare, so no verdict. The game's handshake decides on
    /// joining, and a refusal shows the game's reason.
    /// </summary>
    NoLoungeInfo,

    /// <summary>
    /// ✖ The host's character rule needs a character this player hasn't unlocked (#31, <see cref="CharacterRuleJoin"/>).
    /// Listed just before the other ✖ rooms.
    /// </summary>
    CharacterLocked,

    /// <summary>
    /// ✖ A new standard or custom run above the ascension this player has unlocked (#25). The game caps
    /// a lobby's ascension at the lowest unlock among its players (<c>StartRunLobby.MaxAscension</c>), so joining would
    /// lower the room's ascension for everyone. Listed with <see cref="CharacterLocked"/>: fixed by playing. Not for a
    /// room whose host takes lower unlocks (#58, <see cref="Compatibility.PlaysAboveUnlock"/>): that room keeps its ascension.
    /// </summary>
    AscensionLocked,

    /// <summary>
    /// ✖ The host sent this player away from this room (#71): the room's sent-away marks
    /// (<see cref="KickMarks"/>) carry this player's. Comes before every other check but "own room": nothing else
    /// would let them in. Listed last; quick join never picks it. A new room of the same host starts with no marks.
    /// </summary>
    Kicked,

    /// <summary>
    /// ✖ A Blitz or Dread run (not a custom one) whose mode this player hasn't unlocked (#124): the game's host would turn
    /// them away (<c>NetError.BlitzNotUnlocked</c> · <c>DreadNotUnlocked</c>). Listed with <see cref="AscensionLocked"/>:
    /// fixed by playing.
    /// </summary>
    ModeLocked,
}

/// <param name="Mods">The mod difference; null when the verdict was decided before mods were compared.</param>
/// <param name="Rule">The room's character rule for this player (#31); null when the verdict was decided before it was read.</param>
public sealed record JoinCheck(JoinVerdict Verdict, ModDiffResult? Mods = null, RuleJoinCheck? Rule = null)
{
    public bool CanJoin => Verdict == JoinVerdict.Joinable;

    /// <summary>The N of "⟳N" (0 unless <see cref="JoinVerdict.NeedsModSync"/>).</summary>
    public int ChangeCount => Verdict == JoinVerdict.NeedsModSync ? Mods?.ChangeCount ?? 0 : 0;
}

/// <summary>
/// Decides joinability locally, before connecting, using the checks the game's handshake makes,
/// in the same order: version → gameplay mods (as a set) → model database hash (design doc §4.3, §6.2).
/// The host's character rule (#31) comes after the mod differences no button fixes and before the ones Match Mods
/// fixes: matching mods and restarting would not unlock a character.
/// </summary>
public static class Compatibility
{
    public static JoinCheck Evaluate(RoomInfo room, LocalProfile me)
    {
        if (room.HostSteamId != 0 && room.HostSteamId == me.SteamId) return new JoinCheck(JoinVerdict.Mine);
        if (!room.HasLoungeData) return new JoinCheck(JoinVerdict.NoLoungeInfo);
        if (room.NeedsNewerLounge) return new JoinCheck(JoinVerdict.NeedsNewerLounge);
        if (KickMarks.SentAway(room, me.SteamId)) return new JoinCheck(JoinVerdict.Kicked);
        if (!string.Equals(room.GameVersion, me.GameVersion, StringComparison.Ordinal)) return new JoinCheck(JoinVerdict.GameVersionDiffers);

        ModDiffResult diff = ModDiff.Compute(room, me.InstalledOrLoaded);
        RuleJoinCheck rule = CharacterRuleJoin.Check(room, me.Characters);
        if (diff.ListKnown ? diff.HasBlocker : room.ModHash.Length == 0 || room.ModHash != me.ModHash)
        {
            // Unknown list: the host could not list every mod, so only the combined hash can tell, and it says "different".
            return new JoinCheck(JoinVerdict.ModsIncompatible, diff, rule);
        }

        if (ModeLocked(room, me)) return new JoinCheck(JoinVerdict.ModeLocked, diff, rule);
        if (AboveUnlock(room, me)) return new JoinCheck(JoinVerdict.AscensionLocked, diff, rule);
        if (rule.Blocks) return new JoinCheck(JoinVerdict.CharacterLocked, diff, rule);
        if (diff.ListKnown && diff.ChangeCount > 0) return new JoinCheck(JoinVerdict.NeedsModSync, diff, rule);
        if (room.DbHash is { } db && db != me.DbHash) return new JoinCheck(JoinVerdict.ContentDiffers, diff, rule);
        if (room.FreeSlots <= 0) return new JoinCheck(JoinVerdict.Full, diff, rule);
        return new JoinCheck(JoinVerdict.Joinable, diff, rule);
    }

    /// <summary>
    /// ✖ A new standard or custom run whose ascension this player has not unlocked (#25), in a room whose host does not
    /// take lower unlocks (#58). A daily run and a saved run keep their own ascension, and an unknown unlock blocks nothing.
    /// </summary>
    public static bool AboveUnlock(RoomInfo room, LocalProfile me) => !TakesLowerUnlock(room) && Above(room, me);

    /// <summary>
    /// ✔ but above this player's unlock: the host takes lower unlocks (#58, <see cref="RoomInfo.AllowsLowerUnlock"/>), so
    /// this player joins and plays the room's ascension as it is (the detail says so).
    /// </summary>
    public static bool PlaysAboveUnlock(RoomInfo room, LocalProfile me) => TakesLowerUnlock(room) && Above(room, me);

    /// <summary>✖ A Blitz or Dread run (not custom) this player hasn't unlocked (#124); an unknown unlock blocks nothing.</summary>
    public static bool ModeLocked(RoomInfo room, LocalProfile me) =>
        me.UnlockedModes is { } unlocked && room.Stage == RoomStage.Lobby && RoomModes.NeedsModeUnlock(room.Mode) && !unlocked.Contains(room.Mode);

    /// <summary>The ascension this player has unlocked for the room's run (#124: Blitz has its own); null = nothing caps it, or unknown.</summary>
    public static int? MyUnlockFor(RoomInfo room, LocalProfile me) =>
        RoomModes.UsesMultiplayerAscension(room.Mode, room.CustomMode) ? me.MaxAscension
        : RoomModes.UsesBlitzAscension(room.Mode, room.CustomMode) ? me.MaxBlitzAscension
        : null;

    /// <summary>"Lower unlocks welcome" (#58) holds for the multiplayer ascension only: standard and standard custom runs.</summary>
    private static bool TakesLowerUnlock(RoomInfo room) =>
        room.AllowsLowerUnlock && RoomModes.UsesMultiplayerAscension(room.Mode, room.CustomMode);

    private static bool Above(RoomInfo room, LocalProfile me) =>
        room.Stage == RoomStage.Lobby && MyUnlockFor(room, me) is int max && room.Ascension > max;
}
