using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace SpireLounge.Core;

/// <summary>What a code search found.</summary>
public enum CodeLookupOutcome
{
    /// <summary>One live room has the code.</summary>
    Found = 0,

    /// <summary>No live room with that code.</summary>
    NotFound,

    /// <summary>Two or more live rooms have the code: the player picks one (#16).</summary>
    Several,
}

/// <summary>The live rooms with the code, freshest heartbeat first. <see cref="Room"/> is the first, or null.</summary>
public sealed record CodeLookupResult(CodeLookupOutcome Outcome, IReadOnlyList<RoomInfo> Rooms)
{
    public RoomInfo? Room => Rooms.Count > 0 ? Rooms[0] : null;
}

/// <summary>
/// Sorts out what a code search returned (design doc §5.5). Steam filters on <c>sl.code</c> already, so this
/// only guards against what Steam cannot: a lobby whose data says another code (or none), and abandoned rooms whose
/// heartbeat stopped. Two live rooms with the same code are rare (hosts check their code before they publish it,
/// <see cref="RoomCodeClaim"/>) but not impossible; then each is returned and the player picks one by its host.
/// Listed and unlisted rooms count alike: a Lounge room can be joined with its code too.
/// </summary>
public static class RoomCodeLookup
{
    /// <summary>At most this many rooms with one code are offered to pick from.</summary>
    public const int MaxChoices = 4;

    public static CodeLookupResult Choose(IEnumerable<RoomInfo> rooms, string code, long nowUnix)
    {
        List<RoomInfo> live = rooms
            .Where(r => r.Code == code && !RoomList.IsStale(r, nowUnix))
            .GroupBy(r => r.LobbyId)
            .Select(g => g.First())
            .OrderByDescending(r => r.HeartbeatUnix)
            .ThenByDescending(r => r.LobbyId)
            .Take(MaxChoices)
            .ToList();
        CodeLookupOutcome outcome = live.Count switch
        {
            0 => CodeLookupOutcome.NotFound,
            1 => CodeLookupOutcome.Found,
            _ => CodeLookupOutcome.Several,
        };
        return new CodeLookupResult(outcome, live);
    }

    /// <summary>
    /// True when a live room of another host already carries <paramref name="code"/>. This host's own lobbies never
    /// count: the current one (<paramref name="myLobbyId"/>), nor an older one of <paramref name="mySteamId"/> that
    /// Steam still lists for a moment, e.g. right after a restart that reopens the room with its old code (#15).
    /// </summary>
    public static bool IsTaken(IEnumerable<RoomInfo> rooms, string code, ulong myLobbyId, ulong mySteamId, long nowUnix) =>
        rooms.Any(r => r.Code == code && r.LobbyId != myLobbyId && (mySteamId == 0 || r.HostSteamId != mySteamId) && !RoomList.IsStale(r, nowUnix));
}

/// <summary>How a host's code check ended.</summary>
public enum CodeClaimOutcome
{
    /// <summary>No other live room uses the code.</summary>
    Free = 0,

    /// <summary>Steam could not be asked; the code is used unchecked (a joiner who meets a clash picks the room).</summary>
    Unchecked,

    /// <summary>Every code tried was taken (practically impossible); the last one is used.</summary>
    GaveUp,
}

public sealed record CodeClaim(string Code, CodeClaimOutcome Outcome, int Checks);

/// <summary>
/// The host's side of unique room codes (#16): before a lobby first publishes its code, search Steam for it and draw
/// a new one while another live room has it. 32^6 codes make a clash rare; this makes it rarer still, and a joiner
/// who meets one anyway picks the room (<see cref="CodeLookupOutcome.Several"/>).
/// </summary>
public static class RoomCodeClaim
{
    public const int MaxChecks = 4;

    /// <param name="first">The code the lobby has now.</param>
    /// <param name="generate">Draws a new code.</param>
    /// <param name="isTaken">True when another live room has the code, false when none, null when Steam could not be asked.</param>
    public static async Task<CodeClaim> ClaimAsync(string first, Func<string> generate, Func<string, Task<bool?>> isTaken, int maxChecks = MaxChecks)
    {
        string code = first;
        for (int check = 1; ; check++)
        {
            bool? taken = await isTaken(code);
            if (taken == null) return new CodeClaim(code, CodeClaimOutcome.Unchecked, check);
            if (taken == false) return new CodeClaim(code, CodeClaimOutcome.Free, check);
            if (check >= maxChecks) return new CodeClaim(code, CodeClaimOutcome.GaveUp, check);
            string next = generate();
            for (int i = 0; i < 8 && next == code; i++) next = generate();
            code = next;
        }
    }
}

/// <summary>
/// Lets an action through at most once per interval (code searches, manual refresh), so a player hammering the
/// button cannot flood Steam's lobby directory. Time is passed in, so it can be tested.
/// </summary>
public sealed class Throttle
{
    private readonly double _minSeconds;
    private double? _last;

    public Throttle(double minSeconds) => _minSeconds = minSeconds;

    /// <summary>Seconds until the next call is allowed (0 when it is allowed now).</summary>
    public double WaitSeconds(double nowSeconds) =>
        _last is { } last && nowSeconds - last < _minSeconds ? _minSeconds - (nowSeconds - last) : 0;

    /// <summary>True (and starts a new interval) when the action may run now.</summary>
    public bool TryEnter(double nowSeconds)
    {
        if (WaitSeconds(nowSeconds) > 0) return false;
        _last = nowSeconds;
        return true;
    }
}
