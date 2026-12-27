using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using SpireLounge.Chat;
using SpireLounge.Core.Chat;
using SpireLounge.Host;
using SpireLounge.Localization;

namespace SpireLounge.UI;

/// <summary>
/// What helps typing in the chat's text field (#215): the list of people on "@" (<see cref="MentionBox"/>,
/// <see cref="ChatMentionList"/>) and the emoji window with its button (<see cref="ChatEmojiPicker"/>). One of the two is
/// open at a time, over the lines and right above the text field — below it when the chat is at the top of the screen
/// (<see cref="ChatPopupPlace"/>). Both only write into the text field; sending stays the window's.
/// <para>Keys: the text field hears its input before Godot handles it (its <c>gui_input</c> signal), so what the open list
/// takes never reaches the field, nor the game (which turns only unhandled keys into its actions). While an input method
/// is composing, nothing is taken.</para>
/// <para>A colored name is one piece (<see cref="FieldNames"/>): the keys that would go into it or take a letter off it are
/// taken here too. Whatever is put in goes through the field's own editing, so its undo knows it.</para>
/// </summary>
internal sealed class ChatTyping
{
    public const string EmojiButtonName = "ChatEmojiButton";

    private readonly HBoxContainer _row;
    private readonly LineEdit _input;
    private readonly Action<string> _typed;
    private readonly Action _focusInput;
    private readonly MentionBox _box = new();
    private readonly ChatMentionList _list;
    private readonly ChatEmojiPicker _emoji;
    private readonly NButton _emojiButton;
    private readonly Label _emojiFace;
    private readonly ChatFieldCalls _calls;

    private Font? _font;
    private (ChatChannel? Channel, ChatContext Context) _openedOn;
    private bool _lookAsked;

    /// <summary>The Enter or Tab that chose a name is still held down: its repeats are the list's too (Tab's would move on to the next button).</summary>
    private bool _pickHeld;

    private bool _recentChanged;

    /// <summary>The tab the names in the field belong to.</summary>
    private ChatChannel? _namesFor;

    /// <summary>Where the cursor was at the last look, and whether the mouse was the last to move it.</summary>
    private int _caretWas;
    private bool _byMouse;

    /// <summary>The field had something to redo before its text changed.</summary>
    private bool _couldRedo;

    /// <summary>The field's own actions that a name answers (Godot's names; what keys they are on differs on a Mac).</summary>
    private static readonly (StringName Action, PieceKey Key)[] PieceKeys =
    {
        ("ui_text_backspace", PieceKey.Backspace),
        ("ui_text_backspace_word", PieceKey.BackspaceWord),
        ("ui_text_delete", PieceKey.Delete),
        ("ui_text_delete_word", PieceKey.DeleteWord),
        ("ui_text_caret_left", PieceKey.Left),
        ("ui_text_caret_word_left", PieceKey.WordLeft),
        ("ui_text_caret_right", PieceKey.Right),
        ("ui_text_caret_word_right", PieceKey.WordRight),
    };

    /// <summary>
    /// The ground of both popups. They lie over the chat, whose panel has the same color: a thin edge, and nothing of the
    /// lines behind shows through.
    /// </summary>
    public static Panel PopupPanel()
    {
        var ground = new StyleBoxFlat { BgColor = new Color(0.05f, 0.12f, 0.145f), BorderColor = new Color(0.36f, 0.58f, 0.60f), ShadowColor = new Color(0, 0, 0, 0.45f), ShadowSize = 6 };
        ground.SetCornerRadiusAll(8);
        ground.SetBorderWidthAll(2);
        var panel = new Panel { MouseFilter = Control.MouseFilterEnum.Ignore };
        panel.AddThemeStyleboxOverride("panel", ground);
        panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        return panel;
    }

    /// <summary>The selected row's highlight, as in the Lounge's list windows.</summary>
    public static StyleBoxFlat LitStrip()
    {
        var lit = new StyleBoxFlat { BgColor = UiKit.RowHoverTint, BorderColor = UiKit.Gold };
        lit.SetCornerRadiusAll(6);
        lit.SetBorderWidthAll(2);
        return lit;
    }

    /// <param name="root">The chat's root, with the window in it already: the popups go over the window.</param>
    /// <param name="row">The text field's row; the emoji button goes right after the field.</param>
    /// <param name="typed">The text was changed from here (the field tells a moment later).</param>
    /// <param name="focusInput">Puts the cursor back in the text field.</param>
    public ChatTyping(Control root, HBoxContainer row, LineEdit input, Vector2 buttonSize, Action<string> typed, Action focusInput)
    {
        _row = row;
        _input = input;
        _typed = typed;
        _focusInput = focusInput;

        _emojiButton = UiKit.TextButton("", buttonSize, primary: false, () => Later(ToggleEmoji), out _);
        _emojiButton.Name = EmojiButtonName;
        _emojiButton.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        _emojiFace = ChatEmojiPicker.EmojiLabel(ChatEmojis.Face, null, 24);
        _emojiButton.AddChild(_emojiFace);
        _emojiButton.Connect(NClickableControl.SignalName.Focused, Callable.From<NClickableControl>(_ => Hint.ShowTip(_emojiButton, LoungeText.Get("CHATSET.emoji"))));
        _emojiButton.Connect(NClickableControl.SignalName.Unfocused, Callable.From<NClickableControl>(_ => Hint.HideTip(_emojiButton)));
        _emojiButton.Connect(Node.SignalName.TreeExiting, Callable.From(() => Hint.HideTip(_emojiButton)));
        _emojiButton.Visible = false; // until the fonts were looked at (Opened)
        row.AddChild(_emojiButton);
        row.MoveChild(_emojiButton, input.GetIndex() + 1);

        _list = new ChatMentionList(Hover, i => Later(() => PickByMouse(i)));
        root.AddChild(_list.Root);
        _emoji = new ChatEmojiPicker(e => Later(() => PutEmoji(e)));
        root.AddChild(_emoji.Root);

        // The field draws itself again for every letter, cursor move and change of what the input method is composing:
        // the one signal for all three.
        input.Connect(CanvasItem.SignalName.Draw, Callable.From(LookSoon));
        input.Connect(LineEdit.SignalName.EditingToggled, Callable.From<bool>(_ => LookSoon()));
        input.Connect(LineEdit.SignalName.TextChanged, Callable.From<string>(_ => See()));
        _calls = new ChatFieldCalls(input, () =>
        {
            string text = See(), composing = Composing();
            int caret = Caret(text);
            return (text.Insert(caret, composing), _box.Names.Shown(caret, composing.Length));
        });
        ChatWindow.WindowMoved += PlaceOpen;
    }

    public bool ListOpen => _box.IsOpen;

    public bool EmojiOpen => _emoji.IsOpen;

    /// <summary>What the emoji window was opened for is gone: its tab, its screen (a run has other rules for the focus) or its button.</summary>
    private bool EmojiGone => _openedOn != (ChatSession.Current, ChatSession.Context) || !_emojiButton.IsVisibleInTree();

    private static void Later(Action action) => Callable.From(() =>
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            LoungeLog.Error("chat typing: " + e);
        }
    }).CallDeferred();

    // ───────────────────────────── with the window ─────────────────────────────

    /// <summary>The window is open: the emoji button shows when emoji do. Looks at the fonts the first time only.</summary>
    public void Refresh()
    {
        ChatSettings s = ChatSession.Settings;
        Font? font = ChatFonts.For(s.Font);
        if (!ReferenceEquals(font, _font)) CloseEmoji(); // drawn in the old one
        _font = font;
        if (s.Emoji != ChatEmoji.Remove) _emoji.Look(_font);
        _emojiButton.Visible = s.Emoji != ChatEmoji.Remove && _emoji.Face != null;
        if (_emoji.Face is { } face) _emojiFace.Text = face;
        if (_font != null) _emojiFace.AddThemeFontOverride(ThemeConstants.Label.Font, _font);
        if (EmojiGone) CloseEmoji();
        LookSoon();
    }

    /// <summary>
    /// Four times a second: what is open goes with its tab, and stays by the text field. People come, go and speak: the list
    /// and the colors go by them, also when the field has no reason to draw itself again.
    /// </summary>
    public void Tick()
    {
        if (EmojiOpen && EmojiGone) CloseEmoji();
        Look();
        PlaceOpen();
    }

    /// <summary>Folded, another tab, sent, or another window over the chat.</summary>
    public void Close()
    {
        if (_input.Text.Length == 0) _box.Forget();
        else _box.Close();
        _list.Hide();
        CloseEmoji();
    }

    /// <summary>Both go right above the text field, or below it. Also while the window is dragged (#214).</summary>
    public void PlaceOpen()
    {
        if (_list.Root.Visible) Place(_list.Root, _list.Size, atRight: false);
        if (_emoji.IsOpen) Place(_emoji.Root, _emoji.Size, atRight: true);
    }

    private void Place(Control popup, Vector2 size, bool atRight)
    {
        Rect2 field = _row.GetGlobalRect();
        Vector2 screen = popup.GetViewportRect().Size;
        ScreenBox at = ChatPopupPlace.Place(new ScreenBox(field.Position.X, field.Position.Y, field.End.X, field.End.Y), size.X, size.Y, screen.X, screen.Y, atRight);
        popup.Size = size;
        popup.GlobalPosition = new Vector2(at.X1, at.Y1);
    }

    // ───────────────────────────── the text field ─────────────────────────────

    /// <summary>The text field heard <paramref name="e"/> first. True = taken by the open list.</summary>
    public bool TakeInput(InputEvent e)
    {
        if (e is InputEventMouseButton b)
        {
            _byMouse = true;
            if (!b.Pressed) LookSoon(); // the cursor leaves a name once the button is up: a drag selects letters
            return false;
        }
        if (e is InputEventKey { Pressed: true }) _byMouse = false;
        if (e is InputEventKey { Pressed: true, Echo: false }) _pickHeld = false;
        if (KeyOf(e) is not { } key) return TakePiece(e);
        if (key == MentionKey.Accept && e.IsEcho()) return _pickHeld || ListOpen;
        Look(); // the letters of this very frame count too
        switch (_box.Key(key, _input.HasImeText()))
        {
            case MentionStep.Pick:
                _pickHeld = true;
                PutName(_box.Selected);
                return true;
            case MentionStep.Moved or MentionStep.Closed:
                ShowList();
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// The keyboard's own keys as they are (the game's actions can be bound to others, letters too); the game's actions only
    /// from a pad.
    /// </summary>
    private static MentionKey? KeyOf(InputEvent e)
    {
        if (e is InputEventKey k)
        {
            if (!k.Pressed || k.CtrlPressed || k.AltPressed || k.MetaPressed) return null;
            return k.Keycode switch
            {
                Key.Up => MentionKey.Up,
                Key.Down => MentionKey.Down,
                Key.Enter or Key.KpEnter => MentionKey.Accept,
                Key.Tab when !k.ShiftPressed => MentionKey.Accept,
                Key.Escape => MentionKey.Close,
                _ => null,
            };
        }
        if (e is InputEventMouse) return null;
        if (e.IsActionPressed(MegaInput.up)) return MentionKey.Up;
        if (e.IsActionPressed(MegaInput.down)) return MentionKey.Down;
        if (e.IsActionPressed(MegaInput.select)) return MentionKey.Accept;
        return e.IsActionPressed(MegaInput.cancel) ? MentionKey.Close : null;
    }

    private int Caret(string text) => ChatTyped.FromColumn(text, _input.CaretColumn);

    /// <summary>The letters an input method is composing at the cursor; the field's text doesn't have them yet.</summary>
    private string Composing() => _input.HasImeText() ? DisplayServer.ImeGetText() : "";

    /// <summary>
    /// The field as it is now goes to <see cref="_box"/>: its names, and whether the list is open. Nothing on the screen
    /// changes, so the field asks for it too while it draws itself. The names stay behind when the text goes to another tab,
    /// or its tab is gone.
    /// <para>The field doesn't say what changed its text. An undo leaves something to redo; a redo to the newest text leaves
    /// nothing, but there was something before.</para>
    /// </summary>
    private string See()
    {
        ChatChannel? channel = ChatSession.Current;
        if (!ReferenceEquals(_namesFor, channel)) _box.Names.Forget();
        _namesFor = channel;
        string text = _input.Text;
        bool canRedo = _input.HasRedo();
        _box.Look(text, Caret(text), Composing(),
            () => channel == null ? Array.Empty<MentionPerson>() : ChatPeople.In(channel),
            () => channel == null ? Array.Empty<ChatPerson>() : ChatPeople.Everyone(channel),
            open: channel is { Ended: false } && _input.IsEditing() && _input.IsVisibleInTree() && !_input.HasSelection(),
            undone: canRedo || _couldRedo);
        _couldRedo = canRedo;
        return text;
    }

    /// <summary>A key at a name. The rest, Shift with the arrows too, is the field's.</summary>
    private bool TakePiece(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true } || !_input.IsEditing() || _input.HasSelection() || _input.HasImeText()) return false;
        foreach ((StringName action, PieceKey key) in PieceKeys)
        {
            if (!e.IsActionPressed(action, allowEcho: true, exactMatch: true)) continue;
            string text = See();
            if (_box.Names.Key(key, Caret(text), () => _calls.WordStop(text, _input.CaretColumn, key == PieceKey.BackspaceWord)) is not { } made) return false;
            Put(made);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Changes the field as typing would: what differs is taken out and put in, as one step of its undo. (Setting its text
    /// would throw away everything there was to undo.)
    /// </summary>
    private void Put(ChatTyped typed)
    {
        string was = _input.Text;
        if (was != typed.Text)
        {
            (int from, int to, string put) = ChatTyped.Change(was, typed.Text);
            int column = ChatTyped.Column(was, from);
            _input.Deselect();
            _input.DeleteText(column, ChatTyped.Column(was, to));
            _input.CaretColumn = column;
            if (put.Length > 0) _input.InsertTextAtCaret(put);
            _typed(typed.Text);
        }
        _input.CaretColumn = ChatTyped.Column(typed.Text, typed.Caret);
        _caretWas = typed.Caret;
    }

    /// <summary>The cursor doesn't stay inside a name: a click puts it at the nearer end. True = it was moved.</summary>
    private bool Settle(string text)
    {
        if (_byMouse && Input.IsMouseButtonPressed(MouseButton.Left)) return false; // maybe a drag
        int caret = Caret(text), to = _box.Names.Settle(caret, _byMouse ? null : _caretWas);
        _caretWas = to;
        if (to == caret) return false;
        _input.CaretColumn = ChatTyped.Column(text, to);
        return true;
    }

    /// <summary>"@name" at the cursor, or in the selection's place, as if it was picked from the list (a chat line's name menu).</summary>
    public void Call(string name)
    {
        EndComposing(keep: true);
        CloseEmoji();
        string text = See();
        (int from, int to) = Selection(text);
        if (_box.Put(text, from, to, name) is { } made) Put(made);
        _focusInput();
    }

    private (int From, int To) Selection(string text)
    {
        int caret = Caret(text);
        return _input.HasSelection()
            ? (ChatTyped.FromColumn(text, _input.GetSelectionFromColumn()), ChatTyped.FromColumn(text, _input.GetSelectionToColumn()))
            : (caret, caret);
    }

    /// <summary>
    /// A click came while an input method was composing: its letters go in (<paramref name="keep"/>) or away, and it starts
    /// anew, so it doesn't bring them back.
    /// </summary>
    private void EndComposing(bool keep)
    {
        if (!_input.HasImeText()) return;
        if (keep) _input.ApplyIme();
        else _input.CancelIme();
        if (!_input.IsEditing()) return;
        _input.Unedit();
        _input.Edit();
    }

    // ───────────────────────────── "@" ─────────────────────────────

    private void LookSoon()
    {
        if (_lookAsked) return;
        _lookAsked = true;
        Later(() =>
        {
            _lookAsked = false;
            if (GodotObject.IsInstanceValid(_input)) Look();
        });
    }

    private void Look()
    {
        string text = See();
        if (_input.IsEditing() && !_input.HasSelection() && !_input.HasImeText() && Settle(text)) See();
        ShowList();
    }

    private void ShowList()
    {
        _calls.Refresh(); // a name has no color while the list is open for it
        if (!_box.IsOpen)
        {
            _list.Hide();
            return;
        }
        CloseEmoji();
        _list.Show(_box.Shown, _box.Selected, _font, Math.Clamp(ChatSession.Settings.FontSize, 18, 26));
        PlaceOpen();
    }

    private void Hover(int row)
    {
        if (row == _box.Selected) return;
        _box.Select(row);
        ShowList();
    }

    private void PickByMouse(int row)
    {
        PutName(row);
        _focusInput();
    }

    private void PutName(int row)
    {
        EndComposing(keep: false); // they are the start of the name
        string text = _input.Text; // not looked at anew: the rows are those of the letters just taken away
        if (_box.Pick(text, Caret(text), row) is { } made) Put(made);
        ShowList();
    }

    // ───────────────────────────── emoji ─────────────────────────────

    private void ToggleEmoji()
    {
        if (EmojiOpen) CloseEmoji();
        else OpenEmoji();
        if (!ChatWindow.PadMode) _focusInput(); // the click took the cursor out of the field
    }

    private void OpenEmoji()
    {
        if (!_emojiButton.IsVisibleInTree()) return;
        _box.Dismiss(_input.Text, Caret(_input.Text)); // else it opens again as soon as the cursor is back
        _list.Hide();
        _openedOn = (ChatSession.Current, ChatSession.Context);
        // In a run the chat stays out of the pad's way (#96): the button can't take the focus there, nor can the cells.
        bool forPad = ChatWindow.PadMode && _emojiButton.FocusMode == Control.FocusModeEnum.All;
        _emoji.Open(_font, ChatEmojis.Read(LoungeSettings.Current.RecentEmoji), forPad);
        PlaceOpen();
    }

    public void CloseEmoji()
    {
        if (!EmojiOpen) return;
        bool focusWasHere = _emoji.Root.GetViewport()?.GuiGetFocusOwner() is { } owner && _emoji.Root.IsAncestorOf(owner);
        _emoji.Close();
        if (_recentChanged) LoungeSettings.Current.Save();
        _recentChanged = false;
        if (focusWasHere) Later(() => { if (_emojiButton.IsVisibleInTree() && _emojiButton.FocusMode != Control.FocusModeEnum.None) _emojiButton.GrabFocus(); });
    }

    /// <summary>At the cursor, or in the selection's place. The window stays open for the next one.</summary>
    private void PutEmoji(string emoji)
    {
        EndComposing(keep: true); // a Korean word's last letter is still composing when the mouse goes for an emoji
        string text = See();
        (int from, int to) = Selection(text);
        if (ChatTyped.Replace(text, from, to, emoji) is { } made)
        {
            Put(made);
            LoungeSettings.Current.RecentEmoji = ChatEmojis.Write(ChatEmojis.Use(ChatEmojis.Read(LoungeSettings.Current.RecentEmoji), emoji));
            _recentChanged = true;
        }
        if (!ChatWindow.PadMode) _focusInput();
    }

    // ───────────────────────────── for the autotest kit ─────────────────────────────

    /// <summary>What is open and what is in it (kit "chat").</summary>
    public (bool List, IReadOnlyList<MentionPerson> People, int Selected, string Query, bool Button, bool Emoji, int Drawn, IReadOnlyList<string> Missing, IReadOnlyList<string> Recent) Describe() =>
        (_box.IsOpen && _list.Root.IsVisibleInTree(), _box.Shown, _box.Selected, _box.Query, _emojiButton.IsVisibleInTree(), EmojiOpen && _emoji.Root.IsVisibleInTree(),
            _emoji.Drawn.Count, _emoji.Missing, ChatEmojis.Read(LoungeSettings.Current.RecentEmoji));

    /// <summary>The names colored in the text field, those of them that call me, and the ones that are one piece (kit "chat").</summary>
    public (string Called, string CalledMe, string Pieces) DescribeField()
    {
        string text = See();
        (string all, string me) = _calls.Describe();
        return (all, me, string.Join("|", _box.Names.All.Select(p => text.Substring(p.Start, p.Length))));
    }

    /// <summary>Where the open one is; null = neither is.</summary>
    public Rect2? OpenBox => _list.Root.IsVisibleInTree() ? _list.Root.GetGlobalRect() : _emoji.Root.IsVisibleInTree() ? _emoji.Root.GetGlobalRect() : null;
}
