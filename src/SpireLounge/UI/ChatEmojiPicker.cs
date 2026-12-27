using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using SpireLounge.Core.Chat;

namespace SpireLounge.UI;

/// <summary>
/// The emoji window as drawn (#215): the last used ones on top, then <see cref="ChatEmojis.All"/>, eight to a row. What
/// this computer's fonts can't draw is left out (<see cref="Look"/>): the game's fonts have no emoji, the system's font
/// draws them, and a system without one would show boxes. The mouse picks without taking the cursor out of the text field;
/// with a pad the cells take the focus.
/// </summary>
internal sealed class ChatEmojiPicker
{
    public const string RootName = "SpireLoungeChatEmojis";

    /// <summary>A cell's node name (the autotest kit clicks it), by code point: "SpireLoungeChatEmoji_1F600".</summary>
    public static string CellName(string emoji, bool recent) => (recent ? "SpireLoungeChatEmojiRecent_" : "SpireLoungeChatEmoji_") + ChatEmojis.Code(emoji);

    /// <summary>35 px on a Steam Deck's 1280 x 800 screen.</summary>
    private const float Cell = 52;

    private const float Gap = 4;
    private const float Margin = 10;
    private const int FontSize = 30;

    public Control Root { get; }

    public Vector2 Size { get; private set; }

    public bool IsOpen => Root.Visible;

    /// <summary>The emoji this computer can draw with the chat's font, in order.</summary>
    public IReadOnlyList<string> Drawn { get; private set; } = Array.Empty<string>();

    /// <summary>The ones left out, and why ("1F9EA NoFont").</summary>
    public IReadOnlyList<string> Missing { get; private set; } = Array.Empty<string>();

    /// <summary>What stands on the button; null = no emoji can be drawn, so there is no button.</summary>
    public string? Face { get; private set; }

    public IReadOnlyList<string> Recent { get; private set; } = Array.Empty<string>();

    private readonly Action<string> _onPick;
    private Font? _lookedWith;

    public ChatEmojiPicker(Action<string> onPick)
    {
        _onPick = onPick;
        Root = new Control { Name = RootName, MouseFilter = Control.MouseFilterEnum.Stop, Visible = false };
    }

    /// <summary>Finds out what can be drawn with <paramref name="font"/>; once per font (the font follows the option and the language).</summary>
    public void Look(Font? font)
    {
        if (font == null || ReferenceEquals(font, _lookedWith)) return;
        _lookedWith = font;
        var drawn = new List<string>();
        var missing = new List<string>();
        foreach (string e in ChatEmojis.All)
        {
            EmojiDrawn how = HowDrawn(font, e);
            if (how == EmojiDrawn.Yes) drawn.Add(e);
            else missing.Add($"{ChatEmojis.Code(e)} {how}");
        }
        Drawn = drawn;
        Missing = missing;
        Face = drawn.Count == 0 ? null : HowDrawn(font, ChatEmojis.Face) == EmojiDrawn.Yes ? ChatEmojis.Face : drawn[0];
        LoungeLog.Info($"chat emoji: {drawn.Count} of {ChatEmojis.All.Count} can be drawn{(missing.Count > 0 ? "; not " + string.Join(", ", missing) : "")}");
    }

    /// <summary>Lays the emoji out as a label would, and asks which font drew it and how big it came out.</summary>
    private static EmojiDrawn HowDrawn(Font font, string emoji)
    {
        try
        {
            TextServer server = TextServerManager.GetPrimaryInterface();
            Rid shaped = server.CreateShapedText();
            try
            {
                server.ShapedTextAddString(shaped, emoji, font.GetRids(), FontSize);
                server.ShapedTextShape(shaped);
                var glyphs = new List<EmojiGlyph>();
                foreach (Godot.Collections.Dictionary g in server.ShapedTextGetGlyphs(shaped))
                {
                    Rid by = g["font_rid"].AsRid();
                    long index = g["index"].AsInt64();
                    Vector2 size = by.IsValid ? server.FontGetGlyphSize(by, new Vector2I(FontSize, 0), index) : Vector2.Zero;
                    glyphs.Add(new EmojiGlyph(by.IsValid, index, size.X, size.Y));
                }
                return ChatEmojis.Drawn(glyphs);
            }
            finally
            {
                server.FreeRid(shaped);
            }
        }
        catch (Exception e)
        {
            LoungeLog.Warn("chat emoji: could not look at " + ChatEmojis.Code(emoji) + ": " + e.Message);
            return EmojiDrawn.NoFont;
        }
    }

    /// <param name="recent">The last used ones (<see cref="ChatEmojis.Recent"/>); they stay as they are until the next opening.</param>
    /// <param name="forPad">The cells can take the focus.</param>
    public void Open(Font? font, IReadOnlyList<string> recent, bool forPad)
    {
        foreach (Node child in Root.GetChildren())
        {
            Root.RemoveChild(child);
            child.QueueFree();
        }
        Root.AddChild(ChatTyping.PopupPanel());

        Recent = recent.Where(Drawn.Contains).ToList();
        const float width = ChatEmojis.Columns * (Cell + Gap) - Gap + 2 * Margin;
        float y = Margin;
        var lines = new List<List<Control>>();
        void Rows(IReadOnlyList<string> emoji, bool isRecent)
        {
            for (int i = 0; i < emoji.Count; i += ChatEmojis.Columns)
            {
                var line = new List<Control>();
                for (int j = i; j < emoji.Count && j < i + ChatEmojis.Columns; j++)
                {
                    NButton cell = MakeCell(emoji[j], isRecent, font, forPad);
                    cell.Position = new Vector2(Margin + (j - i) * (Cell + Gap), y);
                    Root.AddChild(cell);
                    line.Add(cell);
                }
                lines.Add(line);
                y += Cell + Gap;
            }
        }
        if (Recent.Count > 0)
        {
            Rows(Recent, isRecent: true);
            var rule = new ColorRect { Color = new Color(UiKit.Gold, 0.35f), MouseFilter = Control.MouseFilterEnum.Ignore };
            UiKit.Place(rule, 0, 0, 1, 0, Margin + 4, y + 2, -Margin - 4, y + 4);
            Root.AddChild(rule);
            y += 9;
        }
        Rows(Drawn, isRecent: false);
        Size = new Vector2(width, y - Gap + Margin);
        Root.Visible = true;
        if (!forPad || lines.Count == 0) return;
        FocusLines.Link(lines, new List<Control>());
        Control first = lines[0][0];
        Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(first) && first.IsVisibleInTree()) first.GrabFocus();
        }).CallDeferred();
    }

    public void Close() => Root.Visible = false;

    private NButton MakeCell(string emoji, bool recent, Font? font, bool forPad)
    {
        var size = new Vector2(Cell, Cell);
        var cell = new NButton
        {
            Name = CellName(emoji, recent),
            CustomMinimumSize = size,
            Size = size,
            FocusMode = forPad ? Control.FocusModeEnum.All : Control.FocusModeEnum.None,
            MouseFilter = Control.MouseFilterEnum.Stop,
        };
        var strip = new Panel { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        strip.AddThemeStyleboxOverride("panel", ChatTyping.LitStrip());
        strip.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        cell.AddChild(strip);
        cell.AddChild(EmojiLabel(emoji, font, FontSize));
        cell.Connect(NClickableControl.SignalName.Focused, Callable.From<NClickableControl>(_ => strip.Visible = true));
        cell.Connect(NClickableControl.SignalName.Unfocused, Callable.From<NClickableControl>(_ => strip.Visible = false));
        cell.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => _onPick(emoji)));
        return cell;
    }

    /// <summary>One emoji in the middle of its button, in the chat's font (the one <see cref="Look"/> asked).</summary>
    public static Label EmojiLabel(string emoji, Font? font, int size)
    {
        var label = new Label
        {
            Name = "Face",
            Text = emoji,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        if (font != null) label.AddThemeFontOverride(ThemeConstants.Label.Font, font);
        label.AddThemeFontSizeOverride(ThemeConstants.Label.FontSize, size);
        label.AddThemeColorOverride(ThemeConstants.Label.FontColor, UiKit.Cream);
        label.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        return label;
    }
}
