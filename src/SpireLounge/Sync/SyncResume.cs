using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using SpireLounge.Core;
using SpireLounge.Game;
using SpireLounge.Host;
using SpireLounge.Localization;
using SpireLounge.UI;

namespace SpireLounge.Sync;

/// <summary>
/// At the start after a match closed the game (design doc §6.4-5, §6.4-6, §7.4): check that the mods the room expects are
/// loaded and the room is still there, ask whether to join it (#155) and join through the Lounge (the game's own Join
/// Friend path), or show what still differs. Later, when the player has left
/// the room, offer to go back to their own mods (or follow the remembered choice).
/// </summary>
internal static class SyncResume
{
    /// <summary>True once the game's start-up join check ran in this process (the main menu is fully up).</summary>
    public static bool StartupHandled { get; private set; }

    /// <summary>The resumed join is still going on: no "go back" prompt meanwhile.</summary>
    public static bool JoinRunning { get; private set; }

    private static bool _offering;

    /// <summary>
    /// Called where the game checks its command line for a join (once, right after the main menu is up). Returns
    /// false to keep the game from joining by itself: when a match is pending, the Lounge checks the mods first.
    /// </summary>
    public static bool OnStartupJoinCheck()
    {
        StartupHandled = true;
        PendingJoin? join;
        try
        {
            join = M3Bridge.PeekPendingJoin();
        }
        catch (Exception e)
        {
            LoungeLog.Error("sync: could not read the pending join: " + e.Message);
            join = null;
        }

        SyncSession? session = SyncFiles.LoadSession();
        if (join == null)
        {
            // No room to ask about. A session still "restarting" means the last match never got here (§7.4).
            if (session?.State == SyncSessionState.Restarting)
            {
                // Started from a Steam invite instead: the game joins that room now; offer to go back after it.
                if (RestartRecords.InvitedTo(OS.GetCmdlineArgs()) != null) MarkMatched(session);
                else Later(() => OfferRevert(RevertContext.MainMenu));
            }
            return true; // the game's own check: a Steam invite, if there is one
        }

        JoinRunning = true;
        Later(() => LoungeTasks.Run(ResumeAsync(join, session), "resume join"));
        return false;
    }

    private static async Task ResumeAsync(PendingJoin join, SyncSession? session)
    {
        try
        {
            LocalProfile me = GameFacts.LocalProfile();
            bool asExpected = SyncPlanner.LoadedAsExpected(join.ExpectedModHash, me.ModHash);
            LoungeLog.Info($"sync: started again for lobby {join.LobbyId}; mods {(asExpected ? "as expected" : "DIFFER")} (expected {join.ExpectedModHash}, loaded {me.ModHash})");

            var steps = new ResumeSteps(join, asExpected);
            ResumeEnd end = await ResumeFlow.RunAsync(steps);
            LoungeLog.Info($"sync: lobby {join.LobbyId}: {end}");
            if (end == ResumeEnd.Closing) return;
            if (session != null) MarkMatched(session);

            switch (end)
            {
                case ResumeEnd.Join:
                    await steps.Lounge!.JoinRoomAsync(join.LobbyId);
                    return;
                case ResumeEnd.Show:
                    steps.Lounge!.ShowRoom(steps.Entry!, asExpected ? null : LoungeText.Get("RESUME.differs"));
                    return;
                case ResumeEnd.Gone:
                    UiKit.Popup(LoungeText.Get("RESUME.gone.title"), TitleLine(join) + LoungeText.Get("RESUME.gone"));
                    break;
                case ResumeEnd.NoAnswer:
                    UiKit.Popup(LoungeText.Get("title"), TitleLine(join) + LoungeText.Get("LIST.error"));
                    return; // the room may well be there: no "back to my mods?" on top
                case ResumeEnd.Declined:
                    break;
                default:
                    return;
            }
            JoinRunning = false;
            OfferRevert(RevertContext.Lounge); // waits for the popup above to close
        }
        finally
        {
            JoinRunning = false;
        }
    }

    /// <summary>The room as the player saw it when the game closed. Another player's text.</summary>
    private static string TitleLine(PendingJoin join) => join.Title.Length > 0 ? LoungeText.EscapeBbcode(join.Title) + "\n" : "";

    /// <summary>The game's side of <see cref="ResumeFlow"/>.</summary>
    private sealed class ResumeSteps : IResumeSteps
    {
        private readonly PendingJoin _join;
        private readonly bool _modsAsExpected;

        public ResumeSteps(PendingJoin join, bool modsAsExpected)
        {
            _join = join;
            _modsAsExpected = modsAsExpected;
        }

        /// <summary>Open behind the question, and where the room shows or is joined from.</summary>
        public LoungeMenu? Lounge { get; private set; }

        public RoomEntry? Entry { get; private set; }

        public bool GameClosing => QuitToRestart.Quitting;

        public bool MovedOn => InRoom();

        public Task SaveCheckAsync() => SaveGuard.SettledAsync();

        public async Task ScreenFreeAsync()
        {
            do await Task.Delay(250);
            while (LoungeDialogs.PopupOpen && !GameClosing && !MovedOn);
        }

        public async Task<RoomLook> LookAsync()
        {
            Lounge ??= LoungeMenu.OpenFromMainMenu() ?? throw new InvalidOperationException("no main menu to ask from");
            (RoomLook look, RoomEntry? entry) = await Steam.LoungeDirectory.LookAsync(_join.LobbyId);
            Entry = entry;
            return look == RoomLook.Joinable && !_modsAsExpected ? RoomLook.NotAsIs : look;
        }

        public Task<bool?> AskAsync()
        {
            LoungeLog.Info($"sync: asking whether to join lobby {_join.LobbyId}");
            return LoungeDialogs.AskAboutRoomAsync(RoomRow.TitleText(Entry!.Room), LoungeText.Get("RESUME.ask"), LoungeText.Get("DETAIL.join"), LoungeText.Get("MODS.confirm.no"));
        }

        public void ForgetNote() => M3Bridge.ForgetPendingJoin();
    }

    private static void MarkMatched(SyncSession session)
    {
        try
        {
            SyncFiles.SaveSession(session with { State = SyncSessionState.Matched });
        }
        catch (Exception e)
        {
            LoungeLog.Warn("sync: could not update the session: " + e.Message);
        }
    }

    // ───────────────────────────── going back ─────────────────────────────

    internal enum RevertContext
    {
        MainMenu,
        Lounge,
    }

    /// <summary>
    /// The player is on the main menu or back in the Lounge: if they are on a matched setup, offer to go back
    /// (or follow their remembered choice). Safe to call often; it does nothing without a session.
    /// </summary>
    public static void OfferRevert(RevertContext where)
    {
        if (_offering || !StartupHandled) return;
        SyncSession? session = SyncFiles.LoadSession();
        RevertStep step = RevertPrompt.Decide(session, LoungeSettings.Current.ReturnPolicy, inRoom: InRoom(), joinRunning: JoinRunning || LoungeMenu.OpeningToJoin);
        if (step == RevertStep.Nothing) return;
        LoungeLog.Info($"sync: {step} for the matched setup of lobby {session!.LobbyId} ({where})");
        switch (step)
        {
            case RevertStep.Forget:
                SyncFiles.ClearSession();
                return;
            case RevertStep.Revert:
                _offering = true;
                LoungeTasks.Run(AskAlwaysAsync(session), "go back to own mods");
                return;
            default:
                _offering = true;
                LoungeTasks.Run(AskAsync(session, step == RevertStep.AskAfterFailedJoin), "revert prompt");
                return;
        }
    }

    /// <summary>Going back closes the game with a normal save: never before the save restore question is answered (#155).</summary>
    private static async Task<bool> AfterSaveCheckAsync()
    {
        await SaveGuard.SettledAsync();
        return !QuitToRestart.Quitting;
    }

    private static async Task AskAsync(SyncSession session, bool afterFailedJoin)
    {
        try
        {
            if (!await AfterSaveCheckAsync()) return;
            bool? goBack = await Dialogs.ConfirmAsync(
                afterFailedJoin ? "REVERT.failed.header" : "REVERT.header",
                afterFailedJoin ? "REVERT.failed.body" : "REVERT.body",
                "REVERT.keep",
                "REVERT.goBack");
            if (goBack == null) return; // couldn't ask now; asked again next time
            if (goBack == true) await DoRevertAsync(session);
            else
            {
                LoungeLog.Info("sync: keeping the matched mods");
                SyncFiles.ClearSession();
            }
        }
        finally
        {
            _offering = false;
        }
    }

    /// <summary>
    /// "Always go back" (the remembered choice). Going back closes the game (#155), and a game that closes by itself looks
    /// like a crash: so it still says so first, and [Later] only puts it off to the next time the Lounge would offer it.
    /// </summary>
    private static async Task AskAlwaysAsync(SyncSession session)
    {
        try
        {
            if (!await AfterSaveCheckAsync()) return;
            if (await Dialogs.ConfirmAsync("REVERT.header", "REVERT.body", "REVERT.later", "REVERT.goBack") == true) await DoRevertAsync(session);
        }
        finally
        {
            _offering = false;
        }
    }

    /// <summary>Puts the snapshot back and closes the game (no join). Subscribed Workshop items stay subscribed.</summary>
    private static async Task DoRevertAsync(SyncSession session)
    {
        ModSettingsSnapshot? snapshot = SyncFiles.LoadSnapshot(session.SnapshotFile);
        if (snapshot == null)
        {
            LoungeLog.Error($"sync: snapshot {session.SnapshotFile} is missing; cannot go back");
            SyncFiles.ClearSession();
            UiKit.Popup(LoungeText.Get("REVERT.missing.title"), LoungeText.Get("REVERT.missing"));
            return;
        }
        IReadOnlyList<ModSettingChange> before = M3Bridge.CurrentSettings();
        if (!M3Bridge.BackupSaves("lounge-revert")) LoungeLog.Warn("sync: save backup before going back failed; going back anyway");
        if (!M3Bridge.ApplySettings(SyncPlanner.Revert(snapshot, before)))
        {
            LoungeLog.Error("sync: going back failed: the settings writer refused");
            UiKit.Popup(LoungeText.Get("REVERT.error.title"), LoungeText.Get("REVERT.error"));
            return;
        }
        LoungeLog.Info($"sync: mod settings restored from profiles/{session.SnapshotFile}; closing the game");
        SyncFiles.ClearSession();
        if (!await M3Bridge.QuitToRestartAsync(null, "", ""))
        {
            // The settings are back; they take effect at the next start. Nothing more to undo.
            LoungeLog.Warn("sync: could not close the game after going back; the own mods load at the next start");
            UiKit.Popup(LoungeText.Get("REVERT.restart.title"), LoungeText.Get("REVERT.restart"));
        }
    }

    /// <summary>In a run, or a lobby screen is open.</summary>
    private static bool InRoom()
    {
        try
        {
            if (MegaCrit.Sts2.Core.Runs.RunManager.Instance?.IsInProgress == true) return true;
            return NGame.Instance?.MainMenu?.SubmenuStack.Peek() is { } top && LobbyScreens.IsLobbyScreen(top);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void Later(Action action) => Callable.From(() =>
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            LoungeLog.Error("sync: " + e);
        }
    }).CallDeferred();
}

/// <summary>The game's own yes/no popup with Lounge text (merged into the game's table, see LoungeText).</summary>
internal static class Dialogs
{
    /// <summary>
    /// Waits for any other popup to close first (the game shows one modal at a time), then asks. Null when it could
    /// not ask (another popup stayed open for a minute, or there is no modal layer): that is not an answer.
    /// </summary>
    public static async Task<bool?> ConfirmAsync(string headerKey, string bodyKey, string noKey, string yesKey)
    {
        for (int i = 0; i < 600 && NModalContainer.Instance?.OpenModal != null; i++) await Task.Delay(100);
        if (NModalContainer.Instance is not { OpenModal: null } modals) return null;
        NGenericPopup? popup = NGenericPopup.Create();
        if (popup == null) return null;
        modals.Add(popup);
        return await popup.WaitForConfirmation(Loc(bodyKey), Loc(headerKey), Loc(noKey), Loc(yesKey));
    }

    private static LocString Loc(string key) => new(LoungeText.GameTable, LoungeText.KeyPrefix + "." + key);
}
