using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using SpireLounge.Core.Chat;

namespace SpireLounge.Core;

/// <summary>
/// What a waiting player's Lounge tells the other waiting players' Lounges (#199), as member data of the waiting lobby
/// (<see cref="LobbyKeys.MemberWait"/>): enough to say whether a room would interest them, and no name.
/// </summary>
/// <param name="GameVersion">Only players on the same version can meet.</param>
/// <param name="Conditions">What they wait for.</param>
/// <param name="Unlocked">The highest multiplayer ascension they have unlocked: a higher room is locked for them.</param>
/// <param name="ModHash">Their gameplay mods and content (<see cref="LobbyCodec.ComputeModHash"/>).</param>
public sealed record WaitAd(string GameVersion, MatchConditions Conditions, int Unlocked, string ModHash)
{
    /// <summary>What this player's wait would be told of: from the empty list, a room that needs Match Mods too (<see cref="WaitRequest"/>).</summary>
    public static WaitAd Of(WaitRequest request, string gameVersion, int unlocked, string modHash) =>
        new(gameVersion, request.FromList ? request.Conditions with { IncludeModSync = true } : request.Conditions, unlocked, modHash);
}

/// <summary>
/// <c>sl.w</c> = <c>1|version|modes|min-max|unlocked|rule|characters|languages|mods|hash</c>; lists are joined with ".",
/// and an empty field means "any". "1" is the format version; a later build may add fields at the end. Example:
/// <c>1|v0.115.0|standard.daily|2-10|10|only|IRONCLAD.SILENT|kor.eng|m|a1b2c3d4</c>.
/// <para>Written by strangers, so a value that can't be read as a whole is no value: a narrowing this build doesn't know
/// must never turn into "any".</para>
/// </summary>
public static class WaitAdCodec
{
    public const string FormatVersion = "1";

    /// <summary>Longest value a reader looks at, and a writer makes. The game's own characters and languages take about 170.</summary>
    public const int MaxLength = 600;

    private const int Fields = 10;
    private const int MaxListed = 32;
    private const int MaxVersionLength = 32;

    public static string Encode(WaitAd ad)
    {
        MatchConditions c = RoomMatch.Normalize(ad.Conditions, RoomMatch.MaxAscension);
        string With(IEnumerable<string> characters) => string.Join("|",
            FormatVersion,
            CleanVersion(ad.GameVersion),
            string.Join(".", c.Modes.Select(LobbyCodec.ModeCode)),
            Int(c.MinAscension) + "-" + (c.MaxAscension is int max ? Int(max) : ""),
            Int(Math.Clamp(ad.Unlocked, 0, RoomMatch.MaxAscension)),
            RuleCode(c.CharacterRule),
            string.Join(".", characters),
            string.Join(".", c.Languages),
            c.IncludeModSync ? "m" : "",
            ad.ModHash);

        // Many modded characters: as many as fit. Leaving some out only means fewer rooms are thought to interest them.
        int room = MaxLength - With(Array.Empty<string>()).Length;
        var fit = new List<string>();
        foreach (string id in c.Characters.Where(CharacterRuleCodec.IsId).Take(MaxListed))
        {
            room -= id.Length + 1;
            if (room < 0) break;
            fit.Add(id);
        }
        return With(fit);
    }

    /// <summary>Null for no value and for anything that can't be read whole; never an exception.</summary>
    public static WaitAd? Decode(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > MaxLength) return null;
        string[] f = value.Split('|');
        if (f.Length < Fields || f[0] != FormatVersion || !IsVersion(f[1]) || !LobbyCodec.IsHex8(f[9])) return null;

        // Of several modes or languages, the ones this build knows; none of them known = narrowed to something unknown.
        if (List(f[2]) is not { } modeCodes || List(f[7]) is not { } languageCodes || List(f[6]) is not { } characters) return null;
        List<RoomGameMode> modes = modeCodes.Select(LobbyCodec.ParseMode).Where(m => m != RoomGameMode.Unknown).ToList();
        List<string> languages = languageCodes.Where(MemberLanguages.IsKnown).ToList();
        if (modes.Count == 0 && modeCodes.Length > 0 || languages.Count == 0 && languageCodes.Length > 0) return null;
        if (!characters.All(CharacterRuleCodec.IsId)) return null;

        string[] range = f[3].Split('-');
        if (range.Length != 2 || Ascension(range[0]) is not int min || Ascension(f[4]) is not int unlocked) return null;
        int? max = null;
        if (range[1].Length > 0)
        {
            if (Ascension(range[1]) is not int m || m < min) return null;
            max = m;
        }
        if (Rule(f[5]) is not { } rule || f[8] is not ("" or "m")) return null;

        return new WaitAd(f[1], RoomMatch.Normalize(new MatchConditions
        {
            Modes = modes,
            MinAscension = min,
            MaxAscension = max,
            CharacterRule = rule,
            Characters = characters,
            Languages = languages,
            IncludeModSync = f[8] == "m",
        }, RoomMatch.MaxAscension), unlocked, f[9]);
    }

    /// <summary>A game version as it can stand in lobby data: no separators, a sane length. The same for the same version on every machine.</summary>
    public static string CleanVersion(string? version)
    {
        string clean = new((version ?? "").Take(MaxVersionLength).Select(c => IsVersionChar(c) ? c : '_').ToArray());
        return clean.Length > 0 ? clean : "_";
    }

    internal static bool IsVersion(string s) => s.Length is > 0 and <= MaxVersionLength && s.All(IsVersionChar);

    private static bool IsVersionChar(char c) =>
        c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '_' or '-' or '+';

    private static string[]? List(string field)
    {
        if (field.Length == 0) return Array.Empty<string>();
        string[] all = field.Split('.');
        return all.Length <= MaxListed && all.All(s => s.Length > 0) ? all : null;
    }

    private static int? Ascension(string s) =>
        s.Length is 1 or 2 && s.All(c => c is >= '0' and <= '9') && int.Parse(s, CultureInfo.InvariantCulture) is var n and <= RoomMatch.MaxAscension ? n : null;

    private static string RuleCode(CharacterCondition rule) => rule switch
    {
        CharacterCondition.NoRule => "free",
        CharacterCondition.OnlyCharacter => "only",
        CharacterCondition.AllRandom => "random",
        _ => "",
    };

    private static CharacterCondition? Rule(string code) => code switch
    {
        "" => CharacterCondition.Any,
        "free" => CharacterCondition.NoRule,
        "only" => CharacterCondition.OnlyCharacter,
        "random" => CharacterCondition.AllRandom,
        _ => null,
    };

    private static string Int(int v) => v.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A waiting lobby Steam's search returned (#199). <paramref name="Counts"/>: what its owner wrote (<see cref="LobbyKeys.WaitCounts"/>).</summary>
public sealed record WaitLobbyFound(ulong LobbyId, int Members, int MaxMembers, int Protocol, string? Counts)
{
    /// <summary>As the chat rooms' rules see it: those decide which lobby to join and when to move (<see cref="LoungeChatRooms"/>).</summary>
    internal ChatLobbyFound AsRoom => new(LobbyId, "", Members, MaxMembers, Protocol == WaitLobbies.Protocol ? LoungeChatRooms.Protocol : 0);
}

/// <summary>Someone in the same waiting lobby. <paramref name="Ad"/>: null until their Lounge wrote it, or when it can't be read.</summary>
/// <param name="PingMs">From here to them; null = unknown.</param>
public sealed record WaitMember(ulong SteamId, WaitAd? Ad, int? PingMs = null);

/// <summary>The others in this player's waiting lobby, as far as they matter to this player.</summary>
/// <param name="Others">On the same game version, blocked people left out.</param>
/// <param name="Matching">Those of them who would be told of a room this player hosts (<see cref="WaitOverlap"/>).</param>
public sealed record WaitPeople(int Others, IReadOnlyList<ulong> Matching)
{
    public static WaitPeople None { get; } = new(0, Array.Empty<ulong>());
}

/// <summary>
/// Where the waiting players are counted (#199): an Invisible lobby (<c>sl.kind=wait</c>) everyone who waits is in,
/// whatever their game version and conditions, next to the game's lobby like the chat rooms (<see cref="LoungeChatRooms"/>;
/// a second one when it is full). It has no <c>sl.listed</c>, <c>sl.code</c> or <c>sl.lang</c>, so no other search returns it.
/// <para>Someone who doesn't wait only reads the count: the lobby's owner writes how many wait on each game version
/// (<see cref="LobbyKeys.WaitCounts"/>), because a search shows a lobby's data but not its members'.</para>
/// </summary>
public static class WaitLobbies
{
    public const string Kind = "wait";

    /// <summary>The format of the lobby's data (<c>sl.p</c>). A lobby of another value is left alone.</summary>
    public const int Protocol = 1;

    public const int MaxMembers = LoungeChatRooms.MaxMembers;
    public const int SearchResults = LoungeChatRooms.SearchResults;

    private const int MaxVersions = 8;
    private const int MaxCountsLength = 400;

    /// <summary>The lobby to join, or null: make one.</summary>
    public static WaitLobbyFound? Pick(IReadOnlyCollection<WaitLobbyFound> found) =>
        ById(found, LoungeChatRooms.Pick(found.Select(f => f.AsRoom), ""));

    /// <summary>While in <paramref name="mine"/>: the lobby to move to (two were made at the same moment), or null to stay.</summary>
    public static WaitLobbyFound? MoveTo(ulong mine, int mineMembers, IReadOnlyCollection<WaitLobbyFound> found) =>
        ById(found, LoungeChatRooms.MoveTo(mine, mineMembers, found.Select(f => f.AsRoom), ""));

    private static WaitLobbyFound? ById(IEnumerable<WaitLobbyFound> found, ChatLobbyFound? room) =>
        room == null ? null : found.First(f => f.LobbyId == room.LobbyId);

    /// <summary><c>sl.wn</c> = "v0.115.0=3,v0.111.1=2", most first; versions past the eighth are left out.</summary>
    public static string EncodeCounts(IEnumerable<string> versions) => string.Join(",", versions
        .GroupBy(WaitAdCodec.CleanVersion, StringComparer.Ordinal)
        .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
        .Take(MaxVersions)
        .Select(g => g.Key + "=" + g.Count().ToString(CultureInfo.InvariantCulture)));

    /// <summary>
    /// How many wait on <paramref name="version"/> in this lobby. The owner is a stranger: never more than Steam says are
    /// in it, and 0 for anything unreadable.
    /// </summary>
    public static int CountOf(WaitLobbyFound lobby, string version)
    {
        if (lobby.Protocol != Protocol || lobby.Members <= 0 || lobby.Counts is not { Length: > 0 and <= MaxCountsLength } counts) return 0;
        string key = WaitAdCodec.CleanVersion(version);
        foreach (string part in counts.Split(','))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0 || !part.AsSpan(0, eq).SequenceEqual(key)) continue;
            return int.TryParse(part.AsSpan(eq + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int n)
                ? Math.Min(n, Math.Min(lobby.Members, MaxMembers))
                : 0;
        }
        return 0;
    }

    /// <summary>Everyone waiting on <paramref name="version"/>, in every lobby but <paramref name="except"/> (the one whose members this player sees).</summary>
    public static int Count(IEnumerable<WaitLobbyFound> found, string version, ulong except = 0) =>
        found.Where(f => f.LobbyId != except).DistinctBy(f => f.LobbyId).Sum(f => CountOf(f, version));

    /// <param name="mine">What this player waits for and would host.</param>
    /// <param name="blocked">People this player blocked: neither counted nor announced.</param>
    public static WaitPeople Look(IEnumerable<WaitMember> members, ulong me, WaitHost mine, Func<ulong, bool>? blocked = null)
    {
        string version = WaitAdCodec.CleanVersion(mine.GameVersion);
        List<WaitMember> others = members
            .Where(m => m.SteamId != 0 && m.SteamId != me && m.Ad?.GameVersion == version && blocked?.Invoke(m.SteamId) != true)
            .DistinctBy(m => m.SteamId).ToList();
        return new WaitPeople(others.Count, others.Where(m => WaitOverlap.WouldBeTold(m.Ad!, mine, m.PingMs)).Select(m => m.SteamId).ToList());
    }
}

/// <summary>The room this player would open with [Host a Room] while waiting (#199), as far as the others' conditions ask.</summary>
/// <param name="Preferred">The ascension a new room starts at; moved into the conditions' range (<see cref="RoomMatch.HostAscension"/>).</param>
/// <param name="Language">Published as the host's language.</param>
/// <param name="OthersCanMatch">Whether [Match Mods] could bring someone with other mods to this player's (<see cref="WaitOverlap.OthersCanMatch"/>).</param>
public sealed record WaitHost(MatchConditions Conditions, string GameVersion, string ModHash, string Language, int Preferred, int Unlocked, bool OthersCanMatch);

/// <summary>
/// Whether two people who wait would meet (#199), asked the one way that can be acted on: if this player hosts now, the
/// way [Host a Room] fills the room setup, would that person be told? So it isn't mutual: someone who takes any ascension
/// sees nobody when the other wants A8–10, while the other sees them — and the one who is told to host is the one whose
/// room both take.
/// <para>What a waiting player can't know of another (blocked hosts, unlocked characters, the day's ascension) is
/// decided against counting them: "1 more waiting" is a reason to open a room, so it must not promise too much. Nor are
/// people counted who live too far away, though someone waiting from the empty list is told of far rooms too.</para>
/// <para>Two things about their mods don't show in what they publish, and they are counted: they may have a newer version of
/// one of this player's (Steam only brings the latest, so no button takes them back), or the same mods with other content.</para>
/// </summary>
public static class WaitOverlap
{
    /// <summary>
    /// Whether [Match Mods] can bring anyone to these mods: Steam has every gameplay mod among them, and a room can list
    /// them all. One from the mods folder makes the room ✖ for everybody who hasn't got it (<see cref="ModChangeKind.ManualInstall"/>).
    /// </summary>
    public static bool OthersCanMatch(IReadOnlyList<ModEntry> mods) =>
        mods.All(m => !m.AffectsGameplay || m.WorkshopId != null) && !LobbyCodec.EncodeMods(mods).truncated;

    /// <param name="pingMs">From here to them; null = unknown, no reason to leave them out (as in <see cref="QuickJoin"/>).</param>
    public static bool WouldBeTold(WaitAd other, WaitHost mine, int? pingMs)
    {
        if (other.GameVersion != WaitAdCodec.CleanVersion(mine.GameVersion)) return false;
        if (other.ModHash != mine.ModHash && !(other.Conditions.IncludeModSync && mine.OthersCanMatch)) return false;
        if (pingMs > QuickJoin.MaxPingMs) return false;

        RoomGameMode mode = ModeToHost(mine.Conditions);
        // These two need their own unlock, which nobody publishes: only people who asked for the mode.
        if (RoomModes.NeedsModeUnlock(mode) && !other.Conditions.Modes.Contains(mode)) return false;

        int ascension = mode == RoomGameMode.Dread ? RoomModes.DreadAscension : RoomMatch.HostAscension(mine.Conditions, mine.Preferred, mine.Unlocked);
        if (RoomModes.UsesMultiplayerAscension(mode, null))
        {
            if (ascension > other.Unlocked) return false;
        }
        else if (mode != RoomGameMode.Dread && (other.Conditions.MinAscension > 0 || other.Conditions.MaxAscension != null))
        {
            return false; // the day, or Blitz's own setting, picks it
        }

        const ulong Me = 1;
        return RoomMatch.Matches(new RoomInfo
        {
            LobbyId = 0,
            Protocol = LobbyKeys.ProtocolVersion,
            Mode = mode,
            Ascension = ascension,
            CharacterRule = RoomModes.RuleApplies(mode, null) ? RuleToHost(mine.Conditions) : null,
            HostSteamId = Me,
            MemberLanguages = new[] { new MemberLanguage(Me, mine.Language) },
        }, other.Conditions);
    }

    /// <summary>The mode asked for; with several or any, the player picks one later: standard if it is among them, else the first.</summary>
    private static RoomGameMode ModeToHost(MatchConditions c) =>
        RoomMatch.HostMode(c) ?? (c.Modes.Count == 0 || c.Modes.Contains(RoomGameMode.Standard) ? RoomGameMode.Standard : c.Modes[0]);

    /// <summary>The rule <see cref="RoomMatch.HostRule"/> gives the room, as other players read it.</summary>
    private static CharacterRuleWire? RuleToHost(MatchConditions c) => c.CharacterRule switch
    {
        CharacterCondition.AllRandom => new CharacterRuleWire(true, null, null, false, AllRandom: true),
        CharacterCondition.OnlyCharacter when c.Characters.Count > 0 => new CharacterRuleWire(true, new[] { c.Characters[0] }, null, false),
        _ => null,
    };
}

/// <summary>
/// When to say "1 more waiting" (#199): once for each person during a wait, and not more often than every
/// <see cref="QuietSeconds"/> however many come and go. The count on screen follows them all the time.
/// </summary>
public sealed class WaitPeopleNews
{
    public const double QuietSeconds = RoomWait.SameHostQuietSeconds;

    private readonly HashSet<ulong> _told = new();
    private double _lastAt = double.NegativeInfinity;

    /// <param name="matching">The people who would be told of this player's room now.</param>
    /// <returns>True: tell the player now. Counts as told.</returns>
    public bool Arrived(IReadOnlyCollection<ulong> matching, double now)
    {
        if (now - _lastAt < QuietSeconds || matching.All(_told.Contains)) return false;
        _told.UnionWith(matching);
        _lastAt = now;
        return true;
    }

    /// <summary>The player sees them on the screen they are on: nothing to tell later.</summary>
    public void Seen(IReadOnlyCollection<ulong> matching) => _told.UnionWith(matching);
}

/// <summary>
/// "I opened a room": the one line in a waiting lobby (#199), sent by a player who waited and now hosts. The others look at
/// the room list sooner than they would have (<see cref="RoomWait.LookSoon"/>). Nothing in it is used: which room it is,
/// and whether it fits, the list says.
/// </summary>
public static class WaitSignal
{
    private static readonly byte[] Opened = Encoding.ASCII.GetBytes("slw1|open");

    public static byte[] Encode() => (byte[])Opened.Clone();

    public static bool Is(byte[] data, int length) => length == Opened.Length && data.Length >= length && data.AsSpan(0, length).SequenceEqual(Opened);
}
