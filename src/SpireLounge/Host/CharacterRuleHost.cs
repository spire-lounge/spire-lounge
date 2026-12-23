using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Runs;
using SpireLounge.Core;
using SpireLounge.Game;

namespace SpireLounge.Host;

/// <summary>
/// Keeps a hosted new-run lobby within the host's character rule (#30, design doc §4.6). Only the
/// host's Lounge does this, so it holds for vanilla players too:
/// <list type="bullet">
/// <item>Someone picks a character the rule doesn't allow → right after (next frame, once the game has relayed and
/// applied the pick) the host sets them back and tells everyone in that player's name (<see cref="LobbyCharacters.Set"/>).</item>
/// <item>Someone joins → they get their seat's character the same way.</item>
/// <item>The host changes the rule → the whole lobby is brought within it at once (no restart).</item>
/// <item>The run starts → the list the host sends with the start (everyone starts from it) is rewritten to fit the
/// rule, random picks the rule constrains included. This is the guarantee: it holds even if the game stops trusting
/// the name on a relayed message.</item>
/// </list>
/// The rule applies to standard and custom lobbies the player hosts; never to daily runs (the date sets the
/// characters) or a lobby that continues a saved run (no character choice).
/// Locked characters are enforced too (#30 decision 3): the run starts with them like any other.
/// </summary>
internal static class CharacterRuleHost
{
    private static bool _applying;

    /// <summary>
    /// The host's <c>BeginRunForAllPlayers</c> is running (patch #7): random picks resolved now are the run start's,
    /// not a player's choice (#124: the beta's <c>ChangeCharacter</c> no longer says so).
    /// </summary>
    internal static bool BeginningRun { get; set; }

    /// <summary>
    /// The autotest kit's <c>pretend draw</c> (#131): the run start's draw (n → 0..n-1) fixed, so a scenario can give a
    /// player a character they haven't unlocked on purpose. Null (a real draw) outside a test run.
    /// </summary>
    internal static Func<int, int>? PretendDraw { get; set; }

    private static StartRunLobby? _pendingLobby;
    private static ulong? _pendingLast;
    private static bool _scheduled;

    /// <summary>The rule can apply to this session's lobby: a new standard or custom run this player hosts.</summary>
    public static bool Applies(HostSession session) =>
        session.Lobby.Lobby is StartRunLobby lobby && GameCompat.RuleApplies(lobby) // #124: Blitz too, never Dread
        && lobby.NetService.Type == NetGameType.Host;

    /// <summary>The session that owns <paramref name="lobby"/>, when the rule applies to it and is not free.</summary>
    private static HostSession? Enforcing(StartRunLobby lobby) =>
        HostSession.Current is { } s && ReferenceEquals(s.Lobby.Lobby, lobby) && s.Lobby.IsAlive && Applies(s) && !s.CharacterRule.IsFree ? s : null;

    /// <summary>A new host session: players who join it get their seat's character.</summary>
    public static void Attach(HostSession session)
    {
        if (session.Lobby.Lobby is not StartRunLobby lobby) return;
        lobby.PlayerConnected += player =>
        {
            try
            {
                if (player.id != lobby.NetService.NetId) Schedule(lobby, player.id);
            }
            catch (Exception e)
            {
                LoungeLog.Error("character rule on join failed: " + e);
            }
        };
    }

    /// <summary>From the <c>StartRunLobby.ChangeCharacter</c> patch: any character change in a lobby, ours included.</summary>
    public static void OnCharacterChanged(StartRunLobby lobby, ulong playerId, bool isRandomCharacterResolution)
    {
        if (_applying || isRandomCharacterResolution) return;
        if (lobby.NetService.Type != NetGameType.Host || Enforcing(lobby) == null) return;
        Schedule(lobby, playerId);
    }

    /// <summary>The host changed the rule: bring everyone within it now.</summary>
    public static void EnforceNow(HostSession session)
    {
        if (session.Lobby.Lobby is StartRunLobby lobby) Enforce(lobby, lastChanged: null, "rule changed");
    }

    /// <summary>
    /// Seats moved (#122): bring everyone within the rule for their new seats. <paramref name="lastMoved"/> counts as the
    /// player who changed last, so where "no duplicates" clashes it is their pick that gives way (#122).
    /// </summary>
    public static void EnforceNow(HostSession session, ulong lastMoved)
    {
        if (session.Lobby.Lobby is StartRunLobby lobby) Enforce(lobby, lastMoved, "seats moved");
    }

    /// <summary>
    /// A change is checked on the next frame, not inside <c>ChangeCharacter</c>: when the host picks for themself,
    /// the game sends its own message right after ChangeCharacter returns, which would arrive after a correction.
    /// Several changes in one frame are checked once; the last one changed is the one turned back first.
    /// </summary>
    private static void Schedule(StartRunLobby lobby, ulong lastChanged)
    {
        _pendingLobby = lobby;
        _pendingLast = lastChanged;
        if (_scheduled) return;
        _scheduled = true;
        Callable.From(RunPending).CallDeferred();
    }

    private static void RunPending()
    {
        _scheduled = false;
        StartRunLobby? lobby = _pendingLobby;
        ulong? last = _pendingLast;
        _pendingLobby = null;
        _pendingLast = null;
        if (lobby != null) Enforce(lobby, last, "pick");
    }

    private static void Enforce(StartRunLobby lobby, ulong? lastChanged, string why)
    {
        try
        {
            if (Enforcing(lobby) is not { } session || LobbyCharacters.IsBeginningRun(lobby)) return;
            CharacterCatalog catalog = LobbyCharacters.Catalog(lobby);
            CharacterRule rule = CharacterRules.Normalize(session.CharacterRule, catalog);
            RulePlan plan = CharacterRules.Resolve(rule, LobbyCharacters.Players(lobby, session.Seats.SeatOf), catalog, lastChanged);
            if (plan.UniqueBroken) LoungeLog.Warn("character rule: more players than allowed characters; a duplicate is left");
            Apply(lobby, session, plan, tell: true, why);
        }
        catch (Exception e)
        {
            LoungeLog.Error("character rule check failed: " + e);
        }
    }

    /// <summary>
    /// From the <c>StartRunLobby.BeginRunForAllPlayers</c> patch, before the host sends the start: the list everyone
    /// starts from is rewritten to fit the rule. No messages: the start message carries the list.
    /// </summary>
    public static void BeforeBeginRun(StartRunLobby lobby)
    {
        try
        {
            if (Enforcing(lobby) is not { } session || LobbyCharacters.IsBeginningRun(lobby)) return;
            CharacterCatalog catalog = LobbyCharacters.Catalog(lobby);
            CharacterRule rule = CharacterRules.Normalize(session.CharacterRule, catalog);
            RulePlan plan = CharacterRules.ResolveForStart(rule, LobbyCharacters.Players(lobby, session.Seats.SeatOf), catalog, PretendDraw ?? (n => Random.Shared.Next(n)));
            Apply(lobby, session, plan, tell: false, "run start");
            LoungeLog.Info("character rule: run starts with " + string.Join(", ", lobby.Players.OrderBy(p => session.Seats.SeatOf(p.id, p.slotId))
                .Select(p => $"seat {session.Seats.SeatOf(p.id, p.slotId) + 1} {p.character?.Id.Entry}")));
        }
        catch (Exception e)
        {
            LoungeLog.Error("character rule at run start failed; the run starts as the players picked: " + e);
        }
    }

    private static void Apply(StartRunLobby lobby, HostSession session, RulePlan plan, bool tell, string why)
    {
        ulong me = lobby.NetService.NetId;
        foreach (RuleChange change in plan.Changes)
        {
            if (LobbyCharacters.Model(change.Character) is not { } model) continue;
            bool ok;
            _applying = true;
            try
            {
                ok = LobbyCharacters.Set(lobby, change.Id, model, tell);
            }
            finally
            {
                _applying = false;
            }
            int seat = session.Seats.SeatOf(change.Id, lobby.Players.FirstOrDefault(p => p.id == change.Id).slotId) + 1;
            LoungeLog.Info($"character rule ({why}): seat {seat} {change.From} → {change.Character}{(change.Locked ? " (not unlocked by that player)" : "")}{(ok ? "" : " — could not tell the players")}");
            if (tell && change.Id == me) FollowOnHostScreen(session, model);
        }
        if (plan.Changes.Count > 0) session.NotifyCharactersChanged();
    }

    /// <summary>
    /// The host's own screen never refreshes the host's buttons from a change (the game skips the local player), so
    /// press the new character's button for them, as if they had picked it. Not while the host is ready (the buttons
    /// are off then) or when the character is locked for the host (its button only shows the unlock text).
    /// </summary>
    private static void FollowOnHostScreen(HostSession session, CharacterModel model)
    {
        if (session.Lobby.Lobby is not StartRunLobby lobby || lobby.LocalPlayer.isReady) return;
        NCharacterSelectButton? button = Buttons(session.Lobby.Screen).FirstOrDefault(b => b.Character == model);
        if (button == null || button.IsLocked || button.IsSelected) return;
        button.Select();
    }

    private static IEnumerable<NCharacterSelectButton> Buttons(Node node)
    {
        foreach (Node child in node.GetChildren())
        {
            if (child is NCharacterSelectButton b)
            {
                yield return b;
                continue;
            }
            foreach (NCharacterSelectButton inner in Buttons(child)) yield return inner;
        }
    }
}
