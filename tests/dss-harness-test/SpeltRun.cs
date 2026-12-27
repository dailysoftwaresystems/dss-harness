using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;

using DssHarness.Core;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// A run's records with every instance named by its spelling, as everything that reaches a person names it
/// (<see cref="FlowInstanceTree.Spelt"/>): what a row reads a run this build began by, whose records name their instances by
/// keys, in the words it would read one an earlier release began, whose ids are their spellings - so each row says what
/// the engine did, and the rows of the keys themselves alone say how a record names an instance. Only a value that is one
/// id whole is named so: a key met inside a text stays as it is written, so a row sees a message that names no one. A
/// declared step its records name by its place is named by its dotted path in the same words
/// (<see cref="Pathed"/>). What it spells is a row's look at the run, never the engine's work, so no step of
/// it is counted (<see cref="Work.Uncounted"/>): a row that watches each change of a run it counts counts the engine alone.
/// </summary>
internal static class SpeltRun
{
    private static readonly IFileSystem Disk = new PhysicalFileSystem(FilePermissionsFactory.Create());

    /// <summary>A store of the disk every row writes its runs on.</summary>
    private static readonly OrchestrationStore StoreOfTheDisk = new(Disk, new EventHarnessOutput(new TextRunEvents(TextWriter.Null, TextWriter.Null, verbose: false)));

    /// <summary>Each type's fields, as a copy of one of it holds them, found once.</summary>
    private static readonly ConcurrentDictionary<Type, IReadOnlyList<FieldInfo>> Fields = new();

    /// <summary>The run's state, as <see cref="OrchestrationStore.ReadFlow"/> reads it.</summary>
    /// <param name="store">The store.</param>
    /// <param name="layout">The run.</param>
    public static FlowFile? ReadSpeltFlow(this OrchestrationStore store, OrchestratorLayout layout)
    {
        var flow = store.ReadFlow(layout);
        var ids = FlowInstanceTree.Of(flow, Readable(() => StoreOfTheDisk.ReadFlowUpdates(layout)));

        return Spelt(flow is not null && TreeOf(layout) is { } tree ? flow with { Steps = [.. flow.Steps.Select(step => Pathed(step, tree, ids))] } : flow, ids);
    }

    /// <summary>
    /// The tellings of the step the run <paramref name="layout"/> spells <paramref name="spelt"/>, as its records keep them
    /// (<see cref="OrchestrationStore.ReadStepTold"/>); null where it was told nothing.
    /// </summary>
    /// <param name="store">The store.</param>
    /// <param name="layout">The run.</param>
    /// <param name="spelt">The step's spelling.</param>
    public static IReadOnlyList<FlowStepTold>? ReadSpeltTold(this OrchestrationStore store, OrchestratorLayout layout, string spelt)
    {
        var flow = store.ReadFlow(layout)!;
        var ids = FlowInstanceTree.Of(flow, Readable(() => StoreOfTheDisk.ReadFlowUpdates(layout)));
        var told = store.ReadStepTold(layout, flow.Steps.Single(step => string.Equals(ids.Spelt(step.Instance), spelt, StringComparison.Ordinal)), ids).Told;

        return told.Count == 0 ? null : told;
    }

    /// <summary>The placed steps of the definition the run <paramref name="layout"/> froze, as its records number them; null where it keeps none that reads.</summary>
    /// <param name="layout">The run.</param>
    public static FlowScope.Tree? TreeOf(OrchestratorLayout layout)
        => Readable(() => StoreOfTheDisk.ReadDefinition(layout)) is { } definition ? FlowScope.Of(definition) : null;

    /// <summary>
    /// <paramref name="record"/> with each declared step it names - its own, and the failed one a visit of a recovery puts
    /// right - named by its dotted path, as a release up to 0.7.2 named it; itself where it names them so already.
    /// </summary>
    /// <param name="record">A step's record.</param>
    /// <param name="tree">The run's placed steps.</param>
    /// <param name="ids">The run's instances, which read every id the record names.</param>
    public static FlowStepRecord Pathed(
        FlowStepRecord record,
        FlowScope.Tree tree,
        FlowInstanceTree ids)
        => record with
        {
            Step = record.Place is { } place ? PathOf(record.Instance, tree.All[place], ids) : record.Step,
            Place = null,
            Thread = record.Thread is { Place: { } failed } thread ? thread with { Step = PathOf(record.RaisedBy, tree.All[failed], ids), Place = null } : record.Thread,
        };

    /// <summary>
    /// The dotted path a release up to 0.7.2 named the declared step of an instance by: its path - save where the instance is
    /// one item's or one iteration's, whose path held the loop's name twice, and where it is a visit of a recovery, named in
    /// the scope of the failure it took and not where the recovery is declared.
    /// </summary>
    /// <param name="instance">The instance's id; null where no record names one. One the run's state holds no more is named by its declared step's path.</param>
    /// <param name="step">The declared step.</param>
    /// <param name="ids">The run's instances.</param>
    public static string PathOf(string? instance, FlowScope.Placed step, FlowInstanceTree ids)
        => instance is null || !ids.Reads(instance) ? step.Path
            : ids.LoopOf(instance) is not null ? $"{step.Path}.{step.Name}"
            : step.IsRecovery ? ids.PathOf(instance)
            : step.Path;

    /// <summary>The run's questions, as <see cref="OrchestrationStore.ReadFlowQuestions"/> reads them.</summary>
    /// <param name="store">The store.</param>
    /// <param name="layout">The run.</param>
    public static FlowQuestionsFile? ReadSpeltQuestions(this OrchestrationStore store, OrchestratorLayout layout) => Spelt(store.ReadFlowQuestions(layout), IdsOf(layout));

    /// <summary>The run's plan updates, as <see cref="OrchestrationStore.ReadFlowUpdates"/> reads them.</summary>
    /// <param name="store">The store.</param>
    /// <param name="layout">The run.</param>
    public static FlowUpdatesFile? ReadSpeltUpdates(this OrchestrationStore store, OrchestratorLayout layout) => Spelt(store.ReadFlowUpdates(layout), IdsOf(layout));

    /// <summary>The run's ledger of its folds, as <see cref="OrchestrationStore.ReadFolds"/> reads it.</summary>
    /// <param name="store">The store.</param>
    /// <param name="layout">The run.</param>
    public static FlowFoldLedgerFile? ReadSpeltFolds(this OrchestrationStore store, OrchestratorLayout layout) => Spelt(store.ReadFolds(layout), IdsOf(layout));

    /// <summary>The run's affected tests, as <see cref="OrchestrationStore.ReadAffectedTests"/> reads them among the run's own work items.</summary>
    /// <param name="store">The store.</param>
    /// <param name="layout">The run.</param>
    public static FlowAffectedTestsFile? ReadSpeltAffectedTests(this OrchestrationStore store, OrchestratorLayout layout)
        => Spelt(store.ReadAffectedTests(layout, ItemsOf(store, layout)), IdsOf(layout));

    /// <summary>The run's work items as its state records them; an item its spelling's own alone where it holds none.</summary>
    private static FlowItems ItemsOf(OrchestrationStore store, OrchestratorLayout layout)
        => ItemsOf(store.ReadFlow(layout), OrchestrationKit.Spelt);

    /// <summary>The run's pre-existing issues, as <see cref="OrchestrationStore.ReadPreExistingIssues"/> reads them.</summary>
    /// <param name="store">The store.</param>
    /// <param name="layout">The run.</param>
    public static PreExistingIssuesFile? ReadSpeltPreExistingIssues(this OrchestrationStore store, OrchestratorLayout layout) => Spelt(store.ReadPreExistingIssues(layout), IdsOf(layout));

    /// <summary>The issues the run owes its next round, as <see cref="OrchestrationStore.ReadNextRound"/> reads them.</summary>
    /// <param name="store">The store.</param>
    /// <param name="layout">The run.</param>
    public static FlowNextRoundFile? ReadSpeltNextRound(this OrchestrationStore store, OrchestratorLayout layout) => Spelt(store.ReadNextRound(layout), IdsOf(layout));

    /// <summary>A step's own record, as <see cref="OrchestrationStore.ReadStepRecord"/> reads it.</summary>
    /// <param name="store">The store.</param>
    /// <param name="layout">The run the step is one of.</param>
    /// <param name="recordFile">The record's file.</param>
    public static FlowStepRecord? ReadSpeltStepRecord(this OrchestrationStore store, OrchestratorLayout layout, string recordFile)
    {
        var ids = IdsOf(layout);
        var record = store.ReadStepRecord(recordFile);

        return Spelt(record is not null && TreeOf(layout) is { } tree ? Pathed(record, tree, ids) : record, ids);
    }

    /// <summary>The events of a run, as <see cref="FlowEventLog.Read"/> reads them.</summary>
    /// <param name="layout">The run.</param>
    public static (IReadOnlyList<FlowEvent> Events, string? Torn) ReadEvents(OrchestratorLayout layout)
    {
        var (events, torn) = FlowEventLog.Read(Disk, layout.EventsFile);
        var ids = IdsOf(layout);

        return (Spelt(TreeOf(layout) is { } tree ? [.. events.Select(Pathed)] : events, ids), torn);

        FlowEvent Pathed(FlowEvent happened)
            => happened.Place is { } place ? happened with { Step = PathOf(happened.Instance, tree.All[place], ids), Place = null } : happened;
    }

    /// <summary>
    /// The snapshot an engine hands its records, every instance by its spelling: each step's told when it is asked for, so a
    /// row that watches every change of a long run pays for the steps it looks at; and what its counts of the failed steps
    /// rest on, which names each of them, counted of those steps where a row asks it (<see cref="FlowSnapshot.Recoveries"/>).
    /// </summary>
    /// <param name="snapshot">The snapshot.</param>
    public static FlowSnapshot Said(this FlowSnapshot snapshot)
        => snapshot.Ids is { Keyed: true } ids
            ? Spelt(snapshot with { Recorded = [], Issues = null, NextRound = null, Recoveries = null! }, ids) with
            {
                Recorded = Many(snapshot.Recorded, ids),
                Issues = snapshot.Issues is { } issues ? Many(issues, ids) : null,
                NextRound = snapshot.NextRound is { } next ? Many(next, ids) : null,
            }
            : snapshot;

    /// <summary>The instance a change is of, by its spelling; null where it is of none.</summary>
    /// <param name="snapshot">The snapshot the change came with.</param>
    /// <param name="instance">The instance's id, as the engine hands it.</param>
    public static string? Said(this FlowSnapshot snapshot, string? instance)
        => instance is null || snapshot.Ids is not { } ids ? instance : Work.Uncounted(() => ids.Said(instance));

    /// <summary>The records an engine hands whole, each told when it is asked for.</summary>
    /// <typeparam name="T">What each is.</typeparam>
    /// <param name="held">The records.</param>
    /// <param name="ids">The run's instances.</param>
    public static IReadOnlyList<T> Many<T>(IReadOnlyList<T> held, FlowInstanceTree ids) => ids.Keyed ? new ToldWhenAsked<T>(held, ids) : held;

    /// <summary>The state a resume takes up, every instance by its spelling.</summary>
    /// <param name="state">The state.</param>
    public static FlowResumeState Said(this FlowResumeState state) => Spelt(state, FlowInstanceTree.Of(state.File));

    /// <summary>The state of the run <paramref name="layout"/> keeps, as its records name its instances; null where it keeps none that reads.</summary>
    /// <param name="layout">The run.</param>
    public static FlowFile? StateOf(OrchestratorLayout layout) => Readable(() => StoreOfTheDisk.ReadFlow(layout));

    /// <summary>
    /// A reader that follows one run: each read answers the run's state as <see cref="StateOf"/> answers it, its step log read
    /// on from where the read before ended (<see cref="FlowStepsLog.ReadOn"/>), so a run read after each of its writes has each
    /// line of its log read once, never the whole log at each write. A log made anew since is read from its start: told by its
    /// facts, which name less of it, or by the line that ended the last reading, which is kept (<see cref="DssHarness.Core.FileSystem.LogLineMark"/>)
    /// and is another there, or none.
    /// </summary>
    /// <param name="layout">The run.</param>
    public sealed class Follower(OrchestratorLayout layout)
    {
        private FlowStepsHeld? _held;
        private DssHarness.Core.FileSystem.LogPlace _place;
        private DssHarness.Core.FileSystem.LogLineMark _last;

        /// <summary>The run's state now; null where it keeps none that reads.</summary>
        public FlowFile? Now() => Readable(() =>
        {
            if (StoreOfTheDisk.ReadFlowState(layout) is not { Log: { } log } state || state is FlowFile)
            {
                // No state, or one an earlier release wrote, which is its steps too.
                return StoreOfTheDisk.ReadFlow(layout);
            }

            if (_held is not null && !GoesOnFromTheLast(log.Through))
            {
                (_held, _place) = (null, default);
            }

            var (held, place) = FlowStepsLog.ReadOn(Disk, layout.StepsFile, _held, _place, log.Through, each: null);

            if (place != _place)
            {
                _last = LastLine(_place.Bytes, place.Bytes);
            }

            (_held, _place) = (held, place);
            return StoreOfTheDisk.FlowAs(layout, state, _held!, own: false).File;
        });

        /// <summary>Whether the log, <paramref name="through"/> bytes of it the run's, still holds the line that ended the last reading where it did.</summary>
        private bool GoesOnFromTheLast(long through)
        {
            if (through < _place.Bytes)
            {
                return false;
            }

            try
            {
                _last.Check(Disk, layout.StepsFile, _place);
                return true;
            }
            catch (DssHarness.Core.FileSystem.LogCutException)
            {
                return false;
            }
        }

        /// <summary>The mark of the last line of those from <paramref name="from"/> to <paramref name="to"/>, which a reading just read: those bytes alone are read again.</summary>
        private DssHarness.Core.FileSystem.LogLineMark LastLine(long from, long to)
        {
            using var log = Disk.OpenRead(layout.StepsFile);
            var read = new byte[to - from];
            _ = log.Seek(from, SeekOrigin.Begin);
            log.ReadExactly(read);
            var start = read.AsSpan(0, read.Length - 1).LastIndexOf((byte)'\n') + 1;
            return DssHarness.Core.FileSystem.LogLineMark.Of(read.AsSpan(start), from + start, DssHarness.Core.FileSystem.LogId.None);
        }
    }

    /// <summary>The instances of the run <paramref name="layout"/> keeps, as its state and its plan updates link them; a tree of spellings where it keeps no state that reads.</summary>
    /// <param name="layout">The run.</param>
    public static FlowInstanceTree IdsOf(OrchestratorLayout layout) => FlowInstanceTree.Of(StateOf(layout), Readable(() => StoreOfTheDisk.ReadFlowUpdates(layout)));

    /// <summary>The step that asks <paramref name="question"/>, by its spelling, as its message names it; the run's own name among its steps where the run asks.</summary>
    /// <param name="question">The question.</param>
    /// <param name="coordinator">The engine it was asked of.</param>
    public static string AskedBy(this FlowQuestion question, FlowCoordinator coordinator) => coordinator.Said(question.Instance);

    /// <summary>The instance <paramref name="coordinator"/> names by <paramref name="id"/>, by its spelling; <paramref name="id"/> itself where it holds none of that id, and null where there is none.</summary>
    /// <param name="coordinator">The engine.</param>
    /// <param name="id">The instance's id, as the engine holds it.</param>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(id))]
    public static string? Said(this FlowCoordinator coordinator, string? id)
        => Work.Uncounted(() => coordinator.Instances.Values.FirstOrDefault(instance => instance.Id == id)?.Spelling) ?? id;

    /// <summary>Whether <paramref name="step"/> is the instance <paramref name="spelling"/> spells, whichever way its run names it: what a row that writes a run's state back as it read it picks a step by.</summary>
    /// <param name="step">The step's record, as its run keeps it.</param>
    /// <param name="spelling">The instance's spelling.</param>
    public static bool Is(this FlowStepRecord step, string spelling) => step.Instance == spelling || step.Instance == KeyOf(spelling);

    /// <summary>
    /// The id the run <paramref name="layout"/> keeps names the instance <paramref name="spelling"/> spells by: its key in a
    /// run this build began, and the spelling in one an earlier release did, as in one that keeps no state. The run's own
    /// name among its steps' (<see cref="FlowQuestions.RunsOwn"/>), which no step may be named, and a key are themselves.
    /// </summary>
    /// <param name="layout">The run.</param>
    /// <param name="spelling">The instance's spelling.</param>
    public static string IdOf(OrchestratorLayout layout, string spelling)
        => spelling != FlowQuestions.RunsOwn
            && !FlowInstanceId.IsKey(spelling)
            && StateOf(layout) is { Steps: [{ Instance: var first }, ..] } && FlowInstanceId.IsKey(first) ? KeyOf(spelling) : spelling;

    /// <summary>The key a run this build begins names the instance <paramref name="spelling"/> spells by: made of its marks alone, so the same in every such run.</summary>
    /// <param name="spelling">The instance's spelling.</param>
    public static string KeyOf(string spelling) => new FlowInstanceTree(keyed: true).Named(spelling);

    /// <summary>
    /// The id <paramref name="ids"/> names the instance <paramref name="spelling"/> spells, held from now on - the spelling
    /// itself where the tree spells its instances, and else each of its segments made in turn from the run's top, as the
    /// engine makes the instances of a run (<see cref="FlowInstanceTree.Member"/>, <see cref="FlowInstanceTree.IterationAt"/>,
    /// <see cref="FlowInstanceTree.ItemAt"/>): how a row names an instance no session made. The product only finds one a run
    /// holds (<see cref="FlowInstanceTree.Find"/>).
    /// </summary>
    /// <param name="ids">The run's instances.</param>
    /// <param name="spelling">The instance's spelling, well formed.</param>
    public static string Named(this FlowInstanceTree ids, string spelling)
    {
        if (!ids.Keyed)
        {
            return spelling;
        }

        string? at = null;

        foreach (var segment in spelling.Split('.'))
        {
            var (name, visit, iteration, item) = FlowInstanceId.MarksOf(segment);
            var member = ids.Member(at, name, visit);
            at = iteration is { } opened ? ids.IterationAt(member, opened) : item is { } index ? ids.ItemAt(member, index) : member;
        }

        return at!;
    }

    /// <summary>
    /// The step an agent was asked as, by its spelling: spelt from the links of the step's own record, which the engine writes
    /// as it starts the step, before its runner asks any agent, and of the records of each instance it stands in, kept in the
    /// run's own steps, by the one climb up a run's links (<see cref="FlowInstanceTree.SpeltUp"/>) - with what follows the step in the request's name after it, as an advice's
    /// place under the step it is asked of does (<c>fix/advice/1</c>). A request named by no key is named as it is.
    /// </summary>
    /// <param name="asked">The request, as the agent was asked it.</param>
    public static string StepSpelt(this DssHarness.Core.Agents.AgentStepRequest asked)
    {
        var parts = asked.StepInstance.Split('/');

        if (!FlowInstanceId.IsKey(parts[0]))
        {
            return asked.StepInstance;
        }

        var directory = parts.Skip(1).Aggregate(asked.RecordDirectory!, (within, _) => Path.GetDirectoryName(within)!);
        var step = StoreOfTheDisk.ReadStepRecord(Path.Combine(directory, OrchestratorLayout.StepRecordFileName))!;
        string? steps = null;
        var spelt = FlowInstanceTree.SpeltUp(new(step.Instance, step.Parent, step.Mark!), parent =>
        {
            // The run's own steps, which keep every group: found once, up from the step's directory.
            for (var up = Path.GetDirectoryName(directory); steps is null && up is not null; up = Path.GetDirectoryName(up))
            {
                steps = Directory.Exists(Path.Combine(up, OrchestratorLayout.StepsDirectoryName, parent)) ? Path.Combine(up, OrchestratorLayout.StepsDirectoryName) : null;
            }

            var held = StoreOfTheDisk.ReadStepRecord(Path.Combine(steps!, parent, OrchestratorLayout.StepRecordFileName))!;
            return new(held.Instance, held.Parent, held.Mark!);
        });

        Assert.NotNull(spelt);
        return string.Join('/', parts.Skip(1).Prepend(spelt));
    }

    /// <summary>
    /// The records of <paramref name="visit"/>, a visit of a group a run's state holds, and of all that stands in it, as the
    /// records of another visit of it: each named and linked as the run names it, for a row that gives a run more visits
    /// than its sessions made.
    /// </summary>
    /// <param name="flow">The run's state.</param>
    /// <param name="visit">The visit's record, as the state holds it.</param>
    /// <param name="place">The place the other visit takes among the group's visits: <c>+2</c> is 2.</param>
    /// <param name="number">The visit's number its record says.</param>
    /// <returns>Each record with the one it is a copy of, the visit's first.</returns>
    public static IReadOnlyList<(FlowStepRecord Of, FlowStepRecord Made)> AsVisit(FlowFile flow, FlowStepRecord visit, int place, int number)
    {
        var ids = FlowInstanceTree.Of(flow);
        var spelt = ids.Spelt(visit.Instance);

        return
        [
            (visit, Named(visit) with { Visit = number }),
            .. flow.Steps.Where(step => ids.Spelt(step.Instance).StartsWith(spelt + ".", StringComparison.Ordinal)).Select(step => (step, Named(step))),
        ];

        FlowStepRecord Named(FlowStepRecord step)
        {
            var id = ids.Named(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{spelt}+{place}") + ids.Spelt(step.Instance)[spelt.Length..]);
            var (parent, mark) = ids.LinkOf(id);
            return step with { Instance = id, Parent = parent, Mark = mark };
        }
    }

    /// <summary>
    /// <paramref name="record"/>, its instance named by its spelling, as the run <paramref name="layout"/> keeps names and
    /// links it in the step's own record: what a row writes of a step no session of the run recorded in the run's state.
    /// </summary>
    /// <param name="layout">The run.</param>
    /// <param name="record">The step's record, as an earlier release named it.</param>
    public static FlowStepRecord Own(OrchestratorLayout layout, FlowStepRecord record)
    {
        var ids = new FlowInstanceTree(keyed: IdOf(layout, record.Instance) != record.Instance);
        var (parent, mark) = ids.LinkOf(ids.Named(record.Instance));

        return ids.Keyed ? record with { Instance = ids.Named(record.Instance), Parent = parent, Mark = mark } : record;
    }

    /// <summary>
    /// <paramref name="run"/>, its instance named by its key, as a run this build begins hands a step to its runner: what the
    /// runner says then names the step by its spelling only where it asks for it.
    /// </summary>
    /// <param name="run">The step's run, its instance spelt.</param>
    /// <param name="ids">The run's instances; a tree of its own where the runner reads no record that names one.</param>
    public static FlowStepRun ByKey(this FlowStepRun run, FlowInstanceTree? ids = null)
    {
        ids ??= new FlowInstanceTree(keyed: true);

        return run with { Instance = ids.Named(run.Instance), Held = HeldAmong(ids) };
    }

    /// <summary><paramref name="call"/>, the step that asks named by its key, as a run this build begins hands it to the run's advisor.</summary>
    /// <param name="call">The asking, its instance spelt.</param>
    public static FlowAdvisorCall ByKey(this FlowAdvisorCall call)
    {
        var ids = new FlowInstanceTree(keyed: true);

        return call with { Instance = ids.Named(call.Instance), Ids = ids };
    }

    /// <summary>
    /// What a step's runner answered, the affected tests it kept naming each instance by the id the step's run names it by,
    /// where a row's runner names it by its spelling: a runner is handed ids alone, and answers by them.
    /// </summary>
    /// <param name="answer">The runner's answer, in its own time.</param>
    /// <param name="run">The step's run.</param>
    public static Task<FlowStepResult> NamedIn(this Task<FlowStepResult> answer, FlowStepRun run)
    {
        return !run.Ids.Keyed ? answer
            : answer.IsCompletedSuccessfully ? Task.FromResult(Named(answer.Result))
            : OnceAnsweredAsync();

        async Task<FlowStepResult> OnceAnsweredAsync() => Named(await answer.ConfigureAwait(false));

        FlowStepResult Named(FlowStepResult result) => result.Affected is not { } kept ? result : result with
        {
            Affected = kept with
            {
                Key = kept.Key == kept.Item ? IdIn(kept.Key) : kept.Key,
                Item = kept.Item is { } item ? IdIn(item) : null,
                By = IdIn(kept.By),
                Ran = [.. kept.Ran.Select(ran => ran with { By = IdIn(ran.By) })],
            },
        };

        string IdIn(string instance) => FlowInstanceId.IsWellFormed(instance) ? run.Ids.Find(instance) ?? instance : instance;
    }

    /// <summary>The run's work items, as a row asks them: each instance by its spelling, as the run's records name it by its id.</summary>
    /// <param name="store">The store.</param>
    /// <param name="layout">The run.</param>
    public static SpeltItems ReadSpeltItems(this OrchestrationStore store, OrchestratorLayout layout) => new(ItemsOf(store, layout), layout);

    /// <summary>The work items of a run whose record is <paramref name="flow"/>; those of a run of no record where there is none, its instances <paramref name="ids"/>.</summary>
    /// <param name="flow">The run's record; null for a run that keeps none.</param>
    /// <param name="ids">The instances of a run that keeps none.</param>
    public static FlowItems ItemsOf(FlowFile? flow, FlowInstanceTree ids) => flow is null ? FlowItems.Among([], ids, (_, _) => { }) : FlowItems.Of(flow);

    /// <summary>What a run that has said none of its steps hands a runner, its instances <paramref name="ids"/>.</summary>
    /// <param name="ids">The run's instances.</param>
    public static FlowRunHeld HeldAmong(FlowInstanceTree ids) => new(ItemsOf(null, ids));

    /// <summary>
    /// What the run of <paramref name="place"/> hands a runner of its steps, as its record on disk says them now: what an
    /// engine that wrote that record holds, for a row that writes the record itself. Nothing of a run that keeps none, or one
    /// that does not read.
    /// </summary>
    /// <param name="place">The run's place.</param>
    public static FlowRunHeld HeldOf(FlowRunPlace place)
    {
        var layout = OrchestratorLayout.Of(new HarnessLayout(place.Repository, place.Repository), place.Run);
        return HeldOf(layout, Readable(() => StoreOfTheDisk.ReadFlow(layout)), place.Definition);
    }

    /// <summary>
    /// What a run of <paramref name="definition"/> whose record is <paramref name="flow"/> hands a runner of its steps, with
    /// the affected tests its records at <paramref name="layout"/> keep on disk now (<see cref="FlowRunHeld.Of"/>). Nothing of
    /// a run that keeps no record.
    /// </summary>
    /// <param name="layout">The run's records.</param>
    /// <param name="flow">The run's record; null where it keeps none.</param>
    /// <param name="definition">The workflow the run runs.</param>
    public static FlowRunHeld HeldOf(OrchestratorLayout layout, FlowFile? flow, WorkflowDefinition definition)
    {
        var held = flow is null ? HeldAmong(OrchestrationKit.Spelt) : FlowRunHeld.Of(flow, definition);

        held.Keeps(FlowAffectedKept.Of(Readable(() => StoreOfTheDisk.ReadAffectedTests(layout, held.Items))?.Entries ?? []));
        return held;
    }

    /// <summary><paramref name="run"/>, made before the run's record said what it says now, handed what it says now (<see cref="HeldOf(FlowRunPlace)"/>).</summary>
    /// <param name="run">The step's run.</param>
    public static FlowStepRun HeldNow(this FlowStepRun run) => run with { Held = HeldOf(run.Place!) };

    /// <summary>
    /// <paramref name="held"/> with every id <paramref name="ids"/> hold named by its spelling, wherever a record of it holds
    /// one whole: a copy where any is, and itself where none is.
    /// </summary>
    /// <typeparam name="T">What is held.</typeparam>
    /// <param name="held">A record, or a list of them.</param>
    /// <param name="ids">The run's instances.</param>
    public static T Spelt<T>(T held, FlowInstanceTree ids)
        => ids.Keyed
            ? Work.Uncounted(() => (T)Told(held, typeof(T), new(text => FlowInstanceId.IsKey(text) && ids.Reads(text) ? ids.Spelt(text) : text, OrchestrationKit.Spelt))!)
            : held;

    /// <summary>
    /// <paramref name="held"/>, which names the instances of <paramref name="run"/> by their spellings, as a row writes them,
    /// as a run this build began records it: each by its key, and each step record linked to the instance it stands in, as
    /// the run's state keeps it - so one row asks one question of the records of both.
    /// </summary>
    /// <typeparam name="T">What is held.</typeparam>
    /// <param name="held">A record, or a list of them.</param>
    /// <param name="run">The run's state, every instance of it - each loop's, iteration's and item's own among them - by its spelling.</param>
    public static T Keyed<T>(T held, FlowFile run)
    {
        var ids = new FlowInstanceTree(keyed: true);
        var keys = run.Steps.ToDictionary(step => step.Instance, step => ids.Named(step.Instance), StringComparer.Ordinal);

        return (T)Told(held, typeof(T), new(text => keys.GetValueOrDefault(text, text), ids))!;
    }

    /// <summary>How a text that is one instance's id whole is named.</summary>
    /// <param name="Of">What names it: a text that is none is itself.</param>
    /// <param name="Ids">The tree that reads what it is named by.</param>
    private sealed record Naming(Func<string, string> Of, FlowInstanceTree Ids);

    /// <summary>What <paramref name="read"/> reads; null where the file does not read.</summary>
    private static T? Readable<T>(Func<T?> read)
        where T : class
    {
        try
        {
            return read();
        }
        catch (HarnessException)
        {
            return null;
        }
    }

    private static object? Told(object? held, Type declared, Naming naming)
    {
        switch (held)
        {
            case null:
                return null;
            case string text:
                return naming.Of(text);
            case FlowInstanceTree { Keyed: true }:
                // A question of what is told is asked of a tree that reads how it names its instances.
                return naming.Ids;
            case IDictionary pairs when MapOf(held.GetType()) is { } map:
                return ToldMap(pairs, map, declared, naming) ?? held;
            case IEnumerable many when ListOf(held.GetType()) is { } element && !IsJson(held.GetType()):
                return ToldList(many, element, declared, naming) ?? held;
            default:
                var told = IsOurs(held.GetType()) ? ToldRecord(held, naming) : held;

                return told is FlowStepRecord step && naming.Ids.Keyed ? Linked(step, naming.Ids) : told;
        }
    }

    /// <summary>A step's record, named by its key, with its link: the key of the instance it stands in, and its own mark.</summary>
    private static FlowStepRecord Linked(FlowStepRecord step, FlowInstanceTree ids)
    {
        var (parent, mark) = ids.LinkOf(step.Instance);
        return step with { Parent = parent, Mark = mark };
    }

    /// <summary>
    /// The map with each key and value told, of a kind <paramref name="declared"/> takes - an immutable map of the kind it was,
    /// its comparer kept, where it was one; null where nothing of it changed.
    /// </summary>
    private static object? ToldMap(IDictionary pairs, (Type Key, Type Value) map, Type declared, Naming naming)
    {
        var told = (IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(map.Key, map.Value))!;
        var changed = false;

        foreach (DictionaryEntry pair in pairs)
        {
            var (key, value) = (Told(pair.Key, map.Key, naming)!, Told(pair.Value, map.Value, naming));
            changed |= !Equals(key, pair.Key) || !ReferenceEquals(value, pair.Value);
            told.Add(key, value);
        }

        return !changed ? null
            : declared.IsInstanceOfType(told) ? told
            : Refilled(pairs, typeof(IImmutableDictionary<,>).MakeGenericType(map.Key, map.Value), nameof(IImmutableDictionary<,>.AddRange), told) is { } same && declared.IsInstanceOfType(same) ? same
            : throw new NotSupportedException($"a {declared} that names an instance is told by no map of {map.Key} to {map.Value}");
    }

    /// <summary>
    /// The list with each item told, of a kind <paramref name="declared"/> takes - a list, an immutable list or set of the kind
    /// it was, its comparer kept, an array or a set, or a collection of the harness's own that no list makes told by its
    /// fields; null where nothing of it changed.
    /// </summary>
    private static object? ToldList(IEnumerable many, Type element, Type declared, Naming naming)
    {
        var told = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(element))!;
        var changed = false;

        foreach (var one in many)
        {
            var value = Told(one, element, naming);
            changed |= element.IsValueType ? !Equals(value, one) : value is string ? !Equals(value, one) : !ReferenceEquals(value, one);
            told.Add(value);
        }

        if (!changed)
        {
            return null;
        }

        if (declared.IsInstanceOfType(told))
        {
            return told;
        }

        if ((Refilled(many, typeof(IImmutableList<>).MakeGenericType(element), nameof(IImmutableList<>.AddRange), told)
                ?? Refilled(many, typeof(IImmutableSet<>).MakeGenericType(element), nameof(IImmutableSet<>.Union), told)) is { } same
            && declared.IsInstanceOfType(same))
        {
            return same;
        }

        var array = Array.CreateInstance(element, told.Count);
        told.CopyTo(array, 0);

        return declared.IsInstanceOfType(array) ? array
            : Activator.CreateInstance(typeof(HashSet<>).MakeGenericType(element), array) is { } set && declared.IsInstanceOfType(set) ? set
            : declared.IsClass && declared.Namespace?.StartsWith("DssHarness.Core", StringComparison.Ordinal) == true && declared.IsInstanceOfType(many)
                // A collection of the harness's own, made from no list: told by what it holds, as a record is.
                ? ToldRecord(many, naming)
            : throw new NotSupportedException($"a {declared} that names an instance is told by no list, array or set of {element}");
    }

    /// <summary>
    /// <paramref name="held"/>, an immutable collection of the kind <paramref name="kind"/> names, emptied by its own
    /// <c>Clear</c> - so it keeps its comparer - and given <paramref name="told"/> by its <paramref name="fill"/>; null where
    /// it is of no such kind.
    /// </summary>
    private static object? Refilled(object held, Type kind, string fill, IEnumerable told)
        => kind.IsInstanceOfType(held)
            ? kind.GetMethod(fill)!.Invoke(kind.GetMethod(nameof(IImmutableList<>.Clear))!.Invoke(held, null), [told])
            : null;

    /// <summary>The record, or the struct, with each of its fields told: itself where none changed, else a copy that holds them.</summary>
    private static object ToldRecord(object held, Naming naming)
    {
        object? copy = null;

        foreach (var field in Fields.GetOrAdd(held.GetType(), FieldsOf))
        {
            var was = field.GetValue(held);
            var told = Told(was, field.FieldType, naming);

            if (was is string ? Equals(was, told) : was is ValueType ? Equals(was, told) : ReferenceEquals(was, told))
            {
                continue;
            }

            copy ??= CopyOf(held);
            field.SetValue(copy, told);
        }

        return copy ?? held;
    }

    private static object CopyOf(object held)
        => typeof(object).GetMethod(nameof(MemberwiseClone), BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(held, null)!;

    /// <summary>
    /// Whether <paramref name="field"/> names what a workflow declares, where a step at the run's top is named as its instance
    /// is spelt: a step's declaration, its type, and the handler its failure went to; a handler its ending raises; the
    /// step a redirect goes to; and the failed step a visit of the recovery puts right, by its path.
    /// </summary>
    private static bool NamesADeclaration(FieldInfo field)
        => (field.DeclaringType == typeof(FlowStepRecord) || field.DeclaringType == typeof(FlowSnapshotStep) || field.DeclaringType == typeof(FlowEvent))
            && field.Name is $"<{nameof(FlowStepRecord.Step)}>k__BackingField" or $"<{nameof(FlowStepRecord.Type)}>k__BackingField" or $"<{nameof(FlowStepRecord.HandledBy)}>k__BackingField"
            || (field.DeclaringType == typeof(FlowHandlerState) && field.Name == $"<{nameof(FlowHandlerState.Handler)}>k__BackingField")
            || (field.DeclaringType == typeof(FlowRecoveryThread) && field.Name == $"<{nameof(FlowRecoveryThread.Step)}>k__BackingField")
            || (field.DeclaringType == typeof(FlowRedirectRecord) && field.Name == $"<{nameof(FlowRedirectRecord.Target)}>k__BackingField");

    private static IReadOnlyList<FieldInfo> FieldsOf(Type type)
    {
        var fields = new List<FieldInfo>();

        for (var at = type; at is not null && at != typeof(object) && at != typeof(ValueType); at = at.BaseType)
        {
            fields.AddRange(at.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Where(field => !NamesADeclaration(field)));
        }

        return fields;
    }

    /// <summary>
    /// Whether a value of <paramref name="type"/> is a record of the run's to look into: one of the harness's own records or
    /// structs, or a tuple of them - never a definition, whose steps are declared and name no instance, nor a step's value, told as
    /// it stands.
    /// </summary>
    private static bool IsOurs(Type type)
        => type != typeof(WorkflowDefinition)
            && type != typeof(WorkflowStep)
            && type != typeof(FlowValue)
            && !type.IsEnum
            && (typeof(ITuple).IsAssignableFrom(type)
                || (type.Namespace?.StartsWith("DssHarness.Core", StringComparison.Ordinal) == true
                    && (type.IsValueType || type.GetMethod("<Clone>$") is not null)));

    /// <summary>Whether <paramref name="type"/> is JSON as a step answered it, told as it stands.</summary>
    private static bool IsJson(Type type) => type.Namespace?.StartsWith("System.Text.Json", StringComparison.Ordinal) == true;

    private static Type? ListOf(Type type) => Interface(type, typeof(IEnumerable<>))?.GetGenericArguments()[0];

    private static (Type Key, Type Value)? MapOf(Type type)
        => Interface(type, typeof(IDictionary<,>))?.GetGenericArguments() is [var key, var value] ? (key, value) : null;

    private static Type? Interface(Type type, Type open)
        => type.GetInterfaces().FirstOrDefault(one => one.IsGenericType && one.GetGenericTypeDefinition() == open);

    /// <summary>A run's work items, asked and answered by spelling.</summary>
    /// <param name="items">The work items.</param>
    /// <param name="layout">The run.</param>
    internal sealed class SpeltItems(FlowItems items, OrchestratorLayout layout)
    {
        private readonly FlowInstanceTree _ids = IdsOf(layout);

        /// <summary>The id of the instance <paramref name="spelling"/> spells among the run's, one no session made yet as a step of an item that waits among them.</summary>
        private string Named(string spelling) => FlowInstanceId.IsKey(spelling) ? spelling : items.Ids.Named(spelling);

        /// <summary>The work items themselves, for what asks them by id.</summary>
        public FlowItems Items => items;

        /// <inheritdoc cref="FlowItems.ItemOf"/>
        public string? ItemOf(string instance) => Said(items.ItemOf(Named(instance)));

        /// <inheritdoc cref="FlowItems.OwnerNamed"/>
        public string? OwnerNamed(string instance) => Said(items.OwnerNamed(Named(instance)));

        /// <inheritdoc cref="FlowItems.OwnerOf"/>
        public string? OwnerOf(string agent) => Said(items.OwnerOf(agent));

        private string? Said(string? id) => id is null ? null : _ids.Said(id);
    }

    /// <summary>A list whose items are each told as they are asked for.</summary>
    private sealed class ToldWhenAsked<T>(IReadOnlyList<T> held, FlowInstanceTree ids) : IReadOnlyList<T>
    {
        public T this[int index] => Spelt(held[index], ids);

        public int Count => held.Count;

        public IEnumerator<T> GetEnumerator() => held.Select(one => Spelt(one, ids)).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
