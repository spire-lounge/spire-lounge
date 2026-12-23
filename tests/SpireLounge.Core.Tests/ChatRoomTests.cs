using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using SpireLounge.Core;
using SpireLounge.Core.Chat;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#66: "ask the host" (B) and the Lounge chat rooms (C) — wire kinds, room data, picking and merging rooms, layout.</summary>
public class ChatRoomTests
{
    private const ulong Host = 76561190000000001;
    private const ulong Me = 76561190000000002;
    private const ulong Asker = 76561190000000100;
    private const ulong GameLobby = 109775241000000001;
    private const ulong AskLobby = 109775241000000777;

    // ───────────── wire: kick and closed ─────────────

    [Fact]
    public void Wire_Kick_CarriesTheTarget()
    {
        byte[] body = ChatWire.EncodeKick(Asker);
        Assert.Equal("slc1|k|" + Asker, Encoding.UTF8.GetString(body));
        ChatDecoded d = ChatWire.Decode(body, body.Length);
        Assert.Equal(ChatKind.Kick, d.Kind);
        Assert.Equal(Asker, ChatWire.KickTarget(d));
    }

    [Fact]
    public void Wire_Closed_AndOtherLinesHaveNoTarget()
    {
        byte[] body = ChatWire.EncodeClosed();
        ChatDecoded d = ChatWire.Decode(body, body.Length);
        Assert.True(d.IsOk);
        Assert.Equal(ChatKind.Closed, d.Kind);
        Assert.Equal(0UL, ChatWire.KickTarget(d));
        Assert.Equal(0UL, ChatWire.KickTarget(ChatWire.Decode("slc1|m|" + Asker)));
        Assert.Equal(0UL, ChatWire.KickTarget(ChatWire.Decode("slc1|k|not-an-id")));
        Assert.Equal(0UL, ChatWire.KickTarget(ChatWire.Decode("slc1|k|-5")));
    }

    // ───────────── room data: sl.chat ─────────────

    [Fact]
    public void RoomData_ChatLobby_RoundTrips_AndIsOptional()
    {
        HostSnapshot s = LobbyCodecTests.Snapshot() with { ChatLobby = AskLobby };
        Dictionary<string, string> data = LobbyCodec.Encode(s);
        Assert.Equal(AskLobby.ToString(), data[LobbyKeys.ChatLobby]);
        Assert.Equal(AskLobby, LobbyCodec.Decode(9, data)!.ChatLobby);

        Dictionary<string, string> none = LobbyCodec.Encode(LobbyCodecTests.Snapshot());
        Assert.False(none.ContainsKey(LobbyKeys.ChatLobby));
        Assert.Equal(0UL, LobbyCodec.Decode(9, none)!.ChatLobby);
    }

    [Theory]
    [InlineData("", 0UL)]
    [InlineData("abc", 0UL)]
    [InlineData("-1", 0UL)]
    [InlineData(" 12", 0UL)]
    [InlineData("123456789012345678901", 0UL)] // 21 digits
    [InlineData("99999999999999999999", 0UL)]  // over ulong
    [InlineData("109775241000000777", 109775241000000777UL)]
    public void RoomData_ChatLobby_IsCheckedWhenRead(string value, ulong expected) =>
        Assert.Equal(expected, LobbyCodec.ParseLobbyId(value));

    [Fact]
    public void ChatLobbies_NeverLookLikeRooms()
    {
        // A chat lobby carries sl.p, sl.kind, sl.lang — never sl.listed: the room list (requireListed) skips it.
        var chat = new Dictionary<string, string> { [LobbyKeys.Protocol] = "1", [LobbyKeys.Kind] = LoungeChatRooms.Kind, [LobbyKeys.ChatLanguage] = "kor" };
        Assert.Null(LobbyCodec.Decode(5, chat));
        Assert.NotEqual(LobbyKeys.Listed, LobbyKeys.Kind);
        Assert.NotEqual(LobbyKeys.Code, LobbyKeys.ChatLanguage);
    }

    // ───────────── C: picking a chat room ─────────────

    private static ChatLobbyFound Room(ulong id, int members, string lang = "kor", int max = LoungeChatRooms.MaxMembers, int protocol = LoungeChatRooms.Protocol) =>
        new(id, lang, members, max, protocol);

    [Fact]
    public void Pick_TheFullestWithAPlace_TiesToTheSmallerId()
    {
        var found = new[] { Room(30, 5), Room(20, 12), Room(10, 12), Room(40, 250) };
        Assert.Equal(10UL, LoungeChatRooms.Pick(found, "kor")!.LobbyId);
    }

    [Fact]
    public void Pick_SkipsOtherLanguagesFormatsFullAndEmpty()
    {
        var found = new[] { Room(1, 3, "eng"), Room(2, 3, protocol: 2), Room(3, 250), Room(4, 0), Room(5, 3, max: 500) };
        Assert.Null(LoungeChatRooms.Pick(found, "kor"));
        Assert.Equal(6UL, LoungeChatRooms.Pick(found.Append(Room(6, 1)), "kor")!.LobbyId);
    }

    [Fact]
    public void Merge_TwoRoomsMadeAtOnce_BothAgreeWhoMoves()
    {
        // Two players each made a room (1 person each): the one in the larger id moves, the other stays.
        var found = new[] { Room(100, 1), Room(200, 1) };
        Assert.Null(LoungeChatRooms.MoveTo(100, 1, found, "kor"));
        Assert.Equal(100UL, LoungeChatRooms.MoveTo(200, 1, found, "kor")!.LobbyId);
    }

    [Fact]
    public void Merge_SmallerMovesToBigger_ShardsThatCannotFitStay()
    {
        var found = new[] { Room(100, 30), Room(200, 4) };
        Assert.Equal(100UL, LoungeChatRooms.MoveTo(200, 4, found, "kor")!.LobbyId);
        Assert.Null(LoungeChatRooms.MoveTo(100, 30, found, "kor"));

        // Two shards of 200 and 120: together over 250, so nobody moves.
        var shards = new[] { Room(100, 200), Room(200, 120) };
        Assert.Null(LoungeChatRooms.MoveTo(200, 120, shards, "kor"));
        Assert.Null(LoungeChatRooms.MoveTo(100, 200, shards, "kor"));
    }

    [Fact]
    public void Merge_IgnoresMyOwnRoomInTheResults()
    {
        Assert.Null(LoungeChatRooms.MoveTo(100, 3, new[] { Room(100, 3) }, "kor"));
    }

    // ───────────── B: ask the host ─────────────

    [Theory]
    [InlineData(true, RoomVisibility.Lounge, false, true, true)]
    [InlineData(true, RoomVisibility.CodeOnly, false, true, true)]
    [InlineData(true, RoomVisibility.FriendsOnly, false, true, false)] // friends just join
    [InlineData(true, RoomVisibility.Lounge, true, true, false)]       // a run started
    [InlineData(false, RoomVisibility.Lounge, false, true, false)]     // the option is off
    [InlineData(true, RoomVisibility.Lounge, false, false, false)]     // the lobby is gone
    public void Ask_HostOpensOnlyForAPublicWaitingRoom(bool option, RoomVisibility v, bool inRun, bool alive, bool expected) =>
        Assert.Equal(expected, AskChat.HostShouldOpen(option, v, inRun, alive));

    [Fact]
    public void Ask_TurnAway_SentAwayOrBlocked_NeverTheHost()
    {
        Func<ulong, bool> sentAway = id => id == Asker;
        Func<ulong, bool> blocked = id => id == Me;
        Assert.True(AskChat.TurnAway(Asker, Host, sentAway, blocked));
        Assert.True(AskChat.TurnAway(Me, Host, sentAway, blocked));
        Assert.False(AskChat.TurnAway(Host, Host, _ => true, _ => true));
        Assert.False(AskChat.TurnAway(0, Host, _ => true, _ => true));
        Assert.False(AskChat.TurnAway(76561190000000999, Host, sentAway, blocked));
    }

    [Fact]
    public void Ask_GuestChecksItIsTheRoomsLobbyAndTheHostStillOwnsIt()
    {
        Assert.True(AskChat.StillTheHosts(AskChat.Kind, GameLobby, Host, GameLobby, Host));
        Assert.False(AskChat.StillTheHosts(AskChat.Kind, GameLobby, Asker, GameLobby, Host));      // the host left: Steam gave it to someone else
        Assert.False(AskChat.StillTheHosts(LoungeChatRooms.Kind, GameLobby, Host, GameLobby, Host)); // a chat room, not an ask lobby
        Assert.False(AskChat.StillTheHosts(AskChat.Kind, 42, Host, GameLobby, Host));              // another room's
        Assert.False(AskChat.StillTheHosts(AskChat.Kind, GameLobby, 0, GameLobby, 0));
    }

    [Fact]
    public void Ask_OnlyTheOwnersKickCounts()
    {
        Assert.True(AskChat.FromOwner(Host, Host));
        Assert.False(AskChat.FromOwner(Asker, Host));
        Assert.False(AskChat.FromOwner(0, 0));
    }

    // ───────────── settings ─────────────

    [Fact]
    public void Settings_RoomOptions_DefaultsAndSnapping()
    {
        var d = ChatSettings.Normalized(null);
        Assert.True(d.LoungeRoom);
        Assert.True(d.TakeQuestions);
        Assert.Null(d.RoomLanguage);

        var s = ChatSettings.Normalized(new ChatSettings { LoungeRoom = false, TakeQuestions = false, RoomLanguage = "jpn" });
        Assert.False(s.LoungeRoom);
        Assert.False(s.TakeQuestions);
        Assert.Equal("jpn", s.RoomLanguage);
        Assert.Null(ChatSettings.Normalized(new ChatSettings { RoomLanguage = "klingon" }).RoomLanguage);
        Assert.Equal("jpn", s.Copy().RoomLanguage);
    }

    // ───────────── layout: the Lounge screen ─────────────

    [Fact]
    public void Layout_Lounge_FoldedButtonAndPreviewStayOffTheListsControls_WindowOnScreen()
    {
        foreach (ChatWidth width in Enum.GetValues<ChatWidth>())
        foreach (int lines in ChatSettings.LineChoices)
        foreach (int size in ChatSettings.FontSizeChoices)
        foreach (int preview in ChatSettings.PreviewChoices)
        foreach (ChatCorner corner in Enum.GetValues<ChatCorner>())
        {
            var s = new ChatSettings { Corner = corner, Width = width, Lines = lines, FontSize = size, PreviewLines = preview };
            ChatPlacement p = ChatLayout.Place(s, ChatContext.Lounge);
            foreach ((string part, ChatRect r) in new[] { ("button", p.Button), ("window", p.Window), ("preview", p.Preview) })
            {
                ScreenBox box = r.OnScreen;
                Assert.True(box.X1 >= 0 && box.Y1 >= 0 && box.X2 <= ChatLayout.ScreenWidth && box.Y2 <= ChatLayout.ScreenHeight, $"{part} {box} off screen");
                if (part == "window" || box.IsEmpty) continue; // the open window: see the tests below (#85)
                foreach (LoungeView view in Enum.GetValues<LoungeView>())
                foreach (ScreenBox control in ChatScreens.LoungeControls(view))
                {
                    Assert.False(box.Overlaps(control), $"lounge {view}: {part} {box} covers {control} ({width} {lines}x{size} preview {preview})");
                }
            }
            Assert.True(p.Window.OnScreen.Y1 >= ChatLayout.LoungeWindowTop, "the window stays below the detail's head");
            Assert.True(p.Window.OnScreen.Y2 <= ChatLayout.LoungeWindowBottom, "the window stays above the small buttons");
        }
    }

    private static IEnumerable<ChatSettings> AllWindowSizes()
    {
        foreach (ChatWidth width in Enum.GetValues<ChatWidth>())
        foreach (int lines in ChatSettings.LineChoices)
        foreach (int size in ChatSettings.FontSizeChoices)
        {
            yield return new ChatSettings { Width = width, Lines = lines, FontSize = size };
        }
    }

    /// <summary>
    /// #85 (test-037: the open window covered [Recent Players] on the list, desk-A2 · mac-A2, and [Block This Person] on
    /// a room's detail, mac-B4): on the list and a room's detail the open window covers no control, at every size.
    /// </summary>
    [Fact]
    public void Layout_Lounge_OpenWindow_CoversNoControl_OnTheListAndARoomsDetail()
    {
        foreach (ChatSettings s in AllWindowSizes())
        foreach (LoungeView view in new[] { LoungeView.List, LoungeView.Detail })
        {
            ScreenBox window = ChatLayout.Place(s, ChatContext.Lounge).Window.OnScreen;
            foreach (ScreenBox control in ChatScreens.LoungeControls(view))
            {
                Assert.False(window.Overlaps(control), $"{view}: window {window} covers {control} ({s.Width} {s.Lines}x{s.FontSize})");
            }
            Assert.True(ChatLayout.LoungeWindowFits(s, view));
        }
    }

    [Fact]
    public void Layout_Lounge_TheDetailsSmallButtonsAndTheListsAreFree()
    {
        ScreenBox window = ChatLayout.Place(new ChatSettings { Width = ChatWidth.Wide, Lines = 16, FontSize = 30 }, ChatContext.Lounge).Window.OnScreen;
        Assert.False(window.Overlaps(new ScreenBox(1420, 856, 1720, 904)), "[Block This Person]");
        Assert.False(window.Overlaps(new ScreenBox(1140, 856, 1750, 904)), "[Recent Players] · [Blocked People]");
        Assert.True(window.X1 > 856, "the detail's mod tickboxes stay clear");
    }

    /// <summary>
    /// #96: the Lounge's panels hang from the screen's middle; the open window does too, so on a taller screen (Steam
    /// Deck 16:10 = 1920 × 1200 game units) it keeps its place between the detail's head and its small buttons.
    /// </summary>
    [Fact]
    public void Layout_Lounge_OpenWindow_HangsFromTheMiddle()
    {
        foreach (ChatSettings s in AllWindowSizes())
        {
            ChatRect w = ChatLayout.Place(s, ChatContext.Lounge).Window;
            Assert.Equal(0.5f, w.AnchorY);
            const float taller = 60; // 1200 − 1080, half above and half below
            Assert.True(w.Top + 600 >= ChatLayout.LoungeWindowTop + taller - 0.01f);
            Assert.True(w.Bottom + 600 <= ChatLayout.LoungeWindowBottom + taller + 0.01f);
        }
    }

    /// <summary>#85: the full panels have no place for the open window: the chat folds while one is on top.</summary>
    [Fact]
    public void Layout_Lounge_FullPanels_HaveNoPlaceForTheWindow()
    {
        foreach (ChatSettings s in AllWindowSizes())
        {
            foreach (LoungeView view in new[] { LoungeView.Setup, LoungeView.QuickJoin, LoungeView.BlockedPeople, LoungeView.RecentPlayers, LoungeView.Settings })
            {
                Assert.False(ChatLayout.LoungeWindowFits(s, view), $"{view} {s.Width}");
            }
            // The code entry is narrow: a narrow window fits beside it, wider ones don't.
            Assert.Equal(s.Width == ChatWidth.Narrow, ChatLayout.LoungeWindowFits(s, LoungeView.CodeEntry));
        }
    }

    [Fact]
    public void LoungeChatFold_FoldsOnAFullPanel_OpensAgainBack_OnlyOnAChange()
    {
        var fold = new LoungeChatFold();
        Assert.Equal(LoungeChatFold.Step.None, fold.OnView(LoungeView.List, fits: true, open: true));
        Assert.Equal(LoungeChatFold.Step.Fold, fold.OnView(LoungeView.Setup, fits: false, open: true));
        // The same window again (the chat's tick): nothing — a player who opens it by hand over the panel keeps it.
        Assert.Equal(LoungeChatFold.Step.None, fold.OnView(LoungeView.Setup, fits: false, open: false));
        Assert.Equal(LoungeChatFold.Step.Open, fold.OnView(LoungeView.List, fits: true, open: false));
        Assert.Equal(LoungeChatFold.Step.None, fold.OnView(LoungeView.Detail, fits: true, open: true));
    }

    [Fact]
    public void LoungeChatFold_FoldedBeforehand_OrChosenByHand_StaysAsThePlayerLeftIt()
    {
        var fold = new LoungeChatFold();
        Assert.Equal(LoungeChatFold.Step.None, fold.OnView(LoungeView.List, true, open: false));
        Assert.Equal(LoungeChatFold.Step.None, fold.OnView(LoungeView.QuickJoin, false, open: false));
        Assert.Equal(LoungeChatFold.Step.None, fold.OnView(LoungeView.List, true, open: false));

        Assert.Equal(LoungeChatFold.Step.Fold, fold.OnView(LoungeView.RecentPlayers, false, open: true));
        fold.PlayerChose(); // opened it again by hand, then folded it
        Assert.Equal(LoungeChatFold.Step.None, fold.OnView(LoungeView.List, true, open: false));

        Assert.Equal(LoungeChatFold.Step.Fold, fold.OnView(LoungeView.Settings, false, open: true));
        Assert.Equal(LoungeChatFold.Step.None, fold.OnView(null, false, open: false)); // left the Lounge
        Assert.Equal(LoungeChatFold.Step.None, fold.OnView(LoungeView.List, true, open: false));
    }

    // ───────────── the log: "Connecting..." goes (#85) ─────────────

    [Fact]
    public void ChatLog_Remove_TakesTheConnectingNoteAway()
    {
        var log = new ChatLog();
        ChatEntry connecting = log.Add(ChatEntryKind.Notice, 0, "", "Connecting...", 0, DateTime.Now, folded: false);
        log.Add(ChatEntryKind.Message, Asker, "a", "hi", 1, DateTime.Now, folded: true);
        long version = log.Version;
        Assert.True(log.Remove(connecting.Seq));
        Assert.True(log.Version > version);
        Assert.Equal(new[] { "hi" }, log.All.Select(e => e.Text));
        Assert.Equal(1, log.Unread);
        Assert.False(log.Remove(connecting.Seq));
    }

    [Fact]
    public void Layout_Lounge_IsBottomRight_WhateverTheCornerOption()
    {
        ChatPlacement a = ChatLayout.Place(new ChatSettings { Corner = ChatCorner.TopLeft }, ChatContext.Lounge);
        ChatPlacement b = ChatLayout.Place(new ChatSettings { Corner = ChatCorner.BottomRight }, ChatContext.Lounge);
        Assert.Equal(a, b);
        Assert.Equal(ChatLayout.ScreenWidth - ChatLayout.Side, a.Button.OnScreen.X2);
        Assert.False(ChatLayout.CornerApplies(ChatContext.Lounge));
    }
}
