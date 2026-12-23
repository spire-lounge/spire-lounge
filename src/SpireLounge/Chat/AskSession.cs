using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SpireLounge.Core;
using SpireLounge.Core.Chat;
using SpireLounge.Host;
using SpireLounge.Localization;
using SpireLounge.UI;

namespace SpireLounge.Chat;

/// <summary>
/// "Ask the host" (#66 B, <see cref="AskChat"/>): the host's side opens and closes the room's ask lobby with the room;
/// a player's side joins it from the room detail's [Ask the Host] and leaves it once they join a game or leave the
/// Lounge. One ask conversation at a time (<see cref="ChatSession.Ask"/>). Main thread only.
/// </summary>
internal static class AskSession
{
    /// <summary>The host sends the same person away again at most this often while they stay.</summary>
    private const long KickRepeatMs = 5000;

    private static bool _busy;
    private static int _generation;
    private static readonly Dictionary<ulong, long> LastKick = new();

    /// <summary>Rooms whose host sent this player away from the ask lobby (this game session): no [Ask the Host] there.</summary>
    private static readonly HashSet<ulong> SentMeAway = new();

    private static ChatChannel? Channel => ChatSession.Ask;

    // ───────────────────────────── both sides: following the screen ─────────────────────────────

    public static void Tick(ChatScreen screen)
    {
        if (Channel is { IAmHost: false } guest) TickGuest(guest, screen);
        TickHost(screen);
        if (Channel is { } c && c.Lobby != 0) ChatLobbies.PublishMe(c.Lobby);
    }

    // ───────────────────────────── the host ─────────────────────────────

    private static void TickHost(ChatScreen screen)
    {
        HostSession? s = HostSession.Current;
        bool want = screen == ChatScreen.Lobby && s != null && s.Lobby.IsAlive && s.Lobby.LobbyId.m_SteamID == ChatSession.Room.Lobby &&
            RoomChat.HostTakesQuestions(ChatSession.Settings.Enabled, s.RoomChat, s.Visibility, inRun: false, lobbyAlive: true); // #151: the room's switch
        ChatChannel? mine = Channel is { IAmHost: true } c ? c : null;

        if (mine != null && (!want || mine.RoomLobby != s!.Lobby.LobbyId.m_SteamID))
        {
            CloseHost(mine, screen == ChatScreen.Run ? "run started" : "room closed, friends only, room chat off or chat off");
            mine = null;
        }
        if (want && mine == null && !_busy && Channel == null) OpenHost(s!);
        if (mine != null && mine.Lobby != 0)
        {
            mine.Hidden = mine.Log.All.Count == 0 && ChatLobbies.MemberCount(mine.Lobby) <= 1;
            TurnAwayEveryone(mine, s!);
        }
    }

    private static async void OpenHost(HostSession session)
    {
        _busy = true;
        int generation = ++_generation;
        ulong room = session.Lobby.LobbyId.m_SteamID;
        try
        {
            var data = new Dictionary<string, string>
            {
                [LobbyKeys.Protocol] = LoungeChatRooms.Protocol.ToString(CultureInfo.InvariantCulture),
                [LobbyKeys.Kind] = AskChat.Kind,
                [LobbyKeys.AskRoom] = room.ToString(CultureInfo.InvariantCulture),
            };
            ulong lobby = await ChatLobbies.CreateAsync(AskChat.MaxMembers, data, "ask, host");
            if (lobby == 0) return;
            if (generation != _generation || !ReferenceEquals(HostSession.Current, session) || !session.Lobby.IsAlive || Channel != null)
            {
                ChatLobbies.Leave(lobby, "ask, host (room changed meanwhile)");
                return;
            }
            var channel = new ChatChannel(ChatChannelKind.Ask) { IAmHost = true, RoomLobby = room, RoomHost = ChatSteam.Me, Lobby = lobby, Hidden = true };
            ChatSession.SetAsk(channel, select: false);
            session.SetChatLobby(lobby);
            LoungeLog.Info($"ask: room {room} takes questions in {lobby}");
        }
        catch (Exception e)
        {
            LoungeLog.Error("ask: could not open the ask lobby: " + e);
        }
        finally
        {
            _busy = false;
        }
    }

    private static void CloseHost(ChatChannel channel, string why)
    {
        _generation++;
        if (channel.Lobby != 0)
        {
            ChatSteam.Send(channel.Lobby, ChatWire.EncodeClosed());
            LeaveSoon(channel.Lobby); // #151: the Closed line goes out before the guests see the host leave
        }
        if (HostSession.Current is { } s && s.ChatLobby == channel.Lobby && s.Lobby.IsAlive) s.SetChatLobby(0);
        channel.Lobby = 0;
        LastKick.Clear();
        ChatSession.SetAsk(null, select: false);
        LoungeLog.Info($"ask: closed the room's ask lobby ({why})");
    }

    /// <summary>How long the host stays in a closed ask lobby, so the Closed line reaches the guests first (#151).</summary>
    private const int LeaveAfterClosedMs = 1000;

    private static async void LeaveSoon(ulong lobby)
    {
        try
        {
            await System.Threading.Tasks.Task.Delay(LeaveAfterClosedMs);
        }
        catch (Exception e)
        {
            LoungeLog.Warn("ask: waiting to leave the closed ask lobby failed: " + e.Message);
        }
        ChatLobbies.Leave(lobby, "ask, host");
    }

    /// <summary>
    /// People who must not be in the host's ask lobby (sent away from it or from the room, blocked in the Lounge or on
    /// Steam) are sent away; again every few seconds while they stay (a client without the Lounge's kick, or a newer
    /// arrival who missed the line).
    /// </summary>
    private static void TurnAwayEveryone(ChatChannel channel, HostSession session)
    {
        ulong me = ChatSteam.Me;
        foreach (ulong member in ChatSteam.Members(channel.Lobby))
        {
            if (!AskChat.TurnAway(member, me, id => channel.SentAway.Contains(id) || session.Kicked.Contains(id), ChatSession.IsMuted)) continue;
            long now = ChatSession.NowMs;
            if (LastKick.TryGetValue(member, out long at) && now - at < KickRepeatMs) continue;
            LastKick[member] = now;
            ChatSteam.Send(channel.Lobby, ChatWire.EncodeKick(member));
            LoungeLog.Info($"ask: sent {member} away from the ask lobby");
        }
    }

    /// <summary>The host can send this person away from the questions (the name menu on a question's line).</summary>
    public static bool CanSendAway(ChatChannel channel, ulong person) =>
        channel.IAmHost && channel.Lobby != 0 && person != 0 && person != ChatSteam.Me;

    /// <summary>The host sends <paramref name="person"/> away from the ask lobby; <paramref name="block"/>: blocks them too.</summary>
    public static void SendAway(ChatChannel channel, ulong person, bool block, PersonTag? seen)
    {
        if (!CanSendAway(channel, person)) return;
        channel.SentAway.Add(person);
        LastKick[person] = ChatSession.NowMs;
        ChatSteam.Send(channel.Lobby, ChatWire.EncodeKick(person));
        if (block) BlockListStore.Block(person, BlockScope.Always, BlockSource.Kick, seen); // as the room's [Send Away and Block] (#72)
        string name = ChatSteam.Name(person);
        ChatSession.Notice(channel, LoungeText.Format("ROOMCHAT.sentAwayByMe", ("name", name.Length > 0 ? name : LoungeText.Get("CHAT.unknown"))), person);
        LoungeLog.Info($"ask: host sent {person} away{(block ? " and blocked them" : "")}");
    }

    /// <summary>Someone came into or left the host's ask lobby: a line for the host (and a nudge on the folded button).</summary>
    public static void OnMemberChanged(ulong lobby, ulong person, bool entered)
    {
        if (Channel is not { IAmHost: true } channel || channel.Lobby != lobby || person == ChatSteam.Me) return;
        if (ChatSession.IsMutedIn(channel, person) || (HostSession.Current?.Kicked.Contains(person) ?? false)) return; // sent away at the next tick, quietly
        string name = ChatSteam.Name(person);
        if (name.Length == 0) name = LoungeText.Get("CHAT.unknown");
        channel.Hidden = false;
        ChatSession.Notice(channel, LoungeText.Format(entered ? "ROOMCHAT.askerCame" : "ROOMCHAT.askerLeft", ("name", name)), person);
    }

    // ───────────────────────────── a player asking ─────────────────────────────

    /// <summary>
    /// [Ask the Host] shows for <paramref name="room"/>: its chat switch is on (#151) and it takes questions, it isn't
    /// mine, and its host didn't send me away.
    /// </summary>
    public static bool CanAsk(RoomInfo room) =>
        RoomChat.CanAsk(room, ChatSteam.Me, SentMeAway.Contains(room.LobbyId), ChatSession.Settings.Enabled);

    /// <summary>This player's host sent them away from <paramref name="roomLobby"/>'s questions.</summary>
    public static bool WasSentAway(ulong roomLobby) => SentMeAway.Contains(roomLobby);

    /// <summary>Asking in this room now (the conversation is open, not ended).</summary>
    public static bool IsAsking(ulong roomLobby) => Channel is { IAmHost: false, Ended: false } c && c.RoomLobby == roomLobby;

    /// <summary>
    /// [Ask the Host]: joins the room's ask lobby and opens the chat on its tab. Asking in another room ends that one
    /// first (one ask lobby at a time).
    /// </summary>
    public static void Start(RoomInfo room, string title)
    {
        if (!CanAsk(room)) return;
        if (Channel is { IAmHost: false } c && c.RoomLobby == room.LobbyId && !c.Ended)
        {
            ChatSession.Select(c);
            ChatWindow.Instance?.Open(edit: true);
            return;
        }
        if (Channel is { IAmHost: false } old) LeaveGuest(old, null);
        if (Channel is { IAmHost: true }) return; // hosting: no asking elsewhere meanwhile

        var channel = new ChatChannel(ChatChannelKind.Ask) { RoomLobby = room.LobbyId, RoomHost = room.HostSteamId, RoomTitle = title };
        ChatSession.SetAsk(channel, select: true);
        channel.ConnectingNote = ChatSession.Notice(channel, LoungeText.Get("ROOMCHAT.connecting")).Seq;
        ChatWindow.Instance?.Open(edit: true);
        JoinGuest(channel, room.ChatLobby);
    }

    private static async void JoinGuest(ChatChannel channel, ulong lobby)
    {
        int generation = ++_generation;
        bool ok = await ChatLobbies.JoinAsync(lobby, "ask");
        if (generation != _generation || !ReferenceEquals(Channel, channel))
        {
            if (ok) ChatLobbies.Leave(lobby, "ask (closed meanwhile)");
            return;
        }
        if (!ok)
        {
            End(channel, "ROOMCHAT.askFailed");
            return;
        }
        ulong owner = ChatSteam.Owner(lobby);
        if (!AskChat.StillTheHosts(ChatLobbies.Data(lobby, LobbyKeys.Kind), LobbyCodec.ParseLobbyId(ChatLobbies.Data(lobby, LobbyKeys.AskRoom)), owner, channel.RoomLobby, channel.RoomHost))
        {
            ChatLobbies.Leave(lobby, "ask (not the room's)");
            End(channel, "ROOMCHAT.askFailed");
            return;
        }
        channel.Lobby = lobby;
        DropConnectingNote(channel);
        // #90: no greeting line; the tab, the title and the head note ("Host + askers only") say where this is.
        LoungeLog.Info($"ask: asking room {channel.RoomLobby}'s host in {lobby}");
    }

    private static void TickGuest(ChatChannel channel, ChatScreen screen)
    {
        // Joined a game (that room or another), went into a run, or left the Lounge: the question is over.
        if (screen != ChatScreen.Lounge)
        {
            LeaveGuest(channel, screen == ChatScreen.Lobby ? "joined a game" : "left the Lounge");
            return;
        }
        // The host left (Steam handed the lobby to someone else, or it is gone). #151: not at once — the host
        // closing the questions (run, friends only, the room's chat switch) sends Closed and then leaves, and Steam may
        // tell of the new owner before the line: wait a moment for it, so the note says "questions closed".
        if (channel.Ended || channel.Lobby == 0) return;
        if (ChatSteam.Owner(channel.Lobby) == channel.RoomHost)
        {
            channel.HostLostAtMs = -1;
            return;
        }
        if (channel.HostLostAtMs < 0) channel.HostLostAtMs = ChatSession.NowMs;
        if (AskChat.HostGone(channel.HostLostAtMs, ChatSession.NowMs)) End(channel, "ROOMCHAT.hostGone");
    }

    /// <summary>A Kick / Closed line in an ask lobby (only the room's host's count).</summary>
    public static void OnControl(ChatChannel channel, ulong sender, ChatDecoded line)
    {
        if (channel.IAmHost || channel.Ended) return;
        // #151: the room's host's line, whoever owns the lobby by now (the host may have just left after it).
        if (!AskChat.FromRoomHost(sender, channel.RoomHost)) return;
        if (line.Kind == ChatKind.Closed)
        {
            End(channel, "ROOMCHAT.closedByHost");
        }
        else if (line.Kind == ChatKind.Kick && ChatWire.KickTarget(line) == ChatSteam.Me)
        {
            SentMeAway.Add(channel.RoomLobby);
            End(channel, "ROOMCHAT.sentAwayMe");
        }
    }

    /// <summary>The conversation is over: leave the lobby, keep the lines with a last note; the tab stays until closed.</summary>
    private static void End(ChatChannel channel, string noticeKey)
    {
        if (channel.Lobby != 0) ChatLobbies.Leave(channel.Lobby, "ask");
        channel.Lobby = 0;
        channel.Ended = true;
        DropConnectingNote(channel);
        ChatSession.Notice(channel, LoungeText.Get(noticeKey));
        ChatSession.SetAsk(channel, select: false); // the tab redraws as ended
        LoungeLog.Info($"ask: conversation about room {channel.RoomLobby} ended ({noticeKey})");
    }

    /// <summary>Leaves the ask conversation and closes its tab (the tab's [Leave], or the screen moved on).</summary>
    public static void LeaveGuest(ChatChannel channel, string? why)
    {
        if (channel.IAmHost) return;
        _generation++;
        if (channel.Lobby != 0) ChatLobbies.Leave(channel.Lobby, "ask");
        channel.Lobby = 0;
        channel.Ended = true;
        if (ReferenceEquals(Channel, channel)) ChatSession.SetAsk(null, select: false);
        LoungeLog.Info($"ask: left the questions about room {channel.RoomLobby}{(why != null ? $" ({why})" : "")}");
    }

    /// <summary>#85 (test-037): "Connecting..." goes once the ask lobby answered (joined, or failed).</summary>
    private static void DropConnectingNote(ChatChannel channel)
    {
        if (channel.ConnectingNote == 0) return;
        channel.Log.Remove(channel.ConnectingNote);
        channel.ConnectingNote = 0;
    }

    /// <summary>For the autotest kit: which rooms sent me away.</summary>
    public static IReadOnlyCollection<ulong> SentMeAwayRooms => SentMeAway.ToList();
}
