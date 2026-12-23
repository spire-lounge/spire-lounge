using SpireLounge.Game;

namespace SpireLounge.Core;

// The mod-side half of Core/PendingJoin.cs (same assembly in the mod build; the Core tests don't see it).
public sealed partial record PendingJoin
{
    /// <summary>
    /// The room to ask about that the last session left for this start. Null when there
    /// is none, it expired, or a Steam invite goes elsewhere. Expiry is checked here; whether the
    /// loaded mods match <see cref="ExpectedModHash"/> is the caller's check.
    /// </summary>
    public static PendingJoin? Peek() => FromNote(AfterRestartStore.Peek(Kind));

    /// <summary>The question was answered, or there is nothing left to ask: the next start doesn't ask again.</summary>
    public static void Forget() => AfterRestartStore.Take(Kind);
}
