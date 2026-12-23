namespace SpireLounge.Core.Chat;

/// <summary>
/// When the Lounge chat room moves to another language (#121). Turning a language choice with ◀ ▶ (the chat
/// settings' room language, the profile's main language) passes every language on the way; moving at each one
/// searched, made and left a Steam lobby per language. The room moves only once the wanted language has stayed the
/// same for <see cref="WaitMs"/>; the setting itself is saved and shown at once. A choice made in one press (the chat
/// tab's language list) moves at once (<see cref="Now"/>).
/// </summary>
public sealed class LanguageSettle
{
    /// <summary>
    /// How long the wanted language must stay the same before the room moves. A player turning ◀ ▶ presses about
    /// every 0.2–0.5 s; a second covers the pauses while reading each label, and a move a second late is not noticed.
    /// </summary>
    public const long WaitMs = 1000;

    private string? _seen;
    private long _changedAt;

    /// <summary>A change is waiting for <see cref="WaitMs"/> to pass.</summary>
    public bool Waiting { get; private set; }

    /// <summary>
    /// Called each tick with the language the room should be: that language when it has settled, null while it is
    /// still changing. The first look is settled (the language the player came in with is not a change).
    /// </summary>
    public string? Settled(string wanted, long nowMs)
    {
        if (_seen == null)
        {
            _seen = wanted;
            return wanted;
        }
        if (wanted != _seen)
        {
            _seen = wanted;
            _changedAt = nowMs;
            Waiting = true;
        }
        if (Waiting && nowMs - _changedAt < WaitMs) return null;
        Waiting = false;
        return wanted;
    }

    /// <summary>A choice made in one press: <paramref name="wanted"/> is settled now, without the wait.</summary>
    public void Now(string wanted)
    {
        _seen = wanted;
        Waiting = false;
    }
}
