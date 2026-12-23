using System.Collections.Generic;
using SpireLounge.Core;

namespace SpireLounge.Host;

/// <summary>
/// The language and country last seen for people in the recent and blocked lists (#77, <see cref="PeopleTags"/>), kept
/// in the Lounge settings. Filled when a run with them starts (<see cref="SpireLounge.Game.RecentPlayersWatch"/>) and when
/// someone is blocked; anyone on neither list is dropped when it saves.
/// </summary>
internal static class PeopleTagStore
{
    private static PeopleTags? _current;

    public static PeopleTags Current => _current ??= new PeopleTags(PeopleTags.Parse(LoungeSettings.Current.PeopleTags));

    public static PersonTag? Get(ulong steamId) => Current.Get(steamId);

    /// <summary>Remembers several people at once (one save).</summary>
    public static void Remember(IEnumerable<PersonTag> people)
    {
        bool changed = false;
        foreach (PersonTag p in people) changed |= Current.Remember(p.SteamId, p.Language, p.Country);
        changed |= Current.KeepOnly(id => RecentPlayerStore.Current.Contains(id) || BlockListStore.Current.IsBlocked(id));
        if (!changed) return;
        LoungeSettings.Current.PeopleTags = PeopleTags.Format(Current.All);
        LoungeSettings.Current.Save();
    }

    public static void Remember(PersonTag person) => Remember(new[] { person });
}
