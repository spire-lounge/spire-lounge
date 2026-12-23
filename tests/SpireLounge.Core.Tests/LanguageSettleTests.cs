using SpireLounge.Core.Chat;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#121: the Lounge chat room moves to another language only once ◀ ▶ has stopped.</summary>
public class LanguageSettleTests
{
    private const long W = LanguageSettle.WaitMs;

    [Fact]
    public void FirstLook_IsSettled()
    {
        var s = new LanguageSettle();
        Assert.Equal("kor", s.Settled("kor", 0));
        Assert.False(s.Waiting);
    }

    [Fact]
    public void SameLanguage_StaysSettled()
    {
        var s = new LanguageSettle();
        s.Settled("kor", 0);
        Assert.Equal("kor", s.Settled("kor", 10));
        Assert.Equal("kor", s.Settled("kor", 100_000));
    }

    [Fact]
    public void Change_WaitsTheFullWait_ThenSettles()
    {
        var s = new LanguageSettle();
        s.Settled("kor", 0);
        Assert.Null(s.Settled("eng", 5_000));
        Assert.True(s.Waiting);
        Assert.Null(s.Settled("eng", 5_000 + W - 1));
        Assert.Equal("eng", s.Settled("eng", 5_000 + W));
        Assert.False(s.Waiting);
        Assert.Equal("eng", s.Settled("eng", 5_000 + W + 1));
    }

    [Fact]
    public void TurningThroughLanguages_SettlesOnce_OnTheLast()
    {
        // The log of #121: eng → zhs → zht → fra → ptb → rus → pol → kor, one press every 0.4 s.
        var s = new LanguageSettle();
        Assert.Equal("eng", s.Settled("eng", 0));
        string[] passed = { "zhs", "zht", "fra", "ptb", "rus", "pol", "kor" };
        long t = 10_000;
        int settles = 0;
        string? last = null;
        foreach (string lang in passed)
        {
            for (long step = 0; step < 400; step += 16)
            {
                if (s.Settled(lang, t + step) is { } got) { settles++; last = got; }
            }
            t += 400;
        }
        Assert.Equal(0, settles);
        for (long step = 0; step <= W + 100; step += 16)
        {
            if (s.Settled("kor", t + step) is { } got && got != last) { settles++; last = got; }
        }
        Assert.Equal(1, settles);
        Assert.Equal("kor", last);
    }

    [Fact]
    public void EachPress_RestartsTheWait()
    {
        var s = new LanguageSettle();
        s.Settled("eng", 0);
        Assert.Null(s.Settled("fra", 1_000));
        Assert.Null(s.Settled("deu", 1_000 + W - 10)); // another press just before the first would have settled
        Assert.Null(s.Settled("deu", 1_000 + W + 10));
        Assert.Equal("deu", s.Settled("deu", 1_000 + W - 10 + W));
    }

    [Fact]
    public void BackToTheStart_SettlesOnTheSameLanguage()
    {
        // Turned away and back: the room's language comes back settled — the caller sees no change and stays.
        var s = new LanguageSettle();
        s.Settled("kor", 0);
        Assert.Null(s.Settled("eng", 100));
        Assert.Null(s.Settled("kor", 300));
        Assert.Equal("kor", s.Settled("kor", 300 + W));
    }

    [Fact]
    public void Now_SkipsTheWait()
    {
        // The chat tab's language list: one press, the room moves at once.
        var s = new LanguageSettle();
        s.Settled("kor", 0);
        s.Now("jpn");
        Assert.False(s.Waiting);
        Assert.Equal("jpn", s.Settled("jpn", 1));
    }

    [Fact]
    public void Now_DuringAWait_EndsIt()
    {
        var s = new LanguageSettle();
        s.Settled("kor", 0);
        Assert.Null(s.Settled("eng", 100));
        s.Now("jpn");
        Assert.Equal("jpn", s.Settled("jpn", 101));
    }
}
