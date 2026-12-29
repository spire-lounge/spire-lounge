using System;
using System.Collections.Generic;

namespace SpireLounge.Core;

/// <summary>
/// Things made once and kept, for objects somebody else can take away (#222): the game disposes a picture, scene or
/// font it loaded once no screen needs it, and whoever else holds it is left with a dead object that throws when used.
/// A kept thing that is no longer alive is made again; "there is none" (null) is kept like a thing.
/// </summary>
public sealed class LiveCache<TKey, T> where TKey : notnull where T : class
{
    private readonly Dictionary<TKey, T?> _kept;
    private readonly Func<T, bool> _alive;

    public LiveCache(Func<T, bool> alive, IEqualityComparer<TKey>? keys = null)
    {
        _alive = alive;
        _kept = new Dictionary<TKey, T?>(keys);
    }

    /// <summary>The kept thing while it is alive, else what <paramref name="make"/> gives. If that throws, nothing is kept.</summary>
    public T? Get(TKey key, Func<TKey, T?> make)
    {
        if (_kept.TryGetValue(key, out T? kept) && (kept == null || _alive(kept))) return kept;
        _kept.Remove(key);
        return _kept[key] = make(key);
    }
}
