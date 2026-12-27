using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using SpireLounge.Core;
using SpireLounge.Game;
using SpireLounge.Host;
using SpireLounge.Steam;
using SpireLounge.UI;

namespace SpireLounge.Wait;

/// <summary>
/// The wait for a room that is going on (#199), if any: at most one, in memory only. The rules are
/// <see cref="RoomWait"/>'s; this gives it the clock, Steam's room list and the game's state, and keeps the notice on
/// screen for its time. <see cref="WaitView"/> draws it and calls <see cref="Tick"/> from its timer, which only runs
/// while a wait does. Main thread only.
/// </summary>
internal static class WaitSession
{
    /// <summary>How long a notice stays: long enough to press [Join] in a menu, short in a run, where it can't be pressed.</summary>
    public const double MenuNoticeSeconds = 20, RunNoticeSeconds = 10;

    private static readonly Random Dice = new();
    private static RoomWait? _wait;
    private static double _noticeUntil;

    /// <summary>The wait started, ended, or has something new to show.</summary>
    public static event Action? Changed;

    /// <summary>A room opened: once per notice, for the sound.</summary>
    public static event Action<WaitNotice>? Noticed;

    /// <summary>What the player waits for; null when they don't.</summary>
    public static WaitRequest? Request => _wait?.Request;

    /// <summary>The rooms that fit now, best first.</summary>
    public static IReadOnlyList<RoomEntry> Open => _wait?.Open ?? Array.Empty<RoomEntry>();

    /// <summary>The notice on screen now.</summary>
    public static WaitNotice? Notice { get; private set; }

    /// <summary>
    /// "1 more waiting", in the notice's place while no room is announced: how many people would be told of a room this
    /// player opens (<see cref="WaitCrowd"/>); 0 = not shown. It makes no sound: nothing opened yet.
    /// </summary>
    public static int MoreWaiting { get; private set; }

    /// <summary>For the autotest kit: how often that was shown.</summary>
    public static int MoreWaitingCount { get; private set; }

    /// <summary>For the autotest kit: notices since the game started, and why the last wait ended.</summary>
    public static int NoticeCount { get; private set; }

    public static WaitEnd LastEnd { get; private set; }

    private static double Now => Time.GetTicksMsec() / 1000.0;

    /// <summary>Starts waiting; a wait that was going on is replaced.</summary>
    public static void Start(WaitRequest request)
    {
        _wait = new RoomWait(request, Now, Dice.NextDouble());
        Notice = null;
        MoreWaiting = 0;
        LastEnd = WaitEnd.None;
        BlockListStore.Changed -= OnBlocksChanged;
        BlockListStore.Changed += OnBlocksChanged;
        LoungeLog.Info($"waiting for a room ({(request.FromList ? "any, from the empty list" : "quick join's conditions")})");
        WaitCrowd.WaitStarted();
        Raise();
    }

    public static void Stop(WaitEnd why = WaitEnd.Stopped)
    {
        if (_wait == null) return;
        _wait = null;
        Notice = null;
        MoreWaiting = 0;
        LastEnd = why;
        BlockListStore.Changed -= OnBlocksChanged;
        LoungeLog.Info($"waiting for a room ended: {why}");
        WaitCrowd.WaitEnded(why);
        Raise();
    }

    /// <summary>The notice's button was pressed or its time is over: it goes, the wait goes on until the player is in (the join can fail).</summary>
    public static void DismissNotice()
    {
        if (Notice == null && MoreWaiting == 0) return;
        Notice = null;
        MoreWaiting = 0;
        Raise();
    }

    /// <summary>Someone whom a room of this player's would interest waits too. The caller says when (<see cref="WaitPeopleNews"/>).</summary>
    public static void TellOfOthers(int count)
    {
        if (_wait == null || Notice != null || count <= 0) return;
        MoreWaiting = count;
        MoreWaitingCount++;
        _noticeUntil = Now + MenuNoticeSeconds;
        LoungeLog.Info($"waiting: {count} more would be told of a room opened here");
        Raise();
    }

    /// <summary>They came or went while it is shown: the number follows; nobody left = nothing to tell.</summary>
    public static void OthersChanged(int count)
    {
        if (MoreWaiting == 0 || MoreWaiting == count) return;
        MoreWaiting = Math.Max(0, count);
        Raise();
    }

    /// <summary>Another waiting player says they opened a room.</summary>
    public static void LookSoon(ulong who) => _wait?.LookSoon(who, Now, Dice.NextDouble());

    /// <inheritdoc cref="RoomWait.EarlyLooks"/>
    public static int EarlyLooks => _wait?.EarlyLooks ?? 0;

    public static void Tick()
    {
        if (_wait is not { } wait) return;
        WaitEnd end = wait.EndNow(Now, LobbyScreens.InMultiplayer());
        if (end != WaitEnd.None)
        {
            Stop(end);
            return;
        }
        if ((Notice != null || MoreWaiting > 0) && Now >= _noticeUntil) DismissNotice();
        WaitCrowd.Tick();
        if (wait.ShouldLook(Now)) LoungeTasks.Run(LookAsync(wait), "waiting for a room");
    }

    private static async Task LookAsync(RoomWait wait)
    {
        wait.LookStarted(Now);
        try
        {
            RoomListView view = await LoungeDirectory.FetchAsync(friendsOnly: false, forWait: true);
            if (ReferenceEquals(_wait, wait)) ListArrived(view.Rows); // else stopped or replaced meanwhile
        }
        catch (Exception e)
        {
            wait.LookFailed(Now, Dice.NextDouble());
            LoungeLog.Warn("waiting: the room list failed: " + e.Message);
        }
    }

    /// <summary>
    /// The Lounge's own list came: a look for the wait too. Whatever goes wrong with the wait stays here: the player sees
    /// the list.
    /// </summary>
    public static void ListShown(IReadOnlyList<RoomEntry> rows)
    {
        try
        {
            ListArrived(rows);
        }
        catch (Exception e)
        {
            _wait?.LookFailed(Now, Dice.NextDouble());
            LoungeLog.Warn("waiting: could not follow the Lounge's list: " + e);
        }
    }

    /// <summary>
    /// A room list came: the wait's own, or the Lounge's while it is open. The whole list, never one narrowed to
    /// friends' rooms (<see cref="RoomWait.ListArrived"/>).
    /// </summary>
    public static void ListArrived(IReadOnlyList<RoomEntry> rows)
    {
        if (_wait is not { } wait) return;
        (ulong, JoinVerdict)[] before = Marked(wait);
        // Someone may have been blocked while Steam was answering.
        List<RoomEntry> wanted = rows.Where(e => !IsBlocked(e)).ToList();
        WaitNotice? news = wait.ListArrived(wanted, Now, Dice.NextDouble(), NLoungeSubmenu.FailedRecently);
        if (LobbyScreens.InMultiplayer()) return; // the next tick ends the wait
        bool redraw = news != null;
        if (news != null)
        {
            Notice = news;
            MoreWaiting = 0;
            _noticeUntil = Now + (MegaCrit.Sts2.Core.Nodes.NGame.Instance?.CurrentRunNode != null ? RunNoticeSeconds : MenuNoticeSeconds);
            NoticeCount++;
            LoungeLog.Info($"waiting: lobby {news.Room.Room.LobbyId} opened{(news.More > 0 ? $" and {news.More} more" : "")}, {wait.Open.Count} fit now");
        }
        else if (Notice is { } shown)
        {
            Notice = wait.Current(shown);
            redraw = true; // with every list: its seats and its button follow the room
        }
        if (redraw || !before.SequenceEqual(Marked(wait))) Raise();
        if (news != null) Tell(news);
    }

    /// <summary>What the marker shows of the open rooms: how many, and whether one can be walked into.</summary>
    private static (ulong, JoinVerdict)[] Marked(RoomWait wait) => wait.Open.Select(e => (e.Room.LobbyId, e.Check.Verdict)).ToArray();

    private static bool IsBlocked(RoomEntry e) => BlockListStore.Current.IsBlocked(e.Room.HostSteamId);

    /// <summary>A blocked host's room leaves the marker and the notice at once, as it leaves the list.</summary>
    private static void OnBlocksChanged()
    {
        if (_wait is not { } wait || !wait.Drop(IsBlocked)) return;
        if (Notice is { } shown) Notice = wait.Current(shown);
        Raise();
    }

    private static void Raise()
    {
        try
        {
            Changed?.Invoke();
        }
        catch (Exception e)
        {
            LoungeLog.Error("waiting: could not show the change: " + e);
        }
    }

    private static void Tell(WaitNotice news)
    {
        try
        {
            Noticed?.Invoke(news);
        }
        catch (Exception e)
        {
            LoungeLog.Warn("waiting: the notice's sound failed: " + e.Message);
        }
    }
}
