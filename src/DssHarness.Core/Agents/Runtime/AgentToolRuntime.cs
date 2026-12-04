using System.Collections.Concurrent;
using System.Globalization;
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
public sealed record AgentToolCallResult(string Id, bool Ok, string Text, string? File, bool Ran);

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
    private readonly ConcurrentDictionary<string, byte> _files = new(StringComparer.Ordinal);

    /// <summary>How many calls were made.</summary>
    public int Calls => Volatile.Read(ref _calls);

    /// <summary>How many were refused.</summary>
    public int Denials => Volatile.Read(ref _denials);

    /// <summary>How many files were written or removed.</summary>
    public int FilesWritten => Volatile.Read(ref _filesWritten);

    /// <summary>How many requests of the web were asked, the refused among them.</summary>
    public int WebRequests => Volatile.Read(ref _webRequests);

    /// <summary>The files read and written, each once, in ordinal order.</summary>
    public IReadOnlyList<string> Files => [.. _files.Keys.Order(StringComparer.Ordinal)];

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
        _files.TryAdd(file, 0);
    }

    /// <summary>Keeps a path read.</summary>
    /// <param name="file">The file or directory read.</param>
    internal void Read(string file) => _files.TryAdd(file, 0);

    /// <summary>Counts a request of the web asked, allowed or refused.</summary>
    internal void Asked() => Interlocked.Increment(ref _webRequests);

    /// <summary>Keeps what the end of a child a call started could not reach or end.</summary>
    /// <param name="what">The child, and what was left.</param>
    internal void LeftRunning(string what) => _uncontained.Enqueue(what);
}

/// <summary>
/// The harness's own tools, run for one agent's run on an API client, and for a Claude Code launch the tools it takes from
/// the engine's tool server (part 03, "The tool runtime"): each call decided before it runs - its tool among those the step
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
/// between them; answers are given in the order the calls were made, every one of them.
/// </remarks>
public sealed partial class AgentToolRuntime : IDisposable
{
    /// <summary>
    /// How many calls that read run at once in a turn: the machine's processors less the share the one owner of reading
    /// beside a build keeps for it (<see cref="CodebaseGraphService.ReadShare"/>), one at the least. Every call runs and is
    /// answered in its order whatever it is: it bounds only how many read at once.
    /// </summary>
    public static int MostTogether { get; } = Math.Max(1, Environment.ProcessorCount / CodebaseGraphService.ReadShare);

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
    private readonly AgentCallRecords _records;
    private readonly bool _ownsRecords;
    private readonly IReadOnlyDictionary<string, AgentToolDefinition> _tools;
    private readonly IReadOnlyDictionary<string, JsonNode> _schemas;
    private readonly ConcurrentDictionary<string, string> _viewed;
    private readonly Web.Search.WebSearchStep? _webSearch;
    private readonly AgentNativeAsk? _native;

    /// <summary>The whole results of the run's calls, which <c>read_result</c> pages: the conversation's, beside its stream.</summary>
    private readonly KeptResults _results;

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

        _policy = new AgentPolicy(host.FileSystem, host.Platform, ground);
        _paths = new ConfinedPaths(host.FileSystem, host.Platform, ground);
        _records = records ?? new AgentCallRecords(host.FileSystem, run, host.Clock, events);
        _ownsRecords = records is null;
        _results = KeptResults.Of(host.FileSystem, run.StepDirectory);
        // The step's tools, chosen by the one owner every client's are (AgentTools.Offered): the runtime's own by the
        // step's capabilities, and the run's graph and leg tools where the run gives them - a graph's edit and
        // wholeFile stand alone in their turn by their operation (Locks, Alone), each leg tool by its row (Barrier).
        var tools = AgentTools.Offered(ground, AgentToolOffer.Of(run)).Where(tool => only?.Contains(tool.Name) != false).ToList();

        Tools = tools;
        _tools = tools.ToDictionary(tool => tool.Name, StringComparer.Ordinal);
        _schemas = Tools.ToDictionary(tool => tool.Name, tool => JsonDepth.ParseNode(tool.Schema)!, StringComparer.Ordinal);
        _viewed = new ConcurrentDictionary<string, string>(StringComparer.FromComparison(host.Platform.PathComparison));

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
    public static string Interrupted(string why) => $"interrupted: {why}; it may have run part way";

    /// <summary>What a call a cut came before is answered: it never ran.</summary>
    /// <param name="why">Why the turn was cut.</param>
    public static string NotRun(string why) => $"not run: {why}";

    /// <summary>What the run's calls came to so far.</summary>
    public AgentToolTally Tally { get; } = new();

    /// <summary>The tool's own version, as a server of its tools names itself.</summary>
    internal string ToolVersion => _host.Identity.Current.Version;

    /// <summary>
    /// Runs the calls of one turn: those that read together, at most <see cref="MostTogether"/> at once, each that writes
    /// or runs alone, after every call before it and before every call after; the answers in the order of the calls.
    /// </summary>
    /// <remarks>
    /// A turn <paramref name="cut"/> cuts - the run pausing, the step past its time - still answers every call, so the
    /// conversation it is appended to stays whole: a call in flight is cancelled, a child it started with all that started,
    /// and answered <see cref="Interrupted"/>; a call not begun is never run, and answered <see cref="NotRun"/>. The hard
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
            catch (OperationCanceledException) when (cut?.Why is { } why && !cancellationToken.IsCancellationRequested)
            {
                return await EndedAsync(call, await KeptAsync(call, Answer.Failed(Interrupted(why))).ConfigureAwait(false), started).ConfigureAwait(false);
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
                results[at] = await OneAsync(calls[at]).ConfigureAwait(false);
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
    public async Task<AgentToolCallResult> RunAsync(AgentToolCallRequest call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);

        var started = _host.Clock.GetTimestamp();

        return await EndedAsync(call, await ServeAsync(call, cancellationToken).ConfigureAwait(false), started).ConfigureAwait(false);
    }

    /// <summary>
    /// Runs one call as <see cref="RunAsync"/> does - decided first, recorded, its answer masked and paged - for a client whose
    /// own stream tells the call's end: Claude Code's, whose calls of the engine's tool server end in its stream.
    /// </summary>
    /// <param name="call">The call.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    public async Task<AgentToolCallResult> ServeAsync(AgentToolCallRequest call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);

        Tally.Called();
        Answer answer;

        // A side-task's write or command - a file tool that writes, a command, the graph's edit - holds the main tree's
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
            catch (HarnessException ex)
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
                answer = await AnswerAsync(call, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException && Faulted(ex))
            {
                answer = Answer.Failed($"{call.Name} failed: {ex.Message.TrimEnd('.')}");
            }
        }

        return await KeptAsync(call, answer).ConfigureAwait(false);
    }

    /// <summary>
    /// Whether <paramref name="call"/> stands alone in its turn - after every call before it and before every call after: a
    /// call of a tool that writes or runs, a leg tool among them, and of the graph tool its <c>edit</c>, the one operation
    /// of it that writes, and its <c>wholeFile</c>, which changes what the narrowed reads beside it would be answered. A
    /// call of a tool not given, or whose input does not read, runs nothing, and reads with the rest.
    /// </summary>
    /// <param name="call">The call.</param>
    internal bool Alone(AgentToolCallRequest call)
        => _tools.TryGetValue(call.Name, out var tool)
            && (tool.Barrier || (tool.Name == AgentGraphSupport.ToolName && GraphOpOf(call.Input) is GraphOp.Edit or GraphOp.WholeFile));

    /// <summary>
    /// Whether <paramref name="call"/>, for a side-task, holds the main tree's lock for its duration as it is served: a call
    /// that stands alone (<see cref="Alone"/>) and writes - but a leg tool's, whose legs hold it themselves, each that works
    /// in the main tree once its machine admits it (<see cref="LegTreeHold"/>): held here, a call waiting for its legs'
    /// slots would hold the engine's folds back for as long as it waited.
    /// </summary>
    /// <param name="call">The call.</param>
    internal bool Locks(AgentToolCallRequest call)
        => _tools.TryGetValue(call.Name, out var tool)
            && ((tool.Barrier && !AgentLegCalls.IsOne(tool.Name)) || (tool.Name == AgentGraphSupport.ToolName && GraphOpOf(call.Input) == GraphOp.Edit));

    /// <summary>The operation a <c>graph</c> call's input asks; null for one that does not read, which runs no operation.</summary>
    /// <param name="input">The call's input, as JSON.</param>
    private static GraphOp? GraphOpOf(string input)
    {
        try
        {
            return JsonDepth.ParseNode(input) is JsonObject members && members["op"] is JsonValue op && op.TryGetValue<string>(out var name)
                ? CodebaseGraphTool.OpOf(name)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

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
    /// given as it is, and any other answer longer than a page kept whole beside the stream and given as its first page.
    /// </summary>
    private async Task<AgentToolCallResult> KeptAsync(AgentToolCallRequest call, Answer answer)
    {
        if (answer.Denial is { } denial)
        {
            Tally.Denied();
            await _records.DeniedAsync(call.Name, denial.Subject, denial.Denied).ConfigureAwait(false);
        }

        var (shown, file) = answer.File is { } kept ? (_run.Mask.Redact(answer.Text), kept)
            : answer.Paged ? (_run.Mask.Redact(answer.Text), null)
            : _records.Kept(call.Id, answer.Text);

        return new AgentToolCallResult(call.Id, answer.Ok, shown, file, answer.Ran);
    }

    /// <summary>A call's end emitted, as the model is given it, with whether its tool ran.</summary>
    private async Task<AgentToolCallResult> EndedAsync(AgentToolCallRequest call, AgentToolCallResult result, long started)
    {
        await _events.EmitAsync(new ToolCallFinished(
            call.Id,
            result.Ok,
            _host.Clock.GetElapsedTime(started),
            _run.Mask.Redact(call.Input),
            result.Text,
            result.File,
            result.Ran)).ConfigureAwait(false);

        return result;
    }

    /// <summary>The call's answer: refused where its tool is not given or its input does not read, else its tool's.</summary>
    private async Task<Answer> AnswerAsync(AgentToolCallRequest call, CancellationToken cancellationToken)
    {
        // A tool an earlier release gave - a conversation it began may call one, its stored tools declaring it - is refused
        // saying why it is gone and which of the step's own tools does its work now (AgentTools.RetiredTools).
        if (!_tools.TryGetValue(call.Name, out var tool))
        {
            var given = Tools.Select(given => given.Name).ToList();

            return Answer.Refused(call.Name, new AgentPolicyAnswer.Denied(
                ToolsRule,
                AgentPolicySource.Builtin,
                AgentTools.Retired(call.Name)?.Refusal(given)
                    ?? $"'{call.Name}' is no tool this step is given: {AgentTools.GivenSaid(given)}"));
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

        if (JsonSchemaSubset.Problems(_schemas[tool.Name], input) is [_, ..] problems)
        {
            return Answer.NotRun($"{call.Name}'s input does not hold: {string.Join("; ", problems)}; {Usage(tool)}");
        }

        return tool.Name switch
        {
            AgentTools.ViewFile => await ViewAsync(call.Id, input, cancellationToken).ConfigureAwait(false),
            AgentTools.FindFiles => await FindAsync(call.Id, input, cancellationToken).ConfigureAwait(false),
            AgentTools.SearchFiles => await SearchAsync(call.Id, input, cancellationToken).ConfigureAwait(false),
            AgentTools.ReadResult => await ReadResultAsync(input, cancellationToken).ConfigureAwait(false),
            AgentTools.GitHistory => await GitHistoryAsync(call.Id, input, cancellationToken).ConfigureAwait(false),
            AgentTools.HarnessRead => await HarnessReadAsync(call.Id, input, cancellationToken).ConfigureAwait(false),
            AgentTools.CreateFile => await Create(input).ConfigureAwait(false),
            AgentTools.ReplaceInFile => await ReplaceAsync(input, cancellationToken).ConfigureAwait(false),
            AgentTools.InsertInFile => await InsertAsync(input, cancellationToken).ConfigureAwait(false),
            AgentTools.CreateDirectory => CreateDirectory(input),
            AgentTools.DeleteFile => await DeleteFile(input, cancellationToken).ConfigureAwait(false),
            AgentTools.DeleteDirectory => await DeleteDirectory(input, cancellationToken).ConfigureAwait(false),
            AgentTools.MovePath => await MovePath(input, cancellationToken).ConfigureAwait(false),
            AgentTools.WebFetch => await FetchAsync(call.Id, input, cancellationToken).ConfigureAwait(false),
            AgentTools.WebSearch => await WebSearchAsync(input, cancellationToken).ConfigureAwait(false),
            AgentGraphSupport.ToolName => await GraphAsync(input, cancellationToken).ConfigureAwait(false),
            AgentMeasureSupport.ToolName => await MeasureAsync(call.Id, input, cancellationToken).ConfigureAwait(false),
            AgentLegCalls.BuildToolName => await BuildLegAsync(call.Id, input, cancellationToken).ConfigureAwait(false),
            AgentLegCalls.RunRunnerToolName => await RunRunnerAsync(call.Id, input, cancellationToken).ConfigureAwait(false),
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

        var operations = support.Operations ?? CodebaseGraphTool.Operations(write: true, narrow: false);
        var answer = await tool.RunAsync(input, operations, cancellationToken).ConfigureAwait(false);

        support.Recorded?.Invoke(GraphCallLine.Of(input["op"]?.GetValue<string>(), answer));

        // The files an answer names are its view's, relative to the tree it is of: each is that tree's, by the tool's own rule.
        if (answer.Outcome == GraphToolOutcome.Wrote && answer.Path is { } wrote)
        {
            // The graph is synced after each of the run's writes, an edit of its own among them.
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
            _ => Answer.Done(answer.Text),
        };
    }

    /// <summary>
    /// One call of the run's measure tool, answered by what it was given and recorded as each of its calls is: the call's
    /// leg, variant, filter and cell said back with what they showed - the run's verdict and its detail where the cell
    /// measured, the reason where it could not be, and where the records are (<see cref="AgentMeasureSupport.Said"/>) - so
    /// the agent's record cites the id of a call whose input and answer the run's stored stream holds whole. What it
    /// answered is kept, masked, in the call's own records (<see cref="AgentMeasureSupport.RecordFileOf"/>), under the id
    /// the stream records it by, beside the ledger of the run it made: what a closure check reads of what the call measured,
    /// never the stream's capped text of it.
    /// </summary>
    /// <param name="callId">The call's id, as the run's stored stream records it.</param>
    /// <param name="input">The call's input, its leg, variant, filter and cell among it.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    private async Task<Answer> MeasureAsync(string callId, JsonObject input, CancellationToken cancellationToken)
    {
        string Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : string.Empty;

        if (SecretIn(input) is { } secret)
        {
            return secret;
        }

        var records = AgentMeasureSupport.RecordsOf(_run.StepDirectory, callId);
        var asked = new AgentMeasureCall(callId, Text(input["leg"]), Text(input["variant"]), Text(input["filter"]), Text(input["cell"]), records) { Reads = Readable, HoldTree = LegTreeHold };
        var answer = await _run.Legs!.Measure!(asked, cancellationToken).ConfigureAwait(false);
        var said = AgentMeasureSupport.Said(asked, answer).ToJsonString(AgentEnvelope.Written);

        _host.FileSystem.CreateDirectory(records);
        _host.FileSystem.WriteAllTextAtomic(AgentMeasureSupport.RecordFileOf(_run.StepDirectory, callId), _run.Mask.Redact(said) + "\n");

        return answer.Measured && answer.Passed ? Answer.Done(said) : Answer.Failed(said);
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
    /// it is not: <c>search_files</c>' <c>max_results</c>, a member it no longer takes, for every hit is given, a page at a
    /// time; <c>harness_read</c>'s verb of the tool's that is not served, or an option of the verb's that is not given, each
    /// with why (<see cref="HarnessReadVerbs.Refusal"/>).
    /// </summary>
    private static string? OwnRefusal(string tool, JsonObject input) => tool switch
    {
        AgentTools.SearchFiles when input.ContainsKey("max_results") => MaxResultsRetired,
        AgentTools.HarnessRead => HarnessReadVerbs.Refusal(input),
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

    /// <summary>A member's type as a refused call's answer says it: its type, or each its <c>anyOf</c> allows, joined by or.</summary>
    private static string TypeSaid(JsonNode member)
        => member["type"] is { } type
            ? type.GetValue<string>()
            : string.Join(" or ", member["anyOf"]!.AsArray().Select(each => TypeSaid(each!)));

    /// <summary>
    /// Whether a tool's fault is told the model as its answer: a file system's, a process's, a bound's and git's - never a
    /// defect of this tool's own, which is raised: a guard's refusal of a null or of a value out of its range, a record's
    /// line holding a line break among them (<see cref="AppendLog.Append"/>). A path spelled as no place is refused before
    /// any tool acts on it (<see cref="ConfinedPaths"/>), never told as a fault.
    /// </summary>
    private static bool Faulted(Exception ex)
        => ex is IOException or UnauthorizedAccessException or HarnessException or ProgramStartException or NotSupportedException
            or System.Text.DecoderFallbackException or System.Text.EncoderFallbackException
            or (ArgumentException and not (ArgumentNullException or ArgumentOutOfRangeException));

    /// <summary>A place a read reaches, decided: held to the roots, then asked of the policy.</summary>
    private Decided ReadPlace(string path) => Decide(_paths.Read(path), full => _policy.Read(full));

    /// <summary>
    /// A directory a search reaches, decided: held to the roots, then asked of the policy as a read of it - never as a
    /// search (<see cref="AgentPolicy.Search"/>), which refuses one that holds a place no action reaches: these tools
    /// decide each file beneath it as its own read (<c>MayRead</c>), so such a place is left out and counted, never read,
    /// and the main checkout, which holds the tool's own credential slots and which an agent that only reads reads beside
    /// its own tree, is searched for the rest.
    /// </summary>
    private Decided SearchPlace(string path) => Decide(_paths.Read(path), full => _policy.Read(full));

    /// <summary>A place a write reaches, decided: held to the writable roots and through no link, then asked of the policy.</summary>
    private Decided WritePlace(string path) => Decide(_paths.Write(path), full => _policy.Write(full));

    /// <summary>
    /// A place a tool takes away - a file or a directory deleted, the source of a move - decided: held to the writable roots
    /// and through no link, as a write's is, then asked of the policy as a delete (<see cref="AgentPolicy.Delete"/>) with
    /// what git says of it now - a file with whether git lists it untracked, a directory as one each path of which its tool
    /// decides on its own (<see cref="HeldAsync"/>).
    /// </summary>
    /// <param name="path">The path as the agent gave it.</param>
    /// <param name="cancellationToken">Stops git.</param>
    private async Task<Decided> TakenPlaceAsync(string path, CancellationToken cancellationToken)
    {
        var confined = _paths.Write(path);

        if (confined.Full is not { } full)
        {
            return new Decided(null, confined.Denied);
        }

        // Asked only of a ground that holds the record of its step's start: no other's deletes are told apart, and git and the
        // disk are not asked for one.
        var untracked = _run.Ground?.StepStart is not null
            && (_host.FileSystem.KindOf(full) == PathKind.Directory || (await UntrackedAsync([full], cancellationToken).ConfigureAwait(false)).Count > 0);

        return Decide(confined, decided => _policy.Delete(decided, untracked));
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

        var listed = await _host.Git.ListWorkingFilesAsync(start.Worktree, [.. beneath.Select(path => path.Relative!)], cancellationToken).ConfigureAwait(false);
        var untracked = listed.Where(file => file.Untracked && file.Name.IsUtf8).Select(file => file.Name.Text).ToHashSet(comparer);

        return beneath.Where(path => untracked.Contains(path.Relative!)).Select(path => path.Full).ToHashSet(comparer);
    }

    /// <summary>
    /// The place an open file stands at, decided: held to the roots by their own names as the system gives an open file's
    /// (<see cref="ConfinedPaths.Opened"/>), then asked of the policy as a write where it is written, else as a read.
    /// </summary>
    private Decided OpenedPlace(string final, bool write) => Decide(_paths.Opened(final, write), full => write ? _policy.Write(full) : _policy.Read(full));

    /// <summary>A place decided: refused where it is not confined to the roots, else as <paramref name="policy"/> answers it - reached only where it allows (<see cref="ConfinedPath.Allowed"/>).</summary>
    private static Decided Decide(ConfinedPath confined, Func<string, AgentPolicyAnswer> policy)
    {
        var allowed = confined.Allowed(policy);

        return new Decided(allowed.Full, allowed.Denied);
    }

    /// <summary>A member's text, or null where the input leaves it out.</summary>
    private static string? Text(JsonObject input, string name) => input[name]?.GetValue<string>();

    /// <summary>A member's whole number, or null where the input leaves it out; one past what an int holds is refused by its caller's bound.</summary>
    private static long? Number(JsonObject input, string name) => input[name] is { } node ? (long)node.GetValue<double>() : null;

    /// <summary>A member's flag, false where the input leaves it out.</summary>
    private static bool Flag(JsonObject input, string name) => input[name]?.GetValue<bool>() ?? false;

    /// <summary>A count said as a person reads it.</summary>
    private static string Count(long count) => count.ToString(CultureInfo.InvariantCulture);

    /// <summary>The hash of a file's bytes, as an edit compares it.</summary>
    private static string Hash(ReadOnlySpan<byte> bytes) => FileContentHash.Of(bytes);

    /// <summary>A place decided: the place, or why it may not be reached.</summary>
    private sealed record Decided(string? Full, AgentPolicyAnswer.Denied? Denied);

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

        /// <summary>A page of something paged already - a file viewed, a result read - given as it is, never paged again.</summary>
        public static Answer Page(string text) => new(true, text, null, null) { Paged = true };

        /// <summary>Whether the text is a page of something paged already, given as it is.</summary>
        public bool Paged { get; init; }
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
