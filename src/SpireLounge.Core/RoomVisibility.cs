namespace SpireLounge.Core;

/// <summary>Who can find a hosted room (design doc §3.4). The base game only knows <see cref="FriendsOnly"/>.</summary>
public enum RoomVisibility
{
    /// <summary>The game's own friends-only Steam lobby. No Lounge data. The default for every new lobby.</summary>
    FriendsOnly = 0,

    /// <summary>Public Steam lobby, in everyone's Lounge list (<c>sl.listed=1</c>), and joinable with its code.</summary>
    Lounge,

    /// <summary>Public Steam lobby left out of the list (<c>sl.listed=0</c>): only its code finds it.</summary>
    CodeOnly,
}

public static class RoomVisibilities
{
    /// <summary>Lounge and code-only rooms are public Steam lobbies; only friends-only ones stay private to friends.</summary>
    public static bool IsPublic(this RoomVisibility v) => v != RoomVisibility.FriendsOnly;

    /// <summary>The value of <see cref="LobbyKeys.Listed"/>: only Lounge rooms are in the list.</summary>
    public static bool IsListed(this RoomVisibility v) => v == RoomVisibility.Lounge;
}
