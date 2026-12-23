using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Localization.Fonts;
using SpireLounge.Core.Chat;
using SpireLounge.Localization;
using SpireLounge.Core;

namespace SpireLounge.UI;

/// <summary>
/// The chat's fonts (#64), from the game's own font files. "Game" and "Bold" are exactly what the game uses: in
/// Korean, Chinese, Japanese, Russian … that is the language's font (<c>FontManager.GetSubstituteFont</c>), as on every
/// game screen. The other three keep their Latin letters and fall back to the language's font for every letter they
/// lack, so a Korean line in "Monospace" still shows Hangul in the game's Korean font, never empty boxes.
/// </summary>
internal static class ChatFonts
{
    private const string KreonRegular = GameAssets.KreonRegular;
    private const string KreonBold = GameAssets.KreonBold;
    private const string Serif = GameAssets.SpectralBold;
    private const string Italic = GameAssets.BitterItalic;
    private const string Mono = GameAssets.SourceCodePro;

    private static readonly Dictionary<(ChatFont, string), Font?> Cache = new();

    public static Font? For(ChatFont font)
    {
        string language = LoungeText.Language;
        if (Cache.TryGetValue((font, language), out Font? cached)) return cached;
        Font? made = null;
        try
        {
            made = Make(font, language);
        }
        catch (Exception e)
        {
            LoungeLog.Warn($"chat font {font} not available: {e.Message}");
        }
        made ??= Load(KreonRegular);
        Cache[(font, language)] = made;
        return made;
    }

    private static Font? Make(ChatFont font, string language)
    {
        FontType type = font switch
        {
            ChatFont.Bold or ChatFont.Serif => FontType.Bold,
            ChatFont.Italic => FontType.Italic,
            _ => FontType.Regular,
        };
        Font? language_ = FontManager.GetSubstituteFont(language, type);
        switch (font)
        {
            case ChatFont.Game:
                return language_ ?? Load(KreonRegular);
            case ChatFont.Bold:
                return language_ ?? Load(KreonBold);
        }
        Font? latin = Load(font switch
        {
            ChatFont.Serif => Serif,
            ChatFont.Italic => Italic,
            _ => Mono,
        });
        if (latin == null) return language_ ?? Load(KreonRegular);
        var variation = new FontVariation { BaseFont = latin };
        var fallbacks = new Godot.Collections.Array<Font>();
        if (language_ != null) fallbacks.Add(language_);
        else if (Load(KreonRegular) is { } kreon) fallbacks.Add(kreon);
        variation.Fallbacks = fallbacks;
        return variation;
    }

    private static Font? Load(string path)
    {
        try
        {
            return ResourceLoader.Load<Font>(path, null, ResourceLoader.CacheMode.Reuse);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
