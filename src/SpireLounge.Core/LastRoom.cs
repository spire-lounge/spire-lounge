using System;
using System.Linq;
using System.Text.Json;

namespace SpireLounge.Core;

/// <summary>
/// The last room opened from [Host a Room] (#205), as the next [Host a Room] starts: who can join, the character rule,
/// "take lower unlocks", Quick Join and the room chat. Changes the host made later in that room's hosting settings count
/// too. The room's name and ascension are remembered on their own (the settings' <c>LastTitle</c>, the game's last
/// multiplayer ascension). Nothing about people, and no room code.
/// Rooms opened from the game's own menu, from quick-join conditions, or to continue a saved run are not remembered.
/// </summary>
public sealed record LastRoom(RoomVisibility Visibility, CharacterRule Rule, bool AllowLowerUnlock, bool RandomMatch, bool RoomChat)
{
    /// <summary>What [Host a Room] starts with when no room is remembered, and after [Reset].</summary>
    public static LastRoom Default { get; } = new(RoomVisibility.Lounge, CharacterRule.Free, AllowLowerUnlock: false, RandomMatch: true, RoomChat: Chat.RoomChat.NewRoom);
}

/// <summary><see cref="LastRoom"/> in the settings file and back, and what of it this game can use.</summary>
public static class LastRooms
{
    /// <summary>
    /// How the settings file holds it. The rule stays raw: one this build can't read (a kind a newer Lounge added) loses
    /// the rule only. A value missing in the file is the default room's.
    /// </summary>
    private sealed record Stored(
        RoomVisibility Visibility,
        JsonElement? Rule = null,
        bool AllowLowerUnlock = false,
        bool RandomMatch = true,
        bool RoomChat = Chat.RoomChat.NewRoom);

    /// <summary>The room a setup from [Host a Room] opens, as it is remembered.</summary>
    public static LastRoom Of(RoomSetup setup) =>
        new(setup.Visibility, setup.Rule ?? CharacterRule.Free, setup.AllowLowerUnlock, setup.RandomMatch, setup.RoomChat);

    /// <summary>
    /// Whether the lobby that took <paramref name="setup"/> is remembered: one from [Host a Room]
    /// (<see cref="RoomSetup.Remember"/>), or the same room reopened after a restart; never one that continues a saved run.
    /// </summary>
    public static bool Remembers(RoomSetup? setup, RoomStage stage) => setup is { Remember: true } && stage == RoomStage.Lobby;

    /// <summary>For the settings file. Enums as names, like the after-restart note (<see cref="RoomReopens"/>).</summary>
    public static JsonElement Write(LastRoom room) => JsonSerializer.SerializeToElement(
        new Stored(room.Visibility, room.Rule.IsFree ? null : JsonSerializer.SerializeToElement(room.Rule, RoomReopens.Json),
            room.AllowLowerUnlock, room.RandomMatch, room.RoomChat),
        RoomReopens.Json);

    /// <summary>
    /// What the settings file holds, or null when there is nothing, or something this build can't read: [Host a Room] then
    /// starts as the default room. Never an exception, so a bad value costs nothing else in the file. The rule is only
    /// bounded here; <see cref="Usable"/> fits it to the game's characters.
    /// </summary>
    public static LastRoom? Read(JsonElement? json)
    {
        if (json is not { ValueKind: JsonValueKind.Object } value) return null;
        try
        {
            // No "Visibility" would read as friends only, a value nobody chose.
            if (!value.TryGetProperty(nameof(Stored.Visibility), out _)) return null;
            if (value.Deserialize<Stored>(RoomReopens.Json) is not { } s || !Enum.IsDefined(s.Visibility)) return null;
            return new LastRoom(s.Visibility, ReadRule(s.Rule), s.AllowLowerUnlock, s.RandomMatch, s.RoomChat);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static CharacterRule ReadRule(JsonElement? json)
    {
        if (json is not { ValueKind: JsonValueKind.Object } value) return CharacterRule.Free;
        try
        {
            return RoomReopens.SafeRule(value.Deserialize<CharacterRule>(RoomReopens.Json)) ?? CharacterRule.Free;
        }
        catch (Exception)
        {
            return CharacterRule.Free;
        }
    }

    /// <summary>
    /// The room as [Host a Room] can show it now, so nothing is set that isn't on screen: the rule fitted to the
    /// characters (<see cref="UsableRule"/>), and "take lower unlocks" only while there is an ascension to keep (its
    /// tickbox is hidden otherwise).
    /// </summary>
    public static LastRoom Usable(LastRoom room, CharacterCatalog catalog, int ascensionTop) => room with
    {
        Rule = UsableRule(room.Rule, catalog),
        AllowLowerUnlock = room.AllowLowerUnlock && ascensionTop > 0,
    };

    /// <summary>
    /// The rule when it still says the same with the characters there are now (a mod with characters may be gone), else no
    /// rule at all. "One character" and "fixed seats" need every character they name; "banned" only loses the missing
    /// ones, which nobody can pick anyway. Locked characters stay: a rule may name them, as in [Host a Room] itself.
    /// </summary>
    public static CharacterRule UsableRule(CharacterRule rule, CharacterCatalog catalog)
    {
        CharacterRule clean = CharacterRules.Normalize(rule, catalog);
        bool same = rule.Kind switch
        {
            CharacterRuleKind.Single => clean.Kind == CharacterRuleKind.Single,
            CharacterRuleKind.Seats => rule.Seats.Count(s => s != null) == clean.Seats.Count(s => s != null),
            CharacterRuleKind.Banned => clean.Kind == CharacterRuleKind.Banned || !rule.Banned.Any(catalog.All.Contains),
            _ => true,
        };
        return same ? clean : CharacterRule.Free;
    }
}
