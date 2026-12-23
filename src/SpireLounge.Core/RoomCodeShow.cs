using System;

namespace SpireLounge.Core;

/// <summary>
/// How the Lounge draws a room code (#132). With streamer mode on, every place the Lounge draws a code shows
/// <see cref="Masked"/> instead, and the code is given out only through [Copy], so a stream never shows it. The mask
/// is always <see cref="RoomCode.Length"/> long, whatever it hides.
/// </summary>
public static class RoomCodeShow
{
    /// <summary>The mask symbols in order of preference: the first one the font can draw is used.</summary>
    public static readonly char[] MaskChoices = { '●', '•', '*' };

    /// <summary>The first of <see cref="MaskChoices"/> the font has; <c>*</c> when it has none (no check = <c>●</c>).</summary>
    public static char MaskChar(Func<char, bool>? fontHas)
    {
        if (fontHas == null) return MaskChoices[0];
        foreach (char c in MaskChoices)
        {
            if (fontHas(c)) return c;
        }
        return '*';
    }

    /// <summary>Six mask symbols.</summary>
    public static string Masked(char mask = '●') => new(mask, RoomCode.Length);

    /// <summary>The code as the Lounge draws it: masked in streamer mode, else as it is. Null stays null (no code).</summary>
    public static string? Shown(string? code, bool streamer, char mask = '●') =>
        code == null ? null : streamer ? Masked(mask) : code;

    /// <summary>
    /// A code as the log writes it (#132 test-053: streamers share their logs): the first two symbols and <c>****</c>,
    /// streamer mode or not — enough to tell two codes apart in one log, not enough to find the room.
    /// </summary>
    public static string ForLog(string? code) =>
        string.IsNullOrEmpty(code) ? "(none)" : code.Length <= 2 ? "****" : code.Substring(0, 2) + "****";
}

/// <summary>
/// What the Lounge's log lines may not hold (#132: streamers share their logs). A code-only room is open to
/// anyone who has its Steam lobby id, so a lobby id in a log is as good as the code: every lobby id in a line is cut to
/// its last four digits ("…0736"), like the autotest kit writes Steam ids. Room codes are written with
/// <see cref="RoomCodeShow.ForLog"/>.
/// </summary>
public static class LogMask
{
    // A Steam lobby id: universe Public, account type Chat, the lobby instance flag — 0x0186… — and a 32-bit account
    // number, so always 18 digits from 109775240917090304 to 109775245212057599.
    private static readonly System.Text.RegularExpressions.Regex LobbyId =
        new(@"(?<![0-9])1097752[0-9]{11}(?![0-9])", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>The line with every lobby id cut to "…" + its last four digits.</summary>
    public static string Lobbies(string line) =>
        string.IsNullOrEmpty(line) || line.IndexOf("1097752", StringComparison.Ordinal) < 0
            ? line
            : LobbyId.Replace(line, m => "…" + m.Value.Substring(m.Value.Length - 4));
}

/// <summary>
/// [New Code] (#132): the host draws a new code for the open room when the old one leaked. The old one stops finding the
/// room at once; players already in stay. Spaced out so a host pressing it again and again cannot flood Steam's lobby
/// search (each new code is checked against other rooms, <see cref="RoomCodeClaim"/>).
/// </summary>
public static class RoomCodeRenewal
{
    /// <summary>Least time between two new codes.</summary>
    public const double MinSeconds = 5;

    /// <summary>A new code that is not <paramref name="current"/>.</summary>
    public static string Next(string? current, Func<string> generate)
    {
        string next = generate();
        for (int i = 0; i < 16 && next == current; i++) next = generate();
        return next;
    }
}
