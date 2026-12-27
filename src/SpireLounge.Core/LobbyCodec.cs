using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SpireLounge.Core;

/// <summary>
/// Converts between a host's <see cref="HostSnapshot"/> and Steam lobby key/value data (design doc §5).
/// Encoding is deterministic so the host can write only the keys that changed.
/// Decoding never throws: anything malformed is dropped or makes the room unjoinable, never crashes the list.
/// </summary>
public static class LobbyCodec
{
    private const char ModFieldSeparator = '|';
    private const char ModEntrySeparator = ';';
    private const char ListSeparator = ',';

    // ───────────────────────────── encode ─────────────────────────────

    public static Dictionary<string, string> Encode(HostSnapshot s)
    {
        var data = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [LobbyKeys.Protocol] = Int(LobbyKeys.ProtocolVersion),
            [LobbyKeys.Listed] = s.Listed ? "1" : "0",
            [LobbyKeys.GameVersion] = s.GameVersion,
            [LobbyKeys.Branch] = TextSanitizer.CleanText(s.Branch, 32),
            [LobbyKeys.Title] = TextSanitizer.CleanText(s.Title, LobbyLimits.TitleMaxChars),
            [LobbyKeys.HostId] = s.HostSteamId.ToString(CultureInfo.InvariantCulture),
            [LobbyKeys.HostName] = TextSanitizer.CleanText(s.HostName, LobbyLimits.HostNameMaxChars),
            [LobbyKeys.GameMode] = ModeCode(s.Mode),
            [LobbyKeys.Ascension] = Int(Math.Clamp(s.Ascension, 0, 99)),
            [LobbyKeys.Stage] = s.Stage == RoomStage.Loaded ? "loaded" : "lobby",
            [LobbyKeys.Members] = Int(Math.Clamp(s.Members, 0, 99)),
            [LobbyKeys.MaxMembers] = Int(Math.Clamp(s.MaxMembers, 1, 99)),
            [LobbyKeys.Characters] = string.Join(ListSeparator,
                s.Characters.Where(TextSanitizer.IsValidCharacterId).Take(LobbyLimits.MaxCharacters)),
            [LobbyKeys.DbHash] = s.DbHash.ToString("x8", CultureInfo.InvariantCulture),
            [LobbyKeys.ModHash] = ComputeModHash(s.Mods, s.DbHash),
            [LobbyKeys.Heartbeat] = s.HeartbeatUnix.ToString(CultureInfo.InvariantCulture),
            [LobbyKeys.RandomMatch] = s.RandomMatch ? "1" : "0",
            [LobbyKeys.AllowLowerUnlock] = s.AllowLowerUnlock ? "1" : "0",
            [LobbyKeys.RoomChat] = Chat.RoomChat.Wire(s.RoomChat), // #151
        };

        if (RoomCode.IsCanonical(s.Code)) data[LobbyKeys.Code] = s.Code!;
        if (s.Mode == RoomGameMode.Custom && s.CustomMode is RoomGameMode.Blitz or RoomGameMode.Dread) data[LobbyKeys.CustomMode] = ModeCode(s.CustomMode.Value); // #124
        if (EncodeMemberUnlocks(s.MemberUnlocks) is { } unlocks) data[LobbyKeys.MemberUnlocks] = unlocks;
        if (MemberLanguages.Encode(s.MemberLanguages) is { } languages) data[LobbyKeys.MemberLanguages] = languages;
        if (MemberCountries.Encode(s.MemberCountries) is { } countries) data[LobbyKeys.MemberCountries] = countries;
        if (KickMarks.Encode(s.LobbyId, s.Kicked) is { } kicked) data[LobbyKeys.Kicked] = kicked;
        if (s.ChatLobby != 0) data[LobbyKeys.ChatLobby] = s.ChatLobby.ToString(CultureInfo.InvariantCulture); // #66 B
        if (s.NextSeat is { } seat && seat >= 0 && seat < MaxSeatValue) data[LobbyKeys.NextSeat] = Int(seat);

        if (!string.IsNullOrEmpty(s.PingLocation) && Encoding.UTF8.GetByteCount(s.PingLocation) <= LobbyLimits.PingLocationMaxBytes)
        {
            data[LobbyKeys.PingLocation] = s.PingLocation;
        }

        (List<string> chunks, bool truncated) = EncodeMods(s.Mods);
        data[LobbyKeys.ModChunkCount] = Int(chunks.Count);
        for (int i = 0; i < chunks.Count; i++) data[LobbyKeys.ModChunk(i)] = chunks[i];
        data[LobbyKeys.ModsTruncated] = truncated ? "1" : "0";
        return data;
    }

    /// <summary>
    /// Packs mods into chunks: every gameplay mod first (load order), then other mods while the budget lasts.
    /// <c>truncated</c> is true when a gameplay mod is missing from the list (too long or not encodable);
    /// readers then fall back to comparing <see cref="LobbyKeys.ModHash"/> only.
    /// </summary>
    internal static (List<string> chunks, bool truncated) EncodeMods(IReadOnlyList<ModEntry> mods)
    {
        var chunks = new List<string>();
        var current = new StringBuilder();
        int total = 0;
        bool truncated = false;

        bool TryAdd(string entry)
        {
            int bytes = Encoding.UTF8.GetByteCount(entry);
            int sep = current.Length > 0 ? 1 : 0;
            if (total + bytes + sep > LobbyLimits.ModListMaxBytes) return false;
            if (current.Length + sep + bytes > LobbyLimits.ModChunkMaxBytes)
            {
                if (chunks.Count + 1 >= LobbyKeys.MaxModChunks) return false;
                chunks.Add(current.ToString());
                current.Clear();
                sep = 0;
            }
            if (sep == 1) current.Append(ModEntrySeparator);
            current.Append(entry);
            total += bytes + sep;
            return true;
        }

        foreach (ModEntry m in mods.Where(m => m.AffectsGameplay))
        {
            string? entry = EncodeMod(m);
            if (entry == null || !TryAdd(entry))
            {
                truncated = true;
                break;
            }
        }
        if (!truncated)
        {
            foreach (ModEntry m in mods.Where(m => !m.AffectsGameplay))
            {
                string? entry = EncodeMod(m);
                if (entry == null) continue;
                if (!TryAdd(entry)) break; // other mods never block joining, so just stop listing them
            }
        }
        if (current.Length > 0) chunks.Add(current.ToString());
        return (chunks, truncated);
    }

    private static string? EncodeMod(ModEntry m)
    {
        if (!TextSanitizer.IsValidModId(m.Id) || !TextSanitizer.IsValidModVersion(m.Version)) return null;
        string ws = m.WorkshopId?.ToString(CultureInfo.InvariantCulture) ?? "";
        return string.Join(ModFieldSeparator, m.Id, m.Version, ws, m.AffectsGameplay ? "g" : "o");
    }

    /// <summary>
    /// Hash of the gameplay mod set plus the model database hash. Two players with the same value pass the
    /// handshake's mod and content checks (the game compares the gameplay mods as a set, design doc §4.3).
    /// FNV-1a, because string.GetHashCode is randomized per process.
    /// </summary>
    public static string ComputeModHash(IEnumerable<ModEntry> mods, uint dbHash)
    {
        IEnumerable<string> keys = mods.Where(m => m.AffectsGameplay).Select(m => m.Key).OrderBy(k => k, StringComparer.Ordinal);
        string text = string.Join("\n", keys) + "\n#" + dbHash.ToString("x8", CultureInfo.InvariantCulture);
        uint h = 2166136261;
        foreach (byte b in Encoding.UTF8.GetBytes(text))
        {
            h ^= b;
            h *= 16777619;
        }
        return h.ToString("x8", CultureInfo.InvariantCulture);
    }

    // ───────────────────────────── decode ─────────────────────────────

    /// <summary>
    /// Reads a room. Returns null when the lobby is not a usable Lounge room at all
    /// (no protocol, protocol 0 probes from M0), or when it is not listed and <paramref name="requireListed"/> is set.
    /// The room list requires "listed"; a code search does not, since code-only rooms are unlisted by design.
    /// </summary>
    public static RoomInfo? Decode(ulong lobbyId, IReadOnlyDictionary<string, string> data, bool requireListed = true)
    {
        string Get(string key) => data.TryGetValue(key, out string? v) ? v ?? "" : "";

        if (!TryInt(Get(LobbyKeys.Protocol), out int protocol) || protocol < 1) return null;
        bool listed = Get(LobbyKeys.Listed) == "1";
        if (requireListed && !listed) return null;
        string code = Get(LobbyKeys.Code);

        string title = TextSanitizer.CleanText(Get(LobbyKeys.Title), LobbyLimits.TitleMaxChars);
        string hostName = TextSanitizer.CleanText(Get(LobbyKeys.HostName), LobbyLimits.HostNameMaxChars);
        ulong.TryParse(Get(LobbyKeys.HostId), NumberStyles.None, CultureInfo.InvariantCulture, out ulong hostId);
        int members = TryInt(Get(LobbyKeys.Members), out int n) ? Math.Clamp(n, 0, 99) : 0;
        int max = TryInt(Get(LobbyKeys.MaxMembers), out int mx) ? Math.Clamp(mx, 1, 99) : 4;
        long.TryParse(Get(LobbyKeys.Heartbeat), NumberStyles.None, CultureInfo.InvariantCulture, out long hb);

        var room = new RoomInfo
        {
            LobbyId = lobbyId,
            Protocol = protocol,
            Title = title,
            HostSteamId = hostId,
            HostName = hostName,
            Listed = listed,
            Code = RoomCode.IsCanonical(code) ? code : "",
            Members = members,
            MaxMembers = max,
            HeartbeatUnix = hb,
        };
        if (protocol > LobbyKeys.ProtocolVersion) return room; // newer format: show, but don't interpret the rest

        string gv = Get(LobbyKeys.GameVersion);
        string ping = Get(LobbyKeys.PingLocation);
        (List<ModEntry> mods, bool complete) = DecodeMods(data, Get(LobbyKeys.ModChunkCount));

        return room with
        {
            GameVersion = TextSanitizer.IsValidGameVersion(gv) ? gv : "",
            Branch = GameBranches.Parse(Get(LobbyKeys.Branch)),
            Mode = ParseMode(Get(LobbyKeys.GameMode)),
            CustomMode = Get(LobbyKeys.GameMode) == "custom" && ParseMode(Get(LobbyKeys.CustomMode)) is RoomGameMode.Blitz or RoomGameMode.Dread
                ? ParseMode(Get(LobbyKeys.CustomMode))
                : null,
            Ascension = TryInt(Get(LobbyKeys.Ascension), out int asc) ? Math.Clamp(asc, 0, 99) : 0,
            Stage = Get(LobbyKeys.Stage) == "loaded" ? RoomStage.Loaded : RoomStage.Lobby,
            Characters = Get(LobbyKeys.Characters)
                .Split(ListSeparator, StringSplitOptions.RemoveEmptyEntries)
                .Where(TextSanitizer.IsValidCharacterId)
                .Take(LobbyLimits.MaxCharacters)
                .ToArray(),
            PingLocation = ping.Length > 0 && ping.Length <= LobbyLimits.PingLocationMaxBytes ? ping : null,
            DbHash = uint.TryParse(Get(LobbyKeys.DbHash), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint db) ? db : null,
            ModHash = IsHex8(Get(LobbyKeys.ModHash)) ? Get(LobbyKeys.ModHash) : "",
            Mods = mods,
            ModListComplete = complete && Get(LobbyKeys.ModsTruncated) != "1",
            CharacterRule = CharacterRuleCodec.Decode(Get(LobbyKeys.CharacterRule)),
            NextSeat = TryInt(Get(LobbyKeys.NextSeat), out int seat) && seat >= 0 && seat < MaxSeatValue ? seat : null,
            AllowsRandomMatch = Get(LobbyKeys.RandomMatch) != "0",
            AllowsLowerUnlock = Get(LobbyKeys.AllowLowerUnlock) == "1",
            MemberUnlocks = DecodeMemberUnlocks(Get(LobbyKeys.MemberUnlocks), max),
            MemberLanguages = MemberLanguages.Decode(Get(LobbyKeys.MemberLanguages), max),
            MemberCountries = MemberCountries.Decode(Get(LobbyKeys.MemberCountries), max),
            KickedMarks = KickMarks.Decode(Get(LobbyKeys.Kicked)),
            ChatLobby = ParseLobbyId(Get(LobbyKeys.ChatLobby)),
            RoomChat = Chat.RoomChat.Read(Get(LobbyKeys.RoomChat)), // #151: no key = on
        };
    }

    /// <summary>
    /// <c>sl.pa</c> (#58): "id:asc" per player in seat order. Entries with a zero or malformed id are left out, the
    /// unlock is kept within 0–10; null when nobody is left (no key).
    /// </summary>
    public static string? EncodeMemberUnlocks(IReadOnlyList<MemberUnlock>? members)
    {
        if (members == null) return null;
        List<string> parts = members
            .Where(m => m.SteamId != 0)
            .Take(LobbyLimits.MaxMemberUnlocks)
            .Select(m => m.SteamId.ToString(CultureInfo.InvariantCulture) + ":" + Int(Math.Clamp(m.MaxAscension, 0, RoomMatch.MaxAscension)))
            .ToList();
        return parts.Count == 0 ? null : string.Join(ListSeparator, parts);
    }

    /// <summary>
    /// Reads <c>sl.pa</c> without trusting it (design doc §7.1): a malformed entry, a zero id, an id seen before or an
    /// unlock outside 0–10 is dropped, and no more entries than the room's max players are taken.
    /// </summary>
    public static IReadOnlyList<MemberUnlock> DecodeMemberUnlocks(string text, int maxMembers)
    {
        var list = new List<MemberUnlock>();
        if (string.IsNullOrEmpty(text) || text.Length > 1024) return list;
        int cap = Math.Clamp(maxMembers, 1, LobbyLimits.MaxMemberUnlocks);
        var seen = new HashSet<ulong>();
        foreach (string entry in text.Split(ListSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            if (list.Count >= cap) break;
            string[] f = entry.Split(':');
            if (f.Length != 2) continue;
            if (!ulong.TryParse(f[0], NumberStyles.None, CultureInfo.InvariantCulture, out ulong id) || id == 0) continue;
            if (!int.TryParse(f[1], NumberStyles.None, CultureInfo.InvariantCulture, out int asc) || asc > RoomMatch.MaxAscension) continue;
            if (!seen.Add(id)) continue;
            list.Add(new MemberUnlock(id, asc));
        }
        return list;
    }

    /// <summary>Seats a reader believes (slotId; the base game has 4, mods may add a few).</summary>
    private const int MaxSeatValue = 16;

    private static (List<ModEntry> mods, bool complete) DecodeMods(IReadOnlyDictionary<string, string> data, string countText)
    {
        var mods = new List<ModEntry>();
        if (!TryInt(countText, out int count) || count < 0 || count > LobbyKeys.MaxModChunks) return (mods, false);

        bool complete = true;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < count; i++)
        {
            if (!data.TryGetValue(LobbyKeys.ModChunk(i), out string? chunk) || chunk == null)
            {
                complete = false;
                continue;
            }
            foreach (string entry in chunk.Split(ModEntrySeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                ModEntry? m = DecodeMod(entry);
                if (m == null)
                {
                    complete = false;
                    continue;
                }
                if (seen.Add(m.Id)) mods.Add(m);
            }
        }
        return (mods, complete);
    }

    private static ModEntry? DecodeMod(string entry)
    {
        string[] f = entry.Split(ModFieldSeparator);
        if (f.Length < 4) return null;
        if (!TextSanitizer.IsValidModId(f[0]) || !TextSanitizer.IsValidModVersion(f[1])) return null;
        ulong? ws = null;
        if (f[2].Length > 0)
        {
            if (!ulong.TryParse(f[2], NumberStyles.None, CultureInfo.InvariantCulture, out ulong id)) return null;
            ws = id;
        }
        bool gameplay = f[3] switch
        {
            "g" => true,
            "o" => false,
            _ => true, // unknown flag: be conservative, a gameplay mismatch blocks joining
        };
        return new ModEntry(f[0], f[1], ws, gameplay);
    }

    // ───────────────────────────── helpers ─────────────────────────────

    public static string ModeCode(RoomGameMode mode) => mode switch
    {
        RoomGameMode.Daily => "daily",
        RoomGameMode.Custom => "custom",
        RoomGameMode.Blitz => "blitz",
        RoomGameMode.Dread => "dread",
        _ => "standard",
    };

    public static RoomGameMode ParseMode(string code) => code switch
    {
        "standard" => RoomGameMode.Standard,
        "daily" => RoomGameMode.Daily,
        "custom" => RoomGameMode.Custom,
        "blitz" => RoomGameMode.Blitz,
        "dread" => RoomGameMode.Dread,
        _ => RoomGameMode.Unknown,
    };

    private static string Int(int v) => v.ToString(CultureInfo.InvariantCulture);

    /// <summary>A Steam lobby id written as decimal digits (at most 20); 0 when missing or malformed.</summary>
    public static ulong ParseLobbyId(string? s) =>
        !string.IsNullOrEmpty(s) && s.Length <= 20 && s.All(c => c is >= '0' and <= '9') &&
        ulong.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id) ? id : 0;

    private static bool TryInt(string s, out int v) =>
        int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v);

    internal static bool IsHex8(string s) =>
        s.Length == 8 && s.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}
