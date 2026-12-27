using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core.Chat;

/// <summary>A line in the chat window: something a player said, or a note from the Lounge.</summary>
public enum ChatEntryKind
{
    Message,

    /// <summary>The Lounge's own note (couldn't send, someone's lines paused, who can't see the chat). Muted color.</summary>
    Notice,
}

/// <summary>
/// One line. <see cref="Sender"/> is Steam's sender id (never the body, design doc §7.1); <see cref="Name"/> is the
/// Steam name looked up when it arrived. <see cref="AtMs"/> is a steady clock for fading, <see cref="LocalTime"/> what
/// the time stamp shows. A notice about a person (their lines paused) carries their id so hiding them hides it too.
/// </summary>
public sealed record ChatEntry(
    long Seq,
    ChatEntryKind Kind,
    ulong Sender,
    string Name,
    string Text,
    long AtMs,
    DateTime LocalTime,
    bool Mine = false,
    bool Mentioned = false,
    bool Filtered = false,
    bool SenderIsHost = false,
    bool SenderIsFriend = false)
{
    /// <summary>
    /// Whom the line calls (#215), as places in <see cref="Text"/>: found when it arrived, so somebody who leaves or takes
    /// another name later is still the one it called.
    /// </summary>
    public IReadOnlyList<NameSpan> Named { get; init; } = Array.Empty<NameSpan>();
}

/// <summary>
/// The lines of the room this player is in (#64), newest last, at most <see cref="Capacity"/>. Counts unread lines while
/// the window is folded and picks the few lines the folded window shows for a moment. Who is hidden is asked at
/// display time, so hiding someone also takes their earlier lines away. Not thread-safe: the main thread owns it.
/// </summary>
public sealed class ChatLog
{
    public const int Capacity = 150;

    private readonly List<ChatEntry> _entries = new();
    private long _seq;

    public IReadOnlyList<ChatEntry> All => _entries;

    /// <summary>Lines from others that arrived while folded; cleared by <see cref="MarkRead"/>.</summary>
    public int Unread { get; private set; }

    /// <summary>Unread lines that mention me (shown on the badge in another color).</summary>
    public int UnreadMentions { get; private set; }

    /// <summary>Changes whenever a line is added or the log is cleared, so a window can tell it is behind.</summary>
    public long Version { get; private set; }

    public ChatEntry Add(ChatEntryKind kind, ulong sender, string name, string text, long atMs, DateTime localTime,
        bool folded, bool mine = false, bool mentioned = false, bool filtered = false, bool host = false, bool friend = false,
        IReadOnlyList<NameSpan>? named = null)
    {
        var entry = new ChatEntry(++_seq, kind, sender, name, text, atMs, localTime, mine, mentioned, filtered, host, friend) { Named = named ?? Array.Empty<NameSpan>() };
        _entries.Add(entry);
        if (_entries.Count > Capacity) _entries.RemoveRange(0, _entries.Count - Capacity);
        if (folded && !mine && kind == ChatEntryKind.Message)
        {
            Unread++;
            if (mentioned) UnreadMentions++;
        }
        Version++;
        return entry;
    }

    public void MarkRead()
    {
        Unread = 0;
        UnreadMentions = 0;
    }

    /// <summary>
    /// Takes one line away (#85: the "Connecting..." note once connected). False when it is not there (already gone, or
    /// pushed out). The unread counts stay: they count players' lines, never notices.
    /// </summary>
    public bool Remove(long seq)
    {
        int i = _entries.FindIndex(e => e.Seq == seq);
        if (i < 0) return false;
        _entries.RemoveAt(i);
        Version++;
        return true;
    }

    /// <summary>A new room (or leaving one) starts an empty log.</summary>
    public void Clear()
    {
        _entries.Clear();
        MarkRead();
        Version++;
    }

    /// <summary>Lines to show now: not from someone hidden or blocked since (their notices go too).</summary>
    public IEnumerable<ChatEntry> Visible(Func<ulong, bool> isMuted) =>
        _entries.Where(e => e.Mine || e.Sender == 0 || !isMuted(e.Sender));

    /// <summary>
    /// The lines the folded window shows for a moment (#64 "folded, but new lines can still be seen"): the last
    /// <paramref name="maxLines"/> visible lines younger than <paramref name="fadeMs"/> (0 or less = they stay).
    /// <paramref name="maxLines"/> 0 = no preview, only the badge.
    /// </summary>
    public IReadOnlyList<ChatEntry> Preview(long nowMs, long fadeMs, int maxLines, Func<ulong, bool> isMuted)
    {
        if (maxLines <= 0) return Array.Empty<ChatEntry>();
        var lines = Visible(isMuted).Where(e => fadeMs <= 0 || nowMs - e.AtMs < fadeMs).ToList();
        return lines.Count <= maxLines ? lines : lines.GetRange(lines.Count - maxLines, maxLines);
    }

    /// <summary>When the next preview line fades, or null when none will (to time the next refresh).</summary>
    public long? NextFadeAt(long nowMs, long fadeMs, int maxLines, Func<ulong, bool> isMuted)
    {
        if (fadeMs <= 0) return null;
        IReadOnlyList<ChatEntry> shown = Preview(nowMs, fadeMs, maxLines, isMuted);
        return shown.Count == 0 ? null : shown.Min(e => e.AtMs) + fadeMs;
    }
}
