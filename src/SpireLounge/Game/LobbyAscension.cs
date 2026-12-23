using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Saves;
using SpireLounge.Core;

namespace SpireLounge.Game;

/// <summary>
/// The host's ascension through the game's own paths (#49).
///
/// Before a lobby exists: the game opens a hosted lobby at <c>Progress.PreferredMultiplayerAscension</c>, capped by
/// the multiplayer unlock (<c>NAscensionPanel.Initialize</c>, standard and custom screens alike), so the room setup
/// writes that value before the game's hosting runs. It is the same value the game writes whenever the host changes
/// the ascension in a lobby, so the next room starts there too.
///
/// In a lobby: the game's arrows call <c>NAscensionPanel.SetAscensionLevel</c>, whose signal makes the screen call
/// <c>StartRunLobby.SyncAscensionChange</c> (sends <c>LobbyAscensionChangedMessage</c> to the players, saves the
/// preferred value). The hosting settings press the same thing: the screen's panel, or the lobby directly if the
/// panel can't be found.
/// </summary>
internal static class LobbyAscension
{
    private static readonly Dictionary<Type, FieldInfo?> PanelFieldCache = new();

    /// <summary>This player's highest multiplayer ascension (0 when the save can't be read).</summary>
    public static int Unlocked() => GameFacts.MaxMultiplayerAscension() ?? 0;

    /// <summary>This player's unlock for <paramref name="lobby"/>'s run: Blitz's own in a Blitz run (#124), else the multiplayer one.</summary>
    public static int Unlocked(object lobby) =>
        lobby is StartRunLobby s && RoomModes.UsesBlitzAscension(GameCompat.Mode(s), GameCompat.CustomMode(s))
            ? GameCompat.MyMaxBlitzAscension() ?? 0
            : Unlocked();

    /// <summary>The game's last multiplayer ascension; 0 when the save can't be read.</summary>
    public static int Preferred()
    {
        try
        {
            return SaveManager.Instance.Progress.PreferredMultiplayerAscension;
        }
        catch (Exception e)
        {
            LoungeLog.Warn("could not read the last ascension: " + e.Message);
            return 0;
        }
    }

    /// <summary>Where a lobby hosted now would start (the game's own rule).</summary>
    public static int NextRoomStart() => HostAscensions.Start(Preferred(), Unlocked());

    /// <summary>
    /// Makes the next hosted lobby open at <paramref name="ascension"/>: the game's last multiplayer ascension, which
    /// its host lobby starts at. Kept in memory like the game keeps it; the game saves it with its progress.
    /// </summary>
    public static void SetPreferred(int? ascension, string why)
    {
        if (ascension is not int a) return;
        try
        {
            var progress = SaveManager.Instance.Progress;
            int target = Math.Clamp(a, 0, Math.Max(0, progress.MaxMultiplayerAscension));
            if (progress.PreferredMultiplayerAscension == target) return;
            LoungeLog.Info($"ascension for the next room: {progress.PreferredMultiplayerAscension} -> {target} ({why})");
            progress.PreferredMultiplayerAscension = target;
        }
        catch (Exception e)
        {
            LoungeLog.Warn("could not set the ascension to open at: " + e.Message);
        }
    }

    /// <summary>The highest ascension this lobby can be set to: the lowest unlock among its players (<c>StartRunLobby.MaxAscension</c>).</summary>
    public static int Max(object lobby) => lobby is StartRunLobby s ? Math.Clamp(s.MaxAscension, 0, RoomMatch.MaxAscension) : LobbyScreens.Ascension(lobby);

    /// <summary>
    /// Sets the hosted lobby's ascension as the game's arrows would. Only where the host picks it (a new standard or
    /// custom run); the value is kept within the lobby's cap. True when the lobby is there afterwards.
    /// </summary>
    public static bool Set(HostedLobby hosted, int ascension)
    {
        if (hosted.Lobby is not StartRunLobby lobby) return false;
        if (HostAscensions.Source(LobbyScreens.Mode(lobby), RoomStage.Lobby) != AscensionSource.Host) return false;
        int target = Math.Clamp(ascension, 0, Max(lobby));
        if (lobby.Ascension == target) return true;
        int before = lobby.Ascension;
        try
        {
            if (Panel(hosted.Screen) is { } panel && Godot.GodotObject.IsInstanceValid(panel))
            {
                panel.SetAscensionLevel(target); // signal → screen → lobby.SyncAscensionChange, as the arrows do
            }
            if (lobby.Ascension != target)
            {
                LoungeLog.Warn("hosting settings: the ascension panel did not move the lobby; setting it on the lobby");
                lobby.SyncAscensionChange(target); // tells the screen (AscensionChanged), which moves its panel
            }
        }
        catch (Exception e)
        {
            LoungeLog.Error("could not change the ascension: " + e);
        }
        LoungeLog.Info($"hosting settings: ascension {before} -> {lobby.Ascension} (asked {ascension}, cap {Max(lobby)})");
        return lobby.Ascension == target;
    }

    /// <summary>The lobby screen's ascension panel (a private field on the standard and custom screens), by type.</summary>
    internal static NAscensionPanel? Panel(Godot.Node screen)
    {
        Type t = screen.GetType();
        if (!PanelFieldCache.TryGetValue(t, out FieldInfo? field))
        {
            field = null;
            for (Type? cur = t; cur != null && field == null; cur = cur.BaseType)
            {
                field = cur.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)
                    .FirstOrDefault(f => f.FieldType == typeof(NAscensionPanel));
            }
            PanelFieldCache[t] = field;
        }
        return field?.GetValue(screen) as NAscensionPanel;
    }
}
