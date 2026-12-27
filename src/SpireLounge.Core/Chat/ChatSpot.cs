using System;
using System.Globalization;

namespace SpireLounge.Core.Chat;

/// <summary>
/// Where the player dragged the open chat window to (#214): its share of the screen's room beside it — 0 = against the
/// left / top edge, 1 = against the right / bottom one. Whatever the resolution, the aspect ratio or the window's own
/// size becomes, the window is wholly on the screen, and one put against an edge stays against it. (A place in pixels
/// loses the window: other games' players find it off the screen after a change of resolution.)
/// </summary>
public readonly record struct ChatSpot(double X, double Y)
{
    private const string Format = "0.####"; // a fifth of a pixel on a 1920 wide screen

    /// <summary>The spot of a window whose top-left corner is dragged to this point; past an edge, it stays at the edge.</summary>
    public static ChatSpot At(float left, float top, float width, float height, float screenWidth, float screenHeight) =>
        new(Share(left, screenWidth - width), Share(top, screenHeight - height));

    private static double Share(float at, float room) => room > 0 && float.IsFinite(at) ? Math.Clamp(at / (double)room, 0, 1) : 0;

    /// <summary>
    /// The window there. The anchor is the spot itself and the offset takes back the same share of the window, so Godot
    /// keeps it in place when the screen changes: nothing has to run for it.
    /// </summary>
    public ChatRect Rect(float width, float height) => new((float)X, (float)Y, (float)(-X * width), (float)(-Y * height), width, height);

    /// <summary>As the settings file keeps it: "0.25 1".</summary>
    public override string ToString() => X.ToString(Format, CultureInfo.InvariantCulture) + " " + Y.ToString(Format, CultureInfo.InvariantCulture);

    /// <summary>Null (the usual place) for no spot and for anything that isn't one.</summary>
    public static ChatSpot? Parse(string? text)
    {
        string[] parts = text?.Split(' ') ?? Array.Empty<string>();
        return parts.Length == 2 && Number(parts[0]) is { } x && Number(parts[1]) is { } y ? new ChatSpot(x, y) : null;
    }

    private static double? Number(string text) =>
        double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double n) && n is >= 0 and <= 1 ? n : null;
}

/// <summary>
/// The open chat window under the mouse (#214): pressed on its title bar, it follows the pointer after
/// <see cref="Threshold"/>, so a plain click never moves it. Points are game units.
/// </summary>
public sealed class ChatDrag
{
    public const float Threshold = 6;

    private float _fromX, _fromY, _left, _top;

    /// <summary>The button went down on the title bar and is not up yet.</summary>
    public bool Held { get; private set; }

    /// <summary>Held, and moved far enough to be a drag.</summary>
    public bool Moving { get; private set; }

    /// <summary>The button goes down at (<paramref name="x"/>, <paramref name="y"/>) on the window whose corner is at <paramref name="left"/>, <paramref name="top"/>.</summary>
    public void Press(float x, float y, float left, float top)
    {
        (_fromX, _fromY, _left, _top) = (x, y, left, top);
        Held = true;
        Moving = false;
    }

    /// <summary>Where the window's corner goes; null while it stays.</summary>
    public (float Left, float Top)? Move(float x, float y)
    {
        if (!Held) return null;
        float dx = x - _fromX, dy = y - _fromY;
        if (!Moving && dx * dx + dy * dy < Threshold * Threshold) return null;
        Moving = true;
        return (_left + dx, _top + dy);
    }

    /// <summary>The button is up, or the window goes away. True: the window was moved.</summary>
    public bool End()
    {
        bool moved = Moving;
        Held = Moving = false;
        return moved;
    }
}

/// <summary>
/// Which mouse events a run's card play, targeting and map drawing don't get (#214): those read the mouse before the
/// screen's controls do, so a window dragged over the map with the pencil on would draw a line, for everyone. Kept from
/// them is one press of the left button inside the open chat window, with its moves and its release. A press that began
/// outside is the game's to the end, also when it crosses the chat or ends on it (a card being dragged).
/// <para>Each of them asks about the same event, so an event has one answer (<c>id</c>: Godot's instance id).</para>
/// <para>After a switch to another window with the button down, no release may come and the button counts as down until
/// the next press: its moves are kept until then. Nothing of the game's waits for them: the press never reached it.</para>
/// </summary>
public sealed class ChatMouseHold
{
    private ulong _lastId;
    private bool _lastKept;

    /// <summary>A press inside the chat window is down.</summary>
    public bool Held { get; private set; }

    /// <summary>The left button went down or up. True: not for the game.</summary>
    public bool Button(ulong id, bool pressed, bool insideChat)
    {
        if (id == _lastId) return _lastKept;
        bool kept = pressed ? insideChat : Held;
        Held = pressed && insideChat;
        return Answer(id, kept);
    }

    /// <summary>The mouse moved, with the left button down or up. True: not for the game.</summary>
    public bool Motion(ulong id, bool leftDown)
    {
        if (id == _lastId) return _lastKept;
        if (!leftDown) Held = false; // no release came here
        return Answer(id, Held);
    }

    private bool Answer(ulong id, bool kept)
    {
        (_lastId, _lastKept) = (id, kept);
        return kept;
    }
}

/// <summary>
/// The room detail's table beside the open chat window (#96, #214): it gives up the side the window is on, as long as
/// <see cref="MinTable"/> is left for its columns; a window in the middle leaves no such side, and lies over it.
/// </summary>
public static class TableBesideChat
{
    public const float MinTable = 720;
    public const float Gap = 12;

    /// <summary>What the table leaves free at its left and right for a window that spans <paramref name="windowLeft"/> to <paramref name="windowRight"/>.</summary>
    public static (int Left, int Right) Reserve(float tableLeft, float tableRight, float windowLeft, float windowRight)
    {
        if (windowLeft >= tableRight || windowRight <= tableLeft) return (0, 0);
        if (windowLeft - Gap - tableLeft >= MinTable) return (0, (int)Math.Ceiling(tableRight - windowLeft + Gap));
        if (tableRight - windowRight - Gap >= MinTable) return ((int)Math.Ceiling(windowRight - tableLeft + Gap), 0);
        return (0, 0);
    }
}
