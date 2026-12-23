using System;
using System.Collections;
using System.Reflection;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Transport.Steam;
using MegaCrit.Sts2.Core.Platform.Steam;
using SpireLounge.Core;
using SpireLounge.Game;
using Steamworks;

namespace SpireLounge.Host;

/// <summary>
/// The host's check of a joining player who passed the game's handshake (patch #5, design doc §3.4): someone this host
/// sent away from the room (#65) or blocked (#72) is turned away, in any room this host opens, a saved run's lobby too.
/// Everyone else comes in, with or without SpireLounge (#163, <see cref="LoungeGate"/>).
/// </summary>
internal static class JoinGate
{
    /// <summary>True to let the game go on with the player; false when the player was turned away.</summary>
    public static bool OnHandshakeSucceeded(NetHostGameService service, ulong peerId, PeerVersionInfo version)
    {
        if (HostSession.Current is not { } session || !session.Lobby.IsAlive || !ReferenceEquals(session.Lobby.Host, service.NetHost))
        {
            return true; // not a lobby the Lounge follows (yet): the game decides
        }

        bool blocked = BlockGate.TurnsAway(peerId, SteamUser.GetSteamID().m_SteamID, BlockListStore.Current.IsBlocked, Steam.LoungeDirectory.IsBlocked);
        GateDecision decision = LoungeGate.Decide(session.Kicked.Contains(peerId), blocked);
        if (decision == GateDecision.Blocked)
        {
            // #72: blocked in the Lounge or on Steam. A neutral close text (not the "sent away" of #65): the player's
            // Lounge shows "You can't join this room" in their language (UI/JoinRefusedPopup), a game without the
            // Lounge shows the English text as it is; the host sees who.
            LoungeLog.Info($"turned away player {peerId}: blocked ({(BlockListStore.Current.IsBlocked(peerId) ? "Lounge" : "Steam")})");
            if (!CloseWithText(service, peerId, NetError.ModMismatch, BlockGate.RejectText))
            {
                LoungeLog.Warn($"could not find player {peerId}'s connection: they see the game's mod mismatch without the reason");
            }
            GameCompat.DisconnectClient(service, peerId, NetError.ModMismatch); // #124: the beta added a parameter
            HostNotice.Show(session, "BLOCK.hostNotice", peerId);
            return false;
        }
        if (decision == GateDecision.Kicked)
        {
            // #65: sent away from this room earlier. The game's own "kicked" close: their join fails with the game's
            // kicked popup (the Lounge's text, "The host sent you away…"). No mod-mismatch line on the host's screen.
            LoungeLog.Info($"turned away player {peerId}: sent away from this room earlier");
            GameCompat.DisconnectClient(service, peerId, NetError.Kicked); // #124: the beta added a parameter
            return false;
        }

        if (!LoungeGate.HasLounge(version.gameplayAffectingMods, version.otherMods))
        {
            LoungeLog.Info($"player {peerId} joins without SpireLounge ({session.Visibility} room, {LobbyScreens.Stage(session.Lobby.Lobby)}, game {version.version})");
        }
        return true;
    }

    /// <summary>
    /// Whether a player connected to this host has SpireLounge, from the mod list their game sent in the handshake; null
    /// when they aren't connected (or aren't a player of this host's Steam lobby).
    /// </summary>
    public static bool? HasLounge(HostSession session, ulong peerId) =>
        session.Lobby.IsAlive && LobbyScreens.HostService(session.Lobby.Lobby)?.GetVersionInfoForPeer(peerId) is { } version
            ? LoungeGate.HasLounge(version.gameplayAffectingMods, version.otherMods)
            : null;

    // SteamHost keeps its connections in a private list of a private struct { conn, netId }.
    private static readonly FieldInfo? ConnectionsField = typeof(SteamHost).GetField("_connections", BindingFlags.Instance | BindingFlags.NonPublic);
    private static bool _warnedNoConnections;

    /// <summary>
    /// Closes <paramref name="peerId"/>'s connection with <paramref name="reason"/> and a close text the player's game
    /// shows (#70, #72). The game closes the connection again afterwards without a text; Steam ignores that second
    /// close (the handle is gone) and the player keeps this reason and text. False when the connection wasn't found.
    /// </summary>
    internal static bool CloseWithText(NetHostGameService service, ulong peerId, NetError reason, string text)
    {
        if (service.NetHost is not SteamHost host || FindConnection(host, peerId) is not { } conn) return false;
        return SteamNetworkingSockets.CloseConnection(conn, (int)reason.ToSteam(), text, true);
    }

    private static HSteamNetConnection? FindConnection(SteamHost host, ulong peerId)
    {
        try
        {
            if (ConnectionsField?.GetValue(host) is IEnumerable list)
            {
                foreach (object item in list)
                {
                    Type t = item.GetType();
                    if (t.GetField("netId")?.GetValue(item) is SteamNetworkingIdentity id && id.GetSteamID64() == peerId &&
                        t.GetField("conn")?.GetValue(item) is HSteamNetConnection conn)
                    {
                        return conn;
                    }
                }
                return null;
            }
        }
        catch (Exception e)
        {
            LoungeLog.Warn("could not read the host's connections: " + e.Message);
        }
        if (!_warnedNoConnections)
        {
            _warnedNoConnections = true;
            LoungeLog.Warn("SteamHost._connections not found: turned-away players see the game's mod mismatch without the reason");
        }
        return null;
    }
}
