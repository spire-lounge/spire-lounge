using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.CustomRun;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Runs;
using SpireLounge.Core;
using SpireLounge.Host;
using SpireLounge.Localization;
using SpireLounge.UI;
using Steamworks;

namespace SpireLounge.Game;

/// <summary>
/// The host's character rule on a player's own lobby screen (#31, research #23 §3): characters the rule doesn't allow
/// for this player's seat get the game's lock picture, and picking one is refused the way the game refuses a locked
/// character, with the rule in its place. A Lounge player who joins a rule room sees and follows the rule; the host's
/// screen is locked the same way. Players without the Lounge are corrected by the host (<see cref="CharacterRuleHost"/>).
///
/// <list type="bullet">
/// <item>The rule: a joining player reads the host's <c>sl.rule</c> from the Steam lobby they are in (members can read
/// lobby data, friends-only lobbies too) and again when Steam says it changed; the host uses its session's rule. A rule
/// this build can't read locks nothing.</item>
/// <item>Picking (patch #8 on both screens' <c>SelectCharacter</c>): a refused pick is undone before the game's code
/// runs — the selection, this player's marker, the info panel and [Embark] stay on the character they play, nothing is
/// sent — and a hover tip says why (#42; the standard screen used the game's "locked" branch until 0.13.0). The pick the
/// game makes by itself when the lobby opens is refused without the tip (#187, <see cref="RefusedPickTip"/>).</item>
/// <item>When the host sets this player's character (the game never refreshes a player's own buttons from a message),
/// that button is pressed for them. A character the host forced although it's locked for this player (the host
/// changed the rule after they joined, #30 decision 3) can then be picked, so they can still embark.</item>
/// </list>
/// Daily runs and lobbies that continue a saved run have no rule.
/// </summary>
internal static class CharacterRuleLock
{
    private const string LockMeta = "spire_lounge_rule_lock";

    private static readonly AccessTools.FieldRef<NCharacterSelectButton, bool>? ButtonLocked = Ref<NCharacterSelectButton, bool>("_isLocked");

    /// <summary>The game's "the mouse or the focus is on this button" (protected, same in both branches).</summary>
    private static readonly MethodInfo? ButtonOn = AccessTools.PropertyGetter(typeof(NClickableControl), "IsFocused");

    private static readonly Vector2 TipOffset = new(-90f, -180f); // where the game puts a locked button's tip

    private static WeakReference<NSubmenu>? _screen;
    private static Callback<LobbyDataUpdate_t>? _lobbyData;

    private static AccessTools.FieldRef<TObj, TField>? Ref<TObj, TField>(string name) where TObj : class
    {
        try
        {
            return AccessTools.FieldRefAccess<TObj, TField>(name);
        }
        catch (Exception e)
        {
            LoungeLog.Warn($"character rule lock: {typeof(TObj).Name}.{name} not found ({e.Message}); that part is off");
            return null;
        }
    }

    // ───────────────────────────── the rule for a lobby ─────────────────────────────

    /// <summary>The rule as it applies to this player in <paramref name="lobby"/>.</summary>
    private sealed record Context(StartRunLobby Lobby, CharacterRule Rule, CharacterCatalog Catalog, int Seat, ulong Me)
    {
        public IEnumerable<string> Others => Lobby.Players.Where(p => p.id != Me).Select(p => p.character?.Id.Entry ?? "");

        /// <summary>
        /// Not allowed for this seat whatever the others play (the lock picture). "No duplicates" is checked on picking.
        /// "Everyone random" (#131) locks every real character: the host draws them at the start.
        /// </summary>
        public bool LockedByRule(string id) =>
            id == Catalog.RandomId ? !CharacterRules.RandomAllowed(Rule, Seat, Catalog)
            : CharacterRules.IsEveryoneRandom(Rule, Catalog) || !CharacterRules.AllowedFor(Rule, Seat, Catalog).Contains(id);

        public bool Allows(string id) => CharacterRules.Allows(Rule, Seat, id, Others, Catalog);
    }

    private static Context? For(StartRunLobby? lobby)
    {
        if (lobby == null || !GameCompat.RuleApplies(lobby)) return null; // #124: Blitz too, never Dread
        if (lobby.NetService.Type is not (NetGameType.Host or NetGameType.Client) || !lobby.NetService.IsConnected) return null;
        ulong myId = lobby.NetService.NetId;
        StartRunLobbyPlayer? me = lobby.Players.Cast<StartRunLobbyPlayer?>().FirstOrDefault(p => p!.Value.id == myId);
        if (me == null) return null;
        CharacterCatalog catalog = LobbyCharacters.Catalog(lobby);
        CharacterRule? rule = RuleFor(lobby, catalog);
        if (rule == null || rule.IsFree) return null;
        return new Context(lobby, rule, catalog, SeatOf(lobby, me.Value.id, me.Value.slotId), me.Value.id);
    }

    /// <summary>
    /// This player's seat (#122): the host's table — the session's own on the host, <c>sl.seats</c> on a player (a
    /// table this build can't read, or none from an older host, means the game's slotId).
    /// </summary>
    internal static int SeatOf(StartRunLobby lobby, ulong me, int slotId)
    {
        if (lobby.NetService.Type == NetGameType.Host)
        {
            return HostSession.Current is { } s && ReferenceEquals(s.Lobby.Lobby, lobby) ? s.Seats.SeatOf(me, slotId) : slotId;
        }
        return SteamLobby(lobby) is { } id ? SeatView.SeatFor(SeatTable.Decode(SteamMatchmaking.GetLobbyData(id, LobbyKeys.Seats)), me, slotId) : slotId;
    }

    private static CharacterRule? RuleFor(StartRunLobby lobby, CharacterCatalog catalog)
    {
        if (lobby.NetService.Type == NetGameType.Host)
        {
            return HostSession.Current is { } s && ReferenceEquals(s.Lobby.Lobby, lobby) && CharacterRuleHost.Applies(s)
                ? CharacterRules.Normalize(s.CharacterRule, catalog)
                : null;
        }
        if (SteamLobby(lobby) is not { } id) return null;
        CharacterRuleWire? wire = CharacterRuleCodec.Decode(SteamMatchmaking.GetLobbyData(id, LobbyKeys.CharacterRule));
        return CharacterRuleCodec.ToRule(wire, catalog); // null for a rule this build can't read: lock nothing
    }

    private static CSteamID? SteamLobby(StartRunLobby lobby) =>
        lobby.NetService is NetClientGameService { NetClient: MegaCrit.Sts2.Core.Multiplayer.Transport.Steam.SteamClient { LobbyId: { } id } } ? id : null;

    // ───────────────────────────── the screen ─────────────────────────────

    /// <summary>A lobby screen came on top (from the stack watcher): lock its buttons and follow the host's pick.</summary>
    public static void Attach(NSubmenu? screen)
    {
        if (screen is not (NCharacterSelectScreen or NCustomRunScreen))
        {
            _screen = null;
            return;
        }
        _screen = new WeakReference<NSubmenu>(screen);
        _lobbyData ??= Callback<LobbyDataUpdate_t>.Create(OnLobbyData);
        Callable.From(() => Run(() =>
        {
            Refresh(screen);
            FollowLobby(screen);
        }, "attach")).CallDeferred();
    }

    /// <summary>The host changed the rule (<see cref="HostSession.SetCharacterRule"/>): relock the host's own screen.</summary>
    public static void RefreshCurrent()
    {
        if (Current() is { } screen) Run(() => Refresh(screen), "refresh");
    }

    /// <summary>
    /// From the <c>StartRunLobby.ChangeCharacter</c> patch: when this player's own character changed (the host's
    /// correction, or the player's own pick), make the screen show it, on the next frame.
    /// </summary>
    public static void OnCharacterChanged(StartRunLobby lobby, ulong playerId)
    {
        if (Current() is not { } screen || !ReferenceEquals(LobbyOf(screen), lobby) || !lobby.NetService.IsConnected || playerId != lobby.NetService.NetId) return;
        Callable.From(() => Run(() => FollowLobby(screen), "follow")).CallDeferred();
    }

    private static void OnLobbyData(LobbyDataUpdate_t update)
    {
        if (update.m_ulSteamIDLobby != update.m_ulSteamIDMember || Current() is not { } screen) return;
        if (LobbyOf(screen) is not { } lobby || SteamLobby(lobby) is not { } id || id.m_SteamID != update.m_ulSteamIDLobby) return;
        Run(() =>
        {
            Refresh(screen);
            FollowLobby(screen);
        }, "lobby data");
    }

    private static NSubmenu? Current() =>
        _screen != null && _screen.TryGetTarget(out NSubmenu? s) && GodotObject.IsInstanceValid(s) && s.IsInsideTree() ? s : null;

    private static StartRunLobby? LobbyOf(NSubmenu screen) => screen switch
    {
        NCharacterSelectScreen c => c.Lobby,
        NCustomRunScreen c => c.Lobby,
        _ => null,
    };

    /// <summary>The game's lock picture on every character the rule doesn't allow this player; taken off again when it does.</summary>
    private static void Refresh(NSubmenu screen)
    {
        Context? ctx = For(LobbyOf(screen));
        bool ready = LobbyOf(screen) is { } lobby && lobby.Players.Any(p => p.id == lobby.NetService.NetId && p.isReady);
        foreach (NCharacterSelectButton b in Buttons(screen))
        {
            // #42: a button the game thinks is locked although this player unlocked the character was left that way
            // (0.9.0–0.14.0, see patch #8's finalizer). The game's own check puts it right; not while ready (it enables).
            if (b.IsLocked && !ready && !b.IsRandom) b.UnlockIfPossible();
            bool ruleLock = ctx != null && b.Character != null && ctx.LockedByRule(b.Character.Id.Entry);
            bool shown = b.HasMeta(LockMeta);
            if (ruleLock == shown) continue;
            if (b.IsLocked)
            {
                // The game's own lock picture is already there and stays.
                if (shown) b.RemoveMeta(LockMeta);
                continue;
            }
            TextureRect? icon = b.GetNodeOrNull<TextureRect>("%Icon");
            TextureRect? lockPicture = b.GetNodeOrNull<TextureRect>("%Lock");
            if (icon == null || lockPicture == null) continue;
            if (ruleLock)
            {
                icon.Texture = b.Character!.CharacterSelectLockedIcon;
                lockPicture.Visible = true;
                lockPicture.Modulate = Colors.White;
                b.SetMeta(LockMeta, true);
            }
            else
            {
                icon.Texture = b.Character!.CharacterSelectIcon;
                lockPicture.Visible = false;
                b.RemoveMeta(LockMeta);
            }
        }
    }

    /// <summary>
    /// Shows this player's lobby character as picked when the screen shows something else and the rule allows it: the
    /// host corrected them, or they joined after the host's correction arrived. Not while they are ready (buttons off).
    /// </summary>
    private static void FollowLobby(NSubmenu screen)
    {
        if (LobbyOf(screen) is not { } lobby || For(lobby) is not { } ctx) return;
        StartRunLobbyPlayer me = lobby.Players.First(p => p.id == ctx.Me);
        if (me.isReady || me.character == null || !ctx.Allows(me.character.Id.Entry)) return;
        NCharacterSelectButton? button = Buttons(screen).FirstOrDefault(b => b.Character == me.character);
        if (button == null || button.IsSelected) return;
        LoungeLog.Info($"character rule: the host set this player to {me.character.Id.Entry}; showing it");
        button.Select();
    }

    // ───────────────────────────── picking (patch #8) ─────────────────────────────

    /// <summary>What the patch does with one allowed pick, and what to put back after the game's code ran.</summary>
    internal readonly record struct Pick(bool RestoreLocked, bool Touched);

    /// <summary>
    /// Before <c>NCharacterSelectScreen.SelectCharacter</c>. Returns false to refuse the pick, like the custom screen
    /// (<see cref="BeforeCustomPick"/>): the button lets go of its selection again, so this player's pick, their gold
    /// marker, the info panel and [Embark] all stay on the character they really play; nothing is sent, and a hover tip
    /// gives the rule. (Until 0.13.0 a refusal ran the game's "locked" branch instead; that moved this player's marker
    /// onto the refused button although their character stayed, #42.) A character the host forced on this player
    /// although it's locked for them looks unlocked for this one call, so they can embark with it.
    /// </summary>
    public static bool BeforeStandardPick(NCharacterSelectScreen screen, NCharacterSelectButton button, CharacterModel model, out Pick pick)
    {
        pick = default;
        if (For(screen.Lobby) is not { } ctx) return true;
        string id = model.Id.Entry;
        if (!ctx.Allows(id))
        {
            Refuse(button, ctx, id, "standard lobby");
            return false;
        }
        if (ButtonLocked != null && ButtonLocked(button) && ForcedByHost(ctx, model))
        {
            ButtonLocked(button) = false;
            pick = new Pick(true, true);
        }
        return true;
    }

    /// <summary>After <c>NCharacterSelectScreen.SelectCharacter</c>: the button's own lock back.</summary>
    public static void AfterStandardPick(NCharacterSelectButton button, Pick pick)
    {
        if (pick.Touched && ButtonLocked != null) ButtonLocked(button) = pick.RestoreLocked;
    }

    /// <summary>
    /// Before <c>NCustomRunScreen.SelectCharacter</c> (which has no locked branch and no info panel). Returns false to
    /// refuse the pick: the button lets go of its selection again (the last allowed pick stays selected), nothing is
    /// sent, and a hover tip gives the rule.
    /// </summary>
    public static bool BeforeCustomPick(NCustomRunScreen screen, NCharacterSelectButton button, CharacterModel model)
    {
        if (For(screen.Lobby) is not { } ctx || ctx.Allows(model.Id.Entry)) return true;
        Refuse(button, ctx, model.Id.Entry, "custom lobby");
        return false;
    }

    /// <summary>
    /// <c>NCharacterSelectButton.Select</c> set the button selected before calling the screen and refreshes its look
    /// after the screen returns, so letting go here leaves it unselected; the screen's selected button is untouched.
    /// The tip only opens on a button the player is on: the game closes it when they leave the button or the screen
    /// hides. On joining, the game picks a character before the screen is shown; a tip opened then never closed (#187).
    /// </summary>
    private static void Refuse(NCharacterSelectButton button, Context ctx, string id, string where)
    {
        button.Deselect();
        bool says = RefusedPickTip.Shows(ButtonOn?.Invoke(button, null) as bool?, button.IsVisibleInTree(), button.HasFocus());
        if (says)
        {
            var tip = new HoverTip(new LocString(LoungeText.GameTable, LoungeText.KeyPrefix + ".RULE.lobby.title"), Reason(ctx, id));
            NHoverTipSet.Remove(button); // the game's own "locked" tip, when the button is locked for this player too
            NHoverTipSet.CreateAndShow(button, tip)?.SetGlobalPosition(button.GlobalPosition + TipOffset);
        }
        LoungeLog.Info($"character rule: pick {id} refused ({where}){(says ? "" : "; not pressed by the player, no tip")}");
    }

    /// <summary>The host put this player on a character they haven't unlocked (rule changed after they joined).</summary>
    private static bool ForcedByHost(Context ctx, CharacterModel model) =>
        ctx.Lobby.Players.FirstOrDefault(p => p.id == ctx.Me).character == model;

    private static string Reason(Context ctx, string id)
    {
        if (CharacterRules.IsEveryoneRandom(ctx.Rule, ctx.Catalog)) return LoungeText.Get("RULE.lobby.allRandom"); // #131
        if (CharacterRules.FixedFor(ctx.Rule, ctx.Seat) is { } fixedChar)
        {
            return LoungeText.Format("RULE.lobby.seat", ("n", ctx.Seat + 1), ("name", CharacterRuleSection.NameInText(fixedChar)));
        }
        if (id == ctx.Catalog.RandomId) return LoungeText.Get("RULE.lobby.random");
        if (ctx.Rule.Kind == CharacterRuleKind.Single) return LoungeText.Format("RULE.lobby.single", ("name", CharacterRuleSection.NameInText(ctx.Rule.Character!)));
        if (ctx.LockedByRule(id)) return LoungeText.Format("RULE.lobby.banned", ("name", CharacterRuleSection.NameInText(id)));
        return LoungeText.Format("RULE.lobby.taken", ("name", CharacterRuleSection.NameInText(id)));
    }

    // ───────────────────────────── helpers ─────────────────────────────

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

    private static void Run(Action action, string what)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            LoungeLog.Error($"character rule lock ({what}) failed: " + e);
        }
    }
}
