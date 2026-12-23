using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SpireLounge.Core;

namespace SpireLounge.UI;

/// <summary>
/// Small icons from the game's .pck for the room list's status column, loaded once and cached.
/// A missing texture (e.g. after a game update) gives null and the status shows as text only.
/// </summary>
internal static class LoungeIcons
{
    private static readonly Dictionary<string, Texture2D?> Cache = new(StringComparer.Ordinal);
    private static string? _tickPath;

    /// <summary>#160: the beta moved it, so the first of its places this game has (looked up once).</summary>
    public static Texture2D? Tick => Load(_tickPath ??= GameAssets.Tick.FirstOrDefault(p => ResourceLoader.Exists(p)) ?? GameAssets.Tick[0]);
    public static Texture2D? Lock => Load(GameAssets.Lock);
    public static Texture2D? Friend => Load(GameAssets.Friend);
    public static Texture2D? Recent => Load(GameAssets.Clock);

    private static Texture2D? Load(string path)
    {
        if (Cache.TryGetValue(path, out Texture2D? cached)) return cached;
        Texture2D? tex = null;
        try
        {
            if (ResourceLoader.Exists(path)) tex = ResourceLoader.Load<Texture2D>(path);
        }
        catch (Exception e)
        {
            LoungeLog.Warn($"icon {path} not available: {e.Message}");
        }
        if (tex == null) LoungeLog.Warn($"icon {path} not found; shown as text only");
        Cache[path] = tex;
        return tex;
    }
}
