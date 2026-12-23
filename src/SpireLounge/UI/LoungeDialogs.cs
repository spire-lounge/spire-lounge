using System;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using SpireLounge.Localization;

namespace SpireLounge.UI;

/// <summary>
/// Yes/no questions in the game's own popup (<c>NGenericPopup</c>, the one the game uses for "quit and join?").
/// The popup takes localization keys, so our already-formatted text goes through the passthrough key
/// <c>SPIRE_LOUNGE.TEXT</c> = "{text}". The body is rich text: escape anything that isn't ours.
/// </summary>
internal static class LoungeDialogs
{
    /// <summary>
    /// True when the player chose <paramref name="yes"/>, false for "no". Null when the question could not be shown — no
    /// popup layer, or another popup is open (the game drops the second one, and its answer would never come).
    /// </summary>
    public static async Task<bool?> ConfirmAsync(string title, string body, string yes, string? no)
    {
        try
        {
            if (NModalContainer.Instance is not { OpenModal: null } modals || NGenericPopup.Create() is not { } popup) return null;
            modals.Add(popup);
            return await popup.WaitForConfirmation(Text(body), Text(title), no == null ? null : Text(no), Text(yes));
        }
        catch (Exception e)
        {
            LoungeLog.Warn("could not show a question: " + e.Message);
            return null;
        }
    }

    public static bool PopupOpen => NModalContainer.Instance?.OpenModal != null;

    /// <summary><see cref="ConfirmAsync"/>, but waits for other popups for as long as they stay. Null only when there is no way to ask.</summary>
    public static async Task<bool?> AskWhenFreeAsync(string title, string body, string yes, string no)
    {
        for (int i = 0; i < 10; i++)
        {
            while (PopupOpen) await Task.Delay(250);
            if (await ConfirmAsync(title, body, yes, no) is { } answer) return answer;
            await Task.Delay(500);
        }
        return null;
    }

    /// <summary>
    /// A question about one room (#155): its title on the first line, the question under it. <paramref name="title"/> is
    /// plain text from another player.
    /// </summary>
    public static Task<bool?> AskAboutRoomAsync(string title, string question, string yes, string no) =>
        ConfirmAsync(LoungeText.Get("title"), LoungeText.EscapeBbcode(title) + "\n" + question, yes, no);

    private static LocString Text(string text)
    {
        var s = new LocString(LoungeText.GameTable, LoungeText.KeyPrefix + ".TEXT");
        s.Add("text", text);
        return s;
    }
}
