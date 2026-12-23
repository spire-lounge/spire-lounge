using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core;

/// <summary>
/// Room titles and the default title "&lt;name&gt;'s room" (#16).
///
/// A host who never wrote a title publishes an empty <c>sl.title</c>; every reader makes the default in its own
/// language from the host's name, so an English player never sees "Ironside의 방". A title the host wrote is
/// published as written. Readers from before this rule show the host's name for an empty title.
/// </summary>
public static class RoomTitle
{
    /// <summary>The placeholder for the host's name in a default-title template ("{name}'s room").</summary>
    public const string NamePlaceholder = "{name}";

    /// <summary>The default title from a template such as "{name}'s room", cut to the title length.</summary>
    public static string Default(string hostName, string template) =>
        TextSanitizer.CleanText(template.Replace(NamePlaceholder, TextSanitizer.CleanText(hostName, LobbyLimits.HostNameMaxChars)), LobbyLimits.TitleMaxChars);

    /// <summary>
    /// What a reader shows as a room's title: the published title, or the default in the reader's language
    /// (<paramref name="template"/>) when the host published none. Just the host's name when even that is unknown.
    /// </summary>
    public static string Display(string publishedTitle, string hostName, string template)
    {
        if (publishedTitle.Length > 0) return publishedTitle;
        return hostName.Length > 0 ? Default(hostName, template) : "";
    }

    /// <summary>
    /// True when <paramref name="title"/> is no title of the host's own: empty, or the default title for
    /// <paramref name="hostName"/> in any of the <paramref name="templates"/> (any language — the host may have left
    /// the field as the game showed it, or switched languages since). Such a title is published as empty.
    /// </summary>
    public static bool IsDefault(string title, string hostName, IEnumerable<string> templates)
    {
        string clean = TextSanitizer.CleanText(title, LobbyLimits.TitleMaxChars);
        if (clean.Length == 0) return true;
        return templates.Any(t => t.Contains(NamePlaceholder) && Default(hostName, t) == clean);
    }
}
