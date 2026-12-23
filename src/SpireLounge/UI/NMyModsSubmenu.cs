using System;
using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;

namespace SpireLounge.UI;

/// <summary>
/// "My Mods" (M3, #13): the Lounge's screen for turning mods on and off from inside the game. Opened from the
/// Lounge; laid out like it (title, translucent panel, pill buttons, the game's back button). The page is
/// <see cref="ModsView"/>, which the hosting settings show too (#170); [Apply and Quit] runs <see cref="ModChangeFlow"/>.
/// The game's own Settings → Mods screen is left as it is (no patch).
/// </summary>
internal sealed class NMyModsSubmenu : NSubmenu
{
    private static readonly ConditionalWeakTable<NSubmenuStack, NMyModsSubmenu> ByStack = new();

    private ModsView _view = null!;

    protected override Control? InitialFocusedControl => _view.DefaultFocus;

    /// <summary>Pushes the screen on the stack that <paramref name="from"/> (a screen on it) belongs to.</summary>
    public static void Open(NSubmenu from)
    {
        try
        {
            if (from.GetParent() is not NSubmenuStack stack) return;
            if (!ByStack.TryGetValue(stack, out NMyModsSubmenu? screen) || !GodotObject.IsInstanceValid(screen))
            {
                screen = Create();
                screen.Visible = false;
                stack.AddChild(screen);
                ByStack.AddOrUpdate(stack, screen);
            }
            if (stack.Peek() == screen) return;
            stack.Push(screen);
        }
        catch (Exception e)
        {
            LoungeLog.Error("could not open My Mods: " + e);
        }
    }

    private static NMyModsSubmenu Create()
    {
        var screen = new NMyModsSubmenu { Name = "SpireLoungeMyMods", MouseFilter = MouseFilterEnum.Ignore };
        screen.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        screen.Build();
        return screen;
    }

    // The game's NSubmenu._Ready throws by design; subclasses call ConnectSignals instead.
    public override void _Ready()
    {
        ConnectSignals();
    }

    private void Build()
    {
        _view = new ModsView(() => LoungeTasks.Run(ModChangeFlow.ApplyAndQuitAsync(_view.Model), "apply mods and quit"));
        AddChild(_view.Root);

        NBackButton? back = UiKit.Instantiate<NBackButton>(UiKit.BackButtonScene);
        if (back == null) throw new InvalidOperationException("the game's back button scene is missing");
        back.Name = "BackButton";
        AddChild(back);
    }

    public override void OnSubmenuOpened()
    {
        base.OnSubmenuOpened();
        // Mods and settings can change between visits (the game's own mods screen, a Workshop download).
        _view.Load(ModChecklist.Read());
        _lastFocusedControl = null;
    }
}
