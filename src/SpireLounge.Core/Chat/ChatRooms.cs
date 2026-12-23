using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core.Chat;

/// <summary>Which conversation a chat tab is (#66).</summary>
public enum ChatChannelKind
{
    /// <summary>The waiting room and run chat: the game's own Steam lobby (#64, research #61 method A).</summary>
    Room,

    /// <summary>"Ask the host" (#66 B): a room's Invisible ask lobby, the host and the players asking before they join.</summary>
    Ask,

    /// <summary>The Lounge chat room for a language (#66 C): an Invisible lobby per language, sharded at 250.</summary>
    Lounge,
}

/// <summary>A language chat room Steam's search returned (#66 C), read from its lobby data.</summary>
public sealed record ChatLobbyFound(ulong LobbyId, string Language, int Members, int MaxMembers, int Protocol);

/// <summary>
/// The Lounge chat rooms (#66 C, research #61 §3.3): one Invisible lobby per language (<c>sl.kind=chat</c>,
/// <c>sl.lang</c>, <c>sl.p</c>), never <c>sl.listed</c>, so the room list never shows it. Anyone in the Lounge screen
/// joins the room of their main language (or one they pick). There is no server: whoever finds none makes one, and
/// two made at the same moment merge — everyone in the smaller one (same size: the larger id) moves to the other.
/// A room holds <see cref="MaxMembers"/> (Steam's limit); when every room of a language is full the next player makes
/// another (a shard), and shards that could not fit together are never merged.
/// Moderation: each player's own blocks only — Lounge block, Steam block, Steam's text filter and
/// the flood limits. No votes, no owner powers.
/// </summary>
public static class LoungeChatRooms
{
    /// <summary>Steam: "A single lobby can have up to 250 users in it."</summary>
    public const int MaxMembers = 250;

    /// <summary>The format of a chat room's lobby data (<c>sl.p</c>). A room of another value is left alone.</summary>
    public const int Protocol = 1;

    public const string Kind = "chat";

    /// <summary>Rooms read per search (Steam's own cap is 50).</summary>
    public const int SearchResults = 50;

    /// <summary>How often a player in a room looks for a room to merge into.</summary>
    public const int MergeCheckSeconds = 60;

    /// <summary>A room this player may be in: this language, our format, a sane size.</summary>
    public static bool Usable(ChatLobbyFound room, string language) =>
        room.LobbyId != 0 && room.Protocol == Protocol && room.Language == language &&
        room.MaxMembers is > 0 and <= MaxMembers && room.Members >= 0;

    /// <summary>
    /// The room to join for <paramref name="language"/>: the fullest one with a free place (same size: the smaller id,
    /// so everyone picks the same). Null = none: make one. Empty rooms (a member count of 0, Steam's search lagging
    /// behind a room that just emptied) are skipped.
    /// </summary>
    public static ChatLobbyFound? Pick(IEnumerable<ChatLobbyFound> found, string language) =>
        found.Where(r => Usable(r, language) && r.Members > 0 && r.Members < r.MaxMembers)
            .OrderByDescending(r => r.Members).ThenBy(r => r.LobbyId).FirstOrDefault();

    /// <summary>
    /// While in <paramref name="mine"/> (<paramref name="mineMembers"/> people, me included): the room to move to, or
    /// null to stay. A room is better when it has more people, or as many and a smaller id; and everyone here must fit
    /// there too — so two shards are never merged, and both sides of a pair agree who moves.
    /// </summary>
    public static ChatLobbyFound? MoveTo(ulong mine, int mineMembers, IEnumerable<ChatLobbyFound> found, string language) =>
        found.Where(r => r.LobbyId != mine && Usable(r, language) && r.Members > 0 && r.Members + Math.Max(1, mineMembers) <= r.MaxMembers)
            .Where(r => r.Members > mineMembers || (r.Members == mineMembers && r.LobbyId < mine))
            .OrderByDescending(r => r.Members).ThenBy(r => r.LobbyId).FirstOrDefault();
}

/// <summary>
/// "Ask the host" (#66 B, research #61 §3.2 method B): the host of a public room (Lounge or code only) opens an
/// Invisible lobby next to the game lobby (<see cref="MaxMembers"/> places) and writes its id into <c>sl.chat</c>. A
/// player who hasn't joined presses [Ask the Host] in the room's detail and talks with the host there. Only the host
/// and those asking are in it: players in the room use the room chat.
/// <list type="bullet">
/// <item>Open while the room is public and waiting (not friends only — friends can just join; not during a run) and the
/// host's option is on. It closes with the room: the run starts, the room goes friends only, the option is turned off,
/// or the host leaves (Steam then makes someone else the owner: guests see that and leave).</item>
/// <item>The host sends someone away from the name menu: a <see cref="ChatKind.Kick"/> line makes them leave, and the
/// host drops their lines and sends them away again if they come back. Players sent away from the game room
/// (<c>sl.kick</c>), and people the host blocked (Lounge or Steam), are sent away as soon as they come in.</item>
/// </list>
/// </summary>
public static class AskChat
{
    /// <summary>The host and up to 15 people asking at once.</summary>
    public const int MaxMembers = 16;

    public const string Kind = "ask";

    /// <summary>Whether the host keeps an ask lobby open now.</summary>
    public static bool HostShouldOpen(bool option, RoomVisibility visibility, bool inRun, bool lobbyAlive) =>
        option && lobbyAlive && !inRun && visibility.IsPublic();

    /// <summary>
    /// The host's check on someone in the ask lobby: true = send them away. Never the host.
    /// </summary>
    public static bool TurnAway(ulong member, ulong host, Func<ulong, bool> sentAway, Func<ulong, bool> blocked) =>
        member != 0 && member != host && (sentAway(member) || blocked(member));

    /// <summary>
    /// A guest's check on the lobby it is in: it is the ask lobby of <paramref name="gameLobby"/> and the room's host
    /// still owns it. False = leave (the host left and Steam handed the lobby to someone else, or it isn't one).
    /// </summary>
    public static bool StillTheHosts(string kind, ulong askRoom, ulong owner, ulong gameLobby, ulong host) =>
        kind == Kind && askRoom == gameLobby && host != 0 && owner == host;

    /// <summary>
    /// Whether a received <see cref="ChatKind.Kick"/> / <see cref="ChatKind.Closed"/> line counts: only the lobby
    /// owner's (anyone else could otherwise send people away).
    /// </summary>
    public static bool FromOwner(ulong sender, ulong owner) => sender != 0 && sender == owner;

    /// <summary>
    /// #151: a guest's check on a <see cref="ChatKind.Kick"/> / <see cref="ChatKind.Closed"/> line — it counts
    /// when the room's host sent it. Steam names the sender, so nobody else can; and unlike <see cref="FromOwner"/> it
    /// still holds when the host has just left and Steam handed the lobby to the guest before the line arrived (the
    /// host closing the questions sends Closed, then leaves).
    /// </summary>
    public static bool FromRoomHost(ulong sender, ulong roomHost) => sender != 0 && sender == roomHost;

    /// <summary>How long a guest waits, once the host no longer owns the ask lobby, for the host's Closed line.</summary>
    public const long HostGoneGraceMs = 3000;

    /// <summary>
    /// #151: the guest ends the question as "host left" only when the host has not owned the ask lobby for
    /// <see cref="HostGoneGraceMs"/> (<paramref name="lostAtMs"/>: when that was first seen, -1 = the host owns it) —
    /// a Closed line that comes meanwhile ends it as "questions closed".
    /// </summary>
    public static bool HostGone(long lostAtMs, long nowMs) => lostAtMs >= 0 && nowMs - lostAtMs >= HostGoneGraceMs;
}
