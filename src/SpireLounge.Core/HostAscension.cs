using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>Who decides a lobby's ascension (#49).</summary>
public enum AscensionSource
{
    /// <summary>The host: a new standard or custom run (the game's ascension panel has arrows).</summary>
    Host,

    /// <summary>The daily challenge: the game sets the day's ascension.</summary>
    Daily,

    /// <summary>A lobby that continues a saved run: the save has it.</summary>
    Save,

    /// <summary>The mode fixes it: Dread runs at ascension 10 (#124).</summary>
    Mode,
}

/// <summary>
/// The host's ascension in the room setup and the hosting settings (#49). The game keeps one "last multiplayer
/// ascension" (<c>Progress.PreferredMultiplayerAscension</c>): a hosted lobby opens at it, capped by the host's
/// multiplayer unlock (<c>NAscensionPanel.Initialize</c>), and every change the host makes in the lobby writes it back
/// (<c>StartRunLobby.SyncAscensionChange</c> → <c>UpdatePreferredAscension</c>). The Lounge uses that same value, so
/// the room setup, the next room, a room reopened after a restart and the game's own panel always agree.
/// </summary>
public static class HostAscensions
{
    /// <summary>The highest ascension a room can be set to with <paramref name="unlocked"/> (the game stops at 10).</summary>
    public static int Top(int unlocked) => Math.Clamp(unlocked, 0, RoomMatch.MaxAscension);

    /// <summary>Where a new hosted lobby starts: the last choice, capped by the unlock (as the game's panel does).</summary>
    public static int Start(int preferred, int unlocked) => Math.Clamp(preferred, 0, Top(unlocked));

    /// <summary>Who sets the ascension of a lobby of <paramref name="mode"/> at <paramref name="stage"/>.</summary>
    public static AscensionSource Source(RoomGameMode mode, RoomStage stage) =>
        stage == RoomStage.Loaded ? AscensionSource.Save
        : mode == RoomGameMode.Daily ? AscensionSource.Daily
        : mode == RoomGameMode.Dread ? AscensionSource.Mode
        : AscensionSource.Host;

    /// <summary>
    /// The room setup's ascension for a room that opens in <paramref name="mode"/> (null = the player picks the mode
    /// next): the chosen value within the unlock, or null for a daily challenge, whose ascension the game sets.
    /// </summary>
    public static int? ForSetup(int chosen, RoomGameMode? mode, int unlocked) =>
        mode is not { } m || RoomModes.UsesMultiplayerAscension(m, null) ? Math.Clamp(chosen, 0, Top(unlocked)) : null; // #124: not Blitz's own, nor Dread's 10

    /// <summary>What a room reopened after a restart (#15) opens at: the lobby's ascension when the host set it.</summary>
    public static int? ForReopen(RoomGameMode mode, int ascension) =>
        RoomModes.UsesMultiplayerAscension(mode, null) ? Math.Clamp(ascension, 0, RoomMatch.MaxAscension) : null; // #124: the last multiplayer ascension, not Blitz's

    /// <summary>An ascension from a file or a note, bounded; null stays null (the player's last choice).</summary>
    public static int? Bounded(int? ascension) => ascension is int a ? Math.Clamp(a, 0, RoomMatch.MaxAscension) : null;

    /// <summary>
    /// The lobby's ascension in the short state next to [Hosting Settings] (#49): "A10", none at 0 (like the game,
    /// which hides its panel until ascension is unlocked).
    /// </summary>
    public static string? StatusTag(int ascension) => ascension > 0 ? "A" + Math.Min(ascension, 99) : null;

    /// <summary>
    /// The highest ascension a new-run lobby can be at (#58). The game takes the lowest unlock among its players
    /// (<c>StartRunLobby.UpdateMaxMultiplayerAscension</c>) and lowers the room to it when someone with a lower unlock
    /// joins. A room that takes lower unlocks keeps the host's unlock as the cap instead, so the host's ascension stays.
    /// </summary>
    /// <param name="allowLower">The room takes lower unlocks (<c>sl.al</c>).</param>
    /// <param name="hostUnlock">The host's own multiplayer unlock.</param>
    /// <param name="unlocks">Every player's unlock, the host's included.</param>
    public static int LobbyCap(bool allowLower, int hostUnlock, IEnumerable<int> unlocks)
    {
        if (allowLower) return Math.Max(0, hostUnlock);
        int min = int.MaxValue;
        foreach (int u in unlocks) min = Math.Min(min, u);
        return min == int.MaxValue ? Math.Max(0, hostUnlock) : Math.Max(0, min);
    }

    /// <summary>
    /// The players whose unlock holds the room below the host's unlock (#58): "A3 because of Moonfox's unlock". Empty
    /// when the room takes lower unlocks, or when nobody's unlock is below the host's.
    /// </summary>
    public static IReadOnlyList<MemberUnlock> HeldDownBy(IReadOnlyList<MemberUnlock> members, ulong hostId, bool allowLower)
    {
        if (allowLower || members.Count == 0) return Array.Empty<MemberUnlock>();
        int host = members.FirstOrDefault(m => m.SteamId == hostId)?.MaxAscension ?? members.Max(m => m.MaxAscension);
        int cap = members.Min(m => m.MaxAscension);
        if (cap >= host) return Array.Empty<MemberUnlock>();
        return members.Where(m => m.SteamId != hostId && m.MaxAscension == cap).ToList();
    }
}
