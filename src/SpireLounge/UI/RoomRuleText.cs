using System.Collections.Generic;
using System.Linq;
using SpireLounge.Core;
using SpireLounge.Game;
using SpireLounge.Localization;

namespace SpireLounge.UI;

/// <summary>
/// A room's character rule in words, for a player looking at the room before joining (#31): the list's small tag,
/// the detail's "Host's rule" line, and why the rule keeps them out. Character names are the game's own.
/// </summary>
internal static class RoomRuleText
{
    /// <summary>The list row's tag ("Silent only  ·  No duplicates", "Host's rule"); null when the room has no rule.</summary>
    public static string? Tag(RuleJoinCheck? check)
    {
        if (check is not { HasRule: true }) return null;
        if (check.Rule == null) return LoungeText.Get("RULE.tag.unknown");
        return CharacterRuleSection.Summary(check.Rule) ?? LoungeText.Get("RULE.tag.unknown");
    }

    /// <summary>
    /// The detail's line: "Host's rule: seat 1 Ironclad · seat 2 Silent · other seats free · No duplicates", and for
    /// fixed seats which seat this player would likely take. Null when the room has no rule.
    /// </summary>
    public static string? Detail(RuleJoinCheck? check)
    {
        if (check is not { HasRule: true }) return null;
        if (check.Rule is not { IsFree: false } rule) return LoungeText.Get("RULE.detail.unknown");

        var parts = new List<string>();
        switch (rule.Kind)
        {
            case CharacterRuleKind.Single when rule.Character == LobbyCharacters.RandomId:
                parts.Add(LoungeText.Get("RULE.allRandom")); // #131: each their own
                break;
            case CharacterRuleKind.Single:
                parts.Add(LoungeText.Format("RULE.single", ("name", Name(rule.Character!))));
                break;
            case CharacterRuleKind.Seats:
                for (int i = 0; i < rule.Seats.Count; i++)
                {
                    if (rule.Seats[i] is { } c) parts.Add(LoungeText.Format("RULE.seat", ("n", i + 1), ("name", Name(c))));
                }
                if (rule.Seats.Count < CharacterRules.MaxSeats || rule.Seats.Any(s => s == null)) parts.Add(LoungeText.Get("RULE.seatsRest"));
                break;
            case CharacterRuleKind.Banned:
                parts.Add(LoungeText.Format("RULE.banned", ("names", string.Join(", ", rule.Banned.Select(Name)))));
                break;
        }
        if (rule.Unique) parts.Add(LoungeText.Get("HOST.char.unique"));
        string line = LoungeText.Format("RULE.detail", ("rule", string.Join("  ·  ", parts)));

        if (rule.Kind == CharacterRuleKind.Seats && !check.Blocks)
        {
            string seatChar = CharacterRules.FixedFor(rule, check.Seat) is { } f ? Name(f) : LoungeText.Get("HOST.char.seatFree");
            line += "\n" + LoungeText.Format("RULE.mySeat", ("n", check.Seat + 1), ("name", seatChar));
        }
        return line;
    }

    /// <summary>Why the rule keeps this player out, with a note when it depends on the seat. Empty when it doesn't.</summary>
    public static string Block(RuleJoinCheck? check)
    {
        if (check is not { Blocks: true }) return "";
        string names = string.Join(", ", check.Characters.Select(Name));
        string first = check.Characters.Count > 0 ? Name(check.Characters[0]) : "";
        int seat = check.Seat + 1;
        return check.Block switch
        {
            RuleBlock.Single => LoungeText.Format("RULE.block.single", ("name", first)),
            RuleBlock.Seat => LoungeText.Format("RULE.block.seat", ("n", seat), ("name", first)) + "\n" + LoungeText.Get("RULE.block.seatHint"),
            RuleBlock.SeatRandom => LoungeText.Format("RULE.block.seatRandom", ("n", seat)) + "\n" + LoungeText.Get("RULE.block.seatHint"),
            RuleBlock.Allowed => LoungeText.Format("RULE.block.allowed", ("names", names)),
            RuleBlock.Taken => LoungeText.Get("RULE.block.taken"),
            _ => "",
        };
    }

    // Every name here sits inside a phrase ("everyone plays the Ironclad", "Only the Ironclad · not unlocked": #48, #90).
    private static string Name(string id) => CharacterRuleSection.NameInText(id);
}
