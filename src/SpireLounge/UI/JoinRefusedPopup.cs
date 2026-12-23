using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using SpireLounge.Core;
using SpireLounge.Localization;

namespace SpireLounge.UI;

/// <summary>
/// The joining player's popup when the host turned them away because the host blocked them (#72,
/// <see cref="BlockGate"/>): a neutral "Can't join / You can't join this room right now." in the player's language —
/// it doesn't say why, and it isn't the "sent away" text of #65. The host closes the connection with the game's
/// mod-mismatch reason and an English sentence (what an older Lounge shows). Patch #13 asks this after the ascension popup.
/// </summary>
internal static class JoinRefusedPopup
{
    /// <summary>The Lounge's popup for <paramref name="info"/>, or null when it isn't this turn-away.</summary>
    public static NErrorPopup? Create(NetErrorInfo info)
    {
        if (info.SelfInitiated || info.GetReason() != NetError.ModMismatch) return null;
        if (!BlockGate.IsRejectText(info.GetErrorString())) return null;
        LoungeLog.Info("the host turned this player away (the room isn't open to them)");
        return NErrorPopup.Create(LoungeText.Get("BLOCK.refusedTitle"), LoungeText.Get("BLOCK.refused"), false);
    }
}
