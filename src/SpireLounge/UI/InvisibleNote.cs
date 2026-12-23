using Godot;
using SpireLounge.Core;
using SpireLounge.Localization;
using SpireLounge.Steam;

namespace SpireLounge.UI;

/// <summary>
/// The line under "Who can join" (#48, test-019 A2): with a friends-only room and Steam set to Invisible (or Offline),
/// friends see the host offline, so neither the game's Join Friend screen nor the Lounge's friend rooms show the room.
/// An invite, a Lounge room and a room code still work. Shown in the hosting settings and the room setup.
/// </summary>
internal sealed class InvisibleNote
{
    public Control Root { get; }

    private readonly Label _label;

    public InvisibleNote(float indent)
    {
        var row = new MarginContainer { Name = "SpireLoungeInvisibleNote", MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        row.AddThemeConstantOverride("margin_left", (int)indent);
        _label = UiKit.Label(LoungeText.Get("HOST.invisible"), UiKit.RegularFont, 22, UiKit.Warn, minSize: 14, outline: 8, outlineColor: new Color(0, 0, 0, 0.6f));
        _label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        row.AddChild(_label);
        Root = row;
    }

    /// <summary>Shows the line when <paramref name="visibility"/> is friends-only and Steam hides this player; true when that changed.</summary>
    public bool Show(RoomVisibility visibility)
    {
        bool show = visibility == RoomVisibility.FriendsOnly && SteamStatus.HidesFromFriends();
        if (Root.Visible == show) return false;
        Root.Visible = show;
        if (show) LoungeLog.Info("hosting: Steam status hides this friends-only room from friends; showing the note");
        return true;
    }
}
