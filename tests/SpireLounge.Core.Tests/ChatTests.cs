using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using SpireLounge.Core;
using SpireLounge.Core.Chat;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>Room chat (#64): wire format, flood control, who is heard, filter, emoji, log, options and layout.</summary>
public class ChatTests
{
    private const ulong Me = 76561190000000002;
    private const ulong Other = 76561190000000100;
    private const ulong Troll = 76561190000000300;
    private const ulong Blocked = 76561190000000400;

    // ───────────── wire ─────────────

    [Fact]
    public void Wire_RoundTrips_WithPrefixVersionKind()
    {
        byte[] body = ChatWire.Encode(ChatKind.Message, "  안녕   하세요 👋 ")!;
        Assert.Equal("slc1|m|안녕 하세요 👋", Encoding.UTF8.GetString(body));
        ChatDecoded d = ChatWire.Decode(body, body.Length);
        Assert.True(d.IsOk);
        Assert.Equal(ChatKind.Message, d.Kind);
        Assert.Equal("안녕 하세요 👋", d.Text);
    }

    [Fact]
    public void Wire_TrailingNul_IsIgnored()
    {
        byte[] body = Encoding.UTF8.GetBytes("slc1|m|hi\0");
        Assert.Equal("hi", ChatWire.Decode(body, body.Length).Text);
    }

    [Theory]
    [InlineData("hello")]            // raw lobby chat
    [InlineData("otherMod|m|hi")]    // another mod
    [InlineData("slc|m|hi")]         // no version
    [InlineData("slcX|m|hi")]
    [InlineData("slc1")]             // no kind
    [InlineData("slc1|m")]
    public void Wire_NotOurs_IsDropped(string raw) => Assert.Equal(ChatDecodeStatus.NotOurs, ChatWire.Decode(raw).Status);

    [Fact]
    public void Wire_NewerVersion_UnknownKind_Empty()
    {
        Assert.Equal(ChatDecodeStatus.NewerVersion, ChatWire.Decode("slc2|m|hi").Status);
        Assert.Equal(ChatDecodeStatus.UnknownKind, ChatWire.Decode("slc1|q|hi").Status); // #66 took "k" (kick) and "x" (closed)
        Assert.Equal(ChatDecodeStatus.Empty, ChatWire.Decode("slc1|m|  ​\u0007 ").Status);
        Assert.Null(ChatWire.Encode(ChatKind.Message, "   "));
        Assert.Null(ChatWire.Encode(ChatKind.Message, null));
    }

    [Fact]
    public void Wire_CleansControlAndBidi_AndBodyCannotSpoofSender()
    {
        ChatDecoded d = ChatWire.Decode("slc1|m|Host: hi‮gnp.exe\nsecond line|more");
        Assert.True(d.IsOk);
        // One line, no bidi override; '|' in the text is just text (the sender comes from Steam, never the body).
        Assert.Equal("Host: hignp.exe second line|more", d.Text);
    }

    [Fact]
    public void Wire_LimitsLengthInCharacters_AndBytes()
    {
        string longText = string.Concat(Enumerable.Repeat("가", 500));
        byte[] body = ChatWire.Encode(ChatKind.Message, longText)!;
        Assert.Equal(ChatWire.MaxChars, TextSanitizer.TextLength(ChatWire.Decode(body, body.Length).Text));

        // 200 family emoji (ZWJ sequences, 25 bytes each) still fit Steam's 4 KB.
        string family = "👨‍👩‍👧‍👦";
        byte[] big = ChatWire.Encode(ChatKind.Message, string.Concat(Enumerable.Repeat(family, 300)))!;
        Assert.True(big.Length <= ChatWire.MaxBytes);
        Assert.True(ChatWire.Decode(big, big.Length).IsOk);

        // A received line longer than ours is cut, not dropped.
        Assert.Equal(ChatWire.MaxChars, TextSanitizer.TextLength(ChatWire.Decode("slc1|m|" + longText).Text));
    }

    [Fact]
    public void Wire_InvalidUtf8_IsNotOurs()
    {
        byte[] bad = { (byte)'s', (byte)'l', (byte)'c', (byte)'1', (byte)'|', (byte)'m', (byte)'|', 0xC3, 0x28 };
        Assert.Equal(ChatDecodeStatus.NotOurs, ChatWire.Decode(bad, bad.Length).Status);
        Assert.Equal(ChatDecodeStatus.NotOurs, ChatWire.Decode(null, 0).Status);
    }

    // ───────────── flood control ─────────────

    [Fact]
    public void SendLimit_BurstThenRefill_AndMinimumGap()
    {
        var limit = new ChatSendLimit();
        long t = 1_000;
        Assert.True(limit.TrySend(t));
        Assert.False(limit.TrySend(t + 100)); // under the minimum gap
        Assert.True(limit.WaitMs(t + 100) > 0);
        // Trying at the minimum gap for 4 s: the burst goes, then only the refill (one per 1.5 s).
        int sent = 1;
        long firstRefused = -1;
        for (int i = 0; i < 10; i++)
        {
            t += ChatSendLimit.MinGapMs;
            if (limit.TrySend(t)) sent++;
            else if (firstRefused < 0) firstRefused = t;
        }
        Assert.InRange(sent, ChatSendLimit.Burst + 1, ChatSendLimit.Burst + 3);
        Assert.True(firstRefused > 0, "a fast sender is held back");
        long wait = limit.WaitMs(t);
        Assert.True(limit.TrySend(t + Math.Max(wait, ChatSendLimit.MinGapMs)));
    }

    [Fact]
    public void SendLimit_SteadyPace_NeverBlocks()
    {
        var limit = new ChatSendLimit();
        for (int i = 0; i < 50; i++) Assert.True(limit.TrySend(i * ChatSendLimit.RefillMs));
    }

    [Fact]
    public void FloodGuard_TooManyLines_PausesThatSenderOnly()
    {
        var guard = new ChatFloodGuard();
        long t = 0;
        for (int i = 0; i < ChatFloodGuard.MaxLines; i++) Assert.Equal(FloodVerdict.Show, guard.Check(Troll, "spam " + i, t += 100));
        Assert.Equal(FloodVerdict.StartPause, guard.Check(Troll, "one more", t += 100));
        Assert.Equal(FloodVerdict.Paused, guard.Check(Troll, "still", t += 1000));
        Assert.Equal(FloodVerdict.Show, guard.Check(Other, "hi", t)); // others are not affected
        Assert.Equal(FloodVerdict.Show, guard.Check(Troll, "back", t + ChatFloodGuard.PauseMs));
    }

    [Fact]
    public void FloodGuard_SlowSender_IsNeverPaused_RepeatsAre()
    {
        var guard = new ChatFloodGuard();
        for (int i = 0; i < 40; i++) Assert.Equal(FloodVerdict.Show, guard.Check(Other, "line " + i, i * 2_000L));

        var repeats = new ChatFloodGuard();
        long t = 0;
        for (int i = 0; i < ChatFloodGuard.MaxRepeats; i++) Assert.Equal(FloodVerdict.Show, repeats.Check(Troll, "same", t += 3_000));
        Assert.Equal(FloodVerdict.StartPause, repeats.Check(Troll, "same", t += 3_000));
        repeats.Clear();
        Assert.Equal(FloodVerdict.Show, repeats.Check(Troll, "same", t + 1));
    }

    // ───────────── who is heard (Lounge block list, Steam block) ─────────────

    [Fact]
    public void Sender_BlockedHereOrOnSteam_AreNotShown_MeAlways()
    {
        var list = new BlockList();
        list.Block(Troll, BlockScope.Session, 0, BlockSource.Chat);
        bool SteamBlocked(ulong id) => id == Blocked || id == Me;
        Assert.Equal(ChatSenderVerdict.Show, ChatText.Sender(Other, Me, list.IsBlocked, SteamBlocked));
        Assert.Equal(ChatSenderVerdict.Blocked, ChatText.Sender(Troll, Me, list.IsBlocked, SteamBlocked));
        Assert.Equal(ChatSenderVerdict.SteamBlocked, ChatText.Sender(Blocked, Me, list.IsBlocked, SteamBlocked));
        Assert.Equal(ChatSenderVerdict.Show, ChatText.Sender(Me, Me, _ => true, _ => true));
    }

    // ───────────── Steam filter result ─────────────

    [Fact]
    public void AfterFilter_UsesSteamOutput_OnlyWhenItReplacedSomething()
    {
        Assert.Equal(("you idiot", false), ChatText.AfterFilter("you idiot", null, 0));           // filter off / none for the language
        Assert.Equal(("you idiot", false), ChatText.AfterFilter("you idiot", "you idiot", 0));    // nothing replaced
        Assert.Equal(("you ♥♥♥♥♥", true), ChatText.AfterFilter("you idiot", "you ♥♥♥♥♥", 5));
        Assert.Equal(("you idiot", false), ChatText.AfterFilter("you idiot", "  \u0001 ", 3));     // garbage back: keep the original
        Assert.Equal(("a b", true), ChatText.AfterFilter("x", "a\nb", 1));                        // cleaned again
    }

    // ───────────── emoji ─────────────

    [Theory]
    [InlineData("hi 👋 there", "hi there")]
    [InlineData("👨‍👩‍👧‍👦 family", "family")]
    [InlineData("flag 🇰🇷!", "flag !")]
    [InlineData("❤️ love ⭐", "love")]
    [InlineData("1️⃣ one", "1 one")]
    [InlineData("한국어 中文 日本語 ok", "한국어 中文 日本語 ok")]
    [InlineData("😀😀", "")]
    public void StripEmoji_KeepsLettersAndCjk(string input, string expected) => Assert.Equal(expected, ChatText.StripEmoji(input));

    // ───────────── mentions ─────────────

    [Fact]
    public void Mentions_NameCaseInsensitive_NotOneLetterNames()
    {
        Assert.True(ChatText.Mentions("hey Moonfox, ready?", "moonfox"));
        Assert.True(ChatText.Mentions("달토끼 준비됐어요?", "달토끼"));
        Assert.False(ChatText.Mentions("a b c", "a"));
        Assert.False(ChatText.Mentions("hello", null));
        Assert.False(ChatText.Mentions("hello", "bob"));
    }

    // ───────────── log ─────────────

    [Fact]
    public void Log_CountsUnreadWhileFolded_FromOthersOnly()
    {
        var log = new ChatLog();
        var now = new DateTime(2026, 12, 15, 20, 0, 0);
        log.Add(ChatEntryKind.Message, Other, "B", "hi", 100, now, folded: true);
        log.Add(ChatEntryKind.Message, Me, "A", "hello", 200, now, folded: true, mine: true);
        log.Add(ChatEntryKind.Notice, 0, "", "note", 300, now, folded: true);
        log.Add(ChatEntryKind.Message, Other, "B", "A?", 400, now, folded: true, mentioned: true);
        log.Add(ChatEntryKind.Message, Other, "B", "open now", 500, now, folded: false);
        Assert.Equal(2, log.Unread);
        Assert.Equal(1, log.UnreadMentions);
        log.MarkRead();
        Assert.Equal(0, log.Unread);
        Assert.Equal(0, log.UnreadMentions);
    }

    [Fact]
    public void Log_HidingLater_TakesEarlierLinesAway_AndTheirNotices()
    {
        var log = new ChatLog();
        var now = DateTime.Now;
        log.Add(ChatEntryKind.Message, Troll, "T", "bad", 1, now, false);
        log.Add(ChatEntryKind.Notice, Troll, "", "T paused", 2, now, false);
        log.Add(ChatEntryKind.Message, Other, "O", "fine", 3, now, false);
        log.Add(ChatEntryKind.Notice, 0, "", "couldn't send", 4, now, false);
        log.Add(ChatEntryKind.Message, Me, "Me", "mine", 5, now, false, mine: true);
        Assert.Equal(5, log.Visible(_ => false).Count());
        Assert.Equal(new[] { "fine", "couldn't send", "mine" }, log.Visible(id => id == Troll || id == Me).Select(e => e.Text));
    }

    [Fact]
    public void Log_KeepsCapacity_AndClearChangesVersion()
    {
        var log = new ChatLog();
        for (int i = 0; i < ChatLog.Capacity + 30; i++) log.Add(ChatEntryKind.Message, Other, "O", "l" + i, i, DateTime.Now, false);
        Assert.Equal(ChatLog.Capacity, log.All.Count);
        Assert.Equal("l30", log.All[0].Text);
        long v = log.Version;
        log.Clear();
        Assert.Empty(log.All);
        Assert.NotEqual(v, log.Version);
    }

    [Fact]
    public void Preview_LastLines_FadeAfterTime_OrStay()
    {
        var log = new ChatLog();
        for (int i = 0; i < 5; i++) log.Add(ChatEntryKind.Message, Other, "O", "l" + i, i * 1000L, DateTime.Now, true);
        Assert.Equal(new[] { "l2", "l3", "l4" }, log.Preview(4_500, 10_000, 3, _ => false).Select(e => e.Text));
        // Lines older than the fade time are gone; the oldest still shown fades next.
        Assert.Equal(new[] { "l3", "l4" }, log.Preview(12_500, 10_000, 3, _ => false).Select(e => e.Text));
        Assert.Equal(new[] { "l4" }, log.Preview(13_500, 10_000, 3, _ => false).Select(e => e.Text));
        Assert.Equal(13_000, log.NextFadeAt(12_500, 10_000, 3, _ => false));
        // 0 = they stay; 0 lines = badge only.
        Assert.Equal(3, log.Preview(999_999, 0, 3, _ => false).Count);
        Assert.Null(log.NextFadeAt(999_999, 0, 3, _ => false));
        Assert.Empty(log.Preview(4_500, 10_000, 0, _ => false));
    }

    // ───────────── options ─────────────

    [Fact]
    public void Settings_Defaults_AreFoldedFriendly()
    {
        var s = new ChatSettings();
        Assert.True(s.Enabled);
        Assert.True(s.InRun);
        Assert.Equal(80, s.Opacity); // translucent, dark enough that the game's text doesn't show through (#72)
        Assert.Equal(ChatKey.T, s.OpenKey);
        Assert.True(s.Filter);
        Assert.Equal(3, s.PreviewLines);
        Assert.Equal(10, s.FadeSeconds);
        Assert.Equal("translucent", ChatSettings.OpacityWord(s.Opacity));
        Assert.Equal("transparent", ChatSettings.OpacityWord(0));
        Assert.Equal("opaque", ChatSettings.OpacityWord(100));
    }

    [Fact]
    public void Settings_Normalized_SnapsToChoices_AndRejectsUnknownEnums()
    {
        ChatSettings n = ChatSettings.Normalized(new ChatSettings
        {
            Opacity = 47,
            FontSize = 99,
            Lines = -3,
            PreviewLines = 4,
            FadeSeconds = 45,
            Font = (ChatFont)99,
            Corner = (ChatCorner)42,
            OpenKey = (ChatKey)7,
            Enabled = false,
        });
        Assert.Equal(40, n.Opacity);
        Assert.Equal(30, n.FontSize);
        Assert.Equal(4, n.Lines);
        Assert.Contains(n.PreviewLines, ChatSettings.PreviewChoices);
        Assert.Contains(n.FadeSeconds, new[] { 30, 60 });
        Assert.Equal(ChatFont.Game, n.Font);
        Assert.Equal(ChatCorner.BottomLeft, n.Corner);
        Assert.Equal(ChatKey.T, n.OpenKey);
        Assert.False(n.Enabled);
        Assert.Equal(0, ChatSettings.Normalized(new ChatSettings { FadeSeconds = -5 }).FadeSeconds);
        Assert.Equal(new ChatSettings().Opacity, ChatSettings.Normalized(null).Opacity);
    }

    [Fact]
    public void Settings_RoundTripThroughJson()
    {
        var s = new ChatSettings { Opacity = 0, Font = ChatFont.Mono, Corner = ChatCorner.TopRight, MyColor = ChatColor.Pink, Timestamps = true };
        string json = System.Text.Json.JsonSerializer.Serialize(s);
        ChatSettings back = ChatSettings.Normalized(System.Text.Json.JsonSerializer.Deserialize<ChatSettings>(json));
        Assert.Equal(0, back.Opacity);
        Assert.Equal(ChatFont.Mono, back.Font);
        Assert.Equal(ChatCorner.TopRight, back.Corner);
        Assert.Equal(ChatColor.Pink, back.MyColor);
        Assert.True(back.Timestamps);
        // A file from before #64 has no "Chat" at all: defaults.
        Assert.Equal(80, ChatSettings.Normalized(System.Text.Json.JsonSerializer.Deserialize<ChatSettings>("{}")).Opacity);
    }

    /// <summary>#72: the default background went from 60 to 80 %; a file written before keeps its choice unless it was the old default.</summary>
    [Fact]
    public void Settings_OldDefaultOpacity_BecomesTheNewDefault_OnlyForOldFiles()
    {
        Assert.Equal(80, new ChatSettings().Opacity);
        static ChatSettings Read(string json) => ChatSettings.Normalized(System.Text.Json.JsonSerializer.Deserialize<ChatSettings>(json));
        Assert.Equal(80, Read("{\"Opacity\":60}").Opacity);
        Assert.Equal(40, Read("{\"Opacity\":40}").Opacity);
        Assert.Equal(100, Read("{\"Opacity\":100}").Opacity);
        // Chosen again after #72: kept.
        Assert.Equal(60, Read("{\"Opacity\":60,\"Revision\":1}").Opacity);
        ChatSettings chosen = ChatSettings.Normalized(null);
        chosen.Opacity = 60;
        Assert.Equal(60, ChatSettings.Normalized(System.Text.Json.JsonSerializer.Deserialize<ChatSettings>(System.Text.Json.JsonSerializer.Serialize(ChatSettings.Normalized(chosen)))).Opacity);
        Assert.Equal(ChatSettings.CurrentRevision, Read("{}").Revision);
    }

    // ───────────── emoji at the end of a word (#72) ─────────────

    [Fact]
    public void GlueEmoji_KeepsAnEmojiWithTheWordBeforeIt()
    {
        const char wj = ChatText.WordJoiner;
        Assert.Equal("데스크탑이에요" + wj + "😀", ChatText.GlueEmoji("데스크탑이에요😀"));
        Assert.Equal("hi 😀", ChatText.GlueEmoji("hi 😀")); // a space already breaks there
        Assert.Equal("no emoji here", ChatText.GlueEmoji("no emoji here"));
        Assert.Equal("ok" + wj + "👍🏽", ChatText.GlueEmoji("ok👍🏽")); // the skin tone stays on its emoji
        Assert.Equal("go" + wj + "🇰🇷", ChatText.GlueEmoji("go🇰🇷")); // a flag's two halves stay together
        Assert.Equal("a" + wj + "👨‍👩‍👧", ChatText.GlueEmoji("a👨‍👩‍👧")); // a ZWJ family stays one
        Assert.Equal("😀 start", ChatText.GlueEmoji("😀 start"));
        Assert.Equal("", ChatText.GlueEmoji(""));
        string glued = ChatText.GlueEmoji("x😀");
        Assert.Equal(glued, ChatText.GlueEmoji(glued)); // once is enough
    }

    // ───────────── layout ─────────────

    [Fact]
    public void Layout_Run_StaysOffTheGamesBottomAndTop()
    {
        const float bottom = ChatLayout.RunBottom, top = ChatLayout.RunTop;
        foreach (ChatCorner corner in Enum.GetValues<ChatCorner>())
        foreach (int lines in ChatSettings.LineChoices)
        foreach (int size in ChatSettings.FontSizeChoices)
        {
            var s = new ChatSettings { Corner = corner, Lines = lines, FontSize = size, PreviewLines = 5, Width = ChatWidth.Wide };
            ChatPlacement p = ChatLayout.Place(s, ChatContext.Run);
            foreach (ChatRect r in new[] { p.Button, p.Window, p.Preview })
            {
                (float y0, float y1) = Absolute(r);
                Assert.True(y0 >= top - 0.5f, $"{corner} {lines}x{size}: top {y0} under {top}");
                Assert.True(y1 <= ChatLayout.ScreenHeight - bottom + 0.5f, $"{corner} {lines}x{size}: bottom {y1} over {ChatLayout.ScreenHeight - bottom}");
                Assert.True(r.Height >= 0);
            }
            // Right corners hang off the right edge, left ones off the left.
            bool right = corner is ChatCorner.BottomRight or ChatCorner.MiddleRight or ChatCorner.TopRight;
            Assert.Equal(right ? 1 : 0, p.Window.AnchorX);
            Assert.True(right ? p.Window.Right <= -ChatLayout.Side + 0.5f : p.Window.Left >= ChatLayout.Side - 0.5f);
        }
    }

    /// <summary>
    /// #72 (test-029: the window covered the character description and the back button, or the players' list and
    /// [Invite]): on every lobby screen, for every option, no part of the chat touches a game control.
    /// </summary>
    [Fact]
    public void Layout_Lobby_StaysOffEveryLobbyScreensControls()
    {
        foreach (ChatCorner corner in Enum.GetValues<ChatCorner>())
        foreach (ChatWidth width in Enum.GetValues<ChatWidth>())
        foreach (int lines in ChatSettings.LineChoices)
        foreach (int size in ChatSettings.FontSizeChoices)
        foreach (int preview in ChatSettings.PreviewChoices)
        {
            var s = new ChatSettings { Corner = corner, Width = width, Lines = lines, FontSize = size, PreviewLines = preview };
            ChatPlacement p = ChatLayout.Place(s, ChatContext.Lobby);
            foreach ((string screen, IReadOnlyList<ScreenBox> controls) in ChatScreens.Lobby)
            foreach ((string part, ChatRect r) in new[] { ("button", p.Button), ("window", p.Window), ("preview", p.Preview) })
            {
                ScreenBox box = r.OnScreen;
                Assert.True(box.X1 >= 0 && box.Y1 >= 0 && box.X2 <= ChatLayout.ScreenWidth && box.Y2 <= ChatLayout.ScreenHeight, $"{part} {box} off screen");
                if (box.IsEmpty) continue;
                foreach (ScreenBox control in controls)
                {
                    Assert.False(box.Overlaps(control), $"{screen}: {part} {box} covers {control} ({corner} {width} {lines}x{size} preview {preview})");
                }
            }
        }
    }

    /// <summary>
    /// #172 (found in #169): on the beta's Dread room the folded [Chat] at the bottom left hid part of the game's best
    /// streak (x 48–334 · y 986–1040). There the button and the preview take the bottom-right corner, for every option,
    /// and touch none of that screen's controls or the best streak.
    /// </summary>
    [Fact]
    public void Layout_DreadLobby_StaysOffTheBestStreakAndTheControls()
    {
        foreach (ChatCorner corner in Enum.GetValues<ChatCorner>())
        foreach (ChatWidth width in Enum.GetValues<ChatWidth>())
        foreach (int lines in ChatSettings.LineChoices)
        foreach (int size in ChatSettings.FontSizeChoices)
        foreach (int preview in ChatSettings.PreviewChoices)
        {
            var s = new ChatSettings { Corner = corner, Width = width, Lines = lines, FontSize = size, PreviewLines = preview };
            ChatPlacement p = ChatLayout.Place(s, ChatContext.Lobby, LobbyScreenKind.Dread);
            foreach ((string part, ChatRect r) in new[] { ("button", p.Button), ("window", p.Window), ("preview", p.Preview) })
            {
                ScreenBox box = r.OnScreen;
                Assert.True(box.X1 >= 0 && box.Y1 >= 0 && box.X2 <= ChatLayout.ScreenWidth && box.Y2 <= ChatLayout.ScreenHeight, $"{part} {box} off screen");
                if (box.IsEmpty) continue;
                foreach (ScreenBox control in ChatScreens.Dread)
                {
                    Assert.False(box.Overlaps(control), $"Dread: {part} {box} covers {control} ({corner} {width} {lines}x{size} preview {preview})");
                }
            }
        }
    }

    [Fact]
    public void Layout_DreadLobby_ButtonInTheBottomRightCorner_OtherRoomsUnchanged()
    {
        ChatPlacement dread = ChatLayout.Place(new ChatSettings(), ChatContext.Lobby, LobbyScreenKind.Dread);
        Assert.Equal(new ScreenBox(1726, 1004, 1896, 1056), dread.Button.OnScreen);
        Assert.Equal(1, dread.Button.AnchorX); // tied to the right edge: stays in the corner on a wider screen
        Assert.Equal(ChatLayout.ScreenWidth - ChatLayout.Side, dread.Preview.OnScreen.X2);
        Assert.True(dread.Preview.OnScreen.Y2 <= dread.Button.OnScreen.Y1);
        Assert.False(dread.Button.OnScreen.Overlaps(ChatScreens.DreadBestStreak));

        // The window is where it is on every waiting room; the other rooms keep the bottom-left button.
        ChatPlacement usual = ChatLayout.Place(new ChatSettings(), ChatContext.Lobby);
        Assert.Equal(usual.Window, dread.Window);
        Assert.Equal(usual, ChatLayout.Place(new ChatSettings(), ChatContext.Lobby, LobbyScreenKind.Usual));
        Assert.True(usual.Button.OnScreen.Overlaps(ChatScreens.DreadBestStreak)); // what #172 fixed
        // Outside the waiting room the kind changes nothing.
        Assert.Equal(ChatLayout.Place(new ChatSettings(), ChatContext.Run), ChatLayout.Place(new ChatSettings(), ChatContext.Run, LobbyScreenKind.Dread));
        Assert.Equal(ChatLayout.Place(new ChatSettings(), ChatContext.Lounge), ChatLayout.Place(new ChatSettings(), ChatContext.Lounge, LobbyScreenKind.Dread));
    }

    [Fact]
    public void Layout_Run_StaysOffCombatAndMapControls()
    {
        foreach (ChatCorner corner in Enum.GetValues<ChatCorner>())
        foreach (ChatWidth width in Enum.GetValues<ChatWidth>())
        foreach (int lines in ChatSettings.LineChoices)
        foreach (int size in ChatSettings.FontSizeChoices)
        {
            var s = new ChatSettings { Corner = corner, Width = width, Lines = lines, FontSize = size, PreviewLines = 5 };
            ChatPlacement p = ChatLayout.Place(s, ChatContext.Run);
            foreach ((string screen, IReadOnlyList<ScreenBox> controls) in ChatScreens.Run)
            foreach ((string part, ChatRect r) in new[] { ("button", p.Button), ("window", p.Window), ("preview", p.Preview) })
            foreach (ScreenBox control in controls)
            {
                Assert.False(!r.OnScreen.IsEmpty && r.OnScreen.Overlaps(control), $"{screen}: {part} {r.OnScreen} covers {control} ({corner} {width} {lines}x{size})");
            }
        }
    }

    [Fact]
    public void Layout_Lobby_ButtonUnderTheBackButton_WindowAtTheRight_WhateverTheCorner()
    {
        foreach (ChatCorner corner in Enum.GetValues<ChatCorner>())
        {
            ChatPlacement p = ChatLayout.Place(new ChatSettings { Corner = corner }, ChatContext.Lobby);
            Assert.Equal(new ScreenBox(24, 1004, 194, 1056), p.Button.OnScreen);
            Assert.Equal(ChatLayout.ScreenWidth - ChatLayout.Side, p.Window.OnScreen.X2);
            Assert.Equal(ChatLayout.LobbyWindowBottom, p.Window.OnScreen.Y2);
            Assert.True(p.PreviewAbove);
            Assert.True(p.Preview.OnScreen.Y2 <= p.Button.OnScreen.Y1);
        }
        // Default options: the whole window fits (8 lines of 20).
        Assert.Equal(ChatLayout.HeaderHeight + 8 * 30 + ChatLayout.Padding * 2 + ChatLayout.InputHeight, ChatLayout.Place(new ChatSettings(), ChatContext.Lobby).Window.Height);
        Assert.False(ChatLayout.CornerApplies(ChatContext.Lobby));
        Assert.True(ChatLayout.CornerApplies(ChatContext.Run));
    }

    [Fact]
    public void Layout_PreviewSitsAwayFromTheEdge_WindowGrowsWithLinesAndFont()
    {
        ChatPlacement bottom = ChatLayout.Place(new ChatSettings { Corner = ChatCorner.BottomLeft }, ChatContext.Run);
        Assert.True(bottom.PreviewAbove);
        Assert.True(bottom.Preview.Bottom <= bottom.Button.Top);
        ChatPlacement top = ChatLayout.Place(new ChatSettings { Corner = ChatCorner.TopRight }, ChatContext.Run);
        Assert.False(top.PreviewAbove);
        Assert.True(top.Preview.Top >= top.Button.Bottom);

        float small = ChatLayout.Place(new ChatSettings { Lines = 4, FontSize = 16 }, ChatContext.Lobby).Window.Height;
        float big = ChatLayout.Place(new ChatSettings { Lines = 8, FontSize = 26 }, ChatContext.Lobby).Window.Height;
        Assert.True(big > small);
        Assert.Equal(440, ChatLayout.Place(new ChatSettings { Width = ChatWidth.Narrow }, ChatContext.Run).Window.Width);
    }

    private static (float Top, float Bottom) Absolute(ChatRect r)
    {
        float origin = r.AnchorY * ChatLayout.ScreenHeight;
        return (origin + r.Top, origin + r.Bottom);
    }

    // ───────────── block list: the saved form and the old #26 key ─────────────

    [Fact]
    public void BlockList_Load_KeepsWhenAndWhere_AndMovesOldHiddenHosts()
    {
        var saved = new[]
        {
            new BlockRecord { Id = "76561190000000300", At = 1_797_000_000, From = BlockSource.Chat },
            new BlockRecord { Id = "junk" },
            null,
        };
        BlockList list = BlockList.Load(saved, new[] { "76561190000000100", "76561190000000300", "x" });
        Assert.Equal(new ulong[] { Troll, Other }, list.All.Select(p => p.SteamId));
        Assert.Equal(new BlockedPerson(Troll, BlockScope.Always, 1_797_000_000, BlockSource.Chat), list.Get(Troll));
        Assert.Equal(BlockSource.OldHiddenHosts, list.Get(Other)!.Source);
        Assert.Equal(0, list.Get(Other)!.AtUnix);
        Assert.Empty(BlockList.Load(null, null).All);

        // What goes back to the file: only "always" blocks, with when and where.
        list.Block(Blocked, BlockScope.Session, 1_797_000_500, BlockSource.Kick);
        list.Block(Me, BlockScope.Always, 1_797_000_600, BlockSource.RoomDetail);
        List<BlockRecord> back = list.Saved;
        Assert.Equal(new[] { "76561190000000002", "76561190000000300", "76561190000000100" }, back.Select(r => r.Id));
        Assert.Equal(BlockSource.RoomDetail, back[0].From);
        Assert.Equal(1_797_000_600, back[0].At);
        string json = System.Text.Json.JsonSerializer.Serialize(back);
        BlockList again = BlockList.Load(System.Text.Json.JsonSerializer.Deserialize<List<BlockRecord>>(json), null);
        Assert.Equal(list.AlwaysIds, again.AlwaysIds);
        Assert.Equal(BlockSource.Chat, again.Get(Troll)!.Source);
    }

    [Fact]
    public void BlockList_Load_UnknownSource_IsUnknown_AndCapsAtMax()
    {
        BlockList list = BlockList.Load(new[] { new BlockRecord { Id = "76561190000000300", From = (BlockSource)99, At = -5 } }, null);
        Assert.Equal(BlockSource.Unknown, list.Get(Troll)!.Source);
        Assert.Equal(0, list.Get(Troll)!.AtUnix);
        var many = Enumerable.Range(1, BlockList.MaxAlways + 10).Select(i => i.ToString()).ToList();
        Assert.Equal(BlockList.MaxAlways, BlockList.Load(null, many).Count);
    }
}
