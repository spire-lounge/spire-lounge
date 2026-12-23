using System;

namespace SpireLounge.Core;

/// <summary>
/// Character names inside the Lounge's sentences (#48). The game's English titles carry the article ("The Ironclad"),
/// so "The host banned The Ironclad" read wrong (test-019 C5). Inside a sentence the article is lower case
/// ("the Ironclad"); a name that starts a phrase ("The Ironclad only") stays as the game writes it.
/// Every other language is left alone. Korean, Chinese and Japanese titles have no article; where the game's title has
/// one (German "Der Eiserne", French "Le Soldat de Fer", Spanish "El Blindado", Portuguese "O Rígido" — #94), the
/// translations put "{name}" at the start of an item or after a colon, where the article reads as written.
/// </summary>
public static class CharacterNames
{
    /// <summary>"The Ironclad" → "the Ironclad" in English; anything else as it is.</summary>
    public static string InSentence(string name, string language)
    {
        if (language != "eng" || name.Length <= 4) return name;
        if (!name.StartsWith("The ", StringComparison.Ordinal) || !char.IsLetterOrDigit(name[4])) return name;
        return "the " + name.Substring(4);
    }
}
