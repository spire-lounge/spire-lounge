using System;
using System.Text.Json;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#205: [Host a Room] starts like the last room opened from it.</summary>
public class LastRoomTests
{
    private const string Random = "RANDOM_CHARACTER";
    private static readonly CharacterCatalog Catalog = new(new[] { "IRONCLAD", "SILENT", "REGENT", "NECROBINDER", "DEFECT" }, Random, true);

    private static readonly CharacterRule Seats = new() { Kind = CharacterRuleKind.Seats, Seats = new[] { "IRONCLAD", null, Random, null }, Unique = true };

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    // ───────────── the settings file ─────────────

    public static TheoryData<LastRoom> Rooms() => new()
    {
        LastRoom.Default,
        new LastRoom(RoomVisibility.FriendsOnly, Seats, true, false, true),
        new LastRoom(RoomVisibility.CodeOnly, new CharacterRule { Kind = CharacterRuleKind.Single, Character = "SILENT" }, false, true, true),
        new LastRoom(RoomVisibility.Lounge, new CharacterRule { Kind = CharacterRuleKind.Single, Character = Random, Unique = true }, true, true, false),
        new LastRoom(RoomVisibility.Lounge, new CharacterRule { Kind = CharacterRuleKind.Banned, Banned = new[] { "SILENT", "REGENT" } }, false, false, false),
        new LastRoom(RoomVisibility.FriendsOnly, new CharacterRule { Unique = true }, false, true, true),
    };

    [Theory]
    [MemberData(nameof(Rooms))]
    public void ReadsBackWhatItWrote_AndNothingIsLostOnTheWayToTheScreen(LastRoom room)
    {
        // Through text, as in the settings file.
        LastRoom? read = LastRooms.Read(Json(LastRooms.Write(room).GetRawText()));
        Assert.Equal(room, read);
        Assert.Equal(room, LastRooms.Usable(read!, Catalog, ascensionTop: 10));
    }

    [Fact]
    public void WritesNames_AndNothingAboutPeopleOrTheCode()
    {
        var setup = new RoomSetup(RoomVisibility.CodeOnly, "My room", Seats, Code: "K7Q2MX", Ascension: 7, Kicked: new ulong[] { 76561190000000001 }, Remember: true);
        string json = LastRooms.Write(LastRooms.Of(setup)).GetRawText();
        Assert.Contains("\"CodeOnly\"", json);
        Assert.Contains("\"Seats\"", json);
        Assert.DoesNotContain("K7Q2MX", json);
        Assert.DoesNotContain("76561190000000001", json);
        Assert.DoesNotContain("My room", json); // the settings' LastTitle has it
    }

    /// <summary>The settings file's shape: a file from before #205 has no such value; a bad one costs only itself.</summary>
    private sealed class Settings
    {
        public string? LastTitle { get; set; }
        public JsonElement? LastRoom { get; set; }
    }

    [Theory]
    [InlineData("{\"LastTitle\":\"a\"}")]
    [InlineData("{\"LastTitle\":\"a\",\"LastRoom\":null}")]
    [InlineData("{\"LastTitle\":\"a\",\"LastRoom\":\"text\"}")]
    [InlineData("{\"LastTitle\":\"a\",\"LastRoom\":[1,2]}")]
    [InlineData("{\"LastTitle\":\"a\",\"LastRoom\":{}}")]
    [InlineData("{\"LastTitle\":\"a\",\"LastRoom\":{\"RoomChat\":true}}")]
    [InlineData("{\"LastTitle\":\"a\",\"LastRoom\":{\"Visibility\":\"Everyone\"}}")]
    [InlineData("{\"LastTitle\":\"a\",\"LastRoom\":{\"Visibility\":7}}")]
    [InlineData("{\"LastTitle\":\"a\",\"LastRoom\":{\"Visibility\":null}}")]
    [InlineData("{\"LastTitle\":\"a\",\"LastRoom\":{\"Visibility\":\"Lounge\",\"RoomChat\":\"yes\"}}")]
    public void OldOrBadFile_RemembersNoRoom_AndKeepsTheOtherSettings(string file)
    {
        Settings s = JsonSerializer.Deserialize<Settings>(file)!;
        Assert.Equal("a", s.LastTitle);
        Assert.Null(LastRooms.Read(s.LastRoom));
    }

    [Fact]
    public void MissingValues_AreTheDefaultRooms_AndUnknownOnesAreIgnored()
    {
        LastRoom? r = LastRooms.Read(Json("{\"Visibility\":\"FriendsOnly\",\"FromANewerLounge\":{\"x\":1}}"));
        Assert.Equal(LastRoom.Default with { Visibility = RoomVisibility.FriendsOnly }, r);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"text\"")]
    [InlineData("{\"Kind\":\"SomethingNew\",\"Character\":\"SILENT\"}")]
    [InlineData("{\"Kind\":42}")]
    [InlineData("{\"Kind\":\"Seats\",\"Seats\":\"IRONCLAD\"}")]
    [InlineData("{\"Kind\":\"Seats\",\"Seats\":[\"A\",\"B\",\"C\",\"D\",\"E\"]}")]
    public void RuleThisBuildCantRead_IsNoRule_TheRestStays(string rule)
    {
        LastRoom? r = LastRooms.Read(Json($"{{\"Visibility\":\"CodeOnly\",\"Rule\":{rule},\"AllowLowerUnlock\":true,\"RandomMatch\":false,\"RoomChat\":true}}"));
        Assert.Equal(new LastRoom(RoomVisibility.CodeOnly, CharacterRule.Free, true, false, true), r);
    }

    [Theory]
    [InlineData("{\"Kind\":\"Seats\",\"Seats\":null}")]
    [InlineData("{\"Kind\":\"Banned\",\"Banned\":[null,null]}")]
    [InlineData("{\"Kind\":\"Single\"}")]
    public void RuleThatSaysNothing_IsNoRule(string rule)
    {
        LastRoom r = LastRooms.Read(Json($"{{\"Visibility\":\"Lounge\",\"Rule\":{rule}}}"))!;
        Assert.True(LastRooms.UsableRule(r.Rule, Catalog).IsFree);
    }

    // ───────────── what this game can use ─────────────

    [Fact]
    public void OneCharacterThatIsGone_IsNoRule()
    {
        var rule = new CharacterRule { Kind = CharacterRuleKind.Single, Character = "MODDED" };
        Assert.Equal(CharacterRule.Free, LastRooms.UsableRule(rule, Catalog));
    }

    [Fact]
    public void OneFixedSeatThatIsGone_DropsTheWholeRule_NoDuplicatesToo()
    {
        var rule = new CharacterRule { Kind = CharacterRuleKind.Seats, Seats = new[] { "IRONCLAD", "MODDED", null, null }, Unique = true };
        Assert.Equal(CharacterRule.Free, LastRooms.UsableRule(rule, Catalog));
    }

    [Fact]
    public void BannedCharactersThatAreGone_LeaveTheOthersBanned()
    {
        var rule = new CharacterRule { Kind = CharacterRuleKind.Banned, Banned = new[] { "MODDED", "SILENT" }, Unique = true };
        Assert.Equal(new CharacterRule { Kind = CharacterRuleKind.Banned, Banned = new[] { "SILENT" }, Unique = true }, LastRooms.UsableRule(rule, Catalog));

        var onlyGone = new CharacterRule { Kind = CharacterRuleKind.Banned, Banned = new[] { "MODDED" }, Unique = true };
        Assert.Equal(new CharacterRule { Unique = true }, LastRooms.UsableRule(onlyGone, Catalog)); // nobody could pick it anyway
    }

    [Fact]
    public void BanThatWouldLeaveNobody_IsNoRule()
    {
        // Everyone but a mod's character was banned, and the mod is gone.
        var rule = new CharacterRule { Kind = CharacterRuleKind.Banned, Banned = Catalog.All, Unique = true };
        Assert.Equal(CharacterRule.Free, LastRooms.UsableRule(rule, Catalog));
    }

    [Fact]
    public void ReadingDoesNotFitTheRule_SoItComesBackWithTheMod()
    {
        var room = LastRoom.Default with { Rule = new CharacterRule { Kind = CharacterRuleKind.Single, Character = "MODDED" } };
        LastRoom read = LastRooms.Read(LastRooms.Write(room))!;
        Assert.Equal("MODDED", read.Rule.Character);
        var withMod = Catalog with { All = new[] { "IRONCLAD", "MODDED" } };
        Assert.Equal(room.Rule, LastRooms.Usable(read, withMod, 10).Rule);
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(1, true)]
    [InlineData(0, false)] // the tickbox is hidden: nothing may be on that isn't on screen
    public void LowerUnlocks_OnlyWhileThereIsAnAscensionToKeep(int top, bool expected)
    {
        Assert.Equal(expected, LastRooms.Usable(LastRoom.Default with { AllowLowerUnlock = true }, Catalog, top).AllowLowerUnlock);
    }

    // ───────────── which rooms ─────────────

    [Fact]
    public void OnlyRoomsFromHostARoomAreRemembered()
    {
        var setup = new RoomSetup(RoomVisibility.Lounge, "");
        Assert.False(LastRooms.Remembers(null, RoomStage.Lobby)); // the game's own menu
        Assert.False(LastRooms.Remembers(setup, RoomStage.Lobby)); // quick-join conditions
        Assert.True(LastRooms.Remembers(setup with { Remember = true }, RoomStage.Lobby));
        Assert.False(LastRooms.Remembers(setup with { Remember = true }, RoomStage.Loaded)); // continuing a saved run
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReopenedRoom_StaysTheRememberedOne_OrNot(bool remember)
    {
        var note = new RoomReopen(RoomGameMode.Standard, RoomVisibility.CodeOnly, "a", "K7Q2MX", Remember: remember);
        RoomReopen read = RoomReopens.Parse(RoomReopens.Serialize(note))!;
        Assert.Equal(remember, LastRooms.Remembers(RoomSetups.FromReopen(read), RoomStage.Lobby));
    }

    [Fact]
    public void ReopenNoteOfAnOlderLounge_IsNotRemembered()
    {
        RoomReopen read = RoomReopens.Parse("{\"Mode\":\"Standard\",\"Visibility\":\"Lounge\",\"Title\":\"a\"}")!;
        Assert.False(RoomSetups.FromReopen(read).Remember);
    }

    [Fact]
    public void DefaultRoom_IsAsAFirstRoomStarts()
    {
        Assert.Equal(new LastRoom(RoomVisibility.Lounge, CharacterRule.Free, false, true, false), LastRoom.Default);
        Assert.Equal(LastRoom.Default, LastRooms.Of(new RoomSetup(RoomVisibility.Lounge, "")));
    }
}
