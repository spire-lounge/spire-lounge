using System.Collections.Generic;

namespace SpireLounge.Core;

/// <summary>
/// Every file of the game's .pck the Lounge loads by its path (#160, #161). A game update can move one — the beta
/// v0.115.0 renamed <c>compressed.sprites/</c> to <c>compressed_atlas.sprites/</c> and the ✔ icon vanished — so they are
/// all here, where each release can be checked against the public and the beta game. A path written anywhere else in
/// <c>src/SpireLounge</c> fails a unit test (<c>GameAssetsTests</c>).
/// </summary>
public static class GameAssets
{
    // Scenes
    public const string BackButtonScene = "res://scenes/ui/back_button.tscn";
    public const string LoadingOverlayScene = "res://scenes/screens/main_menu/loading_overlay.tscn";
    public const string SubmenuButtonScene = "res://scenes/ui/submenu_button.tscn";
    public const string TickboxScene = "res://scenes/ui/tickbox.tscn";
    public const string PaginatorScene = "res://scenes/screens/paginator.tscn";

    // Fonts
    public const string KreonBoldWide = "res://themes/kreon_bold_glyph_space_two.tres";
    public const string KreonBold = "res://themes/kreon_bold_glyph_space_one.tres";
    public const string KreonRegular = "res://themes/kreon_regular_glyph_space_one.tres";
    public const string SpectralBold = "res://themes/spectral_bold_shared.tres";
    public const string BitterItalic = "res://themes/bitter_medium_italic_glyph_space_one.tres";
    public const string SourceCodePro = "res://themes/source_code_pro_medium_shared.tres";

    // Pictures
    public const string Panel = "res://images/ui/tiny_nine_patch.png";
    public const string Button = "res://images/ui/reward_screen/reward_skip_button.png";
    public const string JoinIcon = "res://images/ui/main_menu/submenu_join.png";
    public const string QuestionMark = "res://images/ui/emote/question.png";

    /// <summary>The arrow of the game's settings paginator (scenes/screens/game_over_screen/settings_paginator_arrow.tscn).</summary>
    public const string LeftArrow = "res://images/packed/common_ui/settings_tiny_left_arrow.png";

    /// <summary>The top bar's settings gear.</summary>
    public const string Gear = "res://images/atlases/ui_atlas.sprites/top_bar/top_bar_settings.tres";
    public const string RightArrow = "res://images/atlases/ui_atlas.sprites/settings_tiny_right_arrow.tres";

    /// <summary>The small lock of the top panel's reminders.</summary>
    public const string Lock = "res://images/ui/top_panel/reminder_lock.png";

    /// <summary>The player silhouette of the character select screen: marks a room hosted by a Steam friend.</summary>
    public const string Friend = "res://images/packed/character_select/char_select_player_icon.png";

    /// <summary>The run timer's clock of the top bar: marks a room hosted by someone this player played with (#27).</summary>
    public const string Clock = "res://images/atlases/ui_atlas.sprites/top_bar/timer_icon.tres";

    /// <summary>The tick of the game's confirm button, where the beta (v0.115.0) and the public game (v0.111.1) have it.</summary>
    public static readonly IReadOnlyList<string> Tick = new[]
    {
        "res://images/atlases/compressed_atlas.sprites/confirm_button_tick.tres",
        "res://images/atlases/compressed.sprites/confirm_button_tick.tres",
    };

    /// <summary>What every game version must have: one path of each group.</summary>
    public static readonly IReadOnlyList<IReadOnlyList<string>> All = new[]
    {
        One(BackButtonScene), One(LoadingOverlayScene), One(SubmenuButtonScene), One(TickboxScene), One(PaginatorScene),
        One(KreonBoldWide), One(KreonBold), One(KreonRegular), One(SpectralBold), One(BitterItalic), One(SourceCodePro),
        One(Panel), One(Button), One(JoinIcon), One(QuestionMark), One(LeftArrow), One(Gear), One(RightArrow),
        One(Lock), One(Friend), One(Clock), Tick,
    };

    /// <summary>The groups no path of which <paramref name="exists"/>.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Missing(System.Func<string, bool> exists)
    {
        var missing = new List<IReadOnlyList<string>>();
        foreach (IReadOnlyList<string> group in All)
        {
            bool found = false;
            foreach (string path in group) found = found || exists(path);
            if (!found) missing.Add(group);
        }
        return missing;
    }

    private static IReadOnlyList<string> One(string path) => new[] { path };
}
