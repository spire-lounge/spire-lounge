using System;
using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>Every row of design doc §6.2, one or more tests each (the PR lists the mapping).</summary>
public class ModDiffTests
{
    private const ulong Me = 76561190000000002;
    private const uint Db = 0x5d828510;
    private const ulong WatcherWs = 3500000002;

    private static ModEntry Host(string id, string version, ulong? ws = null, bool gameplay = true) => new(id, version, ws, gameplay);

    private static InstalledMod Loaded(string id, string version, ulong? ws = null, bool gameplay = true) =>
        new(id, version, ws, gameplay, ws != null ? ModOrigin.Workshop : ModOrigin.ModsFolder, InstalledState.Loaded);

    private static InstalledMod Off(string id, string version, ulong? ws = null, bool gameplay = true) =>
        new(id, version, ws, gameplay, ws != null ? ModOrigin.Workshop : ModOrigin.ModsFolder, InstalledState.Off);

    private static RoomInfo Room(params ModEntry[] mods) => new()
    {
        LobbyId = 42,
        Protocol = LobbyKeys.ProtocolVersion,
        GameVersion = "v0.111.1",
        HostSteamId = 7,
        Members = 1,
        MaxMembers = 4,
        DbHash = Db,
        Mods = mods,
    };

    private static LocalProfile Profile(params InstalledMod[] installed) => new()
    {
        SteamId = Me,
        GameVersion = "v0.111.1",
        DbHash = Db,
        Mods = installed.Where(m => m.IsLoaded).Select(m => m.ToEntry()).ToList(),
        Installed = installed,
    };

    private static ModChange Only(ModDiffResult d) => Assert.Single(d.Gameplay);

    // ───────────────────────────── 일치 · match ─────────────────────────────

    [Fact]
    public void Match_SameIdAndVersionLoaded()
    {
        ModDiffResult d = ModDiff.Compute(Room(Host("BaseLib", "3.1.0", 1)), new[] { Loaded("BaseLib", "3.1.0", 1) });
        Assert.Equal(ModChangeKind.Match, Only(d).Kind);
        Assert.True(d.SameGameplayMods);
        Assert.Equal(0, d.ChangeCount);
    }

    [Fact]
    public void Match_IsJoinable()
    {
        JoinCheck c = Compatibility.Evaluate(Room(Host("BaseLib", "3.1.0", 1)), Profile(Loaded("BaseLib", "3.1.0", 1)));
        Assert.Equal(JoinVerdict.Joinable, c.Verdict);
        Assert.Equal(StatusBadge.Ready, StatusBadges.Of(c.Verdict));
    }

    [Fact]
    public void Match_WorkshopCopyMatchesMyLocalCopy()
    {
        // The host got it from the Workshop, I put the same version in my mods folder: the handshake only sees id-version.
        ModDiffResult d = ModDiff.Compute(Room(Host("BaseLib", "3.1.0", 1)), new[] { Loaded("BaseLib", "3.1.0") });
        Assert.Equal(ModChangeKind.Match, Only(d).Kind);
    }

    // ───────────────────────────── 켜기 · enable ─────────────────────────────

    [Fact]
    public void Enable_InstalledButOff()
    {
        ModDiffResult d = ModDiff.Compute(Room(Host("BaseLib", "3.1.0", 1)), new[] { Off("BaseLib", "3.1.0", 1) });
        ModChange c = Only(d);
        Assert.Equal(ModChangeKind.Enable, c.Kind);
        Assert.Equal("3.1.0", c.MyVersion);
        Assert.Equal(1, d.ChangeCount);
    }

    [Fact]
    public void Enable_TheOtherCopyOfADuplicate()
    {
        // mods folder 3.2.0 is loaded, the Workshop's 3.1.0 was turned off as a duplicate: switching copies fixes it.
        ModDiffResult d = ModDiff.Compute(Room(Host("BaseLib", "3.1.0", 1)),
            new[] { Loaded("BaseLib", "3.2.0"), Off("BaseLib", "3.1.0", 1) });
        Assert.Equal(ModChangeKind.Enable, Only(d).Kind);
    }

    [Fact]
    public void Enable_IsSyncWithCount()
    {
        JoinCheck c = Compatibility.Evaluate(Room(Host("BaseLib", "3.1.0", 1)), Profile(Off("BaseLib", "3.1.0", 1)));
        Assert.Equal(JoinVerdict.NeedsModSync, c.Verdict);
        Assert.Equal(1, c.ChangeCount);
        Assert.Equal(StatusBadge.Sync, StatusBadges.Of(c.Verdict));
    }

    // ───────────────────────────── 끄기 · disable ─────────────────────────────

    [Fact]
    public void Disable_GameplayModOnlyIHave()
    {
        ModDiffResult d = ModDiff.Compute(Room(), new[] { Loaded("OnlyMine", "1.0.0") });
        ModChange c = Only(d);
        Assert.Equal(ModChangeKind.Disable, c.Kind);
        Assert.Null(c.HostVersion);
        Assert.Equal("1.0.0", c.MyVersion);
        Assert.True(c.IsFixable);
    }

    [Fact]
    public void Disable_NotForModsThatAreAlreadyOff()
    {
        ModDiffResult d = ModDiff.Compute(Room(), new[] { Off("OnlyMine", "1.0.0") });
        Assert.Empty(d.Gameplay);
        Assert.True(d.SameGameplayMods);
    }

    [Fact]
    public void Disable_NotForMyNonGameplayMods()
    {
        ModDiffResult d = ModDiff.Compute(Room(), new[] { Loaded("UndoAndRestart", "0.115.0.3", 9, gameplay: false) });
        Assert.Empty(d.Gameplay);
        Assert.Equal(JoinVerdict.Joinable, Compatibility.Evaluate(Room(), Profile(Loaded("UndoAndRestart", "0.115.0.3", 9, gameplay: false))).Verdict);
    }

    // ───────────────────────────── 받기 · download ─────────────────────────────

    [Fact]
    public void Download_MissingWorkshopMod()
    {
        ModDiffResult d = ModDiff.Compute(Room(Host("WatcherPlayable", "1.2.0", WatcherWs)), Array.Empty<InstalledMod>());
        ModChange c = Only(d);
        Assert.Equal(ModChangeKind.Download, c.Kind);
        Assert.Equal(WatcherWs, c.WorkshopId);
        Assert.Null(c.MyVersion);
    }

    [Fact]
    public void Download_CountsTowardSync()
    {
        JoinCheck c = Compatibility.Evaluate(
            Room(Host("WatcherPlayable", "1.2.0", WatcherWs), Host("BaseLib", "3.1.0", 1)),
            Profile(Off("BaseLib", "3.1.0", 1), Loaded("OnlyMine", "1.0.0")));
        Assert.Equal(JoinVerdict.NeedsModSync, c.Verdict);
        Assert.Equal(3, c.ChangeCount); // download + enable + disable
    }

    // ───────────────────────────── 업데이트 · update ─────────────────────────────

    [Fact]
    public void Update_MyWorkshopCopyIsOlder()
    {
        ModDiffResult d = ModDiff.Compute(Room(Host("WatcherPlayable", "1.2.0", WatcherWs)), new[] { Loaded("WatcherPlayable", "1.1.0", WatcherWs) });
        ModChange c = Only(d);
        Assert.Equal(ModChangeKind.Update, c.Kind);
        Assert.Equal("1.1.0", c.MyVersion);
        Assert.Equal("1.2.0", c.HostVersion);
    }

    [Fact]
    public void Update_MyLocalCopyIsOlder_TheWorkshopCopyWillWin()
    {
        // The game loads the higher of two copies, so a newer Workshop download replaces an older mods-folder copy.
        ModDiffResult d = ModDiff.Compute(Room(Host("WatcherPlayable", "1.2.0", WatcherWs)), new[] { Loaded("WatcherPlayable", "1.1.0") });
        Assert.Equal(ModChangeKind.Update, Only(d).Kind);
    }

    [Fact]
    public void Update_WhenVersionsCannotBeOrdered()
    {
        ModDiffResult d = ModDiff.Compute(Room(Host("WatcherPlayable", "nightly-b", WatcherWs)), new[] { Loaded("WatcherPlayable", "nightly-a", WatcherWs) });
        Assert.Equal(ModChangeKind.Update, Only(d).Kind);
    }

    [Fact]
    public void Update_SameOrderButDifferentText()
    {
        // "1.2" and "1.2.0" order the same, but the handshake compares strings: still a difference, and Steam's copy is the host's best bet.
        ModDiffResult d = ModDiff.Compute(Room(Host("WatcherPlayable", "1.2.0", WatcherWs)), new[] { Loaded("WatcherPlayable", "1.2", WatcherWs) });
        Assert.Equal(ModChangeKind.Update, Only(d).Kind);
    }

    [Fact]
    public void Update_FourPartVersions()
    {
        ModDiffResult d = ModDiff.Compute(Room(Host("UndoLike", "0.115.0.3", 9)), new[] { Loaded("UndoLike", "0.115.0.2", 9) });
        Assert.Equal(ModChangeKind.Update, Only(d).Kind);
    }

    // ───────────────────────────── 호스트가 구버전 · host outdated ─────────────────────────────

    [Fact]
    public void HostOutdated_MyWorkshopCopyIsNewer()
    {
        ModDiffResult d = ModDiff.Compute(Room(Host("WatcherPlayable", "1.1.0", WatcherWs)), new[] { Loaded("WatcherPlayable", "1.2.0", WatcherWs) });
        ModChange c = Only(d);
        Assert.Equal(ModChangeKind.HostOutdated, c.Kind);
        Assert.True(c.IsBlocker);
        Assert.False(c.IsFixable);
    }

    [Fact]
    public void HostOutdated_FourPartVersions()
    {
        ModDiffResult d = ModDiff.Compute(Room(Host("UndoLike", "0.115.0.3", 9)), new[] { Loaded("UndoLike", "0.115.0.10", 9) });
        Assert.Equal(ModChangeKind.HostOutdated, Only(d).Kind);
    }

    [Fact]
    public void HostOutdated_IsBlocked_EvenWithFixableLines()
    {
        JoinCheck c = Compatibility.Evaluate(
            Room(Host("WatcherPlayable", "1.1.0", WatcherWs), Host("BaseLib", "3.1.0", 1)),
            Profile(Loaded("WatcherPlayable", "1.2.0", WatcherWs), Off("BaseLib", "3.1.0", 1)));
        Assert.Equal(JoinVerdict.ModsIncompatible, c.Verdict);
        Assert.Equal(0, c.ChangeCount); // no ⟳N on a ✖ room
        Assert.Equal(1, c.Mods!.ChangeCount); // but the table still knows what else differs
        Assert.Equal(StatusBadge.Blocked, StatusBadges.Of(c.Verdict));
    }

    // ───────────────────────────── 수동 설치 필요 · manual install ─────────────────────────────

    [Fact]
    public void ManualInstall_MissingModsFolderMod()
    {
        ModDiffResult d = ModDiff.Compute(Room(Host("LoungeTestA", "1.0.0")), Array.Empty<InstalledMod>());
        ModChange c = Only(d);
        Assert.Equal(ModChangeKind.ManualInstall, c.Kind);
        Assert.Null(c.WorkshopId); // nothing to open or fetch (§6.5)
        Assert.True(c.IsBlocker);
    }

    [Fact]
    public void ManualInstall_ModsFolderModInAnotherVersion()
    {
        ModDiffResult d = ModDiff.Compute(Room(Host("LoungeTestA", "1.1.0")), new[] { Loaded("LoungeTestA", "1.0.0") });
        ModChange c = Only(d);
        Assert.Equal(ModChangeKind.ManualInstall, c.Kind);
        Assert.Equal("1.0.0", c.MyVersion);
    }

    [Fact]
    public void ManualInstall_ButTheRightVersionIsInstalledAndOff_IsEnable()
    {
        ModDiffResult d = ModDiff.Compute(Room(Host("LoungeTestA", "1.0.0")), new[] { Off("LoungeTestA", "1.0.0") });
        Assert.Equal(ModChangeKind.Enable, Only(d).Kind);
    }

    [Fact]
    public void ManualInstall_IsBlocked()
    {
        JoinCheck c = Compatibility.Evaluate(Room(Host("LoungeTestA", "1.0.0")), Profile());
        Assert.Equal(JoinVerdict.ModsIncompatible, c.Verdict);
    }

    // ───────────────────────────── 순서 · order (recommendation only) ─────────────────────────────

    [Fact]
    public void Order_SameSetDifferentOrder_IsOnlyARecommendation()
    {
        RoomInfo room = Room(Host("BaseLib", "3.1.0", 1), Host("WatcherPlayable", "1.2.0", WatcherWs));
        LocalProfile me = Profile(Loaded("WatcherPlayable", "1.2.0", WatcherWs), Loaded("BaseLib", "3.1.0", 1));
        JoinCheck c = Compatibility.Evaluate(room, me);
        Assert.Equal(JoinVerdict.Joinable, c.Verdict); // ✔ stays
        Assert.True(c.Mods!.OrderDiffers);
        Assert.Equal(0, c.Mods.ChangeCount);
    }

    [Fact]
    public void Order_SameOrder_NoRecommendation()
    {
        RoomInfo room = Room(Host("BaseLib", "3.1.0", 1), Host("WatcherPlayable", "1.2.0", WatcherWs));
        ModDiffResult d = ModDiff.Compute(room, new[] { Loaded("BaseLib", "3.1.0", 1), Off("Other", "1.0.0"), Loaded("WatcherPlayable", "1.2.0", WatcherWs) });
        Assert.False(d.OrderDiffers);
    }

    [Fact]
    public void Order_NotReportedWhenModsDiffer()
    {
        RoomInfo room = Room(Host("BaseLib", "3.1.0", 1), Host("WatcherPlayable", "1.2.0", WatcherWs));
        ModDiffResult d = ModDiff.Compute(room, new[] { Loaded("WatcherPlayable", "1.1.0", WatcherWs), Loaded("BaseLib", "3.1.0", 1) });
        Assert.False(d.OrderDiffers); // the sync rewrites the order anyway (M3)
    }

    // ───────────────────────────── 게임 버전 다름 · game version ─────────────────────────────

    [Fact]
    public void GameVersionDiffers_IsBlockedBeforeModsAreCompared()
    {
        RoomInfo room = Room(Host("WatcherPlayable", "1.2.0", WatcherWs)) with { GameVersion = "v0.115.0" };
        JoinCheck c = Compatibility.Evaluate(room, Profile());
        Assert.Equal(JoinVerdict.GameVersionDiffers, c.Verdict);
        Assert.Null(c.Mods);
        Assert.Equal(StatusBadge.Blocked, StatusBadges.Of(c.Verdict));
    }

    // ───────────────────────────── 비게임플레이 모드 · convenience mods (§6.6) ─────────────────────────────

    [Fact]
    public void HostOtherMods_ListedButNeverInTheVerdict()
    {
        RoomInfo room = Room(Host("UndoAndRestart", "0.115.0.3", 9, gameplay: false), Host("SpireLounge", "0.2.0", null, gameplay: false));
        LocalProfile me = Profile(Loaded("SpireLounge", "0.2.0", null, gameplay: false));
        JoinCheck c = Compatibility.Evaluate(room, me);

        Assert.Equal(JoinVerdict.Joinable, c.Verdict);
        Assert.Empty(c.Mods!.Gameplay);
        Assert.Equal(new[] { ("UndoAndRestart", false), ("SpireLounge", true) },
            c.Mods.HostOtherMods.Select(o => (o.Mod.Id, o.IHaveIt)));
    }

    // ───────────────────────────── list the host could not publish in full ─────────────────────────────

    [Fact]
    public void UnknownList_SameHash_IsJoinable()
    {
        LocalProfile me = Profile(Loaded("BaseLib", "3.1.0", 1));
        RoomInfo room = Room() with { ModListComplete = false, ModHash = me.ModHash };
        Assert.Equal(JoinVerdict.Joinable, Compatibility.Evaluate(room, me).Verdict);
    }

    [Fact]
    public void UnknownList_OtherHash_IsBlockedWithoutATable()
    {
        LocalProfile me = Profile(Loaded("BaseLib", "3.1.0", 1));
        RoomInfo room = Room(Host("BaseLib", "3.1.0", 1)) with { ModListComplete = false, ModHash = "00000000" };
        JoinCheck c = Compatibility.Evaluate(room, me);
        Assert.Equal(JoinVerdict.ModsIncompatible, c.Verdict);
        Assert.False(c.Mods!.ListKnown);
        Assert.Empty(c.Mods.Gameplay);
    }

    [Fact]
    public void DuplicateHostEntries_CountOnce()
    {
        ModDiffResult d = ModDiff.Compute(Room(Host("BaseLib", "3.1.0", 1), Host("BaseLib", "9.9.9", 1)), new[] { Off("BaseLib", "3.1.0", 1) });
        Assert.Equal(ModChangeKind.Enable, Only(d).Kind);
    }

    [Fact]
    public void Table_IsHostOrderThenMine()
    {
        RoomInfo room = Room(Host("Zeta", "1.0.0", 5), Host("Alpha", "1.0.0", 6));
        ModDiffResult d = ModDiff.Compute(room, new[] { Loaded("Mine2", "1.0.0"), Loaded("Alpha", "1.0.0", 6), Loaded("Mine1", "1.0.0") });
        Assert.Equal(new[] { "Zeta", "Alpha", "Mine2", "Mine1" }, d.Gameplay.Select(c => c.Id));
        Assert.Equal(new[] { ModChangeKind.Download, ModChangeKind.Match, ModChangeKind.Disable, ModChangeKind.Disable }, d.Gameplay.Select(c => c.Kind));
    }

    [Fact]
    public void ProfileWithoutInstalledList_UsesLoadedMods()
    {
        var me = new LocalProfile { SteamId = Me, GameVersion = "v0.111.1", DbHash = Db, Mods = new[] { new ModEntry("BaseLib", "3.1.0", 1, true) } };
        Assert.Equal(JoinVerdict.Joinable, Compatibility.Evaluate(Room(Host("BaseLib", "3.1.0", 1)), me).Verdict);
    }
}
