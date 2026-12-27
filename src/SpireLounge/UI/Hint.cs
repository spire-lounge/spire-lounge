using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using SpireLounge.Core;
using SpireLounge.Localization;

namespace SpireLounge.UI;

/// <summary>
/// The one hint part (#92): the muted tag next to or under a control. Written out at <see cref="HintFit.FontSize"/>
/// when it fits its place, otherwise a small "?" whose words open in the game's hover tip (NHoverTipSet) on mouse-over,
/// or when a controller or the keyboard focuses it. <see cref="HintFit"/> decides, the same way in every language.
///
/// The place is the part's own width: put <see cref="Root"/> where the words go (ExpandFill on a line), or give a fixed
/// <c>room</c> for a line of its own. The words never push the line wider (they trim), so the choice can't feed back.
/// The "?" is the game's emote picture (images/ui/emote/question.png), or a "?" in the game's font if that is missing.
/// </summary>
internal sealed class Hint
{
    private const string IconTexture = GameAssets.QuestionMark;
    private const float IconSize = 30;

    /// <summary>Every hint part made, for the autotest kit (#92); dead ones drop out.</summary>
    private static readonly List<WeakReference<Hint>> All = new();

    public Control Root { get; }

    /// <summary>The "?" (focusable; named "&lt;name&gt;Icon").</summary>
    public NButton Icon { get; }

    public string Name { get; }

    /// <summary>The words, whether written out or in the tip.</summary>
    public string Text { get; private set; } = "";

    public HintShape Shape { get; private set; } = HintShape.None;

    private readonly Label _label;
    private readonly float _room;
    private readonly int _fontSize;
    private Color _color;
    private bool _tipOpen;
    private bool _decided;
    private bool _blank;
    private Control.FocusModeEnum _iconFocus;

    /// <param name="name">Node name (the kit finds the part and its icon by it).</param>
    /// <param name="room">Fixed width for the words; 0 = the part's own width once placed.</param>
    public Hint(string name, float room = 0, Color? color = null, int fontSize = HintFit.FontSize)
    {
        Name = name;
        _room = room;
        _fontSize = fontSize;
        _color = color ?? UiKit.Muted;

        var box = new HBoxContainer { Name = name, MouseFilter = Control.MouseFilterEnum.Ignore };
        box.AddThemeConstantOverride("separation", 0);
        if (room > 0) box.CustomMinimumSize = new Vector2(room, 0);
        else box.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; // the words get the rest of the line
        Root = box;

        _label = UiKit.Label("", UiKit.RegularFont, fontSize, _color, minSize: Math.Min(18, fontSize), outline: 8, outlineColor: new Color(0, 0, 0, 0.6f));
        _label.Name = "Text";
        _label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _label.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        _label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        box.AddChild(_label);

        Icon = MakeIcon(name + "Icon");
        Icon.Visible = false;
        box.AddChild(Icon);

        box.Connect(Control.SignalName.Resized, Callable.From(Decide));
        box.Connect(Node.SignalName.TreeExiting, Callable.From(CloseTip));
        lock (All)
        {
            All.RemoveAll(w => !w.TryGetTarget(out _));
            All.Add(new WeakReference<Hint>(this));
        }
    }

    /// <summary>Shows <paramref name="text"/> (empty hides the hint), in <paramref name="color"/> when given.</summary>
    public void Show(string? text, Color? color = null)
    {
        text ??= "";
        if (color is { } c && c != _color)
        {
            _color = c;
            _label.AddThemeColorOverride(ThemeConstants.Label.FontColor, c);
        }
        if (text == Text && _decided) return;
        Text = text;
        Decide();
    }

    private void Decide()
    {
        _decided = true;
        float room = _room > 0 ? _room : Root.Size.X;
        HintShape shape = HintFit.ChooseMeasured(Text, room, Measure(Text), _fontSize);
        bool stopChanged = (shape == HintShape.Icon) != (Shape == HintShape.Icon);
        Shape = shape;
        _label.Visible = shape == HintShape.Text;
        Icon.Visible = shape == HintShape.Icon;
        UiKit.SetText(_label, shape == HintShape.Text ? Text : "");
        if (shape != HintShape.Icon) CloseTip();
        else if (_tipOpen) OpenTip(); // the words changed under an open tip
        if (stopChanged) StopChanged?.Invoke();
    }

    /// <summary>
    /// #97: the words' width in the font the label draws them in (the language's own, once the label is ready), with
    /// its outline; 0 when there is no font to measure with (then <see cref="HintFit"/> estimates).
    /// </summary>
    private float Measure(string text)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOf('\n') >= 0) return 0;
        if (_label.GetThemeFont(ThemeConstants.Label.Font) is not { } font) return 0;
        return font.GetStringSize(text, HorizontalAlignment.Left, -1, _fontSize).X + _label.GetThemeConstant(ThemeConstants.Label.OutlineSize);
    }

    /// <summary>
    /// #214: true = nothing to see, point at or focus, while the part keeps its room, so what is below it stays where it
    /// is (words that don't hold for now). <see cref="Text"/> is kept.
    /// </summary>
    public bool Blank
    {
        get => _blank;
        set
        {
            if (_blank == value) return;
            _blank = value;
            Root.Modulate = value ? Colors.Transparent : Colors.White;
            Icon.MouseFilter = value ? Control.MouseFilterEnum.Ignore : Control.MouseFilterEnum.Stop;
            if (value) (_iconFocus, Icon.FocusMode) = (Icon.FocusMode, Control.FocusModeEnum.None);
            else Icon.FocusMode = _iconFocus;
            if (value) CloseTip();
        }
    }

    /// <summary>The "?" while shown (a controller stop at the end of its line), else null.</summary>
    public Control? FocusStop => Shape == HintShape.Icon && Icon.FocusMode != Control.FocusModeEnum.None && Root.Visible ? Icon : null;

    /// <summary>The "?" came or went: the window links its controller focus again.</summary>
    public event Action? StopChanged;

    /// <summary><paramref name="line"/> with this hint's "?" added at its end when shown.</summary>
    public List<Control> WithStop(List<Control> line)
    {
        if (FocusStop is { } stop) line.Add(stop);
        return line;
    }

    private NButton MakeIcon(string name)
    {
        var size = new Vector2(IconSize + 10, IconSize + 6);
        var button = new NButton
        {
            Name = name,
            CustomMinimumSize = size,
            Size = size,
            PivotOffset = size / 2,
            FocusMode = Control.FocusModeEnum.All,
            MouseFilter = Control.MouseFilterEnum.Stop,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        Texture2D? texture = null;
        try
        {
            if (ResourceLoader.Exists(IconTexture)) texture = ResourceLoader.Load<Texture2D>(IconTexture);
        }
        catch (Exception e)
        {
            LoungeLog.Warn("hint icon picture not available: " + e.Message);
        }
        Control face;
        if (texture != null)
        {
            face = new TextureRect
            {
                Texture = texture,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
        }
        else
        {
            Label q = UiKit.Label("?", UiKit.BoldFont, 26, UiKit.Gold, outline: 8, outlineColor: UiKit.GoldOutline);
            q.HorizontalAlignment = HorizontalAlignment.Center;
            face = q;
        }
        face.Name = "Face";
        UiKit.Place(face, 0, 0, 1, 1, 5, 3, -5, -3);
        face.SelfModulate = new Color(1, 1, 1, 0.85f);
        button.AddChild(face);

        button.Connect(NClickableControl.SignalName.Focused, Callable.From<NClickableControl>(_ =>
        {
            button.Scale = new Vector2(1.15f, 1.15f);
            face.SelfModulate = Colors.White;
            OpenTip();
        }));
        button.Connect(NClickableControl.SignalName.Unfocused, Callable.From<NClickableControl>(_ =>
        {
            button.Scale = Vector2.One;
            face.SelfModulate = new Color(1, 1, 1, 0.85f);
            CloseTip();
        }));
        return button;
    }

    private void OpenTip()
    {
        if (Shape != HintShape.Icon || !Icon.IsInsideTree()) return;
        _tipOpen = ShowTip(Icon, Text);
    }

    private void CloseTip()
    {
        if (!_tipOpen) return;
        _tipOpen = false;
        HideTip(Icon);
    }

    /// <summary>
    /// Opens the game's hover tip with <paramref name="text"/> beside <paramref name="owner"/> (the hint's "?", or #97 an
    /// icon-only button: the chat window's settings and fold). False when it could not open.
    /// </summary>
    public static bool ShowTip(Control owner, string text)
    {
        if (!owner.IsInsideTree() || string.IsNullOrWhiteSpace(text)) return false;
        try
        {
            NHoverTipSet.Remove(owner);
            if (!LoungeText.SetTip(text)) return false;
            var tip = new HoverTip(new LocString(LoungeText.GameTable, LoungeText.KeyPrefix + "." + LoungeText.TipKey));
            return NHoverTipSet.CreateAndShow(owner, tip, HoverTipAlignment.Right) != null;
        }
        catch (Exception e)
        {
            LoungeLog.Warn("hint tip failed: " + e.Message);
            return false;
        }
    }

    /// <summary>Closes the tip <see cref="ShowTip"/> opened beside <paramref name="owner"/>.</summary>
    public static void HideTip(Control owner)
    {
        try
        {
            NHoverTipSet.Remove(owner);
        }
        catch (Exception e)
        {
            LoungeLog.Warn("hint tip close failed: " + e.Message);
        }
    }

    /// <summary>True while this hint's tip is open.</summary>
    public bool TipOpen => _tipOpen;

    /// <summary>The hint parts on screen now (the autotest kit's "hints", #92).</summary>
    public static List<Hint> Visible()
    {
        lock (All)
        {
            var list = new List<Hint>();
            foreach (WeakReference<Hint> w in All)
            {
                if (!w.TryGetTarget(out Hint? h)) continue;
                if (!GodotObject.IsInstanceValid(h.Root) || !h.Root.IsInsideTree() || !h.Root.IsVisibleInTree()) continue;
                if (h.Shape == HintShape.None || h.Blank) continue;
                list.Add(h);
            }
            return list.OrderBy(h => h.Root.GlobalPosition.Y).ThenBy(h => h.Root.GlobalPosition.X).ToList();
        }
    }
}
