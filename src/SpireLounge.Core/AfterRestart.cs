using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SpireLounge.Core;

/// <summary>
/// Something for the next start after the Lounge closed the game (design doc §6.4-4). <see cref="Kind"/> says who
/// reads it ("join" = <see cref="PendingJoin"/>; #15 adds "reopen-room"); <see cref="Payload"/> is that reader's
/// own JSON. A note is read once, before <see cref="ExpiresUtc"/>.
/// </summary>
public sealed record AfterRestartNote(string Kind, string Payload, DateTimeOffset ExpiresUtc)
{
    public bool IsExpired(DateTimeOffset now) => now >= ExpiresUtc;
}

/// <summary>
/// The file the Lounge leaves behind when it closes the game (<c>mod_configs/SpireLounge/after_restart.json</c>). The
/// player starts the game again themselves (#155), usually from Steam, so nothing on the command line tells that start
/// apart: the record belongs to the next start, and each note in it expires.
/// </summary>
public sealed record RestartRecord
{
    public DateTimeOffset RequestedUtc { get; init; }
    public string Reason { get; init; } = "";
    public IReadOnlyList<AfterRestartNote> Notes { get; init; } = Array.Empty<AfterRestartNote>();
}

/// <summary>Pure rules for restart records.</summary>
public static class RestartRecords
{
    /// <summary>Steam's own argument when the player accepts an invite while the game is closed.</summary>
    public const string ConnectLobbyArg = "+connect_lobby";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static string Serialize(RestartRecord record) => JsonSerializer.Serialize(record, Json);

    /// <summary>Null for anything unreadable: a broken file must never block startup.</summary>
    public static RestartRecord? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            RestartRecord? r = JsonSerializer.Deserialize<RestartRecord>(text, Json);
            if (r == null || r.RequestedUtc == default) return null;
            return r with { Notes = (r.Notes ?? Array.Empty<AfterRestartNote>()).Where(n => n != null && !string.IsNullOrEmpty(n.Kind)).ToList() };
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// The notes this start follows. Expired ones go. With a Steam invite on the command line
    /// (<paramref name="invitedTo"/>) the player has chosen a room since: everything but a pending join to that same
    /// room goes (that one stays: it checks the mods first).
    /// </summary>
    public static RestartRecord AtStartup(RestartRecord record, ulong? invitedTo, DateTimeOffset now) => record with
    {
        Notes = record.Notes
            .Where(n => !n.IsExpired(now) && (invitedTo == null || PendingJoin.FromNote(n)?.LobbyId == invitedTo))
            .ToList(),
    };

    /// <summary>
    /// Removes and returns the first live note of <paramref name="kind"/>. Expired notes of any kind are dropped
    /// from the returned record too.
    /// </summary>
    public static (AfterRestartNote? Note, RestartRecord Remaining) Take(RestartRecord record, string kind, DateTimeOffset now)
    {
        var live = record.Notes.Where(n => !n.IsExpired(now)).ToList();
        int i = live.FindIndex(n => n.Kind == kind);
        AfterRestartNote? note = null;
        if (i >= 0)
        {
            note = live[i];
            live.RemoveAt(i);
        }
        return (note, record with { Notes = live });
    }

    /// <summary>The lobby of a Steam invite the game was started with (<c>+connect_lobby &lt;id&gt;</c>), or null.</summary>
    public static ulong? InvitedTo(IReadOnlyList<string> args)
    {
        for (int i = 0; i < args.Count - 1; i++)
        {
            if (args[i] != ConnectLobbyArg) continue;
            return ulong.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out ulong id) && id != 0 ? id : null;
        }
        return null;
    }
}
