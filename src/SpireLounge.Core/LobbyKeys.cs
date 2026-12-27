namespace SpireLounge.Core;

/// <summary>
/// Steam lobby metadata keys written by a Lounge host (design doc §5.2).
/// Every key starts with "sl." so the namespace never collides with the game, which writes no lobby data.
/// Keys Steam can filter on server side are kept short and plain.
/// </summary>
public static class LobbyKeys
{
    /// <summary>Protocol version this build writes and fully understands.</summary>
    public const int ProtocolVersion = 1;

    public const string Protocol = "sl.p";
    public const string Listed = "sl.listed";

    /// <summary>The room's join code (<see cref="RoomCode"/>). Added in 0.3.0; older readers ignore it.</summary>
    public const string Code = "sl.code";
    public const string GameVersion = "sl.gv";
    public const string Branch = "sl.br";
    public const string Title = "sl.title";
    /// <summary>
    /// The run's mode: "standard", "daily", "custom", and since 0.42 (#124, game 0.113+) "blitz" and "dread". Older
    /// readers take a mode they don't know as unknown; they can't join anyway (another game version).
    /// </summary>
    public const string GameMode = "sl.gm";

    /// <summary>
    /// A custom run's own mode (#124, game 0.113+: the custom lobby has a mode choice): "blitz" or "dread". No key =
    /// standard (and always for a game without those modes). Written only with <c>sl.gm=custom</c>.
    /// </summary>
    public const string CustomMode = "sl.gms";
    public const string Ascension = "sl.asc";
    public const string Stage = "sl.st";
    public const string MaxMembers = "sl.max";
    public const string Members = "sl.n";
    public const string Characters = "sl.ch";
    public const string PingLocation = "sl.ping";
    public const string DbHash = "sl.db";
    public const string ModHash = "sl.mh";
    public const string ModChunkCount = "sl.mc";
    public const string ModsTruncated = "sl.mt";
    public const string Heartbeat = "sl.hb";
    public const string HostId = "sl.host";
    public const string HostName = "sl.hn";

    /// <summary>
    /// The host's character rule (<see cref="CharacterRuleCodec"/>), written whatever the visibility; no key = no rule.
    /// Added in 0.9.0 (#30); older readers ignore it.
    /// </summary>
    public const string CharacterRule = "sl.rule";

    /// <summary>
    /// The seat (slotId, 0 = host) the next player to join gets: the lowest free one (#31). Lets a joining Lounge judge
    /// a fixed-seat rule for its own seat. Written for new-run lobbies with a free seat; added in 0.11.0.
    /// </summary>
    public const string NextSeat = "sl.seat";

    /// <summary>
    /// Whether the host lets [Quick Join] (random matching) bring players in (#25): "1" or "0". No key = allowed (a host
    /// older than 0.14.0). Players can still join from the list or with the code either way.
    /// </summary>
    public const string RandomMatch = "sl.rm";

    /// <summary>
    /// Whether the host takes players whose multiplayer ascension unlock is below the room's (#58): "1" or "0". No key =
    /// no (a host older than 0.21.0): such players are blocked (✖ ascension locked). When on, the room keeps the host's
    /// ascension for everyone: the Lounge stops the game from lowering it to the lowest unlock among the players.
    /// </summary>
    public const string AllowLowerUnlock = "sl.al";

    /// <summary>
    /// Each player's highest multiplayer ascension unlock, in seat order (#58): "&lt;steam id&gt;:&lt;0–10&gt;,…". Names come
    /// from Steam. Written for new-run lobbies; added in 0.21.0.
    /// </summary>
    public const string MemberUnlocks = "sl.pa";

    /// <summary>
    /// Steam lobby <b>member</b> data (not lobby data): the player's game language, a <c>LocManager</c> code ("kor",
    /// "eng", …), written by every Lounge player into the lobby they are in (#65). Only members can read member data,
    /// so the host gathers it into <see cref="MemberLanguages"/> for the list. Added in 0.23.0.
    /// </summary>
    public const string MemberLanguage = "sl.lang";

    /// <summary>
    /// Each player's game language (#65): "&lt;steam id&gt;:&lt;code&gt;,…", seat order (host first). Written by the host from
    /// its own language and the players' <see cref="MemberLanguage"/>; players without the key are left out. Added in 0.23.0.
    /// </summary>
    public const string MemberLanguages = "sl.pl";

    /// <summary>
    /// Steam lobby <b>member</b> data: the country the player shows (#77), an ISO 3166-1 alpha-2 code ("KR") — Steam's
    /// country by default, or one the player chose. A player who chose "don't show" writes no value (an earlier one is
    /// cleared). Gathered by the host into <see cref="MemberCountries"/>. Added in the build of #77.
    /// </summary>
    public const string MemberCountry = "sl.cc";

    /// <summary>
    /// Each player's country (#77): "&lt;steam id&gt;:&lt;CC&gt;,…", seat order (host first), like <see cref="MemberLanguages"/>.
    /// Players who show none are left out. A new key, so readers older than #77 never see it.
    /// </summary>
    public const string MemberCountries = "sl.pc";

    /// <summary>
    /// The players the host sent away from this room (#71), as marks only (<see cref="KickMarks"/>): "a1b2c3d4,…",
    /// newest last. A player whose own mark is on it sees the room as ✖ "sent away" before trying to join. No key =
    /// nobody (or a host older than the build that added it); the host's handshake check still turns them away.
    /// </summary>
    public const string Kicked = "sl.kick";

    /// <summary>
    /// The room's "ask the host" lobby (#66 B): the Steam id of an Invisible lobby the host opened next to the game lobby,
    /// where players who haven't joined can talk with the host (<see cref="Chat.AskChat"/>). No key = the host takes no
    /// questions (friends only, a run started, the option off, or a host older than #66).
    /// </summary>
    public const string ChatLobby = "sl.chat";

    /// <summary>
    /// Lobby data on the Lounge's own chat lobbies (#66): "ask" (a room's ask lobby, B) or "chat" (a language chat room, C);
    /// "wait" on the lobby of players waiting for a room (#199).
    /// A game lobby has no such key. Chat lobbies never carry <see cref="Listed"/>, so the room list never shows them.
    /// </summary>
    public const string Kind = "sl.kind";

    /// <summary>Lobby data on a language chat room (#66 C): its language code ("kor"). Same name as the member data key, another namespace.</summary>
    public const string ChatLanguage = "sl.lang";

    /// <summary>
    /// Lobby data on a waiting lobby (#199, <see cref="WaitLobbies"/>, <c>sl.kind=wait</c>): how many wait on each game
    /// version, "v0.115.0=3,v0.111.1=2", written by its owner.
    /// </summary>
    public const string WaitCounts = "sl.wn";

    /// <summary>
    /// Member data in a waiting lobby (#199): what this player waits for (<see cref="WaitAdCodec"/>). Their ping location
    /// goes beside it under <see cref="PingLocation"/>.
    /// </summary>
    public const string MemberWait = "sl.w";

    /// <summary>Lobby data on an ask lobby (#66 B): the game lobby it belongs to, so a guest can tell it is the right one.</summary>
    public const string AskRoom = "sl.room";

    /// <summary>
    /// The Lounge's seats (#122, <see cref="SeatTable"/>): Steam ids by seat, empty for an empty seat — "7656…,,7656…".
    /// Written by the host's Lounge for new standard and custom lobbies, whatever the rule (so moves survive turning the
    /// rule off and on). The character rule's fixed seats mean these seats. No key = the game's slotIds (a host older
    /// than #122). Like <see cref="MemberUnlocks"/>, only ids of players in the lobby.
    /// </summary>
    public const string Seats = "sl.seats";

    /// <summary>
    /// Swaps waiting for an answer (#122): "&lt;asker&gt;:&lt;asked&gt;:&lt;number&gt;,…", written by the host's Lounge only
    /// (a player is asked only through it, never straight from another player's member data). No key = none.
    /// </summary>
    public const string SeatOffers = "sl.swap";

    /// <summary>Member data (#122): "1" = this player's Lounge can ask for seats and answer swaps.</summary>
    public const string MemberSeatAware = "sl.sv";

    /// <summary>Member data (#122): a seat request, "&lt;seat 0–7&gt;.&lt;number&gt;" (<see cref="SeatWire.Want"/>); empty = none / taken back.</summary>
    public const string MemberSeatWant = "sl.sw";

    /// <summary>Member data (#122): an answer to a swap, "&lt;asker&gt;.&lt;number&gt;.&lt;1|0&gt;" (<see cref="SeatWire.Answer"/>).</summary>
    public const string MemberSeatAnswer = "sl.swa";

    /// <summary>
    /// The room's chat switch (#151, <see cref="Chat.RoomChat"/>): "1" or "0". One switch for the room chat (waiting room
    /// and run, the game lobby's own Steam chat) and "ask the host" (<see cref="ChatLobby"/>). A new room is off. No key =
    /// on (a host older than #151, or a lobby without Lounge data): the room chat works as it did.
    /// </summary>
    public const string RoomChat = "sl.rc";

    /// <summary>Mod list chunks are "sl.m0", "sl.m1", …</summary>
    public static string ModChunk(int index) => "sl.m" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Upper bound for chunk keys a reader will look at.</summary>
    public const int MaxModChunks = 4;
}

/// <summary>Limits that keep a lobby under Steam's measured caps (M0: 4096 bytes per value, ~8 KB per lobby).</summary>
public static class LobbyLimits
{
    public const int TitleMaxChars = 40;
    public const int HostNameMaxChars = 32;
    public const int MaxCharacters = 8;
    public const int ModChunkMaxBytes = 4000;
    public const int ModListMaxBytes = 6000;
    public const int PingLocationMaxBytes = 512;

    /// <summary>Most entries a reader takes from <see cref="LobbyKeys.MemberUnlocks"/> (never more than the room's max players).</summary>
    public const int MaxMemberUnlocks = 16;

    /// <summary>A room whose heartbeat is older than this is treated as abandoned and hidden.</summary>
    public const int HeartbeatStaleSeconds = 180;

    /// <summary>How often the host refreshes the heartbeat and ping location.</summary>
    public const int HeartbeatIntervalSeconds = 60;
}
