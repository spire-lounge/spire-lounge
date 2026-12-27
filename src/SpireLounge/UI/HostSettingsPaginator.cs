using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Nodes.Screens.Settings;
using SpireLounge.Core;

namespace SpireLounge.UI;

/// <summary>
/// The game's "◀ value ▶" choice (NPaginator, as in Settings → Screen shake), used in the hosting settings window
/// for who can join and (#30) the character rule. The chosen value is the text itself, so it never reads as either the state or the action, and
/// a controller changes it with left / right.
///
/// The game's scene (scenes/screens/paginator.tscn) has no script on its root: each settings row puts its own
/// NPaginator subclass there. We do the same in code: instantiate the scene, move its children under this node,
/// and own them so NPaginator.ConnectSignals finds "%Label" / "%VfxLabel" and the arrows find their NPaginator
/// parent. Like NScreenshakePaginator, _Ready calls ConnectSignals (NPaginator._Ready throws for subclasses).
/// </summary>
internal sealed class HostSettingsPaginator : NPaginator
{
    private const string ScenePath = GameAssets.PaginatorScene;

    private Action<int>? _onChanged;
    private bool _ready;
    private string? _instead;
    private int _behind;

    /// <summary>The paginator, or null when the game's scene is missing (the caller then shows a plain fallback).</summary>
    public static HostSettingsPaginator? Create(IReadOnlyList<string> options, int index, Action<int> onChanged, string name = "VisibilityPaginator")
    {
        Control? scene = UiKit.Instantiate<Control>(ScenePath);
        if (scene == null) return null;

        // The scene's own minimum (96 wide) relies on its fixed 324 x 64 rect; in a container it must ask for that rect.
        var size = new Vector2(scene.OffsetRight - scene.OffsetLeft, scene.OffsetBottom - scene.OffsetTop);
        var paginator = new HostSettingsPaginator
        {
            Name = name,
            CustomMinimumSize = size,
            Size = size,
            FocusMode = Control.FocusModeEnum.All,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            _onChanged = onChanged,
        };
        foreach (Node child in scene.GetChildren())
        {
            scene.RemoveChild(child);
            paginator.AddChild(child);
        }
        Own(paginator, paginator, scene);
        scene.QueueFree();
        // Re-register the unique names now that the paginator owns the labels.
        foreach (string unique in new[] { "LabelContainer/Mask/Label", "LabelContainer/Mask/VfxLabel" })
        {
            if (paginator.GetNodeOrNull(unique) is { } n)
            {
                n.UniqueNameInOwner = false;
                n.UniqueNameInOwner = true;
            }
        }

        paginator._options.AddRange(options);
        paginator._currentIndex = Math.Clamp(index, 0, Math.Max(0, options.Count - 1));
        return paginator;
    }

    /// <summary>Nodes the scene root owned (or that lost their owner when they left it) now belong to the paginator.</summary>
    private static void Own(Node node, Node owner, Node oldOwner)
    {
        foreach (Node child in node.GetChildren())
        {
            if (child.Owner == null || child.Owner == oldOwner) child.Owner = owner;
            Own(child, owner, oldOwner);
        }
    }

    public override void _Ready()
    {
        ConnectSignals();
        _ready = true;
        ShowCurrent();
    }

    public int Index => _currentIndex;

    public int OptionCount => _options.Count;

    /// <summary>Replaces the choices (#49: the ascension cap moves as players join) and shows <paramref name="index"/>, silently.</summary>
    public void SetOptions(IReadOnlyList<string> options, int index)
    {
        _options.Clear();
        _options.AddRange(options);
        Show(index);
    }

    /// <summary>Shows <paramref name="index"/> without telling the listener (the lobby already is there).</summary>
    public void Show(int index)
    {
        _currentIndex = Math.Clamp(index, 0, Math.Max(0, _options.Count - 1));
        ShowCurrent();
    }

    /// <summary>
    /// #214: words shown instead of the choice (the chat window is where the player dragged it, none of the listed places);
    /// null = the choice. They are no choice themselves: ◀ or ▶ goes back to the one behind them and tells the listener.
    /// </summary>
    public void ShowInstead(string? words)
    {
        if (_instead == words) return;
        _instead = words;
        _behind = _currentIndex;
        ShowCurrent();
    }

    private void ShowCurrent()
    {
        if (!_ready || _options.Count == 0) return;
        if (_label is MegaLabel label) label.SetTextAutoSize(_instead ?? _options[_currentIndex]);
    }

    protected override void OnIndexChanged(int index)
    {
        if (_instead != null)
        {
            _instead = null;
            _currentIndex = index = _behind;
        }
        ShowCurrent();
        try
        {
            _onChanged?.Invoke(index);
        }
        catch (Exception e)
        {
            LoungeLog.Error("paginator change failed: " + e);
        }
    }
}
