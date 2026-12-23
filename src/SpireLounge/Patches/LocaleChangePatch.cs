using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization;
using SpireLounge.Localization;

namespace SpireLounge.Patches;

/// <summary>
/// Patch #14 (#97, test-040): our strings go into the game's new tables before anything redraws in the new language.
/// <c>LocManager.TriggerLocaleChange</c> first calls <c>TranslationServer.SetLocale</c>, which sends every node the
/// translation-changed notification — the multiplayer menu's Lounge button (<c>NSubmenuButton.RefreshLabels</c>) reads
/// <c>SPIRE_LOUNGE.title</c> right then — and only afterwards calls the locale-change callbacks, ours among them. So the
/// button looked for our key in the freshly loaded table before it was merged in, and the game logged a LocException
/// on every language change. Merging here, in front of both, puts the keys in first; after the callbacks the Lounge's
/// own windows redraw their words (<see cref="LoungeText.LanguageChanged"/>).
/// </summary>
[HarmonyPatch(typeof(LocManager), "TriggerLocaleChange")]
internal static class LocaleChangePatch
{
    private static void Prefix()
    {
        try
        {
            LoungeText.MergeNow();
        }
        catch (Exception e)
        {
            LoungeLog.Warn("could not add Lounge strings before the language change: " + e.Message);
        }
    }
}
