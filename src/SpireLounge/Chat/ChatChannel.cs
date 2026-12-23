using SpireLounge.Core;
using SpireLounge.Core.Chat;
using SpireLounge.Localization;

namespace SpireLounge.Chat;

/// <summary>
/// One conversation in the chat window (#66): a tab with its own Steam lobby, lines and flood guard. The room chat
/// (#64) is one; "ask the host" (B, <see cref="AskSession"/>) and the Lounge chat room (C, <see cref="LoungeChatSession"/>)
/// are the others. Main thread only.
/// </summary>
internal sealed class ChatChannel
{
    public ChatChannel(ChatChannelKind kind)
    {
        Kind = kind;
    }

    public ChatChannelKind Kind { get; }

    /// <summary>The Steam lobby the lines go to and come from; 0 = none (not joined yet, or this conversation ended).</summary>
    public ulong Lobby { get; set; }

    public ChatLog Log { get; } = new();

    public ChatFloodGuard Flood { get; } = new();

    // ── ask the host (B) ──

    /// <summary>This player hosts the room the questions are about (their own ask lobby).</summary>
    public bool IAmHost { get; init; }

    /// <summary>The game lobby asked about (a guest's), or the host's own.</summary>
    public ulong RoomLobby { get; init; }

    /// <summary>The room's host (a guest's ask: only the host's Kick / Closed lines count).</summary>
    public ulong RoomHost { get; init; }

    /// <summary>The room's title as the list showed it (a guest's tab).</summary>
    public string RoomTitle { get; init; } = "";

    /// <summary>The host sent these people away from the ask lobby: their lines are dropped, and they are sent away again.</summary>
    public KickList SentAway { get; } = new();

    /// <summary>No tab for now: the host's own ask lobby before anyone came to ask (nothing to read there).</summary>
    public bool Hidden { get; set; }

    /// <summary>The conversation ended (host closed it, sent me away, left): lines stay readable, nothing can be sent.</summary>
    public bool Ended { get; set; }

    /// <summary>#85: the "Connecting..." note while joining the ask lobby; it goes once joined (or failed).</summary>
    public long ConnectingNote { get; set; }

    /// <summary>#151: a guest's ask lobby — when the host was first seen not owning it (ms, -1 = they own it).</summary>
    public long HostLostAtMs { get; set; } = -1;

    // ── the chat room (C) ──

    /// <summary>The chat room's language (a game language code).</summary>
    public string Language { get; set; } = "";

    /// <summary>Lines this channel dropped as "from someone sent away" (the host's ask lobby).</summary>
    public int DroppedSentAway { get; set; }

    /// <summary>The tab's text.</summary>
    public string TabText() => Kind switch
    {
        ChatChannelKind.Ask when IAmHost => LoungeText.Get("ROOMCHAT.tab.questions"),
        ChatChannelKind.Ask => LoungeText.Get("ROOMCHAT.tab.ask"),
        ChatChannelKind.Lounge => LoungeText.Format("ROOMCHAT.tab.lounge", ("lang", MemberLanguages.Label(Language))),
        _ => LoungeText.Get("ROOMCHAT.tab.room"),
    };

    /// <summary>The window's title for this tab.</summary>
    public string Title() => Kind switch
    {
        ChatChannelKind.Ask when IAmHost => LoungeText.Get("ROOMCHAT.title.questions"),
        // A room title is up to 40 characters: the header keeps room for its buttons.
        ChatChannelKind.Ask => LoungeText.Format("ROOMCHAT.title.ask", ("room", TitleShort())),
        ChatChannelKind.Lounge => LoungeText.Format("ROOMCHAT.title.lounge", ("lang", MemberLanguages.Label(Language))),
        _ => LoungeText.Get("CHAT.title"),
    };

    private const int TitleChars = 14;

    private string TitleShort() => TextSanitizer.TextLength(RoomTitle) <= TitleChars
        ? RoomTitle
        : TextSanitizer.TruncateTextElements(RoomTitle, TitleChars - 1) + "…";

    public override string ToString() => $"{Kind}{(IAmHost ? " (host)" : "")} lobby {Lobby}";
}
