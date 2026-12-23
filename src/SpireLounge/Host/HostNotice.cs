using System;
using Godot;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.Vfx.Ui;
using MegaCrit.Sts2.Core.Platform;
using SpireLounge.Core;
using SpireLounge.Localization;

namespace SpireLounge.Host;

/// <summary>
/// A line on the host's lobby screen about a player the host turned away (#72), shown the way the game shows its own
/// "… couldn't join" (<c>NFailedJoinVfx</c>, a shaking red line for a few seconds). The text key takes <c>{name}</c>.
/// </summary>
internal static class HostNotice
{
    public static void Show(HostSession session, string key, ulong playerId)
    {
        try
        {
            if (!GodotObject.IsInstanceValid(session.Lobby.Screen) || !session.Lobby.Screen.IsInsideTree()) return;
            string name = TextSanitizer.CleanText(PlatformUtil.GetPlayerNameRaw(PlatformType.Steam, playerId), LobbyLimits.HostNameMaxChars);
            if (name.Length == 0 || name == "[unknown]") name = Steam.LoungeDirectory.PlayerName(playerId);
            string text = LoungeText.Format(key, ("name", LoungeText.EscapeBbcode(name.Length > 0 ? name : "?")));
            session.Lobby.Screen.AddChildSafely(NFailedJoinVfx.Create(text));
        }
        catch (Exception e)
        {
            LoungeLog.Warn("could not show the turned-away notice: " + e.Message);
        }
    }
}
