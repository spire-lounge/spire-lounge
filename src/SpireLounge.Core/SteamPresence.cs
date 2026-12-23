namespace SpireLounge.Core;

/// <summary>
/// The host's own Steam status and friends-only rooms (#48, test-019 A2). Steam shows an Invisible (or Offline) player
/// to friends as offline, without the game they play, so the game's Join Friend screen and the Lounge's friend rooms
/// (#24), which both find rooms through that status, don't show the room. An invite, a Lounge room and a room code
/// still work. Values are Steam's <c>EPersonaState</c>.
/// </summary>
public static class SteamPresence
{
    public const int Offline = 0;
    public const int Online = 1;
    public const int Busy = 2;
    public const int Away = 3;
    public const int Snooze = 4;
    public const int LookingToTrade = 5;
    public const int LookingToPlay = 6;
    public const int Invisible = 7;

    /// <summary>True when friends can't see this player's game, so a friends-only room can't be found from a friend list.</summary>
    public static bool HidesFromFriends(int personaState) => personaState == Invisible || personaState == Offline;
}
