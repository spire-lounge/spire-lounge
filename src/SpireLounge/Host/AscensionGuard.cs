using System;
using Godot;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Lobby;
using MegaCrit.Sts2.Core.Nodes.Vfx.Ui;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Runs;
using SpireLounge.Core;
using SpireLounge.Game;
using SpireLounge.Localization;

namespace SpireLounge.Host;

/// <summary>
/// The host side of "a room that doesn't take lower unlocks turns them away, whichever way they come" (#70,
/// <see cref="AscensionGate"/>). Runs on the host when a player asks to join a new run's lobby (patch #12), before the
/// game adds them: the join request is where the player's multiplayer unlock first reaches the host (the handshake
/// has only versions and mods). A player whose unlock is below the room's ascension in a room without "Take lower
/// unlocks" is turned away there, so the game never lowers the room
/// (<c>StartRunLobby.UpdateMaxMultiplayerAscension</c> runs only after a player was added).
///
/// The player's game shows the Lounge's popup ("This room is A10…", <see cref="AscensionGatePopup"/>); the host sees
/// the game's own "couldn't join" line (<c>NFailedJoinVfx</c>) with the Lounge's text: "&lt;name&gt; couldn't join:
/// their unlock is too low (A3 &lt; A10)".
/// </summary>
internal static class AscensionGuard
{
    /// <summary>True to let the game go on with the join request; false when the player was turned away.</summary>
    public static bool OnJoinRequest(StartRunLobby lobby, ClientLobbyJoinRequestMessage message, ulong senderId)
    {
        if (lobby.NetService is not NetHostGameService service) return true;
        // The daily's ascension is the day's, Dread's is 10; Blitz has its own unlock and never takes lower ones (#124).
        bool blitz = RoomModes.UsesBlitzAscension(GameCompat.Mode(lobby), GameCompat.CustomMode(lobby));
        if (!GameCompat.UsesMultiplayerAscension(lobby) && !blitz) return true;
        if (HostSession.Current is not { } session || !session.Lobby.IsAlive || !ReferenceEquals(session.Lobby.Lobby, lobby))
        {
            return true; // not a lobby the Lounge follows (yet): the game decides
        }

        if (GameCompat.JoinUnlock(lobby, message) is not int unlock) return true; // unreadable: the game decides
        int room = lobby.Ascension;
        if (!AscensionGate.TurnsAway(session.AllowLowerUnlock && !blitz, room, unlock)) return true;

        LoungeLog.Info($"turned away player {senderId}: {(blitz ? "Blitz" : "multiplayer")} unlock {unlock} is below the room's ascension {room} " +
            "and the room doesn't take lower unlocks");
        // The text first (the player's popup reads it), then the game's own disconnect: the lobby drops the connecting
        // player as when someone leaves before joining ("not found in players list").
        if (!JoinGate.CloseWithText(service, senderId, NetError.ModMismatch, AscensionGate.RejectText(room)))
        {
            LoungeLog.Warn($"could not find player {senderId}'s connection: they see the game's mod mismatch without the reason");
        }
        GameCompat.DisconnectClient(service, senderId, NetError.ModMismatch); // #124: the beta added a parameter
        ShowHostNotice(session, senderId, unlock, room);
        return false;
    }

    private static void ShowHostNotice(HostSession session, ulong playerId, int unlock, int room)
    {
        try
        {
            if (!GodotObject.IsInstanceValid(session.Lobby.Screen) || !session.Lobby.Screen.IsInsideTree()) return;
            string name = TextSanitizer.CleanText(PlatformUtil.GetPlayerNameRaw(PlatformType.Steam, playerId), LobbyLimits.HostNameMaxChars);
            string text = LoungeText.Format("ASCGATE.host",
                ("name", LoungeText.EscapeBbcode(name)), ("mine", AscensionGate.Tag(unlock)), ("asc", AscensionGate.Tag(room)));
            session.Lobby.Screen.AddChildSafely(NFailedJoinVfx.Create(text)); // as the game adds its own "couldn't join"
        }
        catch (Exception e)
        {
            LoungeLog.Warn("could not show the turned-away notice: " + e.Message);
        }
    }
}
