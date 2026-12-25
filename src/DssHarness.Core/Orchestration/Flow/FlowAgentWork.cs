using System.Collections.Concurrent;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>What an agent's work is read with: the run's records, and how one step of it is read.</summary>
/// <param name="Store">Reads the run's records.</param>
/// <param name="FileSystem">Where they are.</param>
/// <param name="Layout">The run's own paths.</param>
/// <param name="Definition">The run's workflow.</param>
/// <param name="Left">Reads what one step left: how it ended, its notes and its answer.</param>
/// <param name="Clock">Times a wait for another open's hold on the work's file.</param>
internal sealed record FlowAgentWorkReader(OrchestrationStore Store, IFileSystem FileSystem, OrchestratorLayout Layout, WorkflowDefinition Definition, Func<FlowWorkedFrom, AgentContinuedStep> Left, TimeProvider Clock);

/// <summary>An agent's work as a step that goes on with it is told of it (<see cref="FlowAgentWork.Told"/>).</summary>
/// <param name="Ended">The steps of it that ended, the one that ended first first, in the work's one file.</param>
/// <param name="Open">The steps of it that began and have not ended: one that waits on a person's answer.</param>
/// <param name="Answered">The step that answered last.</param>
/// <param name="Since">What the rest says.</param>
internal sealed record FlowAgentWorkTold(AgentContinuedVisits Ended, IReadOnlyList<AgentContinuedStep> Open, AgentContinuedStep Answered, AgentWorkSince Since);

/// <summary>
/// The whole work of one agent as one record in order of time: every write of its tree, every call that ran something, every
/// move of the tree, whichever step made it and whether that step has ended, waits or died. What is current is read of that
/// order alone: a call stands where nothing wrote in the tree after it was asked, and nobody asked the same again.
/// </summary>
/// <remarks>
/// The one the session holds of each agent (<see cref="FlowRunHeld.WorkOf"/>): the engine says each step as it changes
/// (<see cref="Say"/>), and whoever asks has the steps' stored streams read on from where the last ask left them, so each event
/// is taken once however many steps go on with the work and in whichever order they are read, for each carries its moment. A
/// session that takes the run up reads them once more. What a write takes back is let go of, so what is held of the calls is
/// what is still true. The steps that ended are appended once each to one file, in the first one's <c>handed/</c>, which a
/// prompt names: neither the prompt nor what a step writes grows with the rounds before it.
/// </remarks>
/// <param name="agent">The agent.</param>
public sealed class FlowAgentWork(string agent)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Step> _steps = new(StringComparer.Ordinal);

    /// <summary>What was said of its steps since the last ask, in order: said on the engine's own thread, which waits for no reading.</summary>
    private readonly ConcurrentQueue<FlowAgentWorked> _said = [];

    /// <summary>The folds that ended and whose entries are not looked at yet.</summary>
    private readonly List<FlowAgentWorked> _folds = [];

    /// <summary>The steps that hold a conversation and have not ended, or whose streams are not read since they did.</summary>
    private readonly HashSet<string> _open = new(StringComparer.Ordinal);

    /// <summary>The last write of each step, and the last move of the tree for each, by when it was.</summary>
    private readonly SortedSet<Written> _writes = [];

    /// <summary>The works told, by the declared step each began with; several where one goes on with another (<see cref="Joined"/>).</summary>
    private readonly Dictionary<string, Thread> _threads = new(StringComparer.Ordinal);

    /// <summary>Takes what the engine says of a step now, or that the run took it back (<see cref="FlowAgentWorked.Dropped"/>): then it is no step of the work, though what it wrote was written.</summary>
    /// <param name="step">The step.</param>
    internal void Say(FlowAgentWorked step) => _said.Enqueue(step);

    /// <summary>
    /// The work as <paramref name="run"/> is told of it: the steps whose chain of resumed work begins where this step's does, or
    /// where that of a step the engine names does (<see cref="FlowStepRun.GoesOnWith"/>). Null where none of them is held, as for
    /// a run made outside the engine.
    /// </summary>
    /// <param name="run">The step.</param>
    /// <param name="reader">What the records are read with.</param>
    /// <param name="numbers">The numbers the agent's calls were answered with; null where none are told.</param>
    /// <param name="movedTo">The commit the tree was brought to for this attempt; null where it stands as it stood.</param>
    /// <param name="cancellationToken">Stops a wait for a holder of the work's file.</param>
    internal FlowAgentWorkTold? Told(FlowStepRun run, FlowAgentWorkReader reader, AgentCallLog? numbers, string? movedTo, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(reader);

        lock (_gate)
        {
            if (ThreadOf(run, reader, reads: true) is not { } thread)
            {
                return null;
            }

            var open = _open.Select(instance => _steps[instance])
                .Where(step => step.Of.Instance != run.Instance && !step.Of.Dropped && step.Root is { } root && ReferenceEquals(_threads.GetValueOrDefault(root), thread))
                .OrderBy(step => step.Last)
                .ToList();
            var left = open.Select(step => reader.Left(step.Of)).ToList();

            if (thread.Ended.Count + left.Count == 0)
            {
                return null;
            }

            WriteEnded(thread, reader, cancellationToken);

            var answered = thread.Answered ?? thread.Ended.LastOrDefault();

            return new FlowAgentWorkTold(thread.File, left, answered?.Left ?? left[^1], SinceOf(run, thread, answered ?? open[^1], numbers, movedTo));
        }
    }

    /// <summary>
    /// What the work keeps of the paths its agent changed, changed by <paramref name="next"/> (<see cref="AgentChangedPaths"/>):
    /// one for every step that goes on with it. Null where none of the steps <paramref name="run"/> goes on with is held.
    /// </summary>
    /// <param name="run">The step.</param>
    /// <param name="reader">What the records are read with.</param>
    /// <param name="next">What is kept next, given what is kept now.</param>
    internal AgentChangedPaths? Changed(FlowStepRun run, FlowAgentWorkReader reader, Func<AgentChangedPaths, AgentChangedPaths> next)
    {
        ArgumentNullException.ThrowIfNull(next);

        lock (_gate)
        {
            return ThreadOf(run, reader, reads: false) is { } thread ? thread.Changes = next(thread.Changes) : null;
        }
    }

    /// <summary>Where the file of the work <paramref name="run"/> goes on with is kept, which its agent reads as a root of its own; null where no step of it ended.</summary>
    /// <param name="run">The step.</param>
    /// <param name="reader">What the records are read with.</param>
    internal string? FolderOf(FlowStepRun run, FlowAgentWorkReader reader)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(reader);

        lock (_gate)
        {
            if (ThreadOf(run, reader, reads: false) is not { } thread)
            {
                return null;
            }

            // What ended and is not read yet is among them: no stream is read to say where they are kept.
            var first = thread.Ended.Take(1)
                .Concat(_open.Select(instance => _steps[instance]).Where(step => step.Of is { Ended: not null, Dropped: false } && step.Root is { } root && ReferenceEquals(_threads.GetValueOrDefault(root), thread)))
                .MinBy(step => step.Of.Ended);

            return first is null ? null : AgentContinuedVisits.FolderOf(DirectoryOf(first, reader));
        }
    }

    /// <summary>The work <paramref name="run"/> goes on with, with everything said of it by now taken - and, where <paramref name="reads"/>, stored; null where none of the steps it goes on with is held.</summary>
    private Thread? ThreadOf(FlowStepRun run, FlowAgentWorkReader reader, bool reads)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(reader);

        TakeWhatWasSaid(reader);

        if (reads)
        {
            TakeWhatWasStored(reader);
        }

        // Its own earlier visits are one declared step, so one of them says the work of all.
        var visits = run.Earlier.EndOf(run.GoesOnWith, newestLast: true) ?? 0;
        var named = run.GoesOnWith.Take(run.GoesOnWith.Count - Math.Max(0, visits - 1)).Select(source => _steps.GetValueOrDefault(source.Instance)?.Root).OfType<string>().ToList();

        return named.Count == 0 ? null : Joined(RootOf(reader.Definition, run.DeclaredIn(reader.Definition)) is { } own ? [.. named, own] : named);
    }

    /// <summary>The declared step whose work <paramref name="placed"/> goes on with, or its own, by its path among the flow.</summary>
    /// <param name="definition">The run's workflow.</param>
    /// <param name="placed">The step; null for one of no place in it.</param>
    private static string? RootOf(WorkflowDefinition definition, FlowScope.Placed? placed)
        => placed is null ? null : ResumeChain.Of(definition, placed)[^1].Path;

    /// <summary>Takes what was said of the steps since the last ask.</summary>
    private void TakeWhatWasSaid(FlowAgentWorkReader reader)
    {
        while (_said.TryDequeue(out var said))
        {
            Work.Step();

            if (_steps.TryGetValue(said.Instance, out var step))
            {
                step.Of = said;
            }
            else
            {
                _steps.Add(said.Instance, step = new Step(said));
            }

            if (said.Type != "reason")
            {
                if (!said.Dropped && WorkflowStepTypes.WritesItsAgentsTree(said.Type))
                {
                    Wrote(step);
                }
                else if (said is { Type: "fold" or "delete-agent", Ended: not null, Dropped: false })
                {
                    _folds.Add(said);
                }

                continue;
            }

            step.Root ??= RootOf(reader.Definition, said.Place);

            if (step.Root is { } root)
            {
                ThreadOf(root).Scopes.Add(said.Scope);
            }

            if (step.Ended is not null && (said.Dropped || said.Ended != step.Ended))
            {
                // It ran again, or was taken back: where it ends once more, that is after what ended since.
                if (step.Root is { } was)
                {
                    ThreadOf(was).Leave(step);
                }

                step.Ended = null;
            }

            if (step.Ended is null)
            {
                _open.Add(said.Instance);
            }
        }
    }

    /// <summary>Takes what the folds that ended merged, and what the open steps' streams gained since they were last read: each event once.</summary>
    private void TakeWhatWasStored(FlowAgentWorkReader reader)
    {
        if (_folds.Count > 0)
        {
            // A fold writes in its agent's tree the merges of what both trees changed, and nothing else.
            var merged = (reader.Store.ReadFolds(reader.Layout)?.FoldsOfAgent(agent) ?? []).Where(fold => fold.Paths.Any(path => path.What == "merged")).Select(fold => fold.Instance).OfType<string>().ToHashSet(StringComparer.Ordinal);

            foreach (var fold in _folds.Where(fold => merged.Contains(fold.Instance)))
            {
                Wrote(_steps[fold.Instance]);
            }

            _folds.Clear();
        }

        var reads = reader.Store.ReadAgent(reader.Layout, agent) is { Reads: true };

        foreach (var step in _open.Select(instance => _steps[instance]).OrderBy(step => step.Of.Ended ?? DateTimeOffset.MaxValue).ToList())
        {
            ReadOn(step, reads, reader);

            if (step.Of.Ended is { } ended)
            {
                step.Left = reader.Left(step.Of);
                step.Ended = ended;

                if (step.Root is { } root)
                {
                    ThreadOf(root).Add(step);
                }
            }

            if (step.Of.Dropped || step.Ended is not null)
            {
                _open.Remove(step.Of.Instance);
            }
        }
    }

    /// <summary>The engine itself, or a runner, wrote in the tree as <paramref name="step"/>: until it ended, or from where it began while it has not.</summary>
    private void Wrote(Step step)
        // A run's record keeps when a step ended to the second: the last moment that may stand for.
        => Takes(new Written(step.Of.Ended is { } ended ? FlowTimeConverter.Cut(ended).AddTicks(TimeSpan.TicksPerSecond - 1) : step.Of.Started, step.Of.Instance, Attempt: null), step);

    /// <summary>Takes the events <paramref name="step"/>'s stored stream gained since it was last read.</summary>
    private void ReadOn(Step step, bool reads, FlowAgentWorkReader reader)
    {
        var directory = DirectoryOf(step, reader);
        StepStreamRead gained;

        try
        {
            gained = reader.Store.ReadStepStreamFrom(directory, step.Read, step.Mark);
        }
        catch (LogCutException)
        {
            // Another stream stands in its place: read from its start, for each event is taken by its moment.
            step.Reading = null;
            gained = reader.Store.ReadStepStreamFrom(directory, default);
        }

        (step.Read, step.Mark) = (gained.Whole, gained.Last);

        var reading = step.Reading ??= new AgentWorkReading(moves: reads);
        var ran = reading.Read(gained.Events).ToList();

        if (reading.Moved is { } moved)
        {
            Takes(new Written(moved.At, step.Of.Instance, moved.Attempt), step);
        }

        if (reading.Wrote is { } wrote)
        {
            Takes(new Written(wrote, step.Of.Instance, Attempt: null), step);
        }

        // Within its stream the order decides what stands; times only against what other steps wrote.
        foreach (var (call, answer, writes, at) in ran)
        {
            if (step.Root is { } root && writes == reading.Writes && AgentWorkCall.Of(call, answer, numbers: null) is { Ran: true } made)
            {
                ThreadOf(root).Asked(step, made with { At = at });
            }
        }

        if (step.Of.Ended is not null)
        {
            reading.Ends();
        }
    }

    /// <summary>The tree was written, or moved: no call asked before it stands.</summary>
    private void Takes(Written written, Step by)
    {
        var last = written.Attempt is null ? by.Wrote : by.Moved;

        if (last is { } before)
        {
            if (before.At >= written.At)
            {
                return;
            }

            _writes.Remove(before);
        }

        _writes.Add(written);

        if (written.Attempt is null)
        {
            by.Wrote = written;
        }
        else
        {
            by.Moved = written;
        }

        foreach (var thread in _threads.Values.Distinct())
        {
            thread.TakeBack(written.At, by);
        }
    }

    /// <summary>What the record says beside its steps, to a step that goes on with what <paramref name="answered"/> left.</summary>
    private AgentWorkSince SinceOf(FlowStepRun run, Thread thread, Step answered, AgentCallLog? numbers, string? movedTo)
    {
        var after = new List<Written>();
        DateTimeOffset? others = null;

        foreach (var written in _writes.Reverse())
        {
            // What the step that answered wrote its own stream tells, but not that its tree was moved before it went on; and the
            // move this attempt itself began with is told by the commit it was brought to.
            if ((written.Instance == answered.Of.Instance && (written.Attempt is null || answered.Reading is not { MovedAgain: true })) || (written.Instance == run.Instance && written.Attempt == run.Attempt))
            {
                continue;
            }

            others = others > written.At ? others : written.At;

            if (written.At <= answered.Last)
            {
                break;
            }

            after.Add(written);
        }

        var changed = after.Where(written => written.Attempt is null)
            .OrderBy(written => written.At)
            .Select(written => written.Instance == run.Instance ? "an earlier attempt of this step wrote" : $"step '{run.Ids.Spelt(written.Instance)}' wrote in this tree")
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (movedTo is not null || after.Any(written => written.Attempt is not null))
        {
            changed.Add("your tree was brought to the commit it stands at");
        }

        IReadOnlyList<AgentWorkCall> standing = movedTo is not null ? [] : [.. thread.Standing.Values
            .Where(one => one.By != answered && one.By.Of.Instance != run.Instance)
            .Select(one => numbers?.NumberOf(one.Call.Id) is { } number && numbers.Of(number) is { } numbered ? one.Call with { Number = numbered.Call, Found = numbered.Found } : one.Call)
            .OrderBy(call => call.At)];

        thread.Scopes.Add(run.Ids.MemberOf(run.Instance).Scope);

        return new AgentWorkSince(
            changed,
            movedTo is not null ? DateTimeOffset.MaxValue : others,
            standing,
            [.. run.Held.DecidedIn(thread.Scopes).Where(one => one.Instance != run.Instance).Select(one => one.Said(run.Ids.Spelt(one.Instance)))]);
    }

    /// <summary>Appends to the file of <paramref name="thread"/> each step that ended since, once.</summary>
    private static void WriteEnded(Thread thread, FlowAgentWorkReader reader, CancellationToken cancellationToken)
    {
        if (thread.File.Steps.Count < thread.Ended.Count)
        {
            var from = thread.File.Steps.Count;
            thread.File = thread.File.With(
                reader.FileSystem,
                AgentContinuedVisits.FolderOf(DirectoryOf(thread.Ended[0], reader)),
                [.. thread.Ended.GetRange(from, thread.Ended.Count - from).Select(step => step.Left!)],
                reader.Clock,
                cancellationToken);
        }
    }

    private static string DirectoryOf(Step step, FlowAgentWorkReader reader) => reader.Layout.InstanceDirectory(reader.FileSystem, step.Of.Instance, step.Of.Agent);

    private Thread ThreadOf(string root)
    {
        if (!_threads.TryGetValue(root, out var thread))
        {
            _threads.Add(root, thread = new Thread());

            if (_writes.Count > 0)
            {
                thread.TakeBack(_writes.Max.At, _steps[_writes.Max.Instance]);
            }
        }

        return thread;
    }

    /// <summary>
    /// The one work of <paramref name="roots"/>: a step held in another's place - a redo in that of the step whose work the ones
    /// after it resume - begins a chain of its own, and is one work with theirs from the first step that goes on with it.
    /// </summary>
    private Thread Joined(IReadOnlyList<string> roots)
    {
        var one = ThreadOf(roots[0]);

        foreach (var root in roots.Distinct(StringComparer.Ordinal))
        {
            var thread = ThreadOf(root);

            if (!ReferenceEquals(one, thread))
            {
                one.Join(thread);

                foreach (var (other, held) in _threads.ToList())
                {
                    if (ReferenceEquals(held, thread))
                    {
                        _threads[other] = one;
                    }
                }
            }
        }

        return one;
    }

    /// <summary>One write of the tree, or one move of it.</summary>
    /// <param name="At">When.</param>
    /// <param name="Instance">The step that made it.</param>
    /// <param name="Attempt">The attempt a reader's tree was brought to its commit for; null for a write.</param>
    private readonly record struct Written(DateTimeOffset At, string Instance, int? Attempt) : IComparable<Written>
    {
        /// <inheritdoc/>
        public int CompareTo(Written other)
            => At.CompareTo(other.At) is not 0 and var at ? at
                : string.CompareOrdinal(Instance, other.Instance) is not 0 and var instance ? instance
                : Nullable.Compare(Attempt, other.Attempt);
    }

    /// <summary>One step of the agent's tree, as far as it is read.</summary>
    private sealed class Step(FlowAgentWorked of)
    {
        public FlowAgentWorked Of { get; set; } = of;

        public string? Root { get; set; }

        public LogPlace Read { get; set; }

        public LogLineMark? Mark { get; set; }

        /// <summary>What its stream holds, as far as it is read; null while it is not.</summary>
        public AgentWorkReading? Reading { get; set; }

        /// <summary>When its stream's last event was; when it began, for one that keeps none.</summary>
        public DateTimeOffset Last => Reading?.Last is { } last && last > Of.Started ? last : Of.Started;

        public Written? Wrote { get; set; }

        public Written? Moved { get; set; }

        /// <summary>When it ended, as it was last taken among those that did; null while it has not.</summary>
        public DateTimeOffset? Ended { get; set; }

        public AgentContinuedStep? Left { get; set; }
    }

    /// <summary>One work: the steps that go on with one another.</summary>
    private sealed class Thread
    {
        /// <summary>Its steps that ended, the one that ended first first.</summary>
        public List<Step> Ended { get; } = [];

        /// <summary>The scopes its steps stand in.</summary>
        public HashSet<string> Scopes { get; } = new(StringComparer.Ordinal);

        /// <summary>The step that answered last; null where none did.</summary>
        public Step? Answered { get; private set; }

        public AgentContinuedVisits File { get; set; } = AgentContinuedVisits.None;

        /// <summary>The log of the paths its agent changed.</summary>
        public AgentChangedPaths Changes { get; set; } = AgentChangedPaths.None;

        /// <summary>For each question, the call that asked it last, where nothing written since takes it back.</summary>
        public Dictionary<(string Tool, string Asked), (Step By, AgentWorkCall Call)> Standing { get; private set; } = [];

        /// <summary>When the tree was last written, of what was taken so far, and by which step.</summary>
        private (DateTimeOffset At, Step By)? _written;

        public void Add(Step step)
        {
            var at = Ended.Count;

            while (at > 0 && Ended[at - 1].Ended > step.Ended)
            {
                at--;
            }

            Ended.Insert(at, step);
            Changed(at);

            if (step.Left?.Output is not null && (Answered is null || Answered.Last <= step.Last))
            {
                Answered = step;
            }
        }

        public void Leave(Step step)
        {
            var at = Ended.LastIndexOf(step);

            if (at < 0)
            {
                return;
            }

            Ended.RemoveAt(at);
            Changed(at);

            if (ReferenceEquals(Answered, step))
            {
                Answered = Ended.Where(one => one.Left?.Output is not null).MaxBy(one => one.Last);
            }
        }

        public void Asked(Step by, AgentWorkCall call)
        {
            // A question is told by its newest answer, whoever asked it; one a write stands after was taken back already.
            if (!Stands(by, call) || (Standing.TryGetValue((call.Tool, call.Asked), out var before) && before.Call.At > call.At))
            {
                return;
            }

            Standing[(call.Tool, call.Asked)] = (by, call);
        }

        public void TakeBack(DateTimeOffset at, Step by)
        {
            _written = _written is { } last && last.At > at ? last : (at, by);

            if (Standing.Count > 0)
            {
                Standing = Standing.Where(one => one.Value.Call.At > at).ToDictionary();
            }
        }

        public void Join(Thread other)
        {
            foreach (var step in other.Ended)
            {
                Add(step);
            }

            Scopes.UnionWith(other.Scopes);

            // The later of the two last writes first: a runner's answer that was it stands as what it came to.
            _written = _written is { } mine && !(other._written?.At > mine.At) ? mine : other._written;

            var asked = Standing.Values.Concat(other.Standing.Values).ToList();
            Standing = [];

            foreach (var (by, call) in asked)
            {
                Asked(by, call);
            }
        }

        /// <summary>Whether nothing another step wrote stands after <paramref name="call"/>; what its own did its stream said already.</summary>
        private bool Stands(Step by, AgentWorkCall call) => _written is not { } last || ReferenceEquals(last.By, by) || last.At < call.At;

        /// <summary>The file holds the steps before <paramref name="at"/> alone as they stand: what is after is written again.</summary>
        private void Changed(int at)
        {
            if (at < File.Steps.Count)
            {
                File = AgentContinuedVisits.None;
            }
        }
    }
}
