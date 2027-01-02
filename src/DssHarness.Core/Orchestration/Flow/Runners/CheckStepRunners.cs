using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Anchors;
using DssHarness.Core.Ci;
using DssHarness.Core.Codebase;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Pages;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Text;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// What every check that runs no legs answers with: its output, whatever it found; done where it passed; and where it
/// found red, red with the code its check gives what it found, which <c>failOn</c> then reads.
/// </summary>
internal static class CheckResults
{
    /// <summary>A check that reached its verdict.</summary>
    /// <param name="passed">Whether it found nothing red.</param>
    /// <param name="redCode">The code its check gives what it found red.</param>
    /// <param name="red">What it found red, in a line; null where it passed.</param>
    /// <param name="output">Its output.</param>
    public static FlowStepResult Checked(bool passed, int redCode, string? red, JsonObject output)
        => new()
        {
            Asked = null,
            Passed = true,
            Red = !passed,
            Exit = passed ? HarnessExit.Success : redCode,
            Error = passed ? null : red,
            Output = output,
        };
}

/// <summary>
/// Runs an <c>anchor-balance</c> step: the balance <c>check-anchor-balance</c> measures, from the step's <c>base</c>, in
/// the main checkout - what a fold changed is there - held to its <c>rows</c> where it names them, answering
/// <c>{passed, findings}</c>, each finding a line as the check prints it.
/// </summary>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="balance">Measures the balance.</param>
public sealed class AnchorBalanceStepRunner(IHarnessContextLoader contextLoader, IHostPlatform platform, IAnchorBalanceService balance) : IFlowStepTypeRunner
{
    /// <inheritdoc/>
    public string Type => "anchor-balance";

    /// <inheritdoc/>
    public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        var (place, _) = await FlowStepRunners.PlaceOf(run, contextLoader, platform, cancellationToken).ConfigureAwait(false);
        var tree = place.Repository;

        var report = await balance.CheckAsync(tree, run.Step.Base, cancellationToken).ConfigureAwait(false);
        var held = FlowStepKeys.NamesOf(run.Step.Rows, run, "rows") is { } rows ? report.HeldTo(rows) : report;

        if (run.Step.LetWaiting is true)
        {
            held = held.LettingWaiting();
        }

        var findings = AnchorReports.BalanceFindings(held);

        return CheckResults.Checked(
            held.Passed,
            AnchorExit.Findings,
            $"the anchor balance found {ReportText.Counted(findings.Count, "finding")}",
            new JsonObject { ["passed"] = held.Passed, ["findings"] = new JsonArray([.. findings.Select(line => (JsonNode?)line)]) });
    }
}

/// <summary>
/// Runs an <c>anchor-citations</c> step: the check <c>check-anchor-citations</c> makes, of the step's <c>subject</c>, in
/// the main checkout - held to its <c>paths</c> where it names them - answering <c>{passed, findings}</c>, each citation
/// that resolves to no row a line as the check prints it.
/// </summary>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="citations">Checks the citations.</param>
public sealed class AnchorCitationsStepRunner(IHarnessContextLoader contextLoader, IHostPlatform platform, IAnchorCitationService citations) : IFlowStepTypeRunner
{
    /// <inheritdoc/>
    public string Type => "anchor-citations";

    /// <inheritdoc/>
    public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        var (place, _) = await FlowStepRunners.PlaceOf(run, contextLoader, platform, cancellationToken).ConfigureAwait(false);
        var tree = place.Repository;

        var report = await citations.CheckAsync(tree, AnchorCitationSubjects.Of(run.Step.Subject), cancellationToken).ConfigureAwait(false);
        var held = FlowStepKeys.NamesOf(run.Step.AnchorPaths, run, "paths") is { } paths ? report.HeldTo(paths) : report;

        return CheckResults.Checked(
            held.Passed,
            AnchorExit.Findings,
            $"{ReportText.Counted(held.Unresolved.Count, "citation")} of {held.SubjectDescription} resolve to no row",
            new JsonObject
            {
                ["passed"] = held.Passed,
                ["findings"] = new JsonArray([.. held.Unresolved.Select(citation => (JsonNode?)AnchorCitationReports.Line(citation))]),
            });
    }
}

/// <summary>
/// Runs a <c>class-closure</c> step: the classes the item's plan declares and the closing record its builder answered,
/// judged by <see cref="ClassClosureRules"/> before the fold - nothing is folded without a record that closes its
/// classes. What the record is judged against the runner gathers: the paths the agent changed - what the fold's own dry
/// weighing of its worktree would write, remove or merge, and what the run's ledger of its folds says its earlier folds
/// of the agent changed, so a site folded before a review is still the agent's work after it; every tool call of the
/// agent's stored streams, by the one reading of a stream's calls (<see cref="Agents.AgentStreamCalls"/>), and what each
/// of their measure calls measured - its leg, tests and cell - and answered, by its own record in the directory
/// of the step whose stream holds it, and when that
/// record was written (<see cref="ClassClosureMeasure"/>); what its
/// worktree still declares, through the graph's view of its tree - synced where the step starts, and once more where it no
/// longer holds the extract of a site marked deleted - and, where the view does not answer, its text, which may say that a
/// declaration is gone and never that one is there; the arms the
/// registry of its worktree declares, where an arm its work adds stands before the fold merges it in; and each home's
/// touches since the base the step names, the item's own commits left out by the run's fold ledger. A dry weighing that
/// could not be made fails the step with its own code and words, for nothing it would have answered is read as none.
/// Its answer is an output - <c>{passed, problems, hotspots, touches}</c> - and a failure of its own kind: the record's
/// problems (1), which <c>close-class</c> repairs, or a home audit it requires and lacks (2), which <c>home-audit</c>
/// makes. The same judgement reads the answer of a reason step whose record it will judge, at the answer itself
/// (<see cref="AnswerProblemsAsync"/>), so the builder puts the record's problems right in its own conversation and no
/// <c>close-class</c> is drawn for what it could see.
/// </summary>
/// <param name="contextLoader">Finds the repository and its configuration, and the agent's worktree's.</param>
/// <param name="platform">This machine.</param>
/// <param name="store">Reads the agent's record, the item's stored streams and the run's fold ledger.</param>
/// <param name="fileSystem">
/// Lists the agent's step directories and reads the measure records in them - the stored streams are the store's to read -
/// and, of the agent's worktree: whether a deleted site's file stands, its text where the graph does not answer what it
/// declares, and the text of the record's and the changed files where the graph names no test a pin does.
/// </param>
/// <param name="agents">Weighs the fold, for the paths the agent changed.</param>
/// <param name="graphs">The run's codebase graph, for the view of the agent's tree.</param>
/// <param name="gitClient">Counts each home's touches.</param>
/// <param name="listings">The one reading of the arms registry.</param>
/// <param name="isolation">
/// Reads this machine's places no agent reaches, for the place tables a record's path is held to before anything of it is
/// read (<see cref="Agents.Runtime.AgentValuePlaces"/>).
/// </param>
public sealed class ClassClosureStepRunner(
    IHarnessContextLoader contextLoader,
    IHostPlatform platform,
    OrchestrationStore store,
    IFileSystem fileSystem,
    IAgentService agents,
    ICodebaseGraphService graphs,
    IGitClient gitClient,
    Mutations.ArmListingReader listings,
    Agents.Isolation.IAgentIsolation isolation) : IFlowStepTypeRunner, IFlowAnswerCheckRunner
{
    /// <inheritdoc/>
    public string Type => "class-closure";

    /// <inheritdoc/>
    public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        var (judged, record, uncounted, failed) = await JudgedAsync(run, atTheAnswer: false, cancellationToken).ConfigureAwait(false);

        if (failed is not null)
        {
            return failed;
        }

        // A count the record holds that does not read leaves no judgement to make: the record is no record, never one judged
        // as if it counted none (ClosureCounts). The refusal names every such count, each a sentence of its own in the
        // record's order, as the judgement at the answer lists them, so none is found only by a run after this one.
        if (uncounted.Count > 0)
        {
            throw new HarnessException(HarnessExit.Refused, string.Join(' ', uncounted.Select(count => count.Refusal)));
        }

        var output = new JsonObject
        {
            ["passed"] = judged!.Passed,
            ["problems"] = new JsonArray([.. judged.Problems.Concat(judged.Audits).Select(problem => (JsonNode?)problem)]),
            ["hotspots"] = new JsonArray([.. judged.Hotspots.Select(hotspot => new JsonObject
            {
                ["class"] = hotspot.Class,
                ["path"] = hotspot.Path,
                ["touches"] = hotspot.Touches,
            })]),
            ["touches"] = new JsonArray([.. judged.Touches.Select(touch => new JsonObject
            {
                ["class"] = touch.Class,
                ["path"] = touch.Path,
                ["byOthers"] = touch.ByOthers,
                ["all"] = touch.All,
            })]),

            // What the searches could not tell, which a review of the item reads (FlowClosureRecords.UntoldOf).
            ["untold"] = new JsonArray([.. judged.Untold.Select(untold => (JsonNode?)untold)]),

            // Each test the change took out, had skipped or took an assertion of, for its reviewers and the run's report.
            ["testsChanged"] = new JsonArray([.. judged.TestsChanged.Select(test => (JsonNode?)test)]),

            // The record judged, as it was read: what the run's words and its report gather of the item.
            ["record"] = record!.Copy(),
        };

        if (judged.Problems.Count > 0)
        {
            return CheckResults.Checked(false, ClassClosureExit.Findings, $"the class closure found {ReportText.Counted(judged.Problems.Count, "problem")}", output);
        }

        return judged.Audits.Count > 0
            ? CheckResults.Checked(false, ClassClosureExit.HomeAudit, $"the class closure requires {ReportText.Counted(judged.Audits.Count, "home audit")}", output)
            : CheckResults.Checked(true, ClassClosureExit.Findings, string.Empty, output);
    }

    /// <summary>
    /// What this step, run as <paramref name="check"/> is with a builder's answer in its read, would find wrong with the
    /// record that answer gives - the record's problems (1), by the one judgement its own run makes, over the agent's work as
    /// it stands at the answer: its tree, its streams, its fold weighed dry. A home audit the record lacks (2) is not among
    /// them: it is asked for the run's history of the home, which another step's work wrote, and is the home audit's to make
    /// at the check's own moment. A count the record holds that does not read (<see cref="ClosureCounts"/>) is a problem of the
    /// answer, in the words the check's own run refuses it in, so the builder is sent back for it - the schema at the door
    /// holds every count by the same rule, so only a record the answer reads from elsewhere holds one. None where the check
    /// could not judge now - its weighing failed, or what it reads did not read: a record of the run's or a file of the agent's
    /// tree, the repository's configuration, git - which its own run says.
    /// </summary>
    /// <param name="check">The check's run, as the engine would hand it the run as it stands, with what it reads of the answer.</param>
    /// <param name="cancellationToken">Stops the judging.</param>
    public async Task<IReadOnlyList<string>> AnswerProblemsAsync(FlowStepRun check, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(check);

        try
        {
            var (judged, _, uncounted, _) = await JudgedAsync(check, atTheAnswer: true, cancellationToken).ConfigureAwait(false);

            return uncounted.Count > 0 ? [.. uncounted.Select(count => count.Refusal)] : judged?.Problems ?? [];
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
        {
            // What a read of the judgement throws - the count it reads of the record is never thrown there - is the check's own
            // moment's to say, a file of the agent's tree the system would not give among them.
            return [];
        }
    }

    /// <summary>
    /// What the test step whose ledger <paramref name="step"/> keeps ran of each leg that passed or failed, by what its reports
    /// say of each test (<see cref="ClassClosureReported.Of"/>), as a measure call's run is read.
    /// </summary>
    private IEnumerable<ClassClosureMeasured> StepRuns(string step)
    {
        var ledger = Path.Combine(step, OrchestratorLayout.StepLedgerFileName);

        foreach (var line in FlowStepLedgers.Read(fileSystem, step, step: null)?.Legs ?? [])
        {
            if (line.Leg is not { } leg || Verdicts.Parse(line.Verdict) is not { } verdict || (verdict != LegVerdict.Passed && FlowLegVerdicts.ClassOf(verdict) != FlowLegClass.Red))
            {
                continue;
            }

            yield return new ClassClosureMeasured(
                leg,
                [.. (line.Affected is { Whole: false } chosen ? chosen.Units : []).SelectMany(unit => unit.Naming)],
                string.Empty,
                verdict == LegVerdict.Passed ? "passed" : "failed",
                fileSystem.LastWriteTimeUtc(ledger))
            {
                By = "the run's own test step",
                Reported = ClassClosureReported.Of(line, measured: true),
            };
        }
    }

    /// <summary>
    /// The record <paramref name="run"/> reads judged by <see cref="ClassClosureRules"/> against the agent's work as it stands,
    /// with the record as it was read; or each count the record holds that does not read (<see cref="ClassClosureRecord.Read"/>),
    /// judged no further, for a record whose count does not read is no record; or the step's failure, where it cannot judge.
    /// The one judgement the step's own run and an answer judged at the answer make.
    /// </summary>
    /// <param name="run">The step's run, with what the engine read for it.</param>
    /// <param name="atTheAnswer">Whether the record is judged where it is answered, whose door says what its citations by number get wrong (<see cref="ClassClosureProof.NumbersSaid"/>).</param>
    /// <param name="cancellationToken">Stops the judging.</param>
    private async Task<(ClassClosureJudged? Judged, JsonArray? Record, IReadOnlyList<ClosureCountUnread> Uncounted, FlowStepResult? Failed)> JudgedAsync(FlowStepRun run, bool atTheAnswer, CancellationToken cancellationToken)
    {
        var (place, context) = await FlowStepRunners.PlaceOf(run, contextLoader, platform, cancellationToken).ConfigureAwait(false);

        if ((run.WorksIn ?? run.Target) is not { } agent)
        {
            return (null, null, [], FlowStepResult.Ended(passed: false, HarnessExit.InternalError, $"'{run.Spelling}' is a {Type} step, and the engine named no agent whose work it judges"));
        }

        if (run.Read is not { } read || !read.TryGetValue("classes", out var given) || given.IsMissing || given.ToNode() is not JsonArray declared)
        {
            return (null, null, [], FlowStepResult.Ended(passed: false, HarnessExit.ConfigInvalid, $"'{run.Spelling}' checks the classes its classes yields, and it yields no list"));
        }

        if (!read.TryGetValue("record", out var answered) || answered.IsMissing || answered.ToNode() is not JsonArray record)
        {
            record = [];
        }

        // What the record leaves to the plan is taken from it, so what is judged, kept and reported is the record whole.
        record = ClassClosureRules.Completed(declared, record, platform.PathComparison);

        List<PlannedClass> planned = [.. declared.Select(PlannedClass.In).OfType<PlannedClass>()];
        var counts = new ClosureCounts($"What '{run.Spelling}' reads as its record", $"the judgement of '{run.Spelling}'");
        var readings = record.Select((entry, index) => ClassClosureRecord.Read(entry, JsonPlace.Root.Item(index), counts)).ToList();

        if (readings.Select(entry => entry.Unread).OfType<ClosureCountUnread>().ToList() is { Count: > 0 } uncounted)
        {
            return (null, record, uncounted, null);
        }

        List<ClassClosureRecord> entries = [.. readings.Select(entry => entry.Record).OfType<ClassClosureRecord>()];
        var layout = OrchestratorLayout.Of(context.Layout, place.Run);
        var worksOn = store.ReadAgent(layout, agent);
        var worktree = worksOn is null ? null : AgentWorktrees.WorkedIn(fileSystem, worksOn, context.Layout);

        // A record's path is read only where the agent's own file tools could read it: held to the place tables an agent's
        // value is (AgentValuePlaces) - its links followed and held to the worktree, its spelling, every read the agent's
        // policy refuses - each path judged once, however often it is asked; and its file read only as those tools open one,
        // where it stands decided again by the same tables (AgentValueReach.OpenRead), never by its path after the judgement.
        Func<string, string?>? unreachable = null;
        Agents.Runtime.AgentValueReach? reach = null;

        if (worktree is not null)
        {
            var places = reach = Agents.Runtime.AgentValuePlaces.In(fileSystem, platform, isolation, context, worktree, cancellationToken);
            var judgedPlaces = new Dictionary<string, string?>(StringComparer.Ordinal);

            unreachable = path => judgedPlaces.TryGetValue(path, out var why) ? why : judgedPlaces[path] = places.Refusal(path, PathAccess.Read);
        }

        // The paths the agent changed: what the fold itself would write now - one owner of that - and what the run's
        // earlier folds of the agent changed, which the fold no longer writes once the main tree holds them as it does.
        var weighed = await WeighedAsync(place, agent, cancellationToken).ConfigureAwait(false);

        if (weighed.Failed is { } failed)
        {
            return (null, null, [], failed);
        }

        IReadOnlyList<string> changed =
        [
            .. weighed.Planned!.WouldWrite
                .Concat(weighed.Planned.Conflicting)
                .Concat(FoldLedger.Changed((store.ReadFolds(layout)?.FoldsOfAgent(agent) ?? []).Where(entry => entry.Settled)))
                .Distinct(StringComparer.Ordinal),
        ];

        // Every tool call of the agent's stored streams - each step of its own directory - by the one reading of a stream's
        // calls: paired with its answer by its id, its tool by the runtime's name, whichever client made it, each with
        // whether its tool ran. Each measure call, whatever it answered, with what its own record - kept in the directory of
        // the step whose stream holds it - says it measured, its leg, tests and cell, and when the record was written.
        var calls = new Dictionary<string, Agents.AgentStreamCall>(StringComparer.Ordinal);
        var measures = new Dictionary<string, ClassClosureMeasure>(StringComparer.Ordinal);

        var kept = layout.AgentPlaceAt(fileSystem, agent);

        // What each run of the item's tests stood on: a measure call's, by its id, and each leg of a test step's of the run.
        var stoodOn = new List<(string Id, ClassClosureMeasured? OfStep, LegTreeStand? Tree)>();

        // What each build of the agent's own changed of the tree, which is no edit of it.
        var built = new List<(LegTreeStand? Tree, DateTime Written)>();

        foreach (var step in OrchestratorLayout.StepDirectoriesIn(fileSystem, kept.StepsDirectory))
        {
            foreach (var call in Agents.AgentStreamCalls.Answered(store.ReadStepStream(step)))
            {
                calls[call.Id] = call;

                if (call.Tool == Agents.AgentMeasureSupport.ToolName)
                {
                    measures[call.Id] = ClassClosureMeasure.Of(fileSystem, step, call.Id);
                    stoodOn.Add((call.Id, null, LegTreeStand.Read(fileSystem, Agents.AgentMeasureSupport.RecordsOf(step, call.Id))));
                }
                else if (call.Tool is Agents.AgentLegCalls.BuildToolName or Agents.AgentLegCalls.ListTestsToolName
                    && Agents.AgentLegCalls.RecordsOf(step, call.Tool, call.Id) is var records
                    && LegTreeStand.Read(fileSystem, records) is { } left)
                {
                    built.Add((left, LegTreeStand.WrittenIn(fileSystem, records)));
                }
            }

            if (LegTreeStand.Read(fileSystem, step) is { } tested)
            {
                stoodOn.AddRange(StepRuns(step).Select(ran => ($"{step}/{ran.Leg}", (ClassClosureMeasured?)ran, (LegTreeStand?)tested)));
            }
        }

        // A run shows a cell while the tree is as it ran on it: compared by what the files hold, one that is not says what changed.
        IReadOnlyList<LegTreeMoved?> moved = worktree is null || stoodOn.Count == 0
            ? [.. stoodOn.Select(_ => (LegTreeMoved?)null)]
            : await LegTreeStand.MovedSinceAsync(gitClient, worktree, await LegTreeStand.OfAsync(gitClient, worktree, cancellationToken).ConfigureAwait(false), [.. stoodOn.Select(run => (run.Tree, (run.OfStep ?? measures[run.Id].Measured)?.Written ?? default)), .. built], cancellationToken).ConfigureAwait(false);
        var stepRuns = new List<(string Id, ClassClosureMeasured Ran)>();

        foreach (var ((id, ofStep, stood), since) in stoodOn.Zip(moved))
        {
            if (ofStep is not null)
            {
                stepRuns.Add((id, ofStep.On(stood, since)));
            }
            else if (measures[id] is { Measured: { } measured } measure)
            {
                measures[id] = measure with { Measured = measured.On(stood, since) };
            }
        }

        // The graph's view of the agent's tree, where the run made one - synced where the step started, so it is the tree
        // as the work left it: what a site's file still declares is read from it. Its read holds the graph until the judging
        // is done.
        var (held, unsynced) = await ViewAsync(
            run,
            place,
            context,
            agent,
            worksOn,
            [.. entries.SelectMany(entry => entry.Sites.Where(site => site.After == ClassClosureRecord.Deleted).Select(site => site.Path).Append(entry.HomePath)).Where(path => ClassClosureRules.Reads(path, unreachable)).Distinct(StringComparer.Ordinal)],
            cancellationToken).ConfigureAwait(false);
        using var view = held;
        var queries = view is null ? null : new CodebaseGraphQueries(view);

        // What the judgement reads of each file, once a path however many sites of it the record names: what the view says of
        // one a site was deleted from; and of the text of any, what each question of it found, never the text itself.
        var sites = new Dictionary<string, DeletedSiteFile>(StringComparer.Ordinal);
        var asks = new Dictionary<(string Path, string Symbol), (ClassClosureDeclares? Told, GraphSitesSearch? Searched, string? Why)>();
        var told = new Dictionary<(string Path, string Symbol), ClassClosureDeclares>();
        var written = new HashSet<string>(StringComparer.Ordinal);

        // Whether a site's file stands now, looked at where an agent's read of it is decided again (AgentValueReach.Standing),
        // never by its path after the judgement: a link put on its way since tells nothing where it leads to a place that read is
        // refused, nor where it is met while the look is made; one that led, as the place was decided again, to a place it is
        // allowed is the file there, or none. Null with no worktree.
        Agents.Runtime.AgentValueStanding? Stands(string path) => reach?.Standing(Path.Combine(worktree!, path));

        DeletedSiteFile FileOf(string path)
        {
            if (!sites.TryGetValue(path, out var file))
            {
                // The path the view holds the file at, however the record spells it.
                var at = queries?.HeldPath(path, platform.PathComparison) ?? path;

                sites[path] = file = new DeletedSiteFile(
                    queries?.DeclarationsOf(at),
                    queries?.DeclarationsUntold(at),
                    queries is null ? "the run holds no codebase graph of its worktree" : queries.DeclarationsUntoldSaid(at),
                    new Lazy<Agents.Runtime.AgentValueStanding?>(() => Stands(path)));
            }

            return file;
        }

        // What a deleted site's file answers of the symbol before its text is read; or, where its text alone can tell, what the
        // text is searched for and why the graph does not tell: once a file and symbol, however often it is asked.
        (ClassClosureDeclares? Told, GraphSitesSearch? Searched, string? Why) Asked(string path, string symbol)
            => asks.TryGetValue((path, symbol), out var asked) ? asked : asks[(path, symbol)] = AskedOnce(path, symbol);

        // What the symbol names, by the one reading of it, literal first (ClassClosureRules.SiteSymbolOf): the whole file, a
        // literal, something that holds no name - a separator alone, a file's line of the site's own file or one the view holds -
        // or a name, a key path a colon parts among them.
        ClassClosureSiteSymbol KindOf(string path, string symbol)
            => ClassClosureRules.SiteSymbolOf(path, symbol, platform.PathComparison, queries is null ? null : written => queries.HeldPath(written, platform.PathComparison) is not null);

        // Whether the file's presence alone answers what such a symbol is asked: the whole file, and what holds no name.
        static bool ToldByPresence(ClassClosureSiteSymbol kind) => kind is ClassClosureSiteSymbol.WholeFile or ClassClosureSiteSymbol.Nameless;

        (ClassClosureDeclares? Told, GraphSitesSearch? Searched, string? Why) AskedOnce(string path, string symbol)
        {
            var file = FileOf(path);
            var kind = KindOf(path, symbol);

            // A declaration the graph holds is there, however little of the file's references it bound; only its silence is
            // doubted, where it does not answer what the file declares. A literal is no declaration it holds.
            if (kind is ClassClosureSiteSymbol.Name && file.Declared?.Named(symbol) is { Count: > 0 })
            {
                return (ClassClosureDeclares.Still, null, null);
            }

            // A presence that is the answer is looked at as the judgement asks it, after the holders' texts were read, never told by
            // an earlier look; a name's by one look a file, for its text is looked at again before it is read (SiteTextAsync).
            var presence = ToldByPresence(kind);

            if ((presence ? Stands(path) : file.Looked.Value) is not { } looked)
            {
                return (ClassClosureDeclares.NotTold("its agent has no worktree to read"), null, null);
            }

            // Where an agent's read of the file is refused as it is looked at - a link put on its way since its judgement - nothing
            // tells whether it stands, nor whether it still declares the symbol.
            if (looked.Denied is { } denied)
            {
                return (ClassClosureDeclares.NotTold($"whether the file stands was not looked at: {denied.Reason}"), null, null);
            }

            // The whole file and what holds no name name nothing the graph or a text could say is gone: only the file's absence
            // tells, whatever the graph answers. Presence alone is the answer, so a look that failed is raised as it came, never
            // read as a file that stands.
            if (presence)
            {
                return (looked.Length is null ? ClassClosureDeclares.No
                    : ClassClosureDeclares.NotTold(kind is ClassClosureSiteSymbol.Nameless nameless ? $"the file still stands, and {nameless.Why}" : "the file still stands, and the record names no symbol of it"), null, null);
            }

            if (looked.Length is null)
            {
                return (ClassClosureDeclares.No, null, null);
            }

            // A literal is no declaration the graph holds: its file's text alone tells it gone, whatever the graph answers.
            var literal = (kind as ClassClosureSiteSymbol.Literal)?.Value;

            if ((file.Why ?? (literal is null ? null : "no declaration the codebase graph holds is a literal")) is not { } why)
            {
                return (ClassClosureDeclares.No, null, null);
            }

            // The graph read the file and no longer holds what it read, which the sync made again did not mend: no reading of
            // the text stands in for it.
            if (file.Untold is { Reason: GraphTextReason.Unextracted })
            {
                return (ClassClosureDeclares.NotTold(unsynced is null ? $"{why}, though it was synced again" : $"{why}, and could not be synced again: {unsynced}"), null, null);
            }

            // The text is asked for what a source must write where it declares the symbol, by the one owner of that search
            // (GraphSitesSearch.Named): its last name as a source writes it, never its scopes, which no source writes beside a
            // member's name; of a key path, each environment spelling of the keys it names too, which writes every scope joined
            // by '__'; a last name that holds '__' as it is written; or a literal's value. A text holds no scope to confirm what
            // declares a name it holds, so one that holds it tells nothing but that; one that holds it nowhere declares it no longer.
            // A name is read as the file is once its text is read (GraphSitesSearch.OfFile, in SiteTextAsync): compared as its
            // language compares its names - of a file whose name says none, the language its first line says runs it - and a
            // constructor Dart calls by its type's name read so only where no node says whose it is and Dart reads the file. A
            // literal's value is searched as it is written.
            var searched = kind switch
            {
                ClassClosureSiteSymbol.Literal => GraphSitesSearch.Literal(literal!),
                ClassClosureSiteSymbol.Name name => queries is null ? CodebaseGraphQueries.DeclarationSearchWithNoGraph(symbol, name.Placed) : queries.DeclarationSearch(symbol, name.Placed),
                _ => throw new InvalidOperationException($"A site's symbol of the kind {kind.GetType().Name} is told before its text is asked."),
            };

            return (null, searched, why);
        }

        // What the text answered is read before the judgement (below), of every file and symbol it asks by name.
        ClassClosureDeclares Declares(string path, string symbol) => Asked(path, symbol).Told ?? told[(path, symbol)];

        bool Resolved(string name) => queries?.Resolve(name) is GraphResolve.Found or GraphResolve.Candidates;

        bool TestDeclared(string name) => Resolved(name) || written.Contains(name);

        // The arms the registry of the agent's worktree declares, where its configuration declares one: an arm the work
        // adds is there, and reaches the main tree's only through the fold - the registry alone, no leg's tree read.
        var tree = worktree is null ? context : await contextLoader.LoadAsync(worktree, cancellationToken).ConfigureAwait(false);
        var arms = await listings.DeclaredArmsAsync(tree, Type, cancellationToken).ConfigureAwait(false);

        List<string> homes = [.. entries.Select(entry => entry.HomePath).Distinct(platform.PathComparer())];
        var touches = await TouchesAsync(place, layout, store, run, homes, cancellationToken).ConfigureAwait(false);

        // The classes the run's reviews reopened a second time, from the item's ledger - what route-findings keeps and
        // the home audit is asked for again here, whichever course sent the class back - by their ids, compared
        // ordinally on every machine: a class id is no path.
        var reopened = store.ReadClosureLedger(layout, agent)?.ReopenedTwice();

        var proof = new ClassClosureProof(
            changed,
            calls,
            measures,
            Declares,
            TestDeclared,
            arms,
            TouchesByOthers: touches.ByOthers,
            TouchesAll: touches.All,
            TouchesRequired: run.Step.Touches ?? WorkflowStepTypes.DefaultTouches,
            HotspotAt: run.Step.Hotspot ?? WorkflowStepTypes.DefaultHotspot,
            ReopenedTwice: reopened,
            platform.PathComparison)
        {
            FileNamed = queries is null ? null : queries.FileNamed,
            Unreachable = unreachable,
            Numbered = Agents.AgentCallLog.Read(fileSystem, kept.Directory),
            NumbersSaid = atTheAnswer,
            StepRuns = stepRuns,
            TestsToCome = atTheAnswer,
            Legs = [.. tree.Config.Legs.Keys],
            // The arms the item's own sweep runs, as the answer lists them beside the record: held to the record's own.
            ListedArms = FlowStepKeys.NamesOf(run.Step.Arms, run, "arms"),
        };

        if (worktree is not null && reach is not null)
        {
            // Every file's text is asked, before the judgement, all it may be asked: of each home and deleted site the judgement asks by
            // name (ClassClosureRules.DeclarationsAsked) whose file its text alone can tell of, what a source writes of the symbol;
            // and each test a pin names that the graph does not resolve, among the homes, the sites and the paths the agent
            // changed, each until one writes it - never a path outside the tree or one the agent's own file tools may not read,
            // which the judgement refuses (ClassClosureRules.Reads). Each file is read once, however many questions it is asked. A
            // symbol the file's presence alone answers is asked by the judgement, once those texts are read, never here.
            // A planned class with no entry is asked of by the plan's own home and sites.
            var searches = new Dictionary<string, List<SiteSearch>>(StringComparer.Ordinal);
            IReadOnlyList<ClassClosureRecord> placed = [.. entries, .. ClassClosureRules.Unrecorded(planned, entries)];

            foreach (var (path, symbol) in ClassClosureRules.DeclarationsAsked(placed, proof))
            {
                if (!ToldByPresence(KindOf(path, symbol)) && Asked(path, symbol) is { Told: null, Searched: { } searched, Why: { } why })
                {
                    (searches.TryGetValue(path, out var asked) ? asked : searches[path] = []).Add(new SiteSearch(symbol, searched, why));
                }
            }

            List<string> holders =
            [
                .. placed.SelectMany(entry => new[] { entry.HomePath }.Concat(entry.Sites.Select(site => site.Path)))
                    .Concat(changed)
                    .Where(path => ClassClosureRules.Reads(path, unreachable))
                    .Distinct(StringComparer.Ordinal),
            ];

            // The files a test's name was sought in and not read are the proof's: a test none read writes is then untold. So is
            // each path the agent changed that its own file tools may not read, never looked at nor read here.
            var unread = await TextsAsync(
                reach,
                worktree,
                holders,
                searches,
                entries.SelectMany(entry => entry.PinTests).Distinct(StringComparer.Ordinal).Where(name => !Resolved(name)).ToHashSet(StringComparer.Ordinal),
                told,
                written,
                cancellationToken,
                path => queries?.Files.GetValueOrDefault(path)?.Charset).ConfigureAwait(false);
            proof = proof with
            {
                TestsUnread =
                [
                    .. unread,
                    .. changed.Where(path => !string.IsNullOrWhiteSpace(path))
                        .Select(path => (Path: path, Why: ClassClosureRules.OutOfReach(path, unreachable)))
                        .Where(file => file.Why is not null)
                        .Select(file => (file.Path, $"it {file.Why}")),
                ],
            };
        }

        var judged = ClassClosureRules.Judge(planned, entries, proof);

        if (run.Step.TestsChanged is null || worktree is null || reach is null || string.IsNullOrWhiteSpace(run.Step.Base))
        {
            return (judged, record, [], null);
        }

        // The tests the change took out, had skipped or took an assertion of, told of the files' texts: what the commit the run
        // began at holds, and what stands in the agent's tree, each read as its own file tools read one.
        List<string> touched = [.. changed.Where(path => ClassClosureRules.Reads(path, unreachable))];
        var before = touched.Count == 0 ? new Dictionary<string, string?>() : await gitClient.ReadFilesAtCommitAsync(worktree, run.Step.Base.Trim(), touched, cancellationToken).ConfigureAwait(false);
        var files = new List<TestsKept.Changed>();

        foreach (var path in touched)
        {
            var file = Path.Combine(worktree, path);

            if (reach.Standing(file) is not { Denied: null } stands)
            {
                continue;
            }

            if (stands.Length is not { } length)
            {
                files.Add(new(path, before.GetValueOrDefault(path), null));
                continue;
            }

            // One whose text does not read is no text a test stands in: it is told of by nobody, never as a test taken out.
            using var decoded = await CodeFileText.DecodeAsync(() => reach.OpenRead(file), file, length, cancellationToken, CharacterSet.Asked(queries?.Files.GetValueOrDefault(path)?.Charset)).ConfigureAwait(false);

            if (decoded.IsRead)
            {
                files.Add(new(path, before.GetValueOrDefault(path), decoded.Text.ToString()));
            }
        }

        var tests = TestsKept.Of(files);
        var named = read.TryGetValue("testsChanged", out var saidOf) && !saidOf.IsMissing ? saidOf.ToNode() as JsonArray : null;

        return (judged with { Problems = [.. judged.Problems, .. TestsKept.Problems(tests, named)], TestsChanged = TestsKept.Shown(tests, named) }, record, [], null);
    }

    /// <summary>
    /// What a judgement's files' texts answer, each file read once however many questions it is asked: of each deleted site
    /// asked by name whose file its text alone can tell of (<paramref name="searches"/>), whether the text holds what is searched
    /// for, into <paramref name="told"/>; and of the test names <paramref name="sought"/>, those a holder that stands writes, into
    /// <paramref name="written"/> - one search of every name, made once a check (<see cref="WrittenNames"/>) and asked of each
    /// holder in turn for the names still sought, so a judgement's work is linear in the files and the names together, never a
    /// search a file. Every file is looked at and read through <paramref name="reach"/> (<see cref="SiteTextAsync"/>). Answers
    /// each holder asked for names whose text was not read, with why, in the order asked: what a test none read writes leaves
    /// untold (<see cref="ClassClosureProof.TestsUnread"/>).
    /// </summary>
    /// <param name="reach">Looks at a file and opens it to read, each as an agent's own read of it is decided (<see cref="Agents.Runtime.AgentValueReach.Standing"/>, <see cref="Agents.Runtime.AgentValueReach.OpenRead"/>).</param>
    /// <param name="worktree">The tree the paths are of, absolute.</param>
    /// <param name="holders">The paths a test's name is looked for in, each once: the homes, the sites and the paths the agent changed that it may read.</param>
    /// <param name="searches">Each path's deleted sites' questions of its text.</param>
    /// <param name="sought">The test names no graph resolved, each sought until a holder writes it: emptied of those found.</param>
    /// <param name="told">Where each site's answer is put, by its path and symbol.</param>
    /// <param name="written">Where each name a holder writes is put.</param>
    /// <param name="cancellationToken">Stops the reads.</param>
    /// <param name="charsetOf">The character set the graph read a file in, by its path (<see cref="CodeGraphFileEntry.Charset"/>); null of one read in none.</param>
    internal static async Task<IReadOnlyList<(string Path, string Why)>> TextsAsync(
        Agents.Runtime.AgentValueReach reach,
        string worktree,
        IReadOnlyList<string> holders,
        IReadOnlyDictionary<string, List<SiteSearch>> searches,
        HashSet<string> sought,
        IDictionary<(string Path, string Symbol), ClassClosureDeclares> told,
        ISet<string> written,
        CancellationToken cancellationToken,
        Func<string, string?>? charsetOf = null)
    {
        ArgumentNullException.ThrowIfNull(reach);
        ArgumentNullException.ThrowIfNull(holders);
        ArgumentNullException.ThrowIfNull(searches);
        ArgumentNullException.ThrowIfNull(sought);
        ArgumentNullException.ThrowIfNull(told);
        ArgumentNullException.ThrowIfNull(written);

        var holding = holders.ToHashSet(StringComparer.Ordinal);
        List<(string Path, string Why)> unread = [];

        // One search of every test's name sought, made once a check and asked of each holder in turn for those still sought.
        var writtenNames = sought.Count == 0 ? null : new WrittenNames([.. sought]);

        foreach (var path in holders.Concat(searches.Keys.Where(path => !holding.Contains(path))).ToList())
        {
            var asked = searches.GetValueOrDefault(path) ?? [];
            var names = sought.Count > 0 && holding.Contains(path) ? writtenNames : null;

            if (asked.Count == 0 && names is null)
            {
                continue;
            }

            var (answers, writes, why) = await SiteTextAsync(reach, path, Path.Combine(worktree, path), CharacterSet.Asked(charsetOf?.Invoke(path)), asked, names, sought, cancellationToken).ConfigureAwait(false);

            foreach (var (symbol, answer) in answers)
            {
                told[(path, symbol)] = answer;
            }

            written.UnionWith(writes);
            sought.ExceptWith(writes);

            if (names is not null && why is not null)
            {
                unread.Add((path, why));
            }
        }

        return unread;
    }

    /// <summary>
    /// Which of a test's names a file writes, as they stand: in its text as the graph decodes it, or in its bytes where they are
    /// no text - every name sought in one pass over the file, all of them at once (<see cref="RunsSearch{T}"/>), however the
    /// names overlap and the file's characters repeat, the file never held whole. Its search is made once for every name a
    /// check seeks, and asked of each file in turn, what a match told of in a file let go once that file is read: work linear
    /// in the files and the names together, never a search a file. What a class's names are looked for by in the calls its
    /// record cites too (<see cref="ClassClosureRules"/>).
    /// </summary>
    /// <param name="names">Every name a check seeks, in the order asked.</param>
    internal sealed class WrittenNames(IReadOnlyList<string> names)
    {
        /// <summary>The characters or bytes read at once.</summary>
        private const int Part = 64 * 1024;

        private readonly Runs<char> _characters = new([.. names.Select(name => (name, name.ToCharArray()))]);

        private readonly Lazy<Runs<byte>> _bytes = new(() => new Runs<byte>([.. names.Select(name => (name, System.Text.Encoding.UTF8.GetBytes(name)))]));

        /// <summary>Which of the names <paramref name="text"/> writes, in the order each first ends.</summary>
        /// <param name="text">A file's text, read by position.</param>
        /// <param name="sought">The names still sought, every one of them among those asked; null where every name asked is, each as often as it was asked.</param>
        public IReadOnlyList<string> InText(CodeText text, IReadOnlySet<string>? sought = null)
        {
            ArgumentNullException.ThrowIfNull(text);

            _characters.Start(sought);
            var part = new char[(int)Math.Min(Part, Math.Max(1, text.Length))];

            for (long at = 0; at < text.Length && !_characters.All;)
            {
                var taken = (int)Math.Min(part.Length, text.Length - at);
                text.CopyTo(at, part.AsSpan(0, taken));
                _characters.Read(part.AsSpan(0, taken));
                at += taken;
            }

            return _characters.Found;
        }

        /// <summary>Which of the names, each as UTF-8 writes it, the bytes of the file <paramref name="open"/> opens hold, read streamed.</summary>
        /// <param name="open">Opens the file to read: what it throws, the read throws.</param>
        /// <param name="sought">The names still sought, every one of them among those asked; null where every name asked is.</param>
        /// <param name="cancellationToken">Stops the read.</param>
        public async Task<IReadOnlyList<string>> InBytesAsync(Func<Stream> open, IReadOnlySet<string>? sought, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(open);

            var runs = _bytes.Value;
            runs.Start(sought);
            var part = new byte[Part];
            var stream = open();

            await using (stream.ConfigureAwait(false))
            {
                for (int read; !runs.All && (read = await stream.ReadAsync(part, cancellationToken).ConfigureAwait(false)) > 0;)
                {
                    runs.Read(part.AsSpan(0, read));
                }
            }

            return runs.Found;
        }

        /// <summary>
        /// Every name's run of items, sought all at once in one pass over a sequence read a part at a time, the match carried
        /// across the parts; an empty name is held by any sequence. Made once, and started again for each sequence: what the
        /// sequence before told of let go place by place, each a place that sequence's own match went through.
        /// </summary>
        private sealed class Runs<T>
            where T : IEquatable<T>
        {
            /// <summary>The names with a run of one item at least, by their places among the runs sought.</summary>
            private readonly IReadOnlyList<string> _names;

            /// <summary>The names whose run holds no item, each held by any sequence.</summary>
            private readonly IReadOnlyList<string> _empty;

            private readonly RunsSearch<T>? _search;

            /// <summary>What this sequence's matches told the runs it holds by (<see cref="RunsSearch{T}.Marks"/>), let go as the next starts; null where no run is sought.</summary>
            private readonly RunsSearch<T>.Marks? _told;

            private readonly List<int> _ended = [];
            private List<string> _found = [];
            private IReadOnlySet<string>? _sought;
            private int _matched;
            private int _left;

            /// <summary>The search for each of <paramref name="runs"/>' names.</summary>
            /// <param name="runs">Each name and the run of items it is written as.</param>
            public Runs(IReadOnlyList<(string Name, T[] Run)> runs)
            {
                var written = runs.Where(run => run.Run.Length > 0).ToList();

                _names = [.. written.Select(run => run.Name)];
                _empty = [.. runs.Where(run => run.Run.Length == 0).Select(run => run.Name)];
                _search = written.Count == 0 ? null : new RunsSearch<T>([.. written.Select(run => (ReadOnlyMemory<T>)run.Run)]);
                _told = _search?.NewMarks();
            }

            /// <summary>Whether every name sought was found.</summary>
            public bool All => _left == 0;

            /// <summary>The names found, in the order they were: where each first ends.</summary>
            public IReadOnlyList<string> Found => _found;

            /// <summary>
            /// Starts a sequence: the match at its start, what the sequence before told of let go, and <paramref name="sought"/> the
            /// names it is asked for - null for every name asked - an empty one found at once.
            /// </summary>
            /// <param name="sought">The names still sought; null where every name asked is.</param>
            public void Start(IReadOnlySet<string>? sought)
            {
                _told?.Reset();
                _matched = 0;
                _sought = sought;
                _found = [.. _empty.Where(name => sought?.Contains(name) != false)];
                _left = (sought?.Count ?? (_names.Count + _empty.Count)) - _found.Count;
            }

            /// <summary>Carries the match across <paramref name="items"/>, the sequence's next part: each name sought found where its run first ends.</summary>
            public void Read(ReadOnlySpan<T> items)
            {
                if (_search is not { } search || _told is not { } told)
                {
                    return;
                }

                foreach (var item in items)
                {
                    _matched = search.Next(_matched, item);

                    if (search.Longest(_matched) < 0)
                    {
                        continue;
                    }

                    _ended.Clear();
                    search.Ended(_matched, told, _ended);

                    foreach (var name in _ended.Select(run => _names[run]).Where(name => _sought?.Contains(name) != false))
                    {
                        _found.Add(name);
                        _left--;
                    }
                }
            }
        }
    }

    /// <summary>One question a deleted site's file is asked of its text: the symbol, what is searched for of it, and why the graph does not tell.</summary>
    /// <param name="Symbol">The symbol, as the judgement asks it.</param>
    /// <param name="Searched">What a source must write of it where it declares it.</param>
    /// <param name="Why">Why the graph does not tell whether the file declares it.</param>
    internal sealed record SiteSearch(string Symbol, GraphSitesSearch Searched, string Why);

    /// <summary>
    /// What the text of the file at <paramref name="file"/> answers: of each of <paramref name="asked"/>, whether it holds what
    /// is searched for, untold where it does; and which of <paramref name="names"/> it writes. Decoded once, by the one rule of
    /// how the graph reads a file's bytes (<see cref="CodeFileText.DecodeAsync(IFileSystem, string, long, CancellationToken, Func{CharacterSet?}?)"/>), streamed and never held whole, then searched
    /// by position - every question together, in one pass for each way what they seek is held
    /// (<see cref="GraphSitesSearch.HeldIn(CodeText, IReadOnlyList{GraphSitesSearch})"/>), never a pass a question, and one for every test's name together -
    /// each pass reading again from
    /// the file what the text no longer holds decoded (<see cref="CodeText"/>), so a file of any length is read, and only the
    /// answers are kept. A file whose bytes are no text that rule reads answers each search untold, with why, and is asked for each
    /// name in its bytes as they stand, read once more, streamed; one found to have changed while it was read answers each
    /// untold, saying so, and writes no name; and so does one that, opened, stands at a place an agent's own read is refused -
    /// a link put on its way after its path was judged - nothing of it read, as is one whose place, decided again as it is
    /// looked at, is refused, whether a file stands there or none does. Whether it stands is <paramref name="reach"/>'s to look at
    /// (<see cref="Agents.Runtime.AgentValueReach.Standing"/>: a link that leads to a directory or to nothing holds no file), and
    /// every read of it is through <paramref name="reach"/>, which decides each open again. Beside the answers and the names, why its
    /// text was not read, where it was not and a file may stand there, one whose bytes are no text among them, whatever names
    /// they hold - null where it was read, or no file is there, as it is looked at or as it is opened, which writes no name. A file failure is raised as it came: the check's own run says it.
    /// </summary>
    /// <param name="reach">Looks at the file, and opens it to read, as an agent's own read of it is decided (<see cref="Agents.Runtime.AgentValueReach.Standing"/>, <see cref="Agents.Runtime.AgentValueReach.OpenRead"/>): every look and read of it.</param>
    /// <param name="path">The file, relative to the tree's root: each name is searched as the file reads names (<see cref="GraphSitesSearch.OfFile(SearchedFile)"/>), its first line read for what runs it once, however many are asked.</param>
    /// <param name="file">The file, absolute.</param>
    /// <param name="said">What says the character set the graph read it in; null where that is none.</param>
    /// <param name="asked">Each deleted site's question of it.</param>
    /// <param name="names">The search of each test's name a check seeks, where the file is asked whether it writes any; null where it is not.</param>
    /// <param name="sought">The names it is asked whether it writes: those not yet found.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    private static async Task<(IReadOnlyList<(string Symbol, ClassClosureDeclares Answer)> Answers, IReadOnlyList<string> Writes, string? Unread)> SiteTextAsync(
        Agents.Runtime.AgentValueReach reach,
        string path,
        string file,
        Func<CharacterSet?>? said,
        IReadOnlyList<SiteSearch> asked,
        WrittenNames? names,
        IReadOnlySet<string> sought,
        CancellationToken cancellationToken)
    {
        (IReadOnlyList<(string, ClassClosureDeclares)>, IReadOnlyList<string>, string?) Unread(string unread)
            => ([.. asked.Select(search => (search.Symbol, ClassClosureDeclares.NotTold($"{search.Why}, and its text was not read: {unread}")))], [], unread);

        // A file no longer there writes no name: none is untold for it.
        (IReadOnlyList<(string, ClassClosureDeclares)>, IReadOnlyList<string>, string?) Gone()
        {
            var (gone, _, _) = Unread("it is no longer there");
            return (gone, [], null);
        }

        var looked = reach.Standing(file);

        if (looked.Denied is { } denied)
        {
            return Unread(denied.Reason);
        }

        if (looked.Length is not { } length)
        {
            return Gone();
        }

        try
        {
            using var decoded = await CodeFileText.DecodeAsync(() => reach.OpenRead(file), file, length, cancellationToken, said).ConfigureAwait(false);

            if (!decoded.IsRead)
            {
                // A name its bytes hold is written there; one they do not may be written as those bytes are read and UTF-8 is not.
                var (answers, _, why) = Unread(decoded.Why);
                return (answers, names is null ? [] : await names.InBytesAsync(() => reach.OpenRead(file), sought, cancellationToken).ConfigureAwait(false), why);
            }

            // How the file is searched, its first line read for it among that, is told once for every question.
            var searched = new SearchedFile(path, decoded.Text);
            var holding = GraphSitesSearch.HeldIn(decoded.Text, [.. asked.Select(search => search.Searched.OfFile(searched))]);

            return (
                [
                    .. asked.Select((search, at) => (search.Symbol, holding[at] is { } held
                        ? ClassClosureDeclares.NotTold($"{search.Why}, and its text holds '{ReportText.Printable(held)}'")
                        : ClassClosureDeclares.No)),
                ],
                names?.InText(decoded.Text, sought) ?? [],
                null);
        }
        catch (Agents.Runtime.AgentReadRefusedException refused)
        {
            // Opened, it stands where an agent's own read is refused: nothing of it was read, and no name is taken from it.
            return Unread(refused.Denied.Reason);
        }
        catch (FileNotFoundException)
        {
            // Gone since it was looked at, as the look made again at the open said (AgentValueReach.OpenRead).
            return Gone();
        }
        catch (CodeTextChangedException)
        {
            // A block read again that no longer decodes as the reading through found it, or a file not there as it was opened that
            // stands there now: nothing is made of what was read.
            return Unread(CodeFileDecoding.ChangedWhileRead.Why!);
        }
    }

    /// <summary>What a judgement reads once of a file a site was deleted from.</summary>
    /// <param name="Declared">What the view says the file declares; null where the run has no view, or it does not hold the file.</param>
    /// <param name="Untold">Why the view does not answer what the file declares; null where it answers, or there is none.</param>
    /// <param name="Why">The same in words, a run with no view among them; null where the view answers.</param>
    /// <param name="Looked">What the one look at the file its names are answered by found (<see cref="Agents.Runtime.AgentValueReach.Standing"/>), made where the first is asked; null where its agent has no worktree.</param>
    private sealed record DeletedSiteFile(CodebaseGraphQueries.FileDeclarations? Declared, GraphTextScope? Untold, string? Why, Lazy<Agents.Runtime.AgentValueStanding?> Looked);

    /// <summary>
    /// The read of the graph's view of <paramref name="agent"/>'s tree the judgement reads, its taker's to let go - or none,
    /// where the run has no such view. Where the view no longer holds the extract of one of <paramref name="deleted"/> - one
    /// found not to read, which the read took out of the graph (<see cref="CodebaseGraphQueries.Unheld"/>) - it is synced
    /// whole once more, which makes the extract again, and read again: once, whatever that sync leaves. One that failed is
    /// answered with why, for the judgement to say of each file it leaves untold.
    /// </summary>
    private async Task<(CodebaseGraphRead? View, string? Unsynced)> ViewAsync(
        FlowStepRun run,
        FlowRunPlace place,
        HarnessContext context,
        string agent,
        AgentRecord? worksOn,
        IReadOnlyList<string> deleted,
        CancellationToken cancellationToken)
    {
        var layout = OrchestratorLayout.Of(context.Layout, place.Run);
        var view = await graphs.ReadOnlyAsync(layout, agent, GraphAgentsWork.OfTheRun(context, agent), cancellationToken).ConfigureAwait(false);
        var unread = view;

        try
        {
            var queries = view is null || deleted.Count == 0 ? null : new CodebaseGraphQueries(view);

            if (queries is null || !deleted.Any(path => queries.DeclarationsUntold(queries.HeldPath(path, platform.PathComparison) ?? path) is { Reason: GraphTextReason.Unextracted }))
            {
                unread = null;
                return (view, null);
            }
        }
        finally
        {
            unread?.Dispose();
        }

        string? unsynced = null;

        try
        {
            var tree = worksOn is null ? null : FlowGraphSyncs.WorktreeOf(fileSystem, agent, worksOn, context.Layout, run.Step);
            await graphs.SyncAsync(FlowGraphSyncs.RequestOf(context, place, $"{run.Spelling}:again", tree), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.Unplaced(ex))
        {
            unsynced = HarnessException.CauseOf(ex).TrimEnd().TrimEnd('.');
        }

        return (await graphs.ReadOnlyAsync(layout, agent, GraphAgentsWork.OfTheRun(context, agent), cancellationToken).ConfigureAwait(false), unsynced);
    }

    /// <summary>
    /// The fold's own dry weighing of the agent's worktree (<see cref="FlowWeighing"/>): what it plans, or - where it could
    /// not be weighed - the step's failure, with the weighing's own code and words. The check never reads a weighing it
    /// could not make as one that changes nothing: every site that reads its home would pass unchecked.
    /// </summary>
    private async Task<(AgentPlanned? Planned, FlowStepResult? Failed)> WeighedAsync(FlowRunPlace place, string agent, CancellationToken cancellationToken)
    {
        var (planned, unweighed) = await FlowWeighing.OfAsync(agents, place, agent, cancellationToken).ConfigureAwait(false);

        return unweighed is null
            ? (planned, null)
            : (null, FlowStepResult.Failed(unweighed, $"the paths agent '{agent}' changed could not be weighed: {unweighed.Message}"));
    }

    /// <summary>
    /// Each home's touches since the base: every commit the range holds counted, and the item's own commits - those that
    /// took a fold the run's ledger attributes to a step known to be of this item, whichever instance carried it then
    /// (<see cref="FlowItems.KnownItemOf"/>) - left out of the count by others. One that may be another item's is counted.
    /// </summary>
    private async Task<(IReadOnlyDictionary<string, int> ByOthers, IReadOnlyDictionary<string, int> All)> TouchesAsync(
        FlowRunPlace place,
        OrchestratorLayout layout,
        OrchestrationStore store,
        FlowStepRun run,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken)
    {
        if (paths.Count == 0 || string.IsNullOrWhiteSpace(run.Step.Base))
        {
            return (new Dictionary<string, int>(), new Dictionary<string, int>());
        }

        var touches = await gitClient.CountTouchesAsync(place.Repository, run.Step.Base.Trim(), "HEAD", paths, platform.PathComparison, cancellationToken).ConfigureAwait(false);
        var own = FoldLedger.CommitsOf(store.ReadFolds(layout), run.Items, run.Instance, known: true).ToHashSet(StringComparer.Ordinal);
        var byOthers = new Dictionary<string, int>(StringComparer.Ordinal);
        var all = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var touch in touches)
        {
            all[touch.Path] = all.TryGetValue(touch.Path, out var counted) ? counted + 1 : 1;

            if (!own.Contains(touch.Commit))
            {
                byOthers[touch.Path] = byOthers.TryGetValue(touch.Path, out var others) ? others + 1 : 1;
            }
        }

        return (byOthers, all);
    }
}

/// <summary>
/// Runs a <c>ci-read</c> step: the legs <c>check-ci-legs</c> reads, of the step's <c>branch</c> - the one checked out in
/// the main checkout where it names none - and its newest <c>limit</c> runs, answering
/// <c>{passed, branch, matrixRan, legs, red}</c>, each leg as <c>check-ci-legs --json</c> gives it.
/// </summary>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="legs">Reads CI's legs.</param>
public sealed class CiReadStepRunner(IHarnessContextLoader contextLoader, IHostPlatform platform, ICiLegsService legs) : IFlowStepTypeRunner
{
    /// <inheritdoc/>
    public string Type => "ci-read";

    /// <inheritdoc/>
    public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        var (place, _) = await FlowStepRunners.PlaceOf(run, contextLoader, platform, cancellationToken).ConfigureAwait(false);
        var tree = place.Repository;

        // Each read of the forge is given the step's time limit where it says one, else gh's own; a read past it ends the
        // attempt incomplete, which runs it again.
        var report = await legs.CheckAsync(
            tree,
            new CiLegsRequest(run.Step.Branch, run.Step.Limit ?? CiLegsRequest.DefaultLimit, []) { ReadTimeLimit = WorkflowStepTypes.CommandLimitOf(run.Step) },
            cancellationToken).ConfigureAwait(false);
        var passed = report.Passed;

        return CheckResults.Checked(
            passed,
            report.MatrixNeverRan ? CiExit.MatrixDidNotRun : report.Red.Count > 0 ? CiExit.LegRed : HarnessExit.Incomplete,
            CiLegsReports.Render(report, json: false).Message,
            new JsonObject
            {
                ["passed"] = passed,
                ["branch"] = report.Branch,
                ["matrixRan"] = !report.MatrixNeverRan,
                ["legs"] = new JsonArray([.. report.Legs.Select(leg => (JsonNode)CiLegsReports.LegDocument(leg))]),
                ["red"] = new JsonArray([.. report.Red.Select(leg => (JsonNode)CiLegsReports.LegDocument(leg))]),
            });
    }
}

/// <summary>
/// Runs a <c>ci-wait</c> step: waits for the checks the forge runs on its <c>commit</c> - the one the run last pushed
/// where it names none - and says how each ended, as <see cref="ICiChecksService"/> reads them. None appearing,
/// some still running at its time, or one ended neither green nor red, asks; a red one is answered with where it failed,
/// and of a job its whole log kept in the step's directory, given by reference (<c>red[].log</c>) with how many lines it
/// holds and the page of it where the job failed first (<c>red[].failing</c>), both masked.
/// </summary>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="fileSystem">Keeps each red job's log in the step's directory.</param>
/// <param name="values">Reads the repository's runner secrets, which the logs are masked by.</param>
/// <param name="checks">Waits for the checks.</param>
public sealed class CiWaitStepRunner(
    IHarnessContextLoader contextLoader,
    IHostPlatform platform,
    IFileSystem fileSystem,
    ActionValuesReader values,
    ICiChecksService checks) : IFlowStepTypeRunner
{
    /// <inheritdoc/>
    public string Type => "ci-wait";

    /// <summary>
    /// What GitHub Actions writes ahead of a line of a job's log it marks an error - an error annotation, and the line the
    /// failing step ends on (<c>Process completed with exit code N.</c>): the log's last such line is where the job failed.
    /// </summary>
    internal const string ErrorMark = "##[error]";

    /// <summary>
    /// The characters the page of a red job's log its output gives holds: a page of a tool's answer to a model, the one
    /// room an agent reads a page in (<see cref="PageRoom.ModelAnswer"/>).
    /// </summary>
    internal static int LogPage { get; } = PageRoom.For(PageRoom.ModelAnswer, []);

    /// <inheritdoc/>
    public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        var (place, context) = await FlowStepRunners.PlaceOf(run, contextLoader, platform, cancellationToken).ConfigureAwait(false);
        var tree = place.Repository;

        var commit = run.Step.Commit
            ?? (run.Read is { } read && read.TryGetValue("commit", out var pushed) ? pushed.ToNode()?.GetValue<string>() : null);

        if (commit is null)
        {
            return FlowStepResult.Ended(passed: false, HarnessExit.Refused, $"'{run.Spelling}' names no commit, and the run has pushed none whose checks it could wait for. Nothing was read.");
        }

        // What it found is taken as it stands, where a person accepted it - no check, checks still running, one unsettled:
        // the checks are read once more, waiting for none, and the step is done with what they are now, its passed true
        // only where they are green; a red one is red all the same.
        var accepted = run.Answers.Count > 0 && run.Answers[^1].Answer == "accept";
        // Each read of the forge is given the step's time limit where it says one, else gh's own: one past it is read
        // again for as long as its failure can change, until the wait is spent; and a read never outlasts the attempt,
        // whose limit ends one in flight with it.
        var step = run.Step;
        var request = new CiChecksRequest(commit, Type)
        {
            ReadTimeLimit = WorkflowStepTypes.CommandLimitOf(step),
            Once = accepted,
            Appear = TimeSpan.FromSeconds(step.AppearSeconds ?? CiChecksRequest.DefaultAppearSeconds),
            Wait = TimeSpan.FromMinutes(step.WaitMinutes ?? CiChecksRequest.DefaultWaitMinutes),
            Poll = TimeSpan.FromSeconds(step.PollSeconds ?? CiChecksRequest.DefaultPollSeconds),
            Ignore = step.Ignore,
        };
        var reading = await checks.WaitAsync(tree, request, cancellationToken).ConfigureAwait(false);

        if (accepted && reading.Found != CiChecksFound.Red)
        {
            return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output(reading.Found == CiChecksFound.Green, reading, []));
        }

        switch (reading.Found)
        {
            case CiChecksFound.None:
                return FlowStepResult.Found("none", $"no check appeared on {commit} within {Seconds(request.NoneAfter)}");
            case CiChecksFound.Pending:
                return FlowStepResult.Found("pending", $"{Named(reading.Pending)} still running on {commit} after {Seconds(request.Wait)}");
            case CiChecksFound.Unsettled:
                return FlowStepResult.Found("unsettled", $"{Named(reading.Unsettled)} on {commit} ended neither green nor red");
            case CiChecksFound.Green:
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output(passed: true, reading, []));
        }

        var mask = await values.ReadAsync(context.Layout.RunnerEnvDirectory, context.Layout.RunnerSecretsDirectory, cancellationToken).ConfigureAwait(false);
        var directory = OrchestratorLayout.Of(context.Layout, place.Run).InstanceDirectory(fileSystem, run.Instance, run.WorksIn);
        var logs = Path.Combine(directory, OrchestratorLayout.StepLogsDirectoryName);
        var red = new JsonArray();
        var digests = new List<ResultDigest?>();

        // The logs and the digests of this attempt's red checks alone: an attempt before it kept its own, of checks that may be
        // green now.
        fileSystem.DeleteDirectory(logs);

        foreach (var check in reading.Red)
        {
            // Its log kept and the check digested, by the owner a person's reading of CI has them by; beside the digest only the raw
            // lines it does not say, every line once - or the whole log alone, each line numbered as its pages number it, where
            // that costs less.
            var (kept, masked, digest) = CiRedKept.Of(fileSystem, logs, check, mask.Redact, context.Config.Results.Matchers, cancellationToken);
            long? lines = null;
            IReadOnlyList<string> failing = [];
            digests.Add(digest);

            if (kept is not null)
            {
                // The log is given by reference, kept whole: its pages laid in one pass over the kept file, and the page
                // where the job failed given first, each line by its number, so every other line is read from the log by
                // its own - never its last lines alone, which a job's clean-up after its failing step fills.
                var pages = await TextPages.LayAsync(
                    fileSystem,
                    kept,
                    PageKey.Of(Type, new JsonObject { ["log"] = kept }),
                    $"the log of {check.Check.Name}",
                    LogPage,
                    numbered: true,
                    cancellationToken).ConfigureAwait(false);
                lines = pages.Lines;
                failing = [.. (await FailingPageAsync(pages, masked!.Contains(ErrorMark, StringComparison.Ordinal), cancellationToken).ConfigureAwait(false)).Entries.Select(entry => entry.Text)];
            }

            var handed = Handed(kept is null ? null : WholeLog.OfText(masked!, TextPages.Numbered));

            HandedToAModel Handed(WholeLog? log) => ResultDigest.Handed(digest, failing, line => CiLog.TextOf(TextPages.Unnumbered(line)), log);

            var entry = new JsonObject
            {
                ["name"] = check.Check.Name,
                ["job"] = check.Job,
                ["workflow"] = check.Workflow,
                ["step"] = check.Step,
                ["leg"] = check.Leg,
                ["overran"] = check.Overran,
                ["url"] = check.Check.Url,
                [LegRedEntry.CheckLines] = new JsonArray([.. handed.Lines.Select(line => (JsonNode?)line)]),
                ["log"] = kept,
                ["lines"] = lines,
                ["digest"] = handed.Digest,
                ["conclusion"] = check.Check.Conclusion,
                ["description"] = check.Check.Description,
                ["unread"] = check.Unread,
            };

            // Beside a root, the id its items are read by, as a red leg's entry carries one. This step keeps no ledger, so what a
            // conversation handed the entry is told of it is kept here by that id: the digest whole, and, of a check whose log is
            // kept, what the entry hands one whose policy keeps it from that log.
            var id = LegRedEntry.IdOf(entry, run.Instance)!;
            var beside = LegRedEntry.KeptBeside(directory, id);

            if (digest is not null || kept is not null)
            {
                fileSystem.CreateDirectory(logs);
            }

            if (digest is not null)
            {
                DigestKept.Keep(fileSystem, beside, digest);
            }

            if (kept is not null)
            {
                LegRedEntry.KeepLogless(fileSystem, beside, Handed(log: null));
            }

            if (handed.Digest is not null)
            {
                LegRedEntry.Read(entry, id);
            }

            red.Add(entry);
        }

        return CheckResults.Checked(
            passed: false,
            CiExit.LegRed,
            $"{Named(reading.Red.Select(check => check.Check).ToList())} red on {commit}",
            Output(passed: false, reading, red)) with { RedDigests = digests };
    }

    /// <summary>
    /// The page of a red job's log where the job failed: the one holding its last line marked an error
    /// (<see cref="ErrorMark"/>), looked for from the last page back - each page read alone, by seeking to it - where the
    /// log holds one; else its last page, where a job that fails stops.
    /// </summary>
    /// <param name="pages">The log's pages, laid on its kept file.</param>
    /// <param name="marked">Whether the log holds a line marked an error.</param>
    /// <param name="cancellationToken">Stops the reads.</param>
    private async Task<PageAnswer<TextEntry>> FailingPageAsync(TextPagesKept pages, bool marked, CancellationToken cancellationToken)
    {
        var last = await TextPages.PageAsync(fileSystem, pages, pages.Marks.Count, numbered: true, note: null, cancellationToken).ConfigureAwait(false);

        for (var page = pages.Marks.Count; marked && page >= 1; page--)
        {
            var read = page == pages.Marks.Count
                ? last
                : await TextPages.PageAsync(fileSystem, pages, page, numbered: true, note: null, cancellationToken).ConfigureAwait(false);

            if (read.Entries.Any(entry => entry.Text.Contains(ErrorMark, StringComparison.Ordinal)))
            {
                return read;
            }
        }

        return last;
    }

    /// <summary>The step's output: whether its checks passed, the commit, each check, the red ones, and those still pending or unsettled.</summary>
    private static JsonObject Output(bool passed, CiChecksReading reading, JsonArray red)
        => new()
        {
            ["passed"] = passed,
            ["commit"] = reading.Commit,
            ["checks"] = new JsonArray([.. reading.Checks.Select(check => (JsonNode)new JsonObject
            {
                ["name"] = check.Name,
                ["state"] = CiConclusions.Said(check.State),
                ["conclusion"] = check.Conclusion,
                ["url"] = check.Url,
            })]),
            ["red"] = red,
            ["pending"] = new JsonArray([.. reading.Pending.Select(check => (JsonNode?)check.Name)]),
            ["unsettled"] = new JsonArray([.. reading.Unsettled.Select(check => (JsonNode?)check.Name)]),
        };

    /// <summary>Checks named in a line: their count, then each name.</summary>
    private static string Named(IReadOnlyList<CiCheck> checks)
        => $"{ReportText.Counted(checks.Count, "check")} ({string.Join(", ", checks.Select(check => check.Name))})";

    private static string Seconds(TimeSpan span) => $"{span.TotalSeconds.ToString("0", CultureInfo.InvariantCulture)} s";
}
