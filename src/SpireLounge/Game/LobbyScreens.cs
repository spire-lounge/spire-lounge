using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Transport.Steam;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Runs;
using SpireLounge.Core;
using Steamworks;

namespace SpireLounge.Game;

/// <summary>A lobby this player hosts over Steam, as seen from the lobby screen that owns it.</summary>
internal sealed record HostedLobby(NSubmenu Screen, object Lobby, SteamHost Host, CSteamID LobbyId)
{
    public bool IsAlive => Host.LobbyId is { } id && id == LobbyId;
}

/// <summary>
/// Finds the game's lobby object on any multiplayer lobby screen (character select, daily, custom, and their
/// "continue saved run" variants). The screens keep it in a private field whose name differs per screen,
/// so we look it up by type instead of by name: no patch per screen, and renames don't break it.
/// </summary>
internal static class LobbyScreens
{
    private static readonly Dictionary<Type, FieldInfo?> LobbyFieldCache = new();

    /// <summary>True for the game's lobby screens (any screen that keeps a run lobby).</summary>
    public static bool IsLobbyScreen(NSubmenu? screen) => screen != null && LobbyField(screen.GetType()) != null;

    public static object? FindLobby(NSubmenu screen) => LobbyField(screen.GetType())?.GetValue(screen);

    /// <summary>
    /// This player is in a multiplayer lobby or run now, or hosts one (#199): through the Lounge, the game's own menus or
    /// a Steam invite. A single-player waiting room uses the same screens with another net service, so that is what counts.
    /// </summary>
    public static bool InMultiplayer()
    {
        if (Host.HostSession.Current is { Lobby.IsAlive: true }) return true;
        if (RunManager.Instance is { IsInProgress: true } runs) return IsShared(runs.NetService);
        if (NGame.Instance?.MainMenu?.SubmenuStack.Peek() is not { } top || !IsLobbyScreen(top)) return false;
        return FindLobby(top) switch
        {
            StartRunLobby s => IsShared(s.NetService),
            LoadRunLobby l => IsShared(l.NetService),
            _ => false,
        };
    }

    /// <summary>
    /// [Embark] was pressed in a single-player waiting room (#199): the run is about to start, but the screen is still there
    /// for a moment (a second on the first run, the random character's spin in the beta).
    /// </summary>
    public static bool IsEmbarking(NSubmenu screen) =>
        IsLobbyScreen(screen) && FindLobby(screen) is StartRunLobby { Players.Count: > 0 } lobby && lobby.IsAboutToBeginGame();

    private static bool IsShared(INetGameService? net) => net?.Type is NetGameType.Host or NetGameType.Client;

    /// <summary>The beta's Blitz waiting room (#172), by the type's name: the public game has no such type.</summary>
    public static bool IsBlitz(NSubmenu? screen) => screen?.GetType().Name == "NBlitzScreen";

    /// <summary>The beta's Dread waiting room (#172), by the type's name.</summary>
    public static bool IsDread(NSubmenu? screen) => screen?.GetType().Name == "NDreadScreen";

    private static FieldInfo? LobbyField(Type t)
    {
        if (!LobbyFieldCache.TryGetValue(t, out FieldInfo? field))
        {
            field = null;
            for (Type? cur = t; cur != null && field == null; cur = cur.BaseType)
            {
                field = cur.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)
                    .FirstOrDefault(f => f.FieldType == typeof(StartRunLobby) || f.FieldType == typeof(LoadRunLobby));
            }
            LobbyFieldCache[t] = field;
        }
        return field;
    }

    /// <summary>
    /// How far the lobby behind <paramref name="screen"/> is; <paramref name="hosted"/> is set when this player
    /// hosts it over Steam. A lobby screen without a lobby yet is <see cref="LobbyReadiness.Pending"/>: the daily
    /// screen builds its lobby only after the time server answered (NDailyRunScreen.SetupLobbyForHostOrSingleplayer).
    /// </summary>
    public static LobbyReadiness Readiness(NSubmenu? screen, out HostedLobby? hosted)
    {
        hosted = null;
        if (screen == null || !IsLobbyScreen(screen)) return LobbyReadiness.NotLobbyScreen;
        object? lobby = FindLobby(screen);
        if (lobby == null) return LobbyReadiness.Pending;
        INetGameService? service = lobby switch
        {
            StartRunLobby s => s.NetService,
            LoadRunLobby l => l.NetService,
            _ => null,
        };
        if (service is not NetHostGameService { Type: NetGameType.Host } host) return LobbyReadiness.NotHosted;
        if (host.NetHost is not SteamHost steamHost) return LobbyReadiness.NotHosted;
        if (steamHost.LobbyId is not { } id) return LobbyReadiness.Pending;
        hosted = new HostedLobby(screen, lobby, steamHost, id);
        return LobbyReadiness.Hosted;
    }

    public static RoomGameMode Mode(object lobby) => lobby switch
    {
        StartRunLobby s => GameCompat.Mode(s), // #124: by name; a beta custom run is IsCustom
        LoadRunLobby l => GameCompat.Mode(l),
        _ => RoomGameMode.Unknown,
    };

    /// <summary>A custom run's own mode (Blitz · Dread, #124); null otherwise.</summary>
    public static RoomGameMode? CustomMode(object lobby) => lobby is StartRunLobby s ? GameCompat.CustomMode(s) : null;

    public static RoomStage Stage(object lobby) => lobby is LoadRunLobby ? RoomStage.Loaded : RoomStage.Lobby;

    public static int Ascension(object lobby) => lobby switch
    {
        StartRunLobby s => GameCompat.RunMode(s) == RoomGameMode.Dread ? RoomModes.DreadAscension : s.Ascension, // #124: the run's, not the lobby's 0
        LoadRunLobby l => l.Run.Ascension,
        _ => 0,
    };

    /// <summary>The host's net service behind a lobby this player hosts; null for a lobby they joined.</summary>
    public static NetHostGameService? HostService(object lobby) => lobby switch
    {
        StartRunLobby s => s.NetService as NetHostGameService,
        LoadRunLobby l => l.NetService as NetHostGameService,
        _ => null,
    };

    public static int PlayerCount(object lobby) => lobby switch
    {
        StartRunLobby s => s.Players.Count,
        LoadRunLobby l => l.PlayerCount,
        _ => 0,
    };

    /// <summary>
    /// Each player's seat and character id ("IRONCLAD", …) in a new-run lobby; <see cref="RoomCharacters.Published"/>
    /// turns them into <c>sl.ch</c> (#102).
    /// </summary>
    public static List<SeatCharacter> Seats(object lobby) =>
        lobby is StartRunLobby s
            ? s.Players.Select(p => new SeatCharacter(p.id, p.slotId, p.character?.Id.Entry ?? "")).ToList()
            : new List<SeatCharacter>();

    /// <summary>
    /// Each player's ascension unlock for the lobby's run in a new-run lobby, in seat order (#58): the multiplayer
    /// unlock, Blitz's own in a Blitz run (#124). The game sends both with every join, so the host and every player know it.
    /// </summary>
    public static List<MemberUnlock> MemberUnlocks(object lobby) =>
        lobby is StartRunLobby s
            ? s.Players.OrderBy(p => p.slotId).Select(p => new MemberUnlock(p.id, GameCompat.MaxFor(s, p))).ToList()
            : new List<MemberUnlock>();

    /// <summary>The players of a new-run lobby who pressed Embark (#122: their seats are locked).</summary>
    public static HashSet<ulong> ReadyPlayers(object lobby) =>
        lobby is StartRunLobby s ? s.Players.Where(p => p.isReady).Select(p => p.id).ToHashSet() : new HashSet<ulong>();

    /// <summary>
    /// The seat (slotId) the next player to join a new-run lobby gets, or null when there is none (#31): the game gives
    /// the lowest slot nobody holds (<c>StartRunLobby.TryAddPlayerInFirstAvailableSlot</c>), up to the player limit.
    /// </summary>
    public static int? NextSeat(object lobby, int maxPlayers)
    {
        if (lobby is not StartRunLobby s) return null;
        var used = s.Players.Select(p => p.slotId).ToHashSet();
        for (int i = 0; i < maxPlayers; i++)
        {
            if (!used.Contains(i)) return i;
        }
        return null;
    }

    /// <summary>The game's localized character name, or null for an id the game doesn't know.</summary>
    public static string? CharacterName(string id)
    {
        try
        {
            LocString? s = LocString.GetIfExists("characters", id + ".title");
            return s?.GetFormattedText();
        }
        catch (Exception)
        {
            return null;
        }
    }
}
