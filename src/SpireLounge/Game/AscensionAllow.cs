using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Lobby;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Runs;
using SpireLounge.Core;
using SpireLounge.Host;
using Steamworks;

namespace SpireLounge.Game;

/// <summary>
/// "Take players with a lower ascension unlock" (#58): they join, and the room keeps the higher ascension.
///
/// The game caps a new-run lobby's ascension at the lowest multiplayer unlock among its players: every join runs
/// <c>StartRunLobby.UpdateMaxMultiplayerAscension</c> (private), which sets <c>MaxAscension</c> to that minimum, tells
/// the screen (<c>MaxAscensionChanged</c> → the ascension panel's cap) and, on the host, lowers the room with
/// <c>SyncAscensionChange</c> (a message to everyone, and the host's last multiplayer ascension is saved lower too).
/// When someone leaves, the host runs it again: the cap goes back up but the ascension stays lowered.
///
/// In a room that takes lower unlocks (<c>sl.al=1</c>), patch #10 replaces that method on every Lounge side, host and
/// players alike: the cap is the host's own unlock (seat 0), so nothing lowers the room, and every ascension panel shows
/// and keeps the host's value. A player without the Lounge (#163) keeps the game's cap on their own screen, which only
/// changes the number their panel shows: the host sends the room's value again after each join
/// (<see cref="ShowAgain"/>); a player with no ascension unlocked at all has no panel, as in the base game. The run starts from each side's
/// <c>StartRunLobby.Ascension</c>, which only the host's messages set (<c>LobbyAscensionChangedMessage</c>), so everyone
/// starts at the host's ascension. Nothing in the game checks a player's unlock against the run's ascension
/// (<c>RunState.CreateForNewRun</c>, <c>Player.CreateForNewRun</c>), and a win only raises the multiplayer unlock when
/// the run's ascension equals it (<c>ProgressSaveManager.IncrementMultiplayerAscension</c>), so a player who played above
/// their unlock skips nothing.
/// </summary>
internal static class AscensionAllow
{
    private static MethodInfo? UpdateMax => GameCompat.UpdateMaxAscensionMethod; // #124: renamed in the beta
    private static readonly MethodInfo? MaxSetter = AccessTools.PropertySetter(typeof(StartRunLobby), nameof(StartRunLobby.MaxAscension));

    private static WeakReference<StartRunLobby>? _clientLobby;
    private static CSteamID _clientSteamLobby;
    private static string? _clientValue;
    private static Callback<LobbyDataUpdate_t>? _lobbyData;

    /// <summary>The ascension the last run started at (the run state's), for the log and the test kit.</summary>
    public static int? LastRunAscension { get; private set; }

    /// <summary>
    /// Each player's character in the last run, in the run's order: for the test kit (#131 checks the host's draw for
    /// "everyone random" — real characters, locked ones too).
    /// </summary>
    public static IReadOnlyList<(ulong Id, string Character)>? LastRunCharacters { get; private set; }

    /// <summary>True when <paramref name="lobby"/> keeps the host's ascension for lower unlocks.</summary>
    public static bool Applies(StartRunLobby lobby)
    {
        if (!GameCompat.UsesMultiplayerAscension(lobby)) return false; // #124: standard and standard custom runs only
        return lobby.NetService.Type switch
        {
            NetGameType.Host => HostSession.Current is { } s && ReferenceEquals(s.Lobby.Lobby, lobby) && s.AllowLowerUnlock,
            NetGameType.Client => SteamLobby(lobby) is { } id && SteamMatchmaking.GetLobbyData(id, LobbyKeys.AllowLowerUnlock) == "1",
            _ => false,
        };
    }

    /// <summary>The host's own unlock (seat 0, the first player of every lobby).</summary>
    public static int HostUnlock(StartRunLobby lobby)
    {
        if (lobby.NetService.Type == NetGameType.Host) return Math.Max(0, GameCompat.MaxStandard(lobby.LocalPlayer));
        StartRunLobbyPlayer? host = lobby.Players.Cast<StartRunLobbyPlayer?>().FirstOrDefault(p => p!.Value.slotId == 0);
        return host is { } h ? Math.Max(0, GameCompat.MaxStandard(h)) : lobby.Players.Count > 0 ? lobby.Players.Max(GameCompat.MaxStandard) : 0;
    }

    /// <summary>
    /// Patch #10's prefix on <c>StartRunLobby.UpdateMaxMultiplayerAscension</c>: in a room that takes lower unlocks, sets
    /// the cap to the host's unlock instead of the lowest one and returns false (the game's method is skipped). True
    /// (the game's own rule) everywhere else, and whenever something can't be read.
    /// </summary>
    public static bool BeforeUpdateMax(StartRunLobby lobby)
    {
        if (lobby.NetService.Type == NetGameType.Client) WatchClient(lobby);
        if (MaxSetter == null || !Applies(lobby)) return true;

        int cap = HostAscensions.LobbyCap(true, HostUnlock(lobby), lobby.Players.Select(GameCompat.MaxStandard));
        if (cap != lobby.MaxAscension)
        {
            int before = lobby.MaxAscension;
            MaxSetter.Invoke(lobby, new object[] { cap });
            lobby.LobbyListener.MaxAscensionChanged();
            LoungeLog.Info($"lower unlocks allowed: ascension cap {before} -> {cap} (the host's unlock; lowest in the room " +
                $"{lobby.Players.Min(GameCompat.MaxStandard)}), ascension stays {lobby.Ascension}");
        }
        if (lobby.NetService.Type == NetGameType.Host && lobby.Ascension > cap) lobby.SyncAscensionChange(cap);
        return false;
    }

    /// <summary>
    /// A new host session (#163): when someone with a lower unlock joins, the game of a player without the Lounge turns
    /// its ascension panel down to the lowest unlock, although the room and the run keep the host's value.
    /// </summary>
    public static void AttachHost(HostSession session)
    {
        if (session.Lobby.Lobby is StartRunLobby lobby) lobby.PlayerConnected += joined => ShowAgain(lobby, joined.id);
    }

    /// <summary>
    /// Sends the room's ascension once more to the players who were already there. The game sends them the join first, on
    /// the same ordered channel, so this arrives after their panel went down and puts it back. It changes nothing on a
    /// Lounge player's side. The one who joined has it from the join itself.
    /// </summary>
    private static void ShowAgain(StartRunLobby lobby, ulong joined)
    {
        try
        {
            if (lobby.NetService is not NetHostGameService host || joined == host.NetId || !Applies(lobby)) return;
            if (lobby.Ascension <= lobby.Players.Min(GameCompat.MaxStandard)) return;
            foreach (ulong id in lobby.Players.Select(p => p.id).Where(id => id != host.NetId && id != joined).ToList())
            {
                host.SendMessage(new LobbyAscensionChangedMessage { ascension = lobby.Ascension }, id);
            }
        }
        catch (Exception e)
        {
            LoungeLog.Warn("lower unlocks: could not send the room's ascension again: " + e.Message);
        }
    }

    /// <summary>
    /// Works the cap out again (the option changed): runs the game's method, which patch #10 replaces in a room that
    /// takes lower unlocks. Going back to the game's rule lowers the room to the lowest unlock, as the game would have.
    /// </summary>
    public static void Recompute(object? lobby)
    {
        if (lobby is not StartRunLobby s || UpdateMax == null) return;
        try
        {
            if (s.Players.Count == 0) return;
            GameCompat.UpdateMaxAscension(s);
        }
        catch (Exception e)
        {
            LoungeLog.Error("could not work out the ascension cap again: " + e);
        }
    }

    /// <summary>
    /// A lobby screen came on top (from the stack watcher): a player's screen works the cap out once more on the next
    /// frame, in case the join's own pass ran before the Steam lobby could be read.
    /// </summary>
    public static void Attach(NSubmenu? screen)
    {
        if (screen == null || !LobbyScreens.IsLobbyScreen(screen)) return;
        Godot.Callable.From(() =>
        {
            try
            {
                if (!Godot.GodotObject.IsInstanceValid(screen)) return;
                if (LobbyScreens.FindLobby(screen) is StartRunLobby { NetService.Type: NetGameType.Client } lobby && Applies(lobby)) Recompute(lobby);
            }
            catch (Exception e)
            {
                LoungeLog.Warn("lower unlocks: attach check failed: " + e.Message);
            }
        }).CallDeferred();
    }

    /// <summary>A player's lobby: when the host turns the option on or off, Steam says the lobby data changed.</summary>
    private static void WatchClient(StartRunLobby lobby)
    {
        if (SteamLobby(lobby) is not { } id) return;
        _clientLobby = new WeakReference<StartRunLobby>(lobby);
        _clientSteamLobby = id;
        _clientValue = SteamMatchmaking.GetLobbyData(id, LobbyKeys.AllowLowerUnlock);
        _lobbyData ??= Callback<LobbyDataUpdate_t>.Create(OnLobbyData);
    }

    private static void OnLobbyData(LobbyDataUpdate_t update)
    {
        try
        {
            if (update.m_ulSteamIDLobby != _clientSteamLobby.m_SteamID || update.m_ulSteamIDMember != update.m_ulSteamIDLobby) return;
            if (_clientLobby == null || !_clientLobby.TryGetTarget(out StartRunLobby? lobby)) return;
            if (lobby.NetService.Type != NetGameType.Client || !lobby.NetService.IsConnected) return;
            string value = SteamMatchmaking.GetLobbyData(_clientSteamLobby, LobbyKeys.AllowLowerUnlock);
            if (value == _clientValue) return;
            _clientValue = value;
            LoungeLog.Info($"the host {(value == "1" ? "now takes" : "no longer takes")} lower ascension unlocks");
            Recompute(lobby);
        }
        catch (Exception e)
        {
            LoungeLog.Warn("lower unlocks: lobby data check failed: " + e.Message);
        }
    }

    private static CSteamID? SteamLobby(StartRunLobby lobby) =>
        lobby.NetService is NetClientGameService { NetClient: MegaCrit.Sts2.Core.Multiplayer.Transport.Steam.SteamClient { LobbyId: { } id } } ? id : null;

    /// <summary>From <c>RunManager.RunStarted</c>: which ascension the run really started at (#58).</summary>
    public static void OnRunStarted(RunState state)
    {
        try
        {
            LastRunAscension = state.AscensionLevel;
            LastRunCharacters = state.Players.Select(p => (p.NetId, p.Character.Id.Entry)).ToList();
            int mine = GameFacts.MaxMultiplayerAscension() ?? -1;
            LoungeLog.Info($"run started at ascension {state.AscensionLevel} (my multiplayer unlock {mine})" +
                (mine >= 0 && state.AscensionLevel > mine ? ": above my unlock (the host's room took lower unlocks)" : ""));
        }
        catch (Exception e)
        {
            LoungeLog.Warn("could not read the run's ascension: " + e.Message);
        }
    }
}
