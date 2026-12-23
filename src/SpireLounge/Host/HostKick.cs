using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using SpireLounge.Core;
using SpireLounge.Game;
using Steamworks;

namespace SpireLounge.Host;

/// <summary>
/// The host sends a player away from a new run's lobby (#65, [Send Away] in the hosting settings).
///
/// The game's own path: <c>NetHostGameService.DisconnectClient(id, NetError.Kicked)</c> closes the Steam connection
/// with the game's "kicked" reason. The game then does the rest as when a player leaves: the lobby drops the player
/// and tells the others, and the player's game leaves the Steam lobby (<c>SteamClient</c> → <c>LeaveLobby</c>) and shows
/// the game's "Disconnected" popup with the kicked text, which the Lounge words as "The host sent you away" (a
/// player without the Lounge reads the game's own "You were kicked from the game.", #163). Steam has no call to remove a lobby member; a player who stays in the Steam lobby
/// (a changed client) can't connect again: the room's <see cref="KickList"/> turns them away at the handshake.
/// </summary>
internal static class HostKick
{
    /// <summary>True when <paramref name="playerId"/> is a player the host can send away right now.</summary>
    public static bool CanKick(HostSession session, ulong playerId) =>
        session.Lobby.IsAlive &&
        session.Lobby.Lobby is StartRunLobby lobby &&
        lobby.NetService is NetHostGameService &&
        Kicks.CanKick(LobbyScreens.Stage(lobby), playerId, SteamUser.GetSteamID().m_SteamID) &&
        lobby.Players.Exists(p => p.id == playerId);

    /// <summary>Sends <paramref name="playerId"/> away and keeps them out of this room; <paramref name="hide"/> also hides them (always).</summary>
    public static bool Kick(HostSession session, ulong playerId, bool hide)
    {
        if (!CanKick(session, playerId) || session.Lobby.Lobby is not StartRunLobby { NetService: NetHostGameService service }) return false;
        PersonTag seen = SpireLounge.Game.PlayerLanguages.Tag(session.Lobby.LobbyId, playerId); // #77: read before they leave
        session.Kicked.Add(playerId);
        LoungeLog.Info($"sent player {playerId} away from lobby {session.Lobby.LobbyId.m_SteamID}{(hide ? " and hid them" : "")}; {session.Kicked.Count} kept out");
        GameCompat.DisconnectClient(service, playerId, NetError.Kicked); // #124: the beta added a parameter
        if (hide) BlockListStore.Block(playerId, BlockScope.Always, BlockSource.Kick, seen);
        return true;
    }
}
