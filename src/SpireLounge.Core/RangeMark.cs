namespace SpireLounge.Core;

/// <summary>
/// The mark between the two ends of a range ("0 ~ 5" / "0 – 5"), by the game's language (#97, test-040). The game's
/// Latin font (Kreon) draws "~" small and high above the middle of the line, so languages written in it get an en
/// dash; Korean, Chinese and Japanese, whose fonts draw "~" in the middle and where it is the usual range mark, keep it.
/// </summary>
public static class RangeMark
{
    public const string Tilde = "~";
    public const string Dash = "–";

    public static string For(string? language) => language is "kor" or "zhs" or "zht" or "jpn" ? Tilde : Dash;
}
