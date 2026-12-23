using System;
using System.Collections.Generic;

namespace SpireLounge.Core.Chat;

/// <summary>
/// Keeps one player from sending too fast (#64). Steam's lobby chat goes through Steam's servers ("the bandwidth
/// available is limited", no number given), and a flood buries everyone else's lines. A player may send
/// <see cref="Burst"/> lines in a row, then one per <see cref="RefillMs"/>; and never two within <see cref="MinGapMs"/>.
/// Times are milliseconds from any steady clock.
/// </summary>
public sealed class ChatSendLimit
{
    public const int Burst = 4;
    public const long RefillMs = 1500;
    public const long MinGapMs = 400;

    private double _tokens = Burst;
    private long _lastRefill = long.MinValue;
    private long _lastSend = long.MinValue;

    /// <summary>Milliseconds until a line may go out; 0 = now.</summary>
    public long WaitMs(long nowMs)
    {
        Refill(nowMs);
        long gap = _lastSend == long.MinValue ? 0 : Math.Max(0, MinGapMs - (nowMs - _lastSend));
        long token = _tokens >= 1 ? 0 : (long)Math.Ceiling((1 - _tokens) * RefillMs);
        return Math.Max(gap, token);
    }

    /// <summary>Takes one line's allowance if there is one; false = wait (<see cref="WaitMs"/>).</summary>
    public bool TrySend(long nowMs)
    {
        if (WaitMs(nowMs) > 0) return false;
        _tokens -= 1;
        _lastSend = nowMs;
        return true;
    }

    private void Refill(long nowMs)
    {
        if (_lastRefill == long.MinValue)
        {
            _lastRefill = nowMs;
            return;
        }
        if (nowMs <= _lastRefill) return;
        _tokens = Math.Min(Burst, _tokens + (nowMs - _lastRefill) / (double)RefillMs);
        _lastRefill = nowMs;
    }
}

/// <summary>What <see cref="ChatFloodGuard.Check"/> decided for one received line.</summary>
public enum FloodVerdict
{
    Show,

    /// <summary>This line starts a pause: drop it and say once that the sender's lines are paused.</summary>
    StartPause,

    /// <summary>Paused: drop silently.</summary>
    Paused,
}

/// <summary>
/// The receiving side of flood control (#64): a sender with a changed client can ignore <see cref="ChatSendLimit"/>, so
/// each player also pauses, on their own screen, anyone who sends more than <see cref="MaxLines"/> lines in
/// <see cref="WindowMs"/>, for <see cref="PauseMs"/>. Repeating the same line <see cref="MaxRepeats"/> times in a row
/// pauses too. Per sender; the player's own lines never pause.
/// </summary>
public sealed class ChatFloodGuard
{
    public const int MaxLines = 6;
    public const long WindowMs = 10_000;
    public const long PauseMs = 20_000;
    public const int MaxRepeats = 4;

    private sealed class Sender
    {
        public readonly Queue<long> Times = new();
        public long PausedUntil = long.MinValue;
        public string? LastText;
        public int Repeats;
    }

    private readonly Dictionary<ulong, Sender> _senders = new();

    public FloodVerdict Check(ulong senderId, string text, long nowMs)
    {
        if (!_senders.TryGetValue(senderId, out Sender? s))
        {
            s = new Sender();
            _senders[senderId] = s;
        }
        if (nowMs < s.PausedUntil) return FloodVerdict.Paused;

        while (s.Times.Count > 0 && nowMs - s.Times.Peek() >= WindowMs) s.Times.Dequeue();
        s.Times.Enqueue(nowMs);
        if (string.Equals(s.LastText, text, StringComparison.Ordinal)) s.Repeats++;
        else
        {
            s.LastText = text;
            s.Repeats = 1;
        }

        if (s.Times.Count > MaxLines || s.Repeats > MaxRepeats)
        {
            s.PausedUntil = nowMs + PauseMs;
            s.Times.Clear();
            s.Repeats = 0;
            s.LastText = null;
            return FloodVerdict.StartPause;
        }
        return FloodVerdict.Show;
    }

    /// <summary>A new room starts clean.</summary>
    public void Clear() => _senders.Clear();
}
