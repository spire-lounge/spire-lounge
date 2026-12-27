namespace SpireLounge.Core.Chat;

/// <summary>
/// The room's chat switch (#151): off by default, the host's to turn on, and "ask the host" goes
/// with it. One switch, set by the host in [Host a Room] and
/// [Hosting Settings], turns on or off both
/// <list type="bullet">
/// <item>the room chat (the waiting room's and the run's "Room" tab, <see cref="ChatChannelKind.Room"/>), and</item>
/// <item>"ask the host" (<see cref="AskChat"/>: the host opens no ask lobby, so the room detail has no [Ask the Host]).</item>
/// </list>
/// Off until the host turns it on (many players talk by drawing on the map). The next [Host a Room] starts with the last
/// room's switch (#205, <see cref="LastRoom"/>), and the same room reopened after [Apply and Quit] keeps it. It travels as
/// <see cref="LobbyKeys.RoomChat"/>; no key = on, so a room of an older Lounge (or a lobby without Lounge data) chats as
/// before. Each receiver judges for itself: room lines that arrive while the switch is off are dropped. The Lounge chat
/// rooms (#66 C) are outside any room and stay.
/// </summary>
public static class RoomChat
{
    /// <summary>A new room starts with the room chat off, unless [Host a Room] remembers it on (#205).</summary>
    public const bool NewRoom = false;

    /// <summary>The value written to <see cref="LobbyKeys.RoomChat"/>.</summary>
    public static string Wire(bool on) => on ? "1" : "0";

    /// <summary>
    /// The switch as a lobby's data says: only "0" is off. No key (empty), "1" or anything else is on: a host older than
    /// #151 never wrote it, and those rooms had the room chat.
    /// </summary>
    public static bool Read(string? value) => value != "0";

    /// <summary>
    /// The switch for the room chat on <paramref name="lobby"/>: the host's own value while this player hosts it (no wait
    /// for Steam to echo the data), else the lobby's data (<see cref="Read"/>). Off when there is no lobby.
    /// </summary>
    public static bool IsOn(ulong lobby, bool? hostValue, string? lobbyData) =>
        lobby != 0 && (hostValue ?? Read(lobbyData));

    /// <summary>
    /// Whether the "Room" tab is there: a lobby whose switch is on, and in a run only when the player's own "chat during
    /// runs" is on. (The player's "use chat" comes on top, as for every tab.)
    /// </summary>
    public static bool TabShows(ulong lobby, bool switchOn, bool inRun, bool chatInRuns) =>
        lobby != 0 && switchOn && (!inRun || chatInRuns);

    /// <summary>
    /// Whether a line that arrived in <paramref name="kind"/> counts: room lines only while the room's switch is on. The
    /// receiver decides, so a sender that ignores the switch (an older Lounge, a modified one) isn't shown.
    /// </summary>
    public static bool Accepts(ChatChannelKind kind, bool switchOn) => kind != ChatChannelKind.Room || switchOn;

    /// <summary>
    /// Whether the host keeps an ask lobby open now (#66 B): the player uses chat, the room's switch is on, and
    /// <see cref="AskChat.HostShouldOpen"/> (public, waiting, alive).
    /// </summary>
    public static bool HostTakesQuestions(bool chatEnabled, bool switchOn, RoomVisibility visibility, bool inRun, bool lobbyAlive) =>
        AskChat.HostShouldOpen(chatEnabled && switchOn, visibility, inRun, lobbyAlive);

    /// <summary>
    /// Whether [Ask the Host] shows for <paramref name="room"/>: its switch is on and it has an ask lobby, its host is
    /// known and isn't me, the host didn't send me away from its questions, and I use chat.
    /// </summary>
    public static bool CanAsk(RoomInfo room, ulong me, bool sentMeAway, bool chatEnabled) =>
        room.RoomChat && room.ChatLobby != 0 && room.HostSteamId != 0 && room.HostSteamId != me && !sentMeAway && chatEnabled;
}
