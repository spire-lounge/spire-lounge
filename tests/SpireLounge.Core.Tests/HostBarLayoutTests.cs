using System;
using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core;
using SpireLounge.Core.Chat;
using SpireLounge.Localization;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>
/// #189: the words on the host's bar are all readable — "Lounge · W0JSD9 · Fixed seats" had ended in "…" before the
/// rule since the second copy button (#163). Widths are <see cref="HintFit"/>'s estimate, set right per language (<see cref="Games"/>).
/// </summary>
public class HostBarLayoutTests
{
    private const string Dot = StatusLine.Separator;
    private const float Outline = 8;

    /// <summary>
    /// The game's longest character name in each language at the bar's size (localization/*/characters.json, 0.111), and
    /// how much wider than <see cref="HintFit"/>'s estimate the language's own font is: the most of any text here, against
    /// the glyph widths in the game's font files (#189).
    /// </summary>
    private static readonly Dictionary<string, (string Name, float Font)> Games = new()
    {
        ["eng"] = ("The Necrobinder", 1.04f),
        ["deu"] = ("Die Totenbinderin", 1.11f),
        ["esp"] = ("La Necrodescarte", 1.05f),
        ["fra"] = ("Le Soldat de Fer", 1.04f),
        ["ind"] = ("Si Necrobinder", 1.08f),
        ["ita"] = ("Necrobinder", 1.04f),
        ["jpn"] = ("アイアンクラッド", 0.95f),
        ["kor"] = ("아이언클래드", 1.03f),
        ["pol"] = ("Nekromantka", 0.83f),
        ["ptb"] = ("A Necroartífice", 1.05f),
        ["rus"] = ("Призывающая", 0.89f),
        ["spa"] = ("La Vinculahuesos", 1.05f),
        ["tha"] = ("นักฆ่าแห่งความเงียบ", 1.08f),
        ["tur"] = ("Ölübağlayan", 1.06f),
        ["zhs"] = ("故障机器人", 1.05f),
        ["zht"] = ("故障機器人", 1.09f),
    };

    public static IEnumerable<object[]> Languages => Games.Keys.Select(l => new object[] { l });

    private static string Word(string language, string key) =>
        language != "eng" && Strings.ByLanguage[language].TryGetValue(key, out string? w) ? w : Strings.Eng[key];

    /// <summary>A text's width in the language's font; a mask symbol is up to a full em (the Chinese fonts).</summary>
    private static float Wide(string language, string text, int size) =>
        Games[language].Font * (HintFit.Width(text, size) + text.Count(c => c == '●') * (float)(1 - HintFit.Em('●')) * size);

    /// <summary>1.41: the line height of the tallest of the game's fonts (Chinese, Japanese); 3: the label's line gap.</summary>
    private static Func<string, int, (float Width, float Height)> Measure(string language) => (text, size) =>
    {
        string[] lines = text.Split('\n');
        return (lines.Max(l => Wide(language, l, size)) + Outline, lines.Length * size * 1.41f + (lines.Length - 1) * 3);
    };

    /// <summary>The buttons as UiKit.HugButton (26 px, 220–300) and CopyButton (20 px, 92–150) size them.</summary>
    private static float Taken(string language, bool code)
    {
        float settings = Math.Clamp(MathF.Ceiling(Wide(language, Word(language, "HOST.button"), 26) + 54), 220, 300);
        float Copy(string key) => Math.Clamp(MathF.Ceiling(Wide(language, Word(language, key), 20) + 66), 92, 150);
        return code ? HostBarLayout.Taken(settings, Copy("HOST.word.code"), Copy("HOST.word.link")) : HostBarLayout.Taken(settings, Copy("HOST.word.link"));
    }

    /// <summary>The three visibilities, with the widest code and streamer mode's mask.</summary>
    private static IEnumerable<(string Room, float Taken)> Rooms(string language)
    {
        foreach (string vis in new[] { "HOST.vis.lounge", "HOST.vis.code" })
        foreach (string code in new[] { "W0MW9W", RoomCodeShow.Masked() })
        {
            yield return (Word(language, vis) + Dot + code, Taken(language, code: true));
        }
        yield return (Word(language, "HOST.vis.friends"), Taken(language, code: false));
    }

    /// <summary>Every character rule: in full, and the shorter way to say it.</summary>
    private static IEnumerable<(string[] Full, string[] Shorter)> Rules(string language)
    {
        string name = Games[language].Name, unique = Word(language, "HOST.char.sum.unique");
        string Sum(string kind) => Word(language, "HOST.char.sum." + kind).Replace("{name}", name);
        string Count(int n) => Sum("banned").Replace("{count}", n.ToString());
        yield return (Array.Empty<string>(), Array.Empty<string>());
        yield return (new[] { unique }, new[] { unique });
        yield return (new[] { Sum("single") }, new[] { Sum("single") }); // never with "No duplicates" (CharacterRules.Normalize)
        foreach (string[] more in new[] { Array.Empty<string>(), new[] { unique } })
        {
            foreach (string rule in new[] { Sum("seats"), Sum("allRandom"), Count(4) }) yield return (more.Prepend(rule).ToArray(), more.Prepend(rule).ToArray());
            yield return (more.Prepend(Sum("bannedOne")).ToArray(), more.Prepend(Count(1)).ToArray());
        }
    }

    private static void AssertAllReadable(HostBarText bar, float taken, string language)
    {
        (float width, float height) = Measure(language)(bar.Text, bar.FontSize);
        Assert.True(taken + width <= bar.Width, $"{language}: \"{bar.Text}\" is {width} wide at {bar.FontSize}, room {bar.Width - taken}");
        Assert.True(height <= HostBarLayout.Height, $"{language}: \"{bar.Text}\" is {height} high at {bar.FontSize}");
        Assert.InRange(bar.Width, HostBarLayout.MinWidth, HostBarLayout.MaxWidth);
        Assert.InRange(bar.Text.Split('\n').Length, 1, 2);
        Assert.All(bar.Text.Split('\n'), line => Assert.False(line.Trim().StartsWith('·') || line.Trim().EndsWith('·'), line));
    }

    [Fact]
    public void The_screenshot_that_was_cut()
    {
        float taken = HostBarLayout.Taken(252, 112, 108); // the English buttons as measured
        HostBarText bar = HostBarLayout.Arrange(new[] { new[] { "Lounge" + Dot + "W0JSD9", "Fixed seats" } }, Measure("eng"), taken);
        Assert.Equal("Lounge" + Dot + "W0JSD9\nFixed seats", bar.Text);
        Assert.Equal(HostBarLayout.FontSize, bar.FontSize);
        AssertAllReadable(bar, taken, "eng");
    }

    /// <summary>Visibility, code and any one rule: said in full, near full size, in every language.</summary>
    [Theory]
    [MemberData(nameof(Languages))]
    public void Room_and_rule_are_said_in_full(string language)
    {
        foreach ((string room, float taken) in Rooms(language))
        foreach ((string[] full, _) in Rules(language).Where(r => r.Full.Length <= 1))
        {
            string[] parts = full.Prepend(room).ToArray();
            HostBarText bar = HostBarLayout.Arrange(new[] { parts, new[] { "shorter" } }, Measure(language), taken);
            Assert.Equal(string.Join(Dot, parts), bar.Text.Replace("\n", Dot));
            Assert.True(bar.FontSize >= HostBarLayout.GoodFontSize, $"{language}: \"{bar.Text}\" at {bar.FontSize}");
            AssertAllReadable(bar, taken, language);
        }
    }

    /// <summary>With the ascension and its note, "No duplicates", or the daily run's note too: maybe shorter, never cut.</summary>
    [Theory]
    [MemberData(nameof(Languages))]
    public void Nothing_is_ever_cut(string language)
    {
        string[] notes = { Word(language, "ASC.statusAllow").Replace("{asc}", "A10"), Word(language, "ASC.statusHeldBy").Replace("{asc}", "A10").Replace("{names}", new string('W', 32)) };
        foreach ((string room, float taken) in Rooms(language))
        {
            foreach ((string[] full, string[] shorter) in Rules(language))
            foreach (string ascension in notes)
            {
                HostBarText bar = HostBarLayout.Arrange(new[] { full.Prepend(ascension).Prepend(room).ToArray(), full.Prepend("A10").Prepend(room).ToArray(), shorter.Prepend("A10").Prepend(room).ToArray() }, Measure(language), taken);
                AssertAllReadable(bar, taken, language);
            }
            HostBarText daily = HostBarLayout.Arrange(new[] { new[] { room, "A10", Word(language, "SETUP.ruleDropped") } }, Measure(language), taken);
            AssertAllReadable(daily, taken, language);
        }
    }

    [Fact]
    public void Short_words_keep_the_usual_bar_on_one_line()
    {
        HostBarText bar = HostBarLayout.Arrange(new[] { new[] { "Friends only" } }, Measure("eng"), Taken("eng", code: false));
        Assert.Equal(new HostBarText("Friends only", HostBarLayout.FontSize, HostBarLayout.MinWidth), bar);
        Assert.DoesNotContain('\n', HostBarLayout.Arrange(new[] { new[] { "Friends only", "A3" } }, Measure("eng"), Taken("eng", code: false)).Text);
    }

    [Fact]
    public void Shorter_words_only_when_the_full_ones_would_be_small()
    {
        static (float, float) Tens(string text, int size) => (text.Split('\n').Max(l => l.Length) * size / 2f, 10);
        string[] Say(int length) => new[] { new string('a', length) };
        // Room in the widest bar: 880 - 680 = 200 px = 20 letters at 20 px.
        Assert.Equal((20, 20), Pick(20));
        Assert.Equal((5, HostBarLayout.FontSize), Pick(21));
        (int, int) Pick(int length)
        {
            HostBarText bar = HostBarLayout.Arrange(new[] { Say(length), Say(5) }, Tens, 680);
            return (bar.Text.Length, bar.FontSize);
        }
    }

    [Fact]
    public void Two_lines_too_high_for_the_bar_are_smaller()
    {
        // #42: Godot leaves out a line that doesn't fit the label's height.
        HostBarText bar = HostBarLayout.Arrange(new[] { new[] { "Lounge", "Fixed seats and more" } }, (t, s) => (Measure("eng")(t, s).Width, t.Split('\n').Length * s * 1.6f), 500);
        Assert.Contains('\n', bar.Text);
        Assert.Equal(22, bar.FontSize);
    }

    /// <summary>The widest bar covers nothing: the game's controls on every lobby screen, the seat bar under it, the chat.</summary>
    [Fact]
    public void Widest_bar_is_clear_of_everything()
    {
        ScreenBox bar = HostBarLayout.Place(HostBarLayout.MaxWidth);
        Assert.Equal(new ScreenBox(600, 8, 1480, 84), bar);
        foreach (var (screen, controls) in ChatScreens.Lobby.Append(new("Dread", ChatScreens.Dread)))
        {
            foreach (ScreenBox control in controls) Assert.False(bar.Overlaps(control), $"{screen}: {control}");
        }
        foreach (SeatBarScreen screen in Enum.GetValues<SeatBarScreen>()) Assert.False(bar.Overlaps(SeatBarLayout.Place(screen, host: true)));
        foreach (ChatWidth width in Enum.GetValues<ChatWidth>())
        foreach (int lines in ChatSettings.LineChoices)
        foreach (int size in ChatSettings.FontSizeChoices)
        {
            ChatPlacement p = ChatLayout.Place(new ChatSettings { Width = width, Lines = lines, FontSize = size }, ChatContext.Lobby);
            foreach (ChatRect r in new[] { p.Button, p.Window, p.Preview }) Assert.False(!r.OnScreen.IsEmpty && bar.Overlaps(r.OnScreen), $"chat {r.OnScreen} ({width} {lines}x{size})");
        }
    }
}
