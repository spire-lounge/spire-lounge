using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>
/// Out of the waiting lobby (#199): the others are told of my room before I leave, whichever of the two timers sees the new
/// room first, the wait's or the chat's, and Steam's two places hold.
/// </summary>
public class WaitExitTests
{
    private const ulong ChatRoom = 1, Waiting = 2, Ask = 3;

    private readonly LobbyPlaces _places = new();
    private readonly List<string> _log = new();
    private readonly List<(int Ms, TaskCompletionSource Over)> _delays = new();
    private readonly WaitExit _exit;
    private readonly List<Exception> _failures = new();
    private bool _hosting;
    private Action? _onSignal;

    public WaitExitTests()
    {
        _exit = new WaitExit(() => _hosting, lobby => { _log.Add("signal " + lobby); _onSignal?.Invoke(); }, Leave, ms =>
        {
            var over = new TaskCompletionSource();
            _delays.Add((ms, over));
            return over.Task;
        }, _failures.Add);
    }

    private void Leave(ulong lobby)
    {
        _log.Add("leave " + lobby);
        _places.Left(lobby);
    }

    private Task<ulong> Enter(ulong lobby, bool yields = false) => _places.EnterAsync(yields, () =>
    {
        _log.Add("enter " + lobby);
        Assert.InRange(_places.Held.Count, 0, 1); // never three at once
        return Task.FromResult(lobby);
    }, Leave);

    /// <summary>In the chat room and waiting; from now on a chat gets its place from the wait.</summary>
    private async Task BothPlacesTakenAsync()
    {
        await Enter(ChatRoom);
        await Enter(Waiting, yields: true);
        ulong still = Waiting;
        _places.MakePlace = () =>
        {
            ulong lobby = _log.Contains("ended") ? 0 : still;
            still = 0;
            return _exit.MakePlace(lobby);
        };
        _log.Clear();
    }

    /// <summary>The time <paramref name="ms"/> is over, and it is the one that is waited for.</summary>
    private void Pass(int ms)
    {
        (int last, TaskCompletionSource over) = _delays[^1];
        Assert.Equal(ms, last);
        Assert.False(over.Task.IsCompleted);
        over.SetResult();
    }

    [Fact]
    public async Task TheChatIsFirstToSeeMyRoom_TheOthersAreToldAllTheSame()
    {
        await BothPlacesTakenAsync();
        _hosting = true;
        Task<ulong> ask = Enter(Ask);
        Assert.Empty(_log); // the room gets its data
        Assert.Same(_exit.Done, _exit.LeaveSoon(0)); // the wait's timer comes: on the way out already

        Pass(WaitExit.SignalAfterMs);
        Assert.Equal(new[] { "signal 2" }, _log);
        Assert.False(ask.IsCompleted); // the line needs its second
        Pass(WaitExit.LeaveAfterMs);
        Assert.Equal(Ask, await ask);
        Assert.Equal(new[] { "signal 2", "leave 2", "enter 3" }, _log);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // the chat asks between the line and leaving
    public async Task TheWaitIsFirstToSeeMyRoom_TheChatDoesNotCutTheLineShort(bool afterTheLine)
    {
        await BothPlacesTakenAsync();
        _hosting = true;
        Task gone = _exit.LeaveSoon(Waiting);
        _log.Add("ended");
        if (afterTheLine) Pass(WaitExit.SignalAfterMs);
        Task<ulong> ask = Enter(Ask);
        if (!afterTheLine) Pass(WaitExit.SignalAfterMs);
        Assert.False(ask.IsCompleted);
        Pass(WaitExit.LeaveAfterMs);
        await gone;
        Assert.Equal(Ask, await ask);
        Assert.Equal(new[] { "ended", "signal 2", "leave 2", "enter 3" }, _log);
    }

    [Fact]
    public async Task AskingAHostWhileWaiting_GetsThePlaceAtOnce()
    {
        await BothPlacesTakenAsync();
        Assert.Equal(Ask, await Enter(Ask));
        Assert.Equal(new[] { "leave 2", "enter 3" }, _log);
        Assert.Empty(_delays);
    }

    [Fact]
    public async Task InSomeoneElsesRoom_AChatNeedNotWait()
    {
        await BothPlacesTakenAsync();
        Task gone = _exit.LeaveSoon(Waiting);
        _log.Add("ended");
        Assert.False(gone.IsCompleted);
        Assert.Equal(Ask, await Enter(Ask));
        await gone;
        Assert.Equal(new[] { "ended", "leave 2", "enter 3" }, _log);
    }

    [Fact]
    public async Task InSomeoneElsesRoom_NothingIsSaid()
    {
        Task gone = _exit.LeaveSoon(Waiting);
        Pass(WaitExit.SignalAfterMs);
        await gone;
        Assert.Equal(new[] { "leave 2" }, _log);
    }

    [Fact]
    public async Task ARoomSeenAMomentLater_IsStillTold()
    {
        Task gone = _exit.LeaveSoon(Waiting);
        _hosting = true;
        Pass(WaitExit.SignalAfterMs);
        Pass(WaitExit.LeaveAfterMs);
        await gone;
        Assert.Equal(new[] { "signal 2", "leave 2" }, _log);
    }

    [Fact]
    public async Task ALineThatFails_LeavesTheLobby_AndTheNextOneCanBeEntered()
    {
        await BothPlacesTakenAsync();
        _hosting = true;
        _onSignal = () => throw new InvalidOperationException();
        Task gone = _exit.LeaveSoon(Waiting);
        _log.Add("ended");
        Task<ulong> ask = Enter(Ask); // the room's own chat waits for the place all the while
        Pass(WaitExit.SignalAfterMs);
        await gone;
        Assert.Equal(Ask, await ask);
        Assert.Equal(new[] { "ended", "signal 2", "leave 2", "enter 3" }, _log);
        Assert.IsType<InvalidOperationException>(Assert.Single(_failures));

        // Later, out of that room and waiting again: what every way into a waiting lobby does first.
        _hosting = false;
        Leave(Ask);
        for (int again = 0; again < 2; again++) await _exit.MakePlace(0);
        Assert.Equal(Waiting, await Enter(Waiting, yields: true));
    }

    [Fact]
    public async Task WaitingAgain_TheOldLobbyIsLeftFirst()
    {
        Assert.True(_exit.MakePlace(0).IsCompleted); // nothing on its way out
        _hosting = true;
        _ = _exit.LeaveSoon(Waiting);
        _hosting = false; // the room was closed again at once
        await _exit.MakePlace(0);
        Assert.Equal(new[] { "leave 2" }, _log);
        Assert.Single(_delays);
    }
}
