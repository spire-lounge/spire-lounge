using System;
using System.Collections.Generic;

namespace SpireLounge.Core;

/// <summary>The game's run modes as written to <see cref="LobbyKeys.GameMode"/>.</summary>
public enum RoomGameMode
{
    Unknown = 0,
    Standard,
    Daily,
    Custom,

    /// <summary>Blitz (game 0.113+, a beta in 12-2026, #124): a short run with its own ascension (0–5) and unlock.</summary>
    Blitz,

    /// <summary>Dread (game 0.113+, #124): ascension 10, characters in rotation, its own unlock.</summary>
    Dread,
}

/// <summary>Which kind of lobby screen the host is in.</summary>
public enum RoomStage
{
    /// <summary>New run lobby (character select / daily / custom).</summary>
    Lobby = 0,

    /// <summary>Lobby for continuing a saved run: only that run's players can join.</summary>
    Loaded,
}

/// <summary>
/// One mod as the game identifies it during the handshake: "{id}-{version}" (design doc §4.3).
/// </summary>
public sealed record ModEntry(string Id, string Version, ulong? WorkshopId, bool AffectsGameplay)
{
    /// <summary>The string the game's handshake compares, e.g. "BaseLib-3.1.0".</summary>
    public string Key => Id + "-" + Version;
}

/// <summary>Everything a host publishes about its room. Built from game state by the mod layer.</summary>
public sealed record HostSnapshot
{
    public required string GameVersion { get; init; }
    public string Branch { get; init; } = "";
    public required string Title { get; init; }
    public required ulong HostSteamId { get; init; }
    public string HostName { get; init; } = "";
    public RoomGameMode Mode { get; init; } = RoomGameMode.Standard;

    /// <summary>A custom run's own game mode (<see cref="LobbyKeys.CustomMode"/>, #124): Blitz or Dread; null = standard.</summary>
    public RoomGameMode? CustomMode { get; init; }
    public int Ascension { get; init; }
    public RoomStage Stage { get; init; } = RoomStage.Lobby;
    public int Members { get; init; } = 1;
    public int MaxMembers { get; init; } = 4;
    public IReadOnlyList<string> Characters { get; init; } = Array.Empty<string>();
    public string? PingLocation { get; init; }
    public uint DbHash { get; init; }

    /// <summary>All loaded mods in load order.</summary>
    public IReadOnlyList<ModEntry> Mods { get; init; } = Array.Empty<ModEntry>();

    /// <summary>Steam server time (Unix seconds) of this snapshot.</summary>
    public long HeartbeatUnix { get; init; }

    /// <summary>False while the host keeps the lobby out of the list ("code only").</summary>
    public bool Listed { get; init; } = true;

    /// <summary>The room's join code; written only when canonical (<see cref="RoomCode.IsCanonical"/>).</summary>
    public string? Code { get; init; }

    /// <summary>The seat (slotId) the next player to join gets; null when full or not a new-run lobby (<see cref="LobbyKeys.NextSeat"/>).</summary>
    public int? NextSeat { get; init; }

    /// <summary>The host lets [Quick Join] bring players in (<see cref="LobbyKeys.RandomMatch"/>, #25).</summary>
    public bool RandomMatch { get; init; } = true;

    /// <summary>The host takes players with a lower ascension unlock and keeps the room's ascension (<see cref="LobbyKeys.AllowLowerUnlock"/>, #58).</summary>
    public bool AllowLowerUnlock { get; init; }

    /// <summary>Each player's multiplayer ascension unlock, in seat order (<see cref="LobbyKeys.MemberUnlocks"/>, #58); empty = not written.</summary>
    public IReadOnlyList<MemberUnlock> MemberUnlocks { get; init; } = Array.Empty<MemberUnlock>();

    /// <summary>Each player's game language, host first (<see cref="LobbyKeys.MemberLanguages"/>, #65); empty = none known.</summary>
    public IReadOnlyList<MemberLanguage> MemberLanguages { get; init; } = Array.Empty<MemberLanguage>();

    /// <summary>Each player's country, host first (<see cref="LobbyKeys.MemberCountries"/>, #77); empty = nobody shows one.</summary>
    public IReadOnlyList<MemberCountry> MemberCountries { get; init; } = Array.Empty<MemberCountry>();

    /// <summary>The lobby, for the sent-away marks (<see cref="KickMarks"/>, #71); 0 = unknown (no marks written).</summary>
    public ulong LobbyId { get; init; }

    /// <summary>Players the host sent away from this room, oldest first (#65; published as marks, #71).</summary>
    public IReadOnlyList<ulong> Kicked { get; init; } = Array.Empty<ulong>();

    /// <summary>The room's ask lobby (<see cref="LobbyKeys.ChatLobby"/>, #66 B); 0 = none (no key).</summary>
    public ulong ChatLobby { get; init; }

    /// <summary>The room chat and "ask the host" are on (<see cref="LobbyKeys.RoomChat"/>, #151); off for a new room.</summary>
    public bool RoomChat { get; init; } = Chat.RoomChat.NewRoom;
}

/// <summary>One player in a room and the highest multiplayer ascension they unlocked (#58, <see cref="LobbyKeys.MemberUnlocks"/>).</summary>
public sealed record MemberUnlock(ulong SteamId, int MaxAscension);

/// <summary>A room read back from Steam lobby data. All strings are already sanitized.</summary>
public sealed record RoomInfo
{
    public required ulong LobbyId { get; init; }
    public required int Protocol { get; init; }
    public string GameVersion { get; init; } = "";

    /// <summary>The host's Steam branch (<see cref="LobbyKeys.Branch"/>), for the words only: the version decides who can join.</summary>
    public GameBranch Branch { get; init; }
    public string Title { get; init; } = "";
    public ulong HostSteamId { get; init; }
    public string HostName { get; init; } = "";

    /// <summary>True when the host lists the room (<c>sl.listed=1</c>); false for a code-only room found by its code.</summary>
    public bool Listed { get; init; } = true;

    /// <summary>The room's join code, or "" when it has none (rooms from Lounge 0.2.x and older).</summary>
    public string Code { get; init; } = "";

    public RoomGameMode Mode { get; init; }

    /// <summary>
    /// A custom run's own game mode (<see cref="LobbyKeys.CustomMode"/>, #124): <see cref="RoomGameMode.Blitz"/> or
    /// <see cref="RoomGameMode.Dread"/>; null = standard (also for any other room, and a host without the key).
    /// </summary>
    public RoomGameMode? CustomMode { get; init; }

    public int Ascension { get; init; }
    public RoomStage Stage { get; init; }
    public int Members { get; init; }
    public int MaxMembers { get; init; }
    public IReadOnlyList<string> Characters { get; init; } = Array.Empty<string>();
    public string? PingLocation { get; init; }
    public uint? DbHash { get; init; }
    public string ModHash { get; init; } = "";

    /// <summary>Mods in the order the host published them (gameplay mods first, in load order).</summary>
    public IReadOnlyList<ModEntry> Mods { get; init; } = Array.Empty<ModEntry>();

    /// <summary>False when the host could not fit (or could not encode) every gameplay mod.</summary>
    public bool ModListComplete { get; init; } = true;

    public long HeartbeatUnix { get; init; }

    /// <summary>
    /// False for a friend's lobby without usable Lounge data (#24): a vanilla room, a friends-only room of a Lounge
    /// older than 0.7.0, or data whose heartbeat went stale. Only the lobby, the friends in it and what Steam says
    /// about its members are known, so there is no verdict until the game's own handshake.
    /// </summary>
    public bool HasLoungeData { get; init; } = true;

    /// <summary>
    /// Steam friends whose "playing" status points at this lobby (#24: how the game's Join Friend screen finds
    /// rooms). Empty for a room only the Lounge search found.
    /// </summary>
    public IReadOnlyList<ulong> FriendsInRoom { get; init; } = Array.Empty<ulong>();

    /// <summary>
    /// The host's character rule as <c>sl.rule</c> carries it (#30, #31); null = no rule, and
    /// <see cref="CharacterRuleWire.Unknown"/> for a value this build can't read. Judged with <see cref="CharacterRuleJoin"/>.
    /// </summary>
    public CharacterRuleWire? CharacterRule { get; init; }

    /// <summary>The seat the next player to join gets (<see cref="LobbyKeys.NextSeat"/>); null when the host didn't say (older Lounge, or full).</summary>
    public int? NextSeat { get; init; }

    /// <summary>
    /// False when the host turned random matching off (<see cref="LobbyKeys.RandomMatch"/>, #25): [Quick Join] skips the
    /// room, the list and the code still let players in. True when the host didn't say (older Lounge).
    /// </summary>
    public bool AllowsRandomMatch { get; init; } = true;

    /// <summary>
    /// True when the host takes players whose ascension unlock is below the room's and keeps the room's ascension for
    /// everyone (<see cref="LobbyKeys.AllowLowerUnlock"/>, #58). False when the host didn't say (older Lounge).
    /// </summary>
    public bool AllowsLowerUnlock { get; init; }

    /// <summary>The players' multiplayer ascension unlocks in seat order (#58); empty when the host didn't publish them. Checked: 0–10, at most the max players.</summary>
    public IReadOnlyList<MemberUnlock> MemberUnlocks { get; init; } = Array.Empty<MemberUnlock>();

    /// <summary>The players' game languages (#65); empty when the host didn't publish them. Checked: three-letter codes, at most the max players.</summary>
    public IReadOnlyList<MemberLanguage> MemberLanguages { get; init; } = Array.Empty<MemberLanguage>();

    /// <summary>
    /// The host's game language (#71): the host's entry in <see cref="MemberLanguages"/>; null when the host didn't
    /// publish one (a Lounge older than 0.23.0).
    /// </summary>
    public string? HostLanguage => HostSteamId == 0 ? null : Core.MemberLanguages.Of(MemberLanguages, HostSteamId);

    /// <summary>
    /// The room's ask lobby (#66 B, <see cref="LobbyKeys.ChatLobby"/>): a player who hasn't joined can [Ask the Host]
    /// there. 0 = the host takes no questions now.
    /// </summary>
    public ulong ChatLobby { get; init; }

    /// <summary>
    /// The host's room chat switch (#151, <see cref="LobbyKeys.RoomChat"/>): the room chat and "ask the host". True when
    /// the host didn't say (a Lounge older than #151).
    /// </summary>
    public bool RoomChat { get; init; } = true;

    /// <summary>The players' countries (#77); empty when nobody shows one or the host is older. Checked: two capital letters, at most the max players.</summary>
    public IReadOnlyList<MemberCountry> MemberCountries { get; init; } = Array.Empty<MemberCountry>();

    /// <summary>The host's country (#77): the host's entry in <see cref="MemberCountries"/>; null when the host shows none.</summary>
    public string? HostCountry => HostSteamId == 0 ? null : Core.MemberCountries.Of(MemberCountries, HostSteamId);

    /// <summary>The marks of the players the host sent away (<see cref="LobbyKeys.Kicked"/>, #71), judged with <see cref="KickMarks.SentAway"/>.</summary>
    public IReadOnlyList<string> KickedMarks { get; init; } = Array.Empty<string>();

    /// <summary>The room speaks a newer protocol than this build: only title/host/members are trusted.</summary>
    public bool NeedsNewerLounge => Protocol > LobbyKeys.ProtocolVersion;

    public int FreeSlots => Math.Max(0, MaxMembers - Members);
}
