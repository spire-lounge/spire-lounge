using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using SpireLounge.Core.Chat;

namespace SpireLounge.UI;

/// <summary>
/// The "@" list as drawn (#215): up to <see cref="MentionBox.Rows"/> names, the selected one lit. It never takes the
/// focus: the cursor stays in the text field, whose keys move the selection (<see cref="ChatTyping"/>). ★ and the friend
/// colour are the chat lines' own. The six rows are made once and filled again.
/// </summary>
internal sealed class ChatMentionList
{
    public const string RootName = "SpireLoungeChatMentions";

    /// <summary>A row's node name (the autotest kit clicks it): 0 = the top one.</summary>
    public static string RowName(int row) => "SpireLoungeChatMention_" + row;

    private const float Width = 380;
    private const float RowHeight = 44;
    private const float Margin = 8;

    public Control Root { get; }

    public Vector2 Size { get; private set; }

    private readonly List<(NButton Row, Label Name)> _rows = new();
    private readonly StyleBoxFlat _plain = new() { BgColor = new Color(0, 0, 0, 0) };
    private readonly StyleBoxFlat _lit;
    private readonly List<Panel> _strips = new();

    /// <param name="onHover">The mouse moved on a row.</param>
    /// <param name="onPick">A row was clicked.</param>
    public ChatMentionList(Action<int> onHover, Action<int> onPick)
    {
        Root = new Control { Name = RootName, MouseFilter = Control.MouseFilterEnum.Stop, Visible = false };
        Root.AddChild(ChatTyping.PopupPanel());
        _lit = ChatTyping.LitStrip();
        for (int i = 0; i < MentionBox.Rows; i++)
        {
            int at = i;
            var row = new NButton { Name = RowName(i), FocusMode = Control.FocusModeEnum.None, MouseFilter = Control.MouseFilterEnum.Stop };
            UiKit.Place(row, 0, 0, 1, 0, Margin, Margin + i * RowHeight, -Margin, Margin + (i + 1) * RowHeight);
            var strip = new Panel { MouseFilter = Control.MouseFilterEnum.Ignore };
            strip.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            row.AddChild(strip);
            var name = new Label
            {
                Name = "Name",
                MouseFilter = Control.MouseFilterEnum.Ignore,
                VerticalAlignment = VerticalAlignment.Center,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            };
            UiKit.Place(name, 0, 0, 1, 1, 12, 0, -12, 0);
            row.AddChild(name);
            // Only a mouse that moves selects: the list often opens right under a mouse that lies still.
            row.Connect(Control.SignalName.GuiInput, Callable.From<InputEvent>(e =>
            {
                if (e is InputEventMouseMotion m && m.Relative != Vector2.Zero) onHover(at);
            }));
            row.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => onPick(at)));
            Root.AddChild(row);
            _rows.Add((row, name));
            _strips.Add(strip);
        }
    }

    public void Show(IReadOnlyList<MentionPerson> people, int selected, Font? font, int fontSize)
    {
        for (int i = 0; i < _rows.Count; i++)
        {
            (NButton row, Label name) = _rows[i];
            row.Visible = i < people.Count;
            if (!row.Visible) continue;
            MentionPerson p = people[i];
            string text = (p.Host ? "★ " : "") + p.Name;
            if (name.Text != text) name.Text = text;
            if (font != null) name.AddThemeFontOverride(ThemeConstants.Label.Font, font);
            name.AddThemeFontSizeOverride(ThemeConstants.Label.FontSize, fontSize);
            name.AddThemeColorOverride(ThemeConstants.Label.FontColor, p.Friend ? UiKit.Friend : UiKit.Cream);
            _strips[i].AddThemeStyleboxOverride("panel", i == selected ? _lit : _plain);
        }
        Size = new Vector2(Width, people.Count * RowHeight + 2 * Margin);
        Root.Visible = true;
    }

    public void Hide() => Root.Visible = false;
}
