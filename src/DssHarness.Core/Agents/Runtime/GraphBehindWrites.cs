namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// The syncs of the graph an agent's run is given, which go on behind its writes: a write says what it wrote and waits for nothing
/// (<see cref="Wrote"/>); once none came for <see cref="Quiet"/>, one sync takes in everything written since the last, comparing each file as
/// it stands with what the graph last bound - so five edits of one file are one, one taken back is none, and one that comes while a sync runs
/// is different still at the next. Whoever reads the graph waits (<see cref="UpToDateAsync"/>): the sync of what was written before it asked is
/// begun at once, whatever the quiet time, so it waits for at most the one that runs and one more, and writes that never pause make nobody
/// wait. Whoever works in the tree - a build, a runner, a program - never waits for one: a sync under way gives way to it, ended whole or not
/// at all, and none begins until it is done (<see cref="StandAsideAsync"/>); what the sync was to take in is taken in by the next. A process that
/// ends leaves nothing to know: the next step of the tree compares all of it as it begins.
/// </summary>
/// <param name="sync">Syncs the graph by what was written, and makes the run's tool answer from the view it leaves (<see cref="AfterWrites.SyncGraphAsync"/>); answers what the run is told of one that failed, null of one that did not.</param>
/// <param name="clock">Times the quiet time and each wait.</param>
public sealed class GraphBehindWrites(Func<AgentGraphWrite, CancellationToken, Task<string?>> sync, TimeProvider clock) : IDisposable
{
    /// <summary>
    /// How long no write comes before a sync takes in those that came: past the time a model takes from one edit to the next, which in recorded
    /// runs is under it six times in seven, and short enough that the graph is up to date by the time most questions come.
    /// </summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromSeconds(5);

    /// <summary>What flows along with the step this was made in: a sync runs under it, never under what flows along with the call that wrote.</summary>
    private readonly ExecutionContext? _made = ExecutionContext.Capture();

    private readonly Lock _gate = new();
    private readonly List<string> _said = [];
    private List<AgentGraphWrite> _owed = [];
    private Exception? _met;
    private Task? _running;
    private CancellationTokenSource? _way;
    private ITimer? _quiet;
    private int _aside;
    private bool _ended;

    /// <summary>Whether anything was written that no sync took in yet, one under way counted.</summary>
    public bool Owes
    {
        get
        {
            lock (_gate)
            {
                return _owed.Count > 0 || _running is not null;
            }
        }
    }

    /// <summary>Tells what the run wrote: the quiet time begins anew.</summary>
    /// <param name="write">What it wrote, on the disk by now.</param>
    public void Wrote(AgentGraphWrite write)
    {
        ArgumentNullException.ThrowIfNull(write);

        lock (_gate)
        {
            _owed.Add(write);
            Quieten();
        }
    }

    /// <summary>
    /// Waits until the graph holds everything written before this was asked - a sync of it begun at once, where none runs - and answers how long
    /// that took; nothing where nothing was owed. A sync that failed holds nobody back: what it was to take in is kept as owed in the graph's log,
    /// and what the run is told of it is taken by <see cref="TakeSaid"/>.
    /// </summary>
    /// <param name="cancellationToken">Stops the wait, never the sync.</param>
    public async Task<TimeSpan> UpToDateAsync(CancellationToken cancellationToken)
    {
        var began = clock.GetTimestamp();
        var waited = false;

        while (true)
        {
            Task running;

            lock (_gate)
            {
                if (_running is null)
                {
                    if (_owed.Count == 0 || _ended)
                    {
                        return waited ? clock.GetElapsedTime(began) : TimeSpan.Zero;
                    }

                    Begin();
                }

                running = _running!;
            }

            waited = true;
            await running.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Gives the tree to what is about to work in it: a sync under way there is told to end, and waited for until it did, and none begins until the
    /// answer is disposed - when the quiet time begins, where anything is owed.
    /// </summary>
    public async Task<IDisposable> StandAsideAsync()
    {
        Task? running;
        CancellationTokenSource? way;

        lock (_gate)
        {
            _aside++;
            _quiet?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            (running, way) = (_running, _way);
        }

        if (way is not null)
        {
            await way.CancelAsync().ConfigureAwait(false);
        }

        if (running is not null)
        {
            await running.ConfigureAwait(false);
        }

        return new Aside(this);
    }

    /// <summary>What the run is told of the syncs that failed since this was last asked, each once.</summary>
    public IReadOnlyList<string> TakeSaid()
    {
        lock (_gate)
        {
            string[] said = [.. _said];
            _said.Clear();
            return said;
        }
    }

    /// <summary>What a sync raised that is no failure of its own to be said - a place whose lead cannot be told, a defect -, once: raised by whoever takes it, at the run's next call or at its end.</summary>
    public Exception? TakeMet()
    {
        lock (_gate)
        {
            var met = _met;
            _met = null;
            return met;
        }
    }

    /// <summary>Ends the syncs with the run: one under way gives way, waited for, and none begins again.</summary>
    public void Dispose()
    {
        Task? running;
        CancellationTokenSource? way;

        lock (_gate)
        {
            _ended = true;
            _quiet?.Dispose();
            _quiet = null;
            (running, way) = (_running, _way);
        }

        way?.Cancel();
        running?.GetAwaiter().GetResult();
    }

    private void Back()
    {
        lock (_gate)
        {
            _aside--;
            Quieten();
        }
    }

    /// <summary>Begins the quiet time anew, where a sync is owed and may begin once it is over. Under the gate.</summary>
    private void Quieten()
    {
        if (_owed.Count == 0 || _aside > 0 || _ended)
        {
            return;
        }

        _quiet ??= clock.CreateTimer(static behind => ((GraphBehindWrites)behind!).QuietOver(), this, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _quiet.Change(Quiet, Timeout.InfiniteTimeSpan);
    }

    private void QuietOver()
    {
        lock (_gate)
        {
            // One under way begins the quiet time anew as it ends, where something is owed still.
            if (_running is null && _owed.Count > 0 && _aside == 0 && !_ended)
            {
                Begin();
            }
        }
    }

    /// <summary>Begins the sync of everything owed. Under the gate, none running.</summary>
    private void Begin()
    {
        var taken = _owed;
        var way = new CancellationTokenSource();
        _owed = [];
        _way = way;

        if (_made is null)
        {
            _running = Task.Run(() => TakeInAsync(taken, way));
            return;
        }

        ExecutionContext.Run(_made, _ => _running = Task.Run(() => TakeInAsync(taken, way)), null);
    }

    private async Task TakeInAsync(List<AgentGraphWrite> taken, CancellationTokenSource way)
    {
        string? said = null;
        Exception? met = null;
        var gaveWay = false;

        try
        {
            said = await sync(AgentGraphWrite.Together(taken), way.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (way.IsCancellationRequested && Results.KnownCauses.StoppedWithoutDefect(ex))
        {
            gaveWay = true;
        }
        catch (Exception ex)
        {
            met = ex;
        }

        lock (_gate)
        {
            _running = null;
            _way = null;

            if (gaveWay)
            {
                _owed = [.. taken, .. _owed];
            }

            if (said is not null)
            {
                _said.Add(said);
            }

            _met ??= met;
            Quieten();
        }
    }

    /// <summary>The tree given to who works in it, until disposed.</summary>
    private sealed class Aside(GraphBehindWrites behind) : IDisposable
    {
        private int _back;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _back, 1) == 0)
            {
                behind.Back();
            }
        }
    }
}
