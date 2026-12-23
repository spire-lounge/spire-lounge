using System;
using System.Collections.Generic;
using SpireLounge.Core;
using SpireLounge.Core.Chat;
using SpireLounge.Steam;
using Steamworks;

namespace SpireLounge.Chat;

/// <summary>
/// The Steam calls the chat needs (#64): lobby chat send and read, the text filter, names, the lobby's owner and
/// members. Lobby chat goes to every member, the sender included ("All users in the lobby (including the local
/// user) will receive a LobbyChatMsg_t callback"), so a line shows when Steam brings it back.
/// </summary>
internal static class ChatSteam
{
    private const int EntryBufferBytes = 4096;
    private static readonly byte[] EntryBuffer = new byte[EntryBufferBytes];

    private static bool? _filterReady;
    private static string? _filterLanguage;

    public static ulong Me
    {
        get
        {
            try
            {
                return SteamUser.GetSteamID().m_SteamID;
            }
            catch (Exception)
            {
                return 0;
            }
        }
    }

    public static bool Send(ulong lobby, byte[] body) =>
        lobby != 0 && SteamMatchmaking.SendLobbyChatMsg(new CSteamID(lobby), body, body.Length);

    /// <summary>Reads one entry; null unless it is a chat message (Steam also has typing / left / … entry types).</summary>
    public static (ulong Sender, ChatDecoded Line)? Read(ulong lobby, int chatId)
    {
        int length = SteamMatchmaking.GetLobbyChatEntry(new CSteamID(lobby), chatId, out CSteamID sender, EntryBuffer, EntryBufferBytes, out EChatEntryType type);
        if (type != EChatEntryType.k_EChatEntryTypeChatMsg || length <= 0) return null;
        return (sender.m_SteamID, ChatWire.Decode(EntryBuffer, length));
    }

    /// <summary>
    /// Steam's text filter in the chat context for <paramref name="sender"/>'s line: (filtered text, characters
    /// replaced), or (null, 0) when Steam has no filter for this language or it failed. Init is asked again after a
    /// language change (the game's language picks Steam's dictionary).
    /// </summary>
    public static (string? Text, int Replaced) Filter(ulong sender, string text, string language)
    {
        if (!FilterAvailable(language)) return (null, 0);
        try
        {
            int replaced = SteamUtils.FilterText(ETextFilteringContext.k_ETextFilteringContextChat, new CSteamID(sender), text,
                out string filtered, (uint)(System.Text.Encoding.UTF8.GetByteCount(text) * 3 + 16));
            return replaced < 0 ? (null, 0) : (filtered, replaced);
        }
        catch (Exception e)
        {
            LoungeLog.Warn("chat filter failed: " + e.Message);
            return (null, 0);
        }
    }

    /// <summary>Whether Steam filters this language (InitFilterText). Asked once per language.</summary>
    public static bool FilterAvailable(string language)
    {
        if (_filterReady is { } ready && _filterLanguage == language) return ready;
        try
        {
            _filterReady = SteamUtils.InitFilterText();
        }
        catch (Exception e)
        {
            LoungeLog.Warn("chat filter init failed: " + e.Message);
            _filterReady = false;
        }
        _filterLanguage = language;
        LoungeLog.Info($"chat filter for {language}: {(_filterReady == true ? "on (Steam settings)" : "none from Steam")}");
        return _filterReady.Value;
    }

    public static string Name(ulong steamId)
    {
        if (steamId == 0) return "";
        try
        {
            SteamFriends.RequestUserInformation(new CSteamID(steamId), true);
            return LoungeDirectory.PlayerName(steamId);
        }
        catch (Exception)
        {
            return "";
        }
    }

    public static ulong Owner(ulong lobby)
    {
        try
        {
            return lobby == 0 ? 0 : SteamMatchmaking.GetLobbyOwner(new CSteamID(lobby)).m_SteamID;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    public static List<ulong> Members(ulong lobby)
    {
        var list = new List<ulong>();
        try
        {
            var id = new CSteamID(lobby);
            int n = SteamMatchmaking.GetNumLobbyMembers(id);
            for (int i = 0; i < n && i < 256; i++) list.Add(SteamMatchmaking.GetLobbyMemberByIndex(id, i).m_SteamID); // #66: a chat room holds 250
        }
        catch (Exception)
        {
            // Not in that lobby any more.
        }
        return list;
    }

    /// <summary>
    /// A member's Lounge wrote its language into the lobby (#65; every Lounge with a chat does): they have the Lounge.
    /// </summary>
    public static bool HasLounge(ulong lobby, ulong member) =>
        !string.IsNullOrEmpty(SteamMatchmaking.GetLobbyMemberData(new CSteamID(lobby), new CSteamID(member), LobbyKeys.MemberLanguage));

    public static bool IsFriend(ulong steamId) => LoungeDirectory.IsFriend(steamId);

    public static bool IsBlocked(ulong steamId) => LoungeDirectory.IsBlocked(steamId);
}
