namespace DssHarness.Core.Waiting;

/// <summary>
/// The time a run was held by something its time limit is not to count - an advisor that waits for room on the disk before it
/// can test: how much of it there was, and whether it is held now. Two that hold it at once count once.
/// </summary>
/// <param name="clock">The clock the time is told by.</param>
public sealed class HeldTime(TimeProvider clock)
{
    private readonly TimeProvider _clock = clock;
    private readonly Lock _gate = new();
    private readonly List<Action> _told = [];
    private TimeSpan _before;
    private long _since;
    private int _holding;

    /// <summary>Whether it is held now.</summary>
    public bool Now
    {
        get
        {
            lock (_gate)
            {
                return _holding > 0;
            }
        }
    }

    /// <summary>How long it was held so far, what holds it now among it.</summary>
    public TimeSpan SoFar
    {
        get
        {
            lock (_gate)
            {
                return _before + (_holding > 0 ? _clock.GetElapsedTime(_since) : TimeSpan.Zero);
            }
        }
    }

    /// <summary>Holds it until what this answers is disposed of.</summary>
    public IDisposable Begin()
    {
        lock (_gate)
        {
            if (_holding++ == 0)
            {
                _since = _clock.GetTimestamp();
                Tell();
            }
        }

        return new Holding(this);
    }

    /// <summary>
    /// Has <paramref name="source"/>, cancelled once a time limit is spent, stand still while this is held and go on after with
    /// what <paramref name="left"/> says is left, till what this answers is disposed of.
    /// </summary>
    /// <param name="source">What the limit cancels.</param>
    /// <param name="left">What is left of the limit, the time held left out.</param>
    public IDisposable Holds(CancellationTokenSource source, Func<TimeSpan> left)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(left);

        var turned = () => source.CancelAfter(_holding > 0 ? Timeout.InfiniteTimeSpan : left() is var rest && rest > TimeSpan.Zero ? rest : TimeSpan.Zero);

        lock (_gate)
        {
            _told.Add(turned);

            if (_holding > 0)
            {
                turned();
            }
        }

        return new Told(this, turned);
    }

    /// <summary>Tells each limit that this turned; called under the gate, which a limit let go of takes too, so none is told after.</summary>
    private void Tell()
    {
        foreach (var turned in _told)
        {
            turned();
        }
    }

    private sealed class Holding(HeldTime of) : IDisposable
    {
        private bool _ended;

        /// <inheritdoc/>
        public void Dispose()
        {
            lock (of._gate)
            {
                if (_ended)
                {
                    return;
                }

                _ended = true;

                if (of._holding == 1)
                {
                    of._before += of._clock.GetElapsedTime(of._since);
                    of._holding = 0;
                    of.Tell();
                    return;
                }

                of._holding--;
            }
        }
    }

    private sealed class Told(HeldTime of, Action turned) : IDisposable
    {
        /// <inheritdoc/>
        public void Dispose()
        {
            lock (of._gate)
            {
                _ = of._told.Remove(turned);
            }
        }
    }
}
