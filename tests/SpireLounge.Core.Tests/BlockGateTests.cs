using System.Collections.Generic;
using System.Linq;
using System.Text;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#72: blocked people kept out of my rooms, the "Blocked People" window, the name menu, sent-away players across a restart.</summary>
public class BlockGateTests
{
    private const ulong Me = 76561190000000001;
    private const ulong Troll = 76561190000000300;
    private const ulong Friend = 76561190000000400;
    private const ulong SteamOnly = 76561190000000500;
    private const ulong Stranger = 76561190000000600;

    // ───────────── turning blocked people away ─────────────

    [Fact]
    public void TurnsAway_LoungeOrSteamBlocks_NeverNobodyOrTheHost()
    {
        var list = new BlockList();
        list.Block(Troll, BlockScope.Session, 0, BlockSource.Chat);
        bool Lounge(ulong id) => list.IsBlocked(id);
        bool Steam(ulong id) => id == SteamOnly || id == Me;
        Assert.True(BlockGate.TurnsAway(Troll, Me, Lounge, Steam)); // "this session" blocks count too
        Assert.True(BlockGate.TurnsAway(SteamOnly, Me, Lounge, Steam));
        Assert.False(BlockGate.TurnsAway(Stranger, Me, Lounge, Steam));
        Assert.False(BlockGate.TurnsAway(0, Me, Lounge, Steam));
        Assert.False(BlockGate.TurnsAway(Me, Me, Lounge, Steam));
        list.Unblock(Troll);
        Assert.False(BlockGate.TurnsAway(Troll, Me, Lounge, Steam));
    }

    [Fact]
    public void Decide_BlockedComesFirst_ThenSentAway_ElseLetIn()
    {
        Assert.Equal(GateDecision.Blocked, LoungeGate.Decide(kicked: true, blocked: true));
        Assert.Equal(GateDecision.Blocked, LoungeGate.Decide(kicked: false, blocked: true));
        Assert.Equal(GateDecision.Kicked, LoungeGate.Decide(kicked: true, blocked: false));
        Assert.Equal(GateDecision.LetIn, LoungeGate.Decide(kicked: false, blocked: false));
    }

    [Fact]
    public void RejectText_IsNeutral_FitsSteam_AndIsFoundInTheGamesErrorString()
    {
        Assert.True(Encoding.UTF8.GetByteCount(BlockGate.RejectText) <= AscensionGate.MaxCloseTextBytes);
        Assert.DoesNotContain("block", BlockGate.RejectText, System.StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sent", BlockGate.RejectText, System.StringComparison.OrdinalIgnoreCase);
        Assert.True(BlockGate.IsRejectText("Mod mismatch! 1107 - " + BlockGate.RejectText));
        Assert.False(BlockGate.IsRejectText("1107 - This room requires the SpireLounge mod.")); // a host on 0.8.0 to 0.49.1
        Assert.False(BlockGate.IsRejectText(AscensionGate.RejectText(10)));
        Assert.False(BlockGate.IsRejectText(null));
        Assert.Null(AscensionGate.ReadRejectText(BlockGate.RejectText));
    }

    // ───────────── the new places a block comes from ─────────────

    [Fact]
    public void BlockList_NewSources_SurviveTheFile_UnknownOnesBecomeUnknown()
    {
        var list = new BlockList();
        list.Block(Troll, BlockScope.Always, 1_797_000_000, BlockSource.Lobby);
        list.Block(Friend, BlockScope.Always, 1_797_000_200, BlockSource.RecentPlayers);
        list.Block(Stranger, BlockScope.Always, 1_797_000_300, BlockSource.HostSettings);
        string json = System.Text.Json.JsonSerializer.Serialize(list.Saved);
        BlockList back = BlockList.Load(System.Text.Json.JsonSerializer.Deserialize<List<BlockRecord>>(json), null);
        Assert.Equal(BlockSource.Lobby, back.Get(Troll)!.Source);
        Assert.Equal(BlockSource.RecentPlayers, back.Get(Friend)!.Source);
        Assert.Equal(BlockSource.HostSettings, back.Get(Stranger)!.Source);
        // A newer Lounge's source this one doesn't know.
        BlockList odd = BlockList.Load(new[] { new BlockRecord { Id = "76561190000000300", From = (BlockSource)99 } }, null);
        Assert.Equal(BlockSource.Unknown, odd.Get(Troll)!.Source);
    }

    // ───────────── the "Blocked People" window ─────────────

    private static string NameOf(ulong id) => id switch
    {
        Troll => "zed",
        Friend => "Amy",
        SteamOnly => "bob",
        Stranger => "Carl",
        _ => "",
    };

    [Fact]
    public void Rows_LoungeAndSteam_OneLineEach_SteamOnlyIsReadOnly()
    {
        var list = new BlockList();
        list.Block(Friend, BlockScope.Always, 1_797_000_000, BlockSource.RoomDetail);
        list.Block(Troll, BlockScope.Session, 1_797_000_500, BlockSource.Chat);
        IReadOnlyList<BlockedRow> rows = BlockedPeopleView.Rows(list.All, new[] { SteamOnly, Troll, 0UL }, NameOf, BlockedSort.Newest);
        Assert.Equal(new[] { Troll, Friend, SteamOnly }, rows.Select(r => r.SteamId));
        Assert.True(rows[0].AlsoSteam);
        Assert.False(rows[0].SteamOnly);
        Assert.Equal(BlockScope.Session, rows[0].Scope);
        Assert.True(rows[2].SteamOnly);
        Assert.Null(rows[2].Scope);
    }

    [Fact]
    public void Rows_Sort_NewestWithUnknownTimesLast_OrByName()
    {
        var list = BlockList.Load(new[]
        {
            new BlockRecord { Id = "76561190000000600", At = 0, From = BlockSource.OldHiddenHosts },
            new BlockRecord { Id = "76561190000000300", At = 1_797_000_100, From = BlockSource.Chat },
            new BlockRecord { Id = "76561190000000400", At = 1_797_000_900, From = BlockSource.Kick },
        }, null);
        IReadOnlyList<BlockedRow> newest = BlockedPeopleView.Rows(list.All, new[] { SteamOnly }, NameOf, BlockedSort.Newest);
        Assert.Equal(new[] { Friend, Troll, Stranger, SteamOnly }, newest.Select(r => r.SteamId));
        IReadOnlyList<BlockedRow> byName = BlockedPeopleView.Rows(list.All, new[] { SteamOnly }, NameOf, BlockedSort.Name);
        Assert.Equal(new[] { "Amy", "bob", "Carl", "zed" }, byName.Select(r => r.Name)); // case doesn't matter
        Assert.Empty(BlockedPeopleView.Rows(new BlockList().All, new ulong[0], NameOf, BlockedSort.Newest));
    }

    // ───────────── the name menu ─────────────

    [Fact]
    public void Menu_Stranger_ProfileAddFriendBlockCopy()
    {
        Assert.Equal(new[] { PlayerMenuItem.Profile, PlayerMenuItem.AddFriend, PlayerMenuItem.Block, PlayerMenuItem.CopyName },
            PlayerMenus.Items(new PlayerMenuFacts(Stranger, Me, IsFriend: false, LoungeBlocked: false, SteamBlocked: false)));
    }

    [Fact]
    public void Menu_Friend_NoAddFriend_BlockedShowsUnblock_SteamBlockIsReadOnly()
    {
        Assert.DoesNotContain(PlayerMenuItem.AddFriend, PlayerMenus.Items(new PlayerMenuFacts(Friend, Me, true, false, false)));
        IReadOnlyList<PlayerMenuItem> blocked = PlayerMenus.Items(new PlayerMenuFacts(Troll, Me, false, true, false));
        Assert.Contains(PlayerMenuItem.Unblock, blocked);
        Assert.DoesNotContain(PlayerMenuItem.Block, blocked);
        IReadOnlyList<PlayerMenuItem> steam = PlayerMenus.Items(new PlayerMenuFacts(SteamOnly, Me, false, false, true));
        Assert.Contains(PlayerMenuItem.SteamBlocked, steam);
        Assert.DoesNotContain(PlayerMenuItem.Block, steam);
        Assert.DoesNotContain(PlayerMenuItem.AddFriend, steam);
        // Blocked both ways: the Lounge's own block is the one to undo here.
        Assert.Contains(PlayerMenuItem.Unblock, PlayerMenus.Items(new PlayerMenuFacts(Troll, Me, false, true, true)));
    }

    [Fact]
    public void Menu_Host_SendAway_AndSendAwayAndBlock_UnlessAlreadyBlocked()
    {
        Assert.Equal(new[] { PlayerMenuItem.Profile, PlayerMenuItem.AddFriend, PlayerMenuItem.Kick, PlayerMenuItem.KickAndBlock, PlayerMenuItem.Block, PlayerMenuItem.CopyName },
            PlayerMenus.Items(new PlayerMenuFacts(Stranger, Me, false, false, false, CanKick: true)));
        IReadOnlyList<PlayerMenuItem> blocked = PlayerMenus.Items(new PlayerMenuFacts(Troll, Me, false, true, false, CanKick: true));
        Assert.Contains(PlayerMenuItem.Kick, blocked);
        Assert.DoesNotContain(PlayerMenuItem.KickAndBlock, blocked);
    }

    [Fact]
    public void Menu_Me_OnlyProfileAndCopy_Nobody_Nothing_RoomFirst()
    {
        Assert.Equal(new[] { PlayerMenuItem.Profile, PlayerMenuItem.CopyName }, PlayerMenus.Items(new PlayerMenuFacts(Me, Me, false, false, false, CanKick: true, HasRoom: true)));
        Assert.Empty(PlayerMenus.Items(new PlayerMenuFacts(0, Me, false, false, false)));
        Assert.Equal(PlayerMenuItem.ViewRoom, PlayerMenus.Items(new PlayerMenuFacts(Friend, Me, true, false, false, HasRoom: true))[0]);
        // #215: calling them comes first, and only where they can be called; never myself.
        Assert.Equal(PlayerMenuItem.Call, PlayerMenus.Items(new PlayerMenuFacts(Friend, Me, true, false, false, CanCall: true))[0]);
        Assert.DoesNotContain(PlayerMenuItem.Call, PlayerMenus.Items(new PlayerMenuFacts(Friend, Me, true, false, false)));
        Assert.DoesNotContain(PlayerMenuItem.Call, PlayerMenus.Items(new PlayerMenuFacts(Me, Me, false, false, false, CanCall: true)));
    }

    // ───────────── sent away, then [Apply and Quit] (#72) ─────────────

    [Fact]
    public void Reopen_CarriesTheSentAwayPlayers_IntoTheReopenedRoom()
    {
        var reopen = new RoomReopen(RoomGameMode.Standard, RoomVisibility.Lounge, "test", "XHZP9S", Kicked: BlockList.Format(new[] { Troll, Stranger }));
        RoomReopen? back = RoomReopens.Parse(RoomReopens.Serialize(reopen));
        Assert.NotNull(back);
        RoomSetup setup = RoomSetups.FromReopen(back!);
        Assert.Equal(new[] { Troll, Stranger }, setup.Kicked);
        RoomSetupPlan plan = RoomSetups.Plan(setup, RoomGameMode.Standard, RoomStage.Lobby);
        Assert.Equal(new[] { Troll, Stranger }, plan.Kicked);
    }

    [Fact]
    public void Reopen_OldNoteHasNone_JunkIsDropped_AndANewRoomStartsEmpty()
    {
        // A note from 0.26.0 has no "Kicked".
        RoomReopen? old = RoomReopens.Parse("{\"Mode\":\"Standard\",\"Visibility\":\"Lounge\",\"Title\":\"\",\"Code\":\"XHZP9S\"}");
        Assert.NotNull(old);
        Assert.Null(old!.Kicked);
        Assert.Null(RoomSetups.Plan(RoomSetups.FromReopen(old), RoomGameMode.Standard, RoomStage.Lobby).Kicked);

        RoomReopen? junk = RoomReopens.Parse("{\"Mode\":\"Standard\",\"Visibility\":\"Lounge\",\"Title\":\"\",\"Code\":\"XHZP9S\",\"Kicked\":[\"x\",\"0\",\"76561190000000300\",\"76561190000000300\"]}");
        Assert.Equal(new[] { "76561190000000300" }, junk!.Kicked);

        // Only a reopened room (it keeps its code) takes them: a new room lets everyone back in (#65).
        var fresh = new RoomSetup(RoomVisibility.Lounge, "", Kicked: new[] { Troll });
        Assert.Null(RoomSetups.Plan(fresh, RoomGameMode.Standard, RoomStage.Lobby).Kicked);
    }

    [Fact]
    public void CleanKicked_KeepsTheNewest_WithoutRepeats()
    {
        var many = Enumerable.Range(1, KickList.Max + 10).Select(i => (ulong)i).Concat(new ulong[] { 0, 5 }).ToList();
        IReadOnlyList<ulong> clean = RoomSetups.CleanKicked(many);
        Assert.Equal(KickList.Max, clean.Count);
        Assert.Equal((ulong)(KickList.Max + 10), clean[^1]);
        Assert.DoesNotContain(0UL, clean);
        Assert.Empty(RoomSetups.CleanKicked(null));
    }
}
