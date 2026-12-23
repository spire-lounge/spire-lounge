using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using SpireLounge.Core;

namespace SpireLounge.UI;

/// <summary>
/// A row of character tickboxes that wraps onto more lines when they don't fit (#48): a beta game (two more
/// characters) or character mods can bring eight or more, and one line ran off the window. The tickboxes sit in a
/// flow container after the row's indent; once it has laid them out, <see cref="Lines"/> gives them line by line
/// for controller focus and <see cref="Relaid"/> says the lines changed, so the window links focus again.
/// </summary>
internal sealed class TickboxFlow
{
    /// <summary>The indented row: add it where the one-line row was.</summary>
    public HBoxContainer Root { get; }

    /// <summary>The lines changed after a layout (the window was opened, resized, or the row was shown).</summary>
    public event Action? Relaid;

    private readonly HFlowContainer _flow;
    private readonly List<NTickbox> _boxes = new();
    private List<int> _lastShape = new();

    public TickboxFlow(float indent, bool visible = true)
    {
        Root = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = visible, CustomMinimumSize = new Vector2(0, 60) };
        Root.AddThemeConstantOverride("separation", 16);
        Root.AddChild(new Control { CustomMinimumSize = new Vector2(indent, 0), MouseFilter = Control.MouseFilterEnum.Ignore });

        _flow = new HFlowContainer { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _flow.AddThemeConstantOverride("h_separation", 16);
        _flow.AddThemeConstantOverride("v_separation", 4);
        _flow.Connect(Container.SignalName.SortChildren, Callable.From(OnSorted));
        Root.AddChild(_flow);
    }

    public void Add(NTickbox box)
    {
        box.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        _flow.AddChild(box);
        _boxes.Add(box);
    }

    /// <summary>The visible tickboxes line by line, top to bottom (one line until the first layout).</summary>
    public List<List<Control>> Lines()
    {
        List<NTickbox> shown = _boxes.Where(b => GodotObject.IsInstanceValid(b) && b.Visible).ToList();
        return FocusGrid.Lines(shown.Select(b => b.Position.Y).ToList())
            .Select(line => line.Select(i => (Control)shown[i]).ToList())
            .ToList();
    }

    private void OnSorted()
    {
        // The flow sorts on every resize; tell the window only when the lines really changed.
        List<int> shape = Lines().Select(l => l.Count).ToList();
        if (shape.SequenceEqual(_lastShape)) return;
        _lastShape = shape;
        Relaid?.Invoke();
    }
}
