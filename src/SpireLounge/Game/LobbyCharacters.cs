using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Transport;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using SpireLounge.Core;

namespace SpireLounge.Game;

/// <summary>
/// The game side of the host's character rule (#30, design doc §4.6): the characters the game knows, the players in
/// a new-run lobby as <see cref="RulePlayer"/>s, and setting a player's character the way the game does it.
///
/// The game has no "host sets a player's character" call. A character change is <c>StartRunLobby.ChangeCharacter</c>
/// (private: updates the list and the screen) plus a <c>LobbyPlayerChangedCharacterMessage</c> that every peer applies to
/// the message's sender. The host can send that message in the player's name: <c>NetHostGameService</c> does exactly that
/// when it relays a player's message (private <c>SendMessageToClientInternal</c> with <c>overrideSenderId</c>), and a
/// receiving peer trusts the id in the message (<c>NetClientGameService.OnPacketReceived</c>). Both private members are
/// found by name once; if the game renames them, setting characters is off and the run-start rewrite (a patch) remains.
/// </summary>
internal static class LobbyCharacters
{
    private static readonly MethodInfo? ChangeCharacterMethod =
        AccessTools.Method(typeof(StartRunLobby), "ChangeCharacter", new[] { typeof(ulong), typeof(CharacterModel), typeof(bool) });

    private static readonly FieldInfo? BeginningRunField = AccessTools.Field(typeof(StartRunLobby), "_isBeginningRun");

    private static readonly MethodInfo? SendAsMethod = AccessTools.Method(typeof(NetHostGameService), "SendMessageToClientInternal")
        ?.MakeGenericMethod(typeof(LobbyPlayerChangedCharacterMessage));

    /// <summary>False when this game version lacks what setting a player's character needs.</summary>
    public static bool CanSetCharacters => ChangeCharacterMethod != null && SendAsMethod != null;

    public static string RandomId => ModelDb.Character<RandomCharacter>().Id.Entry;

    /// <summary>The characters for a lobby: random can be picked in a standard or Blitz lobby only (custom throws on it, #124).</summary>
    public static CharacterCatalog Catalog(StartRunLobby lobby) =>
        new(ModelDb.AllCharacters.Select(c => c.Id.Entry).ToList(), RandomId, RoomModes.RandomSelectable(GameCompat.Mode(lobby)));

    /// <summary>The characters a standard lobby shows: for the hosting settings, which can open before any lobby exists.</summary>
    public static CharacterCatalog StandardCatalog(bool randomSelectable) =>
        new(ModelDb.AllCharacters.Select(c => c.Id.Entry).ToList(), RandomId, randomSelectable);

    // ───────────── layout stand-ins (#48) ─────────────

    private const string StandInPrefix = "SPIRE_LOUNGE_STAND_IN_";

    /// <summary>
    /// The autotest kit's <c>fake_characters</c> (#48): the character tickboxes (banned characters, Quick Join) show
    /// this many, padded with stand-ins, so a beta or modded game's longer list can be looked at without one. Stand-ins
    /// are on screen only: ticking one does nothing, and no rule or condition ever holds one. 0 = off (always, outside
    /// a test run).
    /// </summary>
    internal static int LayoutTestCount { get; set; }

    /// <summary><paramref name="ids"/>, padded with stand-ins up to <see cref="LayoutTestCount"/>.</summary>
    public static IReadOnlyList<string> WithStandIns(IReadOnlyList<string> ids)
    {
        if (LayoutTestCount <= ids.Count) return ids;
        return ids.Concat(Enumerable.Range(1, LayoutTestCount - ids.Count).Select(n => StandInPrefix + n)).ToList();
    }

    public static bool IsStandIn(string id) => id.StartsWith(StandInPrefix, StringComparison.Ordinal);

    /// <summary>A stand-in's name: a real character's name (as long as real ones) and its number.</summary>
    public static string StandInName(string id, Func<string, string> realName)
    {
        int n = int.TryParse(id.AsSpan(StandInPrefix.Length), out int parsed) ? parsed : 0;
        List<string> real = ModelDb.AllCharacters.Select(c => c.Id.Entry).ToList();
        string like = real.Count > 0 ? realName(real[(n - 1 + real.Count) % real.Count]) : "Stand-in";
        return like + " " + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public static CharacterModel? Model(string id)
    {
        if (id == RandomId) return ModelDb.Character<RandomCharacter>();
        return ModelDb.AllCharacters.FirstOrDefault(c => c.Id.Entry == id);
    }

    public static bool IsBeginningRun(StartRunLobby lobby) => BeginningRunField?.GetValue(lobby) is true;

    /// <summary>
    /// The lobby's players for the rule. <paramref name="seatOf"/> (id, slotId → seat) gives the Lounge's seat (#122:
    /// the host's table, where players may have moved); without it the seat is the game's slotId.
    /// </summary>
    public static List<RulePlayer> Players(StartRunLobby lobby, Func<ulong, int, int>? seatOf = null) =>
        lobby.Players.Select(p => new RulePlayer(p.id, seatOf?.Invoke(p.id, p.slotId) ?? p.slotId, p.character?.Id.Entry ?? "", Unlocked(p))).ToList();

    private static IReadOnlyCollection<string> Unlocked(StartRunLobbyPlayer p)
    {
        try
        {
            return UnlockState.FromSerializable(p.unlockState).Characters.Select(c => c.Id.Entry).ToHashSet();
        }
        catch (Exception)
        {
            return ModelDb.AllCharacters.Select(c => c.Id.Entry).ToHashSet(); // unreadable: don't prefer anything
        }
    }

    /// <summary>
    /// Sets <paramref name="playerId"/>'s character in the host's lobby (list + screen, like the game's own change) and,
    /// with <paramref name="tell"/>, tells every peer in that player's name. Returns false when the game's members are missing.
    /// </summary>
    public static bool Set(StartRunLobby lobby, ulong playerId, CharacterModel character, bool tell)
    {
        if (ChangeCharacterMethod == null) return false;
        ChangeCharacterMethod.Invoke(lobby, new object[] { playerId, character, false });
        if (!tell) return true;

        var message = new LobbyPlayerChangedCharacterMessage { character = character };
        if (playerId == lobby.NetService.NetId)
        {
            lobby.NetService.SendMessage(message); // the host's own change: the game's normal broadcast
            return true;
        }
        if (lobby.NetService is not NetHostGameService host || SendAsMethod == null) return false;
        int channel = message.Mode.ToChannelId();
        foreach (NetClientData peer in GameCompat.ConnectedPeers(host)) // #124: List<> in the public game, IReadOnlyList<> in the beta
        {
            // The player themself too: their lobby and portrait follow (their own buttons don't, the game never
            // refreshes the local player's buttons from a message).
            if (!peer.readyForBroadcasting) continue;
            SendAsMethod.Invoke(host, new object?[] { message, peer.peerId, channel, (ulong?)playerId });
        }
        return true;
    }
}
