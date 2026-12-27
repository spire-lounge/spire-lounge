using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SpireLounge.Core;

/// <summary>The id and version a mod manifest declares (the game's <c>&lt;id&gt;.json</c>).</summary>
public sealed record ManifestInfo(string Id, string Version)
{
    /// <summary>
    /// Reads "id" and "version" from a manifest file's text. Anything else (no id, not JSON, not an object) is not a
    /// manifest, like the game's own reader treats it. A manifest without a version reads as "".
    /// </summary>
    public static ManifestInfo? Parse(string json)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
                MaxDepth = 16,
            });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            if (!doc.RootElement.TryGetProperty("id", out JsonElement id) || id.ValueKind != JsonValueKind.String) return null;
            string idText = id.GetString() ?? "";
            if (idText.Length == 0) return null;
            string version = doc.RootElement.TryGetProperty("version", out JsonElement v) && v.ValueKind == JsonValueKind.String
                ? v.GetString() ?? ""
                : "";
            return new ManifestInfo(idText, version);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// The mod settings as they were before matching (design doc §6.4-1), kept in
/// <c>mod_configs/SpireLounge/profiles/before-&lt;time&gt;.json</c> so the player can go back.
/// </summary>
public sealed record ModSettingsSnapshot
{
    public required DateTime CreatedUtc { get; init; }

    /// <summary>The room that was matched (for the log and the "go back" prompt).</summary>
    public ulong LobbyId { get; init; }

    /// <summary>Every mod settings line, in the game's order.</summary>
    public required IReadOnlyList<ModSettingChange> Entries { get; init; }

    public string FileName => "before-" + CreatedUtc.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + ".json";

    public string ToJson() => JsonSerializer.Serialize(this, SyncJson.Options);

    public static ModSettingsSnapshot? FromJson(string json)
    {
        try
        {
            ModSettingsSnapshot? s = JsonSerializer.Deserialize<ModSettingsSnapshot>(json, SyncJson.Options);
            return s is { Entries: not null } && s.Entries.All(e => !string.IsNullOrEmpty(e.Id)) ? s : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>Where a match-and-join is, across the restart.</summary>
public enum SyncSessionState
{
    /// <summary>Settings written, the game closes; the player starts it again to join the room.</summary>
    Restarting = 0,

    /// <summary>Restarted with the room's mods. When the player leaves the room, offer to go back.</summary>
    Matched,
}

/// <summary>
/// The Lounge's own record of a match (<c>mod_configs/SpireLounge/sync-session.json</c>): which snapshot to go
/// back to and where the flow is. Separate from the game's "pending join", which only lives across one restart.
/// </summary>
public sealed record SyncSession
{
    public required SyncSessionState State { get; init; }
    public required ulong LobbyId { get; init; }
    public required string SnapshotFile { get; init; }
    public required DateTime StartedUtc { get; init; }

    /// <summary>The room's mod hash; while the loaded mods still give this hash, the matched setup is in effect.</summary>
    public string ExpectedModHash { get; init; } = "";

    public string ToJson() => JsonSerializer.Serialize(this, SyncJson.Options);

    public static SyncSession? FromJson(string json)
    {
        try
        {
            SyncSession? s = JsonSerializer.Deserialize<SyncSession>(json, SyncJson.Options);
            return s is { SnapshotFile.Length: > 0 } ? s : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>What to do with a matched setup when the player leaves the room (a Lounge setting).</summary>
public enum RevertPolicy
{
    /// <summary>Ask every time: "Go back to your own mods?"</summary>
    Ask = 0,

    /// <summary>Always go back (restore the snapshot and restart).</summary>
    Always,

    /// <summary>Always keep the matched mods.</summary>
    Never,
}

/// <summary>What the Lounge does on the main menu or in the Lounge, depending on the sync session.</summary>
public enum RevertStep
{
    /// <summary>No matched setup, or the player is still on the way into the room.</summary>
    Nothing = 0,

    /// <summary>Ask whether to go back.</summary>
    Ask,

    /// <summary>Go back without asking (the player chose "always").</summary>
    Revert,

    /// <summary>Keep the matched mods and forget the session (the player chose "never").</summary>
    Forget,

    /// <summary>
    /// The game restarted but the joining never finished (crash, closed early, or the restart took too long):
    /// offer to go back (design doc §7.4), whatever the policy.
    /// </summary>
    AskAfterFailedJoin,
}

/// <summary>Decides the "go back to your own mods" prompt (design doc §6.4-6, §7.4). Pure.</summary>
public static class RevertPrompt
{
    /// <param name="inRoom">The player is in a lobby or a run right now.</param>
    /// <param name="joinRunning">The post-restart join is still going on, or the Lounge opens to join a room (#199).</param>
    public static RevertStep Decide(SyncSession? session, RevertPolicy policy, bool inRoom, bool joinRunning)
    {
        if (session == null || inRoom || joinRunning) return RevertStep.Nothing;
        if (session.State == SyncSessionState.Restarting) return RevertStep.AskAfterFailedJoin;
        return policy switch
        {
            RevertPolicy.Always => RevertStep.Revert,
            RevertPolicy.Never => RevertStep.Forget,
            _ => RevertStep.Ask,
        };
    }
}

internal static class SyncJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };
}
