using System;
using System.Collections.Generic;
using System.Linq;

namespace SpireLounge.Core.Chat;

// Enum values are written to the settings file as numbers: never renumber, only add.

/// <summary>The chat's typeface (#64). "Game" is exactly the game's own look, language font included.</summary>
public enum ChatFont
{
    Game = 0,
    Bold = 1,
    Serif = 2,
    Italic = 3,
    Mono = 4,
}

/// <summary>Where the folded button and the window sit.</summary>
public enum ChatCorner
{
    BottomLeft = 0,
    MiddleLeft = 1,
    TopLeft = 2,
    BottomRight = 3,
    MiddleRight = 4,
    TopRight = 5,
}

public enum ChatWidth
{
    Narrow = 0,
    Medium = 1,
    Wide = 2,
}

/// <summary>Color of my own lines.</summary>
public enum ChatColor
{
    Gold = 0,
    Cream = 1,
    Green = 2,
    Blue = 3,
    Pink = 4,
    Orange = 5,
}

public enum ChatEmoji
{
    /// <summary>As sent (the system font draws what the game's fonts lack).</summary>
    Show = 0,

    /// <summary>Pictographs and what only builds them are taken out (<see cref="ChatText.StripEmoji"/>).</summary>
    Remove = 1,
}

/// <summary>The key that opens the chat. All are free in the game's mouse-and-keyboard and keyboard-only maps.</summary>
public enum ChatKey
{
    T = 0,
    Y = 1,
    Slash = 2,

    /// <summary>Only the chat button opens it.</summary>
    None = 3,
}

/// <summary>
/// The chat options (#64): folded by default with new lines still shown, how see-through the window is, font and
/// font size, and the rest. Kept in the Lounge settings file.
/// Every value is snapped to a known choice when read (<see cref="Normalized"/>), so a hand-edited file can't break the
/// window. The choice lists here are what the settings panel steps through.
/// </summary>
public sealed class ChatSettings
{
    // ── choices ──
    public static readonly IReadOnlyList<int> OpacityChoices = new[] { 0, 20, 40, 60, 80, 100 };
    public static readonly IReadOnlyList<int> FontSizeChoices = new[] { 16, 18, 20, 22, 26, 30 };
    public static readonly IReadOnlyList<int> LineChoices = new[] { 4, 6, 8, 10, 12, 16 };
    public static readonly IReadOnlyList<int> PreviewChoices = new[] { 0, 1, 2, 3, 5 };

    /// <summary>Seconds a line stays in the folded preview; 0 = it stays until newer lines push it out.</summary>
    public static readonly IReadOnlyList<int> FadeChoices = new[] { 5, 10, 20, 30, 60, 0 };

    // ── values (defaults) ──

    /// <summary>Off: no chat at all, nothing is read. Others in the room can still talk to each other.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Chat during a run as well as in the waiting room.</summary>
    public bool InRun { get; set; } = true;

    /// <summary>
    /// Background opacity in percent: 0 transparent, 80 (default since #72: the game's text under the window no longer
    /// shows through, test-029), 100 opaque. Files from before #72 kept the old default 60: read as 80 (<see cref="Revision"/>).
    /// </summary>
    public int Opacity { get; set; } = 80;

    public int FontSize { get; set; } = 20;
    public ChatFont Font { get; set; } = ChatFont.Game;

    /// <summary>A dark outline around letters: readable on a transparent background.</summary>
    public bool Outline { get; set; } = true;

    public ChatWidth Width { get; set; } = ChatWidth.Medium;

    /// <summary>Lines the open window shows (its height).</summary>
    public int Lines { get; set; } = 8;

    public ChatCorner Corner { get; set; } = ChatCorner.BottomLeft;

    /// <summary>
    /// #214: where the open window was dragged to on the Lounge's screen, in the waiting room and in a run
    /// (<see cref="ChatSpot"/> as text); null = never dragged there, the usual place.
    /// </summary>
    public string? LoungeSpot { get; set; }

    public string? LobbySpot { get; set; }
    public string? RunSpot { get; set; }

    /// <summary>The window was dragged on at least one screen: <see cref="Corner"/> isn't where it is.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Moved => LoungeSpot != null || LobbySpot != null || RunSpot != null;

    public ChatSpot? SpotOn(ChatContext context) => ChatSpot.Parse(context switch
    {
        ChatContext.Lounge => LoungeSpot,
        ChatContext.Lobby => LobbySpot,
        _ => RunSpot,
    });

    public void SetSpot(ChatContext context, ChatSpot spot)
    {
        switch (context)
        {
            case ChatContext.Lounge: LoungeSpot = spot.ToString(); break;
            case ChatContext.Lobby: LobbySpot = spot.ToString(); break;
            default: RunSpot = spot.ToString(); break;
        }
    }

    /// <summary>Back to the usual place on every screen.</summary>
    public void ClearSpots() => LoungeSpot = LobbySpot = RunSpot = null;

    /// <summary>Lines shown for a moment while folded (0 = only the unread badge).</summary>
    public int PreviewLines { get; set; } = 3;

    public int FadeSeconds { get; set; } = 10;
    public bool Timestamps { get; set; }
    public ChatColor MyColor { get; set; } = ChatColor.Gold;

    /// <summary>Steam friends' names in Steam's friend blue.</summary>
    public bool MarkFriends { get; set; } = true;

    /// <summary>A star before the room host's name.</summary>
    public bool MarkHost { get; set; } = true;

    /// <summary>The sender's language and flag after their name (#77, the Lounge's name tag).</summary>
    public bool NameTags { get; set; } = true;

    /// <summary>Lines that mention my Steam name stand out.</summary>
    public bool HighlightMentions { get; set; } = true;

    /// <summary>A soft sound when a line arrives while folded.</summary>
    public bool Sound { get; set; } = true;

    /// <summary>The folded button flashes when a line arrives.</summary>
    public bool Flash { get; set; } = true;

    /// <summary>Steam's text filter (the player's own Steam chat-filter settings, the game's language).</summary>
    public bool Filter { get; set; } = true;

    public ChatEmoji Emoji { get; set; } = ChatEmoji.Show;
    public ChatKey OpenKey { get; set; } = ChatKey.T;

    /// <summary>#66 C: join the Lounge chat room on the Lounge screen (it stays through the waiting room, not into a run).</summary>
    public bool LoungeRoom { get; set; } = true;

    /// <summary>#66 C: the chat room's language (a game language code); null = my main language (<c>ProfileSettings</c>).</summary>
    public string? RoomLanguage { get; set; }

    /// <summary>
    /// #66 B: as a host of a public room, take questions from players who haven't joined ([Ask the Host]). Not used since
    /// #151: the room's own switch (<see cref="RoomChat"/>) decides, and the chat options no longer show it. Kept so a
    /// saved file reads back unchanged.
    /// </summary>
    public bool TakeQuestions { get; set; } = true;

    /// <summary>The options' revision: 0 = written before #72 (0.28.0). Every normalized copy carries <see cref="CurrentRevision"/>.</summary>
    public int Revision { get; set; }

    public const int CurrentRevision = 1;

    /// <summary>The default opacity before #72: a file from then that still has it gets the new default.</summary>
    private const int OldDefaultOpacity = 60;

    /// <summary>A copy with every value snapped to a known choice (null = defaults).</summary>
    public static ChatSettings Normalized(ChatSettings? s)
    {
        var d = new ChatSettings { Revision = CurrentRevision };
        if (s == null) return d;
        int opacity = Nearest(OpacityChoices, s.Opacity);
        if (s.Revision < 1 && opacity == OldDefaultOpacity) opacity = d.Opacity; // #72
        return new ChatSettings
        {
            Revision = CurrentRevision,
            Enabled = s.Enabled,
            InRun = s.InRun,
            Opacity = opacity,
            FontSize = Nearest(FontSizeChoices, s.FontSize),
            Font = Known(s.Font, d.Font),
            Outline = s.Outline,
            Width = Known(s.Width, d.Width),
            Lines = Nearest(LineChoices, s.Lines),
            Corner = Known(s.Corner, d.Corner),
            LoungeSpot = ChatSpot.Parse(s.LoungeSpot)?.ToString(),
            LobbySpot = ChatSpot.Parse(s.LobbySpot)?.ToString(),
            RunSpot = ChatSpot.Parse(s.RunSpot)?.ToString(),
            PreviewLines = Nearest(PreviewChoices, s.PreviewLines),
            FadeSeconds = FadeChoices.Contains(s.FadeSeconds) ? s.FadeSeconds : s.FadeSeconds <= 0 ? 0 : Nearest(FadeChoices.Where(f => f > 0).ToList(), s.FadeSeconds),
            Timestamps = s.Timestamps,
            MyColor = Known(s.MyColor, d.MyColor),
            MarkFriends = s.MarkFriends,
            MarkHost = s.MarkHost,
            NameTags = s.NameTags,
            HighlightMentions = s.HighlightMentions,
            Sound = s.Sound,
            Flash = s.Flash,
            Filter = s.Filter,
            Emoji = Known(s.Emoji, d.Emoji),
            OpenKey = Known(s.OpenKey, d.OpenKey),
            LoungeRoom = s.LoungeRoom,
            RoomLanguage = MemberLanguages.IsKnown(s.RoomLanguage) ? s.RoomLanguage : null,
            TakeQuestions = s.TakeQuestions,
        };
    }

    public ChatSettings Copy() => Normalized(this);

    /// <summary>The value a <see cref="OpacityChoices"/>-style list holds closest to <paramref name="value"/>.</summary>
    public static int Nearest(IReadOnlyList<int> choices, int value)
    {
        int best = choices[0];
        foreach (int c in choices)
        {
            if (Math.Abs(c - value) < Math.Abs(best - value)) best = c;
        }
        return best;
    }

    private static T Known<T>(T value, T fallback) where T : struct, Enum => Enum.IsDefined(value) ? value : fallback;

    /// <summary>How the window is called by opacity: 0 transparent, 100 opaque, in between translucent.</summary>
    public static string OpacityWord(int percent) => percent <= 0 ? "transparent" : percent >= 100 ? "opaque" : "translucent";
}
