using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using SpireLounge.Core;
using SpireLounge.Localization;

namespace SpireLounge.UI;

/// <summary>
/// The mods page (#170), one part in two places: the Lounge's [My Mods] (<see cref="NMyModsSubmenu"/>) and [Mods] in the
/// hosting settings (<see cref="HostSettingsWindow"/>). Title, a line with what is pending, the panel with the
/// <see cref="ModChecklist"/>, then [Undo] and [Apply and Quit], each shown only while there is something to undo or
/// apply. The place that holds it brings the back button and says what [Apply and Quit] does.
/// A read-only model (a lobby that continues a saved run) shows the list without the two buttons.
/// </summary>
internal sealed class ModsView
{
    public Control Root { get; }

    public ModChecklistModel Model => _checklist.Model;

    private readonly ModChecklist _checklist;
    private readonly Label _status;
    private readonly NButton _undoButton;
    private readonly NButton _applyButton;

    public ModsView(Action onApply)
    {
        Root = new Control { Name = "SpireLoungeModsView", MouseFilter = Control.MouseFilterEnum.Ignore };
        Root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        Label title = UiKit.Label(LoungeText.Get("MODS.title"), UiKit.TitleFont, 48, UiKit.Gold, minSize: 28, outline: 12, outlineColor: UiKit.GoldOutline);
        title.AddThemeColorOverride("font_shadow_color", Colors.Black);
        title.AddThemeConstantOverride("shadow_offset_x", 4);
        title.AddThemeConstantOverride("shadow_offset_y", 3);
        title.AddThemeConstantOverride("shadow_outline_size", 12);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        UiKit.Place(title, 0.5f, 0, 0.5f, 0, -651, 70, 651, 150);
        Root.AddChild(title);

        _status = UiKit.Label("", UiKit.RegularFont, 24, UiKit.Muted, minSize: 16, outline: 8, outlineColor: new Color(0, 0, 0, 0.5f));
        _status.HorizontalAlignment = HorizontalAlignment.Center;
        UiKit.Place(_status, 0.5f, 0, 0.5f, 0, -760, 150, 760, 192);
        Root.AddChild(_status);

        NinePatchRect panel = UiKit.Panel(UiKit.PanelTint);
        UiKit.Place(panel, 0.5f, 0.5f, 0.5f, 0.5f, -760, -330, 760, 310);
        Root.AddChild(panel);

        var margin = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 30);
        margin.AddThemeConstantOverride("margin_right", 26);
        margin.AddThemeConstantOverride("margin_top", 18);
        margin.AddThemeConstantOverride("margin_bottom", 22);
        panel.AddChild(margin);

        _checklist = new ModChecklist();
        margin.AddChild(_checklist.Root);

        _undoButton = UiKit.TextButton(LoungeText.Get("MODS.undo"), new Vector2(315, 78), primary: false, () => _checklist.Undo());
        UiKit.Place(_undoButton, 0.5f, 1, 0.5f, 1, -335, -167, -20, -89);
        Root.AddChild(_undoButton);

        _applyButton = UiKit.TextButton(LoungeText.Get("MODS.apply"), new Vector2(315, 78), primary: true, onApply);
        UiKit.Place(_applyButton, 0.5f, 1, 0.5f, 1, 20, -167, 335, -89);
        Root.AddChild(_applyButton);

        _checklist.Changed += Follow;
    }

    /// <summary>Shows <paramref name="model"/>, with the ticks it has.</summary>
    public void Load(ModChecklistModel model) => _checklist.Load(model);

    /// <summary>Where a controller starts: the first line.</summary>
    public Control? DefaultFocus => _checklist.DefaultFocus;

    /// <summary>[Apply and Quit] while it shows (focus comes back here when the question was answered with no).</summary>
    public Control? ApplyFocus => _applyButton.Visible ? _applyButton : null;

    /// <summary>The line under the title, the two buttons and the controller's way around follow the ticks.</summary>
    private void Follow()
    {
        int pending = Model.Pending.Count;
        UiKit.SetText(_status, Model.ReadOnly ? LoungeText.Get("HOST.mods.loadedRun")
            : pending == 0 ? LoungeText.Get("MODS.subtitle")
            : LoungeText.Format("MODS.pending", ("count", pending)));
        _status.AddThemeColorOverride("font_color", pending == 0 ? UiKit.Muted : UiKit.Warn);

        bool hadFocus = _undoButton.HasFocus() || _applyButton.HasFocus();
        _undoButton.Visible = Model.Changes.Count > 0;
        _applyButton.Visible = Model.NeedsRestart;
        LinkFocus();
        // [Undo] hides itself: a controller goes back to the list.
        if (hadFocus && !_undoButton.HasFocus() && !_applyButton.HasFocus()) _checklist.DefaultFocus?.GrabFocus();
    }

    /// <summary>The lines top to bottom, then the buttons; every neighbour is set, so focus never leaves the page.</summary>
    private void LinkFocus()
    {
        if (!Root.IsInsideTree()) return;
        FocusLines.Link(_checklist.Stops.Select(c => new List<Control> { c }).ToList(),
            new[] { _undoButton, _applyButton }.Where(b => b.Visible).Cast<Control>().ToList());
    }
}
