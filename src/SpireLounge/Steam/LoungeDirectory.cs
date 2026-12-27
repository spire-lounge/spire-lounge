using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpireLounge.Core;
using SpireLounge.Game;
using SpireLounge.Host;
using Steamworks;

namespace SpireLounge.Steam;

/// <summary>
/// Reads the room list from Steam's lobby directory (design doc §5.5). No other server is involved:
/// a room is a public Steam lobby of this game that carries "sl.listed=1". A code search looks for "sl.code"
/// instead, listed or not. Friends' rooms come from the friends' Steam status, as in the game's Join Friend screen,
/// listed or not, Lounge or vanilla (#24).
/// </summary>
internal static class LoungeDirectory
{
    private const int MaxResults = 100;
    private const int MaxCodeResults = 10;

    // Steam keeps one result set: a second RequestLobbyList replaces what GetLobbyByIndex reads. List refreshes and
    // code searches therefore take turns (all of this runs on the main thread, so a semaphore is enough).
    private static readonly SemaphoreSlim OneRequest = new(1, 1);

    // Rooms Steam's search left out once are kept for one more refresh (#16, test-002 observation 3).
    private static readonly RoomPresence Presence = new();

    /// <summary>#199: the last line a wait's search wrote, so hours of the same answer are one line in the log.</summary>
    private static string? _lastWaitLog;

    /// <param name="forWait">
    /// #199: a wait's own search, in the menus or during a single-player run. The same list by the same rules; it is only
    /// logged when its answer differs from the wait's last one.
    /// </param>
    public static async Task<RoomListView> FetchAsync(bool friendsOnly, bool forWait = false)
    {
        await OneRequest.WaitAsync();
        try
        {
            // Filters apply to the next RequestLobbyList only, so they are set right before every request.
            SteamMatchmaking.AddRequestLobbyListStringFilter(LobbyKeys.Listed, "1", ELobbyComparison.k_ELobbyComparisonEqual);
            SteamMatchmaking.AddRequestLobbyListDistanceFilter(ELobbyDistanceFilter.k_ELobbyDistanceFilterWorldwide);
            SteamMatchmaking.AddRequestLobbyListResultCountFilter(MaxResults);
            LobbyMatchList_t found = await SteamCall.Await<LobbyMatchList_t>(SteamMatchmaking.RequestLobbyList(), TimeSpan.FromSeconds(15));
            List<RoomInfo> rooms = ReadResults(found, requireListed: true);

            LocalProfile me = GameFacts.LocalProfile();
            long now = SteamUtils.GetServerRealTime();

            List<RoomInfo> withCarried = Presence.Apply(rooms, now, out List<RoomInfo> carried);

            // Friends' rooms (#24), read while this request still holds its turn: lobby data requests are not
            // searches, but nothing else runs in between this way.
            (List<RoomInfo> friendRooms, string friendLog) = await FriendRoomsAsync(now);
            List<RoomInfo> all = FriendRooms.Merge(withCarried, friendRooms);

            // Hosts blocked on Steam or hidden in the Lounge (#26) leave here, so quick join (#25) never picks them either.
            RoomListView view = RoomList.Build(all, me, now, EstimatePing, isFriend: IsFriend, friendsOnly: friendsOnly,
                isBlocked: IsBlocked, isHidden: BlockListStore.Current.IsBlocked, isRecent: RecentPlayerStore.IsRecent);
            string log = $"list: {found.m_nLobbiesMatching} lobbies, {view.Rows.Count} shown, {view.HiddenOtherVersion} other version{(view.HiddenVersionBranch != GameBranch.Unknown ? $" ({view.HiddenVersionBranch})" : "")}, {view.HiddenStale} stale" +
                (friendsOnly ? $", {view.HiddenNotFriend} not friends" : "") +
                (view.HiddenByPlayer > 0 ? $", {view.HiddenByPlayer} hidden by the player" : "") +
                (view.HiddenBlocked > 0 ? $", {view.HiddenBlocked} blocked on Steam" : "") +
                (carried.Count > 0 ? $", {carried.Count} kept (missing from this search)" : "") +
                friendLog;
            if (!forWait) LoungeLog.Info(log);
            else if (log != _lastWaitLog) LoungeLog.Info("waiting: " + log);
            if (forWait) _lastWaitLog = log;
            foreach (RoomInfo r in carried) ProbeMissing(r);
            return view;
        }
        finally
        {
            OneRequest.Release();
        }
    }

    /// <summary>
    /// Finds the rooms with <paramref name="code"/> (canonical, see <see cref="RoomCode.Normalize"/>): one Steam
    /// search on "sl.code" alone, so code-only rooms (listed=0) are found too. Empty when no live room has it; more
    /// than one only when two hosts drew the same code (the player picks, #16).
    /// </summary>
    public static async Task<IReadOnlyList<RoomEntry>> FindByCodeAsync(string code)
    {
        await OneRequest.WaitAsync();
        try
        {
            List<RoomInfo> rooms = await SearchCodeAsync(code);
            long now = SteamUtils.GetServerRealTime();
            CodeLookupResult result = RoomCodeLookup.Choose(rooms, code, now);
            LoungeLog.Info($"code {RoomCodeShow.ForLog(code)}: {rooms.Count} lobbies, {result.Outcome}" +
                string.Concat(result.Rooms.Select(r => $" (lobby {r.LobbyId}, {(r.Listed ? "listed" : "code only")})")));
            LocalProfile me = GameFacts.LocalProfile();
            // A host blocked on Steam stays unseen even by code. A host hidden in the Lounge is found: typing their
            // code is asking for them (the detail says they are hidden and can show them again, #26).
            return result.Rooms
                .Where(r => r.HostSteamId == 0 || r.HostSteamId == me.SteamId || !IsBlocked(r.HostSteamId))
                .Select(r => RoomList.Entry(r, me, EstimatePing, IsFriend, RecentPlayerStore.IsRecent)).ToList();
        }
        finally
        {
            OneRequest.Release();
        }
    }

    private static readonly TimeSpan LookTimeout = TimeSpan.FromSeconds(8);

    /// <summary>
    /// One room by its lobby id (#155): asks Steam for that lobby, not the list, so a code-only room is found too and a
    /// Steam that doesn't answer is told apart from a room that is gone. The entry comes with <see cref="RoomLook.Joinable"/>
    /// and <see cref="RoomLook.NotAsIs"/>.
    /// </summary>
    public static async Task<(RoomLook Look, RoomEntry? Entry)> LookAsync(ulong lobbyId)
    {
        try
        {
            var lobby = new CSteamID(lobbyId);
            bool? answer = await LobbyDataAsync(lobby, LookTimeout);
            if (answer == null)
            {
                LoungeLog.Warn($"lobby {lobbyId}: no answer from Steam");
                return (RoomLook.NoAnswer, null);
            }
            RoomInfo? room = answer == true ? LobbyCodec.Decode(lobbyId, ReadLobbyData(lobby), requireListed: false) : null;
            bool friendWaitsThere = FriendRooms.Lobbies(FriendsInLobbies(), out _).Any(l => l.LobbyId == lobbyId);
            if (!RoomLookup.IsOpen(room, friendWaitsThere, SteamUtils.GetServerRealTime())
                || IsBlocked(room!.HostSteamId) || BlockListStore.Current.IsBlocked(room.HostSteamId))
            {
                LoungeLog.Info($"lobby {lobbyId}: {(answer == false ? "Steam says it no longer exists" : "closed to new players")}");
                return (RoomLook.Gone, null);
            }
            RoomEntry entry = RoomList.Entry(WithSteamFacts(lobby, room), GameFacts.LocalProfile(), EstimatePing, IsFriend, RecentPlayerStore.IsRecent);
            LoungeLog.Info($"lobby {lobbyId}: {entry.Check.Verdict}, {(room.Listed ? "listed" : "not listed")}");
            return (entry.Check.Verdict == JoinVerdict.Joinable ? RoomLook.Joinable : RoomLook.NotAsIs, entry);
        }
        catch (Exception e)
        {
            LoungeLog.Warn($"lobby {lobbyId}: could not look it up: {e.Message}");
            return (RoomLook.NoAnswer, null);
        }
    }

    /// <summary>
    /// The host's code check (#16): does a live room of another host already use <paramref name="code"/>?
    /// Null when Steam could not be asked. Takes its turn with list refreshes and code searches.
    /// </summary>
    public static async Task<bool?> IsCodeTakenAsync(string code, ulong myLobbyId, ulong mySteamId)
    {
        await OneRequest.WaitAsync();
        try
        {
            List<RoomInfo> rooms = await SearchCodeAsync(code);
            return RoomCodeLookup.IsTaken(rooms, code, myLobbyId, mySteamId, SteamUtils.GetServerRealTime());
        }
        catch (Exception e)
        {
            LoungeLog.Warn($"room code check {RoomCodeShow.ForLog(code)} failed: {e.Message}");
            return null;
        }
        finally
        {
            OneRequest.Release();
        }
    }

    /// <summary>
    /// The Lounge chat rooms of <paramref name="language"/> (#66 C): Invisible lobbies with <c>sl.kind=chat</c> and
    /// <c>sl.lang</c>, worldwide, with a free place. They never carry <c>sl.listed</c> or <c>sl.code</c>, so the room
    /// list and code searches never return them. Takes its turn with those searches (Steam keeps one result set).
    /// </summary>
    public static async Task<List<Core.Chat.ChatLobbyFound>> FindChatRoomsAsync(string language)
    {
        await OneRequest.WaitAsync();
        try
        {
            SteamMatchmaking.AddRequestLobbyListStringFilter(LobbyKeys.Kind, Core.Chat.LoungeChatRooms.Kind, ELobbyComparison.k_ELobbyComparisonEqual);
            SteamMatchmaking.AddRequestLobbyListStringFilter(LobbyKeys.ChatLanguage, language, ELobbyComparison.k_ELobbyComparisonEqual);
            SteamMatchmaking.AddRequestLobbyListFilterSlotsAvailable(1);
            SteamMatchmaking.AddRequestLobbyListDistanceFilter(ELobbyDistanceFilter.k_ELobbyDistanceFilterWorldwide);
            SteamMatchmaking.AddRequestLobbyListResultCountFilter(Core.Chat.LoungeChatRooms.SearchResults);
            LobbyMatchList_t found = await SteamCall.Await<LobbyMatchList_t>(SteamMatchmaking.RequestLobbyList(), TimeSpan.FromSeconds(15));
            var rooms = new List<Core.Chat.ChatLobbyFound>();
            for (int i = 0; i < found.m_nLobbiesMatching; i++)
            {
                CSteamID id = SteamMatchmaking.GetLobbyByIndex(i);
                int.TryParse(SteamMatchmaking.GetLobbyData(id, LobbyKeys.Protocol), out int protocol);
                // Steam's own count, or the owner's sl.n if Steam has none for a lobby this player isn't in; the limit
                // falls back to a chat room's (search results may not carry it).
                int.TryParse(SteamMatchmaking.GetLobbyData(id, LobbyKeys.Members), out int written);
                int members = Math.Max(SteamMatchmaking.GetNumLobbyMembers(id), Math.Clamp(written, 0, Core.Chat.LoungeChatRooms.MaxMembers));
                int limit = SteamMatchmaking.GetLobbyMemberLimit(id);
                rooms.Add(new Core.Chat.ChatLobbyFound(id.m_SteamID, SteamMatchmaking.GetLobbyData(id, LobbyKeys.ChatLanguage),
                    members, limit > 0 ? limit : Core.Chat.LoungeChatRooms.MaxMembers, protocol));
            }
            return rooms;
        }
        finally
        {
            OneRequest.Release();
        }
    }

    /// <summary>
    /// The lobbies the people who wait for a room are in (#199): Invisible ones with <c>sl.kind=wait</c>, worldwide, full ones
    /// too (their numbers count). Like the chat rooms' search in everything else.
    /// </summary>
    public static async Task<List<WaitLobbyFound>> FindWaitLobbiesAsync()
    {
        await OneRequest.WaitAsync();
        try
        {
            SteamMatchmaking.AddRequestLobbyListStringFilter(LobbyKeys.Kind, WaitLobbies.Kind, ELobbyComparison.k_ELobbyComparisonEqual);
            SteamMatchmaking.AddRequestLobbyListDistanceFilter(ELobbyDistanceFilter.k_ELobbyDistanceFilterWorldwide);
            SteamMatchmaking.AddRequestLobbyListResultCountFilter(WaitLobbies.SearchResults);
            LobbyMatchList_t found = await SteamCall.Await<LobbyMatchList_t>(SteamMatchmaking.RequestLobbyList(), TimeSpan.FromSeconds(15));
            var lobbies = new List<WaitLobbyFound>();
            for (int i = 0; i < found.m_nLobbiesMatching; i++)
            {
                CSteamID id = SteamMatchmaking.GetLobbyByIndex(i);
                int.TryParse(SteamMatchmaking.GetLobbyData(id, LobbyKeys.Protocol), out int protocol);
                int limit = SteamMatchmaking.GetLobbyMemberLimit(id);
                lobbies.Add(new WaitLobbyFound(id.m_SteamID, SteamMatchmaking.GetNumLobbyMembers(id),
                    limit > 0 ? limit : WaitLobbies.MaxMembers, protocol, SteamMatchmaking.GetLobbyData(id, LobbyKeys.WaitCounts)));
            }
            return lobbies;
        }
        finally
        {
            OneRequest.Release();
        }
    }

    /// <summary>One Steam search on "sl.code". The caller holds <see cref="OneRequest"/>.</summary>
    private static async Task<List<RoomInfo>> SearchCodeAsync(string code)
    {
        SteamMatchmaking.AddRequestLobbyListStringFilter(LobbyKeys.Code, code, ELobbyComparison.k_ELobbyComparisonEqual);
        SteamMatchmaking.AddRequestLobbyListDistanceFilter(ELobbyDistanceFilter.k_ELobbyDistanceFilterWorldwide);
        SteamMatchmaking.AddRequestLobbyListResultCountFilter(MaxCodeResults);
        LobbyMatchList_t found = await SteamCall.Await<LobbyMatchList_t>(SteamMatchmaking.RequestLobbyList(), TimeSpan.FromSeconds(15));
        return ReadResults(found, requireListed: false);
    }

    // ───────────────────────────── why a room went missing (#16) ─────────────────────────────

    private static Callback<LobbyDataUpdate_t>? _lobbyDataCallback;
    private static readonly HashSet<ulong> Probing = new();
    private static readonly Dictionary<ulong, TaskCompletionSource<bool>> Waiting = new();

    private static void EnsureLobbyDataCallback() => _lobbyDataCallback ??= Callback<LobbyDataUpdate_t>.Create(OnLobbyData);

    /// <summary>
    /// A room the search left out: asks Steam for that lobby's data directly and logs what it says, to tell a search
    /// hiccup (the lobby is there, still listed) from a real change (gone, unlisted). Diagnostic only.
    /// </summary>
    private static void ProbeMissing(RoomInfo room)
    {
        try
        {
            EnsureLobbyDataCallback();
            if (!Probing.Add(room.LobbyId)) return;
            if (!SteamMatchmaking.RequestLobbyData(new CSteamID(room.LobbyId)))
            {
                Probing.Remove(room.LobbyId);
                LoungeLog.Info($"list: lobby {room.LobbyId} missing from the search; Steam won't look it up");
            }
        }
        catch (Exception e)
        {
            Probing.Remove(room.LobbyId);
            LoungeLog.Warn("lobby probe failed: " + e.Message);
        }
    }

    private static void OnLobbyData(LobbyDataUpdate_t update)
    {
        // Only the lobby itself (member updates carry a member id); only lobbies this file asked about.
        if (update.m_ulSteamIDLobby != update.m_ulSteamIDMember) return;
        if (Waiting.Remove(update.m_ulSteamIDLobby, out TaskCompletionSource<bool>? waiter)) waiter.TrySetResult(update.m_bSuccess != 0);
        if (!Probing.Remove(update.m_ulSteamIDLobby)) return;
        try
        {
            var lobby = new CSteamID(update.m_ulSteamIDLobby);
            if (update.m_bSuccess == 0)
            {
                LoungeLog.Info($"list: lobby {lobby.m_SteamID} missing from the search; Steam says it no longer exists");
                return;
            }
            long now = SteamUtils.GetServerRealTime();
            long.TryParse(SteamMatchmaking.GetLobbyData(lobby, LobbyKeys.Heartbeat), out long hb);
            LoungeLog.Info($"list: lobby {lobby.m_SteamID} missing from the search; Steam says listed={SteamMatchmaking.GetLobbyData(lobby, LobbyKeys.Listed)}, " +
                $"members={SteamMatchmaking.GetNumLobbyMembers(lobby)}, heartbeat {(hb > 0 ? now - hb + "s ago" : "none")}");
        }
        catch (Exception e)
        {
            LoungeLog.Warn("lobby probe failed: " + e.Message);
        }
    }

    // ───────────────────────────── friends' rooms (#24) ─────────────────────────────

    /// <summary>The game's rich presence while a run is going on (it sets "#IN_RUN" when the run starts).</summary>
    private const string InRunPresence = "#IN_RUN";

    private static readonly TimeSpan FriendDataTimeout = TimeSpan.FromSeconds(4);

    /// <summary>
    /// The rooms friends are in, found the way the game's Join Friend screen finds them (each friend's Steam "game
    /// played" status carries the lobby), each with its lobby data when Steam sends it. Never throws: without
    /// friends' rooms the list still shows the Lounge's. Also returns a log fragment.
    /// </summary>
    private static async Task<(List<RoomInfo> Rooms, string Log)> FriendRoomsAsync(long now)
    {
        var rooms = new List<RoomInfo>();
        try
        {
            List<FriendLobby> lobbies = FriendRooms.Lobbies(FriendsInLobbies(), out int inRun);
            string runs = inRun > 0 ? $", {inRun} in a run" : "";
            if (lobbies.Count == 0) return (rooms, inRun > 0 ? $", friends' lobbies: 0{runs}" : "");

            bool?[] answers = await Task.WhenAll(lobbies.Select(l => LobbyDataAsync(new CSteamID(l.LobbyId), FriendDataTimeout)));
            int withData = 0, refused = 0, noAnswer = 0;
            for (int i = 0; i < lobbies.Count; i++)
            {
                var id = new CSteamID(lobbies[i].LobbyId);
                // Even a refusal keeps the room (as "no info"): the game's Join Friend screen would show it too.
                if (answers[i] == false) refused++;
                else if (answers[i] == null) noAnswer++;
                RoomInfo room = FriendRooms.Room(lobbies[i], answers[i] == false ? null : ReadLobbyData(id), now);
                if (room.HasLoungeData) withData++;
                rooms.Add(WithSteamFacts(id, room));
            }
            return (rooms, $", friends' lobbies: {lobbies.Count} ({withData} with Lounge data" +
                (noAnswer > 0 ? $", {noAnswer} no answer" : "") + (refused > 0 ? $", {refused} refused" : "") + ")" + runs);
        }
        catch (Exception e)
        {
            LoungeLog.Warn("friends' rooms failed: " + e.Message);
            return (rooms, ", friends' rooms failed");
        }
    }

    private static List<FriendPresence> FriendsInLobbies()
    {
        var seen = new List<FriendPresence>();
        AppId_t app = SteamUtils.GetAppID();
        int count = SteamFriends.GetFriendCount(EFriendFlags.k_EFriendFlagImmediate);
        for (int i = 0; i < count; i++)
        {
            CSteamID friend = SteamFriends.GetFriendByIndex(i, EFriendFlags.k_EFriendFlagImmediate);
            if (!SteamFriends.GetFriendGamePlayed(friend, out FriendGameInfo_t game)) continue;
            if (game.m_gameID.AppID() != app || !game.m_steamIDLobby.IsValid()) continue;
            bool inRun = SteamFriends.GetFriendRichPresence(friend, "steam_display") == InRunPresence;
            seen.Add(new FriendPresence(friend.m_SteamID, game.m_steamIDLobby.m_SteamID, inRun));
        }
        return seen;
    }

    /// <summary>
    /// Asks Steam for a lobby's data (a lobby data request, not a search, so it doesn't touch the search results).
    /// True: the data came. False: Steam says the lobby is gone or closed to us. Null: no answer in time, or Steam
    /// would not ask.
    /// </summary>
    private static async Task<bool?> LobbyDataAsync(CSteamID lobby, TimeSpan timeout)
    {
        EnsureLobbyDataCallback();
        ulong id = lobby.m_SteamID;
        if (!Waiting.TryGetValue(id, out TaskCompletionSource<bool>? tcs))
        {
            tcs = new TaskCompletionSource<bool>();
            Waiting[id] = tcs;
            if (!SteamMatchmaking.RequestLobbyData(lobby))
            {
                Waiting.Remove(id);
                return null;
            }
        }
        Task done = await Task.WhenAny(tcs.Task, Task.Delay(timeout));
        if (done != tcs.Task)
        {
            if (Waiting.TryGetValue(id, out TaskCompletionSource<bool>? current) && ReferenceEquals(current, tcs)) Waiting.Remove(id);
            return null;
        }
        return await tcs.Task;
    }

    /// <summary>A player's Steam name, cleaned for a Label; "" while Steam doesn't know it yet.</summary>
    public static string PlayerName(ulong steamId)
    {
        if (steamId == 0) return "";
        string name = TextSanitizer.CleanText(SteamFriends.GetFriendPersonaName(new CSteamID(steamId)), LobbyLimits.HostNameMaxChars);
        return name == "[unknown]" ? "" : name;
    }

    private static List<RoomInfo> ReadResults(LobbyMatchList_t found, bool requireListed)
    {
        var rooms = new List<RoomInfo>();
        for (int i = 0; i < found.m_nLobbiesMatching; i++)
        {
            CSteamID id = SteamMatchmaking.GetLobbyByIndex(i);
            RoomInfo? room = LobbyCodec.Decode(id.m_SteamID, ReadLobbyData(id), requireListed);
            if (room == null) continue;
            // Blocked hosts are left out later (RoomList.Build, FindByCodeAsync), not here: the host's code check
            // must still see a blocked host's room using the same code.
            rooms.Add(WithSteamFacts(id, room));
        }
        return rooms;
    }

    /// <summary>The host is an immediate Steam friend (design doc: "friends' rooms only" filter and friend mark).</summary>
    public static bool IsFriend(ulong steamId) =>
        steamId != 0 && SteamFriends.HasFriend(new CSteamID(steamId), EFriendFlags.k_EFriendFlagImmediate);

    private static Dictionary<string, string> ReadLobbyData(CSteamID lobby)
    {
        var data = new Dictionary<string, string>(StringComparer.Ordinal);
        int count = SteamMatchmaking.GetLobbyDataCount(lobby);
        for (int i = 0; i < count && i < 128; i++)
        {
            if (SteamMatchmaking.GetLobbyDataByIndex(lobby, i, out string key, Constants.k_nMaxLobbyKeyLength, out string value, 8192))
            {
                data[key] = value;
            }
        }
        return data;
    }

    /// <summary>Prefers what Steam itself says over what the host wrote: member counts and the host's name.</summary>
    private static RoomInfo WithSteamFacts(CSteamID lobby, RoomInfo room)
    {
        int members = SteamMatchmaking.GetNumLobbyMembers(lobby);
        int limit = SteamMatchmaking.GetLobbyMemberLimit(lobby);
        if (members > 0) room = room with { Members = members };
        if (limit > 0) room = room with { MaxMembers = limit };

        if (room.HostSteamId != 0)
        {
            var host = new CSteamID(room.HostSteamId);
            // RequestUserInformation returns false when Steam already has the name cached.
            if (!SteamFriends.RequestUserInformation(host, true))
            {
                string name = TextSanitizer.CleanText(SteamFriends.GetFriendPersonaName(host), LobbyLimits.HostNameMaxChars);
                if (name.Length > 0 && name != "[unknown]") room = room with { HostName = name };
            }
        }
        return room;
    }

    /// <summary>This player blocked <paramref name="steamId"/> on Steam (design doc §7.2).</summary>
    public static bool IsBlocked(ulong steamId) =>
        steamId != 0 && SteamBlock.IsBlocked((int)SteamFriends.GetFriendRelationship(new CSteamID(steamId)));

    /// <summary>Everyone this player blocked on Steam (#72, the "Blocked People" window shows them read-only).</summary>
    public static List<ulong> SteamBlockedIds()
    {
        var ids = new List<ulong>();
        try
        {
            const EFriendFlags flags = EFriendFlags.k_EFriendFlagIgnored | EFriendFlags.k_EFriendFlagIgnoredFriend;
            int n = SteamFriends.GetFriendCount(flags);
            for (int i = 0; i < n && i < 2000; i++)
            {
                ulong id = SteamFriends.GetFriendByIndex(i, flags).m_SteamID;
                if (id != 0 && IsBlocked(id) && !ids.Contains(id)) ids.Add(id);
            }
        }
        catch (Exception e)
        {
            LoungeLog.Warn("could not read Steam's blocked users: " + e.Message);
        }
        return ids;
    }

    /// <summary>Round-trip estimate from the host's published ping location, without connecting (design doc §5.4).</summary>
    public static int? EstimatePing(RoomInfo room) => PingTo(room.PingLocation);

    /// <summary>The same for anyone who published where they are (#199). Too long to be one = unknown.</summary>
    public static int? PingTo(string? pingLocation)
    {
        if (string.IsNullOrEmpty(pingLocation) || pingLocation.Length > LobbyLimits.PingLocationMaxBytes) return null;
        if (!SteamNetworkingUtils.ParsePingLocationString(pingLocation, out SteamNetworkPingLocation_t location)) return null;
        int ms = SteamNetworkingUtils.EstimatePingTimeFromLocalHost(ref location);
        return ms < 0 ? null : ms;
    }

    /// <summary>This machine's ping location for hosts to publish, or null while Steam is still measuring.</summary>
    public static string? LocalPingLocation()
    {
        float age = SteamNetworkingUtils.GetLocalPingLocation(out SteamNetworkPingLocation_t location);
        if (age < 0) return null;
        SteamNetworkingUtils.ConvertPingLocationToString(ref location, out string s, Constants.k_cchMaxSteamNetworkingPingLocationString);
        return string.IsNullOrEmpty(s) ? null : s;
    }
}
