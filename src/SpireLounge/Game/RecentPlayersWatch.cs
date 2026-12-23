using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Runs;
using SpireLounge.Host;
using Steamworks;

namespace SpireLounge.Game;

/// <summary>
/// Records who this player plays runs with (#27). <c>RunManager.RunStarted</c> fires on every machine when a
/// multiplayer run starts or a saved one continues (<c>RunManager.Launch</c>, from <c>NGame.StartRun</c> and
/// <c>NGame.LoadRun</c>), host and players alike, so no patch is needed. Each other player in the run:
/// <list type="bullet">
/// <item>goes to the Lounge's recent players (<see cref="RecentPlayerStore"/>), and</item>
/// <item>is marked "played with" on Steam (<c>SteamFriends.SetPlayedWith</c>): the Steam overlay's "Recent Players".</item>
/// </list>
/// Any room, Lounge or not: a run is a run. Single-player runs are skipped.
/// </summary>
internal static class RecentPlayersWatch
{
    private static bool _attached;

    public static void Attach()
    {
        if (_attached) return;
        RunManager.Instance.RunStarted += OnRunStarted;
        RunManager.Instance.RunStarted += AscensionAllow.OnRunStarted; // #58: the ascension the run really started at
        _attached = true;
    }

    private static void OnRunStarted(RunState state)
    {
        try
        {
            INetGameService? net = RunManager.Instance.NetService;
            if (net == null || net.Type is not (NetGameType.Host or NetGameType.Client) || net.Platform != PlatformType.Steam) return;
            ulong me = net.NetId;
            List<ulong> others = state.Players.Select(p => p.NetId)
                .Where(id => id != 0 && id != me && new CSteamID(id).BIndividualAccount())
                .Distinct().ToList();
            if (others.Count == 0) return;

            foreach (ulong id in others) SteamFriends.SetPlayedWith(new CSteamID(id));
            RecentPlayerStore.Record(others, me, SteamUtils.GetServerRealTime());
            // #77: what they show (language, country) for the "Recent Players" list, read while they are still in the lobby.
            if (PlayerLanguages.SteamLobby(net) is { } lobby)
            {
                PeopleTagStore.Remember(others.Select(id => PlayerLanguages.Tag(lobby, id)).ToList());
            }
            LoungeLog.Info($"recent players: run with {string.Join(", ", others)} ({net.Type}); {RecentPlayerStore.Current.Count} recorded");
        }
        catch (Exception e)
        {
            LoungeLog.Error("recent players: could not record the run: " + e);
        }
    }
}
