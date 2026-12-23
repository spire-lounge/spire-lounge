using Godot;
using SpireLounge.Core;

namespace SpireLounge.UI;

/// <summary>
/// The one way the Lounge shows a person next to their name (#77): name · language code · flag ("Moonfox EN 🇺🇸").
/// Every place that shows players uses it — the participant lines, the room row's host, the room detail's players,
/// the chat, the recent and blocked lists — so a name menu (#72) can be put on <see cref="Root"/> / <see cref="Name"/>
/// in one place: both carry the Steam id as metadata (<see cref="SteamIdMeta"/>).
/// <para>Callers make the name and language labels in their own style; the tag adds the flag (a picture — the game's
/// fonts have no flags) and, for a country the atlas lacks, the code as text in the language label's style. A part
/// that is unknown is hidden: an older Lounge shows only the name, "don't show" shows no country.</para>
/// </summary>
internal sealed class NameTag
{
    /// <summary>Metadata key on <see cref="Root"/> and <see cref="Name"/>: the person's Steam id (ulong as long).</summary>
    public const string SteamIdMeta = "spire_lounge_steam_id";

    public HBoxContainer Root { get; }
    public Label Name { get; }
    public Label Language { get; }
    public TextureRect Flag { get; }

    /// <summary>The country as text, when there is no flag picture for it.</summary>
    public Label CountryText { get; }

    public ulong SteamId { get; private set; }

    private readonly int _flagHeight;
    private bool _showTags = true;
    private string _language = "";
    private string? _country;

    /// <summary>
    /// A new tag in its own row: [name][language][flag]. <paramref name="codeLabel"/> makes a label in the caller's
    /// style for the language code and for a country without a picture (labels made in code can't be duplicated: a
    /// MegaLabel's script has no path).
    /// </summary>
    public NameTag(Label name, System.Func<Label> codeLabel, int flagHeight, int separation = 6)
        : this(new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore }, name, codeLabel(), codeLabel(), flagHeight, own: true)
    {
        Root.AddThemeConstantOverride("separation", separation);
    }

    private NameTag(HBoxContainer root, Label name, Label language, Label countryText, int flagHeight, bool own)
    {
        Root = root;
        Name = name;
        Language = language;
        CountryText = countryText;
        _flagHeight = flagHeight;
        if (own)
        {
            root.AddChild(name);
            root.AddChild(language);
        }
        Flag = new TextureRect
        {
            Name = "Flag",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
        };
        CountryText.Name = "Country";
        CountryText.Visible = false;
        // Right after the language label, wherever that sits in the row.
        int at = language.GetParent() == root ? language.GetIndex() + 1 : root.GetChildCount();
        root.AddChild(Flag);
        root.MoveChild(Flag, at);
        root.AddChild(CountryText);
        root.MoveChild(CountryText, at + 1);
        Language.Visible = false;
    }

    /// <summary>
    /// Adds the flag to a row that already holds <paramref name="name"/> and <paramref name="language"/> (the room row's
    /// host cell): the flag goes right after the language label, then <paramref name="countryText"/> (a label in the
    /// language label's style, for a country without a picture).
    /// </summary>
    public static NameTag Around(HBoxContainer row, Label name, Label language, Label countryText, int flagHeight) =>
        new(row, name, language, countryText, flagHeight, own: false);

    /// <summary>
    /// Shows <paramref name="steamId"/>: <paramref name="name"/> (null keeps the label's text), the language label ("KO",
    /// "" = none) and the country (alpha-2, null = none).
    /// </summary>
    public void Set(ulong steamId, string? name, string language, string? country)
    {
        SteamId = steamId;
        Root.SetMeta(SteamIdMeta, (long)steamId);
        Name.SetMeta(SteamIdMeta, (long)steamId);
        if (name != null) UiKit.SetText(Name, name);
        _language = language ?? "";
        _country = MemberCountries.Normalize(country);
        Apply();
    }

    /// <summary>False hides the language and the flag (the chat's "language and flag after names" option).</summary>
    public bool ShowTags
    {
        get => _showTags;
        set
        {
            _showTags = value;
            Apply();
        }
    }

    private void Apply()
    {
        Language.Visible = _showTags && _language.Length > 0;
        if (Language.Visible) UiKit.SetText(Language, _language);
        bool picture = _showTags && Flags.Has(_country);
        Flags.Set(Flag, picture ? _country : null, _flagHeight);
        CountryText.Visible = _showTags && _country != null && !picture;
        if (CountryText.Visible) UiKit.SetText(CountryText, _country!);
    }
}
