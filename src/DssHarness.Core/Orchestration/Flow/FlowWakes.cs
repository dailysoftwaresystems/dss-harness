namespace DssHarness.Core.Orchestration.Flow;

/// <summary>One wait the loop keeps beside the channel: a retry's turn, or - where <paramref name="Drain"/> - the bound on a stopped step's runner ending.</summary>
/// <param name="Instance">The step it is for.</param>
/// <param name="At">When it ends by the time of day, as it was when the wait was made: what is said of it.</param>
/// <param name="Ends">When it ends by the time the run's clock has counted, which no setting of the time of day moves: what it is waited for by.</param>
/// <param name="Delay">The wait itself, by the run's clock.</param>
/// <param name="Bound">How long the wait was made for.</param>
/// <param name="Drain">Whether it bounds a stopped step's drain rather than a retry's turn.</param>
internal sealed record FlowWake(FlowInstance Instance, DateTimeOffset At, TimeSpan Ends, Task Delay, TimeSpan Bound, bool Drain = false)
{
    /// <summary>The wait for <paramref name="bound"/> begun now by <paramref name="clock"/>: over at once where it is of no time.</summary>
    /// <param name="clock">The run's clock.</param>
    /// <param name="instance">The step it is for.</param>
    /// <param name="bound">How long it is.</param>
    /// <param name="drain">Whether it bounds a stopped step's drain.</param>
    public static FlowWake Begun(TimeProvider clock, FlowInstance instance, TimeSpan bound, bool drain = false)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(instance);

        // Both read before the delay begins, so neither says it ends later than it does.
        var (at, ends) = (clock.GetUtcNow() + bound, clock.GetElapsedTime(0) + bound);
        return new(instance, at, ends, bound == TimeSpan.Zero ? Task.CompletedTask : Task.Delay(bound, clock), bound, drain);
    }
}

/// <summary>
/// The waits the loop keeps beside the channel, in the order each ends by the time the clock has counted
/// (<see cref="FlowWake.Ends"/>), so a time of day set back or forward brings none late - of one moment, in the order each was made - and by
/// the step each is for: the first to end, and those of one step, are each one look, however many steps wait, so many steps
/// that wait for their retries at once cost what each costs alone. Each wait gone over is a step (<see cref="Work.Step"/>).
/// </summary>
internal sealed class FlowWakes
{
    private readonly SortedSet<(TimeSpan Ends, long Made, FlowWake Wake)> _inOrder = new(Comparer<(TimeSpan Ends, long Made, FlowWake Wake)>.Create(static (one, other) =>
        one.Ends.CompareTo(other.Ends) is var ends and not 0 ? ends : one.Made.CompareTo(other.Made)));

    private readonly Dictionary<FlowInstance, List<(long Made, FlowWake Wake)>> _of = new(ReferenceEqualityComparer.Instance);
    private long _made;

    /// <summary>Whether none is kept.</summary>
    public bool None => _inOrder.Count == 0;

    /// <summary>The first to end; null where none is kept.</summary>
    public FlowWake? First
    {
        get
        {
            Work.Step();
            return _inOrder.Count > 0 ? _inOrder.Min.Wake : null;
        }
    }

    /// <summary>Each kept, the first to end first.</summary>
    public IEnumerable<FlowWake> All => Work.Each(_inOrder).Select(static kept => kept.Wake);

    /// <summary>Keeps <paramref name="wake"/>.</summary>
    /// <param name="wake">The wait.</param>
    public void Keep(FlowWake wake)
    {
        ArgumentNullException.ThrowIfNull(wake);

        Work.Step();
        var made = _made++;
        _ = _inOrder.Add((wake.Ends, made, wake));

        if (!_of.TryGetValue(wake.Instance, out var kept))
        {
            _of.Add(wake.Instance, kept = []);
        }

        kept.Add((made, wake));
    }

    /// <summary>Lets go of every wait of <paramref name="instance"/>, and hands back those there were, as they were made.</summary>
    /// <param name="instance">The step.</param>
    public IReadOnlyList<FlowWake> LetGo(FlowInstance instance) => LetGo(instance, static _ => true);

    /// <summary>Lets go of the retry's turn <paramref name="instance"/> waits for, and says whether it waited for one: the bound on its runner ending, where one is kept, stays.</summary>
    /// <param name="instance">The step.</param>
    public bool LetGoOfTheRetry(FlowInstance instance) => LetGo(instance, static wake => !wake.Drain).Count > 0;

    /// <summary>Lets go of each wait of <paramref name="instance"/> that <paramref name="which"/> says.</summary>
    private List<FlowWake> LetGo(FlowInstance instance, Func<FlowWake, bool> which)
    {
        ArgumentNullException.ThrowIfNull(instance);

        Work.Step();

        if (!_of.TryGetValue(instance, out var kept))
        {
            return [];
        }

        List<FlowWake> gone = [];
        List<(long Made, FlowWake Wake)> left = [];

        foreach (var one in Work.Each(kept))
        {
            if (which(one.Wake))
            {
                _ = _inOrder.Remove((one.Wake.Ends, one.Made, one.Wake));
                gone.Add(one.Wake);
            }
            else
            {
                left.Add(one);
            }
        }

        if (left.Count == 0)
        {
            _ = _of.Remove(instance);
        }
        else
        {
            _of[instance] = left;
        }

        return gone;
    }

    /// <summary>Lets go of <paramref name="wake"/>, whose time came: one look at the step it is for.</summary>
    /// <param name="wake">The wait.</param>
    public void Woken(FlowWake wake) => _ = LetGo((wake ?? throw new ArgumentNullException(nameof(wake))).Instance, one => ReferenceEquals(one, wake));
}
