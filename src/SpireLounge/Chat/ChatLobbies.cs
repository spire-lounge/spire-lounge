using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SpireLounge.Core;
using SpireLounge.Host;
using SpireLounge.Steam;
using Steamworks;

namespace SpireLounge.Chat;

/// <summary>
/// The Lounge's own Steam lobbies for talking (#66): "ask the host" (B) and the chat rooms (C). Both are
/// <b>Invisible</b> lobbies ("Returned by search, but not visible to other friends"; "A user can be in only one regular
/// lobby, and up to two invisible lobbies"), so a player can be in the game's lobby, one ask lobby and one chat room at
/// once, and friends' "Join Game" never points at them. The game makes and joins its own lobbies through call results
/// only (<c>SteamHost.StartHost</c>, <c>SteamClient</c>, sts2 0.111), so these lobbies' callbacks never reach it.
/// <para>Every Lounge player writes their main language and country as member data here too (as in the game's
/// lobby, #65 · #77), so names in these tabs carry them (<see cref="Game.PlayerLanguages.Of"/>).</para>
/// <para>A third kind counts the people who wait for a room (#199, <see cref="Wait.WaitCrowd"/>). Steam has places for two,
/// so that one yields to the chats (<see cref="LobbyPlaces"/>).</para>
/// </summary>
internal static class ChatLobbies
{
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(15);
    private static Callback<LobbyChatUpdate_t>? _memberCallback;
    private static readonly LobbyPlaces Places = new();
    private static readonly Dictionary<ulong, (string Language, string Country)> Published = new();

    /// <summary>Someone came into (true) or left (false) one of these lobbies: (lobby, person, entered).</summary>
    public static event Action<ulong, ulong, bool>? MemberChanged;

    /// <inheritdoc cref="LobbyPlaces.MakePlace"/>
    public static Func<Task>? MakePlace { set => Places.MakePlace = value; }

    /// <summary>Whether another of these lobbies can be made or joined now.</summary>
    public static bool HasPlace => Places.HasPlace;

    public static void Start()
    {
        _memberCallback ??= Callback<LobbyChatUpdate_t>.Create(OnMemberChanged);
    }

    /// <summary>Lobbies of ours this player is in now (for the log and the kit).</summary>
    public static IReadOnlyCollection<ulong> Joined => Places.Held;

    /// <summary>Makes an Invisible lobby for <paramref name="maxMembers"/> and writes <paramref name="data"/>; 0 when Steam refused.</summary>
    /// <param name="yields">#199: not a chat: only with a free place, and nothing about the player is written into it here.</param>
    public static async Task<ulong> CreateAsync(int maxMembers, IReadOnlyDictionary<string, string> data, string what, bool yields = false)
    {
        ulong lobby = await Places.EnterAsync(yields, () => CreateNowAsync(maxMembers, data, what), late => Leave(late, what + ", a chat needs the place"));
        if (!yields) PublishMe(lobby);
        return lobby;
    }

    private static async Task<ulong> CreateNowAsync(int maxMembers, IReadOnlyDictionary<string, string> data, string what)
    {
        try
        {
            LobbyCreated_t created = await SteamCall.Await<LobbyCreated_t>(
                SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypeInvisible, maxMembers), CallTimeout);
            if (created.m_eResult != EResult.k_EResultOK || created.m_ulSteamIDLobby == 0)
            {
                LoungeLog.Warn($"chat lobby ({what}): Steam refused to make it ({created.m_eResult})");
                return 0;
            }
            ulong id = created.m_ulSteamIDLobby;
            var lobby = new CSteamID(id);
            foreach (KeyValuePair<string, string> kv in data) SteamMatchmaking.SetLobbyData(lobby, kv.Key, kv.Value);
            LoungeLog.Info($"chat lobby ({what}): made {id}, {maxMembers} places");
            return id;
        }
        catch (Exception e)
        {
            LoungeLog.Warn($"chat lobby ({what}): could not make it: {e.Message}");
            return 0;
        }
    }

    /// <summary>Joins <paramref name="lobby"/>; false when Steam said no (full, gone, …).</summary>
    /// <param name="yields">As in <see cref="CreateAsync"/>.</param>
    public static async Task<bool> JoinAsync(ulong lobby, string what, bool yields = false)
    {
        if (lobby == 0) return false;
        if (Places.Held.Contains(lobby)) return true;
        ulong joined = await Places.EnterAsync(yields, () => JoinNowAsync(lobby, what), late => Leave(late, what + ", a chat needs the place"));
        if (!yields) PublishMe(joined);
        return joined != 0;
    }

    private static async Task<ulong> JoinNowAsync(ulong lobby, string what)
    {
        try
        {
            LobbyEnter_t entered = await SteamCall.Await<LobbyEnter_t>(SteamMatchmaking.JoinLobby(new CSteamID(lobby)), CallTimeout);
            if (entered.m_ulSteamIDLobby != lobby || entered.m_EChatRoomEnterResponse != (uint)EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
            {
                LoungeLog.Info($"chat lobby ({what}): could not join {lobby} (response {entered.m_EChatRoomEnterResponse})");
                return 0;
            }
            LoungeLog.Info($"chat lobby ({what}): joined {lobby}, {SteamMatchmaking.GetNumLobbyMembers(new CSteamID(lobby))} in it");
            return lobby;
        }
        catch (Exception e)
        {
            LoungeLog.Warn($"chat lobby ({what}): could not join {lobby}: {e.Message}");
            return 0;
        }
    }

    public static void Leave(ulong lobby, string what)
    {
        if (lobby == 0) return;
        try
        {
            SteamMatchmaking.LeaveLobby(new CSteamID(lobby));
        }
        catch (Exception e)
        {
            LoungeLog.Warn($"chat lobby ({what}): leaving {lobby} failed: {e.Message}");
        }
        Places.Left(lobby);
        Published.Remove(lobby);
        CountWritten.Remove(lobby);
        LoungeLog.Info($"chat lobby ({what}): left {lobby}");
    }

    public static string Data(ulong lobby, string key)
    {
        try
        {
            return SteamMatchmaking.GetLobbyData(new CSteamID(lobby), key) ?? "";
        }
        catch (Exception)
        {
            return "";
        }
    }

    public static int MemberCount(ulong lobby)
    {
        try
        {
            return lobby == 0 ? 0 : SteamMatchmaking.GetNumLobbyMembers(new CSteamID(lobby));
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>
    /// Writes my main language and country as member data (#65, #77), once per lobby and value: every tick calls this
    /// for the lobbies it holds, so a settings change shows within a second.
    /// </summary>
    public static void PublishMe(ulong lobby)
    {
        if (lobby == 0) return;
        string language = ProfileStore.MyLanguage;
        string country = ProfileStore.MyCountry ?? "";
        if (Published.TryGetValue(lobby, out var done) && done.Language == language && done.Country == country) return;
        try
        {
            var id = new CSteamID(lobby);
            SteamMatchmaking.SetLobbyMemberData(id, LobbyKeys.MemberLanguage, language);
            SteamMatchmaking.SetLobbyMemberData(id, LobbyKeys.MemberCountry, country);
            Published[lobby] = (language, country);
        }
        catch (Exception e)
        {
            LoungeLog.Warn("chat lobby: could not write my language: " + e.Message);
        }
    }

    private static readonly Dictionary<ulong, int> CountWritten = new();

    /// <summary>
    /// The owner of a chat room writes how many are in it (<c>sl.n</c>), in case Steam's search gives no member count
    /// for lobbies the searcher isn't in (then everyone would make a room of their own). Only the owner can write lobby data.
    /// </summary>
    public static void PublishCount(ulong lobby)
    {
        try
        {
            var id = new CSteamID(lobby);
            if (SteamMatchmaking.GetLobbyOwner(id) != SteamUser.GetSteamID()) return;
            int n = SteamMatchmaking.GetNumLobbyMembers(id);
            if (CountWritten.TryGetValue(lobby, out int done) && done == n) return;
            if (SteamMatchmaking.SetLobbyData(id, LobbyKeys.Members, n.ToString(System.Globalization.CultureInfo.InvariantCulture))) CountWritten[lobby] = n;
        }
        catch (Exception e)
        {
            LoungeLog.Warn("chat lobby: could not write the member count: " + e.Message);
        }
    }

    private static void OnMemberChanged(LobbyChatUpdate_t update)
    {
        try
        {
            if (!Places.Held.Contains(update.m_ulSteamIDLobby)) return;
            bool entered = (update.m_rgfChatMemberStateChange & (uint)EChatMemberStateChange.k_EChatMemberStateChangeEntered) != 0;
            MemberChanged?.Invoke(update.m_ulSteamIDLobby, update.m_ulSteamIDUserChanged, entered);
        }
        catch (Exception e)
        {
            LoungeLog.Error("chat lobby member change: " + e);
        }
    }
}
