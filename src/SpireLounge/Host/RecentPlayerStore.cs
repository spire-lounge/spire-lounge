using System.Collections.Generic;
using SpireLounge.Core;
using SpireLounge.Steam;

namespace SpireLounge.Host;

/// <summary>
/// The people this player played runs with (#27), kept in the Lounge settings. Filled by
/// <see cref="SpireLounge.Game.RecentPlayersWatch"/>; the room list marks their rooms, the "Recent Players" panel lists
/// them. Hidden (#26) and Steam-blocked people stay recorded but are never shown.
/// </summary>
internal static class RecentPlayerStore
{
    private static RecentPlayers? _current;

    public static RecentPlayers Current => _current ??= new RecentPlayers(RecentPlayers.Parse(LoungeSettings.Current.RecentPlayers));

    public static void Record(IEnumerable<ulong> players, ulong me, long nowUnix)
    {
        if (!Current.Record(players, me, nowUnix)) return;
        Save();
    }

    /// <summary>For the list's mark and order. Hidden or blocked hosts need no check: their rooms never reach the list.</summary>
    public static bool IsRecent(ulong steamId) => Current.Contains(steamId);

    /// <summary>The people to show, newest first: people blocked in the Lounge (#64) or on Steam are left out.</summary>
    public static IReadOnlyList<RecentPlayer> Visible() =>
        Current.Visible(id => BlockListStore.Current.IsBlocked(id) || LoungeDirectory.IsBlocked(id));

    private static void Save()
    {
        LoungeSettings.Current.RecentPlayers = RecentPlayers.Format(Current.All);
        LoungeSettings.Current.Save();
    }
}
