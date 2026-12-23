using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

public class ModChecklistModelTests
{
    private static ModListItem Item(string id, ModRunState state, bool enabled, bool gameplay = true, ModOrigin origin = ModOrigin.ModsFolder) =>
        new(id, id, "1.0.0", origin, gameplay, state, enabled);

    private static ModChecklistModel Model(params ModListItem[] items) => new(items, "SpireLounge");

    [Fact]
    public void Fresh_NoChanges()
    {
        ModChecklistModel m = Model(Item("A", ModRunState.Loaded, true), Item("B", ModRunState.OffInSettings, false));
        Assert.Empty(m.Changes);
        Assert.False(m.NeedsRestart);
        Assert.Equal(ModItemStatus.On, ModChecklistModel.StatusOf(m.Rows[0]));
        Assert.Equal(ModItemStatus.Off, ModChecklistModel.StatusOf(m.Rows[1]));
    }

    [Fact]
    public void Untick_Loaded_TurnsOffAfterRestart()
    {
        ModChecklistModel m = Model(Item("A", ModRunState.Loaded, true));
        Assert.True(m.Set(0, false));
        Assert.Equal(ModItemStatus.TurnsOffAfterRestart, ModChecklistModel.StatusOf(m.Rows[0]));
        Assert.Equal(new[] { new ModSettingChange("A", ModOrigin.ModsFolder, false) }, m.Changes);
        Assert.True(m.NeedsRestart);
        Assert.True(m.GameplayChanges);
    }

    [Fact]
    public void Tick_Off_TurnsOnAfterRestart_AndBackIsNoChange()
    {
        ModChecklistModel m = Model(Item("B", ModRunState.OffInSettings, false, gameplay: false));
        m.Set(0, true);
        Assert.Equal(ModItemStatus.TurnsOnAfterRestart, ModChecklistModel.StatusOf(m.Rows[0]));
        Assert.False(m.GameplayChanges);
        m.Set(0, false);
        Assert.Empty(m.Changes);
        Assert.False(m.NeedsRestart);
    }

    [Fact]
    public void SettingsAlreadyChanged_InTheGamesScreen_NeedsRestartWithoutChanges()
    {
        // Turned on in Settings → Mods, not restarted yet.
        ModChecklistModel m = Model(Item("B", ModRunState.OffInSettings, true));
        Assert.Empty(m.Changes);
        Assert.True(m.NeedsRestart);
        Assert.Single(m.Pending);
    }

    [Fact]
    public void WorkshopItemAddedThisSession_IsOnAfterRestart()
    {
        ModChecklistModel m = Model(Item("W", ModRunState.AddedAtRuntime, true, origin: ModOrigin.Workshop));
        Assert.Equal(ModItemStatus.TurnsOnAfterRestart, ModChecklistModel.StatusOf(m.Rows[0]));
        Assert.True(m.NeedsRestart);
    }

    [Fact]
    public void Failed_DoesntAskForARestart()
    {
        ModChecklistModel m = Model(Item("F", ModRunState.Failed, true));
        Assert.Equal(ModItemStatus.Failed, ModChecklistModel.StatusOf(m.Rows[0]));
        Assert.False(m.NeedsRestart);
        m.Set(0, false);
        Assert.Equal(ModItemStatus.Off, ModChecklistModel.StatusOf(m.Rows[0]));
        Assert.Equal(new[] { new ModSettingChange("F", ModOrigin.ModsFolder, false) }, m.Changes);
    }

    // ── a mod installed twice (#170) ──

    private static ModListItem Copy(ModOrigin origin, ModRunState state, bool enabled, string version = "1.0.0") =>
        new("D", "D", version, origin, true, state, enabled);

    [Fact]
    public void TwoCopies_OnlyTheLoadedOneIsListed()
    {
        // The user's screen (0.50.0): the Lounge in the mods folder and from the Workshop, both with a tick.
        ModChecklistModel m = Model(
            Item("A", ModRunState.Loaded, true),
            Copy(ModOrigin.Workshop, ModRunState.Duplicate, true),
            Copy(ModOrigin.ModsFolder, ModRunState.Loaded, true));
        Assert.Equal(new[] { "A", "D" }, m.Rows.Select(r => r.Item.Id));
        Assert.Equal(ModOrigin.ModsFolder, m.Rows[1].Item.Origin);
        Assert.Equal(ModOrigin.Workshop, m.Rows[1].AlsoIn);
        Assert.Null(m.Rows[0].AlsoIn);
        Assert.Equal(ModItemStatus.On, ModChecklistModel.StatusOf(m.Rows[1]));
        Assert.Equal(2, m.LoadedCount);
        Assert.False(m.NeedsRestart);
    }

    [Fact]
    public void TwoCopies_WorkshopLoaded_SaysModsFolder()
    {
        ModChecklistModel m = Model(Copy(ModOrigin.ModsFolder, ModRunState.Duplicate, true), Copy(ModOrigin.Workshop, ModRunState.Loaded, true, "1.1.0"));
        ModChecklistModel.Row r = Assert.Single(m.Rows);
        Assert.Equal(ModOrigin.Workshop, r.Item.Origin);
        Assert.Equal(ModOrigin.ModsFolder, r.AlsoIn);
    }

    [Fact]
    public void TwoCopies_Off_TurnsBothOff()
    {
        // Only the loaded one off: the other would load at the next start and the mod would still be on.
        ModChecklistModel m = Model(Copy(ModOrigin.ModsFolder, ModRunState.Loaded, true), Copy(ModOrigin.Workshop, ModRunState.Duplicate, true));
        m.Set(0, false);
        Assert.Equal(ModItemStatus.TurnsOffAfterRestart, ModChecklistModel.StatusOf(m.Rows[0]));
        Assert.Equal(new[] { new ModSettingChange("D", ModOrigin.ModsFolder, false), new ModSettingChange("D", ModOrigin.Workshop, false) }, m.Changes);
        m.Reset();
        Assert.Empty(m.Changes);
    }

    [Fact]
    public void TwoCopies_BothOff_OnTurnsOnTheOneThatWouldLoad()
    {
        ModChecklistModel m = Model(
            Copy(ModOrigin.ModsFolder, ModRunState.OffInSettings, false, "1.0.0"), Copy(ModOrigin.Workshop, ModRunState.OffInSettings, false, "1.2.0"));
        Assert.Equal("1.2.0", Assert.Single(m.Rows).Item.Version);
        Assert.False(m.Rows[0].Wanted);
        m.Set(0, true);
        Assert.Equal(new[] { new ModSettingChange("D", ModOrigin.Workshop, true) }, m.Changes);
    }

    [Theory]
    [InlineData("1.0.0", "1.0.0")] // the same: the game keeps the mods folder's
    [InlineData("1.0.0", "dev")] // can't be told: the mods folder's too
    public void TwoCopies_BothOff_NoHigherVersion_ShowsTheModsFolder(string folder, string workshop)
    {
        ModChecklistModel m = Model(
            Copy(ModOrigin.Workshop, ModRunState.OffInSettings, false, workshop), Copy(ModOrigin.ModsFolder, ModRunState.OffInSettings, false, folder));
        Assert.Equal(ModOrigin.ModsFolder, Assert.Single(m.Rows).Item.Origin);
    }

    [Fact]
    public void TwoCopies_TheOneLeftOffIsOnInTheSettings_IsNoChange()
    {
        // #157-1: the game writes "on" for every copy of a mod that is on; the copy it left off this time is no pending change.
        ModChecklistModel m = Model(Copy(ModOrigin.ModsFolder, ModRunState.Loaded, true), Copy(ModOrigin.Workshop, ModRunState.OffInSettings, true, "1.1.0"));
        Assert.Equal(ModOrigin.ModsFolder, Assert.Single(m.Rows).Item.Origin);
        Assert.Empty(m.Pending);
        Assert.Empty(m.Changes);
    }

    [Fact]
    public void TwoCopies_TheWinnerFailed_ShowsTheFailure()
    {
        ModChecklistModel m = Model(Copy(ModOrigin.ModsFolder, ModRunState.Duplicate, true), Copy(ModOrigin.Workshop, ModRunState.Failed, true, "1.1.0"));
        Assert.Equal(ModItemStatus.Failed, ModChecklistModel.StatusOf(Assert.Single(m.Rows)));
        Assert.False(m.NeedsRestart);
    }

    [Fact]
    public void TwoCopiesInOnePlace_AreOneChange()
    {
        ModChecklistModel m = Model(Copy(ModOrigin.ModsFolder, ModRunState.Loaded, true), Copy(ModOrigin.ModsFolder, ModRunState.Failed, true));
        Assert.Equal(ModOrigin.ModsFolder, Assert.Single(m.Rows).AlsoIn);
        m.Set(0, false);
        Assert.Single(m.Changes);
    }

    [Fact]
    public void ReadOnly_SaysWhatIsLoaded_AndTakesNoTicks()
    {
        // A saved run's lobby: B is on in the settings but not loaded, so it has no tick.
        var m = new ModChecklistModel(new[]
        {
            Item("SpireLounge", ModRunState.Loaded, true), Item("A", ModRunState.Loaded, false), Item("B", ModRunState.OffInSettings, true),
        }, "SpireLounge", readOnly: true);
        Assert.Equal(new[] { true, true, false }, m.Rows.Select(r => r.Wanted));
        Assert.Equal(new[] { ModItemStatus.On, ModItemStatus.On, ModItemStatus.Off }, m.Rows.Select(ModChecklistModel.StatusOf));
        Assert.False(m.Set(1, false));
        Assert.Empty(m.Changes);
        Assert.False(m.NeedsRestart);
    }

    [Fact]
    public void TheLounge_CantBeUnticked()
    {
        ModChecklistModel m = Model(Item("SpireLounge", ModRunState.Loaded, true, gameplay: false));
        Assert.False(m.Set(0, false));
        Assert.True(m.Rows[0].Wanted);
        Assert.Equal(ModItemStatus.Locked, ModChecklistModel.StatusOf(m.Rows[0]));
        Assert.Empty(m.Changes);
    }

    [Fact]
    public void Reset_GoesBackToTheSettings()
    {
        ModChecklistModel m = Model(Item("A", ModRunState.Loaded, true), Item("B", ModRunState.OffInSettings, false));
        m.Set(0, false);
        m.Set(1, true);
        m.Reset();
        Assert.Empty(m.Changes);
        Assert.True(m.Rows.All(r => r.Wanted == r.Item.EnabledInSettings));
    }

    [Fact]
    public void Set_OutOfRange_IsFalse()
    {
        Assert.False(Model().Set(0, true));
    }
}
