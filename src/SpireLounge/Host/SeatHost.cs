using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using SpireLounge.Core;
using SpireLounge.Game;
using Steamworks;

namespace SpireLounge.Host;

/// <summary>
/// The host's seats (#122, <see cref="SeatBroker"/>): the table (<c>sl.seats</c>) and swaps (<c>sl.swap</c>) for a hosted
/// new standard or custom lobby. Players ask with member data; this reads it every second (with the host bar), at once
/// when Steam says a member's data changed, and again shortly while a request is held back or a swap waits (so a hidden
/// lobby screen, whose bar timer stops, still times swaps out). Then it publishes the table and brings the characters
/// within the rule. The table starts from the game's slotIds and lives as long as the lobby. The game has no host
/// migration: when the host leaves, the lobby ends for everyone (a new lobby is a new table).
/// </summary>
internal sealed class SeatHost
{
    private const double FollowUpSeconds = 0.5;

    private static Callback<LobbyDataUpdate_t>? _memberData;

    private readonly HostSession _session;
    private SeatBroker? _broker;
    private bool _stepping;
    private bool _followUp;
    private string? _lastFailure;

    public SeatHost(HostSession session)
    {
        _session = session;
        _memberData ??= Callback<LobbyDataUpdate_t>.Create(OnMemberData);
    }

    /// <summary>Raised after the table or the offers changed (the host's bars and settings window redraw).</summary>
    public event Action? Changed;

    private StartRunLobby? Lobby =>
        _session.Lobby.IsAlive && CharacterRuleHost.Applies(_session) && _session.Lobby.Lobby is StartRunLobby lobby ? lobby : null;

    /// <summary>The table, made from the game's seats the first time it is needed; null for a lobby with no seats to move.</summary>
    public SeatTable? Table => Broker()?.Table;

    /// <summary>Seats can move now: a fixed-seat rule and the run not starting.</summary>
    public bool Open => Broker() is { Locked: false };

    public IReadOnlyList<SeatOffer> Offers => _broker?.Offers ?? Array.Empty<SeatOffer>();

    /// <summary>The seat a player of this lobby holds: the table's (followed to the lobby first), else their slotId.</summary>
    public int SeatOf(ulong id, int slotId)
    {
        if (Broker() is not { } broker || Lobby is not { } lobby) return slotId;
        broker.Table.Sync(lobby.Players.Select(p => (p.id, p.slotId))); // a player who joined this frame
        return broker.Table.SeatOf(id) ?? slotId;
    }

    /// <summary>
    /// The seat the next player to join gets (<c>sl.seat</c>): their game seat (the lowest free slotId) when it is empty
    /// in the table, else the table's lowest empty seat (<see cref="SeatTable.NextFor"/>), under the player limit.
    /// </summary>
    public int? NextSeat(int limit)
    {
        if (Broker() is not { } broker || Lobby is not { } lobby) return null;
        int? next = broker.Table.NextFor(LobbyScreens.NextSeat(lobby, limit));
        return next < limit ? next : null;
    }

    /// <summary>Whether the hosting settings' ◀ (-1) or ▶ (+1) can move <paramref name="id"/> now.</summary>
    public bool CanStep(ulong id, int direction) =>
        Lobby is { } lobby && Broker() is { } broker && broker.Table.SeatOf(id) is { } seat
        && broker.CanHostMove(id, seat + direction, Members(lobby), DateTime.UtcNow);

    private SeatBroker? Broker()
    {
        if (Lobby is not { } lobby) return null;
        if (_broker == null)
        {
            int limit = SteamMatchmaking.GetLobbyMemberLimit(_session.Lobby.LobbyId);
            _broker = new SeatBroker(SeatTable.FromSlots(lobby.Players.Select(p => (p.id, p.slotId)), limit > 0 ? limit : CharacterRules.MaxSeats));
        }
        _broker.Locked = _session.CharacterRule.Kind != CharacterRuleKind.Seats || LobbyCharacters.IsBeginningRun(lobby);
        return _broker;
    }

    /// <summary>
    /// The lobby's players as the broker sees them, with their member data. A player who wrote the language key (#65,
    /// 0.23.0 and later) but not the seat key runs an older Lounge (<see cref="SeatMember.OldLounge"/>).
    /// </summary>
    private List<SeatMember> Members(StartRunLobby lobby)
    {
        ulong me = lobby.NetService.NetId;
        CSteamID id = _session.Lobby.LobbyId;
        // Steamworks gives null (not "") for a member Steam doesn't hold data for at that moment — test-050 run 6: right
        // after a timed-out swap and a ready, every look threw here.
        string Data(ulong who, string key) => SteamMatchmaking.GetLobbyMemberData(id, new CSteamID(who), key) ?? "";
        return lobby.Players.OrderBy(p => p.slotId).Select(p => p.id == me
            ? new SeatMember(p.id, true, p.isReady, Slot: p.slotId)
            : new SeatMember(p.id,
                Data(p.id, LobbyKeys.MemberSeatAware) == "1",
                p.isReady,
                Data(p.id, LobbyKeys.MemberSeatWant),
                Data(p.id, LobbyKeys.MemberSeatAnswer),
                p.slotId,
                Data(p.id, LobbyKeys.MemberLanguage).Length > 0)).ToList();
    }

    /// <summary>Reads the players' requests and answers (from <see cref="HostSession.Sync"/>, Steam's member data callback and the follow-up).</summary>
    public void Step()
    {
        if (_stepping || Lobby is not { } lobby || Broker() is not { } broker) return;
        _stepping = true;
        try
        {
            bool changed = broker.Step(Members(lobby), DateTime.UtcNow);
            After(broker, changed);
            if (broker.NeedsStep) FollowUp();
            _lastFailure = null;
        }
        catch (Exception e)
        {
            // The same failure once, not every second (it would flood the log); a new one, or one after a good look, again.
            string failure = e.GetType().Name + " " + e.StackTrace?.Split('\n').FirstOrDefault();
            if (failure != _lastFailure) LoungeLog.Error("seat step failed: " + e);
            _lastFailure = failure;
        }
        finally
        {
            _stepping = false;
        }
    }

    /// <summary>◀ ▶ on the hosting settings' player line: <paramref name="id"/> one seat to the left (-1) or right (+1).</summary>
    public bool HostStep(ulong id, int direction)
    {
        if (Lobby is not { } lobby || Broker() is not { } broker || broker.Table.SeatOf(id) is not { } seat) return false;
        bool moved = broker.HostMove(id, seat + direction, Members(lobby), DateTime.UtcNow);
        After(broker, moved);
        return moved;
    }

    /// <summary>
    /// The host puts <paramref name="id"/> in <paramref name="seat"/> without asking, like the ◀ ▶ (the autotest kit's
    /// <c>seats</c>, to start a block from known seats). True when they sit there afterwards.
    /// </summary>
    public bool HostMoveTo(ulong id, int seat)
    {
        if (Lobby is not { } lobby || Broker() is not { } broker) return false;
        if (broker.Table.SeatOf(id) == seat) return true;
        bool moved = broker.HostMove(id, seat, Members(lobby), DateTime.UtcNow);
        After(broker, moved);
        return moved;
    }

    /// <summary>The host presses a seat on its own seat bar: an empty one moves it, a taken one asks its player.</summary>
    public void AskMine(int seat, int number)
    {
        if (Lobby is not { } lobby || Broker() is not { } broker) return;
        string before = broker.Table.Encode() + "/" + SeatWire.Offers(broker.Offers);
        broker.Ask(lobby.NetService.NetId, seat, number, Members(lobby), DateTime.UtcNow);
        After(broker, broker.Table.Encode() + "/" + SeatWire.Offers(broker.Offers) != before);
        if (broker.Offers.Count > 0) FollowUp();
    }

    /// <summary>The host takes back its own request (pressing the asked seat again, or the bar saying it was not taken).</summary>
    public void TakeBackMine()
    {
        if (Lobby is not { } lobby || Broker() is not { } broker) return;
        After(broker, broker.TakeBack(lobby.NetService.NetId));
    }

    /// <summary>The host answers a swap someone asked of them (the seat bar's ✓ ✕).</summary>
    public bool AnswerMine(SeatOffer offer, bool yes)
    {
        if (Lobby is not { } lobby || Broker() is not { } broker) return false;
        int before = broker.Offers.Count;
        bool swapped = broker.Answer(lobby.NetService.NetId, new SeatAnswer(offer.From, offer.Number, yes), Members(lobby));
        After(broker, swapped || broker.Offers.Count != before);
        return swapped;
    }

    private void After(SeatBroker broker, bool changed)
    {
        foreach (string line in broker.TakeLog()) LoungeLog.Info(line);
        IReadOnlyList<ulong> moved = broker.TakeMoved();
        if (!changed) return;
        LoungeLog.Info($"seats {broker.Table}, offers {SeatWire.Offers(broker.Offers) ?? "none"}");
        _session.WriteSeats();
        // The rule follows the seats: fixed seats first (both of a swap), then the last mover gives way.
        // A join or a leave alone moves nobody: CharacterRuleHost handles a join itself.
        if (moved.Count > 0) CharacterRuleHost.EnforceNow(_session, moved[^1]);
        CharacterRuleLock.RefreshCurrent(); // the host's own buttons
        Changed?.Invoke();
    }

    /// <summary>One more look shortly: a request held back by the gap, or a swap that times out.</summary>
    private void FollowUp()
    {
        if (_followUp || Engine.GetMainLoop() is not SceneTree tree) return;
        _followUp = true;
        tree.CreateTimer(FollowUpSeconds).Connect(SceneTreeTimer.SignalName.Timeout, Callable.From(() =>
        {
            _followUp = false;
            if (ReferenceEquals(HostSession.Current, _session)) Step();
        }));
    }

    /// <summary>The values for <c>sl.seats</c> and <c>sl.swap</c>; nulls when this lobby has no seats to move.</summary>
    public (string? Seats, string? Offers) Wire()
    {
        if (Broker() is not { } broker) return (null, null);
        return (broker.Table.Encode(), SeatWire.Offers(broker.Offers));
    }

    private static void OnMemberData(LobbyDataUpdate_t update)
    {
        try
        {
            if (update.m_ulSteamIDMember == update.m_ulSteamIDLobby || HostSession.Current is not { } s) return;
            if (s.Lobby.LobbyId.m_SteamID != update.m_ulSteamIDLobby) return;
            s.Seats.Step();
        }
        catch (Exception e)
        {
            LoungeLog.Error("seat member data failed: " + e);
        }
    }
}
