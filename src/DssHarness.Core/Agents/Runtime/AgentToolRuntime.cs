using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Codebase;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Json;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Pages;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Schemas;
using DssHarness.Core.Waiting;
using DssHarness.Core.Web;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>One call of a tool, as the model made it.</summary>
/// <param name="Id">The call's id, as the provider named it.</param>
/// <param name="Name">The tool it calls.</param>
/// <param name="Input">Its input, as JSON.</param>
public sealed record AgentToolCallRequest(string Id, string Name, string Input);

/// <summary>What a call of the runtime answered, as the model is given it.</summary>
/// <param name="Id">The call's id.</param>
/// <param name="Ok">Whether it did what it was asked; false for a refusal and a failure, whose text says why.</param>
/// <param name="Text">What the model is given: the answer, masked - whole where it is one page, else its first page, whose header says how <c>read_result</c> gives the rest.</param>
/// <param name="File">The file the whole answer is kept in: an answer written a line at a time, and any other answer longer than a page; null where there is none.</param>
/// <param name="Ran">
/// Whether its tool ran, however it ended - a leg tool whose build or tests failed among them - or did nothing: false for a
/// refusal, recorded as every denial is, and for an input that did not read.
/// </param>
/// <param name="GraphPage">The page past the first of an answer of the graph's it gave, as the graph tool kept it; null for any other answer.</param>
public sealed record AgentToolCallResult(string Id, bool Ok, string Text, string? File, bool Ran, GraphPageAsk? GraphPage = null)
{
    /// <summary>Whether the call's program goes on past this answer, which says how far it is: its own answer comes by <c>wait_call</c>.</summary>
    public bool GoesOn { get; init; }

    /// <summary>The call whose own answer a <c>wait_call</c> gave; null for every other answer.</summary>
    public CallAnswered? AnswerOf { get; init; }
}

/// <summary>
/// What may cut a turn's calls short - the run pausing, the step past its time, its budget spent before they began - and
/// why it did, which every call it cut is answered with (<see cref="AgentToolRuntime.RunTurnAsync"/>). The first cut stands.
/// </summary>
public sealed class AgentTurnCut : IDisposable
{
    private readonly CancellationTokenSource _source = new();
    private string? _why;

    /// <summary>Why the turn was cut; null while it was not.</summary>
    public string? Why => Volatile.Read(ref _why);

    /// <summary>Cancelled once the turn is cut.</summary>
    public CancellationToken Token => _source.Token;

    /// <summary>Cuts the turn, for <paramref name="why"/>, where nothing cut it before.</summary>
    /// <param name="why">Why it is cut, as each call it cuts is answered.</param>
    public void Cut(string why)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(why);

        if (Interlocked.CompareExchange(ref _why, why, null) is null)
        {
            _source.Cancel();
        }
    }

    /// <summary>Lets go of what the cut holds.</summary>
    public void Dispose() => _source.Dispose();
}

/// <summary>What a run's calls of the runtime came to, for its result: each count, and what was left running.</summary>
public sealed class AgentToolTally
{
    private int _calls;
    private int _denials;
    private int _filesWritten;
    private int _webRequests;
    private readonly ConcurrentQueue<string> _uncontained = new();
    private readonly AgentFilesTouched _files = new();

    /// <summary>How many calls were made.</summary>
    public int Calls => Volatile.Read(ref _calls);

    /// <summary>How many were refused.</summary>
    public int Denials => Volatile.Read(ref _denials);

    /// <summary>How many files were written or removed.</summary>
    public int FilesWritten => Volatile.Read(ref _filesWritten);

    /// <summary>How many requests of the web were asked, the refused among them.</summary>
    public int WebRequests => Volatile.Read(ref _webRequests);

    /// <summary>The files read and written, each once, in ordinal order.</summary>
    public IReadOnlyList<string> Files => _files.All;

    /// <summary>The files written or removed alone, each once, in ordinal order: <see cref="AgentRunResult.Written"/>.</summary>
    public IReadOnlyList<string> Written => _files.Written;

    /// <summary>What the end of a child a call started could not reach or end - its container, a process of its tree a stop could not end - one entry each.</summary>
    public IReadOnlyList<string> Uncontained => [.. _uncontained];

    /// <summary>Counts a call.</summary>
    internal void Called() => Interlocked.Increment(ref _calls);

    /// <summary>Counts a call refused.</summary>
    internal void Denied() => Interlocked.Increment(ref _denials);

    /// <summary>Counts <paramref name="count"/> files written or removed at <paramref name="file"/>, and keeps the path.</summary>
    /// <param name="file">The path written: a file, or a directory deleted or moved whole.</param>
    /// <param name="count">How many files that was.</param>
    internal void Wrote(string file, int count = 1)
    {
        Interlocked.Add(ref _filesWritten, count);
        _files.Wrote(file);
    }

    /// <summary>Keeps a path read.</summary>
    /// <param name="file">The file or directory read.</param>
    internal void Read(string file) => _files.Read(file);

    /// <summary>Counts a request of the web asked, allowed or refused.</summary>
    internal void Asked() => Interlocked.Increment(ref _webRequests);

    /// <summary>Keeps what the end of a child a call started could not reach or end.</summary>
    /// <param name="what">The child, and what was left.</param>
    internal void LeftRunning(string what) => _uncontained.Enqueue(what);
}

/// <summary>
/// The harness's own tools, run for one agent's run on an API client, and for a Claude Code launch the tools it takes from
/// the engine's tool server: each call decided before it runs - its tool among those the step
/// is given, its input held to the tool's schema, each path held to the agent's roots (<see cref="ConfinedPaths"/>) and
/// asked of the policy, an address asked of it too - then run, its answer masked, one longer than a page
/// kept whole beside the stream and given as its first page, and recorded: each denial and each request of the web by
/// <see cref="AgentCallRecords"/>, each call's end a <see cref="ToolCallFinished"/> (<see cref="RunAsync"/>) - or, for a
/// client whose own stream tells it, that stream's (<see cref="ServeAsync"/>). The client's loop emits the call's start, as
/// its provider's stream shows it.
/// </summary>
/// <remarks>
/// A replace or an insert needs its file viewed first, by its content: a view records the file's hash, the runtime's own
/// write records the new one, and an edit of a file whose hash moved since is refused, nothing written. In a turn, calls
/// that read run together, as many at once as <see cref="MostTogether"/> says; a call that writes or runs stands alone
/// between them, but for the reads of files that run beside a build or a test (<see cref="AgentTools.LetsReadsBy"/>); answers are given in the order the calls were made, every one of them.
/// </remarks>
public sealed partial class AgentToolRuntime : IServedTools, IDisposable
{
    /// <summary>
    /// How many calls that read run at once in a turn: the machine's processors less the share the one owner of reading
    /// beside a build keeps for it (<see cref="CodebaseGraphService.ReadTogether"/>), one at the least. Every call runs and is
    /// answered in its order whatever it is: it bounds only how many read at once.
    /// </summary>
    public static int MostTogether { get; } = CodebaseGraphService.ReadTogether;

    /// <summary>The rule a call of a tool the step was not given is refused by.</summary>
    public const string ToolsRule = "the step's tools";

    /// <summary>The rule a directory deleted or moved whole is refused by where it holds more than <see cref="AgentTools.MostDeletedEntries"/> entries.</summary>
    public const string MostEntriesRule = "the most entries";

    /// <summary>What a replace or an insert is refused with where its file changed since it was viewed.</summary>
    public const string ChangedSinceViewed = "file changed since you last viewed it; view it again";

    /// <summary>What a replace or an insert is refused with where its file was never viewed.</summary>
    public const string NeverViewed = "view the file first: an edit needs the file as you last saw it";

    private readonly AgentRun _run;
    private readonly IAgentEventSink _events;
    private readonly AgentToolHost _host;
    private readonly AgentPolicy _policy;
    private readonly ConfinedPaths _paths;

    /// <summary>The one decision of each place a tool reaches, on the run's ground: <see cref="_paths"/> and <see cref="_policy"/> asked together.</summary>
    private readonly DecidedPlaces _reach;
    private readonly AgentCallRecords _records;
    private readonly bool _ownsRecords;
    private readonly IReadOnlyDictionary<string, AgentToolDefinition> _tools;
    private readonly IReadOnlyDictionary<string, JsonNode> _schemas;
    private readonly ViewedFiles _viewed;

    /// <summary>How each file stood that was read through and is of no other character set, so it is viewed as it is while it stands so (<see cref="TurnedOf"/>).</summary>
    private readonly ConcurrentDictionary<string, FileStanding> _readAsItIs = new(StringComparer.Ordinal);

    /// <summary>The last file of another character set a view turned into UTF-8 (<see cref="TurnedOf"/>).</summary>
    private volatile TurnedFile? _turned;
    private readonly Web.Search.WebSearchStep? _webSearch;
    private readonly AgentNativeAsk? _native;

    /// <summary>
    /// What a call met that ends the run once the call's own answer is kept (<see cref="RaiseMet"/>): the first place a sync of the
    /// graph behind the run's writes met that the walk could not see past (<see cref="ToldBehindAsync"/>), or a disk with no room for a file
    /// downloaded (<see cref="DownloadAsync"/>).
    /// </summary>
    private Exception? _met;

    /// <summary>
    /// What each served call a stop ended left, by the call it was asked as, in the order the calls ended
    /// (<see cref="ServeAsync"/>): kept for the client whose stream tells the calls' ends, which takes each once
    /// (<see cref="TakeStopLeft"/>) - for no reply to a stopped call is read: Claude Code ignores one to a call it cancelled,
    /// and none is read once the launch has ended the loop that reads them, however it ended - its outcome, a fault of the
    /// loop's or the hard stop - so the client takes what every call its end stopped left once the calls have ended. Each is
    /// found by the call it was asked as in one look (<see cref="_stopLeftOf"/>): a take of one call's never walks the
    /// others', and a take of every call's walks what is kept once.
    /// </summary>
    private readonly LinkedList<string> _stopLeft = new();

    /// <summary>
    /// The place in <see cref="_stopLeft"/> of what each stop that ended a served call left, by the id the call was asked as,
    /// in the order its ends came.
    /// </summary>
    private readonly Dictionary<string, List<LinkedListNode<string>>> _stopLeftOf = new(StringComparer.Ordinal);

    /// <summary>The whole results of the run's calls, which <c>read_result</c> pages: the conversation's, beside its stream.</summary>
    private readonly KeptResults _results;

    /// <summary>How the step is told where its calls' whole results and the files its calls' answers name are (<see cref="HandedPlaces"/>).</summary>
    private readonly HandedPlaces _places;

    /// <summary>The runtime of <paramref name="run"/>, its ground decided once.</summary>
    /// <param name="run">The run.</param>
    /// <param name="events">Where its calls' ends are emitted.</param>
    /// <param name="host">What its tools are run with.</param>
    /// <param name="records">The run's records, where its client keeps them already - they are not closed with the runtime; the runtime's own where none is given.</param>
    /// <param name="only">The tools it offers of those the step is given, by name; every one where none is given.</param>
    /// <param name="native">What asks the run's native search as the run stands; null where the run carries none.</param>
    internal AgentToolRuntime(AgentRun run, IAgentEventSink events, AgentToolHost host, AgentCallRecords? records = null, IReadOnlyCollection<string>? only = null, AgentNativeAsk? native = null)
    {
        _run = run;
        _events = events;
        _host = host;
        _native = native;

        var ground = run.Ground ?? throw new ArgumentException(AgentEndings.NoPolicy, nameof(run));

        _reach = DecidedPlaces.On(host.FileSystem, host.Platform, ground, out _policy);
        _paths = _reach.Paths;
        _records = records ?? new AgentCallRecords(host.FileSystem, run, host.Clock, events);
        _ownsRecords = records is null;
        _results = KeptResults.Of(host.FileSystem, run.StepDirectory);
        _places = HandedPlaces.Of(ground, host.FileSystem, run.StepDirectory);
        // The step's tools, chosen by the one owner every client's are (AgentTools.Offered): the runtime's own by the
        // step's capabilities, and the run's graph, leg tools and issue tools where the run gives them - a graph's edit and
        // wholeFile stand alone in their turn by their operation (Locks, Alone), each leg tool by its row (Barrier).
        var tools = AgentTools.Offered(ground, AgentToolOffer.Of(run)).Where(tool => only?.Contains(tool.Name) != false).ToList();

        Tools = tools;
        _tools = tools.ToDictionary(tool => tool.Name, StringComparer.Ordinal);
        _schemas = Tools.ToDictionary(tool => tool.Name, tool => JsonDepth.ParseNode(tool.Schema)!, StringComparer.Ordinal);
        _viewed = new ViewedFiles(StringComparer.FromComparison(host.Platform.PathComparison));

        // The step's search, where it has a source to search: its sources' endpoints held to the Web(...) rules, an index's
        // fill to the run's, its results to every rule of the web, webDomains among them; the indexes of its sitemap sources
        // kept with the main checkout's.
        _webSearch = _tools.ContainsKey(AgentTools.WebSearch) && run.WebSearch is { } search
            ? new Web.Search.WebSearchStep(
                search.Sources,
                search.MaxPerStep,
                run.Workspace.RunDirectory,
                new Repository.HarnessLayout(run.Workspace.MainCheckout, run.Workspace.MainCheckout),
                run.Mask,
                search.Keys,
                new Web.Search.WebSearchRules(_policy.WebSource, _policy.WebFill, _policy.Web),
                new SearchRecords(this))
            {
                Stall = run.Limits.StallSeconds is { } stall and > 0 ? TimeSpan.FromSeconds(stall) : null,
                Renewal = search.Renewal,

                // Told where the running operation says everything else, looked up as each wait tells.
                Tell = static told => Waits.Told(told),
            }
            : null;

        if (host.Unserved(Tools) is { } unserved)
        {
            throw new ArgumentException(unserved, nameof(host));
        }
    }

    /// <summary>The tools this run is offered, by name.</summary>
    public IReadOnlyList<AgentToolDefinition> Tools { get; }

    /// <summary>What a call a cut ended in flight is answered: why its turn was cut, and that it may have run part way.</summary>
    /// <param name="why">Why the turn was cut.</param>
    public static string Interrupted(string why) => $"interrupted: {ReportText.Clause(why)}; it may have run part way";

    /// <summary>What a call a cut came before is answered: it never ran.</summary>
    /// <param name="why">Why the turn was cut.</param>
    public static string NotRun(string why) => $"not run: {why}";

    /// <summary>What the run's calls came to so far.</summary>
    public AgentToolTally Tally { get; } = new();

    /// <summary>The tool's own version, as a server of its tools names itself.</summary>
    public string ToolVersion => _host.Identity.Current.Version;

    /// <summary>
    /// Runs the calls of one turn: those that read together, at most <see cref="MostTogether"/> at once, each that writes
    /// or runs alone, after every call before it and before every call after - but that the reads of files asked right after a
    /// build or a test run beside it (<see cref="AgentTools.LetsReadsBy"/>); the answers in the order of the calls.
    /// </summary>
    /// <remarks>
    /// A turn <paramref name="cut"/> cuts - the run pausing, the step past its time - still answers every call, so the
    /// conversation it is appended to stays whole: a call in flight is cancelled, a child it started with all that started,
    /// and answered <see cref="Interrupted"/>, with what the cut left of the call's making after it where it left something
    /// (<see cref="StoppedLeavingException.Told(string, Exception)"/>); a call not begun is never run, and answered <see cref="NotRun"/>. The hard
    /// stop answers nothing: it ends the turn where it stands.
    /// </remarks>
    /// <param name="calls">The turn's calls, in the order the model made them.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    /// <param name="cut">What may cut the turn, and why; none where nothing does.</param>
    public async Task<IReadOnlyList<AgentToolCallResult>> RunTurnAsync(IReadOnlyList<AgentToolCallRequest> calls, CancellationToken cancellationToken, AgentTurnCut? cut = null)
    {
        ArgumentNullException.ThrowIfNull(calls);

        var results = new AgentToolCallResult[calls.Count];
        var reads = new List<int>();
        using var either = cut is null ? null : CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, cut.Token);
        var token = either?.Token ?? cancellationToken;

        async Task<AgentToolCallResult> OneAsync(AgentToolCallRequest call)
        {
            var started = _host.Clock.GetTimestamp();

            if (cut?.Why is { } before && !cancellationToken.IsCancellationRequested)
            {
                Tally.Called();

                return await EndedAsync(call, await KeptAsync(call, Answer.Failed(NotRun(before))).ConfigureAwait(false), started).ConfigureAwait(false);
            }

            try
            {
                return await RunAsync(call, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException stopped) when (cut?.Why is { } why && cut.Token.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                // What the cut left of the call's making - a leg tool's copy it could not take back - is said in the answer.
                return await EndedAsync(call, await KeptAsync(call, Answer.Failed(StoppedLeavingException.Told(Interrupted(why), stopped))).ConfigureAwait(false), started).ConfigureAwait(false);
            }
        }

        async Task ReadsAsync()
        {
            foreach (var chunk in reads.Chunk(MostTogether))
            {
                var answered = await Task.WhenAll(chunk.Select(at => OneAsync(calls[at]))).ConfigureAwait(false);

                for (var index = 0; index < chunk.Length; index++)
                {
                    results[chunk[index]] = answered[index];
                }
            }

            reads.Clear();
        }

        for (var at = 0; at < calls.Count; at++)
        {
            if (Alone(calls[at]))
            {
                await ReadsAsync().ConfigureAwait(false);
                var alone = at;

                while (AgentTools.LetsReadsBy(calls[alone].Name) && at + 1 < calls.Count && AgentTools.ReadsBeside(calls[at + 1].Name))
                {
                    reads.Add(++at);
                }

                var running = OneAsync(calls[alone]);
                await Task.WhenAll(running, ReadsAsync()).ConfigureAwait(false);
                results[alone] = await running.ConfigureAwait(false);
            }
            else
            {
                reads.Add(at);
            }
        }

        await ReadsAsync().ConfigureAwait(false);

        return results;
    }

    /// <summary>Runs one call, decided first, and records what it did.</summary>
    /// <param name="call">The call.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    /// <exception cref="UntoldPathException">
    /// Where the graph sync after the call's write met a place the walk could not see past, which is named: raised once the
    /// call is kept and ended as answered, the write standing.
    /// </exception>
    public async Task<AgentToolCallResult> RunAsync(AgentToolCallRequest call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);

        var started = _host.Clock.GetTimestamp();
        var ended = await EndedAsync(call, await CallAsync(call, cancellationToken).ConfigureAwait(false), started).ConfigureAwait(false);
        RaiseMet();

        return ended;
    }

    /// <summary>
    /// Runs one call as <see cref="RunAsync"/> does - decided first, recorded, its answer masked and paged - for a client whose
    /// own stream tells the call's end: Claude Code's, whose calls of the engine's tool server end in its stream. A stop that
    /// ended the call having left something is raised as it came, what it left kept for that client to say
    /// (<see cref="TakeStopLeft"/>), for no reply to a stopped call is read. Calls asked together stand as a turn's do: one that
    /// stands alone (<see cref="Alone"/>) after each asked before it and before each asked after, so no edit lands under a leg's run -
    /// and a read of files asked after a build or a test began waits for none of it (<see cref="AgentTools.LetsReadsBy"/>).
    /// Of those that run together at most <see cref="MostTogether"/> do at once, but a wait for a call under way, which does no work.
    /// </summary>
    /// <param name="call">The call.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    /// <exception cref="UntoldPathException">
    /// Where the graph sync after the call's write met a place the walk could not see past, which is named: raised once the
    /// call is kept as answered, the write standing.
    /// </exception>
    public async Task<AgentToolCallResult> ServeAsync(AgentToolCallRequest call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);

        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task before;

        lock (_turns)
        {
            if (Alone(call))
            {
                before = Task.WhenAll(_lastAlone, _lastTogether);

                // What the reads beside a build or a test wait for: what it waits for that may write.
                _lastWriting = AgentTools.LetsReadsBy(call.Name) ? _lastWriting : ended.Task;
                _lastAlone = ended.Task;
                _lastTogether = _lastWriting == ended.Task ? Task.CompletedTask : _lastTogether;
            }
            else
            {
                before = AgentTools.ReadsBeside(call.Name) ? _lastWriting : _lastAlone;
                _lastTogether = _lastTogether.IsCompleted ? ended.Task : Task.WhenAll(_lastTogether, ended.Task);
            }
        }

        try
        {
            // Its place is taken as it is asked; the call itself never runs on its asker's thread.
            await before.WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.ForceYielding);

            if (Alone(call) || call.Name == AgentTools.WaitCall)
            {
                return await ServedAsync(call, cancellationToken).ConfigureAwait(false);
            }

            await _together.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                return await ServedAsync(call, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _ = _together.Release();
            }
        }
        finally
        {
            // One stopped as it waited holds the calls after it until those before it end.
            _ = before.ContinueWith(_ => ended.TrySetResult(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    // The served calls' order: the last that stands alone, the last of those that no read runs beside, and the calls asked together since that one.
    private readonly Lock _turns = new();

    // How many served calls that run together do at once.
    private readonly SemaphoreSlim _together = new(MostTogether, MostTogether);
    private Task _lastWriting = Task.CompletedTask;
    private Task _lastAlone = Task.CompletedTask;
    private Task _lastTogether = Task.CompletedTask;

    private async Task<AgentToolCallResult> ServedAsync(AgentToolCallRequest call, CancellationToken cancellationToken)
    {
        AgentToolCallResult kept;

        try
        {
            kept = await CallAsync(call, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException stopped) when (KnownCauses.Stop(stopped))
        {
            // What the stop left of the call is kept for the client to say, and the stop goes on as it came.
            KeepLeft(call.Id, stopped);

            throw;
        }

        RaiseMet();

        return kept;
    }

    /// <summary>Keeps what <paramref name="stopped"/>, the stop of the call <paramref name="call"/>, left, where it left something (<see cref="TakeStopLeft"/>).</summary>
    private void KeepLeft(string call, OperationCanceledException stopped)
    {
        if (StoppedLeavingException.SaidOf(stopped) is not { } left)
        {
            return;
        }

        lock (_stopLeft)
        {
            if (!_stopLeftOf.TryGetValue(call, out var ends))
            {
                _stopLeftOf.Add(call, ends = []);
            }

            ends.Add(_stopLeft.AddLast(left));
        }
    }

    /// <summary>
    /// Takes what the served calls a stop ended left (<see cref="ServeAsync"/>), as one clause in the order they ended: the
    /// call asked as <paramref name="call"/>'s alone, or every call's still kept where it is null - each taken once, so
    /// whoever takes it says it once. Null where none left anything, or it was taken already. Work linear in what is taken:
    /// one call's found by its id, never by a walk of the others'.
    /// </summary>
    /// <param name="call">The call asked as, by the id it was asked as; null for every call's.</param>
    public string? TakeStopLeft(string? call = null)
    {
        lock (_stopLeft)
        {
            var taken = new List<string>();

            if (call is null)
            {
                for (var end = _stopLeft.First; end is not null; end = end.Next)
                {
                    Work.Step();
                    taken.Add(end.Value);
                }

                _stopLeft.Clear();
                _stopLeftOf.Clear();
            }
            else if (_stopLeftOf.Remove(call, out var ends))
            {
                foreach (var end in ends)
                {
                    Work.Step();
                    taken.Add(end.Value);
                    _stopLeft.Remove(end);
                }
            }

            return StoppedLeavingException.Joined(taken);
        }
    }

    /// <summary>
    /// Raises what a call met that ends the run, where one did, once the call is kept as answered: the place a sync of the graph behind the
    /// run's writes met that the walk could not see past (<see cref="ToldBehindAsync"/>), the write standing, as every untold path is
    /// (13, naming the place) - never turned into the write's failure, nor a failed answer the run goes on past; and a disk
    /// with no room for a file downloaded (16, naming where), which no other call of the run would find room on.
    /// </summary>
    private void RaiseMet()
    {
        if (Interlocked.Exchange(ref _met, null) is { } met)
        {
            ExceptionDispatchInfo.Throw(met);
        }
    }

    /// <summary>
    /// Runs one call - decided first, recorded, its answer masked and paged - and keeps it (<see cref="ServeAsync"/>); every
    /// read of a graph's view it makes waits on <paramref name="cancellationToken"/> (<see cref="CodebaseGraphRead.AskedBy"/>).
    /// </summary>
    /// <param name="call">The call.</param>
    /// <param name="cancellationToken">The call's stop: the hard stop, with the turn's cut where the turn has one.</param>
    private async Task<AgentToolCallResult> KeptCallAsync(AgentToolCallRequest call, CancellationToken cancellationToken)
    {
        Tally.Called();
        Answer answer;

        // What a call that writes knows of its files it knows at once, whatever becomes of its answer.
        var viewing = Alone(call) ? null : _viewed.Begin();

        // Every read of the graph's view the call makes - its tool's, a narrowed read's - waits on this call's stop, never
        // the stop of the call that made the view, ended by now (CodebaseGraphRead.AskedBy).
        using var asked = CodebaseGraphRead.AskedBy(cancellationToken);

        // What works in the tree never waits for the graph: its sync gives way, and goes on once the call ended.
        using var aside = WorksInTheTree(call) && _run.Graph?.Behind is { } behind ? await behind.StandAsideAsync().ConfigureAwait(false) : null;

        // A side-task's write - a file tool that writes, the graph's edit - holds the main tree's
        // lock for its duration (Locks): the engine's folds and commits wait it out, as it waits out theirs, and its chat
        // says when it waited - the engine's step records say the same of theirs. A read, the graph's among them, takes
        // none, and a leg tool's legs take it themselves. A lock that cannot be taken refuses the call in its own words,
        // recorded as every denial is, and the run goes on.
        MachineWideHold? tree = null;

        if (_run.Ground is { SideTask: true } && Locks(call))
        {
            try
            {
                tree = await _host.TreeLock(_run.Workspace.MainCheckout, cancellationToken).ConfigureAwait(false)
                    ?? throw new OperationCanceledException(cancellationToken);
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                return await KeptAsync(call, Answer.Refused(call.Name, MainTreeWriteLock.Refusal(ex))).ConfigureAwait(false);
            }
        }

        using (tree)
        {
            if (tree is not null && MainTreeWriteLock.WaitedNotice(tree.Waited) is { } waited)
            {
                await _events.EmitAsync(new Notice(waited)).ConfigureAwait(false);
            }

            try
            {
                answer = await WatchedAsync(call, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (!KnownCauses.Stop(ex) && Faulted(ex))
            {
                var said = KnownCauses.EachSaid(ex, static part => part.Message).TrimEnd('.');

                // A write of the conversation's records that failed under the tool - a line of its answer, a message kept, a leg
                // tool's record once its legs had ended - is never the tool's own failure: what it ran, it ran.
                if (KnownCauses.EachKept(ex).OfType<StoreWriteFailure>().FirstOrDefault() is { } unkept)
                {
                    if (!unkept.LeftSaid)
                    {
                        await LeftAsync(unkept).ConfigureAwait(false);
                    }

                    answer = unkept.Done is { } done ? Answer.NotSaid(done, Lost(said)) : Answer.CutOff(Lost(said));
                }
                else
                {
                    answer = Answer.Failed($"{call.Name} failed: {said}");
                }
            }
        }

        await ToldBehindAsync().ConfigureAwait(false);
        return await FittedAsync(call, await KeptAsync(call, answer, cancellationToken).ConfigureAwait(false), viewing).ConfigureAwait(false);
    }

    /// <summary>
    /// The call's answer as the conversation has room for it (<see cref="AgentContextFill.Takes"/>): itself, or, where it has
    /// none, what says so, and what gives it in the conversation the agent goes on in, whose handoff is asked with it. A view of
    /// a file, and a page of an answer kept already, are called for again there, for nothing is lost: the file was not seen
    /// (<see cref="ViewedFiles"/>). Any other answer is kept whole, for <c>read_result</c> to give by the call's id; one that cannot
    /// be kept is given all the same: the context's own end is said, a lost answer is not.
    /// </summary>
    /// <param name="call">The call.</param>
    /// <param name="result">Its answer.</param>
    /// <param name="viewing">The files the call noted as shown; null where it writes.</param>
    private async Task<AgentToolCallResult> FittedAsync(AgentToolCallRequest call, AgentToolCallResult result, ViewedFiles.Call? viewing)
    {
        if (_run.Fill is not { } fill)
        {
            viewing?.Seen();

            return result;
        }

        var again = result.Ok && (viewing is { Noted: true } || call.Name == AgentTools.ReadResult);
        var held = HeldBack(call, result, again);

        if (fill.Takes(result.Text, held))
        {
            viewing?.Seen();

            return result;
        }

        try
        {
            if (!again)
            {
                KeptResults.Of(_host.FileSystem, _run.StepDirectory).KeepAnswer(call.Id, result.Text, result.File);
            }

            return result with { Text = held };
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            await LeftAsync(ex).ConfigureAwait(false);
            viewing?.Seen();

            return result;
        }
    }

    /// <summary>How an answer held back begins, whichever call it is of.</summary>
    internal const string HeldBackUnseen = "[held back unseen: ";

    /// <summary>What stands for an answer the conversation has no room for.</summary>
    private static string HeldBack(AgentToolCallRequest call, AgentToolCallResult result, bool again)
        => string.Create(
            CultureInfo.InvariantCulture,
            $"{HeldBackUnseen}{call.Name} {(!result.Ran ? "did not run" : result.Ok ? "did what it was asked" : "ran and did not do what it was asked")}, and its answer of {result.Text.Length:N0} characters has no room left in this conversation: ask for it no more here. In the one you go on in, {(again ? "make the same call again" : $"{AgentTools.ReadResult} with id '{call.Id}' gives it")}]");

    /// <summary>
    /// Whether <paramref name="call"/> stands alone in its turn - after every call before it and before every call after: a
    /// call of a tool that writes or runs, a leg tool among them, and of the graph tool its <c>edit</c>, the one operation
    /// of it that writes, and its <c>wholeFile</c>, which changes what the narrowed reads beside it would be answered. The reads
    /// of files alone run beside some of them (<see cref="AgentTools.LetsReadsBy"/>). A
    /// call of a tool not given, or whose input does not read, runs nothing, and reads with the rest.
    /// </summary>
    /// <param name="call">The call.</param>
    internal bool Alone(AgentToolCallRequest call)
        => _tools.TryGetValue(call.Name, out var tool)
            && (tool.Barrier || AgentTools.Writes(tool.Name, call.Input) || (tool.Name == AgentGraphSupport.ToolName && AgentTools.GraphOpOf(call.Input) == GraphOp.WholeFile));

    /// <summary>
    /// Whether <paramref name="call"/>, for a side-task, holds the main tree's lock for its duration as it is served: a call
    /// that stands alone (<see cref="Alone"/>) and writes - but a leg tool's, whose legs hold it themselves, each that works
    /// in the main tree once its machine admits it (<see cref="LegTreeHold"/>): held here, a call waiting for its legs'
    /// slots would hold the engine's folds back for as long as it waited. A program's call holds it so too, once its program
    /// is let start.
    /// </summary>
    /// <param name="call">The call.</param>
    internal bool Locks(AgentToolCallRequest call)
        => _tools.TryGetValue(call.Name, out var tool)
            && ((tool.Barrier && !AgentLegCalls.IsOne(tool.Name) && !AgentProgramCalls.IsOne(tool.Name)) || AgentTools.Writes(tool.Name, call.Input));

    /// <summary>
    /// Answers a call that is not run, refused by <paramref name="denied"/> - a call made in a handoff turn, which no tool
    /// runs in - recorded as every denial is.
    /// </summary>
    /// <param name="call">The call.</param>
    /// <param name="denied">Why it is not run.</param>
    public async Task<AgentToolCallResult> RefuseAsync(AgentToolCallRequest call, AgentPolicyAnswer.Denied denied)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(denied);

        Tally.Called();
        var started = _host.Clock.GetTimestamp();

        return await EndedAsync(call, await KeptAsync(call, Answer.Refused(call.Name, denied)).ConfigureAwait(false), started).ConfigureAwait(false);
    }

    /// <summary>Closes the run's records, where they are its own.</summary>
    public void Dispose()
    {
        if (_ownsRecords)
        {
            _records.Dispose();
        }
    }

    /// <summary>
    /// A call's answer recorded: a denial as every denial is, and its text masked - a page of something paged already
    /// given as it is, and any other answer longer than a page kept whole beside the stream and given as its first page - one
    /// that could not be kept a failed call's, said by what failed the write and by no path (<see cref="StoreWriteFailure"/>),
    /// after that the tool ran, where it did, and whether it did what it was asked (<see cref="Unsaid"/>): a call that did its
    /// work is never read as one to make again. An answer the agent may cite carries its number (<see cref="NumberOfAsync"/>).
    /// </summary>
    /// <param name="call">The call.</param>
    /// <param name="answer">Its answer.</param>
    /// <param name="numbering">Stops a wait for the call's number; null for a call that is given none: one refused, or cut before its end.</param>
    private async Task<AgentToolCallResult> KeptAsync(AgentToolCallRequest call, Answer answer, CancellationToken? numbering = null)
    {
        if (answer.Denial is { } denial)
        {
            Tally.Denied();
            await _records.DeniedAsync(call.Name, denial.Subject, denial.Denied).ConfigureAwait(false);
        }

        if (answer.Unsaid is { } unsaid)
        {
            return Unsaid(call, answer, unsaid);
        }

        var number = numbering is { } stop ? await NumberOfAsync(call, answer, stop).ConfigureAwait(false) : null;

        // An answer that is JSON holds its number, so it stays the JSON it is however it is paged; any other says it first.
        var json = AgentLegCalls.IsOne(call.Name);
        var numbered = number is { } within && json ? AgentCallLog.Numbered(answer.Text, within, json) : answer.Text;
        string Said(string shown) => number is { } first && ReferenceEquals(numbered, answer.Text) ? AgentCallLog.Numbered(shown, first, json: false) : shown;

        if (answer.File is not null || answer.Paged)
        {
            return new AgentToolCallResult(call.Id, answer.Ok, Said(_run.Mask.Redact(numbered)), answer.File, answer.Ran, answer.GraphPage);
        }

        try
        {
            var (shown, file) = _records.Kept(call.Id, numbered);

            return new AgentToolCallResult(call.Id, answer.Ok, Said(shown), file, answer.Ran, answer.GraphPage);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // An answer longer than a page whose file could not be written: its first page would name pages nothing gives.
            await LeftAsync(ex).ConfigureAwait(false);

            var unkept = new StoreWriteFailure(ex, ResultLines.Keeping).Message;

            return answer.Ran ? Unsaid(call, answer, Lost(unkept))
                : new AgentToolCallResult(call.Id, Ok: false, $"{call.Name} failed: {unkept}", File: null, answer.Ran, answer.GraphPage);
        }
    }

    /// <summary>
    /// The number a call's answer carries where the run numbers its calls (<see cref="AgentRun.Calls"/>): a later page's the
    /// first page's, a call's of one of the tools a citation may name the next of its agent's work, and null for every other -
    /// a write's, a refusal's, one whose tool did not run. A number that could not be kept is not given, and a person is told
    /// so: an answer that carried it would have the agent cite what no record holds.
    /// </summary>
    private async Task<int?> NumberOfAsync(AgentToolCallRequest call, Answer answer, CancellationToken cancellationToken)
    {
        if (_run.Calls is not { } calls || !answer.Ran || answer.Denial is not null)
        {
            return null;
        }

        try
        {
            if (call.Name == AgentTools.ReadResult)
            {
                return IdAsked(call.Input) is { } id ? calls.NumberOf(calls.IdOf(id)) : null;
            }

            return AgentCallLog.Tools.Contains(call.Name)
                ? calls.Take(call.Id, call.Name, StoredStream.MaskedJson(call.Input, _run.Mask), _run.Mask.Redact(answer.Text), answer.Ok, cancellationToken)
                : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            await LeftAsync(ex).ConfigureAwait(false);
            await _events.EmitAsync(new Notice(_run.Mask.Redact($"the answer of '{call.Name}' carries no number a record could cite: {new StoreWriteFailure(ex, "keeping the call's number").Message}"))).ConfigureAwait(false);

            return null;
        }
    }

    /// <summary>The id a <c>read_result</c> asked for; null where its input names none.</summary>
    private static string? IdAsked(string input) => InputOf(input)?["id"] is JsonValue id && id.TryGetValue<string>(out var asked) ? asked : null;

    /// <summary>A call's input as the object it is; null where it does not read as one.</summary>
    private static JsonObject? InputOf(string input)
    {
        try
        {
            return JsonDepth.ParseNode(input) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// A failed call whose tool ran and whose answer is not given, <paramref name="why"/> a clause that says so: told first that
    /// it ran, and whether it did what it was asked or was cut before its end, so a call that did its work is never read as one
    /// to make again - the one owner of those words, whatever failed.
    /// </summary>
    private AgentToolCallResult Unsaid(AgentToolCallRequest call, Answer answer, string why)
        => new(call.Id, Ok: false, _run.Mask.Redact($"{call.Name} ran and {(answer.Cut ? "was cut before its end" : answer.Ok ? "did what it was asked" : "did not do what it was asked")}, and {why}"), answer.File, answer.Ran, answer.GraphPage);

    /// <summary>The clause that says an answer is lost, as <see cref="Unsaid"/> takes it.</summary>
    private static string Lost(string why) => $"its answer is lost: {why}";

    /// <summary>
    /// Keeps <paramref name="text"/>, what a leg tool's call answered, masked, in <paramref name="file"/> of the call's own
    /// records: null where it is kept; where the file system failed it, the clause that says the answer is lost and why, by
    /// what failed the write and by no path (<see cref="StoreWriteFailure"/>), what the write left said for a person.
    /// </summary>
    private async Task<string?> UnrecordedAsync(string file, string text, CancellationToken cancellationToken)
    {
        try
        {
            _host.FileSystem.CreateDirectory(Path.GetDirectoryName(file)!);
            _host.FileSystem.WriteAllTextAtomic(file, _run.Mask.Redact(text) + "\n", cancellationToken);

            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            await LeftAsync(ex).ConfigureAwait(false);

            return Lost(new StoreWriteFailure(ex, "keeping the call's record").Message);
        }
    }

    /// <summary>
    /// What a failed write of the conversation's records left where it could not take it back, said for a person as every
    /// leftover is (<see cref="Notice"/>): a call is told its failure in no path's words, so what was left is said here or nowhere.
    /// </summary>
    /// <param name="failed">What the write raised.</param>
    private async Task LeftAsync(Exception failed)
    {
        if (TemporaryBeside.Left(failed) is { } left)
        {
            await _events.EmitAsync(new Notice(_run.Mask.Redact($"what this conversation keeps was not all written, and {left}")) { SaysLeft = true }).ConfigureAwait(false);
        }
    }

    /// <summary>A call's end emitted, as the model is given it, with whether its tool ran.</summary>
    private async Task<AgentToolCallResult> EndedAsync(AgentToolCallRequest call, AgentToolCallResult result, long started)
    {
        await _events.EmitAsync(new ToolCallFinished(
            call.Id,
            result.Ok,
            _host.Clock.GetElapsedTime(started),
            StoredStream.MaskedJson(call.Input, _run.Mask),
            result.Text,
            result.File,
            result.Ran,
            result.GraphPage) { GoesOn = result.GoesOn, AnswerOf = result.AnswerOf }).ConfigureAwait(false);

        return result;
    }

    /// <summary>
    /// The call's answer, how far it is kept beside the step's stream while it runs (<see cref="CallProgressFile"/>), for a
    /// person who follows the step - never in the answer - and taken away before the answer is given.
    /// </summary>
    private async Task<Answer> WatchedAsync(AgentToolCallRequest call, CancellationToken cancellationToken)
    {
        var shown = false;
        var progress = new CallProgress(call.Id, call.Name, _run.Mask, _host.Clock, (newest, ending) =>
        {
            shown = true;

            if (_goingOn.TryGetValue(call.Id, out var going))
            {
                going.Newest = newest;
            }

            CallProgressFile.Write(_host.FileSystem, _run.StepDirectory, newest, ending);
            return Task.CompletedTask;
        });

        try
        {
            using (progress.Enter())
            {
                return await AnswerAsync(call, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            await progress.EndAsync().ConfigureAwait(false);

            if (shown)
            {
                CallProgressFile.Remove(_host.FileSystem, _run.StepDirectory, call.Id);
            }
        }
    }

    /// <summary>The call's answer: refused where its tool is not given or its input does not read, else its tool's.</summary>
    private async Task<Answer> AnswerAsync(AgentToolCallRequest call, CancellationToken cancellationToken)
    {
        // Every place it reaches is decided by where the hidden places lead as it begins, by whichever policy.
        using var asked = AgentPolicyCall.Begin();

        if (!_tools.TryGetValue(call.Name, out var tool))
        {
            return Answer.Refused(call.Name, new AgentPolicyAnswer.Denied(
                ToolsRule,
                AgentPolicySource.Builtin,
                $"'{call.Name}' is no tool this step is given: {AgentTools.GivenSaid(Tools.Select(given => given.Name))}"));
        }

        JsonObject input;

        try
        {
            input = JsonDepth.ParseNode(call.Input) as JsonObject ?? throw new JsonException("it is no JSON object");
            ReadWhole(input);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return Answer.NotRun($"{call.Name}'s input does not read as JSON ({ex.Message.TrimEnd('.')}); {Usage(tool)}");
        }

        // An input a tool refuses in its own words, saying why, before the schema would refuse it as one it never knew.
        if (OwnRefusal(tool.Name, input) is { } refused)
        {
            return Answer.NotRun($"{refused}; {Usage(tool)}");
        }

        // A runner whose action could not be read as the tools were offered is answered with why, whatever inputs the call
        // gives, before the schema judges inputs it types none of (AgentLegs.RunnersRefused).
        if (tool.Name == AgentLegCalls.RunRunnerToolName
            && input["runner"] is JsonValue named
            && named.TryGetValue<string>(out var runner)
            && _run.Legs?.RunnersRefused.TryGetValue(runner, out var unread) == true)
        {
            return Answer.NotRun($"the runner '{runner}' was not run, for its action could not be read: {unread}");
        }

        if (JsonSchemaSubset.Problems(_schemas[tool.Name], input) is [_, ..] problems)
        {
            return Answer.NotRun($"{call.Name}'s input does not hold: {string.Join("; ", problems)}; {Usage(tool)}");
        }

        return tool.Name switch
        {
            AgentTools.ViewFile => await ViewAsync(call.Id, input, cancellationToken).ConfigureAwait(false),
            AgentTools.FindFiles => await FindAsync(call.Id, input, cancellationToken).ConfigureAwait(false),
            AgentTools.SearchFiles => await SearchAsync(call.Id, input, cancellationToken).ConfigureAwait(false),
            AgentTools.ReadResult => await ReadResultAsync(call.Id, input, cancellationToken).ConfigureAwait(false),
            AgentTools.GitHistory => await GitHistoryAsync(call.Id, input, cancellationToken).ConfigureAwait(false),
            AgentTools.HarnessRead => await HarnessReadAsync(call.Id, input, cancellationToken).ConfigureAwait(false),
            AgentTools.CreateFile => await Create(input, cancellationToken).ConfigureAwait(false),
            AgentTools.ReplaceInFile => await ReplaceAsync(input, cancellationToken).ConfigureAwait(false),
            AgentTools.InsertInFile => await InsertAsync(input, cancellationToken).ConfigureAwait(false),
            AgentTools.CreateDirectory => CreateDirectory(input),
            AgentTools.DeleteFile => await DeleteFile(input, cancellationToken).ConfigureAwait(false),
            AgentTools.DeleteDirectory => await DeleteDirectory(input, cancellationToken).ConfigureAwait(false),
            AgentTools.MovePath => await MovePath(input, cancellationToken).ConfigureAwait(false),
            AgentTools.WebFetch => await FetchAsync(call.Id, input, cancellationToken).ConfigureAwait(false),
            AgentTools.WebDownload => await DownloadAsync(input, cancellationToken).ConfigureAwait(false),
            AgentTools.WebSearch => await WebSearchAsync(input, cancellationToken).ConfigureAwait(false),
            AgentGraphSupport.ToolName => await GraphAsync(input, cancellationToken).ConfigureAwait(false),
            AgentTools.RequestTestTree => await RequestTestTreeAsync(cancellationToken).ConfigureAwait(false),
            AgentMeasureSupport.ToolName => await MeasureAsync(call.Id, input, cancellationToken).ConfigureAwait(false),
            AgentLegCalls.ListTestsToolName => await ListTestsAsync(call.Id, input, cancellationToken).ConfigureAwait(false),
            AgentLegCalls.BuildToolName => await BuildLegAsync(call.Id, input, cancellationToken).ConfigureAwait(false),
            AgentLegCalls.RunRunnerToolName => await RunRunnerAsync(call.Id, input, cancellationToken).ConfigureAwait(false),
            AgentProgramCalls.ToolName => await RunProgramAsync(call.Id, input, cancellationToken).ConfigureAwait(false),
            AgentProgramCalls.ListToolName => await RunProgramsAsync(call.Id, input, cancellationToken).ConfigureAwait(false),
            AgentTools.SearchIssues => await SearchIssuesAsync(call.Id, input, cancellationToken).ConfigureAwait(false),
            AgentTools.ListSlices => await ListSlicesAsync(call.Id, cancellationToken).ConfigureAwait(false),
            AgentTools.FileIssue => await FileIssueAsync(input, cancellationToken).ConfigureAwait(false),
            AgentTools.AmendIssue => await AmendIssueAsync(input, cancellationToken).ConfigureAwait(false),
            AgentTools.CloseIssue => await CloseIssueAsync(input, cancellationToken).ConfigureAwait(false),
            AgentTools.NoteSlice => await NoteSliceAsync(input, cancellationToken).ConfigureAwait(false),
            AgentTools.KeepStanding => KeepStanding(input),
            _ => throw new InvalidOperationException($"the runtime offers '{tool.Name}' and runs no such tool"),
        };
    }

    /// <summary>
    /// One call of the run's graph tool, answered by the tool it was given and recorded as each of its calls is: a usage
    /// the agent can correct is answered as a failed call with the tool's own words, a refusal with the policy's, recorded
    /// as every denial is. An edit the tool made counts among the files written, and is followed as every write is; the
    /// files whose lines a page served, and the one an edit wrote, count as views of them for the edit check - each as its
    /// lines were read, or as the edit wrote it - as a <c>view_file</c> is a view of the bytes it read; a
    /// <c>wholeFile</c> that lifted the narrowing of reads is an escape <c>stated</c>, recorded as the tool made it - its
    /// file as the view holds it, with the agent's reason.
    /// </summary>
    /// <param name="input">The call's input, its <c>op</c> among it.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    private async Task<Answer> GraphAsync(JsonObject input, CancellationToken cancellationToken)
    {
        var support = _run.Graph!;

        if (support.Tool is not { } tool)
        {
            return Answer.Failed(support.Gone ?? "no codebase graph was built for this run, and the graph tool answers nothing");
        }

        // An edit is answered by its own file, read alone; whatever else is asked of the graph is asked of everything written before.
        if (input["op"]?.GetValue<string>() is { } named && CodebaseGraphTool.OpOf(named) is { } op && CodebaseGraphTool.Read.Contains(op))
        {
            await GraphUpToDateAsync(cancellationToken).ConfigureAwait(false);
        }

        var operations = support.Operations ?? CodebaseGraphTool.Operations(write: true, narrow: false);
        var answer = await tool.RunAsync(input, operations, cancellationToken).ConfigureAwait(false);

        support.Recorded?.Invoke(GraphCallLine.Of(input["op"]?.GetValue<string>(), answer));

        // The files an answer names are its view's, relative to the tree it is of: each is that tree's, by the tool's own rule.
        if (answer.Outcome == GraphToolOutcome.Wrote && answer.Path is { } wrote)
        {
            // The graph is told of each of the run's writes, an edit of its own among them.
            await WroteAsync(AgentGraphSupport.ToolName, tool.FullOf(wrote)).ConfigureAwait(false);
        }

        // A file the answer's page served lines of is viewed as those lines were read - an edit's as it wrote it - never as
        // it stands now: a page read from what page 1 kept leaves the file as page 1 read it, and an edit made from its
        // lines after the file changed is refused as changed since viewed.
        foreach (var viewed in answer.Viewed)
        {
            _viewed[tool.FullOf(viewed.Path)] = viewed.Digest;
        }

        if (answer.Escape is { } escape)
        {
            support.Recorded?.Invoke(escape);
        }

        return answer.Outcome switch
        {
            GraphToolOutcome.Usage => Answer.Failed(answer.Text),
            GraphToolOutcome.Refused when answer.Denied is { } denied => Answer.Refused(answer.Path ?? AgentGraphSupport.ToolName, denied),
            GraphToolOutcome.Refused => Answer.Failed(answer.Text),
            _ => Answer.Done(answer.Text) with { GraphPage = answer.PageOf },
        };
    }

    /// <summary>
    /// One call of the run's measure tool, answered by what it was given and recorded as each of its calls is: the call's
    /// leg, the tests it named and its cell said back with what they showed - the run's verdict and its detail where the cell
    /// measured, the reason where it could not be, and where the records are (<see cref="AgentMeasureSupport.Said"/>) - so
    /// the agent's record cites the id of a call whose input and answer the run's stored stream holds whole. What it
    /// answered is kept, masked, in the call's own records (<see cref="AgentMeasureSupport.RecordFileOf"/>), under the id
    /// the stream records it by, beside the ledger of the run it made: what a closure check reads of what the call measured,
    /// never the stream's capped text of it.
    /// </summary>
    /// <param name="callId">The call's id, as the run's stored stream records it.</param>
    /// <param name="input">The call's input, its leg, tests and cell among it.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    private async Task<Answer> MeasureAsync(string callId, JsonObject input, CancellationToken cancellationToken)
    {
        string Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : string.Empty;

        if (SecretIn(input) is { } secret)
        {
            return secret;
        }

        var records = AgentMeasureSupport.RecordsOf(_run.StepDirectory, callId);
        IReadOnlyList<string> tests = input["tests"] is JsonArray named ? [.. named.Select(Text)] : [];
        var asked = new AgentMeasureCall(callId, Text(input["leg"]), tests, Text(input["cell"]), records) { LogNamed = LogNamed, DigestRead = DigestRead, HoldTree = LegTreeHold };
        var answer = await _run.Legs!.Measure!(asked, cancellationToken).ConfigureAwait(false);
        var said = AgentMeasureSupport.Said(asked, answer).ToText(AgentEnvelope.Written);
        var passed = answer.Done;
        var lost = await UnrecordedAsync(AgentMeasureSupport.RecordFileOf(_run.StepDirectory, callId), said, cancellationToken).ConfigureAwait(false);

        return lost is not null ? Answer.NotSaid(passed, lost)
            : passed ? Answer.Done(said)
            : Answer.Failed(said);
    }

    /// <summary>
    /// Reads every string <paramref name="node"/> holds, at any depth and in a loop (<see cref="JsonWalk"/>), so a text no
    /// string holds - half of a surrogate pair, which the parser lets by - refuses the input here rather than meeting a tool.
    /// </summary>
    private static void ReadWhole(JsonNode? node)
    {
        foreach (var (_, each) in JsonWalk.Descendants(node))
        {
            if (each is JsonValue value && value.GetValueKind() == JsonValueKind.String)
            {
                _ = value.GetValue<string>();
            }
        }
    }

    /// <summary>
    /// Why <paramref name="input"/> is refused in <paramref name="tool"/>'s own words, before its schema reads it; null where
    /// it is not: <c>harness_read</c>'s verb of the tool's that is not served, or an option of the verb's that is not given, each
    /// with why (<see cref="HarnessReadVerbs.Refusal"/>);
    /// <c>read_result</c>'s <c>item</c> that is no item's id (<see cref="Results.ResultDigest.ItemIds.Read"/>), or beside a
    /// <c>page</c>, which would be read of the id and answered of the item.
    /// </summary>
    private static string? OwnRefusal(string tool, JsonObject input) => tool switch
    {
        AgentTools.HarnessRead => HarnessReadVerbs.Refusal(input),
        AgentTools.WebDownload when input["url"] is null == input["path"] is null
            => "give either url, the file to download, or path, a file web_download kept already",
        AgentTools.WebDownload when input["path"] is not null && (input["unpack"] is null || input["unpack"] is JsonValue unpack && unpack.TryGetValue<bool>(out var asked) && !asked)
            => "path is a file kept already, so it is taken with unpack: true",
        AgentTools.ReadResult when input["item"] is JsonValue item && item.TryGetValue<string>(out var id) && Results.ResultDigest.ItemIds.Read(id) is null
            => $"item '{ReportText.Printable(id)}' is no item's id: d, f or u and a whole number from 1, as a root's row gives it",
        AgentTools.ReadResult when input["item"] is not null && input["page"] is not null
            => "page is not taken with item: an item's answer is given from its first page, and each page after it by this call's own id",
        _ => null,
    };

    /// <summary>How a tool is called, said in a refused call's answer: each member it takes, the required ones marked.</summary>
    private static string Usage(AgentToolDefinition tool)
    {
        var schema = JsonDepth.ParseNode(tool.Schema)!.AsObject();
        var required = schema["required"]!.AsArray().Select(name => name!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);

        return $"{tool.Name} takes " + string.Join(", ", schema["properties"]!.AsObject().Select(member =>
            $"{member.Key}{(required.Contains(member.Key) ? string.Empty : "?")} ({TypeSaid(member.Value!)})"));
    }

    /// <summary>
    /// A member's type as a refused call's answer says it: its type, or each its <c>anyOf</c> allows as a type union is said
    /// (<see cref="ReportText.Union"/>: <c>string or integer or null</c>), each member of it a type that may be a union itself.
    /// </summary>
    private static string TypeSaid(JsonNode member)
        => member["type"] is { } type
            ? type.GetValue<string>()
            : ReportText.Union(member["anyOf"]!.AsArray().Select(each => TypeSaid(each!)));

    /// <summary>
    /// Whether a tool's fault is told the model as its answer: a file system's, a process's, a bound's and git's - never a
    /// defect of this tool's own, which is raised: a guard's refusal of a null or of a value out of its range, a record's
    /// line holding a line break among them (<see cref="AppendLog.Append"/>). A path spelled as no place is refused before
    /// any tool acts on it (<see cref="ConfinedPaths"/>), never told as a fault; nor is a place the harness cannot look
    /// into, bare or carried by a refusal - a write's leftover said beside one among them - which ends the command 13,
    /// naming the place: a failure no place made is told, by the one rule of it (<see cref="KnownCauses.Unplaced"/>). Several
    /// raised together - the lines a phase of <c>harness_read</c> could not tell, raised once it has ended - are told where
    /// each is such a fault (<see cref="KnownCauses.EachIs"/>), each in its own words, the first first; one that is not is
    /// what they end as.
    /// </summary>
    private static bool Faulted(Exception ex)
        => KnownCauses.EachIs(ex, static part => KnownCauses.Unplaced(part) || part is ProgramStartException or NotSupportedException
            or System.Text.DecoderFallbackException or System.Text.EncoderFallbackException
            or (ArgumentException and not (ArgumentNullException or ArgumentOutOfRangeException)));

    /// <summary>A place a read reaches, decided: held to the roots, then asked of the policy.</summary>
    private ConfinedPath ReadPlace(string path) => _reach.Read(path);

    /// <summary>
    /// A directory a search reaches, decided: held to the roots, then asked of the policy as a read of it, never refused
    /// for a place no action reaches that it holds: these tools decide each file beneath it as its own read
    /// (<c>MayRead</c>), so such a place is left out and counted, never read,
    /// and the main checkout, which holds the tool's own credential slots and which an agent that only reads reads beside
    /// its own tree, is searched for the rest.
    /// </summary>
    private ConfinedPath SearchPlace(string path) => _reach.Read(path);

    /// <summary>
    /// A place a write reaches, decided: held to the writable roots and through no link, then asked of the policy. One in the
    /// agent's scratch has the scratch made first, for git to ignore what is written there (<see cref="AgentScratch"/>).
    /// </summary>
    private ConfinedPath WritePlace(string path)
    {
        var place = _reach.Write(path);

        if (place is { Denied: null, Full: { } full } && _run.Ground is { } ground && AgentPolicy.Beneath(AgentScratch.Of(ground.WorkingDirectory), full, _host.Platform.PathComparison) is not null)
        {
            AgentScratch.Ready(_host.FileSystem, ground.WorkingDirectory);
        }

        return place;
    }

    /// <summary>
    /// A place a tool takes away - a file or a directory deleted, the source of a move - decided: held to the writable roots
    /// and through no link, as a write's is, then asked of the policy as a delete (<see cref="AgentPolicy.Delete"/>) with
    /// what git says of it now - a file with whether git lists it untracked, a directory as one each path of which its tool
    /// decides on its own (<see cref="HeldAsync"/>).
    /// </summary>
    /// <param name="path">The path as the agent gave it.</param>
    /// <param name="cancellationToken">Stops git.</param>
    private async Task<ConfinedPath> TakenPlaceAsync(string path, CancellationToken cancellationToken)
    {
        var confined = _paths.Write(path);

        if (confined.Full is not { } full)
        {
            return confined;
        }

        // Asked only of a ground that holds the record of its step's start: no other's deletes are told apart, and git and the
        // disk are not asked for one.
        var untracked = _run.Ground?.StepStart is not null
            && (_host.FileSystem.KindOf(full) == PathKind.Directory || (await UntrackedAsync([full], cancellationToken).ConfigureAwait(false)).Count > 0);

        return confined.Allowed(decided => _policy.Delete(decided, untracked));
    }

    /// <summary>
    /// Which of <paramref name="paths"/> git lists untracked in the step's worktree now - neither tracked nor ignored, each
    /// by its own name - asked only where the step's ground holds the record of its start (<see cref="AgentPolicyGround.StepStart"/>),
    /// whose worktree it is, for the policy to tell what the step made itself apart by: none where the ground holds none,
    /// and none of a path outside that worktree, which the step's writes narrow nothing of.
    /// </summary>
    /// <param name="paths">The paths, absolute.</param>
    /// <param name="cancellationToken">Stops git.</param>
    private async Task<IReadOnlySet<string>> UntrackedAsync(IReadOnlyCollection<string> paths, CancellationToken cancellationToken)
    {
        var comparer = StringComparer.FromComparison(_host.Platform.PathComparison);

        if (_run.Ground?.StepStart is not { } start)
        {
            return new HashSet<string>(comparer);
        }

        var beneath = paths
            .Select(path => (Full: path, Relative: AgentPolicy.Beneath(start.Worktree, path, _host.Platform.PathComparison)))
            .Where(path => path.Relative is not null)
            .ToList();

        if (beneath.Count == 0)
        {
            return new HashSet<string>(comparer);
        }

        var listed = await new TreeGit(_host.Git, start.Mended).ListWorkingFilesAsync(start.Worktree, [.. beneath.Select(path => path.Relative!)], cancellationToken).ConfigureAwait(false);
        var untracked = listed.Where(file => file.Untracked && file.Name.IsUtf8).Select(file => file.Name.Text).ToHashSet(comparer);

        return beneath.Where(path => untracked.Contains(path.Relative!)).Select(path => path.Full).ToHashSet(comparer);
    }

    /// <summary>The place an open file stands at, decided (<see cref="DecidedPlaces.Opened"/>).</summary>
    private ConfinedPath OpenedPlace(string final, bool write) => _reach.Opened(final, write);

    /// <summary>A member's text, or null where the input leaves it out.</summary>
    private static string? Text(JsonObject input, string name) => input[name]?.GetValue<string>();

    /// <summary>A member's whole number, or null where the input leaves it out, read exactly by the reader of the runtime's own tools' whole numbers (<see cref="AgentTools.WholeOf"/>, through the one exact reader of a whole number's value, <see cref="JsonSchemaSubset.WholeValue"/>), within its schema's bounds, which the call was held to before its tool ran.</summary>
    private static long? Number(JsonObject input, string name) => input[name] is { } node ? AgentTools.WholeOf(node) : null;

    /// <summary>A member's flag, false where the input leaves it out.</summary>
    private static bool Flag(JsonObject input, string name) => input[name]?.GetValue<bool>() ?? false;

    /// <summary>A count said as a person reads it.</summary>
    private static string Count(long count) => count.ToString(CultureInfo.InvariantCulture);

    /// <summary>The hash of a file's bytes, as an edit compares it.</summary>
    private static string Hash(ReadOnlySpan<byte> bytes) => FileContentHash.Of(bytes);

    /// <summary>
    /// What a call answered, before it is recorded, and whether its tool ran: every answer but a refusal and one its tool
    /// gave before doing any of its work (<see cref="NotRun"/>) is one of a tool that ran, however it ended - a leg tool
    /// whose build or tests failed among them.
    /// </summary>
    private sealed record Answer(bool Ok, string Text, string? File, (string Subject, AgentPolicyAnswer.Denied Denied)? Denial, bool Ran = true)
    {
        /// <summary>A call that did what it was asked, saying <paramref name="text"/>.</summary>
        public static Answer Done(string text) => new(true, text, null, null);

        /// <summary>A call that failed, saying why.</summary>
        public static Answer Failed(string text) => new(false, text, null, null);

        /// <summary>
        /// A call that failed before its tool did any of its work, saying why: its input did not read, or is not one its tool
        /// takes - a value out of its range, a pattern that does not compile, a place that is not there to search or start
        /// in - or the program it was to run could not be started.
        /// </summary>
        public static Answer NotRun(string text) => new(false, text, null, null, Ran: false);

        /// <summary>A call refused by <paramref name="denied"/>, of <paramref name="subject"/>: recorded as every denial is, its tool never run.</summary>
        public static Answer Refused(string subject, AgentPolicyAnswer.Denied denied) => new(false, denied.Reason, null, (subject, denied), Ran: false);

        /// <summary>An answer whose whole is kept in <paramref name="file"/> already, given as its first page: an answer written a line at a time.</summary>
        public static Answer Kept(bool ok, string text, string file) => new(ok, text, file, null);

        /// <summary>
        /// A call whose tool ran - and did what it was asked, or did not - and whose answer is not given, <paramref name="why"/>
        /// the clause that says so; <paramref name="file"/> the file its whole is kept in, where one is.
        /// </summary>
        public static Answer NotSaid(bool ok, string why, string? file = null) => new(ok, why, file, null) { Unsaid = why };

        /// <summary>A call whose tool a failed write of its answer, or of what it keeps, cut before its end, <paramref name="why"/> the clause that says so.</summary>
        public static Answer CutOff(string why) => NotSaid(ok: false, why) with { Cut = true };

        /// <summary>Whether the tool was cut before its end (<see cref="CutOff"/>).</summary>
        public bool Cut { get; private init; }

        /// <summary>The clause that says why the answer is not given; null where it is.</summary>
        public string? Unsaid { get; init; }

        /// <summary>A page of something paged already - a file viewed, a result read - given as it is, never paged again.</summary>
        public static Answer Page(string text) => new(true, text, null, null) { Paged = true };

        /// <summary>Whether the text is a page of something paged already, given as it is.</summary>
        public bool Paged { get; init; }

        /// <summary>The page past the first of an answer of the graph's it gives, as the graph tool kept it; null for any other.</summary>
        public GraphPageAsk? GraphPage { get; init; }
    }
}

/// <summary>
/// What the harness's runtime runs on: the file system, the platform, git, the phase runner, the fetch, the clock and the
/// tool's environment - one for the process, from which each run of an API client is to open a runtime (<see cref="Open"/>),
/// and each Claude Code launch whose step has the web opens the one its engine's tool server answers from (<see cref="Serve"/>).
/// </summary>
/// <param name="fileSystem">Reads and writes the agent's files.</param>
/// <param name="platform">The platform, whose paths and names compare its way.</param>
/// <param name="git">Lists a work tree's files, and says which of a step's worktree's files it does not track.</param>
/// <param name="phases">Runs the verb <c>harness_read</c> starts as a phase, contained.</param>
/// <param name="sessions">Where a contained child's session is recorded while it runs.</param>
/// <param name="fetch">The harness's own fetch.</param>
/// <param name="identity">The tool's own identity, whose version the engine's tool server names itself by.</param>
/// <param name="clock">Times each call.</param>
/// <param name="environment">The tool's own environment, which a child would otherwise inherit; <see cref="AgentChildEnvironment.Own"/> where none is given.</param>
/// <param name="search">The harness's own web search; none for a host whose runs search no source.</param>
public sealed class AgentToolHost(
    IFileSystem fileSystem,
    IHostPlatform platform,
    IGitClient git,
    PhaseRunner phases,
    ChildSessions sessions,
    HarnessFetch fetch,
    IToolIdentityProvider identity,
    TimeProvider clock,
    Func<IReadOnlyDictionary<string, string>>? environment = null,
    Web.Search.HarnessWebSearch? search = null)
{
    /// <summary>Reads and writes the agent's files.</summary>
    internal IFileSystem FileSystem { get; } = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));

    /// <summary>The platform, whose paths and names compare its way.</summary>
    internal IHostPlatform Platform { get; } = platform ?? throw new ArgumentNullException(nameof(platform));

    /// <summary>Says which of a step's worktree's files git does not track, for a delete of what the step made itself.</summary>
    internal IGitClient Git { get; } = git ?? throw new ArgumentNullException(nameof(git));

    /// <summary>Lists and searches a directory's files.</summary>
    internal AgentFiles Files { get; } = new(git ?? throw new ArgumentNullException(nameof(git)), fileSystem);

    /// <summary>Runs a child as a phase.</summary>
    internal PhaseRunner Phases { get; } = phases ?? throw new ArgumentNullException(nameof(phases));

    /// <summary>Where a contained child's session is recorded.</summary>
    internal ChildSessions Sessions { get; } = sessions ?? throw new ArgumentNullException(nameof(sessions));

    /// <summary>The harness's own fetch.</summary>
    internal HarnessFetch Fetch { get; } = fetch ?? throw new ArgumentNullException(nameof(fetch));

    /// <summary>The tool's own identity, whose version a server of its tools names itself by.</summary>
    internal IToolIdentityProvider Identity { get; } = identity ?? throw new ArgumentNullException(nameof(identity));

    /// <summary>Times each call.</summary>
    internal TimeProvider Clock { get; } = clock ?? throw new ArgumentNullException(nameof(clock));

    /// <summary>The tool's own environment, read as each child starts.</summary>
    internal Func<IReadOnlyDictionary<string, string>> Environment { get; } = environment ?? AgentChildEnvironment.Own;

    /// <summary>The harness's own web search; none for a host whose runs search no source.</summary>
    internal Web.Search.HarnessWebSearch? Search { get; } = search;

    /// <summary>
    /// The program that is this tool, and what it is given before its own command line, which <c>harness_read</c> starts a
    /// verb with (<see cref="DetachedProcessLauncher.Self"/>): a test's seam alone, for a test process is no such program.
    /// </summary>
    internal Func<(string Program, IReadOnlyList<string> Prefix)> Self { get; init; } = DetachedProcessLauncher.Self;

    /// <summary>
    /// Takes the main tree's lock for a side-task's write or run (<see cref="MainTreeWriteLock.HoldAsync"/>): a test's
    /// seam alone, for a lock that cannot be opened is no fault a test can make of the machine's own.
    /// </summary>
    internal Func<string, CancellationToken, Task<MachineWideHold?>> TreeLock { get; init; } = MainTreeWriteLock.HoldAsync;

    /// <summary>Why this host cannot run <paramref name="tools"/>; null where it can: a run offered <c>web_search</c> searches with the harness's own.</summary>
    /// <param name="tools">The tools a run is offered.</param>
    internal string? Unserved(IEnumerable<AgentToolDefinition> tools)
        => Search is null && tools.Any(tool => tool.Name == AgentTools.WebSearch)
            ? "the run's step has sources to search, and its host was given no web search to search them with"
            : null;

    /// <summary>Opens the runtime of <paramref name="run"/>: its tools, its policy and its records.</summary>
    /// <param name="run">The run, whose ground decides every call.</param>
    /// <param name="events">Where its calls' ends, denials and requests of the web are emitted.</param>
    /// <param name="native">
    /// What asks the run's native search - the client's loop, as the run stands when the agent asks - where the run
    /// carries one (<see cref="AgentRun.NativeSearch"/>); null for a run that carries none.
    /// </param>
    /// <exception cref="ArgumentException">
    /// The run was given no ground: no call runs undecided; or it carries a native search and nothing asks it, or is
    /// given an asker and carries no native search.
    /// </exception>
    public AgentToolRuntime Open(AgentRun run, IAgentEventSink events, AgentNativeAsk? native = null)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(events);

        if ((run.NativeSearch is null) != (native is null))
        {
            throw new ArgumentException(
                run.NativeSearch is null ? "the run carries no native search, and the runtime was given one to ask" : "the run carries a native search, and nothing was given to ask it as the run stands",
                nameof(native));
        }

        return new AgentToolRuntime(run, events, this, native: native);
    }

    /// <summary>
    /// Opens the runtime of the tools a Claude Code launch of <paramref name="run"/> takes from the engine's tool server:
    /// those of <paramref name="tools"/> the step is given, recorded in the launch's own records, each call's end told by
    /// the launch's stream (<see cref="AgentToolRuntime.ServeAsync"/>).
    /// </summary>
    /// <param name="run">The run, whose ground decides every call.</param>
    /// <param name="events">The launch's events, where what the records emit goes.</param>
    /// <param name="records">The launch's records, which the runtime writes to and does not close.</param>
    /// <param name="tools">The tools served, by the runtime's names.</param>
    /// <exception cref="ArgumentException">The run was given no ground: no call runs undecided.</exception>
    public AgentToolRuntime Serve(AgentRun run, IAgentEventSink events, AgentCallRecords records, IReadOnlyCollection<string> tools)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(tools);

        return new AgentToolRuntime(run, events, this, records, tools);
    }
}
