using System;
using Godot;
using SpireLounge.Chat;
using SpireLounge.Core.Chat;

namespace SpireLounge.UI;

/// <summary>
/// Drags the open chat window with the left mouse button (#214): by its free part from the top edge down to the end of
/// the tabs (the title and the hint's words too; buttons, tabs and "?" keep their click). It works on the window's own
/// input: while the button is down Godot sends every move and the release there, also from outside the window, and a
/// release of its own when the window is hidden or the game loses the mouse. The place is saved once, on the release.
/// </summary>
internal sealed class ChatMover
{
    private readonly Control _root;
    private readonly Control _window;
    private readonly Func<float> _gripBottom;
    private readonly ChatDrag _drag = new();
    private readonly ChatMouseHold _hold = new();
    private readonly Func<Rect2?> _popup;
    private readonly Action _moved;
    private ChatContext _context;
    private ChatSpot _spot;

    /// <param name="gripBottom">Where the part to drag it by ends, from the window's top.</param>
    /// <param name="popup">The "@" list or the emoji window over the chat (#215), null = neither is open. A press on it is the chat's too.</param>
    /// <param name="moved">The window is at another place while it is dragged: the popup goes along.</param>
    public ChatMover(Control root, Control window, Func<float> gripBottom, Func<Rect2?> popup, Action moved)
    {
        _root = root;
        _window = window;
        _gripBottom = gripBottom;
        _popup = popup;
        _moved = moved;
        window.Connect(Control.SignalName.GuiInput, Callable.From<InputEvent>(OnInput));
    }

    /// <summary>The window's place while it is being dragged on this screen, else <paramref name="placed"/>.</summary>
    public ChatRect Place(ChatRect placed, ChatContext context) =>
        _drag.Moving && context == _context ? _spot.Rect(placed.Width, placed.Height) : placed;

    private void OnInput(InputEvent e)
    {
        try
        {
            switch (e)
            {
                case InputEventMouseButton { ButtonIndex: MouseButton.Left } b when !b.Pressed:
                    End();
                    break;
                case InputEventMouseButton { ButtonIndex: MouseButton.Left } b when b.Position.Y < _gripBottom():
                    _context = ChatSession.Context;
                    _drag.Press(b.GlobalPosition.X, b.GlobalPosition.Y, _window.Position.X, _window.Position.Y);
                    break;
                case InputEventMouseMotion m when _drag.Held && !LeftDown(m):
                    End(); // the release went somewhere else
                    break;
                case InputEventMouseMotion m when _drag.Held:
                    if (_drag.Move(m.GlobalPosition.X, m.GlobalPosition.Y) is { } to) MoveTo(to.Left, to.Top);
                    break;
                case InputEventMouseMotion m:
                    Cursor(m.Position.Y < _gripBottom());
                    break;
            }
        }
        catch (Exception ex)
        {
            _drag.End();
            LoungeLog.Error("chat: dragging the window failed: " + ex);
        }
    }

    private void Cursor(bool grip)
    {
        Control.CursorShape shape = grip ? Control.CursorShape.Move : Control.CursorShape.Arrow;
        if (_window.MouseDefaultCursorShape != shape) _window.MouseDefaultCursorShape = shape;
    }

    private void MoveTo(float left, float top)
    {
        Vector2 size = _window.Size, screen = _root.Size;
        _spot = ChatSpot.At(left, top, size.X, size.Y, screen.X, screen.Y);
        // Its position alone: the lines inside are not laid out again on every move. The anchors follow with End.
        ScreenBox at = _spot.Rect(size.X, size.Y).On(screen.X, screen.Y);
        _window.Position = new Vector2(at.X1, at.Y1);
        _moved();
    }

    /// <summary>
    /// Ends a drag where the window is now and keeps the place for the screen it began on: the release, or the window
    /// folds or its screen changes with the button still down.
    /// </summary>
    public void End()
    {
        if (!_drag.End()) return;
        ChatSettings s = ChatSession.Settings.Copy();
        s.SetSpot(_context, _spot);
        LoungeLog.Info($"chat: window dragged to {_spot} ({_context})");
        ChatSession.SaveSettings(s);
    }

    /// <summary>The screen is <paramref name="context"/> now: a drag that began on another one ends.</summary>
    public void OnScreen(ChatContext context)
    {
        if (_drag.Held && context != _context) End();
    }

    /// <summary>
    /// Whether <paramref name="e"/> belongs to a press inside the open window or its popup and must not reach the run's card play,
    /// targeting and map drawing, which read the mouse ahead of the window (<see cref="Patches.ChatMousePatch"/>).
    /// </summary>
    public bool Keeps(InputEvent e) => e switch
    {
        InputEventMouseMotion m => _hold.Held && _hold.Motion(m.GetInstanceId(), LeftDown(m)),
        InputEventMouseButton { ButtonIndex: MouseButton.Left } b => _hold.Button(b.GetInstanceId(), b.Pressed, b.Pressed && Inside(b.Position)),
        _ => false,
    };

    /// <summary>The button itself too: Godot sends moves of its own, without buttons, when what is under the mouse goes or changes its cursor.</summary>
    private static bool LeftDown(InputEventMouseMotion m) => (m.ButtonMask & MouseButtonMask.Left) != 0 || Input.IsMouseButtonPressed(MouseButton.Left);

    private bool Inside(Vector2 at) => _window.IsVisibleInTree() && (_window.GetGlobalRect().HasPoint(at) || _popup() is { } popup && popup.HasPoint(at));
}
