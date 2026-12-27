using System;
using System.Collections.Generic;
using System.Text;
using Godot;
using MegaCrit.Sts2.Core.Localization;

namespace SpireLounge.Localization;

/// <summary>
/// Lounge strings in the game's languages.
/// The keys are also merged into the game's own "main_menu_ui" table under "SPIRE_LOUNGE.",
/// so game widgets that take a localization key (the submenu button) show our text, and they follow
/// language changes the same way the game's own strings do.
/// Without a .pck the mod cannot ship localization files, hence the merge.
/// </summary>
internal static class LoungeText
{
    public const string GameTable = "main_menu_ui";
    public const string KeyPrefix = "SPIRE_LOUNGE";

    /// <summary>The game's body text for <c>NetError.Kicked</c> (<c>NErrorPopup.GetLocStringForReason</c>), replaced in our languages (#65).</summary>
    public const string KickedPopupKey = "NETWORK_ERROR.KICKED.body";

    private static bool _subscribed;
    private static bool _waitingForLocManager;

    /// <summary>Merges our strings into the game's table now, and again after every language change.</summary>
    public static void Install()
    {
        if (LocManager.Instance == null)
        {
            // Mods can initialize before the localization manager exists; try again next frame.
            if (!_waitingForLocManager && Engine.GetMainLoop() is SceneTree tree)
            {
                _waitingForLocManager = true;
                tree.ProcessFrame += RetryInstall;
            }
            return;
        }
        Merge();
        if (!_subscribed)
        {
            LocManager.Instance.SubscribeToLocaleChange(OnLocaleChange);
            _subscribed = true;
        }
    }

    private static void RetryInstall()
    {
        if (LocManager.Instance == null) return;
        if (Engine.GetMainLoop() is SceneTree tree) tree.ProcessFrame -= RetryInstall;
        _waitingForLocManager = false;
        Install();
    }

    /// <summary>
    /// #97: after a language change, once the game's tables hold our keys (merged by <see cref="Patches.LocaleChangePatch"/>
    /// before the game redraws, and again here): the Lounge's own windows put their words in the new language.
    /// </summary>
    public static event Action? LanguageChanged;

    private static void OnLocaleChange()
    {
        Merge();
        if (LanguageChanged is not { } changed) return;
        foreach (Delegate d in changed.GetInvocationList())
        {
            try
            {
                ((Action)d)();
            }
            catch (Exception e)
            {
                LoungeLog.Warn("redraw after the language change failed: " + e.Message);
            }
        }
    }

    /// <summary>Merges our strings into the game's table for the current language now (<see cref="Patches.LocaleChangePatch"/>).</summary>
    public static void MergeNow()
    {
        if (LocManager.Instance != null) Merge();
    }

    private static void Merge()
    {
        try
        {
            var merged = new Dictionary<string, string>(StringComparer.Ordinal);
            IReadOnlyDictionary<string, string> table = Table(Language);
            foreach (KeyValuePair<string, string> kv in table)
            {
                merged[KeyPrefix + "." + kv.Key] = kv.Value;
            }
            // #65: the game's "kicked" popup ("You were kicked from the game.") is only ever about the host sending the
            // player away — the game itself kicks nobody over Steam, the Lounge host does (and keeps them out of the
            // room). Said our way in our languages; other languages keep the game's own text.
            if (Language == "eng" || Strings.ByLanguage.ContainsKey(Language))
            {
                merged[KickedPopupKey] = table["KICK.popup"];
            }
            LocManager.Instance.GetTable(GameTable).MergeWith(merged);
        }
        catch (Exception e)
        {
            LoungeLog.Warn("could not add Lounge strings to the game's localization table: " + e.Message);
        }
    }

    /// <summary>The game's current language code ("eng", "kor", "zhs", "jpn", …).</summary>
    public static string Language => LocManager.Instance?.Language ?? "eng";

    // Every string table: Strings (lounge) and ModStrings (my mods, restarts, save protection).
    private static readonly (IReadOnlyDictionary<string, string> Eng, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> ByLanguage)[] Sources =
    {
        (Strings.Eng, Strings.ByLanguage),
        (ModStrings.Eng, ModStrings.ByLanguage),
        (ChatStrings.Eng, ChatStrings.ByLanguage), // #64
        (BlockStrings.Eng, BlockStrings.ByLanguage), // #72
        (ProfileStrings.Eng, ProfileStrings.ByLanguage), // #77
        (RoomChatStrings.Eng, RoomChatStrings.ByLanguage), // #66
        (FilterStrings.Eng, FilterStrings.ByLanguage), // #107
        (WaitStrings.Eng, WaitStrings.ByLanguage), // #199
    };

    /// <summary>True when any table has <paramref name="key"/> in English (every key has English).</summary>
    public static bool HasKey(string key)
    {
        foreach (var (eng, _) in Sources)
        {
            if (eng.ContainsKey(key)) return true;
        }
        return false;
    }

    private static IReadOnlyDictionary<string, string> Table(string language)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (eng, _) in Sources)
        {
            foreach (KeyValuePair<string, string> kv in eng) d[kv.Key] = kv.Value;
        }
        if (language == "eng") return d;
        foreach (var (_, byLanguage) in Sources)
        {
            if (!byLanguage.TryGetValue(language, out IReadOnlyDictionary<string, string>? tr)) continue;
            foreach (KeyValuePair<string, string> kv in tr) d[kv.Key] = kv.Value;
        }
        return d;
    }

    /// <summary>The string for <paramref name="key"/> in the current language (English when missing).</summary>
    public static string Get(string key)
    {
        foreach (var (_, byLanguage) in Sources)
        {
            if (byLanguage.TryGetValue(Language, out IReadOnlyDictionary<string, string>? tr) && tr.TryGetValue(key, out string? s)) return s;
        }
        foreach (var (eng, _) in Sources)
        {
            if (eng.TryGetValue(key, out string? e)) return e;
        }
        LoungeLog.Warn("missing string " + key);
        return key;
    }

    /// <summary>
    /// <see cref="Get"/> with "{name}" placeholders filled in. Values are inserted as-is:
    /// use <see cref="EscapeBbcode"/> first when the result goes into rich text.
    /// </summary>
    public static string Format(string key, params (string Name, object Value)[] args)
    {
        var sb = new StringBuilder(Get(key));
        foreach ((string name, object value) in args)
        {
            sb.Replace("{" + name + "}", Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    /// <summary>
    /// <see cref="Format"/> with "{count}" filled in, using "<paramref name="key"/>.one" when the count is 1 and the
    /// current language has that form (English singular). Languages without a ".one" key use the plain key for every
    /// count, never another language's singular.
    /// </summary>
    public static string Count(string key, int count, params (string Name, object Value)[] args)
    {
        string chosen = key;
        if (count == 1)
        {
            foreach (var (eng, byLanguage) in Sources)
            {
                if (!eng.ContainsKey(key)) continue;
                IReadOnlyDictionary<string, string> own = Language != "eng" && byLanguage.TryGetValue(Language, out IReadOnlyDictionary<string, string>? tr) && tr.ContainsKey(key)
                    ? tr
                    : eng;
                if (own.ContainsKey(key + ".one")) chosen = key + ".one";
                break;
            }
        }
        var all = new (string Name, object Value)[args.Length + 1];
        all[0] = ("count", count);
        args.CopyTo(all, 1);
        return Format(chosen, all);
    }

    /// <summary>The game-table key a hover tip reads its words from (#92): set just before the tip opens.</summary>
    public const string TipKey = "HINT.tip";

    /// <summary>
    /// Puts <paramref name="text"/> (plain, possibly filled in from a template) under <see cref="TipKey"/> in the game's
    /// table, so the game's hover tip, which reads a LocString, can show it (#92). One tip is open at a time.
    /// </summary>
    public static bool SetTip(string text)
    {
        try
        {
            if (LocManager.Instance == null) return false;
            LocManager.Instance.GetTable(GameTable).MergeWith(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [KeyPrefix + "." + TipKey] = EscapeBbcode(text).Replace("{", "(").Replace("}", ")"),
            });
            return true;
        }
        catch (Exception e)
        {
            LoungeLog.Warn("could not set the hover tip text: " + e.Message);
            return false;
        }
    }

    /// <summary>For text from other players shown in a rich-text widget: "[" can never open a tag.</summary>
    public static string EscapeBbcode(string text) => text.Replace("[", "[lb]");
}
