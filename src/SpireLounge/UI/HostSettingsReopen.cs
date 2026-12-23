using System;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Platform.Steam;
using MegaCrit.Sts2.Core.Runs;
using SpireLounge.Core;
using SpireLounge.Game;
using SpireLounge.Host;

namespace SpireLounge.UI;

/// <summary>
/// Opens the room again after [Apply and Quit] in the hosting settings (issue #15). The next start gets a
/// <see cref="RoomReopen"/> note; once the main menu is up and nothing else is on screen (logo, a popup), this
/// goes Multiplayer → host with the game's own flow (<c>NMultiplayerHostSubmenu.StartHostAsync</c>, the same call
/// the Host button makes), so the lobby, loading overlay and error popups are the game's. When the new lobby binds
/// to a host session, it starts with the same visibility, room name, code and character rule (the room setup path, #36), and the
/// ascension (#49; the game opens a hosted lobby at the player's last multiplayer ascension, which the setup sets).
/// Custom-run modifiers are not carried over (the game starts a custom lobby without them).
/// </summary>
internal static class HostSettingsReopen
{
    private const double PollSeconds = 0.5;
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromSeconds(90);

    /// <summary>
    /// Called once at startup, after <c>AfterRestartStore.CheckAtStartup</c>: when the last session left a "reopen-room"
    /// note, opens the room once the first main menu is up and the save check is over. The note is taken only then: a save
    /// restore closes the game again, and the next start still opens the room.
    /// </summary>
    public static void WatchAtStartup()
    {
        if (AfterRestartStore.Peek(RoomReopens.Kind) == null) return;
        MainMenuWatch.OnFirstMainMenu(() => LoungeTasks.Run(BeginAsync(), "reopening the room"));
    }

    private static async System.Threading.Tasks.Task BeginAsync()
    {
        await SaveGuard.SettledAsync();
        if (QuitToRestart.Quitting || AfterRestartStore.Take(RoomReopens.Kind) is not { } note) return;
        if (RoomReopens.Parse(note.Payload) is not { } reopen)
        {
            LoungeLog.Warn("after restart: the reopen-room note could not be read; the room was not reopened");
            return;
        }
        Begin(reopen);
    }

    /// <summary>Waits until the main menu is free (no popup such as the save restore question), then hosts.</summary>
    public static void Begin(RoomReopen reopen)
    {
        LoungeLog.Info($"after restart: reopening the room ({reopen.Mode}, {reopen.Visibility})");
        DateTime giveUp = DateTime.UtcNow + GiveUpAfter;
        Wait(reopen, giveUp);
    }

    private static void Wait(RoomReopen reopen, DateTime giveUp)
    {
        if (Engine.GetMainLoop() is not SceneTree tree) return;
        tree.CreateTimer(PollSeconds).Connect(SceneTreeTimer.SignalName.Timeout, Callable.From(() =>
        {
            try
            {
                if (MainMenuReady() is { } menu)
                {
                    Open(menu, reopen);
                }
                else if (DateTime.UtcNow < giveUp)
                {
                    Wait(reopen, giveUp);
                }
                else
                {
                    LoungeLog.Warn("after restart: the main menu never came up free; the room was not reopened");
                }
            }
            catch (Exception e)
            {
                LoungeLog.Error("reopening the room failed: " + e);
            }
        }));
    }

    /// <summary>The main menu, when it is what the player sees: no logo, no popup, no submenu open yet.</summary>
    private static NMainMenu? MainMenuReady()
    {
        if (NGame.Instance?.MainMenu is not { } menu || !menu.IsNodeReady() || !menu.IsVisibleInTree()) return null;
        return ReferenceEquals(ActiveScreenContext.Instance.GetCurrentScreen(), menu) ? menu : null;
    }

    private static void Open(NMainMenu menu, RoomReopen reopen)
    {
        if (!SteamInitializer.Initialized)
        {
            LoungeLog.Warn("after restart: Steam is not available; the room was not reopened");
            return;
        }
        if (MegaCrit.Sts2.Core.Saves.SaveManager.Instance.HasMultiplayerRunSave)
        {
            // The game hides Host while a multiplayer run is saved; don't go around it.
            LoungeLog.Warn("after restart: a multiplayer run is saved; the room was not reopened");
            return;
        }

        NSubmenuStack stack = menu.SubmenuStack;
        // Through the multiplayer menu, so Back from the lobby lands where it would after the Host button.
        NMultiplayerSubmenu multiplayer = stack.PushSubmenuType<NMultiplayerSubmenu>();
        Control? overlay = multiplayer.GetNodeOrNull<Control>("%LoadingOverlay");
        if (overlay == null)
        {
            LoungeLog.Warn("after restart: the multiplayer menu has no loading overlay; the room was not reopened");
            return;
        }

        // Same path as the Lounge's room setup (#36): the new lobby takes visibility, name, rule and the old code
        // (a code people were given still finds the room).
        HostSession.RequestSetupOnNextHost(RoomSetups.FromReopen(reopen));
        // #124: the game's hosting by mode name (a beta custom run is "standard + custom"); a mode this game lacks opens standard.
        RoomGameMode mode = GameCompat.ToGame(reopen.Mode) != null ? reopen.Mode : RoomGameMode.Standard;
        if (GameCompat.StartHost(mode, overlay, stack) is { } hosting) LoungeTasks.Run(hosting, "reopening the room");
        else HostSession.CancelSetupRequest();
    }
}
