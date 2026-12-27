using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SpireLounge.Core;

/// <summary>
/// "Open the room again after the restart" (issue #15): what the host had when they pressed [Apply and Quit] in
/// the hosting settings. It travels as an after-restart note (kind <see cref="RoomReopens.Kind"/>) and is used
/// once, at the next start to host again through the game's own flow with the same room code, then set the same visibility and
/// room name, and (0.8.0, #30) the character rule. (#49) The ascension the host set travels too: the game would open the
/// lobby at the last multiplayer ascension anyway, but the note says it outright (a daily room has none: the day sets it).
/// (#58) So does "take lower ascension unlocks" (a note from an older Lounge has none: off).
/// (#72) So do the players the host sent away from the room (#65): for the players it is the same room, so they stay out
/// (Steam ids as strings; read back through <see cref="BlockList.Parse"/>, at most <see cref="KickList.Max"/>).
/// (#151) So does the room chat switch (a note from an older Lounge has none: off, like any new room).
/// (#205) So does whether the next [Host a Room] starts like this room (<see cref="LastRoom"/>): it is the same room.
/// </summary>
public sealed record RoomReopen(RoomGameMode Mode, RoomVisibility Visibility, string Title, string? Code = null, CharacterRule? Rule = null, bool RandomMatch = true, int? Ascension = null, bool AllowLowerUnlock = false, IReadOnlyList<string>? Kicked = null,
    bool RoomChat = Chat.RoomChat.NewRoom, bool Remember = false);

public static class RoomReopens
{
    /// <summary>The after-restart note kind (#13's <c>AfterRestartNote.Kind</c>).</summary>
    public const string Kind = "reopen-room";

    /// <summary>How long the note stays good. The player starts the game by hand (#155) and the room opens without a
    /// question, so a start much later must not surprise them with a room they no longer expect.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    /// <summary>Also how the settings file holds the last room (<see cref="LastRooms"/>, #205).</summary>
    internal static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>
    /// Whether a room in this state can be reopened after a restart. Only new-run lobbies with a known mode:
    /// a lobby that continues a saved run never changes mods from the hosting settings (it could break the save),
    /// so it is never restarted from there.
    /// </summary>
    public static bool CanReopen(RoomGameMode mode, RoomStage stage) =>
        stage == RoomStage.Lobby && mode is RoomGameMode.Standard or RoomGameMode.Daily or RoomGameMode.Custom or RoomGameMode.Blitz or RoomGameMode.Dread;

    public static string Serialize(RoomReopen reopen) => JsonSerializer.Serialize(reopen, Json);

    /// <summary>Null for anything unreadable or out of range: a broken note must never open a room.</summary>
    public static RoomReopen? Parse(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload)) return null;
        try
        {
            RoomReopen? r = JsonSerializer.Deserialize<RoomReopen>(payload, Json);
            if (r == null) return null;
            if (!CanReopen(r.Mode, RoomStage.Lobby)) return null;
            if (!Enum.IsDefined(r.Visibility)) return null;
            return r with
            {
                Title = TextSanitizer.CleanText(r.Title ?? "", LobbyLimits.TitleMaxChars),
                Code = RoomCode.Normalize(r.Code),
                Rule = SafeRule(r.Rule),
                Ascension = HostAscensions.Source(r.Mode, RoomStage.Lobby) == AscensionSource.Host ? HostAscensions.Bounded(r.Ascension) : null,
                Kicked = r.Kicked == null ? null : BlockList.Format(RoomSetups.CleanKicked(BlockList.Parse(r.Kicked))),
            };
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// The character rule (#30), bounded. The lobby normalizes it against its own characters when it applies it
    /// (<see cref="CharacterRules.Normalize"/>). A rule with something odd in it reopens the room without a rule.
    /// </summary>
    internal static CharacterRule? SafeRule(CharacterRule? rule)
    {
        if (rule == null || !Enum.IsDefined(rule.Kind)) return null;
        if ((rule.Seats?.Count ?? 0) > CharacterRules.MaxSeats || (rule.Banned?.Count ?? 0) > 32) return null;
        return rule with { Seats = rule.Seats ?? Array.Empty<string?>(), Banned = rule.Banned ?? Array.Empty<string>() };
    }
}
