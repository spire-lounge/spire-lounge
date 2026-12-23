using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using SpireLounge.Core;

namespace SpireLounge.UI;

/// <summary>
/// Country flags (#77). The game's fonts (and Windows) can't draw flag emoji, so the flags are one small picture —
/// <c>art/flags/flags.png</c>, every country at 32×24, from flag-icons (MIT) — embedded in this DLL with its index
/// (<see cref="FlagAtlasIndex"/>) and decoded with Godot's PNG loader, the same on Windows and Mac. A code the atlas
/// lacks has no flag (callers show the code as text). Source and license: art/flags/README.md.
/// </summary>
internal static class Flags
{
    public const string AtlasResource = "SpireLounge.Art.flags.png";
    public const string IndexResource = "SpireLounge.Art.flags.txt";

    private static Texture2D? _atlas;
    private static FlagAtlasIndex? _index;
    private static readonly Dictionary<string, AtlasTexture> Cache = new(StringComparer.Ordinal);

    /// <summary>The atlas index (empty when the resources can't be read: no flags, codes as text).</summary>
    public static FlagAtlasIndex Index
    {
        get
        {
            Load();
            return _index!;
        }
    }

    /// <summary>True when there is a flag picture for <paramref name="code"/>.</summary>
    public static bool Has(string? code) => Texture(code) != null;

    /// <summary>The flag as a texture, or null.</summary>
    public static Texture2D? Texture(string? code)
    {
        if (code == null) return null;
        if (Cache.TryGetValue(code, out AtlasTexture? cached)) return cached;
        Load();
        if (_atlas == null || _index!.Cell(code) is not { } cell) return null;
        var texture = new AtlasTexture { Atlas = _atlas, Region = new Rect2(cell.X, cell.Y, cell.Width, cell.Height) };
        Cache[code] = texture;
        return texture;
    }

    /// <summary>A flag <paramref name="height"/> pixels tall (4:3), or null when there is no flag for the code.</summary>
    public static TextureRect? Icon(string? code, int height)
    {
        if (Texture(code) == null) return null;
        var rect = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        Set(rect, code, height);
        return rect;
    }

    /// <summary>Points <paramref name="rect"/> at another flag (hidden when there is none).</summary>
    public static void Set(TextureRect rect, string? code, int height)
    {
        Texture2D? texture = Texture(code);
        rect.Texture = texture;
        rect.Visible = texture != null;
        var size = new Vector2((float)Math.Round(height * 4 / 3.0), height);
        rect.CustomMinimumSize = size;
        rect.Size = size;
    }

    private static void Load()
    {
        if (_index != null) return;
        _index = FlagAtlasIndex.Empty;
        try
        {
            if (Read(IndexResource) is not { } index || Read(AtlasResource) is not { } png)
            {
                LoungeLog.Warn("flags: the atlas is not in the DLL; country codes show as text");
                return;
            }
            FlagAtlasIndex parsed = FlagAtlasIndex.Parse(System.Text.Encoding.UTF8.GetString(index));
            _atlas = LoungeArt.FromPng(png, AtlasResource);
            if (_atlas != null) _index = parsed;
        }
        catch (Exception e)
        {
            LoungeLog.Warn("flags: could not read the atlas: " + e.Message);
        }
    }

    private static byte[]? Read(string resource)
    {
        using Stream? s = typeof(Flags).Assembly.GetManifestResourceStream(resource);
        if (s == null) return null;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }
}
