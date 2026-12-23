using System;
using System.Linq;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>The Lounge list's search box and [Filter] (#107).</summary>
public class RoomFilterTests
{
    private static RoomInfo Room(ulong id, string title = "", string host = "", RoomGameMode mode = RoomGameMode.Standard, int asc = 0,
        int members = 1, int max = 4, string? lang = null, bool lounge = true) => new()
    {
        LobbyId = id,
        Protocol = LobbyKeys.ProtocolVersion,
        Title = title,
        HostName = host,
        HostSteamId = 1000 + id,
        Mode = mode,
        Ascension = asc,
        Members = members,
        MaxMembers = max,
        MemberLanguages = lang == null ? Array.Empty<MemberLanguage>() : new[] { new MemberLanguage(1000 + id, lang) },
        HasLoungeData = lounge,
    };

    private static RoomEntry Entry(RoomInfo r, JoinVerdict v = JoinVerdict.Joinable) => new(r, new JoinCheck(v), 40);

    // ───────────── search: folding ─────────────

    [Theory]
    [InlineData("IRON", "Ironclad runs")] // case
    [InlineData("ironclad", "ＩＲＯＮＣＬＡＤ")] // full-width Latin
    [InlineData("Ａ10", "a10 only")]
    [InlineData("アイアン", "ｱｲｱﾝｸﾗｯﾄﾞ")] // half-width katakana
    [InlineData("あいあん", "アイアンクラッド")] // hiragana finds katakana
    [InlineData("アイアン", "あいあんくらっど")] // and the other way
    [InlineData("cafe", "Café du Spire")] // accents
    [InlineData("CAFÉ", "cafe")]
    [InlineData("ежик", "Ёжик")] // Cyrillic: case and the diaeresis
    [InlineData("izmir", "İzmir odası")] // Turkish dotted capital İ (review of #107)
    [InlineData("İSTANBUL", "istanbul")]
    [InlineData("ızgara", "Izgara")] // dotless ı and I
    [InlineData("izgara", "ızgara")]
    [InlineData("아이언", "아이언클래드 같이 해요")] // Korean, inside a word
    [InlineData("아이ㅇ", "아이언클래드")] // a syllable still being typed
    [InlineData("ㅇ", "아이언클래드")] // one leading consonant
    [InlineData("铁甲", "一起玩铁甲战士")] // Chinese: anywhere, no spaces needed
    [InlineData("鉄甲", "鉄甲戦士 A10")] // Japanese kanji
    [InlineData("  a10   only ", "A10 ONLY")] // spaces
    public void Search_finds_folded_text(string query, string title)
    {
        Assert.True(RoomSearch.Parse(query).Fits(title, ""), $"\"{query}\" in \"{title}\"");
    }

    [Theory]
    [InlineData("아이언", "아이스")]
    [InlineData("a11", "A10")]
    [InlineData("铁甲", "鐵甲")] // simplified and traditional are different characters
    [InlineData("ironclad", "silent")]
    public void Search_misses_other_text(string query, string title)
    {
        Assert.False(RoomSearch.Parse(query).Fits(title, ""));
    }

    [Fact]
    public void Every_word_must_be_in_the_title_or_the_host()
    {
        RoomSearch s = RoomSearch.Parse("a10 moonfox");
        Assert.Equal(new[] { "a10", "moonfox" }, s.Terms);
        Assert.True(s.Fits("A10 only", "Moonfox"));
        Assert.True(s.Fits("A10 Moonfox room", "someone"));
        Assert.False(s.Fits("A10 only", "Ironside"));
        Assert.False(s.Fits("chill", "Moonfox"));
    }

    [Fact]
    public void Host_name_is_searched()
    {
        Assert.True(RoomSearch.Parse("moon").Fits("Chill run", "Moonfox"));
        Assert.True(RoomSearch.Parse("문여우").Fits("", "문여우123"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("    ")]
    [InlineData("​‮")] // only format characters (zero width, bidi override)
    public void Blank_is_no_search(string? query)
    {
        RoomSearch s = RoomSearch.Parse(query);
        Assert.True(s.IsEmpty);
        Assert.True(s.Fits("anything", "anyone"));
        Assert.Equal("", s.Text);
    }

    [Fact]
    public void The_query_is_cleaned_and_capped()
    {
        RoomSearch s = RoomSearch.Parse("a‮b\u0000c " + new string('x', 100));
        Assert.StartsWith("abc ", s.Text);
        Assert.Equal(RoomSearch.MaxChars, TextSanitizer.TextLength(s.Text));
    }

    [Fact]
    public void Same_word_twice_counts_once()
    {
        Assert.Single(RoomSearch.Parse("A10 a10 Ａ10").Terms);
    }

    [Fact]
    public void Fold_leaves_null_and_empty_alone()
    {
        Assert.Equal("", RoomSearch.Fold(""));
        Assert.Equal("", RoomSearch.Fold(null!));
    }

    // ───────────── filter ─────────────

    [Fact]
    public void Active_count_is_one_per_kind_and_match_mods_alone_is_none()
    {
        Assert.Equal(0, RoomFilter.None.ActiveCount);
        Assert.True(new RoomFilter { Conditions = new MatchConditions { IncludeModSync = true } }.IsNone);
        var f = new RoomFilter
        {
            Conditions = new MatchConditions
            {
                Modes = new[] { RoomGameMode.Standard, RoomGameMode.Daily },
                MinAscension = 5,
                CharacterRule = CharacterCondition.NoRule,
                Languages = new[] { "kor", "eng" },
            },
            JoinableOnly = true,
            FreeSeatOnly = true,
        };
        Assert.Equal(6, f.ActiveCount);
        Assert.Equal(1, new RoomFilter { Conditions = new MatchConditions { MaxAscension = 3 } }.ActiveCount);
    }

    [Fact]
    public void Joinable_only_keeps_check_rows_and_with_match_mods_the_sync_rows_with_a_seat()
    {
        var f = new RoomFilter { JoinableOnly = true };
        Assert.True(RoomFilters.Fits(Entry(Room(1)), f));
        Assert.False(RoomFilters.Fits(Entry(Room(2), JoinVerdict.Full), f));
        Assert.False(RoomFilters.Fits(Entry(Room(3), JoinVerdict.NeedsModSync), f));
        Assert.False(RoomFilters.Fits(Entry(Room(4), JoinVerdict.AscensionLocked), f));
        Assert.False(RoomFilters.Fits(Entry(Room(5, lounge: false), JoinVerdict.NoLoungeInfo), f));

        var sync = f with { Conditions = new MatchConditions { IncludeModSync = true } };
        Assert.True(RoomFilters.Fits(Entry(Room(3), JoinVerdict.NeedsModSync), sync));
        Assert.False(RoomFilters.Fits(Entry(Room(6, members: 4), JoinVerdict.NeedsModSync), sync));
        Assert.False(RoomFilters.Fits(Entry(Room(7), JoinVerdict.ModsIncompatible), sync));
    }

    [Fact]
    public void Match_mods_without_joinable_only_changes_nothing()
    {
        var f = new RoomFilter { Conditions = new MatchConditions { IncludeModSync = true } };
        Assert.True(RoomFilters.Fits(Entry(Room(1), JoinVerdict.ModsIncompatible), f));
        Assert.True(RoomFilters.Fits(Entry(Room(2, lounge: false), JoinVerdict.NoLoungeInfo), f));
    }

    [Fact]
    public void Free_seat_only()
    {
        var f = new RoomFilter { FreeSeatOnly = true };
        Assert.True(RoomFilters.Fits(Entry(Room(1, members: 3)), f));
        Assert.False(RoomFilters.Fits(Entry(Room(2, members: 4), JoinVerdict.Full), f));
        Assert.False(RoomFilters.Fits(Entry(Room(3, members: 2, max: 2), JoinVerdict.ModsIncompatible), f));
    }

    [Fact]
    public void Conditions_are_quick_joins()
    {
        var f = new RoomFilter
        {
            Conditions = new MatchConditions { Modes = new[] { RoomGameMode.Daily }, MinAscension = 5, Languages = new[] { "kor" } },
        };
        Assert.True(RoomFilters.Fits(Entry(Room(1, mode: RoomGameMode.Daily, asc: 7, lang: "kor"), JoinVerdict.AscensionLocked), f)); // ✖ is still shown
        Assert.False(RoomFilters.Fits(Entry(Room(2, mode: RoomGameMode.Standard, asc: 7, lang: "kor")), f));
        Assert.False(RoomFilters.Fits(Entry(Room(3, mode: RoomGameMode.Daily, asc: 4, lang: "kor")), f));
        Assert.False(RoomFilters.Fits(Entry(Room(4, mode: RoomGameMode.Daily, asc: 7, lang: "eng")), f));
        Assert.False(RoomFilters.Fits(Entry(Room(5, mode: RoomGameMode.Daily, asc: 7)), f)); // no host language published
    }

    [Fact]
    public void A_room_without_lounge_data_fits_only_conditions_that_narrow_nothing()
    {
        RoomEntry friend = Entry(Room(1, lounge: false), JoinVerdict.NoLoungeInfo);
        Assert.True(RoomFilters.Fits(friend, RoomFilter.None));
        // Its mode and ascension are only defaults (Standard, 0): nothing says it is a Standard A0 room.
        Assert.False(RoomFilters.Fits(friend, new RoomFilter { Conditions = new MatchConditions { Modes = new[] { RoomGameMode.Standard } } }));
        Assert.False(RoomFilters.Fits(friend, new RoomFilter { Conditions = new MatchConditions { MaxAscension = 3 } }));
        Assert.False(RoomFilters.Fits(friend, new RoomFilter { Conditions = new MatchConditions { CharacterRule = CharacterCondition.NoRule } }));
    }

    [Fact]
    public void My_own_room_always_shows()
    {
        RoomEntry mine = Entry(Room(1, "zzz", members: 4, mode: RoomGameMode.Custom), JoinVerdict.Mine);
        var f = new RoomFilter { JoinableOnly = true, FreeSeatOnly = true, Conditions = new MatchConditions { Modes = new[] { RoomGameMode.Daily } } };
        Assert.True(RoomFilters.Fits(mine, f));
        Assert.True(RoomFilters.Fits(mine, RoomSearch.Parse("nothing like it")));
    }

    [Fact]
    public void Normalize_uses_the_whole_ascension_range()
    {
        // Quick Join stops at this player's unlock; the list's filter may look above it.
        var f = RoomFilters.Normalize(new RoomFilter { Conditions = new MatchConditions { MinAscension = 8, MaxAscension = 15 } });
        Assert.Equal(8, f.Conditions.MinAscension);
        Assert.Null(f.Conditions.MaxAscension); // 10 = no upper bound
        Assert.Same(RoomFilter.None, RoomFilters.Normalize(null));
        var odd = RoomFilters.Normalize(new RoomFilter { Conditions = new MatchConditions { Languages = new[] { "xxx", "kor" }, CharacterRule = (CharacterCondition)99 } });
        Assert.Equal(new[] { "kor" }, odd.Conditions.Languages);
        Assert.Equal(CharacterCondition.Any, odd.Conditions.CharacterRule);
    }

    [Fact]
    public void Filters_compare_by_value()
    {
        var a = new RoomFilter { JoinableOnly = true, Conditions = new MatchConditions { Modes = new[] { RoomGameMode.Daily } } };
        var b = new RoomFilter { JoinableOnly = true, Conditions = new MatchConditions { Modes = new[] { RoomGameMode.Daily } } };
        Assert.Equal(a, b);
        Assert.NotEqual(a, b with { FreeSeatOnly = true });
    }

    // ───────────── apply ─────────────

    [Fact]
    public void Apply_keeps_the_order_and_counts()
    {
        var rows = new[]
        {
            Entry(Room(1, "A10 only", "Ironside", asc: 10)),
            Entry(Room(2, "chill", "Moonfox", asc: 2), JoinVerdict.Full),
            Entry(Room(3, "A10 daily", "Moonfox", asc: 10, members: 4), JoinVerdict.Full),
            Entry(Room(4, "newbies", "Ash", asc: 0)),
        };
        FilteredRooms all = RoomFilters.Apply(rows, RoomSearch.None, RoomFilter.None);
        Assert.Same(rows, all.Rows);
        Assert.Equal(0, all.Hidden);

        FilteredRooms a10 = RoomFilters.Apply(rows, RoomSearch.Parse("a10"), RoomFilter.None);
        Assert.Equal(new ulong[] { 1, 3 }, a10.Rows.Select(e => e.Room.LobbyId));
        Assert.Equal(4, a10.Total);
        Assert.Equal(2, a10.Hidden);

        FilteredRooms both = RoomFilters.Apply(rows, RoomSearch.Parse("moonfox"), new RoomFilter { FreeSeatOnly = true });
        Assert.Equal(new ulong[] { 2 }, both.Rows.Select(e => e.Room.LobbyId));

        FilteredRooms none = RoomFilters.Apply(rows, RoomSearch.Parse("nobody"), RoomFilter.None);
        Assert.Empty(none.Rows);
        Assert.Equal(4, none.Total);
    }

    [Fact]
    public void Apply_uses_the_host_name_the_row_shows()
    {
        var rows = new[] { Entry(Room(1, "", "", lounge: false), JoinVerdict.NoLoungeInfo) };
        Func<RoomInfo, string> steamName = _ => "Friendly Fox";
        Assert.Single(RoomFilters.Apply(rows, RoomSearch.Parse("fox"), RoomFilter.None, steamName).Rows);
        Assert.Empty(RoomFilters.Apply(rows, RoomSearch.Parse("fox"), RoomFilter.None).Rows);
    }
}
