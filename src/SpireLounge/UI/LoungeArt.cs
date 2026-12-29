using System;
using System.IO;
using Godot;
using SpireLounge.Core;
using SpireLounge.Game;

namespace SpireLounge.UI;

/// <summary>
/// The Lounge's own picture for the [Lounge] button of the multiplayer menu (#60), in the button's picture slot, where
/// the game puts its host / join / continue pictures (<see cref="GameCompat.ButtonPictureOf"/>). Two cuts of one scene,
/// both 378×288:
/// <list type="bullet">
/// <item>public game — <c>Icon</c>: framed like the game's pictures (transparent edge, cream band), shown at 284×216.</item>
/// <item>beta (#177) — <c>%SubmenuPortrait</c>: edge to edge, no frame; the portrait draws it at 252×192 (covered, the
/// same 21:16) under its own frame.</item>
/// </list>
/// The PNGs are embedded resources of this DLL (the mod has no .pck), decoded with Godot's own PNG loader, so it works
/// the same on Windows and Mac. If ours cannot be read the button falls back to the game's join picture.
/// The pictures are not under the code's license; where they come from is in the notices next to the DLL.
/// </summary>
internal static class LoungeArt
{
    public const string ButtonResource = "SpireLounge.Art.lounge-button.png";
    public const string PortraitResource = "SpireLounge.Art.lounge-portrait.png";

    private static readonly Embedded FramedArt = new(ButtonResource);
    private static readonly Embedded PortraitArt = new(PortraitResource);
    private static readonly LiveCache<string, Texture2D> JoinArt = new(GodotObject.IsInstanceValid, StringComparer.Ordinal); // #222: it is the game's, which may dispose it
    private static Texture2D? _join; // the last one handed out, for Which

    /// <summary>Set by the autotest kit (#60, <c>art</c>) to compare candidate pictures in the real menu. Null = ours.</summary>
    public static Texture2D? Override { get; private set; }

    /// <summary>The picture for a slot: the kit's override, ours (framed or not, as the slot wants), or the game's join picture.</summary>
    public static Texture2D? For(ButtonPicture slot) => Override ?? (slot.Framed ? FramedArt : PortraitArt).Texture ?? Join();

    /// <summary>Puts the picture into <paramref name="button"/>'s picture slot; false (warned once) when it has none.</summary>
    public static bool Apply(Node button)
    {
        if (GameCompat.ButtonPictureOf(button) is not { } slot) return false;
        if (For(slot) is { } tex) slot.Slot.Texture = tex;
        return true;
    }

    /// <summary>
    /// What <paramref name="texture"/> is, for the autotest kit (#177): "framed" or "portrait" (ours), "override" (the
    /// kit's), "join" (the game's join picture, ours unreadable), "other" (anything else — the scene's own picture), or
    /// null (none).
    /// </summary>
    public static string? Which(Texture2D? texture)
    {
        if (texture == null) return null;
        if (Override != null && ReferenceEquals(texture, Override)) return "override";
        if (FramedArt.Loaded && ReferenceEquals(texture, FramedArt.Texture)) return "framed";
        if (PortraitArt.Loaded && ReferenceEquals(texture, PortraitArt.Texture)) return "portrait";
        if (ReferenceEquals(texture, _join)) return "join";
        return "other";
    }

    /// <summary>Decodes a PNG into a texture; null (logged) when it is not a PNG Godot can read.</summary>
    public static Texture2D? FromPng(byte[] png, string what)
    {
        var image = new Image();
        Error err = image.LoadPngFromBuffer(png);
        if (err != Error.Ok || image.IsEmpty())
        {
            LoungeLog.Warn($"picture {what} could not be read ({err})");
            return null;
        }
        return ImageTexture.CreateFromImage(image);
    }

    /// <summary>Puts the picture on every [Lounge] button now on screen (after the kit changed it). Returns how many.</summary>
    public static int SetOverride(Texture2D? texture)
    {
        Override = texture;
        int n = 0;
        if (Engine.GetMainLoop() is SceneTree tree)
        {
            foreach (Node button in tree.Root.FindChildren(LoungeMenu.ButtonName, "", true, false))
            {
                if (Apply(button)) n++;
            }
        }
        return n;
    }

    private static Texture2D? Join() => _join = JoinArt.Get(UiKit.JoinIcon, path =>
    {
        try
        {
            return ResourceLoader.Exists(path) ? ResourceLoader.Load<Texture2D>(path) : null;
        }
        catch (Exception e)
        {
            LoungeLog.Warn($"picture {path} failed: {e.Message}");
            return null;
        }
    });

    /// <summary>One embedded PNG, decoded once on first use.</summary>
    private sealed class Embedded
    {
        private readonly string _resource;
        private Texture2D? _texture;

        public Embedded(string resource) => _resource = resource;

        public bool Loaded { get; private set; }

        public Texture2D? Texture
        {
            get
            {
                if (Loaded) return _texture;
                Loaded = true;
                try
                {
                    using Stream? s = typeof(LoungeArt).Assembly.GetManifestResourceStream(_resource);
                    if (s == null)
                    {
                        LoungeLog.Warn($"picture {_resource} is not in the DLL; the button keeps the game's join picture");
                        return null;
                    }
                    using var ms = new MemoryStream();
                    s.CopyTo(ms);
                    _texture = FromPng(ms.ToArray(), _resource);
                }
                catch (Exception e)
                {
                    LoungeLog.Warn($"picture {_resource} failed: {e.Message}");
                }
                return _texture;
            }
        }
    }
}
