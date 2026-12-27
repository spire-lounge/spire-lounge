using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace SpireLounge.Core.Chat;

/// <summary>What one drawn piece of an emoji came out as: a font had it, and its size in that font (0 = nothing to see).</summary>
public readonly record struct EmojiGlyph(bool HasFont, long Index, float Width, float Height);

/// <summary>Why an emoji is left out of the picker (the autotest kit reports it).</summary>
public enum EmojiDrawn
{
    Yes,

    /// <summary>No font on this computer has it: it would be a box with its number.</summary>
    NoFont,

    /// <summary>A font has it, in a form the game can't draw: an empty button.</summary>
    Blank,
}

/// <summary>
/// The emoji the chat's picker offers (#215), and the ones used last. The game's fonts have none of them: the system's
/// font draws them, so what a computer can't draw is left out when the picker opens (<see cref="Drawn"/>).
/// <para>Picked for all systems: one code point each (with U+FE0F where the plain character is black and white), from
/// Unicode 11 (2018) or older. No flags (Windows has none) and no joined ones (families, jobs, skin tones): cleaning a line
/// takes their joiners out (<see cref="TextSanitizer.CleanText"/>). A star that shines (🌟) stands for ⭐, which Windows
/// draws small and black and white.</para>
/// </summary>
public static class ChatEmojis
{
    public const int Columns = 8;
    public const int RecentMax = Columns;

    /// <summary>On the picker's button.</summary>
    public const string Face = "🙂";

    /// <summary>The picker's rows: faces, hands, hearts and cheers, the Spire, signs.</summary>
    public static readonly IReadOnlyList<string> All = new[]
    {
        "😀", "😂", "😅", "😊", "😍", "😎", "🤔", "😴",
        "😭", "😢", "😱", "😡", "🙄", "😏", "🥳", "🥺",
        "👍", "👎", "👏", "🙏", "👌", "💪", "👋", "🤝",
        "❤️", "💔", "🔥", "🌟", "✨", "🎉", "💯", "👀",
        "💀", "⚔️", "🛡️", "🧪", "👑", "🏆", "💎", "💰",
        "✅", "❌", "❓", "❗", "⏰", "⏳", "☕", "🎲",
    };

    private const int VariationSelector = 0xFE0F;

    /// <summary>
    /// Whether an emoji can be seen, from how the chat's font laid it out: every piece has a font and one of them a size.
    /// The variation selector draws nothing; without a font it doesn't count (its number stands in <c>Index</c> then).
    /// </summary>
    public static EmojiDrawn Drawn(IReadOnlyCollection<EmojiGlyph> glyphs)
    {
        if (glyphs.Count == 0 || glyphs.Any(g => !g.HasFont && g.Index != VariationSelector) || glyphs.All(g => !g.HasFont)) return EmojiDrawn.NoFont;
        return glyphs.Any(g => g.HasFont && g.Width > 0 && g.Height > 0) ? EmojiDrawn.Yes : EmojiDrawn.Blank;
    }

    /// <summary>The last used ones that the picker has (a settings file may hold anything), newest first.</summary>
    public static List<string> Recent(IEnumerable<string?>? saved) =>
        (saved ?? Array.Empty<string?>()).Where(e => e != null && All.Contains(e)).Select(e => e!).Distinct().Take(RecentMax).ToList();

    /// <summary>What the settings file holds (<see cref="Write"/>); nothing when it is something else. Never an exception.</summary>
    public static List<string> Read(JsonElement? json) =>
        json is { ValueKind: JsonValueKind.Array } list
            ? Recent(list.EnumerateArray().Select(Text))
            : new List<string>();

    private static string? Text(JsonElement e)
    {
        try
        {
            return e.ValueKind == JsonValueKind.String ? e.GetString() : null;
        }
        catch (InvalidOperationException)
        {
            return null; // half an emoji: "\ud83d"
        }
    }

    public static JsonElement Write(IEnumerable<string> recent) => JsonSerializer.SerializeToElement(recent.ToList());

    /// <summary><paramref name="saved"/> after <paramref name="emoji"/> was used: it comes first.</summary>
    public static List<string> Use(IEnumerable<string?>? saved, string emoji) =>
        Recent(new[] { emoji }.Concat(saved ?? Array.Empty<string?>()));

    /// <summary>An emoji as a node's name and for the kit: "1F600".</summary>
    public static string Code(string emoji) =>
        emoji.EnumerateRunes().First().Value.ToString("X", System.Globalization.CultureInfo.InvariantCulture);
}
