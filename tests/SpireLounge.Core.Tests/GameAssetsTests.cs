using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#160: every game file the Lounge loads by its path is in <see cref="GameAssets"/>, where the build and the kit check it.</summary>
public class GameAssetsTests
{
    private static string Src()
    {
        for (DirectoryInfo? d = new(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string candidate = Path.Combine(d.FullName, "src");
            if (File.Exists(Path.Combine(candidate, "SpireLounge", "SpireLounge.json"))) return candidate;
        }
        throw new DirectoryNotFoundException("src/SpireLounge not found above " + AppContext.BaseDirectory);
    }

    [Fact]
    public void EveryPathInTheClassIsChecked()
    {
        string text = File.ReadAllText(Path.Combine(Src(), "SpireLounge.Core", "GameAssets.cs"));
        var written = Regex.Matches(text, "\"(res://[^\"]+)\"").Select(m => m.Groups[1].Value).OrderBy(s => s, StringComparer.Ordinal);
        Assert.Equal(written, GameAssets.All.SelectMany(g => g).OrderBy(s => s, StringComparer.Ordinal));
    }

    [Fact]
    public void NoPathIsWrittenAnywhereElse()
    {
        var found = new List<string>();
        foreach (string dir in new[] { "SpireLounge", "SpireLounge.Core" })
        {
            foreach (string file in Directory.GetFiles(Path.Combine(Src(), dir), "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(Src(), file).Replace('\\', '/');
                if (rel.Contains("/obj/") || rel.Contains("/bin/") || rel == "SpireLounge.Core/GameAssets.cs") continue;
                if (File.ReadAllText(file).Contains("\"res://")) found.Add(rel);
            }
        }
        Assert.True(found.Count == 0, "Game paths outside GameAssets.cs (no check finds them when a game update moves them): " + string.Join(", ", found));
    }

    [Fact]
    public void AGroupIsMissingOnlyWhenNoneOfItsPathsExists()
    {
        Assert.Empty(GameAssets.Missing(_ => true));
        Assert.Equal(GameAssets.All.Count, GameAssets.Missing(_ => false).Count);
        Assert.Equal(2, GameAssets.Tick.Count);
        foreach (string here in GameAssets.Tick) // the beta's place, the public game's
        {
            Assert.Empty(GameAssets.Missing(p => p == here || !GameAssets.Tick.Contains(p)));
        }
        Assert.Equal(GameAssets.Tick, Assert.Single(GameAssets.Missing(p => !GameAssets.Tick.Contains(p))));
    }
}
