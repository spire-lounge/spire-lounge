using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>
/// "A blocked person can't join my room, whichever way they come" (#72, design doc §7.2). The host checks every
/// joining player right after the game's handshake (patch #5, with the room's sent-away list):
/// someone on the Lounge's block list or blocked on Steam is turned away. The block list itself never leaves this
/// machine; the turned-away player only gets a neutral sentence that doesn't say why (not the "sent away" words of #65).
/// </summary>
public static class BlockGate
{
    /// <summary>
    /// The close text a turned-away player gets. A player with this Lounge shows its own popup in their language
    /// (<see cref="IsRejectText"/>); an older Lounge shows it as the game does for a mod mismatch, "1107 - &lt;this&gt;",
    /// so it is a whole English sentence. Steam keeps at most 127 bytes.
    /// </summary>
    public const string RejectText = "You can't join this room right now.";

    /// <summary>True when <paramref name="text"/> (the game's error string: the Steam reason, then the close text) carries <see cref="RejectText"/>.</summary>
    public static bool IsRejectText(string? text) => !string.IsNullOrEmpty(text) && text!.Contains(RejectText, StringComparison.Ordinal);

    /// <summary>
    /// True when the host turns <paramref name="peer"/> away: blocked in the Lounge or on Steam. Nobody known (0) and the
    /// host themself are never turned away.
    /// </summary>
    public static bool TurnsAway(ulong peer, ulong host, Func<ulong, bool> loungeBlocked, Func<ulong, bool> steamBlocked) =>
        peer != 0 && peer != host && (loungeBlocked(peer) || steamBlocked(peer));
}

/// <summary>How the "Blocked People" window orders its lines (#72).</summary>
public enum BlockedSort
{
    /// <summary>Newest block first; blocks with no known time after them; people blocked only on Steam last, by name.</summary>
    Newest = 0,

    /// <summary>By name (then Steam id).</summary>
    Name = 1,
}

/// <summary>
/// One line of the "Blocked People" window (#72). <see cref="Scope"/> null = blocked only on Steam (read-only: unblocked
/// in Steam). <see cref="AlsoSteam"/> = blocked in the Lounge and on Steam.
/// </summary>
public sealed record BlockedRow(ulong SteamId, string Name, BlockScope? Scope, long AtUnix, BlockSource Source, bool AlsoSteam)
{
    public bool SteamOnly => Scope == null;
}

/// <summary>The lines of the "Blocked People" window (#72): the Lounge's block list and the people blocked on Steam, one line each.</summary>
public static class BlockedPeopleView
{
    public static IReadOnlyList<BlockedRow> Rows(IEnumerable<BlockedPerson> lounge, IEnumerable<ulong> steamBlocked, Func<ulong, string> nameOf, BlockedSort sort)
    {
        var steam = new HashSet<ulong>(steamBlocked.Where(id => id != 0));
        var rows = new List<BlockedRow>();
        var seen = new HashSet<ulong>();
        foreach (BlockedPerson p in lounge)
        {
            if (!seen.Add(p.SteamId)) continue;
            rows.Add(new BlockedRow(p.SteamId, nameOf(p.SteamId) ?? "", p.Scope, p.AtUnix, p.Source, steam.Contains(p.SteamId)));
        }
        foreach (ulong id in steam)
        {
            if (!seen.Add(id)) continue;
            rows.Add(new BlockedRow(id, nameOf(id) ?? "", null, 0, BlockSource.Unknown, true));
        }
        return Sort(rows, sort);
    }

    private static IReadOnlyList<BlockedRow> Sort(List<BlockedRow> rows, BlockedSort sort)
    {
        IComparer<string> byName = StringComparer.Create(CultureInfo.InvariantCulture, ignoreCase: true);
        if (sort == BlockedSort.Name)
        {
            return rows.OrderBy(r => r.Name, byName).ThenBy(r => r.SteamId).ToList();
        }
        // Newest: the Lounge's own blocks newest first (stable: the list is newest first already, unknown times last),
        // then Steam-only ones by name.
        var lounge = rows.Select((r, i) => (r, i)).Where(x => !x.r.SteamOnly)
            .OrderByDescending(x => x.r.AtUnix > 0).ThenByDescending(x => x.r.AtUnix).ThenBy(x => x.i).Select(x => x.r);
        var steamOnly = rows.Where(r => r.SteamOnly).OrderBy(r => r.Name, byName).ThenBy(r => r.SteamId);
        return lounge.Concat(steamOnly).ToList();
    }
}

/// <summary>What a name menu offers (#72). The menu shows them in this order.</summary>
public enum PlayerMenuItem
{
    /// <summary>"@name" into the chat's text field (#215): from a chat line, when they can be called in its tab.</summary>
    Call,

    /// <summary>The room they host, in the Lounge list now ("Recent Players").</summary>
    ViewRoom,

    /// <summary>Their Steam profile in the overlay.</summary>
    Profile,

    /// <summary>Steam's "add friend" in the overlay; not for friends.</summary>
    AddFriend,

    /// <summary>The host sends them away from a new run's lobby (#65).</summary>
    Kick,

    /// <summary>Send away, then block always (#65).</summary>
    KickAndBlock,

    /// <summary>Block: a second step asks how long.</summary>
    Block,

    /// <summary>They are on the Lounge's block list.</summary>
    Unblock,

    /// <summary>Blocked on Steam: shown, not pressable (unblock in Steam).</summary>
    SteamBlocked,

    /// <summary>Their Steam name to the clipboard.</summary>
    CopyName,
}

/// <summary>What the menu knows about the person and the place it opened.</summary>
/// <param name="CanKick">This player hosts the new run's lobby the person is in (<see cref="Kicks.CanKick"/>).</param>
/// <param name="HasRoom">The person hosts a room in the Lounge list now.</param>
/// <param name="CanCall">The menu is a chat line's, and the "@" list of its tab has them (#215).</param>
public sealed record PlayerMenuFacts(ulong Target, ulong Me, bool IsFriend, bool LoungeBlocked, bool SteamBlocked, bool CanKick = false, bool HasRoom = false,
    bool CanCall = false);

/// <summary>The one name menu (#72): a right-click on a name offers block, add friend and the rest, wherever a name shows.</summary>
public static class PlayerMenus
{
    public static IReadOnlyList<PlayerMenuItem> Items(PlayerMenuFacts f)
    {
        var items = new List<PlayerMenuItem>();
        if (f.Target == 0) return items;
        bool me = f.Target == f.Me;
        if (f.CanCall && !me) items.Add(PlayerMenuItem.Call);
        if (f.HasRoom && !me) items.Add(PlayerMenuItem.ViewRoom);
        items.Add(PlayerMenuItem.Profile);
        if (me)
        {
            items.Add(PlayerMenuItem.CopyName);
            return items;
        }
        if (!f.IsFriend && !f.SteamBlocked) items.Add(PlayerMenuItem.AddFriend);
        if (f.CanKick)
        {
            items.Add(PlayerMenuItem.Kick);
            if (!f.LoungeBlocked) items.Add(PlayerMenuItem.KickAndBlock);
        }
        items.Add(f.LoungeBlocked ? PlayerMenuItem.Unblock : f.SteamBlocked ? PlayerMenuItem.SteamBlocked : PlayerMenuItem.Block);
        items.Add(PlayerMenuItem.CopyName);
        return items;
    }
}
