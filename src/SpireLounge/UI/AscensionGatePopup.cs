using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using SpireLounge.Core;
using SpireLounge.Game;
using SpireLounge.Localization;

namespace SpireLounge.UI;

/// <summary>
/// The joining player's popup when a Lounge host turned them away for their ascension unlock (#70,
/// <see cref="AscensionGate"/>): "This room plays Ascension 10. Unlock Ascension 10 in multiplayer to join." in the
/// player's language, instead of the game's "Mod mismatch! 1107 - …" (the host closes the connection with the game's
/// mod-mismatch reason and an English sentence, which is what an older Lounge shows). Patch #13 asks this first.
/// </summary>
internal static class AscensionGatePopup
{
    /// <summary>The Lounge's popup for <paramref name="info"/>, or null when it isn't an ascension turn-away.</summary>
    public static NErrorPopup? Create(NetErrorInfo info)
    {
        if (info.SelfInitiated || info.GetReason() != NetError.ModMismatch) return null;
        if (AscensionGate.ReadRejectText(info.GetErrorString()) is not int room) return null;
        int? mine = GameFacts.MaxMultiplayerAscension();
        LoungeLog.Info($"the host turned this player away: the room plays ascension {room}, my multiplayer unlock is {mine?.ToString() ?? "unknown"}");
        string body = LoungeText.Format("ASCGATE.popup", ("n", room), ("mine", mine ?? 0));
        return NErrorPopup.Create(LoungeText.Get("ASCGATE.title"), body, false);
    }
}
