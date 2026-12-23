using System;
using System.Globalization;
using System.Text.Json;

namespace SpireLounge.Core;

/// <summary>
/// "Ask about this room at the next start" (design doc §6.4-4·5, #155): the lobby, its title as the player saw it, until
/// when it is worth asking, and the room's <c>sl.mh</c> the next start should match. The Lounge only records, reads and
/// expires it; checking the loaded mods and the room, asking and joining is the reader's job (#14, <c>Sync/SyncResume</c>).
/// <para>The mod build adds <c>PendingJoin.Take()</c> (Game/AfterRestartStore.cs): read once on the next launch.</para>
/// </summary>
public sealed partial record PendingJoin(ulong LobbyId, DateTimeOffset ExpiresUtc, string ExpectedModHash, string Title = "")
{
    public const string Kind = "join";

    /// <summary>
    /// Long enough for a player who starts the game by hand, perhaps not at once; the question at the start (#155) and the
    /// room check before it keep an old note harmless.
    /// </summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);

    /// <param name="title">What the Lounge showed as the room's title. Written by another player: cleaned like the list's.</param>
    public static PendingJoin Create(ulong lobbyId, string expectedModHash, string title, DateTimeOffset now) =>
        new(lobbyId, now + Lifetime, expectedModHash ?? "", CleanTitle(title));

    public bool IsExpired(DateTimeOffset now) => now >= ExpiresUtc;

    public AfterRestartNote ToNote() =>
        new(Kind, JsonSerializer.Serialize(new Payload(LobbyId.ToString(CultureInfo.InvariantCulture), ExpectedModHash, Title)), ExpiresUtc);

    /// <summary>Null when the note is not a join note or is unreadable.</summary>
    public static PendingJoin? FromNote(AfterRestartNote? note)
    {
        if (note == null || note.Kind != Kind) return null;
        try
        {
            Payload? p = JsonSerializer.Deserialize<Payload>(note.Payload);
            if (p == null || !ulong.TryParse(p.Lobby, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id) || id == 0) return null;
            return new PendingJoin(id, note.ExpiresUtc, p.ModHash ?? "", CleanTitle(p.Title));
        }
        catch (Exception)
        {
            return null;
        }
    }

    // Cleaned on the way in and again on the way out: the file can be edited by hand.
    private static string CleanTitle(string? title) => TextSanitizer.CleanText(title, LobbyLimits.TitleMaxChars);

    // The lobby id is a string so JSON readers that use doubles can't round it.
    private sealed record Payload(string Lobby, string? ModHash, string? Title);
}
