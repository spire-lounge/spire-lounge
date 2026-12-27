using System;
using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core.Chat;
using SpireLounge.Steam;

namespace SpireLounge.Chat;

/// <summary>
/// The people in a tab's lobby by name (#215): who the "@" list offers, and whom a line there can call. Names are Steam
/// names as every Lounge screen shows them (<see cref="LoungeDirectory.PlayerName"/>, cleaned the same way on both sides);
/// nothing is asked from Steam here, so a name it doesn't know yet is left out until it does. Main thread only.
/// </summary>
internal static class ChatPeople
{
    /// <summary>A chat room holds up to 250 people: they are looked through again only after this long.</summary>
    private const long FreshMs = 2000;

    private static IReadOnlyList<MentionPerson> _people = Array.Empty<MentionPerson>();
    private static ulong _lobby;
    private static long _logVersion = -1;
    private static long _at;

    /// <summary>For the autotest kit: these people instead of the lobby's (one computer has nobody else in its rooms).</summary>
    internal static IReadOnlyList<MentionPerson>? Pretended { get; set; }

    /// <summary>
    /// Who can be named in <paramref name="channel"/> (<see cref="MentionPeople.Of"/>: not me, nobody whose lines I don't see,
    /// and in the room tab nobody without the Lounge).
    /// </summary>
    public static IReadOnlyList<MentionPerson> In(ChatChannel channel)
    {
        if (Pretended is { } pretended) return pretended;
        long now = ChatSession.NowMs;
        if (channel.Lobby == _lobby && channel.Log.Version == _logVersion && now - _at < FreshMs) return _people;
        _lobby = channel.Lobby;
        _logVersion = channel.Log.Version;
        _at = now;
        return _people = MentionPeople.Of(ChatSteam.Members(channel.Lobby), ChatSteam.Me, ChatSession.HostOf(channel), channel.Kind == ChatChannelKind.Room, channel.Log.All,
            muted: id => ChatSession.IsMutedIn(channel, id), hasLounge: id => ChatSession.HasLounge(channel.Lobby, id), ChatSteam.IsFriend, LoungeDirectory.PlayerName);
    }

    /// <summary>A chat line may come from someone who doesn't know my new name yet: the ones I had since the game started call me too.</summary>
    private const int MyNamesKept = 4;

    private static readonly List<string> MyNames = new();

    private static IReadOnlyList<ChatPerson> _everyone = Array.Empty<ChatPerson>();
    private static ulong _everyoneIn;
    private static long _everyoneAt;

    /// <summary>My name now, kept for later. Asked a few times a second: a new one shows here at once, at the others' a moment later.</summary>
    public static void NoteMyName()
    {
        string name = LoungeDirectory.PlayerName(ChatSteam.Me);
        if (name.Length == 0 || MyNames.Count > 0 && MyNames[0] == name) return;
        MyNames.Remove(name);
        MyNames.Insert(0, name);
        if (MyNames.Count > MyNamesKept) MyNames.RemoveAt(MyNamesKept);
        _everyoneAt = 0;
    }

    /// <summary>
    /// Everyone in <paramref name="channel"/>, me too: whom a line can call. More than the list offers: a name is a name,
    /// also of someone who can't read it. An earlier name of mine is not mine any more when someone there has it now.
    /// </summary>
    public static IReadOnlyList<ChatPerson> Everyone(ChatChannel channel)
    {
        NoteMyName();
        long now = ChatSession.NowMs;
        ulong me = ChatSteam.Me;
        if (Pretended == null && channel.Lobby == _everyoneIn && _everyoneAt != 0 && now - _everyoneAt < 500) return _everyone;
        List<ChatPerson> people = Pretended is { } pretended
            ? pretended.Select(p => new ChatPerson(p.Name, p.Id)).ToList()
            : ChatSteam.Members(channel.Lobby).Where(id => id != me).Select(id => new ChatPerson(LoungeDirectory.PlayerName(id), id)).Where(p => p.Name.Length > 0).ToList();
        for (int i = 0; i < MyNames.Count; i++)
        {
            string name = MyNames[i];
            if (i == 0 || !people.Exists(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))) people.Add(new ChatPerson(name, me, Me: true));
        }
        (_everyoneIn, _everyoneAt) = (Pretended == null ? channel.Lobby : 0, now);
        return _everyone = people;
    }

    /// <summary>The name to call <paramref name="person"/> by in <paramref name="channel"/>; null = not one the list offers there.</summary>
    public static string? CallName(ChatChannel channel, ulong person) => person == 0 ? null : In(channel).FirstOrDefault(p => p.Id == person)?.Name;
}
