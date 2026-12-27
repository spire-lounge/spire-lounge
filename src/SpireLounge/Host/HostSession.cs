using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Transport.Steam;
using SpireLounge.Core;
using SpireLounge.Game;
using SpireLounge.Localization;
using SpireLounge.Steam;
using SpireLounge.UI;
using Steamworks;

namespace SpireLounge.Host;

/// <summary>
/// The Lounge side of a lobby this player hosts (design doc §5.6).
/// Hosting stays exactly as in the base game — a friends-only Steam lobby — until the host chooses
/// another <see cref="RoomVisibility"/>: "Lounge" (listed) or "code only" (unlisted, found by <see cref="Code"/>).
/// Then the lobby becomes public. The room data is written either way (friends-only since 0.7.0, #24, so friends see it
/// in their Lounge); the session keeps it current while the lobby screen is open. When the run starts the game makes the lobby private, which
/// removes it from every list; when the host leaves, Steam deletes it.
/// </summary>
internal sealed class HostSession
{
    /// <summary>The lobby being hosted right now, if any. The game hosts at most one.</summary>
    public static HostSession? Current { get; private set; }

    /// <summary>
    /// What the next hosted lobby starts with: the Lounge's room setup (#36) or a room reopened after a restart (#15).
    /// Taken once, by the first lobby within five minutes (<see cref="RoomSetups.Lifetime"/>).
    /// </summary>
    private static readonly PendingRoomSetup NextRoom = new();

    private readonly Dictionary<string, string> _written = new(StringComparer.Ordinal);
    private long _heartbeat;
    private string? _pingLocation;
    private DateTime _nextHeartbeat = DateTime.MinValue;

    public HostedLobby Lobby { get; }

    /// <summary>The Lounge's seats in this lobby and the swaps players asked for (#122).</summary>
    public SeatHost Seats { get; }

    /// <summary>Who can find this lobby right now. Every lobby starts friends-only, like in the base game (§3.4).</summary>
    public RoomVisibility Visibility { get; private set; } = RoomVisibility.FriendsOnly;

    /// <summary>
    /// This lobby's join code (six symbols, <see cref="RoomCode"/>), new for every lobby. Lounge and code-only rooms
    /// carry it in <c>sl.code</c>; a friends-only lobby has one too, but nobody can search for it.
    /// </summary>
    public string Code { get; private set; }

    /// <summary>
    /// The Steam link that joins this room (#163, <see cref="SteamJoinLink"/>), whatever its visibility; null once the
    /// lobby is gone. A new code (<see cref="RenewCode"/>) doesn't change it: it names the lobby, not the code.
    /// </summary>
    public string? JoinLink => Lobby.IsAlive ? SteamJoinLink.For(Lobby.LobbyId.m_SteamID, SteamUser.GetSteamID().m_SteamID) : null;

    /// <summary>
    /// Raised when <see cref="Code"/> changes: only when another live room already had it as this lobby was first
    /// published (#16). A screen that shows the code shows it again.
    /// </summary>
    public event Action? CodeChanged;

    // The code goes into sl.code only once it was checked against other rooms (or the check could not run).
    private bool _codeCheckStarted;
    private bool _codeReady;

    /// <summary>True while the lobby is a public Steam lobby (Lounge or code-only).</summary>
    public bool Published => Visibility.IsPublic();

    /// <summary>
    /// The title the host sees: the one they wrote, or the default "&lt;name&gt;'s room" in their language. A default
    /// title is published as empty, so every reader shows it in their own language (#16, <see cref="RoomTitle"/>).
    /// </summary>
    public string Title => _customTitle ?? LocalDefaultTitle();

    /// <summary>True when the host wrote a title (or one is remembered from their last room).</summary>
    public bool HasCustomTitle => _customTitle != null;

    private string? _customTitle;

    private HostSession(HostedLobby lobby, string? code)
    {
        Lobby = lobby;
        Seats = new SeatHost(this);
        _customTitle = RememberedTitle();
        Code = code ?? TestFirstCode() ?? RoomCode.Generate();
    }

    /// <summary>
    /// Test hook for the code check (#16, test-010): a code in <c>mod_configs/SpireLounge/next-code.txt</c> becomes the
    /// next lobby's first code, once (the file is removed), so a tester can make two hosts draw the same code.
    /// </summary>
    private static string? TestFirstCode()
    {
        try
        {
            string path = System.IO.Path.Combine(Godot.OS.GetUserDataDir(), "mod_configs", "SpireLounge", "next-code.txt");
            if (!System.IO.File.Exists(path)) return null;
            string? code = RoomCode.Normalize(System.IO.File.ReadAllText(path).Trim());
            System.IO.File.Delete(path);
            if (code != null) LoungeLog.Info($"test: this lobby starts with room code {RoomCodeShow.ForLog(code)} (next-code.txt)");
            return code;
        }
        catch (Exception e)
        {
            LoungeLog.Warn("could not read next-code.txt: " + e.Message);
            return null;
        }
    }

    /// <summary>
    /// The next hosted lobby (within five minutes) starts with <paramref name="setup"/>: visibility, name, character
    /// rule, and the code when one is given (#36; #15 reopens a room the same way). Replaces an earlier request.
    /// A hosted lobby that takes no setup starts friends-only, like in the base game (design doc §3.4).
    /// The ascension (#49) is set here, before the game's hosting runs: the game opens the lobby at it.
    /// </summary>
    public static void RequestSetupOnNextHost(RoomSetup setup)
    {
        NextRoom.Request(setup, DateTime.UtcNow);
        LoungeLog.Info($"next hosted lobby: {setup.Visibility}, {(setup.Title.Length > 0 ? "own name" : "default name")}, " +
            $"{(setup.Rule is { IsFree: false } ? "character rule" : "no character rule")}{(setup.Code != null ? ", same code" : "")}" +
            $", ascension {setup.Ascension?.ToString() ?? "as last"}");
        LobbyAscension.SetPreferred(setup.Ascension, setup.Code != null ? "room reopened" : "room setup");
    }

    /// <summary>The player went back without hosting: the next lobby is the game's own friends-only one again.</summary>
    public static void CancelSetupRequest() => NextRoom.Cancel();

    /// <summary>True when a lobby started with exactly this setup (the Lounge closes its setup once a room was hosted).</summary>
    public static bool WasTaken(RoomSetup setup) => NextRoom.WasTaken(setup);

    /// <summary>Returns the session for this lobby, starting a new one when the lobby changed.</summary>
    public static HostSession Bind(HostedLobby lobby)
    {
        if (Current is { } s && s.Lobby.LobbyId == lobby.LobbyId && ReferenceEquals(s.Lobby.Lobby, lobby.Lobby)) return s;

        RoomSetup? setup = NextRoom.Take(DateTime.UtcNow);
        RoomSetupPlan? plan = setup == null ? null : RoomSetups.Plan(setup, LobbyScreens.Mode(lobby.Lobby), LobbyScreens.Stage(lobby.Lobby));
        var session = new HostSession(lobby, plan?.Code);
        Current = session;
        LoungeLog.Info($"hosting lobby {lobby.LobbyId.m_SteamID} ({lobby.Screen.GetType().Name}), room code {RoomCodeShow.ForLog(session.Code)}{(plan?.Code != null ? " (kept from the room setup)" : "")}");
        CharacterRuleHost.Attach(session);
        AscensionAllow.AttachHost(session);
        if (plan != null) session.Apply(plan);
        session.StartRemembering(setup);
        session.LogLobbyState("hosted");
        return session;
    }

    /// <summary>
    /// Starts the lobby with the host's setup: name, character rule, then visibility (so the first public write
    /// already carries the name and the rule). A rule this lobby can't use (a daily run) is left out, and the bar on
    /// the lobby screen says so for a few seconds (<see cref="ShowsRuleDropped"/>).
    /// </summary>
    private void Apply(RoomSetupPlan plan)
    {
        SetTitle(plan.Title);
        RandomMatch = plan.RandomMatch; // written with the rest by the first Sync
        if (plan.AllowLowerUnlock) SetAllowLowerUnlock(true);
        RoomChat = plan.RoomChat; // #151: written with the rest by the first Sync
        if (plan.Kicked is { Count: > 0 } kicked)
        {
            // #72: the same room after [Apply and Quit]: who was sent away stays out (sl.kick follows with the first Sync).
            foreach (ulong id in kicked) Kicked.Add(id);
            LoungeLog.Info($"room setup: {Kicked.Count} sent-away player(s) kept out of the reopened room");
        }
        if (plan.Rule is { } rule) SetCharacterRule(rule);
        if (plan.RuleDropped)
        {
            _ruleDroppedUntil = DateTime.UtcNow.AddSeconds(RuleDroppedNoticeSeconds);
            LoungeLog.Info("room setup: the character rule is not used in this lobby (daily run)");
        }
        bool ok = plan.Visibility == Visibility || SetVisibility(plan.Visibility);
        LoungeLog.Info($"room setup applied: {plan.Visibility}{(ok ? "" : " (Steam refused; friends only)")}");
    }

    /// <summary>
    /// True for a room the next [Host a Room] starts like (#205, <see cref="LastRooms.Remembers"/>): opened from [Host a
    /// Room], or that same room reopened after [Apply and Quit].
    /// </summary>
    public bool Remembered { get; private set; }

    /// <summary>
    /// After the setup is applied: a new room is remembered as the host set it up, even where the lobby can't use all of
    /// it (a daily run has no character rule). A reopened room is remembered already; both follow later changes.
    /// </summary>
    private void StartRemembering(RoomSetup? setup)
    {
        Remembered = LastRooms.Remembers(setup, LobbyScreens.Stage(Lobby.Lobby));
        if (Remembered && setup!.Code == null) LastRoomStore.Save(LastRooms.Of(setup));
    }

    /// <summary>The host changed one thing in the hosting settings.</summary>
    private void Remember(Func<LastRoom, LastRoom> change)
    {
        if (Remembered) LastRoomStore.Change(change);
    }

    private const double RuleDroppedNoticeSeconds = 15;
    private DateTime? _ruleDroppedUntil;

    /// <summary>
    /// True for a few seconds after a daily lobby opened from a room setup with a character rule (#36): a daily run
    /// has no rule (the date sets the characters), and the host should not think theirs is in effect.
    /// </summary>
    public bool ShowsRuleDropped => _ruleDroppedUntil is { } until && DateTime.UtcNow <= until;

    public static bool IsPublished(CSteamID lobbyId) => Current is { Published: true } s && s.Lobby.LobbyId == lobbyId && s.Lobby.IsAlive;

    // ───────────────────────────── visibility ─────────────────────────────

    /// <summary>
    /// Moves the lobby to <paramref name="visibility"/> (design doc §3.4, §5.6). Lounge and code-only make the Steam
    /// lobby public and write the room data (<c>sl.listed</c> 1 or 0, <c>sl.code</c>); friends-only turns it back
    /// into the game's own friends-only lobby. Returns false when Steam refused; the visibility is then unchanged,
    /// except that going friends-only always takes the room out of the list and the code search.
    /// </summary>
    public bool SetVisibility(RoomVisibility visibility)
    {
        if (!Lobby.IsAlive) return false;
        if (visibility == Visibility) return true;

        if (!visibility.IsPublic())
        {
            Visibility = RoomVisibility.FriendsOnly;
            Write(LobbyKeys.Listed, "0");
            if (SteamMatchmaking.DeleteLobbyData(Lobby.LobbyId, LobbyKeys.Code)) _written.Remove(LobbyKeys.Code);
            bool ok = SteamMatchmaking.SetLobbyType(Lobby.LobbyId, ELobbyType.k_ELobbyTypeFriendsOnly);
            _lobbyType = ok ? "FriendsOnly (Lounge: back from public)" : "Public? (Lounge: SetLobbyType(FriendsOnly) refused)";
            LoungeLog.Info($"lobby {Lobby.LobbyId.m_SteamID} back to friends only (SetLobbyType={ok})");
            LogLobbyState("friends only");
            Remember(r => r with { Visibility = visibility });
            return ok;
        }

        bool wasPublic = Visibility.IsPublic();
        if (!wasPublic && !SteamMatchmaking.SetLobbyType(Lobby.LobbyId, ELobbyType.k_ELobbyTypePublic))
        {
            LoungeLog.Warn($"SetLobbyType(Public) refused for {Lobby.LobbyId.m_SteamID}");
            return false;
        }
        Visibility = visibility;
        _lobbyType = "Public (Lounge)";
        if (!wasPublic)
        {
            _written.Clear();
            _nextHeartbeat = DateTime.MinValue;
        }
        Sync();
        if (!_codeCheckStarted)
        {
            _codeCheckStarted = true;
            LoungeTasks.Run(ClaimCodeAsync(), "room code check");
        }
        LoungeLog.Info(visibility == RoomVisibility.Lounge
            ? $"listed lobby {Lobby.LobbyId.m_SteamID} in the Lounge, room code {RoomCodeShow.ForLog(Code)}"
            : $"lobby {Lobby.LobbyId.m_SteamID} is code only, room code {RoomCodeShow.ForLog(Code)}");
        LogLobbyState(visibility.ToString());
        Remember(r => r with { Visibility = visibility });
        return true;
    }

    /// <summary>
    /// First publish (#16): makes sure no other live room uses <see cref="Code"/> before it goes into <c>sl.code</c>,
    /// drawing a new code while one does. The room is public meanwhile, just not findable by code for that moment.
    /// The check takes its turn with list refreshes and code searches (one Steam search at a time).
    /// </summary>
    private async Task ClaimCodeAsync()
    {
        ulong myLobby = Lobby.LobbyId.m_SteamID;
        ulong me = SteamUser.GetSteamID().m_SteamID;
        string before = Code;
        CodeClaim claim;
        try
        {
            claim = await RoomCodeClaim.ClaimAsync(Code, RoomCode.Generate, c => LoungeDirectory.IsCodeTakenAsync(c, myLobby, me));
        }
        catch (Exception e)
        {
            LoungeLog.Warn("room code check failed, using the code unchecked: " + e.Message);
            claim = new CodeClaim(Code, CodeClaimOutcome.Unchecked, 0);
        }
        if (!ReferenceEquals(Current, this) || !Lobby.IsAlive) return;

        Code = claim.Code;
        _codeReady = true;
        LoungeLog.Info(claim.Code == before
            ? $"room code {RoomCodeShow.ForLog(Code)}: {claim.Outcome} ({claim.Checks} check(s))"
            : $"room code {RoomCodeShow.ForLog(before)} was taken: now {RoomCodeShow.ForLog(Code)} ({claim.Outcome}, {claim.Checks} checks)");
        Sync();
        if (claim.Code != before) CodeChanged?.Invoke();
    }

    // ───────────────────────────── a new code (#132) ─────────────────────────────

    private readonly Throttle _renewThrottle = new(RoomCodeRenewal.MinSeconds);

    /// <summary>True while a new code is being checked against other rooms (<see cref="RenewCode"/>).</summary>
    public bool RenewingCode { get; private set; }

    /// <summary>[New Code] can run now: a public room whose code is out, and no new code on its way.</summary>
    public bool CanRenewCode => Published && _codeReady && !RenewingCode && Lobby.IsAlive && _renewThrottle.WaitSeconds(Now) <= 0;

    private static double Now => Godot.Time.GetTicksMsec() / 1000.0;

    /// <summary>
    /// [New Code] (#132): the room keeps going under a new code, for when the old one leaked (a stream, a screenshot).
    /// The old code leaves <c>sl.code</c> at once, so a search for it finds nothing from now on; players already in stay
    /// (Steam membership, not the code, keeps them). The new code is checked like the first one (#16) and then
    /// published. A room reopened after [Apply and Quit] keeps the new code (<see cref="RoomReopen"/> takes
    /// <see cref="Code"/>). False when it can't run now (<see cref="CanRenewCode"/>, or pressed again within
    /// <see cref="RoomCodeRenewal.MinSeconds"/>).
    /// </summary>
    public bool RenewCode()
    {
        if (!CanRenewCode) return false;
        if (!_renewThrottle.TryEnter(Now)) return false;
        RenewingCode = true;
        _codeReady = false; // the snapshot carries no code until the new one is checked
        if (SteamMatchmaking.DeleteLobbyData(Lobby.LobbyId, LobbyKeys.Code)) _written.Remove(LobbyKeys.Code);
        else LoungeLog.Warn("new room code: DeleteLobbyData sl.code refused");
        LoungeLog.Info($"new room code asked: {RoomCodeShow.ForLog(Code)} no longer finds lobby {Lobby.LobbyId.m_SteamID}");
        CodeChanged?.Invoke();
        LoungeTasks.Run(RenewCodeAsync(), "new room code");
        return true;
    }

    private async Task RenewCodeAsync()
    {
        string old = Code;
        ulong myLobby = Lobby.LobbyId.m_SteamID;
        ulong me = SteamUser.GetSteamID().m_SteamID;
        CodeClaim claim;
        try
        {
            string Draw() => RoomCodeRenewal.Next(old, RoomCode.Generate);
            claim = await RoomCodeClaim.ClaimAsync(Draw(), Draw, c => LoungeDirectory.IsCodeTakenAsync(c, myLobby, me));
        }
        catch (Exception e)
        {
            LoungeLog.Warn("new room code check failed, using it unchecked: " + e.Message);
            claim = new CodeClaim(RoomCodeRenewal.Next(old, RoomCode.Generate), CodeClaimOutcome.Unchecked, 0);
        }
        finally
        {
            RenewingCode = false;
        }
        if (!ReferenceEquals(Current, this) || !Lobby.IsAlive) return;

        Code = claim.Code;
        _codeReady = true;
        LoungeLog.Info($"room code {RoomCodeShow.ForLog(old)} → {RoomCodeShow.ForLog(Code)} ({claim.Outcome}, {claim.Checks} check(s))");
        Sync();
        CodeChanged?.Invoke();
    }

    /// <summary>"List in the Lounge" (the M1 host panel's tickbox). Same as <c>SetVisibility(Lounge)</c>.</summary>
    public bool Publish() => SetVisibility(RoomVisibility.Lounge);

    /// <summary>Back to friends only. Same as <c>SetVisibility(FriendsOnly)</c>.</summary>
    public bool Unpublish() => SetVisibility(RoomVisibility.FriendsOnly);

    // ───────────────────────────── diagnostics (#42) ─────────────────────────────

    /// <summary>
    /// The Steam lobby type as last set, by the game or the Lounge. Steam has no call to read it back. Nothing in the
    /// Lounge calls <c>SetLobbyJoinable</c>, so the lobby stays joinable (Steam's default) unless the game changes it.
    /// </summary>
    private string _lobbyType = "FriendsOnly (game)";

    private DateTime _hostedAt = DateTime.UtcNow;
    private int _stateLogsDone;

    /// <summary>Seconds after hosting when the lobby state is logged again: the friend join screen test refreshes then.</summary>
    private static readonly int[] StateLogSeconds = { 10, 30 };

    /// <summary>
    /// One line on what a friend's game can see of this lobby (#42: a friends-only room missing from the game's "Choose
    /// Friend to Join" screen). That screen lists friends whose Steam game info carries a lobby
    /// (<c>GetFriendGamePlayed → m_steamIDLobby</c>); Steam fills it from the lobby type, and the Lounge leaves a
    /// friends-only lobby's type, joinability and rich presence exactly as the game set them. The host reads the same
    /// game info about themself, which shows whether Steam has the lobby in it yet.
    /// </summary>
    public void LogLobbyState(string when)
    {
        try
        {
            if (!Lobby.IsAlive) return;
            CSteamID id = Lobby.LobbyId;
            CSteamID me = SteamUser.GetSteamID();
            string seen = SteamFriends.GetFriendGamePlayed(me, out FriendGameInfo_t game)
                ? $"app {game.m_gameID.AppID().m_AppId}, lobby {(game.m_steamIDLobby.IsValid() ? game.m_steamIDLobby.m_SteamID.ToString() : "none")}"
                : "no game";
            string presence = SteamFriends.GetFriendRichPresence(me, "steam_display");
            LoungeLog.Info($"lobby state ({when}): {id.m_SteamID}, type {_lobbyType}, joinable not touched by the Lounge, " +
                $"{Visibility}, {SteamMatchmaking.GetLobbyDataCount(id)} data keys, members {SteamMatchmaking.GetNumLobbyMembers(id)}/{SteamMatchmaking.GetLobbyMemberLimit(id)}, " +
                $"owner is me {SteamMatchmaking.GetLobbyOwner(id) == me}; Steam game info for me: {seen}, presence '{presence}'");
        }
        catch (Exception e)
        {
            LoungeLog.Warn("could not log the lobby state: " + e.Message);
        }
    }

    /// <summary>From <see cref="Sync"/> (every second while the lobby screen is open): the timed state lines.</summary>
    private void LogLobbyStateOnSchedule()
    {
        if (_stateLogsDone >= StateLogSeconds.Length) return;
        int due = StateLogSeconds[_stateLogsDone];
        if ((DateTime.UtcNow - _hostedAt).TotalSeconds < due) return;
        _stateLogsDone++;
        LogLobbyState($"{due} s after hosting");
    }

    /// <summary>The game closed (run start: private) or reopened (friends only) the lobby.</summary>
    public static void OnHostClosedChanged(SteamHost host, bool isClosed)
    {
        if (Current is not { } s || host.LobbyId is not { } id || s.Lobby.LobbyId != id || !s.Lobby.IsAlive) return;
        s._lobbyType = isClosed ? "Private (game: run started)" : "FriendsOnly (game: reopened)";
        if (!isClosed && s.Published)
        {
            SteamMatchmaking.SetLobbyType(id, ELobbyType.k_ELobbyTypePublic);
            s._lobbyType = "Public (Lounge: kept after reopening)";
            LoungeLog.Info($"lobby {id.m_SteamID} reopened: kept it public ({s.Visibility})");
        }
        s.LogLobbyState(isClosed ? "closed" : "reopened");
    }

    /// <summary>
    /// Sets the room title (#16). Empty, or the default title in any language, means "no title of my own": the room
    /// is published with an empty title and the remembered title is forgotten, so the next room starts with the
    /// default too. Any other title is published as written and remembered for the next room.
    /// </summary>
    public void SetTitle(string title)
    {
        string clean = TextSanitizer.CleanText(title, LobbyLimits.TitleMaxChars);
        string? custom = IsDefaultTitle(clean) ? null : clean;
        if (custom == _customTitle) return;
        _customTitle = custom;
        if (LoungeSettings.Current.LastTitle != custom)
        {
            LoungeSettings.Current.LastTitle = custom;
            LoungeSettings.Current.Save();
        }
        Sync();
    }

    private static string MyName() => TextSanitizer.CleanText(SteamFriends.GetPersonaName(), LobbyLimits.HostNameMaxChars);

    public static string LocalDefaultTitle() => RoomTitle.Default(MyName(), LoungeText.Get("HOST.defaultTitle"));

    public static bool IsDefaultTitle(string title) => RoomTitle.IsDefault(title, MyName(), Strings.AllLanguages("HOST.defaultTitle"));

    /// <summary>
    /// The title remembered from the last room, if the host wrote one. A remembered default title (older Lounge
    /// versions saved "Ironside의 방" too) counts as none.
    /// </summary>
    public static string? RememberedTitle()
    {
        string? last = LoungeSettings.Current.LastTitle;
        if (string.IsNullOrEmpty(last)) return null;
        string clean = TextSanitizer.CleanText(last, LobbyLimits.TitleMaxChars);
        return IsDefaultTitle(clean) ? null : clean;
    }

    // ───────────────────────────── character rule (#30) ─────────────────────────────

    /// <summary>
    /// The host's character rule for this room (#30). Free, like the base game, unless the room setup brings one: the next
    /// [Host a Room] starts with the last room's (#205), and a room that comes back after [Apply and Quit] keeps its own
    /// (<see cref="RoomReopen"/>).
    /// </summary>
    public CharacterRule CharacterRule { get; private set; } = CharacterRule.Free;

    /// <summary>Raised when the rule changed, or when it changed someone's character (the hosting settings show both).</summary>
    public event Action? CharacterRuleChanged;

    /// <summary>
    /// Sets the rule, in effect at once: <c>sl.rule</c> is written (or removed) and the lobby is brought within it
    /// (<see cref="CharacterRuleHost"/>). Ignored for lobbies the rule never applies to (daily, continuing a saved run).
    /// </summary>
    public void SetCharacterRule(CharacterRule rule)
    {
        if (!CharacterRuleHost.Applies(this) || Lobby.Lobby is not MegaCrit.Sts2.Core.Multiplayer.Game.Lobby.StartRunLobby lobby) return;
        rule = CharacterRules.Normalize(rule, LobbyCharacters.Catalog(lobby));
        if (rule.Equals(CharacterRule)) return;
        CharacterRule = rule;
        LoungeLog.Info($"character rule: {CharacterRuleCodec.Encode(rule, LobbyCharacters.Catalog(lobby)) ?? "free"}");
        if (Lobby.IsAlive)
        {
            if (RuleValue() is { } value)
            {
                Write(LobbyKeys.CharacterRule, value);
            }
            else
            {
                SteamMatchmaking.DeleteLobbyData(Lobby.LobbyId, LobbyKeys.CharacterRule);
                _written.Remove(LobbyKeys.CharacterRule);
            }
        }
        CharacterRuleHost.EnforceNow(this);
        CharacterRuleLock.RefreshCurrent(); // the host's own buttons (#31)
        CharacterRuleChanged?.Invoke();
        Remember(r => r with { Rule = rule });
    }

    /// <summary>
    /// Whether [Quick Join] may bring players into this room (#25, <c>sl.rm</c>). On unless the room setup says otherwise;
    /// only a Lounge public room is ever a quick-join candidate, so the setting matters there. A reopened room keeps it.
    /// </summary>
    public bool RandomMatch { get; private set; } = true;

    public void SetRandomMatch(bool allowed)
    {
        if (allowed == RandomMatch) return;
        RandomMatch = allowed;
        LoungeLog.Info("random matching " + (allowed ? "allowed" : "off"));
        Sync();
        Remember(r => r with { RandomMatch = allowed });
    }

    /// <summary>
    /// "Take players with a lower ascension unlock" (#58, <c>sl.al</c>). Off unless the room setup says otherwise (the
    /// room's ascension is then the game's: the lowest unlock among the players, and the Lounge blocks lower unlocks
    /// before they join). On: they can join, and the room keeps the host's ascension (<see cref="AscensionAllow"/>).
    /// A reopened room keeps it.
    /// </summary>
    public bool AllowLowerUnlock { get; private set; }

    public void SetAllowLowerUnlock(bool allowed)
    {
        if (allowed == AllowLowerUnlock) return;
        AllowLowerUnlock = allowed;
        LoungeLog.Info("lower ascension unlocks " + (allowed ? "allowed: the room keeps the host's ascension" : "not allowed"));
        Sync();
        AscensionAllow.Recompute(Lobby.Lobby); // the cap follows at once (off: the game's lowest unlock again)
        Remember(r => r with { AllowLowerUnlock = allowed });
    }

    /// <summary>
    /// The room chat and "ask the host" (#151, <c>sl.rc</c>, <see cref="Core.Chat.RoomChat"/>). Off unless the room
    /// setup says otherwise (#205: the last room's switch); a reopened room keeps it. In effect at once for everyone: the
    /// players' Lounges read the key, and the ask lobby opens or closes at the chat's next tick (<see cref="Chat.AskSession"/>).
    /// </summary>
    public bool RoomChat { get; private set; } = Core.Chat.RoomChat.NewRoom;

    /// <summary>Raised after <see cref="RoomChat"/> changed (the chat's tabs follow at once).</summary>
    public static event Action? RoomChatChanged;

    public void SetRoomChat(bool on)
    {
        if (on == RoomChat) return;
        RoomChat = on;
        LoungeLog.Info("room chat and questions " + (on ? "on" : "off"));
        Sync();
        Remember(r => r with { RoomChat = on });
        try
        {
            RoomChatChanged?.Invoke();
        }
        catch (Exception e)
        {
            LoungeLog.Error("room chat change listener failed: " + e);
        }
    }

    // ───────────────────────────── sending players away (#65) ─────────────────────────────

    /// <summary>
    /// The players the host sent away from this lobby (#65): the handshake check turns them away if they come back
    /// (<see cref="JoinGate"/>). A new lobby is a new session, so opening the room again lets them back in —
    /// except the same room reopened after [Apply and Quit] (#72: <see cref="RoomReopen.Kicked"/>).
    /// </summary>
    public KickList Kicked { get; } = new();

    /// <summary>The room's ask lobby (#66 B, <c>sl.chat</c>); 0 = none. Set by <see cref="Chat.AskSession"/>.</summary>
    public ulong ChatLobby { get; private set; }

    public void SetChatLobby(ulong lobby)
    {
        if (lobby == ChatLobby) return;
        ChatLobby = lobby;
        Sync();
    }

    /// <summary>Called by <see cref="CharacterRuleHost"/> after it changed someone's character.</summary>
    public void NotifyCharactersChanged() => CharacterRuleChanged?.Invoke();

    /// <summary>The value for <c>sl.rule</c>; null when there is no rule (no key).</summary>
    private string? RuleValue() =>
        !CharacterRule.IsFree && CharacterRuleHost.Applies(this) && Lobby.Lobby is MegaCrit.Sts2.Core.Multiplayer.Game.Lobby.StartRunLobby lobby
            ? CharacterRuleCodec.Encode(CharacterRule, LobbyCharacters.Catalog(lobby))
            : null;

    // ───────────────────────────── lobby data ─────────────────────────────

    /// <summary>
    /// Writes the keys that changed. Cheap enough to call every second while the lobby screen is open.
    /// A friends-only lobby carries the room data too (0.7.0, #24), with <c>sl.listed=0</c> and no code: Steam's
    /// search never returns a friends-only lobby, but friends who find it through the host's Steam status can read
    /// it and see mods, ascension and ping in the Lounge.
    /// </summary>
    public void Sync()
    {
        if (!Lobby.IsAlive) return;
        LogLobbyStateOnSchedule();
        Seats.Step(); // #122: players' seat requests and answers

        if (DateTime.UtcNow >= _nextHeartbeat)
        {
            _heartbeat = SteamUtils.GetServerRealTime();
            _pingLocation = LoungeDirectory.LocalPingLocation() ?? _pingLocation;
            _nextHeartbeat = DateTime.UtcNow.AddSeconds(LobbyLimits.HeartbeatIntervalSeconds);
        }

        Dictionary<string, string> data;
        try
        {
            data = LobbyCodec.Encode(Snapshot());
        }
        catch (Exception e)
        {
            LoungeLog.Error("could not build room data: " + e);
            return;
        }

        foreach (KeyValuePair<string, string> kv in data) Write(kv.Key, kv.Value);
        if (RuleValue() is { } rule) Write(LobbyKeys.CharacterRule, rule);
        WriteSeats();

        // Mod chunks that no longer exist (fewer chunks than before) are removed, and the next seat once the room is full.
        foreach (string stale in _written.Keys.Where(k => (k.StartsWith("sl.m", StringComparison.Ordinal) || k == LobbyKeys.NextSeat || k == LobbyKeys.MemberUnlocks || k == LobbyKeys.MemberLanguages || k == LobbyKeys.MemberCountries || k == LobbyKeys.Kicked || k == LobbyKeys.ChatLobby || k == LobbyKeys.CustomMode) && !data.ContainsKey(k)).ToList())
        {
            SteamMatchmaking.DeleteLobbyData(Lobby.LobbyId, stale);
            _written.Remove(stale);
        }
    }

    private HostSnapshot Snapshot()
    {
        CSteamID id = Lobby.LobbyId;
        int members = SteamMatchmaking.GetNumLobbyMembers(id);
        int limit = SteamMatchmaking.GetLobbyMemberLimit(id);
        return new HostSnapshot
        {
            GameVersion = GameFacts.GameVersion,
            Branch = GameFacts.Branch,
            Title = _customTitle ?? "", // empty: readers show the default title in their own language
            HostSteamId = SteamUser.GetSteamID().m_SteamID,
            HostName = SteamFriends.GetPersonaName(),
            Mode = LobbyScreens.Mode(Lobby.Lobby),
            CustomMode = LobbyScreens.CustomMode(Lobby.Lobby), // #124: a custom run's Blitz or Dread
            Ascension = LobbyScreens.Ascension(Lobby.Lobby),
            Stage = LobbyScreens.Stage(Lobby.Lobby),
            Members = members > 0 ? members : Math.Max(1, LobbyScreens.PlayerCount(Lobby.Lobby)),
            MaxMembers = limit > 0 ? limit : 4,
            Characters = PublishedCharacters(id, members),
            // #122: the Lounge's table when it has one (a player who moved left another seat empty), else the game's slots.
            NextSeat = Seats.Table != null ? Seats.NextSeat(limit > 0 ? limit : 4) : LobbyScreens.NextSeat(Lobby.Lobby, limit > 0 ? limit : 4),
            PingLocation = _pingLocation,
            DbHash = GameFacts.DbHash,
            Mods = GameFacts.LoadedMods(),
            HeartbeatUnix = _heartbeat,
            Listed = Visibility.IsListed(),
            Code = _codeReady && Published ? Code : null, // friends only: no code (going friends-only removed it)
            RandomMatch = RandomMatch,
            AllowLowerUnlock = AllowLowerUnlock,
            MemberUnlocks = LobbyScreens.MemberUnlocks(Lobby.Lobby),
            MemberLanguages = PlayerLanguages.All(id, LobbyScreens.MemberUnlocks(Lobby.Lobby).Select(m => m.SteamId).Prepend(SteamUser.GetSteamID().m_SteamID)), // #65
            MemberCountries = PlayerLanguages.Countries(id, LobbyScreens.MemberUnlocks(Lobby.Lobby).Select(m => m.SteamId).Prepend(SteamUser.GetSteamID().m_SteamID)), // #77
            LobbyId = id.m_SteamID,
            Kicked = Kicked.All, // #71: published as marks, so a player sent away sees the room as ✖ before trying
            ChatLobby = ChatLobby, // #66 B
            RoomChat = RoomChat, // #151
        };
    }

    private string? _characterNote;

    /// <summary>
    /// <c>sl.ch</c> (#102): the seated players' characters, only of players Steam has in the lobby. When the game's
    /// seats and Steam's members disagree, says so once per change, to find where test-041's "Ironclad, Ironclad" at
    /// 1/4 came from.
    /// </summary>
    private List<string> PublishedCharacters(CSteamID id, int members)
    {
        List<SeatCharacter> seats = LobbyScreens.Seats(Lobby.Lobby);
        var steamMembers = new List<ulong>();
        for (int i = 0; i < members && i < 16; i++) steamMembers.Add(SteamMatchmaking.GetLobbyMemberByIndex(id, i).m_SteamID);
        List<string> published = RoomCharacters.Published(seats, steamMembers);

        string? note = seats.Count == published.Count && (members <= 0 || published.Count <= members)
            ? null
            : $"lobby characters: game seats [{string.Join(", ", seats.OrderBy(s => s.Seat).Select(s => $"{s.Seat + 1} …{s.SteamId % 10000} {s.Character}"))}], " +
              $"Steam members {members} [{string.Join(", ", steamMembers.Select(m => "…" + m % 10000))}], published [{string.Join(", ", published)}]";
        if (note != _characterNote)
        {
            if (note != null) LoungeLog.Info(note);
            _characterNote = note;
        }
        return published;
    }

    /// <summary>
    /// <c>sl.seats</c> and <c>sl.swap</c> (#122): written when they changed; <c>sl.swap</c> is removed when no swap is
    /// open, both when the lobby has no seats to move (daily, a saved run).
    /// </summary>
    public void WriteSeats()
    {
        if (!Lobby.IsAlive) return;
        (string? seats, string? offers) = Seats.Wire();
        if (seats != null) Write(LobbyKeys.Seats, seats);
        else Delete(LobbyKeys.Seats);
        if (offers != null) Write(LobbyKeys.SeatOffers, offers);
        else Delete(LobbyKeys.SeatOffers);
    }

    private void Delete(string key)
    {
        if (!_written.ContainsKey(key)) return;
        SteamMatchmaking.DeleteLobbyData(Lobby.LobbyId, key);
        _written.Remove(key);
    }

    private void Write(string key, string value)
    {
        if (_written.TryGetValue(key, out string? old) && old == value) return;
        if (key == LobbyKeys.Title && value.Length == 0)
        {
            // A default title: no sl.title at all (a title written earlier, maybe before going friends-only, is removed).
            if (SteamMatchmaking.GetLobbyData(Lobby.LobbyId, key).Length > 0 && !SteamMatchmaking.DeleteLobbyData(Lobby.LobbyId, key))
            {
                LoungeLog.Warn($"DeleteLobbyData {key} refused"); // once: not retried every second
            }
            _written[key] = value;
            return;
        }
        if (SteamMatchmaking.SetLobbyData(Lobby.LobbyId, key, value)) _written[key] = value;
        else LoungeLog.Warn($"SetLobbyData {key} refused ({value.Length} chars)");
    }
}
