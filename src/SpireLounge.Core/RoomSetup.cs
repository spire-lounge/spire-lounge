using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>
/// What the host chose for a room before it exists (#36): who can join, the room name and the character rule from
/// the Lounge's "Host a Room" settings, or (#15) the same plus the old code when [Apply and Quit] reopens a room.
/// The next lobby this player hosts starts with it (<see cref="PendingRoomSetup"/>).
/// </summary>
/// <param name="Visibility">Who can join.</param>
/// <param name="Title">The room name the host wrote; empty = the default "&lt;name&gt;'s room" (published empty, #16).</param>
/// <param name="Rule">The character rule; null or free = none.</param>
/// <param name="Code">A room code to keep (a reopened room); null = a new code.</param>
/// <param name="RandomMatch">Let [Quick Join] bring players in (#25; on unless the host turns it off).</param>
/// <param name="Mode">Host this game mode without the game's mode choice (a room hosted from quick-join conditions, #25); null = ask.</param>
/// <param name="Ascension">Open the lobby at this ascension (quick-join conditions, #25; the room setup, #49); null = the player's last choice.</param>
/// <param name="AllowLowerUnlock">Take players whose ascension unlock is below the room's and keep the room's ascension (#58; off unless the host turns it on).</param>
/// <param name="Kicked">Players the host sent away before a restart (#72; a reopened room only).</param>
/// <param name="RoomChat">The room chat and "ask the host" (#151; off unless the host turns it on).</param>
/// <param name="Remember">The next [Host a Room] starts like this room (#205, <see cref="LastRoom"/>): set by [Host a Room] itself, not by quick-join conditions.</param>
public sealed record RoomSetup(
    RoomVisibility Visibility,
    string Title,
    CharacterRule? Rule = null,
    string? Code = null,
    bool RandomMatch = true,
    RoomGameMode? Mode = null,
    int? Ascension = null,
    bool AllowLowerUnlock = false,
    IReadOnlyList<ulong>? Kicked = null,
    bool RoomChat = Chat.RoomChat.NewRoom,
    bool Remember = false);

/// <summary>What a <see cref="RoomSetup"/> becomes in the lobby the player actually opened.</summary>
/// <param name="Visibility">Who can join.</param>
/// <param name="Title">Cleaned room name; empty = default title.</param>
/// <param name="Rule">The rule to set, or null: no rule, or the lobby takes none (<see cref="RuleDropped"/>).</param>
/// <param name="RuleDropped">The host chose a rule, but this lobby can't use it (a daily run): tell them.</param>
/// <param name="Code">A valid code to keep, or null.</param>
/// <param name="RandomMatch">Let [Quick Join] bring players in (#25).</param>
/// <param name="AllowLowerUnlock">Take lower ascension unlocks and keep the room's ascension (#58).</param>
/// <param name="Kicked">Players the host sent away from this room before a restart (#72): they stay out of the reopened room.</param>
/// <param name="RoomChat">The room chat and "ask the host" (#151).</param>
public sealed record RoomSetupPlan(RoomVisibility Visibility, string Title, CharacterRule? Rule, bool RuleDropped, string? Code, bool RandomMatch = true, bool AllowLowerUnlock = false, IReadOnlyList<ulong>? Kicked = null,
    bool RoomChat = Chat.RoomChat.NewRoom);

public static class RoomSetups
{
    /// <summary>
    /// How long a setup waits for its lobby. Hosting takes seconds; the mode choice in between is the player's, and
    /// a setup they walked away from must not surprise them in a lobby they open much later.
    /// </summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The character rule is used in new standard and custom runs only: the date sets a daily run's characters, and
    /// a run that continues a save has them already (#30, design doc §4.6).
    /// </summary>
    public static bool RuleApplies(RoomGameMode mode, RoomStage stage) =>
        stage == RoomStage.Lobby && RoomModes.RuleApplies(mode, null); // #124: Blitz too, never Dread

    /// <summary>
    /// The setup for a lobby of <paramref name="mode"/> at <paramref name="stage"/>: the name cleaned, the code
    /// checked, and the rule dropped where it can't apply. A custom run takes the rule as it is; the lobby itself
    /// normalizes it against its characters (no random seats in custom, <see cref="CharacterRules.Normalize"/>).
    /// </summary>
    public static RoomSetupPlan Plan(RoomSetup setup, RoomGameMode mode, RoomStage stage)
    {
        RoomVisibility visibility = Enum.IsDefined(setup.Visibility) ? setup.Visibility : RoomVisibility.FriendsOnly;
        string title = TextSanitizer.CleanText(setup.Title ?? "", LobbyLimits.TitleMaxChars);
        CharacterRule? rule = setup.Rule is { IsFree: false } r ? r : null;
        bool applies = RuleApplies(mode, stage);
        // Sent-away players only come with a reopened room (the same code): a new room lets them back in (#65).
        IReadOnlyList<ulong> kicked = setup.Code != null ? CleanKicked(setup.Kicked) : Array.Empty<ulong>();
        return new RoomSetupPlan(visibility, title, applies ? rule : null, rule != null && !applies, RoomCode.Normalize(setup.Code), setup.RandomMatch, setup.AllowLowerUnlock,
            kicked.Count > 0 ? kicked : null, setup.RoomChat);
    }

    /// <summary>Sent-away ids without 0 or repeats, the newest <see cref="KickList.Max"/> (oldest first, as the room keeps them).</summary>
    public static IReadOnlyList<ulong> CleanKicked(IEnumerable<ulong>? ids)
    {
        List<ulong> list = (ids ?? Enumerable.Empty<ulong>()).Where(id => id != 0).Distinct().ToList();
        return list.Skip(Math.Max(0, list.Count - KickList.Max)).ToList();
    }

    /// <summary>A room reopened after [Apply and Quit] (#15) comes back through the same path as a new one.</summary>
    public static RoomSetup FromReopen(RoomReopen reopen) =>
        new(reopen.Visibility, reopen.Title ?? "", reopen.Rule, reopen.Code, reopen.RandomMatch, Ascension: HostAscensions.Bounded(reopen.Ascension),
            AllowLowerUnlock: reopen.AllowLowerUnlock, Kicked: reopen.Kicked == null ? null : BlockList.Parse(reopen.Kicked), // #72
            RoomChat: reopen.RoomChat, // #151: the same room keeps its switch
            Remember: reopen.Remember); // #205: and stays the remembered one, or not
}

/// <summary>
/// The setup waiting for the next hosted lobby: set when the player leaves the setup for the game's hosting
/// (the mode choice), taken once by the first lobby within <see cref="RoomSetups.Lifetime"/>. Going back without
/// hosting cancels it. Remembers the last setup taken, so the Lounge can tell "hosted" from "came back".
/// </summary>
public sealed class PendingRoomSetup
{
    private RoomSetup? _setup;
    private DateTime _until;

    /// <summary>The setup the last lobby took (the same object that was requested), or null.</summary>
    public RoomSetup? LastTaken { get; private set; }

    /// <summary>Replaces any earlier request.</summary>
    public void Request(RoomSetup setup, DateTime nowUtc)
    {
        _setup = setup ?? throw new ArgumentNullException(nameof(setup));
        _until = nowUtc + RoomSetups.Lifetime;
    }

    public void Cancel() => _setup = null;

    public bool IsPending(DateTime nowUtc) => _setup != null && nowUtc <= _until;

    /// <summary>The setup for a new lobby, once: null when there is none or it ran out (it is gone either way).</summary>
    public RoomSetup? Take(DateTime nowUtc)
    {
        RoomSetup? setup = _setup;
        _setup = null;
        if (setup == null || nowUtc > _until) return null;
        LastTaken = setup;
        return setup;
    }

    /// <summary>True when a lobby took exactly this setup (not an equal one requested later).</summary>
    public bool WasTaken(RoomSetup setup) => ReferenceEquals(LastTaken, setup);
}
