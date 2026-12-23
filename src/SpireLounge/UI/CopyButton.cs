using System;
using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using SpireLounge.Localization;

namespace SpireLounge.UI;

/// <summary>
/// A copy button on the lobby bar (#132 the room code, #163 the Steam link): a drawn copy picture — the verb — and one
/// word for what is copied ("Code", "Link"). "Copy Code" and "Copy Link" written out don't fit the bar side by side in
/// most languages; the hosting settings, which have the room, write them out. After a copy a tick stands in for the
/// words for a moment.
/// </summary>
internal sealed class CopyButton
{
    private const int FontSize = 20;
    private const float Height = 56;
    private const float MinWidth = 92;
    private const float MaxWidth = 150;
    private const float IconSize = 20;
    private const float Side = 14;
    private const float Gap = 6;
    private const double TickSeconds = 1.5;

    public NButton Root { get; }

    private readonly Label _word;
    private readonly Control _icon;
    private readonly TextureRect _tick;
    private readonly string _text;
    private int _shown;

    /// <param name="copy">Puts it on the clipboard; false when there was nothing to copy (no tick then).</param>
    public CopyButton(string nodeName, string word, Func<bool> copy)
    {
        _text = word;
        Root = UiKit.TextButton(word, new Vector2(MinWidth, Height), primary: false, () => Callable.From(() => Press(copy)).CallDeferred(), out _word, FontSize);
        Root.Name = nodeName;
        Root.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        _word.OffsetLeft = Side + IconSize + Gap;
        _word.OffsetRight = -Side;
        _word.Connect(Node.SignalName.Ready, Callable.From(Fit)); // the language's own font is there from now on

        _icon = new Control { Name = "CopyIcon", MouseFilter = Control.MouseFilterEnum.Ignore };
        UiKit.Place(_icon, 0, 0.5f, 0, 0.5f, Side, -IconSize / 2, Side + IconSize, IconSize / 2);
        _icon.Connect(CanvasItem.SignalName.Draw, Callable.From(DrawIcon));
        Root.AddChild(_icon);

        _tick = new TextureRect
        {
            Name = "CopiedTick",
            Texture = LoungeIcons.Tick,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
        };
        _tick.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _tick.OffsetTop = 10;
        _tick.OffsetBottom = -10;
        Root.AddChild(_tick);
        Fit();
    }

    /// <summary>As wide as the picture and the word in the language's font, within the bar's limits (the word shrinks past them).</summary>
    private void Fit()
    {
        if (!GodotObject.IsInstanceValid(Root) || !GodotObject.IsInstanceValid(_word)) return;
        float word = _word.GetThemeFont(ThemeConstants.Label.Font) is { } font
            ? font.GetStringSize(_text, HorizontalAlignment.Left, -1, FontSize).X
            : Core.HintFit.Width(_text, FontSize);
        float width = MathF.Ceiling(word + _word.GetThemeConstant(ThemeConstants.Label.OutlineSize) + Side * 2 + IconSize + Gap);
        var size = new Vector2(Math.Clamp(width, MinWidth, MaxWidth), Height);
        Root.CustomMinimumSize = size;
        Root.Size = size;
        Root.PivotOffset = size / 2;
    }

    private void Press(Func<bool> copy)
    {
        try
        {
            if (!copy() || !GodotObject.IsInstanceValid(Root)) return;
            Show(copied: true);
            int mine = ++_shown;
            Root.GetTree().CreateTimer(TickSeconds).Connect(SceneTreeTimer.SignalName.Timeout, Callable.From(() =>
            {
                if (mine == _shown && GodotObject.IsInstanceValid(Root)) Show(copied: false);
            }));
        }
        catch (Exception e)
        {
            LoungeLog.Error("could not copy: " + e);
        }
    }

    private void Show(bool copied)
    {
        bool tick = copied && _tick.Texture != null;
        _tick.Visible = tick;
        _word.Visible = !tick;
        _icon.Visible = !tick;
        UiKit.SetText(_word, copied && !tick ? LoungeText.Get("HOST.copied") : _text);
    }

    /// <summary>Two sheets, one behind the other, with the button's dark outline. Drawn: no game font has a copy letter.</summary>
    private void DrawIcon()
    {
        var back = new Rect2(6.5f, 2, 11, 13);
        var front = new Rect2(2, 5.5f, 11, 13);
        _icon.DrawRect(back, UiKit.TealOutline, false, 5);
        _icon.DrawRect(front, UiKit.TealOutline, false, 5);
        _icon.DrawRect(back, UiKit.Cream, false, 2);
        _icon.DrawRect(front, UiKit.TealOutline, true);
        _icon.DrawRect(front, UiKit.Cream, false, 2);
    }
}
