namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// A step's tellings by plan updates, as the lines of its own log of them come to them: each line a telling added after
/// those before, or the first telling of its update that stands and reached the step the way it names taken out
/// (<see cref="FlowStepToldLine"/>). The lines are only ever added, each once,
/// and what they come to is kept as each is taken, so taking one is a step whatever the step was told before; the lines
/// and the tellings are each read as they stand as they are read, which no later line changes. The one reader of what a
/// log's lines come to: an instance's own, as the engine tells it (<see cref="FlowInstance.ToldAlso"/>), and a record's,
/// as its readers read its log (<see cref="Fold"/>).
/// </summary>
internal sealed class FlowStepTellings
{
    /// <summary>The lines taken, in order: an array grown by doubling, of which the first <see cref="_count"/> are taken.</summary>
    private FlowStepToldLine[] _lines = [];

    private int _count;

    /// <summary>The one read of the lines until the next is taken.</summary>
    private IReadOnlyList<FlowStepToldLine>? _linesRead;

    /// <summary>Every telling a line added, in order: one taken out null.</summary>
    private readonly List<FlowStepTold?> _slots = [];

    /// <summary>
    /// Where the tellings of each update that stand stand, by the update and the way each reached the step: each put in as it
    /// is added, after those before, and the first taken out first, so either is one step however many stand.
    /// </summary>
    private readonly Dictionary<(string Update, string How), Queue<int>> _standing = new();

    /// <summary>The one read of the tellings until the next line is taken.</summary>
    private IReadOnlyList<FlowStepTold>? _entries;

    /// <summary>
    /// How far the step's log of tellings read as these were read from it, as its record named it
    /// (<see cref="FlowStepRecord.ToldKept"/>), where the session's records go on appending to it; null for tellings the
    /// session began, and for those read where the record named none.
    /// </summary>
    public FlowStepToldKept? Kept { get; private set; }

    /// <summary>The lines, as they stand: the one read of them until the next is taken.</summary>
    public IReadOnlyList<FlowStepToldLine> Lines
        => _linesRead ??= _count == 0 ? Array.Empty<FlowStepToldLine>() : new ArraySegment<FlowStepToldLine>(_lines, 0, _count);

    /// <summary>
    /// The tellings the lines come to, in the order they were made, those taken out left out: the one read of them until
    /// the next line is taken, made from the tellings once at that read.
    /// </summary>
    public IReadOnlyList<FlowStepTold> Entries
        => _entries ??= [.. _slots.OfType<FlowStepTold>()];

    /// <summary>The tellings of lines read from a log, each taken in order; what is wrong with the first that may not follow those before refuses them all.</summary>
    /// <param name="lines">The lines, in the order the log holds them.</param>
    /// <param name="kept">How far the log read, as its record named it (<see cref="Kept"/>); null where it named none.</param>
    /// <returns>The tellings, and the number of the first line that may not follow those before with why; that null where every line is taken.</returns>
    public static (FlowStepTellings Tellings, (int Line, string Why)? Refused) Fold(IEnumerable<FlowStepToldLine> lines, FlowStepToldKept? kept = null)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var tellings = new FlowStepTellings { Kept = kept };
        var number = 0;

        foreach (var line in lines)
        {
            Work.Step();
            number++;

            if (tellings.Take(line) is { } why)
            {
                return (tellings, (number, why));
            }
        }

        return (tellings, null);
    }

    /// <summary>
    /// Takes <paramref name="line"/> after those before: a telling added, or the first that stands of its update and of the
    /// way it names taken out - one step, whatever came before.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <returns>Why the line may not follow those before, said of it; null where it was taken.</returns>
    public string? Take(FlowStepToldLine line)
    {
        ArgumentNullException.ThrowIfNull(line);

        if (line.Problem() is { } problem)
        {
            return problem;
        }

        if (line.Was is not { } was)
        {
            Stand(_slots.Count, line.Update, line.How!);
            _slots.Add(new FlowStepTold(line.Update, line.At, line.How!) { Attempt = line.Attempt });
        }
        else
        {
            if (!_standing.TryGetValue((line.Update, was), out var at) || !at.TryDequeue(out var slot))
            {
                return $"it takes out a telling of '{line.Update}' that reached the step by {was}, and none stands";
            }

            _slots[slot] = null;
        }

        if (_count == _lines.Length)
        {
            Array.Resize(ref _lines, Math.Max(4, 2 * _lines.Length));
        }

        _lines[_count++] = line;
        _linesRead = null;
        _entries = null;
        return null;
    }

    /// <summary>Whether a telling of <paramref name="update"/> that reached the step by <paramref name="how"/> stands.</summary>
    /// <param name="update">The update's id.</param>
    /// <param name="how">The way it reached it.</param>
    public bool Stands(string update, string how)
        => _standing.TryGetValue((update, how), out var at) && at.Count > 0;

    /// <summary>Notes that the telling at <paramref name="slot"/> stands, of <paramref name="update"/> and the way it reached the step.</summary>
    private void Stand(int slot, string update, string how)
    {
        if (!_standing.TryGetValue((update, how), out var at))
        {
            _standing[(update, how)] = at = new Queue<int>();
        }

        at.Enqueue(slot);
    }
}
