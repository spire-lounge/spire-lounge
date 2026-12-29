using System;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#222: a font or picture the game disposed must not come back out of the Lounge's caches.</summary>
public class LiveCacheTests
{
    private sealed class Thing
    {
        public bool Disposed;
    }

    private static LiveCache<string, Thing> New() => new(t => !t.Disposed, StringComparer.Ordinal);

    [Fact]
    public void AliveThing_IsMadeOnce()
    {
        var cache = New();
        int made = 0;
        Thing? first = cache.Get("bold", _ => { made++; return new Thing(); });
        Assert.Same(first, cache.Get("bold", _ => { made++; return new Thing(); }));
        Assert.Equal(1, made);
    }

    [Fact]
    public void DisposedThing_IsMadeAgain_EveryTime()
    {
        var cache = New();
        Thing? last = cache.Get("bold", _ => new Thing());
        for (int run = 0; run < 3; run++)
        {
            last!.Disposed = true;
            Thing? next = cache.Get("bold", _ => new Thing());
            Assert.NotSame(last, next);
            Assert.False(next!.Disposed);
            last = next;
        }
    }

    [Fact]
    public void OneDisposedThing_LeavesTheOthers()
    {
        var cache = New();
        Thing bold = cache.Get("bold", _ => new Thing())!;
        Thing regular = cache.Get("regular", _ => new Thing())!;
        bold.Disposed = true;
        Assert.NotSame(bold, cache.Get("bold", _ => new Thing()));
        Assert.Same(regular, cache.Get("regular", _ => new Thing()));
    }

    [Fact]
    public void Missing_IsKept()
    {
        var cache = New();
        int looked = 0;
        Assert.Null(cache.Get("gone", _ => { looked++; return null; }));
        Assert.Null(cache.Get("gone", _ => { looked++; return null; }));
        Assert.Equal(1, looked);
    }

    [Fact]
    public void FailedMake_KeepsNothing_NotEvenTheDeadThing()
    {
        var cache = New();
        cache.Get("bold", _ => new Thing())!.Disposed = true;
        Assert.Throws<InvalidOperationException>(() => cache.Get("bold", _ => throw new InvalidOperationException()));
        Assert.False(cache.Get("bold", _ => new Thing())!.Disposed);
    }
}
