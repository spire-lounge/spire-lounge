using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using SpireLounge.Chat;
using SpireLounge.Core;
using SpireLounge.Game;
using SpireLounge.Host;
using SpireLounge.Steam;
using SpireLounge.UI;
using Steamworks;

namespace SpireLounge.Wait;

/// <summary>
/// The other people who wait for a room (#199): how many, and how many of them would be told of a room this player opens.
/// The rules are <see cref="WaitLobbies"/>' and <see cref="WaitOverlap"/>'s; this keeps the player in the waiting lobby
/// while they wait, and asks Steam for the number while they only look at the Lounge. Nobody's name is read or shown.
/// <para>Steam lets a player be in two invisible lobbies. The chat goes first: when it needs the place, this lobby is left
/// (the wait goes on) and joined again later (<see cref="ChatLobbies.MakePlace"/>).</para>
/// The wait itself never depends on any of this: what fails here is tried again later. Main thread only.
/// </summary>
internal static class WaitCrowd
{
    private const string What = "waiting";

    /// <summary>Between tries to get into a lobby, and between searches for the number alone.</summary>
    private const double RetrySeconds = 30;

    /// <summary>Between searches for a lobby made at the same moment, the others' numbers and my own facts.</summary>
    private const double MergeSeconds = 60;

    /// <summary>The members are read after a change, this far apart at least; and without one after the longer time (a ping that came late).</summary>
    private const double ReadSeconds = 1, ReadAnywaySeconds = 15;

    /// <summary>The owner writes the numbers this far apart at least.</summary>
    private const double WriteCountsSeconds = 5;

    /// <summary>A number this old, with no newer answer, is not shown.</summary>
    private const double StaleSeconds = 150;

    private static Callback<LobbyDataUpdate_t>? _dataCallback;
    private static Callback<LobbyChatMsg_t>? _lineCallback;

    /// <summary>The lobby is left through this once the player is with others, or a chat needs the place.</summary>
    private static readonly WaitExit Exit = new(OpenedARoom, Signal, lobby => ChatLobbies.Leave(lobby, What), Task.Delay,
        e => LoungeLog.Warn("waiting: could not tell the others of the room: " + e.Message));

    private static ulong _lobby;
    private static bool _busy;
    private static int _generation;
    private static double _retryAt, _mergeAt, _lastRead, _lastCountsWrite, _lastAnswer = double.NegativeInfinity;
    private static bool _changed;
    private static bool _searchFailed;
    private static double _pausedUntil;
    private static bool _failureLogged;
    private static LocalProfile? _me;
    private static string _myModHash = "";
    private static (ulong Lobby, WaitRequest Request, LocalProfile Me)? _published;
    private static ulong _pingWrittenTo;
    private static WaitPeople _people = WaitPeople.None;
    private static int _elsewhere;
    private static WaitPeopleNews _news = new();
    private static (int Others, int Matching, bool Waiting) _shown;

    /// <summary>The numbers changed.</summary>
    public static event Action? Changed;

    /// <summary>For the autotest kit and pictures: these numbers instead of the real ones.</summary>
    public static (int Others, int Matching)? Pretended { get; private set; }

    /// <summary>Other people waiting on this game version; 0 when unknown.</summary>
    public static int Others => Pretended?.Others ?? RealOthers;

    private static int RealOthers => _lobby != 0 || Now - _lastAnswer < StaleSeconds ? _people.Others + _elsewhere : 0;

    /// <summary>The number on the list's status line and on the marker: this player too, while they wait.</summary>
    public static int Everyone => Others + (WaitSession.Request != null ? 1 : 0);

    /// <summary>Those who would be told of a room this player opens now. Known only while waiting.</summary>
    public static int Matching => WaitSession.Request == null ? 0 : Pretended?.Matching ?? _people.Matching.Count;

    /// <summary>For the autotest kit: in the waiting lobby, how many Steam says are there and what its owner wrote.</summary>
    public static (int Members, string Counts) InLobby => _lobby == 0 ? (0, "") : (ChatLobbies.MemberCount(_lobby), ChatLobbies.Data(_lobby, LobbyKeys.WaitCounts));

    /// <summary>For the autotest kit: the waiting lobby this player is in (0 = none), and signals from others so far.</summary>
    public static ulong Lobby => _lobby;

    public static int SignalsHeard { get; private set; }

    /// <inheritdoc cref="WaitOverlap.OthersCanMatch"/>
    internal static bool OthersCanMatch => WaitOverlap.OthersCanMatch(Me.Mods);

    /// <summary>For the autotest kit: a friends-only room is told of like a listed one, so that a test needs no room strangers can walk into.</summary>
    internal static bool PretendListed { get; set; }

    public static int SignalsSent { get; private set; }

    private static double Now => Time.GetTicksMsec() / 1000.0;

    // ───────────────────────────── the wait's own steps (WaitSession) ─────────────────────────────

    /// <summary>A wait started, or another one took its place.</summary>
    public static void WaitStarted()
    {
        ChatLobbies.Start();
        ChatLobbies.MakePlace = GiveWayAsync;
        ChatLobbies.MemberChanged -= OnMemberChanged;
        ChatLobbies.MemberChanged += OnMemberChanged;
        _dataCallback ??= Callback<LobbyDataUpdate_t>.Create(OnData);
        _lineCallback ??= Callback<LobbyChatMsg_t>.Create(OnLine);
        _news = new WaitPeopleNews();
        _me = null;
        _retryAt = _pausedUntil = 0;
        _failureLogged = false;
        _changed = true;
        Raise();
    }

    /// <summary>The wait is over. A player who opened a room says so on the way out, so the others look at the list sooner.</summary>
    public static void WaitEnded(WaitEnd why)
    {
        Forget();
        ulong lobby = StepOut();
        if (why == WaitEnd.Together) LoungeTasks.Run(Exit.LeaveSoon(lobby), "leaving the waiting lobby");
        else ChatLobbies.Leave(lobby, What);
        Raise();
    }

    /// <summary>This player no longer counts themselves in the lobby; the number stays as it was until the next answer.</summary>
    /// <returns>The lobby Steam still has them in; 0 = none.</returns>
    private static ulong StepOut()
    {
        ulong lobby = _lobby;
        if (lobby == 0) return 0;
        _elsewhere = RealOthers;
        _lastAnswer = Now;
        _people = WaitPeople.None;
        _lobby = 0;
        return lobby;
    }

    /// <summary>From the wait's timer, four times a second.</summary>
    public static void Tick()
    {
        double now = Now;
        if (WaitSession.Request is not { } request || now < _pausedUntil) return;
        try
        {
            if (_lobby == 0)
            {
                if (!_busy && now >= _retryAt) LoungeTasks.Run(EnterAsync(moveTo: 0), "the waiting lobby");
            }
            else
            {
                PublishMe(request);
                if ((_changed && now - _lastRead >= ReadSeconds) || now - _lastRead >= ReadAnywaySeconds) Read(request);
                if (!_busy && now >= _mergeAt) LoungeTasks.Run(MergeCheckAsync(), "the waiting lobby's check");
            }
            TellOfOthers(now);
        }
        catch (Exception e)
        {
            _pausedUntil = now + RetrySeconds;
            if (!_failureLogged) LoungeLog.Warn("waiting: could not follow the others: " + e);
            _failureLogged = true;
        }
    }

    /// <summary>
    /// "1 more waiting" for people the player hasn't seen yet, while no room is open that all of them could join; not
    /// during a run, where nothing could be done about it.
    /// </summary>
    private static void TellOfOthers(double now)
    {
        int matching = Matching;
        bool onScreen = matching > 0 && NLoungeSubmenu.ShowsMoreWaiting;
        WaitSession.OthersChanged(onScreen ? 0 : matching);
        if (matching == 0 || NGame.Instance?.CurrentRunNode != null) return;
        IReadOnlyList<ulong> who = Pretended == null ? _people.Matching : Enumerable.Range(1, matching).Select(i => (ulong)i).ToList();
        if (onScreen) _news.Seen(who);
        else if (WaitSession.Notice == null && WaitSession.Open.Count == 0 && !LoungeMenu.MenusBusy() && _news.Arrived(who, now)) WaitSession.TellOfOthers(matching);
    }

    // ───────────────────────────── the number alone (the Lounge's list) ─────────────────────────────

    /// <summary>The Lounge's list was read: the number too, when it is due. While waiting it comes from the lobby.</summary>
    public static void ListRead()
    {
        if (WaitSession.Request != null || _busy || Now < _retryAt) return;
        LoungeTasks.Run(CountAsync(), "how many wait");
    }

    private static async Task CountAsync()
    {
        _busy = true;
        int generation = _generation;
        try
        {
            _retryAt = Now + RetrySeconds;
            List<WaitLobbyFound>? found = await SearchAsync();
            if (generation != _generation || found == null) return;
            _elsewhere = WaitLobbies.Count(found, MyVersion());
            Raise();
        }
        finally
        {
            if (generation == _generation) _busy = false;
        }
    }

    // ───────────────────────────── in and out of the lobby ─────────────────────────────

    /// <summary>Into <paramref name="moveTo"/>, the fullest lobby there is, or a new one.</summary>
    private static async Task EnterAsync(ulong moveTo)
    {
        _busy = true;
        int generation = ++_generation;
        try
        {
            _retryAt = Now + RetrySeconds;
            await Exit.MakePlace(0); // waiting again right after leaving a room: the lobby must not be left under this
            if (generation != _generation) return;
            List<WaitLobbyFound>? found = await SearchAsync();
            if (generation != _generation || found == null) return;
            _elsewhere = WaitLobbies.Count(found, MyVersion());
            Raise();
            if (!ChatLobbies.HasPlace) return; // asking a host: the number from outside will do

            ulong lobby = 0;
            WaitLobbyFound? pick = found.FirstOrDefault(f => f.LobbyId == moveTo && moveTo != 0) ?? WaitLobbies.Pick(found);
            if (pick != null && await ChatLobbies.JoinAsync(pick.LobbyId, What, yields: true)) lobby = pick.LobbyId;
            if (Dropped(generation, lobby)) return;
            if (lobby == 0)
            {
                lobby = await ChatLobbies.CreateAsync(WaitLobbies.MaxMembers, new Dictionary<string, string>
                {
                    [LobbyKeys.Protocol] = WaitLobbies.Protocol.ToString(CultureInfo.InvariantCulture),
                    [LobbyKeys.Kind] = WaitLobbies.Kind,
                }, What, yields: true);
                if (Dropped(generation, lobby)) return;
            }
            if (lobby == 0 || WaitSession.Request is not { } request) return;

            _lobby = lobby;
            _elsewhere = WaitLobbies.Count(found, MyVersion(), except: lobby);
            _mergeAt = Now + MergeSeconds;
            _lastCountsWrite = double.NegativeInfinity;
            _published = null;
            _pingWrittenTo = 0;
            PublishMe(request);
            Read(request);
        }
        finally
        {
            if (generation == _generation) _busy = false;
        }
    }

    private static bool Dropped(int generation, ulong lobby)
    {
        if (generation == _generation) return false;
        if (lobby != 0 && lobby != _lobby) ChatLobbies.Leave(lobby, "waiting (over meanwhile)");
        return true;
    }

    /// <summary>
    /// Two lobbies made at the same moment become one (<see cref="WaitLobbies.MoveTo"/>), and what other lobbies say is
    /// read again. This one is left before the other is joined: the chat may hold the second place.
    /// </summary>
    private static async Task MergeCheckAsync()
    {
        _busy = true;
        int generation = _generation;
        ulong target = 0;
        try
        {
            _mergeAt = Now + MergeSeconds;
            _me = null; // an ascension unlocked meanwhile
            List<WaitLobbyFound>? found = await SearchAsync();
            if (generation != _generation || found == null || _lobby == 0) return;
            _elsewhere = WaitLobbies.Count(found, MyVersion(), except: _lobby);
            Raise();
            target = WaitLobbies.MoveTo(_lobby, ChatLobbies.MemberCount(_lobby), found)?.LobbyId ?? 0;
        }
        finally
        {
            if (generation == _generation) _busy = false;
        }
        if (target == 0) return;
        LoungeLog.Info($"waiting: moving from {_lobby} to {target}");
        ChatLobbies.Leave(StepOut(), What);
        await EnterAsync(target);
    }

    /// <summary>
    /// The chat needs the place: out, and back in when a place is free. Often it is the chat of the room this player has just
    /// opened, before or after the wait's own timer saw that room: the others are told first either way.
    /// </summary>
    private static async Task GiveWayAsync()
    {
        try
        {
            ulong lobby = 0;
            if (_lobby != 0 || _busy)
            {
                Forget();
                _retryAt = Now + RetrySeconds;
                lobby = StepOut();
                Raise();
            }
            if (lobby != 0) LoungeLog.Info($"waiting: a chat needs the place of {lobby}");
            await Exit.MakePlace(lobby);
        }
        catch (Exception e)
        {
            LoungeLog.Warn("waiting: could not make place for the chat: " + e); // the chat tries all the same
        }
    }

    /// <summary>What is still on its way from Steam no longer counts.</summary>
    private static void Forget()
    {
        _generation++;
        _busy = false;
    }

    // ───────────────────────────── "I opened a room" ─────────────────────────────

    /// <summary>Hosting a room that is in everyone's list. The others would look in vain for any other.</summary>
    private static bool OpenedARoom() => HostSession.Current is { Lobby.IsAlive: true } s && (PretendListed || s.Visibility.IsListed());

    private static void Signal(ulong lobby)
    {
        if (!ChatSteam.Send(lobby, WaitSignal.Encode())) return;
        SignalsSent++;
        LoungeLog.Info("waiting: told the others that a room opened");
    }

    private static readonly byte[] LineBuffer = new byte[64];

    private static void OnLine(LobbyChatMsg_t msg)
    {
        try
        {
            if (_lobby == 0 || msg.m_ulSteamIDLobby != _lobby) return;
            int length = SteamMatchmaking.GetLobbyChatEntry(new CSteamID(_lobby), (int)msg.m_iChatID, out CSteamID sender, LineBuffer, LineBuffer.Length, out EChatEntryType type);
            ulong who = sender.m_SteamID;
            if (type != EChatEntryType.k_EChatEntryTypeChatMsg || !WaitSignal.Is(LineBuffer, length) || who == ChatSteam.Me || IsBlocked(who)) return;
            SignalsHeard++;
            WaitSession.LookSoon(who);
        }
        catch (Exception e)
        {
            LoungeLog.Warn("waiting: could not read a line: " + e.Message);
        }
    }

    // ───────────────────────────── the members ─────────────────────────────

    private static void OnMemberChanged(ulong lobby, ulong person, bool entered)
    {
        if (lobby == _lobby) _changed = true;
    }

    private static void OnData(LobbyDataUpdate_t update)
    {
        if (_lobby != 0 && update.m_ulSteamIDLobby == _lobby) _changed = true;
    }

    private static LocalProfile Me
    {
        get
        {
            if (_me is { } known) return known;
            LocalProfile me = GameFacts.LocalProfile();
            _myModHash = me.ModHash;
            return _me = me;
        }
    }

    private static string MyVersion() => Me.GameVersion;

    /// <summary>What the others' Lounges need to know: once per lobby, and again when the wait or my facts changed.</summary>
    private static void PublishMe(WaitRequest request)
    {
        LocalProfile me = Me;
        var lobby = new CSteamID(_lobby);
        if (_published is not { } done || done.Lobby != _lobby || !ReferenceEquals(done.Request, request) || !ReferenceEquals(done.Me, me))
        {
            string ad = WaitAdCodec.Encode(WaitAd.Of(request, me.GameVersion, me.MaxAscension ?? 0, _myModHash));
            if (SteamMatchmaking.GetLobbyMemberData(lobby, new CSteamID(me.SteamId), LobbyKeys.MemberWait) != ad)
            {
                SteamMatchmaking.SetLobbyMemberData(lobby, LobbyKeys.MemberWait, ad);
            }
            _published = (_lobby, request, me);
            _changed = true;
        }
        if (_pingWrittenTo == _lobby || LoungeDirectory.LocalPingLocation() is not { } ping) return; // null while Steam still measures
        SteamMatchmaking.SetLobbyMemberData(lobby, LobbyKeys.PingLocation, ping);
        _pingWrittenTo = _lobby;
    }

    private static void Read(WaitRequest request)
    {
        _changed = false;
        _lastRead = Now;
        LocalProfile me = Me;
        var lobby = new CSteamID(_lobby);
        List<ulong> ids = ChatSteam.Members(_lobby);
        if (!ids.Contains(me.SteamId))
        {
            // Steam was away for a while: it no longer has this player in there.
            LoungeLog.Info("waiting: the lobby is gone; looking for another");
            ChatLobbies.Leave(StepOut(), What);
            _retryAt = Now + RetrySeconds;
            Raise();
            return;
        }
        List<WaitMember> members = ids.Select(id =>
        {
            var person = new CSteamID(id);
            WaitAd? ad = WaitAdCodec.Decode(SteamMatchmaking.GetLobbyMemberData(lobby, person, LobbyKeys.MemberWait));
            return new WaitMember(id, ad, ad == null ? null : LoungeDirectory.PingTo(SteamMatchmaking.GetLobbyMemberData(lobby, person, LobbyKeys.PingLocation)));
        }).ToList();
        var mine = new WaitHost(request.Conditions, me.GameVersion, _myModHash, ProfileStore.MyLanguage, LobbyAscension.Preferred(), me.MaxAscension ?? 0, OthersCanMatch);
        _people = WaitLobbies.Look(members, me.SteamId, mine, IsBlocked);
        WriteCounts(members);
        Raise();
    }

    /// <summary>Only the lobby's owner can write its data. Compared with what is there: the owner before may have written it.</summary>
    private static void WriteCounts(IReadOnlyCollection<WaitMember> members)
    {
        if (ChatSteam.Owner(_lobby) != Me.SteamId) return;
        string counts = WaitLobbies.EncodeCounts(members.Where(m => m.Ad != null).Select(m => m.Ad!.GameVersion));
        if (counts == ChatLobbies.Data(_lobby, LobbyKeys.WaitCounts)) return;
        if (Now - _lastCountsWrite < WriteCountsSeconds)
        {
            _changed = true; // at the next read, once it is time
            return;
        }
        if (SteamMatchmaking.SetLobbyData(new CSteamID(_lobby), LobbyKeys.WaitCounts, counts)) _lastCountsWrite = Now;
    }

    private static bool IsBlocked(ulong id) => BlockListStore.Current.IsBlocked(id) || ChatSteam.IsBlocked(id);

    private static async Task<List<WaitLobbyFound>?> SearchAsync()
    {
        try
        {
            List<WaitLobbyFound> found = await LoungeDirectory.FindWaitLobbiesAsync();
            _searchFailed = false;
            _lastAnswer = Now;
            return found;
        }
        catch (Exception e)
        {
            if (!_searchFailed) LoungeLog.Warn("waiting: could not look for the others: " + e.Message);
            _searchFailed = true;
            return null;
        }
    }

    /// <summary>For the autotest kit and pictures; null = the real numbers again.</summary>
    public static void Pretend((int Others, int Matching)? numbers)
    {
        Pretended = numbers;
        _news = new WaitPeopleNews();
        Raise();
    }

    private static void Raise()
    {
        (int, int, bool) now = (Others, Matching, WaitSession.Request != null);
        if (now == _shown) return;
        _shown = now;
        try
        {
            Changed?.Invoke();
        }
        catch (Exception e)
        {
            LoungeLog.Error("waiting: could not show the numbers: " + e);
        }
    }
}
