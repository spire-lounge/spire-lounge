using System;
using System.Collections.Generic;
using System.Globalization;
using SpireLounge.Core;
using SpireLounge.Core.Chat;
using SpireLounge.Host;
using SpireLounge.Localization;
using SpireLounge.Steam;

namespace SpireLounge.Chat;

/// <summary>
/// The Lounge chat room (#66 C, <see cref="LoungeChatRooms"/>): on the Lounge screen the player is in the chat room of
/// their main language (#77 — not the game's language), or one they picked in the tab. It stays through a waiting
/// room the player went into from there (so they can say "my room is open"), and is left when a run starts or the
/// player has been off the Lounge and the waiting rooms for a few seconds. Moderation is each player's own: blocks
/// (Lounge and Steam), Steam's text filter, the flood limits.
/// </summary>
internal static class LoungeChatSession
{
    /// <summary>Off the Lounge (another screen over it, the main menu) this long before leaving the room.</summary>
    private const long AwayLeaveMs = 10_000;

    /// <summary>After a failed attempt, wait this long before trying again.</summary>
    private const long RetryMs = 30_000;

    private static bool _busy;
    private static int _generation;
    private static long _awaySince = -1;
    private static long _retryAt;
    private static long _nextMergeCheck;
    private static readonly LanguageSettle Settle = new();

    /// <summary>Rooms looked for since the game started (#121: the kit checks that turning ◀ ▶ moves once).</summary>
    public static int Enters { get; private set; }

    /// <summary>Chat room lobbies made since the game started (#121).</summary>
    public static int Made { get; private set; }

    /// <summary>A language change is waiting to settle before the room moves (#121).</summary>
    public static bool Settling => Settle.Waiting;

    private static ChatChannel? Channel => ChatSession.Lounge;

    /// <summary>The language the room should be: the one picked in the tab, else my main language.</summary>
    public static string WantedLanguage => ChatSession.Settings.RoomLanguage ?? ProfileStore.MyLanguage;

    public static void Tick(ChatScreen screen)
    {
        long now = ChatSession.NowMs;
        ChatSettings s = ChatSession.Settings;
        bool on = s.Enabled && s.LoungeRoom;
        ChatChannel? c = Channel;

        if (screen is ChatScreen.Lounge or ChatScreen.Lobby) _awaySince = -1;
        else if (_awaySince < 0) _awaySince = now;
        bool away = screen == ChatScreen.Run || (_awaySince >= 0 && now - _awaySince > AwayLeaveMs);

        if (c != null && (!on || away))
        {
            Leave(c, !on ? "option off" : screen == ChatScreen.Run ? "run started" : "left the Lounge");
            return;
        }
        // #121: ◀ ▶ passes every language on the way; the room moves once the choice has stayed put (null till then).
        string? wanted = Settle.Settled(WantedLanguage, now);
        if (c != null && wanted != null && c.Language != wanted && !_busy)
        {
            Leave(c, "language changed");
            c = null;
            _retryAt = 0;
        }
        if (c == null)
        {
            // Joined only on the Lounge screen: a waiting room keeps a room the player brought along, never opens one.
            if (on && screen == ChatScreen.Lounge && !_busy && now >= _retryAt && wanted != null) Enter(wanted);
            return;
        }
        if (c.Lobby == 0) return;
        ChatLobbies.PublishMe(c.Lobby);
        ChatLobbies.PublishCount(c.Lobby);
        if (screen == ChatScreen.Lounge && !_busy && now >= _nextMergeCheck)
        {
            _nextMergeCheck = now + LoungeChatRooms.MergeCheckSeconds * 1000L;
            MergeCheck(c);
        }
    }

    private static async void Enter(string language)
    {
        _busy = true;
        int generation = ++_generation;
        Enters++;
        var channel = new ChatChannel(ChatChannelKind.Lounge) { Language = language };
        ChatSession.SetLounge(channel);

        // #121: the language changed again while this one was being looked for or made — drop it (and the lobby, if
        // one came back late) at once, without making one; Tick enters the new one when it has settled.
        bool Dropped(ulong got)
        {
            if (generation != _generation)
            {
                if (got != 0) ChatLobbies.Leave(got, "chat room (left meanwhile)");
                return true;
            }
            if (WantedLanguage == language) return false;
            if (got != 0) ChatLobbies.Leave(got, "chat room (language changed meanwhile)");
            if (ReferenceEquals(Channel, channel)) ChatSession.SetLounge(null);
            LoungeLog.Info($"chat room {language}: dropped (language changed meanwhile)");
            return true;
        }

        try
        {
            ulong lobby = 0;
            List<ChatLobbyFound> found = await LoungeDirectory.FindChatRoomsAsync(language);
            if (Dropped(0)) return;
            if (LoungeChatRooms.Pick(found, language) is { } pick && await ChatLobbies.JoinAsync(pick.LobbyId, "chat room"))
            {
                lobby = pick.LobbyId;
            }
            if (Dropped(lobby)) return;
            if (lobby == 0)
            {
                lobby = await ChatLobbies.CreateAsync(LoungeChatRooms.MaxMembers, new Dictionary<string, string>
                {
                    [LobbyKeys.Protocol] = LoungeChatRooms.Protocol.ToString(CultureInfo.InvariantCulture),
                    [LobbyKeys.Kind] = LoungeChatRooms.Kind,
                    [LobbyKeys.ChatLanguage] = language,
                }, "chat room");
                if (lobby != 0) Made++;
            }
            if (Dropped(lobby)) return;
            if (lobby == 0)
            {
                _retryAt = ChatSession.NowMs + RetryMs;
                ChatSession.SetLounge(null);
                return;
            }
            channel.Lobby = lobby;
            _nextMergeCheck = ChatSession.NowMs + LoungeChatRooms.MergeCheckSeconds * 1000L;
            ChatSession.SetLounge(channel);
            // #90: no greeting line; the tab and title ("Lounge Chat · KO") and the head note (people here) say it.
            LoungeLog.Info($"chat room {language}: in {lobby} ({ChatLobbies.MemberCount(lobby)} people)");
        }
        catch (Exception e)
        {
            LoungeLog.Warn($"chat room {language}: could not enter: {e.Message}");
            if (generation == _generation)
            {
                _retryAt = ChatSession.NowMs + RetryMs;
                ChatSession.SetLounge(null);
            }
        }
        finally
        {
            if (generation == _generation) _busy = false;
        }
    }

    /// <summary>Two rooms of one language made at the same moment: everyone in the smaller moves to the other (<see cref="LoungeChatRooms.MoveTo"/>).</summary>
    private static async void MergeCheck(ChatChannel channel)
    {
        _busy = true;
        int generation = _generation;
        try
        {
            ulong mine = channel.Lobby;
            List<ChatLobbyFound> found = await LoungeDirectory.FindChatRoomsAsync(channel.Language);
            if (generation != _generation || channel.Lobby != mine || !ReferenceEquals(Channel, channel)) return;
            if (LoungeChatRooms.MoveTo(mine, ChatLobbies.MemberCount(mine), found, channel.Language) is not { } target) return;
            if (!await ChatLobbies.JoinAsync(target.LobbyId, "chat room (merging)")) return;
            if (generation != _generation || !ReferenceEquals(Channel, channel))
            {
                ChatLobbies.Leave(target.LobbyId, "chat room (left meanwhile)");
                return;
            }
            ChatLobbies.Leave(mine, "chat room (merged into another)");
            channel.Lobby = target.LobbyId;
            ChatSession.SetLounge(channel);
            LoungeLog.Info($"chat room {channel.Language}: moved from {mine} to {target.LobbyId} ({target.Members} there)");
        }
        catch (Exception e)
        {
            LoungeLog.Warn("chat room merge check failed: " + e.Message);
        }
        finally
        {
            if (generation == _generation) _busy = false;
        }
    }

    private static void Leave(ChatChannel channel, string why)
    {
        _generation++;
        _busy = false;
        if (channel.Lobby != 0) ChatLobbies.Leave(channel.Lobby, "chat room");
        channel.Lobby = 0;
        if (ReferenceEquals(Channel, channel)) ChatSession.SetLounge(null);
        LoungeLog.Info($"chat room {channel.Language}: left ({why})");
    }

    /// <summary>#125: a language picked in a list window (one press, not ◀ ▶): the room moves at once.</summary>
    public static void SettleNow() => Settle.Now(WantedLanguage);

    /// <summary>The tab's language choice: <paramref name="language"/> becomes the room (my main language = no choice kept).</summary>
    public static void PickLanguage(string language)
    {
        if (!MemberLanguages.IsKnown(language)) return;
        ChatSettings s = ChatSession.Settings.Copy();
        s.RoomLanguage = language == ProfileStore.MyLanguage ? null : language;
        ChatSession.SaveSettings(s);
        Settle.Now(WantedLanguage); // #121: one press, not ◀ ▶ — the room moves at once
        LoungeLog.Info($"chat room: language {language} picked");
    }
}
