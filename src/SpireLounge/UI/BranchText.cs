using SpireLounge.Core;
using SpireLounge.Game;
using SpireLounge.Localization;

namespace SpireLounge.UI;

/// <summary>The game's Steam branch and version in words (#161): "Beta v0.115.0".</summary>
internal static class BranchText
{
    public static string Mine => Version(GameFacts.MyBranch, GameFacts.GameVersion);

    public static string Version(GameBranch branch, string version) => GameBranches.Label(Word(branch), version);

    /// <summary>"5 Stable rooms hidden" when all hidden rooms are on that branch, else "5 rooms on other versions hidden".</summary>
    public static string Hidden(GameBranch branch, int count) => LoungeText.Format(branch switch
    {
        GameBranch.Public => "LIST.hiddenPublic",
        GameBranch.Beta => "LIST.hiddenBeta",
        _ => "LIST.hiddenVersion",
    }, ("count", count));

    private static string Word(GameBranch branch) => branch switch
    {
        GameBranch.Public => LoungeText.Get("BRANCH.public"),
        GameBranch.Beta => LoungeText.Get("BRANCH.beta"),
        _ => "",
    };
}
