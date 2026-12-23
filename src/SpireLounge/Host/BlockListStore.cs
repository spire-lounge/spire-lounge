using System;
using SpireLounge.Core;
using Steamworks;

namespace SpireLounge.Host;

/// <summary>
/// The Lounge's block list, "Blocked People" (#64; #26's hidden hosts widened to every person, design doc §7.2):
/// "this session" blocks live here until the game closes, "always" ones are also kept in the Lounge settings (Steam id,
/// when, where). The room list, quick join and the chat filter on <see cref="Current"/>.
/// A settings file from before 0.24.0 keeps #26's hidden hosts under <c>HiddenHosts</c>: read once, saved as blocks.
/// <para>For #72: <see cref="Block"/>, <see cref="Unblock"/>, <see cref="Current"/> (<c>All</c> · <c>Get</c> · <c>IsBlocked</c>)
/// and <see cref="Changed"/> are the whole API.</para>
/// </summary>
internal static class BlockListStore
{
    private static BlockList? _current;

    /// <summary>Someone was blocked or unblocked: the chat redraws without (or with) their lines, the list refreshes.</summary>
    public static event Action? Changed;

    public static BlockList Current => _current ??= Load();

    private static BlockList Load()
    {
        LoungeSettings s = LoungeSettings.Current;
        BlockList list = BlockList.Load(s.BlockedPeople, s.HiddenHosts);
        if (s.HiddenHosts != null)
        {
            s.BlockedPeople = list.Saved;
            s.HiddenHosts = null;
            s.Save();
            LoungeLog.Info($"block list: moved the old hidden hosts in; {list.Count} blocked");
        }
        return list;
    }

    /// <param name="seen">What the person showed where they were blocked (#77), for the "Blocked People" list; null = not known.</param>
    public static void Block(ulong steamId, BlockScope scope, BlockSource source, PersonTag? seen = null)
    {
        if (Current.Block(steamId, scope, Now(), source)) Save();
        if (seen != null) PeopleTagStore.Remember(seen);
        LoungeLog.Info($"blocked {steamId} ({scope}, from {source}); {Current.Count} blocked");
        Notify();
    }

    public static void Unblock(ulong steamId)
    {
        if (Current.Unblock(steamId)) Save();
        LoungeLog.Info($"unblocked {steamId}; {Current.Count} blocked");
        Notify();
    }

    private static long Now()
    {
        try
        {
            return SteamUtils.GetServerRealTime();
        }
        catch (Exception)
        {
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }
    }

    private static void Notify()
    {
        try
        {
            Changed?.Invoke();
        }
        catch (Exception e)
        {
            LoungeLog.Error("block list listener failed: " + e);
        }
    }

    private static void Save()
    {
        LoungeSettings.Current.BlockedPeople = Current.Saved;
        LoungeSettings.Current.HiddenHosts = null;
        LoungeSettings.Current.Save();
    }
}
