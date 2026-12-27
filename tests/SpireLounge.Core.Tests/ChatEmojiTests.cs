using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using SpireLounge.Core.Chat;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>The chat's emoji picker (#215): what it offers, the last used ones, putting one in, and where it opens.</summary>
public class ChatEmojiTests
{
    // ───────────── the set ─────────────

    [Fact]
    public void Set_FillsSixRows_NoneTwice()
    {
        Assert.Equal(48, ChatEmojis.All.Count);
        Assert.Equal(0, ChatEmojis.All.Count % ChatEmojis.Columns);
        Assert.Equal(48, ChatEmojis.All.Distinct().Count());
        Assert.Equal(48, ChatEmojis.All.Select(ChatEmojis.Code).Distinct().Count());
        Assert.Equal("1F600", ChatEmojis.Code("😀"));
        Assert.Equal("2764", ChatEmojis.Code("❤️"));
    }

    [Fact]
    public void EachEmoji_GoesThroughTheChatWhole()
    {
        foreach (string e in ChatEmojis.All.Append(ChatEmojis.Face))
        {
            Assert.Equal(1, TextSanitizer.TextLength(e));
            Assert.Equal(e, TextSanitizer.CleanText(e, 5));                                   // no joiner that cleaning takes out
            byte[] body = ChatWire.Encode(ChatKind.Message, "a " + e)!;
            Assert.Equal("a " + e, ChatWire.Decode(body, body.Length).Text);
            Assert.Equal("a", ChatText.StripEmoji("a " + e));                                 // and the "leave out" option knows it
            Rune[] runes = e.EnumerateRunes().ToArray();
            Assert.True(runes.Length == 1 || (runes.Length == 2 && runes[1].Value == 0xFE0F), e);
        }
    }

    // ───────────── can this computer draw it ─────────────

    [Fact]
    public void Drawn_NeedsAFontAndASize()
    {
        var heart = new EmojiGlyph(true, 6456, 37, 34);
        var selector = new EmojiGlyph(true, 3, 0, 0);
        var noSelector = new EmojiGlyph(false, 0xFE0F, 0, 0);
        var box = new EmojiGlyph(false, 0x2764, 0, 0); // Godot: no font, the code point as the number
        Assert.Equal(EmojiDrawn.Yes, ChatEmojis.Drawn(new[] { heart }));
        Assert.Equal(EmojiDrawn.Yes, ChatEmojis.Drawn(new[] { heart, selector }));
        Assert.Equal(EmojiDrawn.Yes, ChatEmojis.Drawn(new[] { heart, noSelector }));
        Assert.Equal(EmojiDrawn.NoFont, ChatEmojis.Drawn(new[] { box }));
        Assert.Equal(EmojiDrawn.NoFont, ChatEmojis.Drawn(new[] { box, noSelector }));
        Assert.Equal(EmojiDrawn.NoFont, ChatEmojis.Drawn(new[] { noSelector }));
        Assert.Equal(EmojiDrawn.NoFont, ChatEmojis.Drawn(Array.Empty<EmojiGlyph>()));
        Assert.Equal(EmojiDrawn.Blank, ChatEmojis.Drawn(new[] { new EmojiGlyph(true, 9, 0, 0), selector }));
    }

    // ───────────── the last used ─────────────

    [Fact]
    public void Recent_NewestFirst_OnceEach_EightAtMost()
    {
        List<string>? saved = null;
        foreach (string e in ChatEmojis.All.Take(10)) saved = ChatEmojis.Use(saved, e);
        Assert.Equal(ChatEmojis.All.Take(10).Reverse().Take(8), saved);
        saved = ChatEmojis.Use(saved, ChatEmojis.All[4]);
        Assert.Equal(ChatEmojis.All[4], saved[0]);
        Assert.Equal(8, saved.Count);
        Assert.Equal(8, saved.Distinct().Count());
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("null", "")]
    [InlineData("\"🔥\"", "")]
    [InlineData("5", "")]
    [InlineData("{\"0\":\"🔥\"}", "")]
    [InlineData("[]", "")]
    [InlineData("[1,null,\"👍\",[\"🔥\"],\"x\",\"🔥\"]", "👍 🔥")]
    [InlineData("[\"\\ud83d\",\"👍\",\"\\udd25\"]", "👍")] // half an emoji each
    public void Recent_FromTheSettingsFile_NeverThrows(string? json, string recent) =>
        Assert.Equal(recent, string.Join(" ", ChatEmojis.Read(json == null ? null : JsonSerializer.Deserialize<JsonElement>(json))));

    [Fact]
    public void Recent_GoesToTheSettingsFileAndBack()
    {
        string[] recent = { "❤️", "🔥" };
        string file = JsonSerializer.Serialize(ChatEmojis.Write(recent));
        Assert.Equal(recent, ChatEmojis.Read(JsonSerializer.Deserialize<JsonElement>(file)));
    }

    [Fact]
    public void Recent_TakesOnlyWhatThePickerHas()
    {
        Assert.Empty(ChatEmojis.Recent(null));
        Assert.Equal(new[] { "🔥" }, ChatEmojis.Recent(new[] { null, "", "text", "🇰🇷", "🔥", "🔥", "\u202E" }));
    }

    // ───────────── putting it in ─────────────

    [Fact]
    public void Replace_PutsItAtTheCursor_AndStopsAtTheLimit()
    {
        Assert.Equal(new ChatTyped("ab❤️cd", 4), ChatTyped.Replace("abcd", 2, 2, "❤️"));
        Assert.Equal(new ChatTyped("a🔥", 3), ChatTyped.Replace("abcd", 1, 4, "🔥")); // in the selection's place
        Assert.Equal(new ChatTyped("🔥", 2), ChatTyped.Replace("", 5, 9, "🔥"));
        string full = new('x', ChatWire.MaxChars);
        Assert.Null(ChatTyped.Replace(full, 3, 3, "🔥"));
        Assert.NotNull(ChatTyped.Replace(full, 3, 4, "🔥"));
        string almost = string.Concat(Enumerable.Repeat("🛡️", ChatWire.MaxChars - 1));
        Assert.NotNull(ChatTyped.Replace(almost, almost.Length, almost.Length, "🛡️"));
    }

    [Fact]
    public void Columns_AreCodePoints()
    {
        const string text = "😀a❤️b"; // Godot 4.5: 5 long
        Assert.Equal(new[] { 0, 2, 3, 4, 5, 6, 6 }, Enumerable.Range(0, 7).Select(c => ChatTyped.FromColumn(text, c)));
        Assert.Equal(0, ChatTyped.Column(text, 0));
        Assert.Equal(1, ChatTyped.Column(text, 2));
        Assert.Equal(5, ChatTyped.Column(text, text.Length));
        Assert.Equal(0, ChatTyped.FromColumn("", 3));
    }

    // ───────────── where it opens ─────────────

    private const float W = 1920, H = 1080;

    [Fact]
    public void Opens_AboveTheField()
    {
        var field = new ScreenBox(1300, 556, 1880, 606);
        Assert.Equal(new ScreenBox(1300, 356, 1640, 548), ChatPopupPlace.Place(field, 340, 192, W, H, atRight: false));
        Assert.Equal(new ScreenBox(1540, 356, 1880, 548), ChatPopupPlace.Place(field, 340, 192, W, H, atRight: true));
    }

    [Fact]
    public void NoRoomAbove_OpensBelow()
    {
        var field = new ScreenBox(24, 200, 600, 250); // the chat at the top of the screen
        Assert.Equal(new ScreenBox(24, 258, 488, 675), ChatPopupPlace.Place(field, 464, 417, W, H, atRight: false));
    }

    [Fact]
    public void AnywhereOnAnyScreen_ItStaysInside()
    {
        foreach ((float w, float h) in new[] { (1920f, 1080f), (1920f, 1200f), (2520f, 1080f), (1440f, 1080f) })
        {
            for (float x = -200; x <= w; x += 97)
            {
                for (float y = -40; y <= h; y += 53)
                {
                    foreach (bool right in new[] { false, true })
                    {
                        ScreenBox b = ChatPopupPlace.Place(new ScreenBox(x, y, x + 412, y + 50), 464, 417, w, h, right);
                        Assert.True(b.X1 >= 0 && b.Y1 >= 0 && b.X2 <= w && b.Y2 <= h, $"{x},{y} on {w}x{h}: {b}");
                        // The field itself stays free wherever one side has the room.
                        if (y - 20 >= 417 || h - y - 50 - 20 >= 417) Assert.False(b.Y1 < y + 50 && y < b.Y2, $"{x},{y} on {w}x{h}: {b} covers the field");
                    }
                }
            }
        }
    }
}
