using System;
using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.Core.Multiplayer.Connection;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Nodes.Screens.Timeline;
using MegaCrit.Sts2.Core.Platform.Steam;
using SpireLounge.Core;
using SpireLounge.Game;
using SpireLounge.Host;

namespace SpireLounge.UI;

/// <summary>
/// Everything the Lounge hangs on one main-menu screen stack: the button in the multiplayer menu, the Lounge
/// screen, the host panel on lobby screens, and the way back to the Lounge after leaving a joined lobby.
/// A new main menu (e.g. after a run) has a new stack and gets a new LoungeMenu.
/// </summary>
internal sealed class LoungeMenu
{
    public const string ButtonName = "SpireLoungeButton";

    // Hue for the button's hsv shader; the game uses 0 (Host), 0.24 (Join), 0.48 (Continue), 0.93 (Abandon).
    private const float ButtonHue = 0.68f;
    private const int SeparationThreeButtons = 80; // the game's own value
    private const int SeparationFourButtons = 40;

    private static readonly ConditionalWeakTable<NSubmenuStack, LoungeMenu> ByStack = new();

    private readonly NSubmenuStack _stack;
    private NLoungeSubmenu? _screen;

    // Return-to-Lounge bookkeeping (see JoinReturnTracker).
    private readonly JoinReturnTracker _returnTracker = new();

    private LoungeMenu(NSubmenuStack stack)
    {
        _stack = stack;
        stack.Connect(NSubmenuStack.SignalName.StackModified, Callable.From(OnStackModified));
    }

    /// <summary>Called once per multiplayer menu, right after the game built it.</summary>
    public static void Attach(NMultiplayerSubmenu menu)
    {
        if (menu.GetParent() is not NSubmenuStack stack)
        {
            LoungeLog.Warn("multiplayer menu is not on a submenu stack; Lounge button skipped");
            return;
        }
        if (!ByStack.TryGetValue(stack, out LoungeMenu? lounge))
        {
            lounge = new LoungeMenu(stack);
            ByStack.Add(stack, lounge);
        }
        lounge.AddButton(menu);
    }

    // ───────────────────────────── multiplayer menu button ─────────────────────────────

    private void AddButton(NMultiplayerSubmenu menu)
    {
        Control? container = menu.GetNodeOrNull<Control>("ButtonContainer");
        if (container == null)
        {
            LoungeLog.Warn("multiplayer menu has no ButtonContainer; Lounge button skipped");
            return;
        }
        if (container.GetNodeOrNull(ButtonName) != null) return;

        NSubmenuButton? button = UiKit.Instantiate<NSubmenuButton>(UiKit.SubmenuButtonScene);
        if (button == null) return;
        button.Name = ButtonName;
        MatchGameButton(button, container);

        // The button reads its shader material in _Ready, so the copy with our hue goes in before AddChild.
        if (button.GetNodeOrNull<CanvasItem>("BgPanel") is { Material: ShaderMaterial hsv } bg)
        {
            var mine = (ShaderMaterial)hsv.Duplicate();
            mine.SetShaderParameter("h", ButtonHue);
            mine.SetShaderParameter("s", 0.9f);
            mine.SetShaderParameter("v", 0.75f);
            bg.Material = mine;
        }
        // The Lounge's own picture (#60), embedded in the DLL; the game's join picture if it cannot be read. The beta
        // draws it in %SubmenuPortrait, the public game in Icon (#177). Only the game's own buttons get SetIcon, and
        // _Ready, enabling and language changes leave the texture alone, so this one set lasts.
        LoungeArt.Apply(button);

        container.AddChild(button);
        if (!SteamInitializer.Initialized) button.Disable();
        GameCompat.SetButtonText(button, Localization.LoungeText.KeyPrefix); // #124: the beta split SetIconAndLocalization
        button.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => Open()));

        // Four visible buttons (saved run: Continue, Abandon, Join, Lounge) need tighter spacing to fit 1920.
        void Respace()
        {
            if (!GodotObject.IsInstanceValid(container)) return;
            int visible = 0;
            foreach (Node child in container.GetChildren())
            {
                if (child is Control { Visible: true }) visible++;
            }
            container.AddThemeConstantOverride("separation", visible >= 4 ? SeparationFourButtons : SeparationThreeButtons);
        }
        foreach (Node child in container.GetChildren())
        {
            child.Connect(CanvasItem.SignalName.VisibilityChanged, Callable.From(Respace));
        }
        Respace();
        LoungeLog.Info("Lounge button added to the multiplayer menu");
    }

    /// <summary>The game's buttons the [Lounge] button copies its layout from, first shown first (Join is always there).</summary>
    private static readonly string[] GameButtons = { "JoinButton", "HostButton", "LoadButton", "AbandonButton" };

    /// <summary>
    /// Lays our button out like the game's own buttons in this menu (#177): their size, and where their panel and picture
    /// sit. Read from the running game, as the branches differ — the public menu sets 330×705 on its buttons, the beta
    /// keeps the scene's 362×705; the panel is centred on the button but the beta's picture is placed from its left edge,
    /// so a button of another width draws the picture off the card's middle. Without a game button the scene's own
    /// layout stays.
    /// </summary>
    private static void MatchGameButton(NSubmenuButton button, Control container)
    {
        Control? game = null;
        foreach (string name in GameButtons)
        {
            if (container.GetNodeOrNull<Control>(name) is not { } b) continue;
            game ??= b;
            if (b.Visible)
            {
                game = b;
                break;
            }
        }
        if (game == null)
        {
            LoungeLog.Warn("multiplayer menu has none of the game's buttons; the Lounge button keeps its scene's layout");
            return;
        }
        button.CustomMinimumSize = game.CustomMinimumSize;
        button.SizeFlagsHorizontal = game.SizeFlagsHorizontal;
        button.SizeFlagsVertical = game.SizeFlagsVertical;
        CopyPlace(game.GetNodeOrNull<Control>("BgPanel"), button.GetNodeOrNull<Control>("BgPanel"));
        CopyPlace(GameCompat.ButtonPictureOf(game)?.Slot, GameCompat.ButtonPictureOf(button)?.Slot);
    }

    private static void CopyPlace(Control? from, Control? to)
    {
        if (from == null || to == null) return;
        to.OffsetLeft = from.OffsetLeft;
        to.OffsetTop = from.OffsetTop;
        to.OffsetRight = from.OffsetRight;
        to.OffsetBottom = from.OffsetBottom;
        to.Scale = from.Scale;
    }

    private void Open()
    {
        try
        {
            if (!SteamInitializer.Initialized)
            {
                UiKit.Popup(Localization.LoungeText.Get("POPUP.steam.title"), Localization.LoungeText.Get("POPUP.steam"));
                return;
            }
            NLoungeSubmenu screen = Screen();
            if (_stack.Peek() == screen) return;
            _stack.Push(screen);
        }
        catch (Exception e)
        {
            LoungeLog.Error("could not open the Lounge: " + e);
        }
    }

    /// <summary>The Lounge screen, created once per stack. The stack only knows its own screen types, so we keep it.</summary>
    private NLoungeSubmenu Screen()
    {
        if (_screen != null && GodotObject.IsInstanceValid(_screen)) return _screen;
        _screen = NLoungeSubmenu.Create(this);
        _screen.Visible = false;
        _stack.AddChild(_screen);
        return _screen;
    }

    // ───────────────────────────── joining through the game's own flow ─────────────────────────────

    /// <summary>
    /// Joins with the game's own "Join Friend" code path (loading overlay, lobby screen, error popups), opened on
    /// top of the Lounge. If the join fails, the Lounge comes back; once the player leaves the lobby later, too.
    /// </summary>
    /// <returns>True when a lobby screen opened (joined), false when the join failed or was cancelled, null when another
    /// join was still running and this one never started.</returns>
    public async System.Threading.Tasks.Task<bool?> JoinAsync(ulong lobbyId)
    {
        if (_returnTracker.JoinRunning) return null;
        LoungeLog.Info($"joining lobby {lobbyId} from the Lounge");
        _returnTracker.JoinStarted();
        StackTop top = StackTop.None;
        try
        {
            NJoinFriendScreen join = _stack.PushSubmenuType<NJoinFriendScreen>();
            await join.JoinGameAsync(SteamClientConnectionInitializer.FromLobby(lobbyId));
        }
        finally
        {
            // Failed: the Join Friend screen is still on top → back to the Lounge. Joined: a lobby screen is on top.
            top = Classify(_stack.Peek());
            if (_returnTracker.JoinFinished(top)) _stack.Pop();
        }
        return top == StackTop.LobbyScreen;
    }

    // ───────────────────────────── after a mod-sync restart (M3, #14) ─────────────────────────────

    /// <summary>
    /// Opens the Lounge on the main menu, as the game's own start-up join clears the menu first: multiplayer menu
    /// (which attaches the Lounge to the stack), then the Lounge screen. Null when there is no main menu.
    /// </summary>
    public static LoungeMenu? OpenFromMainMenu()
    {
        NMainMenu? menu = MegaCrit.Sts2.Core.Nodes.NGame.Instance?.MainMenu;
        if (menu == null) return null;
        NSubmenuStack stack = menu.SubmenuStack;
        while (stack.Peek() != null) stack.Pop();
        menu.OpenMultiplayerSubmenu();
        if (!ByStack.TryGetValue(stack, out LoungeMenu? lounge)) return null;
        lounge.Open();
        return lounge;
    }

    /// <summary>
    /// #199: the Lounge from wherever the player is in the menus, as it is when it is already on top. Null while
    /// <see cref="MenusBusy"/> or a dialog waits for an answer: nothing is closed or opened then.
    /// </summary>
    /// <param name="toJoin">A room is about to be joined from there (<see cref="OpeningToJoin"/>).</param>
    public static LoungeMenu? OpenLounge(bool toJoin = false)
    {
        if (MenusBusy() || LoungeDialogs.PopupOpen) return null;
        if (MegaCrit.Sts2.Core.Nodes.NGame.Instance?.MainMenu is { } menu && ByStack.TryGetValue(menu.SubmenuStack, out LoungeMenu? lounge)
            && lounge._screen != null && ReferenceEquals(menu.SubmenuStack.Peek(), lounge._screen))
        {
            return lounge;
        }
        OpeningToJoin = toJoin;
        try
        {
            return OpenFromMainMenu();
        }
        finally
        {
            OpeningToJoin = false;
        }
    }

    /// <summary>
    /// The Lounge is being opened to join a room right away (#199), so it is no time to ask whether to go back to the
    /// player's own mods: that question closes the game. It comes the next time the Lounge or the main menu shows, also
    /// right after a join that failed.
    /// </summary>
    public static bool OpeningToJoin { get; private set; }

    /// <summary>
    /// #199: whether something is under way that going to the Lounge from outside would run into: a run (going on, being
    /// loaded, about to start, the screen fading), a lobby this player is in or is making, a join — from the Lounge, the
    /// game's own screens, a Steam invite or after a restart —, [Match Mods] at work (leaving its room would cancel it) or
    /// the game closing for its restart, or a view that fills the screen over the menus
    /// (<see cref="IsInFront"/>, <see cref="IsRevealing"/>). True without a main menu too. The one place that decides it:
    /// <see cref="OpenLounge"/> refuses, and <see cref="WaitView"/> takes its marker and notice off the screen meanwhile.
    /// </summary>
    public static bool MenusBusy()
    {
        if (MegaCrit.Sts2.Core.Nodes.NGame.Instance is not { MainMenu: { } menu } game || !GodotObject.IsInstanceValid(menu)) return true;
        // [Continue] sets the run up first and fades out after it; other ways into a run fade first.
        if (MegaCrit.Sts2.Core.Runs.RunManager.Instance is { IsInProgress: true } || game.Transition is { InTransition: true }) return true;
        if (QuitToRestart.Quitting || Sync.SyncResume.JoinRunning || LobbyScreens.InMultiplayer()) return true;
        NSubmenuStack stack = menu.SubmenuStack;
        if (ByStack.TryGetValue(stack, out LoungeMenu? lounge) && (lounge._returnTracker.JoinRunning || lounge._screen is { MatchingMods: true })) return true;
        NSubmenu? top = stack.Peek();
        return !IsInFront(menu, top) || (top != null && (LobbyScreens.IsEmbarking(top) || IsLoading(top) || IsRevealing(top)));
    }

    /// <summary>
    /// Whether the player looks at the main menu or the screen on top of its stack. The game shows some views over them
    /// without putting them on the stack: the patch notes, a card or a relic at full size, the feedback form, what an epoch
    /// unlocked. Going to the Lounge would change the screens under such a view and leave it open. A dialog doesn't count:
    /// it covers the marker and the notice too, and they are where they were when it closes.
    /// </summary>
    private static bool IsInFront(NMainMenu menu, NSubmenu? top)
    {
        IScreenContext? shown = ActiveScreenContext.Instance.GetCurrentScreen();
        return ReferenceEquals(shown, (IScreenContext?)top ?? menu) || (shown != null && ReferenceEquals(shown, NModalContainer.Instance?.OpenModal));
    }

    /// <summary>
    /// The timeline while the game lets nobody leave it: an epoch opens, or one is there to be opened. Its progress is
    /// saved first, but what it unlocked is shown only then: leaving drops the pictures that are still to come.
    /// </summary>
    private static bool IsRevealing(NSubmenu screen) =>
        screen is NTimelineScreen && screen.GetNodeOrNull<NBackButton>("BackButton") is { IsEnabled: false };

    /// <summary>
    /// The screen waits for Steam: every screen of the game that makes or joins a lobby, and the Lounge's, covers itself
    /// with its own "LoadingOverlay" from the press until the lobby is there or was refused.
    /// </summary>
    private static bool IsLoading(NSubmenu screen) =>
        (screen.GetNodeOrNull<Control>("%LoadingOverlay") ?? screen.GetNodeOrNull<Control>("LoadingOverlay")) is { } overlay && overlay.IsVisibleInTree();

    public void ShowRoom(RoomEntry entry, string? notice) => Screen().ShowRoom(entry, notice);

    /// <inheritdoc cref="NLoungeSubmenu.GoToWaitedRoom"/>
    public void GoToWaitedRoom() => Screen().GoToWaitedRoom();

    /// <inheritdoc cref="NLoungeSubmenu.JoinWaitedRoomAsync"/>
    public System.Threading.Tasks.Task JoinWaitedRoomAsync(ulong lobbyId) => Screen().JoinWaitedRoomAsync(lobbyId);

    /// <inheritdoc cref="NLoungeSubmenu.HostForTheWaiting"/>
    public void HostForTheWaiting() => Screen().HostForTheWaiting();

    public System.Threading.Tasks.Task JoinRoomAsync(ulong lobbyId) => Screen().JoinRoomAsync(lobbyId);

    private StackTop Classify(NSubmenu? screen) => screen switch
    {
        null => StackTop.None,
        NJoinFriendScreen => StackTop.JoinScreen,
        _ when ReferenceEquals(screen, _screen) => StackTop.Lounge,
        _ when LobbyScreens.IsLobbyScreen(screen) => StackTop.LobbyScreen,
        _ => StackTop.Other,
    };

    /// <summary>
    /// Whether "Host a Room" can go on. The game hides its Host button while a multiplayer run is saved; the Lounge
    /// says why and goes back to the multiplayer menu, where Continue and Abandon are.
    /// </summary>
    public bool CanHostRoom()
    {
        if (!MegaCrit.Sts2.Core.Saves.SaveManager.Instance.HasMultiplayerRunSave) return true;
        LoungeLog.Info("host a room: a multiplayer run is saved; back to the multiplayer menu");
        UiKit.Popup(Localization.LoungeText.Get("POPUP.save.title"), Localization.LoungeText.Get("POPUP.save"));
        if (_stack.Peek() == _screen) _stack.Pop();
        return false;
    }

    /// <summary>
    /// "Host a Room" after the room setup (#36): the game's own hosting flow, whose next lobby starts with
    /// <paramref name="setup"/>. Mirrors the multiplayer menu's Host button: the mode choice (standard, daily,
    /// custom), or, for first-timers, straight into a standard lobby like in the game.
    /// </summary>
    public void HostRoom(Control loadingOverlay, RoomSetup setup)
    {
        if (!CanHostRoom()) return;
        HostSession.RequestSetupOnNextHost(setup); // also the ascension the lobby opens at (#49)
        if (GameCompat.NumberOfRuns() == 0)
        {
            LoungeTasks.Run(HostDirectlyAsync(loadingOverlay, setup, RoomGameMode.Standard), "host a room");
        }
        else if (DirectMode(setup.Mode) is { } mode)
        {
            // Quick-join conditions with one mode (#25): that mode's lobby straight away, as the mode choice would open it.
            LoungeTasks.Run(HostDirectlyAsync(loadingOverlay, setup, mode), "host a room with quick-join conditions");
        }
        else
        {
            _stack.PushSubmenuType<NMultiplayerHostSubmenu>();
        }
    }

    /// <summary>
    /// The game mode to host without the mode choice, if the player can host it: the mode choice greys out daily and
    /// custom until the game reveals them (#124: Blitz and Dread too), so those fall back to the mode choice (which shows why).
    /// </summary>
    private static RoomGameMode? DirectMode(RoomGameMode? mode) => mode is { } m && GameCompat.CanHost(m) ? m : null;

    private async System.Threading.Tasks.Task HostDirectlyAsync(Control loadingOverlay, RoomSetup setup, RoomGameMode mode)
    {
        try
        {
            if (GameCompat.StartHost(mode, loadingOverlay, _stack) is { } hosting) await hosting;
        }
        finally
        {
            // Steam refused (the game showed why): the Lounge is still on top, so nothing cancels the setup by itself.
            // (Hosted: a lobby screen is on top, and its lobby takes the setup when it binds, maybe a moment later.)
            if (ReferenceEquals(_stack.Peek(), _screen) && !HostSession.WasTaken(setup)) HostSession.CancelSetupRequest();
        }
    }

    // ───────────────────────────── stack changes ─────────────────────────────

    private void OnStackModified()
    {
        try
        {
            NSubmenu? top = _stack.Peek();
            BlitzTitle.Attach(top); // #169: the beta's Blitz title took the clicks meant for the bar
            UpdateHostPanel(top);
            ReturnToLounge(top);
            CharacterRuleLock.Attach(top); // #31: the host's character rule on this player's lobby screen
            AscensionAllow.Attach(top); // #58: a room that takes lower unlocks shows the host's ascension cap
            PlayerLanguages.Attach(top); // #65: my language into the lobby, everyone's on the player list
            SeatBar.Attach(top); // #122: a player's seats under a fixed-seat rule
        }
        catch (Exception e)
        {
            LoungeLog.Error("stack update failed: " + e);
        }
    }

    /// <summary>
    /// Puts the host panel on the lobby screen now on top. A screen may build its lobby after it opened (the first
    /// daily of a session waits for the time server), so a lobby screen without its lobby is checked again on a
    /// short timer until the lobby is there or the screen is no longer on top (see HostPanelAttach).
    /// </summary>
    private void UpdateHostPanel(NSubmenu? top)
    {
        _panelCheck++;
        CheckHostPanel(top, _panelCheck, 0);
    }

    // Bumped on every stack change, so checks scheduled for an earlier top stop by themselves.
    private int _panelCheck;

    private void CheckHostPanel(NSubmenu? screen, int generation, int retry)
    {
        if (generation != _panelCheck || !GodotObject.IsInstanceValid(_stack)) return;
        bool onTop = screen != null && GodotObject.IsInstanceValid(screen) && ReferenceEquals(_stack.Peek(), screen);
        HostedLobby? hosted = null;
        LobbyReadiness readiness = onTop ? LobbyScreens.Readiness(screen, out hosted) : LobbyReadiness.NotLobbyScreen;
        switch (HostPanelAttach.Decide(onTop, readiness))
        {
            case HostPanelStep.Show:
                if (retry > 0) LoungeLog.Info($"lobby of {screen!.GetType().Name} ready after {retry} checks");
                HostPanel.For(screen!).Show(HostSession.Bind(hosted!));
                break;
            case HostPanelStep.Hide:
                HostPanel.Find(screen!)?.Hide();
                break;
            case HostPanelStep.Wait:
                HostPanel.Find(screen!)?.Hide();
                if (retry == 0) LoungeLog.Info($"waiting for the lobby of {screen!.GetType().Name}");
                if (!_stack.IsInsideTree()) return;
                _stack.GetTree().CreateTimer(HostPanelAttach.RetryDelay(retry)).Connect(SceneTreeTimer.SignalName.Timeout, Callable.From(() =>
                {
                    try
                    {
                        CheckHostPanel(screen, generation, retry + 1);
                    }
                    catch (Exception e)
                    {
                        LoungeLog.Error("host panel check failed: " + e);
                    }
                }));
                break;
        }
    }

    /// <summary>
    /// After a Lounge join the stack is Lounge → Join Friend → lobby screen. When the player leaves the lobby,
    /// the game pops back to the Join Friend screen; we close that too, so the player lands in the Lounge.
    /// The pop is deferred and skipped if the stack changed meanwhile (e.g. a Steam invite cleared and rebuilt it).
    /// </summary>
    private void ReturnToLounge(NSubmenu? top)
    {
        if (_returnTracker.StackChanged(Classify(top)) is not { } token) return;
        Callable.From(() =>
        {
            try
            {
                if (GodotObject.IsInstanceValid(_stack) && _returnTracker.ShouldClose(token, Classify(_stack.Peek()))) _stack.Pop();
            }
            catch (Exception e)
            {
                LoungeLog.Error("return to the Lounge failed: " + e);
            }
        }).CallDeferred();
    }
}
