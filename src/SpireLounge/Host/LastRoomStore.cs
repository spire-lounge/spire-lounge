using System;
using SpireLounge.Core;

namespace SpireLounge.Host;

/// <summary>
/// The last room opened from [Host a Room] (#205), in the Lounge's settings file: written when the room opens and when
/// the host changes one of its values, read when [Host a Room] opens.
/// </summary>
internal static class LastRoomStore
{
    /// <summary>The remembered room, or null when there is none (or it can't be read).</summary>
    public static LastRoom? Current => LastRooms.Read(LoungeSettings.Current.LastRoom);

    /// <summary>Remembers <paramref name="room"/>; the file is written only when it differs.</summary>
    public static void Save(LastRoom room)
    {
        if (room.Equals(Current)) return;
        LoungeSettings.Current.LastRoom = LastRooms.Write(room);
        LoungeSettings.Current.Save();
    }

    /// <summary>One value of the remembered room changed; the others stay as they are.</summary>
    public static void Change(Func<LastRoom, LastRoom> change) => Save(change(Current ?? LastRoom.Default));
}
