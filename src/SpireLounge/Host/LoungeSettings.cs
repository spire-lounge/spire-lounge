using System;
using System.IO;
using System.Text.Json;
using Godot;

namespace SpireLounge.Host;

/// <summary>
/// The few choices the Lounge remembers, in the game's mod config folder
/// (%APPDATA%\SlayTheSpire2\mod_configs\SpireLounge\settings.json). Never uploaded anywhere.
/// </summary>
internal sealed class LoungeSettings
{
    public string? LastTitle { get; set; }

    /// <summary>
    /// The last room opened from [Host a Room] (#205); null = none yet. Raw JSON, so a value this build can't read costs
    /// this setting only, not the whole file. See <see cref="SpireLounge.Core.LastRooms"/> and <see cref="LastRoomStore"/>.
    /// </summary>
    public JsonElement? LastRoom { get; set; }

    /// <summary>The Lounge list's "Friends' rooms only" tickbox, as the player last left it.</summary>
    public bool FriendsRoomsOnly { get; set; }

    /// <summary>Streamer mode (#132): room codes are drawn as ●●●●●● and given out only with [Copy]. Off by default.</summary>
    public bool StreamerMode { get; set; }

    /// <summary>[Quick Join]'s conditions as last used (#25); null = none yet (any room). Normalized when read.</summary>
    public SpireLounge.Core.MatchConditions? QuickJoin { get; set; }

    /// <summary>
    /// The list's [Filter] as last left (#107); null = none. Normalized when read (<see cref="SpireLounge.Core.RoomFilters.Normalize"/>).
    /// Apart from <see cref="QuickJoin"/> on purpose; both hold a <see cref="SpireLounge.Core.MatchConditions"/>, so one
    /// setting can stand for both if the two should become one. The search box is not saved (the game session only).
    /// </summary>
    public SpireLounge.Core.RoomFilter? ListFilter { get; set; }

    /// <summary>#199: a soft sound when a room opens that the player waits for. The wait itself is never saved.</summary>
    public bool WaitSound { get; set; } = true;

    /// <summary>What to do with mods matched for a room once the player leaves it: ask, always go back, or keep.</summary>
    public SpireLounge.Core.RevertPolicy ReturnPolicy { get; set; } = SpireLounge.Core.RevertPolicy.Ask;

    /// <summary>People blocked "always" (#64): Steam id (string), when, where; newest first. See <see cref="BlockListStore"/>.</summary>
    public System.Collections.Generic.List<SpireLounge.Core.BlockRecord>? BlockedPeople { get; set; }

    /// <summary>#26's hidden hosts (before 0.24.0, Steam ids): read once into <see cref="BlockedPeople"/>, then dropped (null is not written).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public System.Collections.Generic.List<string>? HiddenHosts { get; set; }

    /// <summary>Chat options (#64). Normalized when read (<see cref="SpireLounge.Core.Chat.ChatSettings.Normalized"/>).</summary>
    public SpireLounge.Core.Chat.ChatSettings? Chat { get; set; }

    /// <summary>The chat's last used emoji (#215), newest first. Not a chat option: [Defaults] leaves them. Raw JSON like <see cref="LastRoom"/>: see <see cref="SpireLounge.Core.Chat.ChatEmojis.Read"/>.</summary>
    public JsonElement? RecentEmoji { get; set; }

    /// <summary>Main language and country shown next to this player's name (#77). Normalized when read.</summary>
    public SpireLounge.Core.ProfileSettings? Profile { get; set; }

    /// <summary>
    /// The language and country last seen for people in the recent and blocked lists (#77), so those panels can show
    /// them: Steam id (string), language, country. See <see cref="PeopleTagStore"/>.
    /// </summary>
    public System.Collections.Generic.List<SpireLounge.Core.PersonTagRecord>? PeopleTags { get; set; }

    /// <summary>People this player played runs with (#27): Steam id (string), last run (Unix), runs. See <see cref="RecentPlayerStore"/>.</summary>
    public System.Collections.Generic.List<SpireLounge.Core.RecentPlayerRecord>? RecentPlayers { get; set; }

    private static LoungeSettings? _current;

    private static string FilePath => Path.Combine(OS.GetUserDataDir(), "mod_configs", "SpireLounge", "settings.json");

    public static LoungeSettings Current => _current ??= Load();

    private static LoungeSettings Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<LoungeSettings>(File.ReadAllText(FilePath)) ?? new LoungeSettings();
        }
        catch (Exception e)
        {
            LoungeLog.Warn("could not read settings, using defaults: " + e.Message);
        }
        return new LoungeSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e)
        {
            LoungeLog.Warn("could not save settings: " + e.Message);
        }
    }
}
