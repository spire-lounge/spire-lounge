namespace SpireLounge.Core;

/// <summary>
/// Which Steam friend relationships mean "this player blocked them" (design doc §7.2): their rooms never show, in the
/// list, friends' rooms (#24), quick join (#25) or a code search. The values are Steamworks' EFriendRelationship.
/// </summary>
public static class SteamBlock
{
    /// <summary>k_EFriendRelationshipBlocked: an ignored friend invite, not a block of the person.</summary>
    public const int DeclinedInvite = 1;

    /// <summary>k_EFriendRelationshipIgnored: the player blocked this user.</summary>
    public const int Ignored = 5;

    /// <summary>k_EFriendRelationshipIgnoredFriend: the player blocked a friend (still on the list, blocked).</summary>
    public const int IgnoredFriend = 6;

    public static bool IsBlocked(int relationship) => relationship is Ignored or IgnoredFriend;
}
