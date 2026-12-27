using System;
using System.Collections.Generic;

namespace SpireLounge.Core.Chat;

/// <summary>Who in a tab's lobby the "@" list offers (#215).</summary>
public static class MentionPeople
{
    /// <summary>
    /// The <paramref name="members"/> who can be named: not me, nobody whose lines don't show here, nobody without a name
    /// yet, and in the room tab nobody without the Lounge — they would never see the line. Who has a line in
    /// <paramref name="log"/> has the Lounge. The questions about one person are asked only as far as needed: a chat room
    /// holds up to 250 people.
    /// </summary>
    /// <param name="host">Whose name gets the ★; 0 = nobody's.</param>
    /// <param name="roomTab">The room's own chat: the other tabs' lobbies are the Lounge's, everyone there has it.</param>
    /// <param name="muted">Blocked in the Lounge or on Steam, or sent away.</param>
    public static List<MentionPerson> Of(IEnumerable<ulong> members, ulong me, ulong host, bool roomTab, IEnumerable<ChatEntry> log,
        Func<ulong, bool> muted, Func<ulong, bool> hasLounge, Func<ulong, bool> friend, Func<ulong, string> name)
    {
        var spoke = new Dictionary<ulong, long>();
        foreach (ChatEntry e in log)
        {
            if (e.Kind == ChatEntryKind.Message) spoke[e.Sender] = e.Seq;
        }
        var people = new List<MentionPerson>();
        foreach (ulong id in members)
        {
            if (id == 0 || id == me || muted(id)) continue;
            long last = spoke.GetValueOrDefault(id);
            if (roomTab && last == 0 && !hasLounge(id)) continue;
            string shown = name(id);
            if (shown.Length > 0) people.Add(new MentionPerson(shown, host != 0 && id == host, friend(id), last, id));
        }
        return people;
    }
}
