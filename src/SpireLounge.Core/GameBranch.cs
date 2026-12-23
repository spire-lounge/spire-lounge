using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SpireLounge.Core;

/// <summary>The Steam branch a game runs on, as far as the Lounge names it (#161).</summary>
public enum GameBranch
{
    /// <summary>Not told, or one players don't have (private beta, dev test): shown by its version alone.</summary>
    Unknown = 0,
    Public,
    Beta,
}

/// <summary>
/// <c>sl.br</c> (<see cref="LobbyKeys.Branch"/>) holds the name of the game's <c>PlatformBranch</c> member, in every
/// Lounge version. Anything else another player wrote there reads as <see cref="GameBranch.Unknown"/>.
/// </summary>
public static class GameBranches
{
    public const string PublicName = "Production";
    public const string BetaName = "PublicBeta";

    public static GameBranch Parse(string? name) => name switch
    {
        PublicName => GameBranch.Public,
        BetaName => GameBranch.Beta,
        _ => GameBranch.Unknown,
    };

    /// <summary>
    /// The one branch all hidden rooms are on, when it says why they are hidden; <see cref="GameBranch.Unknown"/> when
    /// they are mixed, one didn't tell, or it is this player's own branch (another version of it).
    /// </summary>
    public static GameBranch Common(IEnumerable<GameBranch> hidden, GameBranch mine)
    {
        List<GameBranch> all = hidden.Distinct().Take(2).ToList();
        return all.Count == 1 && all[0] != mine ? all[0] : GameBranch.Unknown;
    }

    /// <summary>"Beta v0.115.0"; the version alone for an unknown branch, "?" when neither is known.</summary>
    public static string Label(string branchWord, string version)
    {
        string text = (branchWord + " " + version).Trim();
        return text.Length > 0 ? text : "?";
    }
}

/// <summary>
/// The branch of a game folder from its Steam manifest (<c>appmanifest_2868840.acf</c>). Needed for a copy SteamCMD
/// downloaded into its own folder: the game asks the Steam client, which knows only the library's copy.
/// </summary>
public static partial class SteamManifest
{
    [GeneratedRegex("\"(MountedConfig|UserConfig)\"\\s*\\{([^{}]*)\\}", RegexOptions.CultureInvariant)]
    private static partial Regex ConfigRegex();

    [GeneratedRegex("\"BetaKey\"\\s+\"([^\"]*)\"", RegexOptions.CultureInvariant)]
    private static partial Regex BetaKeyRegex();

    /// <summary>The game's name for the branch (<c>PublicBeta</c> …, as in <c>sl.br</c>), or null when this is no manifest.</summary>
    public static string? BranchName(string acf)
    {
        if (!acf.Contains("\"AppState\"", StringComparison.Ordinal)) return null;
        string mounted = "", wanted = "";
        foreach (Match m in ConfigRegex().Matches(acf))
        {
            string key = BetaKeyRegex().Match(m.Groups[2].Value) is { Success: true } k ? k.Groups[1].Value : "";
            if (m.Groups[1].Value == "MountedConfig") mounted = key;
            else wanted = key;
        }
        // The same mapping as the game's PlatformBranchExtensions.FromName.
        return (mounted.Length > 0 ? mounted : wanted) switch
        {
            "" or "public" => GameBranches.PublicName,
            "public-beta" => GameBranches.BetaName,
            "dev-test" => "DevTest",
            string s when s.StartsWith("private-", StringComparison.Ordinal) => "PrivateBeta",
            _ => "None",
        };
    }
}
