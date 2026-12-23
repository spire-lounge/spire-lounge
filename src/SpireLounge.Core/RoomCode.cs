using System;
using System.Security.Cryptography;
using System.Text;

namespace SpireLounge.Core;

/// <summary>
/// The six-character room code of "join with a code" (design doc §3.4, §5.2 <c>sl.code</c>).
///
/// The alphabet is Crockford's base 32: digits and capital letters without I, L, O and U. It has exactly
/// 32 symbols, so a random byte maps to one symbol without bias, and the look-alikes collapse instead of being
/// rejected: a player who reads "O" for "0" or "I"/"L" for "1" still gets the right room
/// (<see cref="Normalize"/>). U is left out so codes don't spell common English words by accident.
/// 32^6 ≈ 1.07 billion codes; every lobby gets a fresh one from a cryptographic random source.
/// </summary>
public static class RoomCode
{
    public const int Length = 6;

    /// <summary>The 32 symbols a code is made of, in Crockford order.</summary>
    public const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>A new random code, e.g. "K7Q2MX".</summary>
    public static string Generate()
    {
        Span<char> chars = stackalloc char[Length];
        for (int i = 0; i < Length; i++) chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return new string(chars);
    }

    /// <summary>True when <paramref name="code"/> is a code exactly as <see cref="Generate"/> writes it.</summary>
    public static bool IsCanonical(string? code)
    {
        if (code == null || code.Length != Length) return false;
        foreach (char c in code)
        {
            if (Alphabet.IndexOf(c) < 0) return false;
        }
        return true;
    }

    /// <summary>
    /// What a player typed, as a canonical code: case folded, look-alikes mapped (O→0, I/L→1), spaces and dashes
    /// dropped. Null when it is not a whole code (wrong length, or a symbol that is no code symbol, such as U).
    /// </summary>
    public static string? Normalize(string? typed)
    {
        string clean = CleanInput(typed, out bool rejected, int.MaxValue);
        return !rejected && clean.Length == Length ? clean : null;
    }

    /// <summary>
    /// The input field's live view of what is typed so far: canonical symbols only, at most <see cref="Length"/>.
    /// Unknown symbols are dropped, so the field never shows something that cannot be a code.
    /// </summary>
    public static string CleanInput(string? typed) => CleanInput(typed, out _, Length);

    private static string CleanInput(string? typed, out bool rejected, int max)
    {
        rejected = false;
        if (string.IsNullOrEmpty(typed)) return "";
        var sb = new StringBuilder(Math.Min(typed.Length, Length));
        foreach (char raw in typed)
        {
            if (raw is ' ' or '-' or '\t' or '　') continue;
            char c = Map(raw);
            if (c == '\0')
            {
                rejected = true;
                continue;
            }
            if (sb.Length >= max) break;
            sb.Append(c);
        }
        if (sb.Length > Length) rejected = true;
        return sb.ToString();
    }

    private static char Map(char raw)
    {
        // Full-width forms (Ｋ７…) that East Asian keyboards produce.
        if (raw is >= '！' and <= '～') raw = (char)(raw - 0xFEE0);
        char c = char.ToUpperInvariant(raw);
        switch (c)
        {
            case 'O': return '0';
            case 'I':
            case 'L': return '1';
        }
        return c < 128 && Alphabet.IndexOf(c) >= 0 ? c : '\0';
    }
}
