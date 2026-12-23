using System;
using Godot;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using SpireLounge.Core;

namespace SpireLounge.UI;

/// <summary>
/// "◀ 2 / 3 ▶" under the Lounge list (#116): two small game buttons with the arrow of the game's settings paginator, and
/// the page between them. No words (#90). Shown only with more than one page. An arrow at its end dims and does nothing
/// (it keeps its place in the focus path, so a controller never jumps over it). A controller's LB / RB turn the page
/// from anywhere on the list (<see cref="PageHotkeys"/>); their glyphs show beside the arrows while a controller is in use.
/// </summary>
internal sealed class RoomPagerBar
{
    /// <summary>The arrow of the game's settings paginator (scenes/screens/game_over_screen/settings_paginator_arrow.tscn).</summary>
    private const string ArrowTexture = GameAssets.LeftArrow;

    public const float Width = 244;
    public const float Height = 48;

    /// <summary>How far the LB / RB glyphs reach out of the bar on each side (<see cref="HotkeyGlyph.Side.OutsideLeft"/>).</summary>
    public const float GlyphReach = 48;
    private const float ArrowWidth = 64;
    private const float Gap = 8;
    private const float DimAlpha = 0.35f;

    public Control Root { get; }
    public NButton Previous { get; }
    public NButton Next { get; }
    private readonly Label _label;

    public RoomPagerBar(Action onPrevious, Action onNext)
    {
        Root = new Control { Name = "LoungePager", MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };

        Previous = Arrow("LoungePagePrev", flip: false, onPrevious);
        UiKit.Place(Previous, 0, 0, 0, 0, 0, 0, ArrowWidth, Height);
        HotkeyGlyph.Add(Previous, PageHotkeys.PreviousAction, HotkeyGlyph.Side.OutsideLeft);
        Root.AddChild(Previous);

        _label = UiKit.Label("1 / 1", UiKit.BoldFont, 26, UiKit.Cream, minSize: 16, outline: 8, outlineColor: new Color(0, 0, 0, 0.5f));
        _label.Name = "LoungePageLabel";
        _label.HorizontalAlignment = HorizontalAlignment.Center;
        _label.VerticalAlignment = VerticalAlignment.Center;
        UiKit.Place(_label, 0, 0, 1, 0, ArrowWidth + Gap, 0, -(ArrowWidth + Gap), Height);
        Root.AddChild(_label);

        Next = Arrow("LoungePageNext", flip: true, onNext);
        UiKit.Place(Next, 1, 0, 1, 0, -ArrowWidth, 0, 0, Height);
        HotkeyGlyph.Add(Next, PageHotkeys.NextAction, HotkeyGlyph.Side.OutsideRight);
        Root.AddChild(Next);

        // #116 (▶ could not be reached with a pad): ◀ and ▶ are each other's neighbours; the game's own search
        // did not go from one to the other over the page number between them.
        Previous.FocusNeighborRight = new NodePath("../" + Next.Name);
        Next.FocusNeighborLeft = new NodePath("../" + Previous.Name);
    }

    public string Text => _label.Text;

    /// <summary>The page ("2 / 3") and whether each arrow still goes somewhere.</summary>
    public void Show(string text, bool canGoBack, bool canGoOn)
    {
        if (_label.Text != text) UiKit.SetText(_label, text);
        Dim(Previous, !canGoBack);
        Dim(Next, !canGoOn);
    }

    private static void Dim(NButton arrow, bool dim)
    {
        float a = dim ? DimAlpha : 1f;
        if (!Mathf.IsEqualApprox(arrow.Modulate.A, a)) arrow.Modulate = new Color(1, 1, 1, a);
    }

    private static NButton Arrow(string name, bool flip, Action onPressed)
    {
        NButton button = UiKit.TextButton("", new Vector2(ArrowWidth, Height), primary: false, onPressed, out Label caption, fontSize: 26);
        button.Name = name;
        Texture2D? texture = null;
        try
        {
            if (ResourceLoader.Exists(ArrowTexture)) texture = ResourceLoader.Load<Texture2D>(ArrowTexture);
        }
        catch (Exception e)
        {
            LoungeLog.Warn("page arrow texture: " + e.Message);
        }
        if (texture == null)
        {
            // A game update moved the arrow: a plain one, still no words.
            UiKit.SetText(caption, flip ? ">" : "<");
            return button;
        }
        var image = new TextureRect
        {
            Name = "Arrow",
            Texture = texture,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            FlipH = flip,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        UiKit.Place(image, 0.5f, 0.5f, 0.5f, 0.5f, -18, -18, 18, 18);
        button.AddChild(image);
        return button;
    }
}

/// <summary>
/// The page turns of the Lounge list (#116) on the game's own "tab left / tab right" inputs — a controller's LB / RB,
/// the keys the player bound to them (D / X by default) — like the game's tabbed screens. Bound on top of the game's
/// hotkeys while the list is on screen; the game itself skips them while a text field is being typed in.
/// </summary>
internal static class PageHotkeys
{
    public static string PreviousAction => MegaInput.viewDeckAndTabLeft;
    public static string NextAction => MegaInput.viewExhaustPileAndTabRight;

    /// <summary>Binds both; returns how to unbind them.</summary>
    public static Action Bind(Node owner, Action onPrevious, Action onNext)
    {
        if (NHotkeyManager.Instance is not { } manager) return () => { };
        // #124: through GameCompat, the beta's bindings take an owner node
        Action unbindPrevious = Game.GameCompat.BindHotkey(manager, PreviousAction, owner, Guard(onPrevious), released: false);
        Action unbindNext = Game.GameCompat.BindHotkey(manager, NextAction, owner, Guard(onNext), released: false);
        return () =>
        {
            unbindPrevious();
            unbindNext();
        };
    }

    private static Action Guard(Action action) => () =>
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            LoungeLog.Error("page hotkey failed: " + e);
        }
    };
}
