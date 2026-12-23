using System;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;

namespace SpireLounge.Game;

/// <summary>
/// Lets the mouse through the beta's big "Blitz" title (#169: [Hosting Settings] took no clicks in Blitz mode).
///
/// The title is a RichTextLabel named <c>BlitzPlaceholder</c> across the top of the Blitz waiting room (1080p: about
/// x 375–1545, y −32 and down, turned 6°; scenes/screens/blitz/blitz_screen.tscn). Its scene sets no mouse filter, so it
/// takes every click (Godot's default, Stop), and it comes after the back button, so it lies over the Lounge's bar and the
/// right end of the player list. It is only words: nothing on it can be pressed, and no game code reads its mouse input.
///
/// Only its mouse filter changes; it is not moved, hidden or drawn differently. Every player gets this, not only the
/// host: the names on the player list take clicks too (#72). On the saved run's waiting room the same title (shown for a
/// Blitz run only) lies under the bar already; it is treated the same. The public game has no such node, and a game
/// that renamed it is left alone.
/// </summary>
internal static class BlitzTitle
{
    private const string NodeName = "BlitzPlaceholder";

    /// <summary>From the stack watcher: a screen came on top.</summary>
    public static void Attach(NSubmenu? screen)
    {
        try
        {
            if (!LobbyScreens.IsLobbyScreen(screen)) return;
            if (screen!.GetNodeOrNull(NodeName) is not RichTextLabel title || title.MouseFilter == Control.MouseFilterEnum.Ignore) return;
            title.MouseFilter = Control.MouseFilterEnum.Ignore;
            LoungeLog.Info($"{screen.GetType().Name}: the mouse goes through the Blitz title now");
        }
        catch (Exception e)
        {
            LoungeLog.Warn("could not let the mouse through the Blitz title: " + e.Message);
        }
    }
}
