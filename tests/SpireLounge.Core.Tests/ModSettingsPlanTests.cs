using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

public class ModSettingsPlanTests
{
    private static ModSettingRow Row(string id, bool on, ModOrigin origin = ModOrigin.ModsFolder) => new(id, origin, on);

    private static ModSettingChange Change(string id, bool on, ModOrigin origin = ModOrigin.ModsFolder) => new(id, origin, on);

    [Fact]
    public void TurnsOneCopyOff_KeepsTheRest()
    {
        var current = new[] { Row("A", true), Row("B", true), Row("C", true) };
        ModSettingsResult r = ModSettingsPlan.Apply(current, new[] { Change("B", false) });
        Assert.True(r.Changed);
        Assert.Equal(new[] { Row("A", true), Row("B", false), Row("C", true) }, r.Rows);
    }

    [Fact]
    public void SameValues_NotChanged()
    {
        var current = new[] { Row("A", true), Row("B", false) };
        ModSettingsResult r = ModSettingsPlan.Apply(current, new[] { Change("A", true), Change("B", false) });
        Assert.False(r.Changed);
        Assert.Equal(current, r.Rows);
    }

    [Fact]
    public void MatchesIdAndSource_NotIdAlone()
    {
        // Local and Workshop copies of the same mod have their own rows (ModSettings.IsModDisabled: id + source).
        var current = new[] { Row("A", true, ModOrigin.ModsFolder), Row("A", true, ModOrigin.Workshop) };
        ModSettingsResult r = ModSettingsPlan.Apply(current, new[] { Change("A", false, ModOrigin.ModsFolder) });
        Assert.Contains(Row("A", false, ModOrigin.ModsFolder), r.Rows);
        Assert.Contains(Row("A", true, ModOrigin.Workshop), r.Rows);
    }

    [Fact]
    public void UnknownCopy_GetsANewRow()
    {
        // A Workshop item downloaded this session is not in the settings yet.
        var current = new[] { Row("A", true) };
        ModSettingsResult r = ModSettingsPlan.Apply(current, new[] { Change("New", true, ModOrigin.Workshop) });
        Assert.True(r.Changed);
        Assert.Equal(new[] { Row("A", true), Row("New", true, ModOrigin.Workshop) }, r.Rows);
    }

    [Fact]
    public void Order_MovesListedIdsToTheFront_RestKeepTheirOrder()
    {
        var current = new[] { Row("A", true), Row("B", true), Row("C", true), Row("D", true) };
        ModSettingsResult r = ModSettingsPlan.Apply(current, new ModSettingChange[0], new[] { "C", "A" });
        Assert.Equal(new[] { "C", "A", "B", "D" }, r.Rows.Select(x => x.Id));
        Assert.True(r.Changed);
    }

    [Fact]
    public void Order_WithIdsNotInstalled_IsHarmless()
    {
        var current = new[] { Row("A", true), Row("B", true) };
        ModSettingsResult r = ModSettingsPlan.Apply(current, new ModSettingChange[0], new[] { "Missing", "B" });
        Assert.Equal(new[] { "B", "A" }, r.Rows.Select(x => x.Id));
    }

    [Fact]
    public void SameId_EnabledCopyComesFirst()
    {
        // The game gives every copy of an id the flag of the first row with that id on the next startup.
        var current = new[] { Row("X", true), Row("A", true, ModOrigin.ModsFolder), Row("A", true, ModOrigin.Workshop) };
        ModSettingsResult r = ModSettingsPlan.Apply(current, new[] { Change("A", false, ModOrigin.ModsFolder) });
        Assert.Equal(new[] { Row("X", true), Row("A", true, ModOrigin.Workshop), Row("A", false, ModOrigin.ModsFolder) }, r.Rows);
    }

    [Fact]
    public void EmptyId_Ignored()
    {
        ModSettingsResult r = ModSettingsPlan.Apply(new List<ModSettingRow>(), new[] { Change("", true) });
        Assert.Empty(r.Rows);
        Assert.False(r.Changed);
    }
}
