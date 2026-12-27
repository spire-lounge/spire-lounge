using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.addons.mega_text;
using SpireLounge.Core.Chat;

namespace SpireLounge.UI;

/// <summary>
/// "@name" in a chat line, in a color of its own (#215): blue on a light ground for somebody else, gold for me. The line
/// stays the plain label it was, wrapped and as high as before; the name is drawn once more over its own letters, clipped
/// to their place (<c>Label.GetCharacterBounds</c>). A name on two lines has a piece on each. A piece can be pressed: it
/// opens that person's name menu. The text is a stranger's: it only ever goes into labels, which know no markup.
/// </summary>
internal static class ChatCalls
{
    /// <summary>The pieces are "ChatCall&lt;line&gt;_&lt;name&gt;", a second line's "ChatCall&lt;line&gt;_&lt;name&gt;_1".</summary>
    public const string PieceName = "ChatCall";

    /// <summary>The label inside a piece: a copy of the whole line, not a text of its own.</summary>
    public const string CopyName = "ChatCallText";

    public static readonly Color OtherText = new(0.60f, 0.82f, 1f);
    public static readonly Color MyText = UiKit.Gold;

    private static readonly StyleBoxFlat OtherGround = Ground(new Color(0.25f, 0.55f, 0.95f, 0.36f));
    private static readonly StyleBoxFlat MyGround = Ground(new Color(0.94f, 0.72f, 0.20f, 0.34f));

    public static Color TextOf(NameSpan span) => span.Me ? MyText : OtherText;

    public static StyleBoxFlat GroundOf(NameSpan span) => span.Me ? MyGround : OtherGround;

    private static StyleBoxFlat Ground(Color color)
    {
        var box = new StyleBoxFlat { BgColor = color };
        box.SetCornerRadiusAll(4);
        return box;
    }

    /// <param name="line">The line's text, not in the tree yet.</param>
    /// <param name="spans">Whom it calls, in the label's own text.</param>
    /// <param name="copy">The same label in another color, without an outline: the line's own shows around the letters.</param>
    /// <param name="attach">Makes a piece open the menu; null = the pieces take no mouse.</param>
    public static void Show(Label line, IReadOnlyList<NameSpan> spans, string id, Func<Color, Label> copy, Action<Control, NameSpan>? attach)
    {
        if (spans.Count == 0) return;
        float placed = -1;
        // A label draws itself once its lines are laid out, and again for a new width. What is added then is still drawn
        // in the same frame; adding it draws the label once more, at the width it has.
        line.Connect(CanvasItem.SignalName.Draw, Callable.From(() =>
        {
            if (Mathf.IsEqualApprox(line.Size.X, placed)) return;
            placed = line.Size.X;
            Callable.From(() =>
            {
                try
                {
                    if (GodotObject.IsInstanceValid(line)) Place(line, spans, id, copy, attach);
                }
                catch (Exception e)
                {
                    LoungeLog.Error("chat: coloring a name failed: " + e);
                }
            }).CallDeferred();
        }));
    }

    private static void Place(Label line, IReadOnlyList<NameSpan> spans, string id, Func<Color, Label> copy, Action<Control, NameSpan>? attach)
    {
        foreach (Node old in line.GetChildren())
        {
            line.RemoveChild(old);
            old.QueueFree();
        }
        for (int i = 0; i < spans.Count; i++)
        {
            List<Rect2> boxes = Boxes(line, spans[i]);
            for (int part = 0; part < boxes.Count; part++)
            {
                Rect2 box = boxes[part];
                var piece = new Control
                {
                    Name = $"{PieceName}{id}_{i}" + (part > 0 ? "_" + part : ""),
                    Position = box.Position,
                    Size = box.Size,
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                };
                piece.SetMeta("me", spans[i].Me);
                piece.SetMeta("person", spans[i].Person);
                var ground = new Panel { MouseFilter = Control.MouseFilterEnum.Ignore, Position = new Vector2(-2, 0), Size = box.Size + new Vector2(4, 0) };
                ground.AddThemeStyleboxOverride("panel", GroundOf(spans[i]));
                piece.AddChild(ground);
                var clip = new Control { ClipContents = true, MouseFilter = Control.MouseFilterEnum.Ignore, Size = box.Size };
                piece.AddChild(clip);
                Label text = copy(TextOf(spans[i]));
                text.Name = CopyName;
                text.AutowrapMode = line.AutowrapMode;
                text.Position = -box.Position;
                text.Size = line.Size;
                clip.AddChild(text);
                line.AddChild(piece);
                if (spans[i].Person != 0) attach?.Invoke(piece, spans[i]);
            }
        }
    }

    /// <summary>Where the letters of <paramref name="span"/> are, one box for each line they are on.</summary>
    private static List<Rect2> Boxes(Label line, NameSpan span)
    {
        var boxes = new List<Rect2>();
        int to = ChatTyped.Column(line.Text, span.End);
        for (int i = ChatTyped.Column(line.Text, span.Start); i < to; i++)
        {
            Rect2 letter = line.GetCharacterBounds(i);
            if (letter.Size.X <= 0) continue; // a space the line's end swallowed
            if (boxes.Count > 0 && Mathf.Abs(boxes[^1].Position.Y - letter.Position.Y) < 1) boxes[^1] = boxes[^1].Merge(letter);
            else boxes.Add(letter);
        }
        return boxes;
    }

    /// <summary>For the autotest kit: the names colored under <paramref name="lines"/>, as drawn (<see cref="PieceName"/>, on how many lines).</summary>
    public static IEnumerable<(string Name, bool Me, ulong Person, int Parts, Control Piece)> Describe(Node lines) =>
        from piece in lines.FindChildren(PieceName + "*", "Control", true, false).OfType<Control>()
        where piece.HasMeta("person") && piece.IsVisibleInTree()
        group piece by string.Join('_', piece.Name.ToString().Split('_').Take(2)) into name
        let first = name.First()
        select (name.Key, first.GetMeta("me").AsBool(), first.GetMeta("person").AsUInt64(), name.Count(), first);
}
