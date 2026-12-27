using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;
using SpireLounge.Core.Chat;

namespace SpireLounge.UI;

/// <summary>
/// "@name" in the chat's text field, in the colors a sent line has (#215). A <c>LineEdit</c> has one color for its whole
/// text, so the name is drawn over it: right after the field drew itself (its <c>draw</c> signal), at the places it drew
/// its letters. Those are found as the field finds them (Godot 4.5's <c>LineEdit</c>: the same text shaped the same way,
/// its scroll, its margins; what doesn't fit whole isn't drawn), with the letters an input method is composing. Which
/// names are colored is <see cref="FieldNames"/>' to say. The field draws itself for a letter, the cursor and a change of
/// size, so nothing is worked out in between.
/// </summary>
internal sealed class ChatFieldCalls
{
    private readonly record struct Letter(Rid Font, long Size, long Index, Vector2 Offset, float X, float Advance, int Start, int End);

    private readonly LineEdit _input;
    private readonly Func<(string Text, IReadOnlyList<NameSpan> Spans)> _look;

    private readonly List<Letter> _letters = new();
    private float _height, _ascent;
    private (string Text, Font? Font, int Size) _shaped;
    private bool _failed;

    /// <param name="look">The field's text as it shows now, and the names to color in it.</param>
    public ChatFieldCalls(LineEdit input, Func<(string Text, IReadOnlyList<NameSpan> Spans)> look)
    {
        _input = input;
        _look = look;
        input.Connect(CanvasItem.SignalName.Draw, Callable.From(Draw));
    }

    /// <summary>The field's text as it shows, and whom it calls.</summary>
    public (string Text, IReadOnlyList<NameSpan> Spans) Shown { get; private set; } = ("", Array.Empty<NameSpan>());

    /// <summary>The names may be others though the field didn't change: people came or left, the "@" list closed.</summary>
    public void Refresh()
    {
        if (!_failed && !_look().Spans.SequenceEqual(Shown.Spans)) _input.QueueRedraw();
    }

    /// <summary>Where the field would stop erasing a word, as an index into its text: it keeps its text server's words to itself.</summary>
    public int WordStop(string text, int column, bool left)
    {
        TextServer server = TextServerManager.GetPrimaryInterface();
        Rid shaped = Shaped(server, text);
        try
        {
            return ChatTyped.FromColumn(text, ChatTyped.WordStop(server.ShapedTextGetWordBreaks(shaped), column, ChatTyped.Column(text, text.Length), left));
        }
        finally
        {
            server.FreeRid(shaped);
        }
    }

    /// <summary>The text laid out as the field does it; to be freed.</summary>
    private Rid Shaped(TextServer server, string text)
    {
        Font font = _input.GetThemeFont("font");
        Rid shaped = server.CreateShapedText();
        server.ShapedTextAddString(shaped, text, font.GetRids(), _input.GetThemeFontSize("font_size"), font.GetOpentypeFeatures(), _input.Language);
        return shaped;
    }

    private void Draw()
    {
        if (_failed) return;
        try
        {
            Shown = _look();
            if (Shown.Spans.Count > 0 && _input.Alignment == HorizontalAlignment.Left && _input.RightIcon == null && !_input.IsLayoutRtl()) DrawNames();
        }
        catch (Exception e)
        {
            _failed = true; // the field works without it
            LoungeLog.Error("chat: coloring a name in the text field failed: " + e);
        }
    }

    private void DrawNames()
    {
        TextServer server = TextServerManager.GetPrimaryInterface();
        Shape(server);
        StyleBox style = _input.GetThemeStylebox("normal");
        float left = (int)style.GetMargin(Side.Left), right = (int)(_input.Size.X - style.GetMargin(Side.Right));
        float top = (int)(style.GetOffset().Y + (_input.Size.Y - style.GetMinimumSize().Y - _height) / 2);
        float scrolled = left + _input.GetScrollOffset();
        Rid canvas = _input.GetCanvasItem();
        foreach (NameSpan span in Shown.Spans)
        {
            int from = ChatTyped.Column(Shown.Text, span.Start), to = ChatTyped.Column(Shown.Text, span.End);
            List<Letter> letters = _letters.Where(l => l.Start >= from && l.End <= to).ToList();
            if (letters.Count == 0) continue;
            float x1 = Math.Max(left, scrolled + letters.Min(l => l.X)), x2 = Math.Min(right, scrolled + letters.Max(l => l.X + l.Advance));
            if (x2 <= x1) continue;
            _input.DrawStyleBox(ChatCalls.GroundOf(span), new Rect2(x1, top, x2 - x1, _height));
            foreach (Letter l in letters)
            {
                float x = scrolled + l.X;
                if (!l.Font.IsValid || MathF.Ceiling(x) < left || x + l.Advance > right) continue;
                server.FontDrawGlyph(l.Font, canvas, l.Size, new Vector2(x, top + _ascent) + l.Offset, l.Index, ChatCalls.TextOf(span));
            }
        }
    }

    /// <summary>The field's letters and how far each is from the text's start; only for another text, font or size.</summary>
    private void Shape(TextServer server)
    {
        Font font = _input.GetThemeFont("font");
        int size = _input.GetThemeFontSize("font_size");
        if (_shaped == (Shown.Text, font, size)) return;
        _letters.Clear();
        Rid shaped = Shaped(server, Shown.Text);
        try
        {
            float x = 0;
            foreach (Godot.Collections.Dictionary g in server.ShapedTextGetGlyphs(shaped))
            {
                float advance = g["advance"].AsSingle();
                for (int i = Math.Max(1, g["repeat"].AsInt32()); i > 0; i--)
                {
                    _letters.Add(new Letter(g["font_rid"].AsRid(), g["font_size"].AsInt64(), g["index"].AsInt64(), g["offset"].AsVector2(), x, advance, g["start"].AsInt32(), g["end"].AsInt32()));
                    x += advance;
                }
            }
            _height = server.ShapedTextGetSize(shaped).Y;
            _ascent = (float)server.ShapedTextGetAscent(shaped);
            _shaped = (Shown.Text, font, size);
        }
        finally
        {
            server.FreeRid(shaped);
        }
    }

    /// <summary>For the autotest kit: "@Ann|@Bob" as colored in the field, and which of them call me.</summary>
    public (string All, string Me) Describe()
    {
        var all = new StringBuilder();
        var me = new StringBuilder();
        foreach (NameSpan s in Shown.Spans)
        {
            string name = Shown.Text.Substring(s.Start, s.Length);
            all.Append(all.Length > 0 ? "|" : "").Append(name);
            if (s.Me) me.Append(me.Length > 0 ? "|" : "").Append(name);
        }
        return (all.ToString(), me.ToString());
    }
}
