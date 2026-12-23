using DssHarness.Core.Results;

namespace DssHarness.Core.Agents;

/// <summary>
/// What every launch of one run added to it, and the one result the run ends with: the entries a step's walk takes and tries
/// again (<see cref="AgentRunner"/>), each of which is a launch, and the tries of one message of a side-task's, each of which
/// is a walk of its own (<see cref="SideTasks.SideTaskService"/>) - summed by one rule, so what a run did and used is every launch's,
/// whatever the last of them came to.
/// </summary>
internal sealed class AgentRunTotals
{
    private readonly List<AgentServedModel> _served = [];

    // Each kept once, in the order it came, found by its set: the work is linear in what the launches name.
    private readonly List<string> _keysRefused = [];
    private readonly HashSet<string> _keysNamed = new(StringComparer.Ordinal);
    private readonly AgentFilesTouched _files = new();

    private readonly List<string> _uncontained = [];
    private readonly List<string> _sessionFilesRemoved = [];

    /// <summary>What a stop of each launch the run went on past left, gathered in the order they ended and joined once (<see cref="AgentRunResult.EarlierLeft"/>).</summary>
    private readonly StoppedLeavingException.Leftovers _earlierLeft = new();

    private AgentUsageReport? _usage;
    private AgentRunResult? _result;

    /// <summary>
    /// The model the last launch begun stood on as it ended (<see cref="AgentRunResult.LastModel"/>); null until one was begun.
    /// An ending no launch made, an entry that could not be started among them, adds none.
    /// </summary>
    private string? _lastModel;

    /// <summary>Whether what a stop of the ending that stands left was said already, where the run went on past it (<see cref="WentOnPast"/>).</summary>
    private bool _leftSaid;

    private int _turnsSoFar;
    private int _calls;
    private int _denials;
    private int _filesWritten;
    private int _webRequests;
    private int _compactions;
    private int _retries;
    private TimeSpan _ran;

    /// <summary>
    /// How many turns the run took over every launch - the model's answers, one response each, on every client - the unit
    /// each later launch's <see cref="AgentServedModel.FromTurn"/> is offset by and a move is said at.
    /// </summary>
    public int Turns => _turnsSoFar;

    /// <summary>
    /// Whether any launch of the run has begun: an ending added carries the model one stood on
    /// (<see cref="AgentRunResult.LastModel"/>), as the runner says it where the client is handed the run - never an ending no
    /// launch made, a pause, a run ended before it began or an entry that could not start.
    /// </summary>
    public bool Launched => _lastModel is not null;

    /// <summary>
    /// Adds what <paramref name="result"/> did and used - the ending after the one before it, whose stop's leftover, said
    /// where the run went on past it, is kept with the run's, and after it what the launches this one went on past left
    /// itself (<see cref="AgentRunResult.EarlierLeft"/>).
    /// </summary>
    /// <param name="result">How the launch ended, with what it did.</param>
    public void Add(AgentRunResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        // The ending this one follows is never the run's: what its stop left, said where the run went on past it - the
        // retry's cause, the move, a wait's line - is carried by the run, never dropped with the ending.
        _earlierLeft.Add(_result?.StopLeft);
        _earlierLeft.Add(result.EarlierLeft);

        _result = result;
        _leftSaid = false;

        // An ending no launch made - a pause between two, a stop of a wait - ends on the model the launch before it did.
        _lastModel = result.LastModel ?? _lastModel;

        // Each launch's usage joins the run's by the one fold of usage over parts, so what the run cost is every launch's
        // own, by the same rule a side-task's turns are summed.
        _usage = AgentUsageReport.Sum(_usage, result.Usage);

        _keysRefused.AddRange(result.KeysRefused.Where(_keysNamed.Add));
        _files.Add(result.Files, result.Written);
        _uncontained.AddRange(result.Uncontained);
        _sessionFilesRemoved.AddRange(result.SessionFilesRemoved);
        _served.AddRange(result.Served.Select(served => served with { FromTurn = served.FromTurn + _turnsSoFar }));
        _turnsSoFar += result.Turns;
        _calls += result.ToolCalls;
        _denials += result.Denials;
        _filesWritten += result.FilesWritten;
        _webRequests += result.WebRequests;
        _compactions += result.Compactions;
        _retries += result.Retries;
        _ran += result.Duration;
    }

    /// <summary>
    /// The run goes on past the ending added last, and what its stop left was said there, once - by the retry's cause, by the
    /// move or by the line of a wait: where that ending stands after all, no launch after it begun, it never says it again
    /// (<see cref="Finished"/>).
    /// </summary>
    public void WentOnPast() => _leftSaid = true;

    /// <summary>
    /// The run's one result: the last ending's own shape - how it ended, what it said, what it asked, what it left - with
    /// what every launch did and used, the turns it took, the calls it ran and what the providers refused, the keys among
    /// them, the models that served it, each from the turn of the run it began at, the one its last launch stood on
    /// (<see cref="AgentRunResult.LastModel"/>), what their ends could not reach, and what
    /// a stop of each launch the run went on past left, joined once in the order they ended
    /// (<see cref="AgentRunResult.EarlierLeft"/>) - the last one's own among them, its error saying it no more, where the run
    /// went on past it and began no launch after it (<see cref="AgentRunResult.LeftSaid"/>). What it used and cost is every
    /// launch's own, folded by <see cref="AgentUsageReport.Sum"/>; a run where no launch used anything says no usage at all.
    /// </summary>
    /// <param name="model">The model the result names as asked for.</param>
    public AgentRunResult Finished(string? model)
    {
        if (_result is null)
        {
            return new AgentRunResult(AgentRunStatus.Failed, Model: model, Error: "the step's order holds no entry it could run on");
        }

        var ended = _result with
        {
            Model = model,
            LastModel = _lastModel,
            Turns = _turnsSoFar,
            ToolCalls = _calls,
            Denials = _denials,
            FilesWritten = _filesWritten,
            WebRequests = _webRequests,
            Compactions = _compactions,
            Retries = _retries,
            Duration = _ran,
            Usage = _usage,
            Served = [.. _served],
            Files = _files.All,
            Written = _files.Written,
            KeysRefused = [.. _keysRefused],
            Uncontained = [.. _uncontained],
            SessionFilesRemoved = [.. _sessionFilesRemoved],
            EarlierLeft = _earlierLeft.Said,
        };

        return _leftSaid ? ended.LeftSaid() : ended;
    }
}
