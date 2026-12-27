using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Transport.Steam;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Runs;
using SpireLounge.Core;
using SpireLounge.Core.Chat;
using SpireLounge.Game;
using SpireLounge.Host;
using SpireLounge.Localization;
using SpireLounge.UI;
using Callback = Steamworks.Callback<Steamworks.LobbyChatMsg_t>;
using LobbyChatMsg_t = Steamworks.LobbyChatMsg_t;

namespace SpireLounge.Chat;

/// <summary>Which screen the chat is on (#66): it decides the placement and which conversations exist.</summary>
internal enum ChatScreen
{
    /// <summary>Anywhere else: the chat doesn't show.</summary>
    None,

    /// <summary>A waiting-room screen (any of the six).</summary>
    Lobby,

    /// <summary>A run.</summary>
    Run,

    /// <summary>The Lounge's room list on top.</summary>
    Lounge,
}

/// <summary>
/// The chat (#64, #66): the conversations the player is in, and their lines and options. The window
/// (<see cref="ChatWindow"/>) only draws it. Main thread only (Steam callbacks run there too).
/// <list type="bullet">
/// <item><b>Room</b> (#64, research #61 method A): the game's own Steam lobby carries it as lobby chat, which the game
/// never reads — no new lobby, server or game message, no effect on vanilla players. <see cref="Poll"/> follows the
/// lobby the player is in (a waiting-room screen's, or the run's). Only while the room's chat switch is on (#151,
/// <see cref="RoomChat"/>; a new room is off).</item>
/// <item><b>Ask the host</b> (#66 B, <see cref="AskSession"/>) and the <b>Lounge chat room</b> (#66 C,
/// <see cref="LoungeChatSession"/>): Invisible Steam lobbies of the Lounge's own, opened and left by those classes.</item>
/// </list>
/// Each conversation is a <see cref="ChatChannel"/> (a tab); lines go to the selected one (<see cref="Current"/>).
/// </summary>
internal static class ChatSession
{
    /// <summary>A room left this long ago is forgotten (its lines go).</summary>
    private const long ForgetMs = 120_000;

    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static readonly ChatSendLimit SendLimit = new();
    private static readonly ChatLog NoLog = new();
    private static Callback? _callback;
    private static ChatSettings? _settings;
    private static long _goneSince = -1;
    private static ChatChannel? _current;
    private static string _channelsKey = "";

    public static long NowMs => Clock.ElapsedMilliseconds;

    /// <summary>The room chat (#64): the game's lobby.</summary>
    public static ChatChannel Room { get; } = new(ChatChannelKind.Room);

    /// <summary>"Ask the host" (#66 B): the host's own ask lobby, or the one this player is asking in. At most one.</summary>
    public static ChatChannel? Ask { get; private set; }

    /// <summary>The Lounge chat room (#66 C).</summary>
    public static ChatChannel? Lounge { get; private set; }

    /// <summary>The selected tab's lines (an empty log when there is none).</summary>
    public static ChatLog Log => Current?.Log ?? NoLog;

    /// <summary>The game lobby the room chat is on now; 0 = none (main menu, single player, a non-Steam game).</summary>
    public static ulong Lobby => Room.Lobby;

    /// <summary>The last lobby the room chat's log belongs to (kept a while after leaving, so a quick rejoin keeps the lines).</summary>
    public static ulong LogLobby { get; private set; }

    /// <summary>Where the chat is placed (waiting room, run, the Lounge).</summary>
    public static ChatContext Context { get; private set; }

    /// <summary>The screen the chat is on now.</summary>
    public static ChatScreen Screen { get; private set; }

    /// <summary>#85: which Lounge window is on top while <see cref="Screen"/> is the Lounge, else null.</summary>
    public static LoungeView? LoungeView { get; private set; }

    /// <summary>#172: which waiting room while <see cref="Context"/> is the lobby (Dread keeps its bottom-left corner for its best streak).</summary>
    public static LobbyScreenKind LobbyKind { get; private set; }

    /// <summary>Lines and notices this session dropped, by reason (for the log and the autotest kit).</summary>
    public static int DroppedSteamBlocked { get; private set; }
    public static int DroppedBlocked { get; private set; }
    public static int DroppedFlood { get; private set; }
    public static int DroppedOther { get; private set; }

    /// <summary>The window is open (lines arriving now in the selected tab are read, not counted as unread).</summary>
    public static bool IsOpen { get; set; }

    /// <summary>
    /// The room's chat switch (#151, <see cref="RoomChat"/>): the host's own value while this player hosts the lobby,
    /// else the lobby's <c>sl.rc</c> (no key = on). Read by <see cref="Poll"/>.
    /// </summary>
    public static bool RoomChatOn { get; private set; }

    /// <summary>Room lines dropped because the room's chat switch is off (#151).</summary>
    public static int DroppedRoomChatOff { get; private set; }

    /// <summary>The room chat is on: a lobby whose switch is on (#151), and in a run only when "chat during runs" is on.</summary>
    private static bool RoomActive => RoomChat.TabShows(Room.Lobby, RoomChatOn, Context != ChatContext.Lobby, Settings.InRun);

    /// <summary>The conversations shown as tabs, in order: room, ask, chat room.</summary>
    public static IReadOnlyList<ChatChannel> Channels
    {
        get
        {
            var list = new List<ChatChannel>(3);
            if (!Settings.Enabled || Screen == ChatScreen.None) return list;
            if (RoomActive) list.Add(Room);
            if (Ask is { Hidden: false } && Screen != ChatScreen.Run) list.Add(Ask);
            if (Lounge != null && Screen != ChatScreen.Run) list.Add(Lounge);
            return list;
        }
    }

    /// <summary>The chat shows now: chat enabled, and at least one conversation on this screen.</summary>
    public static bool Active => Channels.Count > 0;

    /// <summary>The selected tab; null when no conversation is on.</summary>
    public static ChatChannel? Current
    {
        get
        {
            IReadOnlyList<ChatChannel> channels = Channels;
            if (_current != null && channels.Contains(_current)) return _current;
            return channels.Count > 0 ? channels[0] : null;
        }
    }

    /// <summary>Lobby, context, the tabs or <see cref="Active"/> changed.</summary>
    public static event Action? RoomChanged;

    /// <summary>A line was added (also notices), to the given channel.</summary>
    public static event Action<ChatChannel, ChatEntry>? LineAdded;

    /// <summary>Options were changed (the window re-lays itself out).</summary>
    public static event Action? SettingsChanged;

    public static ChatSettings Settings => _settings ??= ChatSettings.Normalized(LoungeSettings.Current.Chat);

    public static void SaveSettings(ChatSettings s)
    {
        _settings = ChatSettings.Normalized(s);
        LoungeSettings.Current.Chat = _settings.Copy();
        LoungeSettings.Current.Save();
        Raise(SettingsChanged);
        RaiseIfChannelsChanged(force: true);
    }

    /// <summary>Once, at start-up: listens for lobby chat.</summary>
    public static void Start()
    {
        if (_callback != null) return;
        _callback = Callback.Create(OnLobbyChat);
        ChatLobbies.Start();
        ChatLobbies.MemberChanged += AskSession.OnMemberChanged;
        BlockListStore.Changed += () => Raise(SettingsChanged);
        HostSession.RoomChatChanged += () =>
        {
            // #151: the host's own tab follows the tickbox at once (players follow the lobby data at their next poll).
            ReadRoomChat();
            RaiseIfChannelsChanged(force: false);
        };
        LoungeLog.Info("chat: listening for lobby chat");
    }

    // ───────────────────────────── tabs ─────────────────────────────

    /// <summary>Selects a tab (the window shows its lines); marks it read while the window is open.</summary>
    public static void Select(ChatChannel channel)
    {
        _current = channel;
        if (IsOpen) channel.Log.MarkRead();
        RaiseIfChannelsChanged(force: true);
    }

    /// <summary>Sets the ask conversation (#66 B); null removes it. <paramref name="select"/>: show it now.</summary>
    public static void SetAsk(ChatChannel? channel, bool select)
    {
        Ask = channel;
        if (channel != null && select) _current = channel;
        RaiseIfChannelsChanged(force: true);
    }

    /// <summary>Sets the Lounge chat room (#66 C); null removes it.</summary>
    public static void SetLounge(ChatChannel? channel)
    {
        bool wasCurrent = _current != null && ReferenceEquals(_current, Lounge);
        Lounge = channel;
        if (wasCurrent && channel != null) _current = channel; // a move to another room keeps the tab selected
        RaiseIfChannelsChanged(force: true);
    }

    /// <summary>The channel whose Steam lobby is <paramref name="lobby"/>, if any.</summary>
    public static ChatChannel? ByLobby(ulong lobby)
    {
        if (lobby == 0) return null;
        if (Room.Lobby == lobby) return Room;
        if (Ask is { } a && a.Lobby == lobby) return a;
        if (Lounge is { } l && l.Lobby == lobby) return l;
        return null;
    }

    // ───────────────────────────── which screen, which lobby ─────────────────────────────

    /// <summary>
    /// Looks at the screen (the window's timer calls this a few times a second): the run's net service during a run,
    /// else the waiting-room screen on top of the main menu, else the Lounge's room list. Both host and players: the
    /// host's <see cref="SteamHost.LobbyId"/>, a player's <see cref="SteamClient.LobbyId"/> — the same Steam lobby.
    /// Then the ask and chat-room sessions follow the screen (#66).
    /// </summary>
    public static void Poll()
    {
        ulong lobby = 0;
        ChatContext context = Context;
        ChatScreen screen = ChatScreen.None;
        LoungeView? view = null;
        LobbyScreenKind kind = LobbyScreenKind.Usual;
        try
        {
            NGame? game = NGame.Instance;
            NSubmenu? top = game?.MainMenu?.SubmenuStack.Peek();
            if (game?.CurrentRunNode != null)
            {
                context = ChatContext.Run;
                screen = ChatScreen.Run;
                lobby = LobbyOf(RunManager.Instance.IsInProgress ? RunManager.Instance.NetService : null);
            }
            else if (top is { } t && LobbyScreens.IsLobbyScreen(t))
            {
                context = ChatContext.Lobby;
                screen = ChatScreen.Lobby;
                kind = LobbyScreens.IsDread(t) ? LobbyScreenKind.Dread : LobbyScreenKind.Usual;
                lobby = LobbyOf(LobbyScreens.FindLobby(t) switch
                {
                    StartRunLobby s => s.NetService,
                    LoadRunLobby l => l.NetService,
                    _ => null,
                });
            }
            else if (top is NLoungeSubmenu { Visible: true } lounge)
            {
                context = ChatContext.Lounge;
                screen = ChatScreen.Lounge;
                view = lounge.View;
            }
        }
        catch (Exception e)
        {
            LoungeLog.Warn("chat: could not read the lobby: " + e.Message);
        }

        if (lobby != 0)
        {
            _goneSince = -1;
            if (lobby != LogLobby)
            {
                Room.Log.Clear();
                Room.Flood.Clear();
                LogLobby = lobby;
                LoungeLog.Info($"chat: on lobby {lobby} ({context})");
            }
        }
        else if (LogLobby != 0)
        {
            if (_goneSince < 0) _goneSince = NowMs;
            else if (NowMs - _goneSince > ForgetMs)
            {
                Room.Log.Clear();
                LogLobby = 0;
            }
        }
        Room.Lobby = lobby;
        Context = context;
        Screen = screen;
        LoungeView = view;
        LobbyKind = kind;
        ReadRoomChat();
        TellWhoCantSee();
        if (Active) ChatPeople.NoteMyName(); // #215

        try
        {
            AskSession.Tick(screen);
            LoungeChatSession.Tick(screen);
        }
        catch (Exception e)
        {
            LoungeLog.Error("chat sessions: " + e);
        }
        RaiseIfChannelsChanged(force: false);
    }

    /// <summary>
    /// #151: the room's chat switch now. The host's session while this player hosts the lobby (a run keeps the session),
    /// else the lobby's data — a cheap local read of Steam's copy, which Steam keeps current for members.
    /// </summary>
    /// <returns>True when the switch changed.</returns>
    private static bool ReadRoomChat()
    {
        bool on;
        try
        {
            ulong lobby = Room.Lobby;
            bool? mine = HostSession.Current is { } s && s.Lobby.IsAlive && s.Lobby.LobbyId.m_SteamID == lobby ? s.RoomChat : null;
            on = RoomChat.IsOn(lobby, mine, mine == null && lobby != 0 ? ChatLobbies.Data(lobby, LobbyKeys.RoomChat) : null);
        }
        catch (Exception e)
        {
            LoungeLog.Warn("chat: could not read the room's chat switch: " + e.Message);
            on = RoomChatOn;
        }
        if (on == RoomChatOn) return false;
        RoomChatOn = on;
        if (Room.Lobby != 0) LoungeLog.Info($"chat: room chat {(on ? "on" : "off")} in lobby {Room.Lobby}");
        return true;
    }

    private static readonly ChatAudience Audience = new();
    private static long _audienceAt;

    /// <summary>#215: this member of the room has the Lounge (now, or seen with it before: see <see cref="ChatAudience"/>).</summary>
    public static bool HasLounge(ulong lobby, ulong id) => Audience.Has(lobby, id) || ChatSteam.HasLounge(lobby, id);

    /// <summary>
    /// #163: players without the Lounge can be in the room and never see its chat, so a note in the Room tab says who,
    /// once each, on every side. Looked at once a second, only while the room chat is on.
    /// </summary>
    private static void TellWhoCantSee()
    {
        if (!Settings.Enabled || !RoomActive || NowMs - _audienceAt < 1000) return;
        _audienceAt = NowMs;
        try
        {
            ulong lobby = Room.Lobby;
            foreach (ulong id in Audience.Look(lobby, ChatSteam.Me, ChatSteam.Members(lobby), m => ChatSteam.HasLounge(lobby, m), NowMs / 1000.0))
            {
                string name = ChatSteam.Name(id);
                Notice(Room, LoungeText.Format("CHAT.noLounge", ("name", name.Length > 0 ? name : LoungeText.Get("CHAT.unknown"))), id);
                LoungeLog.Info($"chat: {id} has no Lounge and doesn't see the room chat");
            }
        }
        catch (Exception e)
        {
            LoungeLog.Warn("chat: could not look at the room's players: " + e.Message);
        }
    }

    /// <summary>Raises <see cref="RoomChanged"/> when the tabs, their lobbies, the screen or <see cref="Active"/> changed.</summary>
    private static void RaiseIfChannelsChanged(bool force)
    {
        ChatChannel? current = Current;
        string key = $"{Screen}|{Context}|{LobbyKind}|{LoungeView}|{string.Join(",", Channels.Select(c => $"{c.Kind}:{c.Lobby}:{c.Ended}:{c.Language}"))}|{current?.Kind}:{current?.Lobby}";
        if (!force && key == _channelsKey) return;
        _channelsKey = key;
        Raise(RoomChanged);
    }

    private static ulong LobbyOf(INetGameService? service) => service switch
    {
        NetHostGameService { NetHost: SteamHost host } => host.LobbyId?.m_SteamID ?? 0,
        NetClientGameService { NetClient: SteamClient client } => client.LobbyId?.m_SteamID ?? 0,
        _ => 0,
    };

    // ───────────────────────────── receiving ─────────────────────────────

    private static void OnLobbyChat(LobbyChatMsg_t msg)
    {
        try
        {
            if (!Settings.Enabled || ByLobby(msg.m_ulSteamIDLobby) is not { } channel) return;
            if (channel == Room && ReadRoomChat()) RaiseIfChannelsChanged(force: false); // #151: the switch as it is now, not at the last poll
            if (channel == Room && !RoomActive)
            {
                if (!RoomChat.Accepts(channel.Kind, RoomChatOn)) DroppedRoomChatOff++; // #151: the host turned it off
                return;
            }
            if (ChatSteam.Read(channel.Lobby, (int)msg.m_iChatID) is not { } read) return;
            Receive(channel, read.Sender, read.Line);
        }
        catch (Exception e)
        {
            LoungeLog.Error("chat: could not read a line: " + e);
        }
    }

    /// <summary>One decoded line in the room chat from <paramref name="sender"/> (Steam's id). For the autotest kit's "chat_inject".</summary>
    public static void Receive(ulong sender, ChatDecoded line) => Receive(Current ?? Room, sender, line);

    /// <summary>One decoded line in <paramref name="channel"/> from <paramref name="sender"/> (Steam's id).</summary>
    public static void Receive(ChatChannel channel, ulong sender, ChatDecoded line)
    {
        if (!RoomChat.Accepts(channel.Kind, RoomChatOn))
        {
            DroppedRoomChatOff++; // #151: the receiver judges; a line into a room whose chat is off never shows
            return;
        }
        if (channel is { Kind: ChatChannelKind.Ask, IAmHost: true } && HostSession.Current is { RoomChat: false })
        {
            DroppedRoomChatOff++; // #151: a question that came in just as the host turned the room's chat off (the ask lobby closes next tick)
            return;
        }
        if (!line.IsOk)
        {
            DroppedOther++;
            if (line.Status == ChatDecodeStatus.NewerVersion) LoungeLog.Info("chat: a line from a newer Lounge was skipped");
            return;
        }
        if (line.Kind != ChatKind.Message)
        {
            // #66 B: the ask lobby's host sends someone away or closes it. Never shown as a line.
            if (channel.Kind == ChatChannelKind.Ask) AskSession.OnControl(channel, sender, line);
            else DroppedOther++;
            return;
        }
        ulong me = ChatSteam.Me;
        bool mine = sender == me;
        switch (ChatText.Sender(sender, me, BlockListStore.Current.IsBlocked, ChatSteam.IsBlocked))
        {
            case ChatSenderVerdict.Blocked:
                DroppedBlocked++;
                return;
            case ChatSenderVerdict.SteamBlocked:
                DroppedSteamBlocked++;
                return;
        }
        if (!mine && channel.IAmHost && channel.SentAway.Contains(sender))
        {
            channel.DroppedSentAway++;
            return;
        }

        ChatSettings s = Settings;
        string name = ChatSteam.Name(sender);
        if (!mine)
        {
            switch (channel.Flood.Check(sender, line.Text, NowMs))
            {
                case FloodVerdict.Paused:
                    DroppedFlood++;
                    return;
                case FloodVerdict.StartPause:
                    DroppedFlood++;
                    Notice(channel, LoungeText.Format("CHAT.paused", ("name", name.Length > 0 ? name : LoungeText.Get("CHAT.unknown")),
                        ("s", ChatFloodGuard.PauseMs / 1000)), sender);
                    LoungeLog.Info($"chat: {sender} paused for flooding ({channel.Kind})");
                    return;
            }
        }

        // #215: whom it calls, on the line as it was sent: a name Steam's filter hides, or one with an emoji in it when
        // emoji are left out, is still that person's. The color, the highlight, the sound and the badge all go by this.
        IReadOnlyList<NameSpan> named = ChatNames.Named(line.Text, () => ChatPeople.Everyone(channel));
        bool mention = !mine && ChatPeople.Everyone(channel).Where(p => p.Me).Any(p =>
            ChatNames.Mentions(line.Text, p.Name, () => ChatPeople.Everyone(channel).Where(o => !o.Me).Select(o => o.Name)));

        string text = line.Text;
        bool filtered = false;
        if (s.Filter)
        {
            (string? f, int replaced) = ChatSteam.Filter(sender, text, LoungeText.Language);
            (text, filtered) = ChatText.AfterFilter(text, f, replaced);
            named = ChatNames.Moved(named, line.Text, text) ?? ChatNames.Named(text, () => ChatPeople.Everyone(channel));
        }
        if (s.Emoji == ChatEmoji.Remove)
        {
            string whole = text;
            text = ChatText.StripEmoji(whole);
            if (text.Length == 0) return;
            named = ChatNames.Moved(named, whole, text) ?? Array.Empty<NameSpan>();
        }

        ulong host = HostOf(channel);
        ChatEntry entry = channel.Log.Add(ChatEntryKind.Message, sender, name, text, NowMs, DateTime.Now, folded: !IsReading(channel),
            mine: mine, mentioned: mention, filtered: filtered, host: host != 0 && sender == host, friend: !mine && ChatSteam.IsFriend(sender), named: named);
        LoungeLog.Info($"chat ({channel.Kind}): line from {sender}{(mine ? " (me)" : "")}, {TextSanitizer.TextLength(text)} chars{(filtered ? ", filtered" : "")}");
        Raise(channel, entry);
    }

    /// <summary>Whose name gets the ★ in <paramref name="channel"/>; 0 = nobody's.</summary>
    public static ulong HostOf(ChatChannel channel) => channel.Kind switch
    {
        ChatChannelKind.Room => ChatSteam.Owner(channel.Lobby),
        ChatChannelKind.Ask => channel.IAmHost ? ChatSteam.Me : channel.RoomHost,
        _ => 0, // the chat room has no host: whoever made it owns the Steam lobby, nothing more
    };

    /// <summary>The window is open on <paramref name="channel"/>: its lines are being read.</summary>
    private static bool IsReading(ChatChannel channel) => IsOpen && ReferenceEquals(Current, channel);

    /// <summary>A note from the Lounge in the selected tab (muted). <paramref name="about"/>: the person it is about, if any.</summary>
    public static void Notice(string text, ulong about = 0) => Notice(Current ?? Room, text, about);

    /// <summary>A note from the Lounge in <paramref name="channel"/> (muted).</summary>
    public static ChatEntry Notice(ChatChannel channel, string text, ulong about = 0)
    {
        ChatEntry entry = channel.Log.Add(ChatEntryKind.Notice, about, "", text, NowMs, DateTime.Now, folded: false);
        Raise(channel, entry);
        return entry;
    }

    // ───────────────────────────── sending ─────────────────────────────

    /// <summary>What <see cref="Send"/> did.</summary>
    public enum SendResult
    {
        Sent,
        Empty,
        TooFast,
        Failed,
        NoRoom,
    }

    /// <summary>Sends a line to the selected tab. It shows when Steam brings it back.</summary>
    public static SendResult Send(string? text)
    {
        // #151: the room's switch as it is now — a line typed just as the host turned it off isn't sent, and
        // never to the tab that took the Room tab's place.
        ChatChannel? before = Current;
        if (ReadRoomChat()) RaiseIfChannelsChanged(force: false);
        if (!Active || Current is not { } channel) return SendResult.NoRoom;
        if (before != null && !ReferenceEquals(before, channel)) return SendResult.NoRoom;
        if (channel.Ended || channel.Lobby == 0)
        {
            Notice(channel, LoungeText.Get(channel.Ended ? "ROOMCHAT.ended" : "ROOMCHAT.connecting"));
            return SendResult.NoRoom;
        }
        return SendTo(channel, text);
    }

    public static SendResult SendTo(ChatChannel channel, string? text)
    {
        ulong lobby = channel.Lobby;
        if (lobby == 0) return SendResult.NoRoom;
        byte[]? body = ChatWire.Encode(ChatKind.Message, text);
        if (body == null) return SendResult.Empty;
        long wait = SendLimit.WaitMs(NowMs);
        if (wait > 0 || !SendLimit.TrySend(NowMs))
        {
            Notice(channel, LoungeText.Format("CHAT.tooFast", ("s", Math.Max(1, (int)Math.Ceiling(Math.Max(wait, 1) / 1000.0)))));
            return SendResult.TooFast;
        }
        if (!ChatSteam.Send(lobby, body))
        {
            Notice(channel, LoungeText.Get("CHAT.sendFailed"));
            LoungeLog.Warn($"chat: SendLobbyChatMsg failed ({channel.Kind})");
            return SendResult.Failed;
        }
        return SendResult.Sent;
    }

    // ───────────────────────────── for the window ─────────────────────────────

    /// <summary>Blocked in the Lounge or on Steam: their lines don't show.</summary>
    public static bool IsMuted(ulong steamId) => steamId != 0 && steamId != ChatSteam.Me &&
        (BlockListStore.Current.IsBlocked(steamId) || ChatSteam.IsBlocked(steamId));

    /// <summary>Muted in <paramref name="channel"/>: blocked, or (the host's ask lobby) sent away.</summary>
    public static bool IsMutedIn(ChatChannel channel, ulong steamId) =>
        IsMuted(steamId) || (channel.IAmHost && steamId != ChatSteam.Me && channel.SentAway.Contains(steamId));

    /// <summary>People in the selected tab's lobby whose lines don't show (blocked in the Lounge or on Steam), for the header note.</summary>
    public static int MutedInRoom() => Current is { Lobby: not 0 } c ? ChatSteam.Members(c.Lobby).Count(IsMuted) : 0;

    /// <summary>Unread lines over every tab (the folded button's badge).</summary>
    public static (int Unread, int Mentions) UnreadAll()
    {
        int unread = 0, mentions = 0;
        foreach (ChatChannel c in Channels)
        {
            unread += c.Log.Unread;
            mentions += c.Log.UnreadMentions;
        }
        return (unread, mentions);
    }

    private static void Raise(Action? e)
    {
        try
        {
            e?.Invoke();
        }
        catch (Exception ex)
        {
            LoungeLog.Error("chat listener failed: " + ex);
        }
    }

    private static void Raise(ChatChannel channel, ChatEntry entry)
    {
        try
        {
            LineAdded?.Invoke(channel, entry);
        }
        catch (Exception ex)
        {
            LoungeLog.Error("chat listener failed: " + ex);
        }
    }
}
