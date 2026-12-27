using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>
/// Every Harmony patch class in src/SpireLounge/Patches is applied in <c>LoungeMod.Initialize</c>. The mod applies
/// each patch on its own (<c>Patch(typeof(X))</c>), so a patch class without that line compiles and silently does
/// nothing — the #60 merge lost <c>AscensionCapPatch</c>'s line and "Take lower unlocks" (#58) was off in 0.22.0 and
/// 0.23.0 (found in #70).
/// </summary>
public class PatchRegistrationTests
{
    private static string SourceDir()
    {
        for (DirectoryInfo? d = new(System.AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string candidate = Path.Combine(d.FullName, "src", "SpireLounge");
            if (File.Exists(Path.Combine(candidate, "LoungeMod.cs"))) return candidate;
        }
        throw new DirectoryNotFoundException("src/SpireLounge not found above " + System.AppContext.BaseDirectory);
    }

    private static readonly Regex PatchClass = new(
        @"\[HarmonyPatch(?:\([^\n]*\))?\]\s*(?:\[[^\n]*\]\s*)*(?:internal|public)\s+static\s+class\s+(\w+)", RegexOptions.CultureInvariant);

    public static IEnumerable<object[]> PatchClasses() =>
        Directory.GetFiles(Path.Combine(SourceDir(), "Patches"), "*.cs")
            .SelectMany(f => PatchClass.Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value))
            .Select(name => new object[] { name });

    [Fact]
    public void FindsThePatchClasses()
    {
        var names = PatchClasses().Select(o => (string)o[0]).ToList();
        Assert.Contains("JoinGatePatch", names);
        Assert.Contains("AscensionCapPatch", names);
        Assert.Contains("AscensionGuardPatch", names);
        Assert.Contains("AscensionGatePopupPatch", names);
        Assert.Contains("ChatMousePatch", names); // [HarmonyPatch] with TargetMethods (#214)
    }

    [Theory]
    [MemberData(nameof(PatchClasses))]
    public void EveryPatchIsApplied(string patchClass)
    {
        string init = File.ReadAllText(Path.Combine(SourceDir(), "LoungeMod.cs"));
        Assert.True(init.Contains($"Patch(typeof({patchClass}))"),
            $"{patchClass} is never applied: add Patch(typeof({patchClass})); to LoungeMod.Initialize");
    }
}
