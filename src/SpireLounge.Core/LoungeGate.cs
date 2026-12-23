using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>What the host does with a player whose handshake just passed the game's own checks (#65, #72, #163).</summary>
public enum GateDecision
{
    /// <summary>Let in, with or without SpireLounge.</summary>
    LetIn = 1,

    /// <summary>The host sent this player away from this room (#65): turned away with the game's "kicked" reason.</summary>
    Kicked,

    /// <summary>The host blocked this player, in the Lounge or on Steam (#72): turned away with a neutral text.</summary>
    Blocked,
}

/// <summary>
/// Who a Lounge host's room takes (design doc §3.4). Since 0.50.0 (#163) a player without SpireLounge comes in like in
/// the base game — an invite, the game's friend list, a <c>steam://joinlobby</c> link — into any room, whatever its
/// visibility and whether it starts or continues a run.
/// (0.17.0 to 0.49.1, #42, turned them away.) What still keeps someone out: the host sent them away or blocked them
/// (here), an unlock below the room's ascension (<see cref="AscensionGate"/>), and the game's own version and mod check.
/// </summary>
public static class LoungeGate
{
    /// <summary>The Lounge's manifest id. The handshake lists mods as <c>"{id}-{version}"</c>.</summary>
    public const string ModId = "SpireLounge";

    /// <summary>
    /// True when either handshake mod list has SpireLounge, any version. It only tells the host who has it (a player
    /// without it doesn't see the room chat and can't answer a seat swap); it keeps nobody out.
    /// </summary>
    public static bool HasLounge(IEnumerable<string>? gameplayMods, IEnumerable<string>? otherMods) =>
        IsLounge(gameplayMods) || IsLounge(otherMods);

    private static bool IsLounge(IEnumerable<string>? mods) =>
        mods != null && mods.Any(m => m != null && m.StartsWith(ModId + "-", StringComparison.Ordinal));

    /// <summary>
    /// The decision for one joining player: <paramref name="kicked"/> = on the room's <see cref="KickList"/> (#65),
    /// <paramref name="blocked"/> = on the host's block list or blocked on Steam (#72, <see cref="BlockGate"/>). A blocked
    /// player gets the neutral text, also one who was sent away and blocked.
    /// </summary>
    public static GateDecision Decide(bool kicked, bool blocked) =>
        blocked ? GateDecision.Blocked : kicked ? GateDecision.Kicked : GateDecision.LetIn;
}
