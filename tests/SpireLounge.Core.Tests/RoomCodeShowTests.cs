using System.Collections.Generic;
using System.Linq;
using SpireLounge.Localization;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#132: streamer mode draws a room code as a mask; [New Code] draws a different code.</summary>
public class RoomCodeShowTests
{
    [Fact]
    public void Streamer_mode_masks_the_whole_code()
    {
        Assert.Equal("●●●●●●", RoomCodeShow.Shown("K7Q2MX", streamer: true));
        Assert.Equal("K7Q2MX", RoomCodeShow.Shown("K7Q2MX", streamer: false));
        Assert.Null(RoomCodeShow.Shown(null, streamer: true));
    }

    [Theory]
    [InlineData("A")]
    [InlineData("K7Q2MX")]
    [InlineData("TOOLONGCODE")]
    public void The_mask_never_tells_the_length(string code) =>
        Assert.Equal(RoomCode.Length, RoomCodeShow.Shown(code, streamer: true)!.Length);

    [Fact]
    public void The_mask_never_holds_a_code_symbol()
    {
        foreach (char mask in RoomCodeShow.MaskChoices.Append('*'))
        {
            Assert.DoesNotContain(mask, RoomCode.Alphabet);
            Assert.Null(RoomCode.Normalize(RoomCodeShow.Masked(mask))); // pasting a mask finds nothing
        }
    }

    [Fact]
    public void The_mask_symbol_is_one_the_font_can_draw()
    {
        Assert.Equal('●', RoomCodeShow.MaskChar(null));
        Assert.Equal('●', RoomCodeShow.MaskChar(_ => true));
        Assert.Equal('•', RoomCodeShow.MaskChar(c => c != '●'));
        Assert.Equal('*', RoomCodeShow.MaskChar(c => c == '*'));
        Assert.Equal('*', RoomCodeShow.MaskChar(_ => false));
        Assert.Equal("••••••", RoomCodeShow.Shown("K7Q2MX", true, RoomCodeShow.MaskChar(c => c != '●')));
    }

    [Theory]
    [InlineData("K7Q2MX", "K7****")]
    [InlineData(null, "(none)")]
    [InlineData("", "(none)")]
    [InlineData("AB", "****")]
    public void The_log_never_holds_a_whole_code(string? code, string logged)
    {
        Assert.Equal(logged, RoomCodeShow.ForLog(code));
        if (code is { Length: > 2 }) Assert.DoesNotContain(code, RoomCodeShow.ForLog(code));
        Assert.Null(RoomCode.Normalize(RoomCodeShow.ForLog(code))); // what the log shows finds no room
    }

    [Theory]
    [InlineData("hosting lobby 109775243200000736 (NCharacterSelectScreen), room code K7****", "hosting lobby …0736 (NCharacterSelectScreen), room code K7****")]
    [InlineData("code K7****: 1 lobbies, Found (lobby 109775240917090304, code only)", "code K7****: 1 lobbies, Found (lobby …0304, code only)")]
    [InlineData("lobby 109775245212057599,109775243200000736.", "lobby …7599,…0736.")]
    [InlineData("args=[+connect_lobby 109775243200000736]", "args=[+connect_lobby …0736]")]
    public void Lobby_ids_leave_only_their_last_four_digits(string line, string logged) =>
        Assert.Equal(logged, LogMask.Lobbies(line));

    [Theory]
    [InlineData("player 76561190012345678 joined")] // a user's Steam id is not a lobby
    [InlineData("hash 1097752 of 12 mods")] // too short
    [InlineData("x 21097752432000007361")] // part of a longer number
    [InlineData("")]
    public void Other_numbers_stay(string line) => Assert.Equal(line, LogMask.Lobbies(line));

    [Fact]
    public void A_new_code_differs_from_the_old_one()
    {
        var draws = new Queue<string>(new[] { "K7Q2MX", "K7Q2MX", "ABC123" });
        Assert.Equal("ABC123", RoomCodeRenewal.Next("K7Q2MX", () => draws.Dequeue()));

        for (int i = 0; i < 200; i++)
        {
            string next = RoomCodeRenewal.Next("K7Q2MX", RoomCode.Generate);
            Assert.NotEqual("K7Q2MX", next);
            Assert.True(RoomCode.IsCanonical(next));
        }
    }

    [Fact]
    public void A_generator_stuck_on_the_old_code_still_ends() =>
        Assert.Equal("K7Q2MX", RoomCodeRenewal.Next("K7Q2MX", () => "K7Q2MX"));

    [Fact]
    public void New_codes_are_spaced_out()
    {
        var throttle = new Throttle(RoomCodeRenewal.MinSeconds);
        Assert.True(throttle.TryEnter(100));
        Assert.False(throttle.TryEnter(100 + RoomCodeRenewal.MinSeconds - 0.1));
        Assert.True(throttle.TryEnter(100 + RoomCodeRenewal.MinSeconds));
    }

    [Fact]
    public void A_renewal_claims_a_free_code_other_than_the_old_one()
    {
        // The host's check (#16) runs on the new code too: a code another room has is drawn again.
        var taken = new HashSet<string> { "AAAAAA" };
        var draws = new Queue<string>(new[] { "AAAAAA", "BBBBBB" });
        string Draw() => RoomCodeRenewal.Next("OLD000", () => draws.Dequeue());
        CodeClaim claim = RoomCodeClaim.ClaimAsync(Draw(), Draw, c => System.Threading.Tasks.Task.FromResult<bool?>(taken.Contains(c))).Result;
        Assert.Equal("BBBBBB", claim.Code);
        Assert.Equal(CodeClaimOutcome.Free, claim.Outcome);
    }

    /// <summary>The streamer mode and [New Code] words are in every language the Lounge has (#94).</summary>
    [Theory]
    [InlineData("STREAM.section")]
    [InlineData("STREAM.mode")]
    [InlineData("STREAM.modeHint")]
    [InlineData("HOST.newCode")]
    [InlineData("HOST.newCodeDone")]
    public void Every_language_has_the_words(string key)
    {
        Assert.True(ProfileStrings.Eng.ContainsKey(key));
        Assert.Equal(15, ProfileStrings.ByLanguage.Count);
        foreach (var (lang, table) in ProfileStrings.ByLanguage)
        {
            Assert.True(table.TryGetValue(key, out string? text) && !string.IsNullOrWhiteSpace(text), $"{lang} has no {key}");
        }
    }
}
