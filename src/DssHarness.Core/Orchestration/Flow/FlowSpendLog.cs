using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DssHarness.Core.Agents;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>One turn's spend of an attempt under way, as a line of the run's log of them says it (<see cref="FlowSpendLog"/>).</summary>
/// <param name="At">When the engine was told it.</param>
/// <param name="Instance">The step's id: the visit that holds the attempt.</param>
/// <param name="Attempt">The attempt the turn is of.</param>
/// <param name="Turn">The turn's spend, whole, as the engine charged it.</param>
internal sealed record FlowSpentLine(
    [property: JsonConverter(typeof(FlowMomentConverter))] DateTimeOffset At,
    string Instance,
    int Attempt,
    FlowTurnSpend Turn)
{
    /// <summary>What is wrong with it; null when nothing is.</summary>
    public string? Problem()
        => !FlowInstanceId.IsId(Instance) ? $"'{Instance}' is not a step's id"
            : Attempt < 1 ? string.Create(CultureInfo.InvariantCulture, $"it is of attempt {Attempt}, and the first is 1")
            : Turn?.Usage is null ? "it says no spend"
            : null;
}

/// <summary>
/// How much of the run's log of its turns' spend the run's state counts (<see cref="FlowSpendLog"/>): what the lines up to
/// here say is in the state's own spend and in its steps' records, and what stands after them is spent since.
/// </summary>
/// <param name="Through">How many bytes of the log, which one of its lines ends at.</param>
/// <param name="Lines">How many lines those are.</param>
public sealed record FlowSpendAt(long Through, int Lines)
{
    /// <summary>What is wrong with it; null when nothing is.</summary>
    public string? Problem()
        => Through < 0 || Lines < 0 || (Through == 0) != (Lines == 0)
            ? string.Create(CultureInfo.InvariantCulture, $"it is said to be counted to byte {Through} and line {Lines}")
            : null;
}

/// <summary>
/// The log of what the turns of the attempts under way spend, <c>spend.jsonl</c>: one line appended, and on the disk, as each
/// turn is charged - so whoever reads the run meanwhile reads what it spent up to its last turn, though the run's state is
/// written only as something else of the run changes, and a step's record as its attempt ends. No file is written anew for a
/// turn. The run's state names how much of the log it counts (<see cref="FlowSpendAt"/>), and a reader folds the lines past
/// that onto what the state says (<see cref="Over"/>), so none is counted twice. It is for reading a run at work alone: a
/// resume counts what a cut-off attempt spent from the attempt's own stream, never from here.
/// </summary>
internal sealed class FlowSpendLog : IDisposable
{
    private readonly AppendLog _log;

    private FlowSpendLog(AppendLog log, int lines)
    {
        _log = log;
        Place = new FlowSpendAt(log.Length, lines);
    }

    /// <summary>Where the log ends: what a state written now counts to, for each turn is charged before its line is appended.</summary>
    public FlowSpendAt Place { get; private set; }

    /// <summary>Opens the run's log for a session, at the end of its last whole line.</summary>
    /// <param name="fileSystem">The file system it is kept on.</param>
    /// <param name="file">The log, its directory already there.</param>
    /// <exception cref="AppendFileHeldException">Another writer holds it.</exception>
    /// <exception cref="IOException">It could not be opened.</exception>
    public static FlowSpendLog Open(IFileSystem fileSystem, string file)
    {
        var log = AppendLog.Open(fileSystem, file);

        try
        {
            return new FlowSpendLog(log, log.Lines().Count());
        }
        catch
        {
            log.Dispose();
            throw;
        }
    }

    /// <summary>Appends <paramref name="line"/>, on the disk before this returns.</summary>
    /// <param name="line">The turn.</param>
    public void Append(FlowSpentLine line)
    {
        ArgumentNullException.ThrowIfNull(line);

        if (line.Problem() is { } problem)
        {
            throw new InvalidOperationException($"Refusing to append a turn's spend that does not read back: {problem}.");
        }

        _log.Append(JsonSerializer.Serialize(line, JsonStateFile.LineOptions));
        Place = new FlowSpendAt(_log.Length, Place.Lines + 1);
    }

    /// <inheritdoc/>
    public void Dispose() => _log.Dispose();

    /// <summary>
    /// <paramref name="flow"/> with what its turns spent since it was written: each line of the log past what it counts,
    /// charged into its step's own measure as the engine charged it (<see cref="FlowStepMeasure.Charged"/>), and the run's
    /// spend summed of the measures again by its one fold (<see cref="FlowBudgetSpent.Summed"/>). A line of an attempt
    /// the state does not hold is of a state written after it was read, and is left. The state as it is where the log
    /// holds nothing more, or is not there.
    /// </summary>
    /// <param name="flow">The run's state, as read.</param>
    /// <param name="fileSystem">The file system the log is read through.</param>
    /// <param name="file">The log.</param>
    /// <param name="refused">The refusal of a line that is no turn's spend, by its number and why.</param>
    /// <exception cref="LogCutException">The log holds less than the state counts.</exception>
    /// <exception cref="IOException">It could not be read.</exception>
    public static FlowFile Over(FlowFile flow, IFileSystem fileSystem, string file, Func<int, string, Exception> refused)
    {
        ArgumentNullException.ThrowIfNull(flow);
        ArgumentNullException.ThrowIfNull(refused);

        var charged = new Dictionary<string, FlowStepRecord>(StringComparer.Ordinal);
        Dictionary<string, FlowStepRecord>? steps = null;

        foreach (var read in JsonStateFile.EachOfLog<FlowSpentLine>(fileSystem, file, refused, new LogPlace(flow.Turns?.Through ?? 0, flow.Turns?.Lines ?? 0)))
        {
            // The line a session is appending as this is read, or the half of one a killed engine left: read the next time.
            if (read.Record is not { } line)
            {
                break;
            }

            if (line.Problem() is { } problem)
            {
                throw refused(read.Whole.Lines, problem);
            }

            steps ??= flow.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);

            if ((charged.GetValueOrDefault(line.Instance) ?? steps.GetValueOrDefault(line.Instance)) is { Measure: { } measure } step
                && measure.EntryOf(line.Attempt) is not null)
            {
                charged[line.Instance] = step with { Measure = measure.Charged(line.Attempt, line.Turn) };
            }
        }

        if (charged.Count == 0)
        {
            return flow;
        }

        IReadOnlyList<FlowStepRecord> now = [.. flow.Steps.Select(step => charged.GetValueOrDefault(step.Instance) ?? step)];
        var (dollars, tokens) = FlowBudgetSpent.Summed(now.Select(step => step.Measure), flow.Spent.Advice, FlowBudgetSpent.UnmeasuredOf(flow));
        return flow with { Steps = now, Spent = flow.Spent with { Usd = dollars.Counted, Uncounted = dollars.Uncounted, Tokens = tokens } };
    }
}
