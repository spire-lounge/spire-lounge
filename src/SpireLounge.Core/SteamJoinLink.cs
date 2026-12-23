using System.Globalization;

namespace SpireLounge.Core;

/// <summary>
/// The room's Steam join link (#163: a [Copy Link] button for posts on a board):
/// <c>steam://joinlobby/&lt;app&gt;/&lt;lobby&gt;/&lt;host&gt;</c>, the same link Steam puts behind [Join Game] on a profile.
/// Opening it starts the game when it isn't running and joins, with or without SpireLounge. It names this one Steam
/// lobby, so a room opened again has another link.
/// </summary>
public static class SteamJoinLink
{
    /// <summary>Slay the Spire 2 on Steam (the public game and the beta alike).</summary>
    public const uint GameAppId = 2868840;

    /// <summary>The link, nothing around it; null without a lobby or a host.</summary>
    public static string? For(ulong lobby, ulong host) =>
        lobby == 0 || host == 0 ? null : string.Format(CultureInfo.InvariantCulture, "steam://joinlobby/{0}/{1}/{2}", GameAppId, lobby, host);
}
