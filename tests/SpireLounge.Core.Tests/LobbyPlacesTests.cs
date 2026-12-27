using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>Steam's two places for invisible lobbies (#199): the chats first, the waiting lobby only where there is room.</summary>
public class LobbyPlacesTests
{
    private readonly LobbyPlaces _places = new();
    private readonly List<ulong> _left = new();

    private Task<ulong> Enter(ulong lobby, bool yields = false) => _places.EnterAsync(yields, () => Task.FromResult(lobby), Leave);

    private void Leave(ulong lobby)
    {
        _left.Add(lobby);
        _places.Left(lobby);
    }

    /// <summary>What the waiting lobby's owner does: out as soon as a chat needs the place.</summary>
    private void YieldWhenNeeded(ulong lobby) => _places.MakePlace = () =>
    {
        if (_places.Left(lobby)) _left.Add(lobby);
        return Task.CompletedTask;
    };

    [Fact]
    public async Task Two_lobbies_fit_and_leaving_one_frees_its_place()
    {
        Assert.Equal(1ul, await Enter(1));
        Assert.True(_places.HasPlace);
        Assert.Equal(2ul, await Enter(2, yields: true));
        Assert.False(_places.HasPlace);
        Assert.True(_places.Left(1));
        Assert.True(_places.HasPlace);
        Assert.False(_places.Left(1));
    }

    [Fact]
    public async Task The_one_that_yields_asks_Steam_for_nothing_without_a_free_place()
    {
        await Enter(1);
        await Enter(2);
        bool asked = false, needed = false;
        _places.MakePlace = () => { needed = true; return Task.CompletedTask; };
        Assert.Equal(0ul, await _places.EnterAsync(true, () => { asked = true; return Task.FromResult(3ul); }, Leave));
        Assert.False(asked);
        Assert.False(needed); // and pushes no chat out
        Assert.Equal(new ulong[] { 1, 2 }, _places.Held);
    }

    [Fact]
    public async Task A_chat_gets_the_place_of_the_one_that_yields()
    {
        await Enter(1);
        await Enter(2, yields: true);
        YieldWhenNeeded(2);
        Assert.Equal(3ul, await Enter(3));
        Assert.Equal(new ulong[] { 2 }, _left);
        Assert.Equal(new HashSet<ulong> { 1, 3 }, new HashSet<ulong>(_places.Held));
    }

    [Fact]
    public async Task A_chat_with_a_free_place_disturbs_nobody()
    {
        await Enter(2, yields: true);
        YieldWhenNeeded(2);
        Assert.Equal(1ul, await Enter(1));
        Assert.Empty(_left);
    }

    [Fact]
    public async Task A_chat_waits_for_the_yielding_one_on_its_way_which_is_left_first()
    {
        await Enter(1);
        var steam = new TaskCompletionSource<ulong>();
        Task<ulong> waiting = _places.EnterAsync(true, () => steam.Task, Leave);
        Assert.False(_places.HasPlace);

        var order = new List<string>();
        Task<ulong> chat = _places.EnterAsync(false, () =>
        {
            order.Add($"chat, {_left.Count} left");
            return Task.FromResult(3ul);
        }, Leave);
        Assert.False(chat.IsCompleted);
        Assert.Empty(order);

        steam.SetResult(2);
        Assert.Equal(0ul, await waiting);
        Assert.Equal(3ul, await chat);
        Assert.Equal(new[] { "chat, 1 left" }, order); // never three at once
        Assert.Equal(new ulong[] { 2 }, _left);
        Assert.DoesNotContain(2ul, _places.Held);
    }

    [Fact]
    public async Task A_chat_waits_until_the_place_is_made_and_nobody_takes_it_meanwhile()
    {
        await Enter(1);
        await Enter(2, yields: true);
        var word = new TaskCompletionSource(); // the yielding one still has something to say in there
        _places.MakePlace = async () =>
        {
            await word.Task;
            Leave(2);
        };
        Task<ulong> chat = Enter(3);
        Assert.False(chat.IsCompleted);
        Assert.Contains(2ul, _places.Held);

        _places.Left(1); // even with a place now: it is the waiting chat's
        Assert.False(_places.HasPlace);
        Assert.Equal(0ul, await Enter(4, yields: true));

        word.SetResult();
        Assert.Equal(3ul, await chat);
        Assert.Equal(new ulong[] { 3 }, _places.Held);
        Assert.True(_places.HasPlace);
    }

    [Fact]
    public async Task Two_yielding_ones_on_their_way_are_both_waited_for()
    {
        var first = new TaskCompletionSource<ulong>();
        var second = new TaskCompletionSource<ulong>();
        Task<ulong> stopped = _places.EnterAsync(true, () => first.Task, Leave); // a wait that was stopped …
        Task<ulong> again = _places.EnterAsync(true, () => second.Task, Leave);  // … and started again before Steam answered
        Task<ulong> chat = Enter(3);
        Assert.False(chat.IsCompleted);

        first.SetResult(1);
        Assert.Equal(0ul, await stopped);
        Assert.False(chat.IsCompleted); // the other one is still coming
        second.SetResult(2);
        Assert.Equal(0ul, await again);
        Assert.Equal(3ul, await chat);
        Assert.Equal(new ulong[] { 1, 2 }, _left);
        Assert.Equal(new ulong[] { 3 }, _places.Held);
    }

    [Fact]
    public async Task One_yielding_call_that_ends_leaves_the_other_ones_mark_alone()
    {
        var first = new TaskCompletionSource<ulong>();
        var second = new TaskCompletionSource<ulong>();
        Task<ulong> stopped = _places.EnterAsync(true, () => first.Task, Leave);
        Task<ulong> again = _places.EnterAsync(true, () => second.Task, Leave);
        first.SetResult(0); // refused, before any chat asks
        await stopped;
        await Enter(1);
        Task<ulong> chat = Enter(3);
        Assert.False(chat.IsCompleted);
        second.SetResult(2);
        Assert.Equal(0ul, await again);
        Assert.Equal(3ul, await chat);
        Assert.Equal(new ulong[] { 2 }, _left);
    }

    [Fact]
    public async Task Refused_or_failed_calls_give_the_place_back()
    {
        await Enter(1);
        Assert.Equal(0ul, await Enter(0));
        Assert.True(_places.HasPlace);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _places.EnterAsync(true, () => throw new InvalidOperationException(), Leave));
        Assert.True(_places.HasPlace);
        Assert.Equal(2ul, await Enter(2)); // and a chat after it doesn't wait for anything
    }

    [Fact]
    public async Task A_yielding_call_that_was_not_wanted_does_not_spoil_the_next_one()
    {
        await Enter(1);
        var steam = new TaskCompletionSource<ulong>();
        Task<ulong> waiting = _places.EnterAsync(true, () => steam.Task, Leave);
        Task<ulong> chat = Enter(3);
        steam.SetResult(2);
        await waiting;
        await chat;
        _places.Left(3);
        Assert.Equal(2ul, await Enter(2, yields: true));
        Assert.Contains(2ul, _places.Held);
    }

    [Fact]
    public async Task With_both_places_the_chats_own_Steam_is_asked_all_the_same()
    {
        await Enter(1);
        await Enter(2);
        Assert.Equal(3ul, await Enter(3)); // a chat room that merges: in the new one before out of the old
        Assert.Equal(3, _places.Held.Count);
    }
}
