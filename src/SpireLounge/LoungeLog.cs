using MegaCrit.Sts2.Core.Logging;
using SpireLounge.Core;

namespace SpireLounge;

/// <summary>
/// Writes to the game's godot.log with a "[SpireLounge]" prefix (design doc §7.4). Lobby ids are cut to their last
/// four digits on the way (#132, <see cref="LogMask"/>): a code-only room is open to anyone with its lobby id.
/// </summary>
internal static class LoungeLog
{
    private const string Tag = "[SpireLounge] ";

    public static void Info(string message) => Log.Info(Tag + LogMask.Lobbies(message));

    public static void Warn(string message) => Log.Warn(Tag + LogMask.Lobbies(message));

    public static void Error(string message) => Log.Error(Tag + LogMask.Lobbies(message));
}
