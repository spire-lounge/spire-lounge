namespace SpireLounge.Core;

/// <summary>
/// Whether a character pick the host's rule refused says why in a hover tip (#187). The game takes a button's tip away
/// only when the button stops being "on" (the mouse or the focus leaves it, it is disabled, or its screen hides), so a
/// tip opened while the button isn't on is never taken away. That is what happened to a player joining a rule room: the
/// game picks a character by itself before it shows the lobby screen, the rule refused it, and the tip stayed up to the
/// main menu, since lobby screens are hidden when closed, not freed. A pick nobody pressed is refused without words.
/// </summary>
public static class RefusedPickTip
{
    /// <param name="on">The game's own state of the button: the mouse or the focus is on it. Null when it can't be read.</param>
    /// <param name="visible">The button is on screen (its lobby screen is shown).</param>
    /// <param name="focused">The button has the input focus; stands in for <paramref name="on"/> when that is null.</param>
    public static bool Shows(bool? on, bool visible, bool focused) => visible && (on ?? focused);
}
