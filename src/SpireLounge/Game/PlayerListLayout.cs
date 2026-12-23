using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;

namespace SpireLounge.Game;

/// <summary>
/// Puts the lobby's player list (top left: one line per player, the local player too) back in place after character
/// changes (#42, test-013 D5: the host's own line was gone after a rule change, only the other player's line left).
///
/// The likely cause is the game's own shake: <c>NRemoteLobbyPlayer.SetCharacter</c> remembers the line's position,
/// then for 0.4 s writes "remembered position + shake" every frame. The lines sit in a <c>FlowContainer</c> that
/// places them; a line that remembered a position from before the container placed it (just created, or placed again
/// meanwhile) ends the shake on top of another line and stays there until something makes the container place them
/// again. The character rule makes this common — several lines change in one frame, a pick and its correction follow
/// each other — and the base game can hit it too.
///
/// So once the changes have settled (shake over), the container places its lines again. A line that had to move is
/// logged, so a test can tell whether this was the cause.
/// </summary>
internal static class PlayerListLayout
{
    private const double AfterShakeSeconds = 0.6; // NRemoteLobbyPlayer's shake lasts 0.4 s

    private static readonly HashSet<ulong> Pending = new();

    /// <summary>From the <c>StartRunLobby.ChangeCharacter</c> patch, on every side.</summary>
    public static void OnCharacterChanged(StartRunLobby lobby)
    {
        if (lobby.LobbyListener is not Node screen || !GodotObject.IsInstanceValid(screen) || !screen.IsInsideTree()) return;
        ulong id = screen.GetInstanceId();
        if (!Pending.Add(id)) return; // one re-layout per burst of changes
        screen.GetTree().CreateTimer(AfterShakeSeconds).Connect(SceneTreeTimer.SignalName.Timeout, Callable.From(() =>
        {
            Pending.Remove(id);
            Relayout(screen);
        }));
    }

    private static void Relayout(Node screen)
    {
        try
        {
            if (!GodotObject.IsInstanceValid(screen) || !screen.IsInsideTree()) return;
            if (FindList(screen) is not { } list || list.GetNodeOrNull<Container>("Container") is not { } container) return;
            List<(NRemoteLobbyPlayer Line, Vector2 Before)> lines = container.GetChildren().OfType<NRemoteLobbyPlayer>().Select(l => (l, l.Position)).ToList();
            container.QueueSort();
            Callable.From(() => Report(lines)).CallDeferred(); // after the sort (queued earlier, runs first)
        }
        catch (Exception e)
        {
            LoungeLog.Warn("player list re-layout failed: " + e.Message);
        }
    }

    private static void Report(List<(NRemoteLobbyPlayer Line, Vector2 Before)> lines)
    {
        foreach ((NRemoteLobbyPlayer line, Vector2 before) in lines)
        {
            if (!GodotObject.IsInstanceValid(line) || line.Position.DistanceTo(before) < 1f) continue;
            LoungeLog.Info($"player list: line of player {line.PlayerId} was at {before}, put back at {line.Position}");
        }
    }

    private static NRemoteLobbyPlayerContainer? FindList(Node node)
    {
        foreach (Node child in node.GetChildren())
        {
            if (child is NRemoteLobbyPlayerContainer list) return list;
            if (FindList(child) is { } inner) return inner;
        }
        return null;
    }
}
