using System;
using System.Linq;
using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Localization.Fonts;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using SpireLounge.Core;

namespace SpireLounge.UI;

/// <summary>
/// The game's own look, rebuilt in code: the same fonts, nine-patch panel, colors and buttons as the
/// "Join Friend" screen (scenes/screens/join_friend_submenu.tscn), so the Lounge reads as part of the game.
/// Labels are the game's MegaLabel, which swaps in the right font for Korean, Chinese, Japanese, etc.
/// </summary>
internal static class UiKit
{
    // Resources from the game's .pck.
    public const string BackButtonScene = GameAssets.BackButtonScene;
    public const string LoadingOverlayScene = GameAssets.LoadingOverlayScene;
    public const string SubmenuButtonScene = GameAssets.SubmenuButtonScene;
    public const string PanelTexture = GameAssets.Panel;
    public const string ButtonTexture = GameAssets.Button;
    public const string JoinIcon = GameAssets.JoinIcon;

    private const string TitleFontPath = GameAssets.KreonBoldWide;
    private const string BoldFontPath = GameAssets.KreonBold;
    private const string RegularFontPath = GameAssets.KreonRegular;

    // Colors from the game's scenes.
    public static readonly Color Gold = new(0.937255f, 0.784314f, 0.317647f);
    public static readonly Color GoldOutline = new(0.32287663f, 0.25424263f, 0.04230208f);
    public static readonly Color Cream = new(1f, 0.964706f, 0.886275f);
    public static readonly Color Muted = new(0.78f, 0.75f, 0.66f);
    public static readonly Color Dim = new(0.62f, 0.62f, 0.58f);
    public static readonly Color TealOutline = new(0.0672f, 0.23389333f, 0.28f);
    public static readonly Color PanelTint = new(0.11309999f, 0.25167164f, 0.29f, 0.7529412f);
    public static readonly Color RowTint = new(0.04f, 0.10f, 0.12f, 0.55f);
    public static readonly Color RowHoverTint = new(0.20f, 0.42f, 0.46f, 0.9f);
    public static readonly Color ButtonTint = new(0.430037f, 0.544539f, 0.572528f);
    public static readonly Color ButtonHoverTint = new(0.62f, 0.76f, 0.79f);
    public static readonly Color PrimaryButtonTint = new(0.66f, 0.52f, 0.25f);
    public static readonly Color PrimaryButtonHoverTint = new(0.86f, 0.70f, 0.36f);
    public static readonly Color Good = new(0.55f, 0.86f, 0.45f);
    public static readonly Color Warn = new(0.96f, 0.80f, 0.35f);
    public static readonly Color Bad = new(0.93f, 0.42f, 0.36f);

    /// <summary>A Steam friend's name (the light blue Steam uses for friends), with the friend icon.</summary>
    public static readonly Color Friend = new(0.53f, 0.80f, 0.98f);

    /// <summary>Someone this player played a run with (#27), with the clock icon: lilac, apart from friend blue.</summary>
    public static readonly Color Recent = new(0.80f, 0.71f, 0.98f);

    public static Font? TitleFont => LoadFont(TitleFontPath);
    public static Font? BoldFont => LoadFont(BoldFontPath);
    public static Font? RegularFont => LoadFont(RegularFontPath);

    private static Font? LoadFont(string path)
    {
        try
        {
            return ResourceLoader.Load<Font>(path);
        }
        catch (Exception e)
        {
            LoungeLog.Warn($"font {path} not found: {e.Message}");
            return null;
        }
    }

    public static T? Instantiate<T>(string scenePath) where T : Node
    {
        try
        {
            return ResourceLoader.Load<PackedScene>(scenePath)?.Instantiate<T>();
        }
        catch (Exception e)
        {
            LoungeLog.Warn($"scene {scenePath} not available: {e.Message}");
            return null;
        }
    }

    /// <summary>Where a Lounge label keeps the font it was made with (the game's language swap replaces it).</summary>
    private const string OwnFontMeta = "sl_own_font";

    /// <summary>
    /// A game-style label. MegaLabel needs a font override (the game asserts it) and shrinks text between
    /// <paramref name="minSize"/> and <paramref name="size"/> to fit; falls back to a plain Label without fonts.
    /// </summary>
    public static Label Label(string text, Font? font, int size, Color color, int minSize = 0, int outline = 0, Color? outlineColor = null)
    {
        Label label;
        if (font != null)
        {
            var mega = new MegaLabel();
            mega.AddThemeFontOverride(ThemeConstants.Label.Font, font);
            mega.SetMeta(OwnFontMeta, font); // #96: RefreshFonts puts it back when the language no longer swaps fonts
            mega.MaxFontSize = size;
            mega.MinFontSize = minSize > 0 ? minSize : size;
            // #92: the game's own shrink-to-fit measures the label's rect, which in a container is 0 x 0 at _Ready and
            // afterwards only as big as the shrunk text asks for — so nearly every Lounge label sat at its minimum size
            // (hints at 12-14 px). Ours measures the width only, once the container has placed the label (FitText).
            mega.AutoSizeEnabled = false;
            mega.Connect(Control.SignalName.Resized, Callable.From(() => FitText(mega)));
            mega.Connect(Node.SignalName.Ready, Callable.From(() => FitText(mega))); // after _Ready swaps in the language's font
            label = mega;
        }
        else
        {
            label = new Label();
        }
        label.AddThemeFontSizeOverride(ThemeConstants.Label.FontSize, size);
        label.AddThemeColorOverride(ThemeConstants.Label.FontColor, color);
        if (outline > 0)
        {
            label.AddThemeConstantOverride(ThemeConstants.Label.OutlineSize, outline);
            label.AddThemeColorOverride(ThemeConstants.Label.FontOutlineColor, outlineColor ?? new Color(0, 0, 0, 0.5f));
        }
        label.Text = text;
        // #82: no EllipsisChar = "..." (#72) — Godot takes one character only and warned on every label (824 times in
        // test-034), keeping its default "…" anyway. Cut-off lines end in the font's "…"; the text itself writes "...".
        label.MouseFilter = Control.MouseFilterEnum.Ignore;
        label.VerticalAlignment = VerticalAlignment.Center;
        return label;
    }

    /// <summary>Applies the game's per-language font to a non-Mega control (LineEdit).</summary>
    public static void LocalizeFont(Control control, StringName themeFont)
    {
        try
        {
            control.ApplyLocaleFontSubstitution(FontType.Regular, themeFont);
        }
        catch (Exception e)
        {
            LoungeLog.Warn("font substitution failed: " + e.Message);
        }
    }

    /// <summary>The translucent teal panel of the Join Friend screen.</summary>
    public static NinePatchRect Panel(Color tint)
    {
        var panel = new NinePatchRect
        {
            Texture = ResourceLoader.Load<Texture2D>(PanelTexture),
            PatchMarginLeft = 12,
            PatchMarginTop = 12,
            PatchMarginRight = 12,
            PatchMarginBottom = 12,
            SelfModulate = tint,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        return panel;
    }

    /// <summary>
    /// A pill button like the Join Friend screen's "Refresh". It is a plain game NButton, so it gets the game's
    /// click/hover sounds and controller "select" handling; we only add the hover look.
    /// </summary>
    public static NButton TextButton(string text, Vector2 size, bool primary, Action onPressed) =>
        TextButton(text, size, primary, onPressed, out _);

    private static readonly StringName PrimaryMeta = "spire_lounge_primary";

    private static Color Tint(NButton button, bool hover) => button.GetMeta(PrimaryMeta).AsBool()
        ? hover ? PrimaryButtonHoverTint : PrimaryButtonTint
        : hover ? ButtonHoverTint : ButtonTint;

    /// <summary>#199: a <see cref="TextButton(string, Vector2, bool, Action)"/> that becomes the main one of its screen, or no longer is.</summary>
    public static void SetPrimary(NButton button, bool primary)
    {
        if (button.GetMeta(PrimaryMeta).AsBool() == primary) return;
        button.SetMeta(PrimaryMeta, primary);
        if (button.GetChild(0) is TextureRect image) image.SelfModulate = Tint(button, button.HasFocus());
    }

    /// <inheritdoc cref="TextButton(string, Vector2, bool, Action)"/>
    public static NButton TextButton(string text, Vector2 size, bool primary, Action onPressed, out Label label, int fontSize = 34)
    {
        var button = new NButton
        {
            CustomMinimumSize = size,
            Size = size,
            PivotOffset = size / 2,
            FocusMode = Control.FocusModeEnum.All,
            MouseFilter = Control.MouseFilterEnum.Stop,
        };
        button.SetMeta(PrimaryMeta, primary);

        var image = new TextureRect
        {
            Texture = ResourceLoader.Load<Texture2D>(ButtonTexture),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            SelfModulate = Tint(button, hover: false),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        image.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        button.AddChild(image);

        label = Label(text, BoldFont, fontSize, Cream, minSize: Math.Min(18, fontSize), outline: 12, outlineColor: TealOutline);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        label.OffsetLeft = size.X >= 260 ? 30 : 18;
        label.OffsetRight = size.X >= 260 ? -30 : -18;
        label.OffsetTop = 8;
        label.OffsetBottom = -8;
        button.AddChild(label);

        Tween? tween = null;
        void Animate(bool on)
        {
            tween?.Kill();
            tween = button.CreateTween().SetParallel();
            tween.TweenProperty(button, "scale", on ? new Vector2(1.05f, 1.05f) : Vector2.One, 0.25).SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Cubic);
            tween.TweenProperty(image, "self_modulate", Tint(button, on), 0.25);
        }
        button.Connect(NClickableControl.SignalName.Focused, Callable.From<NClickableControl>(_ => Animate(true)));
        button.Connect(NClickableControl.SignalName.Unfocused, Callable.From<NClickableControl>(_ => Animate(false)));
        button.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => onPressed()));
        return button;
    }

    /// <summary>
    /// #97: a <see cref="TextButton(string, Vector2, bool, Action, out Label, int)"/> as wide as its words in the
    /// language's own font (measured once the caption is ready, and again on <see cref="Hug"/>), between
    /// <paramref name="min"/> and <paramref name="max"/>. Test-040: widths guessed from the letter count were far too
    /// wide at the bigger text, and pushed the chat window's buttons off the screen.
    /// </summary>
    public static NButton HugButton(string text, float height, float min, float max, bool primary, Action onPressed, out Label label, int fontSize)
    {
        NButton button = TextButton(text, new Vector2(min, height), primary, onPressed, out label, fontSize);
        Label caption = label;
        caption.Connect(Node.SignalName.Ready, Callable.From(() => Hug(button, caption, fontSize, min, max)));
        Hug(button, caption, fontSize, min, max);
        return button;
    }

    /// <summary>Sizes a <see cref="HugButton"/> to its caption's words now (after its text or font changed).</summary>
    public static void Hug(NButton button, Label caption, int fontSize, float min, float max)
    {
        if (!GodotObject.IsInstanceValid(button) || !GodotObject.IsInstanceValid(caption)) return;
        float words = caption.GetThemeFont(ThemeConstants.Label.Font) is { } font && caption.Text.Length > 0
            ? font.GetStringSize(caption.Text, HorizontalAlignment.Left, -1, fontSize).X
            : Core.HintFit.Width(caption.Text, fontSize);
        // The caption sits 18 px in from each end (TextButton), its outline adds half its size on each side.
        float width = Math.Clamp(MathF.Ceiling(words + caption.GetThemeConstant(ThemeConstants.Label.OutlineSize) + 36 + 6), min, max);
        var size = new Vector2(width, button.CustomMinimumSize.Y);
        if (button.CustomMinimumSize == size) return;
        button.CustomMinimumSize = size;
        button.Size = size;
        button.PivotOffset = size / 2;
    }

    /// <summary>
    /// #97: after a language change, every game-style label under <paramref name="root"/> takes the new language's
    /// font (MegaLabel only picks it in _Ready) and fits its text again.
    /// </summary>
    public static void RefreshFonts(Node root)
    {
        foreach (Node n in root.FindChildren("*", "", true, false))
        {
            if (n is not MegaLabel mega) continue;
            // #96 (review of #100): the game swaps a font in only for languages that need one (jpn, kor, pol, rus, tha,
            // zhs, zht) and never takes it out: after zhs to eng a label kept the Chinese font until a restart. Our own
            // font first, then the game's swap for the new language.
            if (mega.HasMeta(OwnFontMeta) && mega.GetMeta(OwnFontMeta).AsGodotObject() is Font own) mega.AddThemeFontOverride(ThemeConstants.Label.Font, own);
            mega.RefreshFont();
            FitText(mega);
        }
    }

    public const string TickboxScene = GameAssets.TickboxScene;

    /// <summary>
    /// The game's tickbox (NTickbox: checkbox sounds, hover/press animation, controller select) with a gold label,
    /// built like the daily leaderboard's "Global rank" tickbox. NTickbox finds its art through the unique name
    /// "%TickboxVisuals", so the art is owned by the tickbox and marked unique before the tickbox enters the tree.
    /// Same construction as the host panel's (UI/HostPanel), which #15 replaces.
    /// </summary>
    public static NTickbox Tickbox(string text, Vector2 size, int fontSize = 24, bool hug = false)
    {
        var tickbox = new NTickbox
        {
            CustomMinimumSize = size,
            Size = size,
            FocusMode = Control.FocusModeEnum.All,
            MouseFilter = Control.MouseFilterEnum.Stop,
        };

        Control visuals = Instantiate<Control>(TickboxScene) ?? FallbackTickboxVisuals();
        visuals.Name = "TickboxVisuals";
        visuals.CustomMinimumSize = new Vector2(48, 48);
        Place(visuals, 0, 0.5f, 0, 0.5f, -4, -24, 44, 24);
        visuals.Scale = new Vector2(0.66f, 0.66f);
        visuals.PivotOffset = new Vector2(24, 24);
        visuals.MouseFilter = Control.MouseFilterEnum.Ignore;
        tickbox.AddChild(visuals);
        visuals.Owner = tickbox;
        visuals.UniqueNameInOwner = true;

        Label label = Label(text, BoldFont, fontSize, Gold, minSize: 14, outline: 8, outlineColor: GoldOutline);
        Place(label, 0, 0, 1, 1, 40, 0, 0, 0);
        tickbox.AddChild(label);
        if (hug)
        {
            // #92: as wide as its words (in the language's own font, known once the label is ready), so the hint after
            // it sits right next to it instead of after a fixed-width gap. size.X is the least width.
            label.Connect(Node.SignalName.Ready, Callable.From(() =>
            {
                if (label.GetThemeFont(ThemeConstants.Label.Font) is not { } f) return;
                float words = f.GetStringSize(label.Text, HorizontalAlignment.Left, -1, fontSize).X + 8;
                var hugged = new Vector2(Math.Max(size.X, 40 + words + 8), size.Y);
                tickbox.CustomMinimumSize = hugged;
                tickbox.Size = hugged;
            }));
        }
        return tickbox;
    }

    /// <summary>Plain stand-in art if the game's tickbox scene is missing: NTickbox still needs the nodes it looks up.</summary>
    private static Control FallbackTickboxVisuals()
    {
        var visuals = new Control { Material = new ShaderMaterial() };
        visuals.AddChild(new ColorRect { Name = "Ticked", Color = Good, Size = new Vector2(48, 48), MouseFilter = Control.MouseFilterEnum.Ignore });
        visuals.AddChild(new ColorRect { Name = "NotTicked", Color = Dim, Size = new Vector2(48, 48), MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false });
        return visuals;
    }

    /// <summary>Changes a label's text and lets a MegaLabel shrink it to fit again.</summary>
    public static void SetText(Label label, string text)
    {
        if (label is MegaLabel mega && mega.AutoSizeEnabled) mega.SetTextAutoSize(text);
        else if (label.Text != text)
        {
            label.Text = text;
            if (label is MegaLabel ours) FitText(ours);
        }
    }

    /// <summary>
    /// Shrinks a label's text (between its MinFontSize and MaxFontSize) only as far as its box needs (#92). Only a label
    /// whose box doesn't come from its own text can be too small, and nothing may feed back:
    /// <list type="bullet">
    /// <item>In a container, a label that trims or clips gets its width from the container.</item>
    /// <item>Outside one, the width its anchors and offsets give (#96, review of #93: not its size — Godot never makes a
    /// label narrower than its text, so a label placed at 0 × 0 that grew to its text measured (text − outline) and lost
    /// a step at every resize). None (0): it is sized by its text and stays at full size.</item>
    /// <item>A wrapped label (#96: before, wrapped ones never shrank) outside a container fits its lines in the height
    /// its anchors and offsets give.</item>
    /// </list>
    /// Before the label is placed it keeps the full size; the Resized signal brings it back here.
    /// </summary>
    public static void FitText(MegaLabel label)
    {
        int max = label.MaxFontSize, min = Math.Min(label.MinFontSize, max);
        int size = max;
        if (!string.IsNullOrEmpty(label.Text) && label.GetThemeFont(ThemeConstants.Label.Font) is { } font && Box(label) is { } box)
        {
            int outline = label.GetThemeConstant(ThemeConstants.Label.OutlineSize);
            if (label.AutowrapMode == TextServer.AutowrapMode.Off)
            {
                float room = box.X - outline;
                while (size > min && font.GetStringSize(label.Text, HorizontalAlignment.Left, -1, size).X > room) size--;
            }
            else if (box.Y > 1)
            {
                float width = Math.Max(1, box.X - outline);
                float lineGap = label.GetThemeConstant(ThemeConstants.Label.LineSpacing);
                while (size > min && WrappedHeight(font, label.Text, width, size, lineGap) > box.Y) size--;
            }
        }
        if (label.GetThemeFontSize(ThemeConstants.Label.FontSize) != size) label.AddThemeFontSizeOverride(ThemeConstants.Label.FontSize, size);
    }


    /// <summary>The box a label on one line needs to show all its text at full size: what <see cref="FitText"/> measures, in whole pixels.</summary>
    public static float FullWidth(Label label)
    {
        if (string.IsNullOrEmpty(label.Text) || label.GetThemeFont(ThemeConstants.Label.Font) is not { } font) return 0;
        int size = label is MegaLabel mega ? mega.MaxFontSize : label.GetThemeFontSize(ThemeConstants.Label.FontSize);
        return MathF.Ceiling(font.GetStringSize(label.Text, HorizontalAlignment.Left, -1, size).X) + label.GetThemeConstant(ThemeConstants.Label.OutlineSize);
    }

    private const string GroupMaxMeta = "sl_group_max";

    /// <summary>
    /// #96 (test-041): labels side by side (a row of buttons) at one size: each fits its own box (<see cref="FitText"/>),
    /// then all take the smallest of those sizes, so a long word doesn't make one button's text smaller than its
    /// neighbours'. Again whenever one of them is resized (a language's font, a new width).
    /// </summary>
    public static void FitTogether(params Label[] labels)
    {
        MegaLabel[] megas = labels.OfType<MegaLabel>().ToArray();
        if (megas.Length < 2) return;
        foreach (MegaLabel m in megas)
        {
            if (!m.HasMeta(GroupMaxMeta)) m.SetMeta(GroupMaxMeta, m.MaxFontSize);
        }
        bool busy = false;
        void Fit()
        {
            if (busy) return;
            busy = true;
            try
            {
                int common = int.MaxValue;
                foreach (MegaLabel m in megas)
                {
                    if (!GodotObject.IsInstanceValid(m)) return;
                    m.MaxFontSize = m.GetMeta(GroupMaxMeta).AsInt32();
                    FitText(m);
                    common = Math.Min(common, m.GetThemeFontSize(ThemeConstants.Label.FontSize));
                }
                foreach (MegaLabel m in megas)
                {
                    m.MaxFontSize = Math.Max(common, m.MinFontSize);
                    FitText(m);
                }
            }
            finally
            {
                busy = false;
            }
        }
        foreach (MegaLabel m in megas)
        {
            m.Connect(Control.SignalName.Resized, Callable.From(Fit));
            m.Connect(Node.SignalName.Ready, Callable.From(Fit));
        }
    }

    /// <summary>The box a label's text must fit, or null when its text decides its size (see <see cref="FitText"/>).</summary>
    private static Vector2? Box(Label label)
    {
        if (label.GetParent() is Container)
        {
            bool cut = label.TextOverrunBehavior != TextServer.OverrunBehavior.NoTrimming || label.ClipText;
            return cut && label.AutowrapMode == TextServer.AutowrapMode.Off && label.Size.X > 1 ? label.Size : null;
        }
        return LaidOutSize(label.AnchorLeft, label.AnchorRight, label.OffsetLeft, label.OffsetRight, label.AnchorTop, label.AnchorBottom,
            label.OffsetTop, label.OffsetBottom, label.GetParent() is Control p ? p.Size : label.GetParentAreaSize());
    }

    /// <summary>The size anchors and offsets give inside a parent of <paramref name="parent"/>; null when no width (#96).</summary>
    public static Vector2? LaidOutSize(float anchorLeft, float anchorRight, float offsetLeft, float offsetRight,
        float anchorTop, float anchorBottom, float offsetTop, float offsetBottom, Vector2 parent)
    {
        float w = (anchorRight - anchorLeft) * parent.X + offsetRight - offsetLeft;
        float h = (anchorBottom - anchorTop) * parent.Y + offsetBottom - offsetTop;
        return w > 1 ? new Vector2(w, h) : null;
    }

    private static float WrappedHeight(Font font, string text, float width, int size, float lineGap)
    {
        Vector2 s = font.GetMultilineStringSize(text, HorizontalAlignment.Left, width, size);
        int lines = Math.Max(1, (int)Math.Round(s.Y / Math.Max(1, font.GetHeight(size))));
        return s.Y + (lines - 1) * lineGap;
    }

    /// <summary>Shows a game error popup. <paramref name="body"/> is rich text: escape anything another player wrote.</summary>
    public static void Popup(string title, string body)
    {
        try
        {
            if (MegaCrit.Sts2.Core.Nodes.CommonUi.NModalContainer.Instance is not { } modals)
            {
                LoungeLog.Warn("popup not shown, the game has no place for it: " + title);
                return;
            }
            // The game shows one dialog at a time and drops a second one (#222): the log has the words then.
            if (modals.OpenModal is { } other)
            {
                LoungeLog.Warn($"popup not shown, {other.GetType().Name} is open: {title}");
                return;
            }
            if (MegaCrit.Sts2.Core.Nodes.CommonUi.NErrorPopup.Create(title, body, false) is { } popup) modals.Add(popup);
        }
        catch (Exception e)
        {
            LoungeLog.Warn("could not show popup: " + e.Message);
        }
    }

    /// <summary>Sets all four anchors and offsets at once, like a .tscn node does.</summary>
    public static void Place(Control c, float anchorLeft, float anchorTop, float anchorRight, float anchorBottom,
        float left, float top, float right, float bottom)
    {
        c.AnchorLeft = anchorLeft;
        c.AnchorTop = anchorTop;
        c.AnchorRight = anchorRight;
        c.AnchorBottom = anchorBottom;
        c.OffsetLeft = left;
        c.OffsetTop = top;
        c.OffsetRight = right;
        c.OffsetBottom = bottom;
    }

    public static void IgnoreMouseRecursive(Node node)
    {
        foreach (Node child in node.GetChildren())
        {
            if (child is Control c) c.MouseFilter = Control.MouseFilterEnum.Ignore;
            IgnoreMouseRecursive(child);
        }
    }
}
