namespace SpireLounge.Core;

/// <summary>
/// What a room's game mode means for joining, the ascension and the character rule (#124). Game 0.113+ (a Steam beta
/// in 12-2026) added Blitz and Dread, also as a custom run's own mode; a game without them only ever has standard,
/// daily and custom (no <see cref="RoomInfo.CustomMode"/>), for which every answer is the one before #124.
/// </summary>
public static class RoomModes
{
    /// <summary>
    /// Dread's ascension. The game starts every Dread run at it (<c>NDreadScreen</c>'s constant, the custom screen's
    /// "Dread ? 10 : Ascension") while the lobby's own <c>StartRunLobby.Ascension</c> stays 0 — so a Dread room is shown
    /// and published at this, not at the lobby's value (test-052 run 5).
    /// </summary>
    public const int DreadAscension = 10;

    /// <summary>The mode whose rules the run plays by: a custom run's own mode (standard when none), else the mode.</summary>
    public static RoomGameMode RunMode(RoomGameMode mode, RoomGameMode? customMode) =>
        mode == RoomGameMode.Custom ? customMode ?? RoomGameMode.Standard : mode;

    public static RoomGameMode RunMode(RoomInfo room) => RunMode(room.Mode, room.CustomMode);

    /// <summary>
    /// The players' multiplayer ascension unlock caps the run (the game's lowest-unlock rule, #25 · #58 · #70): standard
    /// runs and standard custom runs.
    /// </summary>
    public static bool UsesMultiplayerAscension(RoomGameMode mode, RoomGameMode? customMode) =>
        mode is RoomGameMode.Standard or RoomGameMode.Custom && RunMode(mode, customMode) == RoomGameMode.Standard;

    /// <summary>The players' Blitz ascension unlock caps the run (<c>StartRunLobby.UpdateMaxSharedAscension</c>): Blitz, custom ones too.</summary>
    public static bool UsesBlitzAscension(RoomGameMode mode, RoomGameMode? customMode) =>
        RunMode(mode, customMode) == RoomGameMode.Blitz;

    /// <summary>
    /// Joining needs the mode's own unlock (the game's host turns others away: <c>NetError.BlitzNotUnlocked</c> ·
    /// <c>DreadNotUnlocked</c>): Blitz and Dread runs. Not custom ones: the game checks no unlock there.
    /// </summary>
    public static bool NeedsModeUnlock(RoomGameMode mode) => mode is RoomGameMode.Blitz or RoomGameMode.Dread;

    /// <summary>
    /// The host's character rule can be in force: standard, custom and Blitz runs. Not Dread (characters in rotation,
    /// a win streak the host must not change), nor daily (the date sets the characters).
    /// </summary>
    public static bool RuleApplies(RoomGameMode mode, RoomGameMode? customMode) =>
        mode is RoomGameMode.Standard or RoomGameMode.Custom or RoomGameMode.Blitz
        && RunMode(mode, customMode) != RoomGameMode.Dread;

    /// <summary>Random can be picked in the lobby: standard and Blitz lobbies (custom throws on it, Dread has none).</summary>
    public static bool RandomSelectable(RoomGameMode mode) => mode is RoomGameMode.Standard or RoomGameMode.Blitz;
}
