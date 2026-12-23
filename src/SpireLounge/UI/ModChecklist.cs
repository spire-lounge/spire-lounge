using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using SpireLounge.Core;
using SpireLounge.Game;
using SpireLounge.Localization;

namespace SpireLounge.UI;

/// <summary>
/// The mod checklist part (M3, #13): every mod the game found, one line each (#170: a mod installed twice shows the
/// copy that loaded, with a short tag for the other), with the game's tickbox for on/off, version, source (mods folder /
/// Workshop), gameplay or convenience, and what happens at the next restart.
/// It only draws and collects ticks; <see cref="ModsView"/> around it has the buttons.
/// The Lounge's own row can't be unticked (turning it off here would remove the screen that turns it back on);
/// the game's own Settings → Mods can still do it.
/// </summary>
internal sealed class ModChecklist
{
    private const int NameWidth = 560;
    private const int AlsoWidth = 250; // out of NameWidth, on a line that has the tag
    private const int ColumnGap = 12;
    private const int VersionWidth = 170;
    private const int SourceWidth = 190;
    private const int TypeWidth = 170;
    private const int RowHeight = 46;
    private const int Gap = 4;

    /// <summary>
    /// The autotest kit's <c>pretend mods</c> (#117): this many stand-in lines under the real ones, so a long mod list can
    /// be looked at without installing one. On screen only: not in <see cref="Model"/>, a tick flips back. 0 = off
    /// (always, outside a test run).
    /// </summary>
    internal static int LayoutTestRows { get; set; }

    private readonly VBoxContainer _rows;
    private readonly Label _empty;
    private readonly List<(NTickbox Box, Label Status)> _widgets = new();

    public Control Root { get; }

    public ModChecklistModel Model { get; private set; } = new(Array.Empty<ModListItem>(), "");

    /// <summary>Raised after the player ticks or unticks a row (and after <see cref="Load"/>).</summary>
    public event Action? Changed;

    /// <summary>The first tickbox, for controller focus. Null when there are no mods.</summary>
    public Control? DefaultFocus => _widgets.Count > 0 ? _widgets[0].Box : null;

    /// <summary>The tickboxes top to bottom, for controller focus.</summary>
    public IEnumerable<Control> Stops => _widgets.Select(w => (Control)w.Box).Concat(_standIns.Select(s => s.GetChild<Control>(0)));

    public ModChecklist()
    {
        var scroll = new ScrollContainer
        {
            Name = "SpireLoungeModChecklist",
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true,
            MouseFilter = Control.MouseFilterEnum.Pass,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        scroll.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        Root = scroll;

        _rows = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        _rows.AddThemeConstantOverride("separation", Gap);
        scroll.AddChild(_rows);

        _empty = UiKit.Label(LoungeText.Get("MODS.empty"), UiKit.RegularFont, 28, UiKit.Cream, minSize: 18, outline: 8, outlineColor: new Color(0, 0, 0, 0.5f));
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.Visible = false;
        _rows.AddChild(_empty);
    }

    /// <summary>The game's mods and settings as they are now.</summary>
    public static ModChecklistModel Read(bool readOnly = false) => new(ModSettingsWriter.Items(), "SpireLounge", readOnly);

    /// <summary>Rebuilds the rows for <paramref name="model"/>, with the ticks it has.</summary>
    public void Load(ModChecklistModel model)
    {
        foreach ((NTickbox box, Label _) in _widgets)
        {
            Node row = box.GetParent();
            _rows.RemoveChild(row);
            row.QueueFree();
        }
        _widgets.Clear();
        foreach (Node standIn in _standIns)
        {
            _rows.RemoveChild(standIn);
            standIn.QueueFree();
        }
        _standIns.Clear();

        Model = model;
        _empty.Visible = Model.Rows.Count == 0 && LayoutTestRows <= 0;
        for (int i = 0; i < Model.Rows.Count; i++) AddRow(i);
        for (int n = 1; n <= Math.Clamp(LayoutTestRows, 0, 99); n++) AddStandIn(n);
        Changed?.Invoke();
    }

    private readonly List<Node> _standIns = new();

    /// <summary>A stand-in line (#117, <see cref="LayoutTestRows"/>): the same parts as a real one; its tick flips back.</summary>
    private void AddStandIn(int n)
    {
        var line = new HBoxContainer { CustomMinimumSize = new Vector2(0, RowHeight), MouseFilter = Control.MouseFilterEnum.Ignore, Name = "StandInMod" + n };
        line.AddThemeConstantOverride("separation", ColumnGap);
        NTickbox box = UiKit.Tickbox("Stand-in mod " + n.ToString("00", System.Globalization.CultureInfo.InvariantCulture), new Vector2(NameWidth, RowHeight - 4), fontSize: 24);
        box.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        box.Connect(NTickbox.SignalName.Toggled, Callable.From<NTickbox>(t =>
        {
            if (t.IsNodeReady() && t.IsTicked) t.IsTicked = false;
        }));
        line.AddChild(box);
        line.AddChild(Cell("1.0." + n.ToString(System.Globalization.CultureInfo.InvariantCulture), VersionWidth, UiKit.Cream));
        line.AddChild(Cell(LoungeText.Get("MODS.source.folder"), SourceWidth, UiKit.Muted));
        line.AddChild(Cell(LoungeText.Get("MODS.other"), TypeWidth, UiKit.Muted));
        Label status = Cell(LoungeText.Get("MODS.status.off"), 0, UiKit.Dim);
        status.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        line.AddChild(status);
        _rows.AddChild(line);
        _standIns.Add(line);
    }

    /// <summary>Puts every tick back to what the settings say.</summary>
    public void Undo()
    {
        Model.Reset();
        for (int i = 0; i < _widgets.Count; i++) Show(i);
        Changed?.Invoke();
    }

    private void AddRow(int index)
    {
        ModChecklistModel.Row r = Model.Rows[index];
        var line = new HBoxContainer { CustomMinimumSize = new Vector2(0, RowHeight), MouseFilter = Control.MouseFilterEnum.Ignore };
        line.AddThemeConstantOverride("separation", ColumnGap);

        // #170: the other copy of a mod installed twice is a tag after the name, in the name's column.
        string? also = r.AlsoIn switch
        {
            ModOrigin.Workshop => "MODS.also.workshop",
            ModOrigin.ModsFolder => "MODS.also.folder",
            _ => null,
        };
        int nameWidth = also == null ? NameWidth : NameWidth - AlsoWidth - ColumnGap;
        NTickbox box = UiKit.Tickbox(r.Item.Name, new Vector2(nameWidth, RowHeight - 4), fontSize: 24);
        if (Model.ReadOnly) box.Modulate = new Color(1, 1, 1, 0.6f); // a tick flips back
        box.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        if (box.GetChildCount() > 1 && box.GetChild(1) is Label nameLabel) nameLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        // The IsTicked setter only swaps the art and needs the tickbox to be ready.
        box.Connect(Node.SignalName.Ready, Callable.From(() => box.IsTicked = Model.Rows[index].Wanted));
        box.Connect(NTickbox.SignalName.Toggled, Callable.From<NTickbox>(t => OnToggled(index, t)));
        line.AddChild(box);
        if (also != null)
        {
            Label tag = Cell(LoungeText.Get(also), AlsoWidth, UiKit.Dim);
            tag.Name = "AlsoIn"; // the autotest reads it
            line.AddChild(tag);
        }

        line.AddChild(Cell(r.Item.Version, VersionWidth, UiKit.Cream));
        line.AddChild(Cell(LoungeText.Get(r.Item.Origin == ModOrigin.Workshop ? "MODS.source.workshop" : "MODS.source.folder"), SourceWidth, UiKit.Muted));
        line.AddChild(Cell(LoungeText.Get(r.Item.AffectsGameplay ? "MODS.gameplay" : "MODS.other"), TypeWidth, r.Item.AffectsGameplay ? UiKit.Gold : UiKit.Muted));

        Label status = Cell("", 0, UiKit.Cream);
        status.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        line.AddChild(status);

        _rows.AddChild(line);
        _widgets.Add((box, status));
        Show(index);
    }

    private static Label Cell(string text, int width, Color color)
    {
        Label l = UiKit.Label(text, UiKit.RegularFont, 22, color, minSize: 14, outline: 6, outlineColor: new Color(0, 0, 0, 0.45f));
        l.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        if (width > 0) l.CustomMinimumSize = new Vector2(width, 0);
        return l;
    }

    private void OnToggled(int index, NTickbox box)
    {
        try
        {
            // A locked row (the Lounge) flips back.
            if (!Model.Set(index, box.IsTicked) && box.IsNodeReady()) box.IsTicked = Model.Rows[index].Wanted;
            Show(index);
            Changed?.Invoke();
        }
        catch (Exception e)
        {
            LoungeLog.Error("mod checklist toggle failed: " + e);
        }
    }

    private void Show(int index)
    {
        ModChecklistModel.Row r = Model.Rows[index];
        (NTickbox box, Label status) = _widgets[index];
        if (box.IsNodeReady() && box.IsTicked != r.Wanted) box.IsTicked = r.Wanted;
        (string key, Color color) = ModChecklistModel.StatusOf(r) switch
        {
            ModItemStatus.On => ("MODS.status.on", UiKit.Good),
            ModItemStatus.Off => ("MODS.status.off", UiKit.Dim),
            ModItemStatus.TurnsOnAfterRestart => ("MODS.status.turnsOn", UiKit.Warn),
            ModItemStatus.TurnsOffAfterRestart => ("MODS.status.turnsOff", UiKit.Warn),
            ModItemStatus.Failed => ("MODS.status.failed", UiKit.Bad),
            _ => ("MODS.status.locked", UiKit.Muted),
        };
        UiKit.SetText(status, LoungeText.Get(key));
        status.AddThemeColorOverride("font_color", color);
    }
}
