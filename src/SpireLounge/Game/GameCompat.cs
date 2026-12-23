using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Lobby;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Timeline.Epochs;
using SpireLounge.Core;

namespace SpireLounge.Game;

/// <summary>
/// One DLL for both game branches (#124, #126): the public game (0.111.x) and the beta (0.113+, Blitz · Dread · the
/// Fool). Every game member that differs between them is reached here, by name, never written in code, so the Lounge
/// compiles against either and runs on either. What is missing turns its feature off with one warning.
///
/// <para>Enum members differ too, and their values are compiled in: <c>GameMode.Custom</c> is 3 in the public game and 3
/// is <c>Dread</c> in the beta. So a game mode is only ever read by its name (<see cref="Enum.GetName(Type, object)"/>
/// on the running game's enum) and written by name (<see cref="Enum.TryParse(Type, string, out object)"/>).</para>
///
/// <list type="table">
/// <listheader><term>public 0.111</term><description>beta 0.115</description></listheader>
/// <item><term><c>GameMode { None, Standard, Daily, Custom }</c></term><description><c>{ None, Standard, Daily, Dread, Blitz }</c> + <c>StartRunLobby.IsCustom</c></description></item>
/// <item><term><c>StartRunLobbyPlayer.maxMultiplayerAscensionUnlocked</c></term><description><c>maxStandardAscension</c> · <c>maxBlitzAscension</c> · <c>isRotatingDread</c></description></item>
/// <item><term><c>ClientLobbyJoinRequestMessage.maxAscensionUnlocked</c></term><description><c>maxStandardAscension</c> · <c>maxBlitzAscension</c></description></item>
/// <item><term><c>StartRunLobby.UpdateMaxMultiplayerAscension()</c></term><description><c>UpdateMaxSharedAscension(bool sync = true)</c></description></item>
/// <item><term><c>StartRunLobby.ChangeCharacter(…, bool isRandomCharacterResolution)</c></term><description><c>ChangeCharacter(…, bool isRotatingDread)</c></description></item>
/// <item><term><c>N…Screen.SelectCharacter(button, CharacterModel)</c></term><description><c>SelectCharacter(button)</c></description></item>
/// <item><term><c>NMultiplayerHostSubmenu.StartHostAsync(mode, overlay, stack)</c></term><description><c>StartHostAsync(mode, bool isCustom, overlay, stack)</c></description></item>
/// <item><term><c>NSubmenuButton.SetIconAndLocalization(prefix)</c></term><description><c>SetLocalization(prefix)</c> + <c>SetIcon(file)</c></description></item>
/// <item><term><c>NSubmenuButton</c>'s picture: <c>Icon</c> (<c>TextureRect</c>, framed pictures)</term><description><c>%SubmenuPortrait</c> (<c>NSubmenuPortrait : TextureRect</c> under its own <c>Frame</c>)</description></item>
/// <item><term><c>ProgressState.NumberOfRuns</c></term><description><c>GetTotalNumberOfRuns()</c> · <c>MaxBlitzAscension</c></description></item>
/// <item><term><c>NHotkeyManager.Push/Remove…Binding(hotkey, action)</c></term><description><c>(hotkey, Node owner, action[, long sequence])</c></description></item>
/// <item><term>—</term><description><c>BlitzEpoch</c> · <c>DreadEpoch</c> (the modes' unlocks)</description></item>
/// </list>
/// </summary>
internal static class GameCompat
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly ConcurrentDictionary<string, bool> Warned = new();

    /// <summary>Logs a missing member once per run.</summary>
    private static void WarnOnce(string what)
    {
        if (Warned.TryAdd(what, true)) LoungeLog.Warn("this game version has no " + what + "; that part of the Lounge is off");
    }

    // ───────────────────────────── game modes ─────────────────────────────

    private static readonly PropertyInfo? LobbyIsCustom = AccessTools.Property(typeof(StartRunLobby), "IsCustom");

    /// <summary>The running game's name of <paramref name="mode"/>: "Standard", "Daily", "Custom" (public), "Blitz", "Dread" (beta).</summary>
    public static string Name(GameMode mode) => Enum.GetName(typeof(GameMode), mode) ?? "";

    /// <summary>The game has <paramref name="name"/> ("Blitz", "Dread", "Custom") as a game mode.</summary>
    public static bool HasMode(string name) => Enum.IsDefined(typeof(GameMode), name);

    /// <summary>The game has the Blitz and Dread modes (beta 0.113+).</summary>
    public static bool HasNewModes => HasMode("Blitz");

    /// <summary>A custom run in a beta game: the lobby's <c>IsCustom</c> (the public game has <c>GameMode.Custom</c> instead).</summary>
    public static bool IsCustom(StartRunLobby lobby)
    {
        if (Name(lobby.GameMode) == "Custom") return true;
        return LobbyIsCustom?.GetValue(lobby) is true;
    }

    /// <summary>The lobby's mode for the Lounge: a custom run is <see cref="RoomGameMode.Custom"/> whatever its own mode.</summary>
    public static RoomGameMode Mode(StartRunLobby lobby) => IsCustom(lobby) ? RoomGameMode.Custom : Map(Name(lobby.GameMode));

    /// <summary>A saved run's lobby: its mode (a custom save shows as its mode; the public game names it Custom).</summary>
    public static RoomGameMode Mode(LoadRunLobby lobby) => Map(Name(lobby.GameMode));

    /// <summary>A custom run's own mode (<see cref="RoomInfo.CustomMode"/>): Blitz or Dread; null for standard or any other run.</summary>
    public static RoomGameMode? CustomMode(StartRunLobby lobby)
    {
        if (!IsCustom(lobby)) return null;
        RoomGameMode own = Map(Name(lobby.GameMode));
        return own is RoomGameMode.Blitz or RoomGameMode.Dread ? own : null;
    }

    /// <summary>The run's rules: a custom run's own mode, else the mode (<see cref="RoomModes.RunMode(RoomGameMode, RoomGameMode?)"/>).</summary>
    public static RoomGameMode RunMode(StartRunLobby lobby) => RoomModes.RunMode(Mode(lobby), CustomMode(lobby));

    /// <summary>The players' multiplayer unlock caps the lobby: a standard run, or a standard custom run.</summary>
    public static bool UsesMultiplayerAscension(StartRunLobby lobby) => RoomModes.UsesMultiplayerAscension(Mode(lobby), CustomMode(lobby));

    /// <summary>The host's character rule can apply: standard, custom (not custom Dread) and Blitz runs.</summary>
    public static bool RuleApplies(StartRunLobby lobby) => RoomModes.RuleApplies(Mode(lobby), CustomMode(lobby));

    private static RoomGameMode Map(string name) => name switch
    {
        "Standard" => RoomGameMode.Standard,
        "Daily" => RoomGameMode.Daily,
        "Custom" => RoomGameMode.Custom,
        "Blitz" => RoomGameMode.Blitz,
        "Dread" => RoomGameMode.Dread,
        _ => RoomGameMode.Unknown,
    };

    /// <summary>
    /// How this game hosts <paramref name="mode"/>: the game mode and whether it is a custom run. Public game: custom is
    /// <c>GameMode.Custom</c>. Beta: custom is <c>(Standard, isCustom: true)</c>. Null when the game lacks the mode.
    /// </summary>
    public static (GameMode Mode, bool IsCustom)? ToGame(RoomGameMode mode)
    {
        switch (mode)
        {
            case RoomGameMode.Standard:
                return (GameMode.Standard, false);
            case RoomGameMode.Daily:
                return (GameMode.Daily, false);
            case RoomGameMode.Custom:
                if (Enum.TryParse(typeof(GameMode), "Custom", out object? custom)) return ((GameMode)custom!, false);
                return LobbyIsCustom != null ? (GameMode.Standard, true) : null;
            case RoomGameMode.Blitz:
            case RoomGameMode.Dread:
                return Enum.TryParse(typeof(GameMode), mode.ToString(), out object? m) ? ((GameMode)m!, false) : null;
            default:
                return null;
        }
    }

    // ───────────────────────────── hosting ─────────────────────────────

    private static readonly MethodInfo? StartHostMethod = typeof(NMultiplayerHostSubmenu)
        .GetMethods(BindingFlags.Static | BindingFlags.Public)
        .Where(m => m.Name == "StartHostAsync")
        .OrderByDescending(m => m.GetParameters().Length)
        .FirstOrDefault();

    /// <summary>
    /// The game's hosting (<c>NMultiplayerHostSubmenu.StartHostAsync</c>) in <paramref name="mode"/>: what the mode
    /// choice's buttons do. Null (nothing done) when this game can't host that mode.
    /// </summary>
    public static Task? StartHost(RoomGameMode mode, Control loadingOverlay, NSubmenuStack stack)
    {
        if (ToGame(mode) is not { } game)
        {
            WarnOnce("game mode " + mode);
            return null;
        }
        if (StartHostMethod == null)
        {
            WarnOnce("NMultiplayerHostSubmenu.StartHostAsync");
            return null;
        }
        object[] args = StartHostMethod.GetParameters().Length == 4
            ? new object[] { game.Mode, game.IsCustom, loadingOverlay, stack }
            : new object[] { game.Mode, loadingOverlay, stack };
        return StartHostMethod.Invoke(null, args) as Task;
    }

    // ───────────────────────────── unlocks ─────────────────────────────

    private static readonly FieldInfo? PlayerStandard =
        AccessTools.Field(typeof(StartRunLobbyPlayer), "maxMultiplayerAscensionUnlocked") ?? AccessTools.Field(typeof(StartRunLobbyPlayer), "maxStandardAscension");

    private static readonly FieldInfo? PlayerBlitz = AccessTools.Field(typeof(StartRunLobbyPlayer), "maxBlitzAscension");
    private static readonly FieldInfo? PlayerRotating = AccessTools.Field(typeof(StartRunLobbyPlayer), "isRotatingDread");

    private static readonly FieldInfo? JoinStandard =
        AccessTools.Field(typeof(ClientLobbyJoinRequestMessage), "maxAscensionUnlocked") ?? AccessTools.Field(typeof(ClientLobbyJoinRequestMessage), "maxStandardAscension");

    private static readonly FieldInfo? JoinBlitz = AccessTools.Field(typeof(ClientLobbyJoinRequestMessage), "maxBlitzAscension");

    /// <summary>A player's multiplayer ascension unlock as the lobby got it (0 when unreadable).</summary>
    public static int MaxStandard(StartRunLobbyPlayer p) => ReadInt(PlayerStandard, p, "StartRunLobbyPlayer's ascension unlock");

    /// <summary>A player's Blitz ascension unlock (0 in a game without Blitz).</summary>
    public static int MaxBlitz(StartRunLobbyPlayer p) => PlayerBlitz == null ? 0 : ReadInt(PlayerBlitz, p, "StartRunLobbyPlayer.maxBlitzAscension");

    /// <summary>The unlock that caps <paramref name="lobby"/>'s ascension for <paramref name="p"/>: Blitz's own in a Blitz run.</summary>
    public static int MaxFor(StartRunLobby lobby, StartRunLobbyPlayer p) =>
        RoomModes.UsesBlitzAscension(Mode(lobby), CustomMode(lobby)) ? MaxBlitz(p) : MaxStandard(p);

    /// <summary>The player plays Dread's rotating streak (always false in a game without Dread).</summary>
    public static bool IsRotatingDread(StartRunLobbyPlayer p) => PlayerRotating?.GetValue(p) is true;

    /// <summary>The joining player's unlock for <paramref name="lobby"/>'s run (Blitz's own in a Blitz run); null when unreadable.</summary>
    public static int? JoinUnlock(StartRunLobby lobby, ClientLobbyJoinRequestMessage message)
    {
        FieldInfo? f = RoomModes.UsesBlitzAscension(Mode(lobby), CustomMode(lobby)) ? JoinBlitz : JoinStandard;
        if (f == null)
        {
            WarnOnce("join request ascension unlock");
            return null;
        }
        return f.GetValue(message) is int v ? v : null;
    }

    private static int ReadInt(FieldInfo? f, object boxed, string what)
    {
        if (f == null)
        {
            WarnOnce(what);
            return 0;
        }
        return f.GetValue(boxed) is int v ? v : 0;
    }

    private static readonly PropertyInfo? ProgressBlitzMax = AccessTools.Property(typeof(ProgressState), "MaxBlitzAscension");

    /// <summary>This player's Blitz ascension unlock; null in a game without Blitz or when the save can't be read.</summary>
    public static int? MyMaxBlitzAscension()
    {
        if (ProgressBlitzMax == null) return null;
        try
        {
            return ProgressBlitzMax.GetValue(SaveManager.Instance.Progress) is int v ? Math.Clamp(v, 0, RoomMatch.MaxAscension) : null;
        }
        catch (Exception e)
        {
            LoungeLog.Warn("could not read the Blitz unlock: " + e.Message);
            return null;
        }
    }

    private static readonly PropertyInfo? ProgressBlitzPreferred = AccessTools.Property(typeof(ProgressState), "PreferredBlitzAscension");

    /// <summary>The game's last Blitz ascension (a Blitz lobby opens at it, capped by the Blitz unlock); null without Blitz.</summary>
    public static int? MyPreferredBlitzAscension()
    {
        if (ProgressBlitzPreferred == null) return null;
        try
        {
            return ProgressBlitzPreferred.GetValue(SaveManager.Instance.Progress) is int v
                ? Math.Clamp(v, 0, MyMaxBlitzAscension() ?? RoomMatch.MaxAscension)
                : null;
        }
        catch (Exception e)
        {
            LoungeLog.Warn("could not read the last Blitz ascension: " + e.Message);
            return null;
        }
    }

    private static readonly MethodInfo? IsEpochRevealedMethod = typeof(SaveManager).GetMethods(BindingFlags.Instance | BindingFlags.Public)
        .FirstOrDefault(m => m.Name == "IsEpochRevealed" && m.IsGenericMethodDefinition && m.GetParameters().Length == 0);

    /// <summary>The epoch type <paramref name="name"/> (e.g. "BlitzEpoch") in the game's epochs, or null when this game lacks it.</summary>
    private static Type? Epoch(string name) => typeof(DailyRunEpoch).Assembly.GetType(typeof(DailyRunEpoch).Namespace + "." + name);

    /// <summary>
    /// The modes this player has unlocked that need their own unlock (Blitz: <c>BlitzEpoch</c>, Dread: <c>DreadEpoch</c>
    /// — what the game's host menu and host check read). Null in a game without them, or when the save can't be read.
    /// </summary>
    public static IReadOnlyCollection<RoomGameMode>? MyUnlockedModes()
    {
        if (PretendModeLocks is { } pretend && HasNewModes) return ModeUnlocks.Unlocked(new[] { RoomGameMode.Blitz, RoomGameMode.Dread }, pretend);
        if (!HasNewModes || IsEpochRevealedMethod == null) return null;
        try
        {
            var modes = new List<RoomGameMode>();
            foreach ((RoomGameMode mode, string epoch) in new[] { (RoomGameMode.Blitz, "BlitzEpoch"), (RoomGameMode.Dread, "DreadEpoch") })
            {
                if (Epoch(epoch) is not { } t)
                {
                    WarnOnce(epoch);
                    return null;
                }
                if (IsEpochRevealedMethod.MakeGenericMethod(t).Invoke(SaveManager.Instance, null) is true) modes.Add(mode);
            }
            return modes;
        }
        catch (Exception e)
        {
            LoungeLog.Warn("could not read the mode unlocks: " + e.Message);
            return null;
        }
    }

    /// <summary>
    /// Test kit only (#182, <c>pretend modeLocks</c>): the locks the Lounge sees instead of the save's — in memory, for
    /// pictures of locked Blitz · Dread rooms on an account that has them. Null = the save's.
    /// </summary>
    internal static IReadOnlyList<ModeLock>? PretendModeLocks { get; set; }

    private static readonly MethodInfo? EpochGetIdMethod = typeof(MegaCrit.Sts2.Core.Timeline.EpochModel).GetMethods(BindingFlags.Static | BindingFlags.Public)
        .FirstOrDefault(m => m.Name == "GetId" && m.IsGenericMethodDefinition && m.GetParameters().Length == 0);

    // The public game's CharacterStats has no HighestAscensionWon; Dread needs it, and only the beta has Dread.
    private static readonly PropertyInfo? HighestWonProperty = AccessTools.Property(typeof(CharacterStats), "HighestAscensionWon");

    /// <summary>
    /// What is left before Blitz · Dread open (#182), read from the save the way the game decides it at a run's end
    /// (<see cref="ModeUnlocks"/>): read-only. Empty when both are open; null in a game without them, or when the save
    /// can't be read.
    /// </summary>
    public static IReadOnlyList<ModeLock>? MyModeLocks()
    {
        if (!HasNewModes) return null;
        if (PretendModeLocks is { } pretend) return pretend;
        if (EpochGetIdMethod == null) return null;
        try
        {
            ProgressState progress = SaveManager.Instance.Progress;
            (bool Revealed, bool Obtained)? State(string epoch)
            {
                if (Epoch(epoch) is not { } t || EpochGetIdMethod.MakeGenericMethod(t).Invoke(null, null) is not string id)
                {
                    WarnOnce(epoch);
                    return null;
                }
                return (progress.IsEpochRevealed(id), progress.IsEpochObtained(id));
            }

            if (State("BlitzEpoch") is not { } blitz || State("DreadEpoch") is not { } dread) return null;
            var locks = new List<ModeLock>();
            if (ModeUnlocks.Blitz(blitz.Revealed, blitz.Obtained) is { } b) locks.Add(b);
            if (!dread.Revealed)
            {
                if (HighestWonProperty == null)
                {
                    WarnOnce("CharacterStats.HighestAscensionWon");
                    return null;
                }
                List<int> won = MegaCrit.Sts2.Core.Models.ModelDb.AllCharacters
                    .Select(c => progress.GetStatsForCharacter(c.Id) is { } s && HighestWonProperty.GetValue(s) is int n ? n : 0)
                    .ToList();
                if (ModeUnlocks.Dread(false, dread.Obtained, won) is { } d) locks.Add(d);
            }
            return locks;
        }
        catch (Exception e)
        {
            LoungeLog.Warn("could not read what opens the modes: " + e.Message);
            return null;
        }
    }

    /// <summary>The lock on <paramref name="mode"/>, if this player has one (#182).</summary>
    public static ModeLock? MyModeLock(RoomGameMode mode) => ModeUnlocks.For(MyModeLocks(), mode);

    /// <summary>The player can host <paramref name="mode"/> as the game's mode choice allows (daily and custom by their epochs, Blitz · Dread by theirs).</summary>
    public static bool CanHost(RoomGameMode mode)
    {
        if (ToGame(mode) == null) return false;
        var save = SaveManager.Instance;
        return mode switch
        {
            RoomGameMode.Standard => true,
            RoomGameMode.Daily => save.IsEpochRevealed<DailyRunEpoch>(),
            RoomGameMode.Custom => save.IsEpochRevealed<CustomAndSeedsEpoch>(),
            RoomGameMode.Blitz or RoomGameMode.Dread => MyUnlockedModes()?.Contains(mode) == true,
            _ => false,
        };
    }

    private static readonly PropertyInfo? NumberOfRunsProperty = AccessTools.Property(typeof(ProgressState), "NumberOfRuns");
    private static readonly MethodInfo? TotalRunsMethod = AccessTools.Method(typeof(ProgressState), "GetTotalNumberOfRuns", Type.EmptyTypes);

    /// <summary>How many runs this player has played (the game hosts first-timers straight into standard); null when unreadable.</summary>
    public static int? NumberOfRuns()
    {
        object progress = SaveManager.Instance.Progress;
        object? v = NumberOfRunsProperty != null ? NumberOfRunsProperty.GetValue(progress) : TotalRunsMethod?.Invoke(progress, null);
        if (v is int n) return n;
        WarnOnce("ProgressState.NumberOfRuns");
        return null;
    }

    // ───────────────────────────── lobby members ─────────────────────────────

    private static readonly MethodInfo? UpdateMaxMethod =
        AccessTools.Method(typeof(StartRunLobby), "UpdateMaxMultiplayerAscension") ?? AccessTools.Method(typeof(StartRunLobby), "UpdateMaxSharedAscension");

    /// <summary>The game's "cap the lobby at the lowest unlock" (patch #10's target): its name differs per branch.</summary>
    public static MethodInfo? UpdateMaxAscensionMethod => UpdateMaxMethod;

    /// <summary>Runs the game's cap rule again (with its default arguments).</summary>
    public static bool UpdateMaxAscension(StartRunLobby lobby)
    {
        if (UpdateMaxMethod == null)
        {
            WarnOnce("StartRunLobby.UpdateMaxMultiplayerAscension");
            return false;
        }
        object?[] args = UpdateMaxMethod.GetParameters().Select(p => p.HasDefaultValue ? p.DefaultValue : (p.ParameterType == typeof(bool) ? (object)true : null)).ToArray();
        UpdateMaxMethod.Invoke(lobby, args);
        return true;
    }

    private static readonly MethodInfo? ChangeCharacterMethod =
        AccessTools.Method(typeof(StartRunLobby), "ChangeCharacter", new[] { typeof(ulong), typeof(MegaCrit.Sts2.Core.Models.CharacterModel), typeof(bool) });

    /// <summary>
    /// The public game's third argument of <c>ChangeCharacter</c> is "random resolved at the run's start"; the beta's is
    /// "Dread rotating". True when it is the former.
    /// </summary>
    public static bool ChangeCharacterFlagIsRandomResolution { get; } =
        ChangeCharacterMethod?.GetParameters() is { Length: 3 } ps && ps[2].Name == "isRandomCharacterResolution";

    // ───────────────────────────── host connections ─────────────────────────────
    // Same names, other signatures: they compile against either branch, but a DLL built against one throws
    // MissingMethodException on the other (found with tools/apicheck). Public: ConnectedPeers is List<…>,
    // DisconnectClient(id, reason, bool now). Beta: IReadOnlyList<…>, DisconnectClient(id, reason, now, string debugReason).

    private static readonly MethodInfo? ConnectedPeersGetter = AccessTools.PropertyGetter(typeof(MegaCrit.Sts2.Core.Multiplayer.NetHostGameService), "ConnectedPeers");

    private static readonly MethodInfo? DisconnectMethod = typeof(MegaCrit.Sts2.Core.Multiplayer.NetHostGameService)
        .GetMethods(BindingFlags.Instance | BindingFlags.Public)
        .FirstOrDefault(m => m.Name == "DisconnectClient" && m.GetParameters() is { Length: >= 2 } ps
            && ps[0].ParameterType == typeof(ulong) && ps[1].ParameterType == typeof(NetError));

    /// <summary>The host's connected peers, copied (empty when unreadable).</summary>
    public static List<NetClientData> ConnectedPeers(MegaCrit.Sts2.Core.Multiplayer.NetHostGameService host)
    {
        if (ConnectedPeersGetter?.Invoke(host, null) is IEnumerable<NetClientData> peers) return peers.ToList();
        WarnOnce("NetHostGameService.ConnectedPeers");
        return new List<NetClientData>();
    }

    /// <summary>The host drops a peer with <paramref name="reason"/>, as <c>DisconnectClient(id, reason)</c> with the game's defaults.</summary>
    public static void DisconnectClient(MegaCrit.Sts2.Core.Multiplayer.NetHostGameService host, ulong peerId, NetError reason)
    {
        if (DisconnectMethod == null)
        {
            WarnOnce("NetHostGameService.DisconnectClient");
            return;
        }
        object?[] args = DisconnectMethod.GetParameters()
            .Select((p, i) => i == 0 ? peerId : i == 1 ? reason : p.HasDefaultValue ? p.DefaultValue : (p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null))
            .ToArray();
        DisconnectMethod.Invoke(host, args);
    }

    // ───────────────────────────── menus and hotkeys ─────────────────────────────

    private static readonly MethodInfo? SetIconAndLocalizationMethod = AccessTools.Method(typeof(NSubmenuButton), "SetIconAndLocalization", new[] { typeof(string) });
    private static readonly MethodInfo? SetLocalizationMethod = AccessTools.Method(typeof(NSubmenuButton), "SetLocalization", new[] { typeof(string) });

    /// <summary>A menu button's title and description from <paramref name="prefix"/> (its picture is the Lounge's own).</summary>
    public static void SetButtonText(NSubmenuButton button, string prefix)
    {
        MethodInfo? m = SetIconAndLocalizationMethod ?? SetLocalizationMethod;
        if (m == null)
        {
            WarnOnce("NSubmenuButton.SetLocalization");
            return;
        }
        m.Invoke(button, new object[] { prefix });
    }

    /// <summary>
    /// Where a menu button (<c>submenu_button.tscn</c>) draws its picture (#177). Beta: <c>%SubmenuPortrait</c>, an
    /// <c>NSubmenuPortrait</c> — itself a <c>TextureRect</c>, whose texture the game's <c>SetIcon</c> sets — drawn under the
    /// portrait's own frame (<see cref="ButtonPicture.Framed"/> false). Public game: <c>Icon</c>, a plain <c>TextureRect</c>
    /// whose pictures carry their frame. Null (warned once) when the button has neither.
    /// </summary>
    public static ButtonPicture? ButtonPictureOf(Node button)
    {
        if ((button.GetNodeOrNull<TextureRect>("%SubmenuPortrait") ?? button.GetNodeOrNull<TextureRect>("SubmenuPortrait")) is { } portrait)
        {
            return new ButtonPicture(portrait, Framed: false);
        }
        if (button.GetNodeOrNull<TextureRect>("Icon") is { } icon) return new ButtonPicture(icon, Framed: true);
        WarnOnce("menu button picture (%SubmenuPortrait or Icon)");
        return null;
    }

    /// <summary>Binds <paramref name="action"/> to a game hotkey ("pressed" or "released"); returns how to unbind it.</summary>
    public static Action BindHotkey(NHotkeyManager manager, string hotkey, Node owner, Action action, bool released)
    {
        string kind = released ? "Released" : "Pressed";
        MethodInfo? push = HotkeyMethod("PushHotkey" + kind + "Binding");
        MethodInfo? remove = HotkeyMethod("RemoveHotkey" + kind + "Binding");
        if (push == null || remove == null)
        {
            WarnOnce("NHotkeyManager." + kind + " bindings");
            return () => { };
        }
        push.Invoke(manager, HotkeyArgs(push, hotkey, owner, action));
        return () =>
        {
            if (NHotkeyManager.Instance is { } m) remove.Invoke(m, HotkeyArgs(remove, hotkey, owner, action));
        };
    }

    private static MethodInfo? HotkeyMethod(string name) =>
        typeof(NHotkeyManager).GetMethods(BindingFlags.Instance | BindingFlags.Public).FirstOrDefault(m => m.Name == name);

    /// <summary>Public game: (hotkey, action). Beta: (hotkey, owner, action[, sequence]).</summary>
    private static object?[] HotkeyArgs(MethodInfo m, string hotkey, Node owner, Action action)
    {
        ParameterInfo[] ps = m.GetParameters();
        var args = new object?[ps.Length];
        for (int i = 0; i < ps.Length; i++)
        {
            Type t = ps[i].ParameterType;
            args[i] = t == typeof(string) ? hotkey
                : t == typeof(Action) ? action
                : typeof(Node).IsAssignableFrom(t) ? owner
                : ps[i].HasDefaultValue ? ps[i].DefaultValue
                : t.IsValueType ? Activator.CreateInstance(t) : null;
        }
        return args;
    }
}

/// <summary>A menu button's picture slot (<see cref="GameCompat.ButtonPictureOf"/>): framed = the picture brings its own frame.</summary>
internal sealed record ButtonPicture(TextureRect Slot, bool Framed);
