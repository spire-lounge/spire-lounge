using System;
using System.Text;

namespace SpireLounge.Core.Chat;

/// <summary>What a chat line carries.</summary>
public enum ChatKind
{
    /// <summary>A line a player typed.</summary>
    Message,

    /// <summary>
    /// #66 B: the ask lobby's host sends someone away (Steam has no kick: the one named leaves by itself). The text is
    /// the person's Steam id (<see cref="ChatWire.EncodeKick"/>). Only the lobby's owner is obeyed.
    /// </summary>
    Kick,

    /// <summary>#66 B: the host closed the ask lobby (the run started, questions turned off): everyone leaves.</summary>
    Closed,
}

/// <summary>Why a received chat entry was or wasn't read as a Lounge line.</summary>
public enum ChatDecodeStatus
{
    Ok,

    /// <summary>No Lounge prefix: another mod's chat, or the raw lobby chat. Dropped silently.</summary>
    NotOurs,

    /// <summary>A newer Lounge wrote it (higher version). Dropped; the sender needs nothing from us.</summary>
    NewerVersion,

    /// <summary>Our version, but a kind this build doesn't know.</summary>
    UnknownKind,

    /// <summary>Nothing left after cleaning (only spaces or control characters).</summary>
    Empty,
}

/// <summary>A received line after <see cref="ChatWire.Decode"/>; <see cref="Text"/> is already cleaned.</summary>
public readonly record struct ChatDecoded(ChatDecodeStatus Status, ChatKind Kind, string Text)
{
    public bool IsOk => Status == ChatDecodeStatus.Ok;
}

/// <summary>
/// Lounge chat on the game's own Steam lobby (#64, research #61 method A). Every line is one lobby chat entry
/// (<c>SendLobbyChatMsg</c>): UTF-8 text <c>slc1|m|&lt;text&gt;</c>.
/// <list type="bullet">
/// <item><c>slc</c> + version: entries without it (another mod, a raw lobby chat) are not ours and are dropped, so two
/// mods using the same lobby chat never mix.</item>
/// <item>The kind (<c>m</c> = message) leaves room for other lines later (#65: kick, language) without a new prefix.</item>
/// <item>The sender is never in the body: the receiver takes Steam's sender id (design doc §7.1). Names are looked up.</item>
/// <item>At most <see cref="MaxChars"/> user-perceived characters and <see cref="MaxBytes"/> bytes (Steam allows 4 KB).</item>
/// </list>
/// Received text is cleaned like any other text from strangers (<see cref="TextSanitizer.CleanText"/>): no control or
/// format characters, no bidi overrides, one line. Shown only in plain labels, never rich text.
/// </summary>
public static class ChatWire
{
    public const int Version = 1;

    /// <summary>Longest line in user-perceived characters (an emoji or a Hangul syllable counts once).</summary>
    public const int MaxChars = 200;

    /// <summary>Steam's lobby chat limit is 4096 bytes; we stay well under it.</summary>
    public const int MaxBytes = 4000;

    private const string Prefix = "slc";

    /// <summary>The bytes to send for <paramref name="text"/>, or null when nothing is left to send after cleaning.</summary>
    public static byte[]? Encode(ChatKind kind, string? text)
    {
        string clean = TextSanitizer.CleanText(text, MaxChars);
        if (clean.Length == 0) return null;
        string head = Prefix + Version + "|" + KindCode(kind) + "|";
        byte[] bytes = Encoding.UTF8.GetBytes(head + clean);
        // 200 characters are at most ~1.6 KB even when every one is a long emoji sequence; the cut is a safety net.
        while (bytes.Length > MaxBytes && clean.Length > 0)
        {
            clean = TextSanitizer.TruncateTextElements(clean, Math.Max(0, TextSanitizer.TextLength(clean) - 10));
            bytes = Encoding.UTF8.GetBytes(head + clean);
        }
        return clean.Length == 0 ? null : bytes;
    }

    /// <summary>#66 B: "send <paramref name="target"/> away" (the ask lobby's host only).</summary>
    public static byte[] EncodeKick(ulong target) =>
        Encode(ChatKind.Kick, target.ToString(System.Globalization.CultureInfo.InvariantCulture))!;

    /// <summary>#66 B: "this ask lobby is closed".</summary>
    public static byte[] EncodeClosed() => Encode(ChatKind.Closed, "1")!;

    /// <summary>Who a <see cref="ChatKind.Kick"/> line names; 0 for any other line or a malformed id.</summary>
    public static ulong KickTarget(ChatDecoded line) =>
        line.IsOk && line.Kind == ChatKind.Kick ? LobbyCodec.ParseLobbyId(line.Text) : 0;

    /// <summary>Reads one lobby chat entry (<paramref name="length"/> bytes of <paramref name="data"/>).</summary>
    public static ChatDecoded Decode(byte[]? data, int length)
    {
        if (data == null || length <= 0) return new ChatDecoded(ChatDecodeStatus.NotOurs, ChatKind.Message, "");
        length = Math.Min(length, data.Length);
        // Steam may count a trailing NUL for text entries.
        while (length > 0 && data[length - 1] == 0) length--;
        string raw;
        try
        {
            raw = new UTF8Encoding(false, true).GetString(data, 0, Math.Min(length, MaxBytes + 96));
        }
        catch (ArgumentException)
        {
            return new ChatDecoded(ChatDecodeStatus.NotOurs, ChatKind.Message, "");
        }
        return Decode(raw);
    }

    /// <inheritdoc cref="Decode(byte[], int)"/>
    public static ChatDecoded Decode(string? raw)
    {
        if (raw == null || !raw.StartsWith(Prefix, StringComparison.Ordinal)) return new ChatDecoded(ChatDecodeStatus.NotOurs, ChatKind.Message, "");
        int bar = raw.IndexOf('|');
        if (bar < 0) return new ChatDecoded(ChatDecodeStatus.NotOurs, ChatKind.Message, "");
        string version = raw.Substring(Prefix.Length, bar - Prefix.Length);
        if (version.Length == 0 || version.Length > 4 || !int.TryParse(version, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int v) || v < 1)
        {
            return new ChatDecoded(ChatDecodeStatus.NotOurs, ChatKind.Message, "");
        }
        if (v > Version) return new ChatDecoded(ChatDecodeStatus.NewerVersion, ChatKind.Message, "");
        int bar2 = raw.IndexOf('|', bar + 1);
        if (bar2 < 0) return new ChatDecoded(ChatDecodeStatus.NotOurs, ChatKind.Message, "");
        ChatKind? kind = ParseKind(raw.Substring(bar + 1, bar2 - bar - 1));
        if (kind == null) return new ChatDecoded(ChatDecodeStatus.UnknownKind, ChatKind.Message, "");
        string text = TextSanitizer.CleanText(raw.Substring(bar2 + 1), MaxChars);
        if (text.Length == 0) return new ChatDecoded(ChatDecodeStatus.Empty, kind.Value, "");
        return new ChatDecoded(ChatDecodeStatus.Ok, kind.Value, text);
    }

    private static string KindCode(ChatKind kind) => kind switch
    {
        ChatKind.Message => "m",
        ChatKind.Kick => "k",
        ChatKind.Closed => "x",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static ChatKind? ParseKind(string code) => code switch
    {
        "m" => ChatKind.Message,
        "k" => ChatKind.Kick,
        "x" => ChatKind.Closed,
        _ => null,
    };
}
