using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// One unfinished run at a time: the repository's one section holds the scan for unfinished runs, the r&lt;N&gt;
/// allocation and the run record's creation (a name that is taken refused, naming its record and the way on with that
/// one), with the run's first status written there; the test is made again at the start of every session, leaving out
/// the run itself; and the path budget at a run's start counts each copy and worker its work keeps inside its trees.
/// </summary>
public sealed class FlowSessionsTests
{
    private static WorkflowDefinition Parse(string text)
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", text);

    internal static WorkflowDefinition Definition()
        => Parse("""
            name: flow
            steps:
              - name: one
                type: orient
              - name: two
                type: orient
                dependsOn: [one]
            """);

    /// <summary>
    /// The owner a claim answers as its owner file holds it - its start to the whole second, as every record writes a time
    /// (<see cref="FlowTimeConverter"/>) - so a row holds what the claim answers to what it wrote.
    /// </summary>
    private static RunOwner AsWritten(RunOwner owner)
        => owner with { StartedAt = DateTimeOffset.ParseExact(FlowTimeConverter.Written(owner.StartedAt), FlowTimeConverter.Form, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal) };

    /// <summary>The run's owner, released as the session that made the run releases it at its end.</summary>
    private static void Released(HarnessFactory harness, OrchestratorLayout run)
        => new FlowRunOwner(harness.OrchestrationStore, harness.Identity).Release(run);

    /// <summary>
    /// The ground a start in <paramref name="layout"/> decides its file inputs on, as the one builder of an agent's ground
    /// builds it under a configuration that restricts nothing, on a machine whose Claude Code directories and credential
    /// places <paramref name="hidden"/> names - none unless a test says.
    /// </summary>
    internal static DssHarness.Core.Agents.Policy.AgentPolicyGround InputGround(
        HarnessLayout layout,
        HarnessConfig? config = null,
        DssHarness.Core.Agents.Isolation.HiddenGround? hidden = null)
        => DssHarness.Core.Agents.Policy.AgentStepGround.OfFileInputs(config ?? new HarnessConfig(), layout.MainCheckoutRoot, hidden ?? DssHarness.Core.Agents.Isolation.HiddenGround.None);

    /// <summary>
    /// A run starts with one more than the highest r&lt;N&gt;, its record written, its first status - every step of the
    /// definition NotStarted, the run Running - its owner: this process, claimed before the section is left - and its
    /// temp, artifacts and inputs directories, which hold its launches' temporary directories, its artifacts and the copies
    /// of the files its own file inputs named for its life.
    /// </summary>
    [Fact]
    public async Task ARunStartsWithTheNextName_ItsRecordItsFirstStatusAndItsOwner()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);

        var (run, context) = await sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), cancellationToken: Token);

        Assert.Equal("r1", run.Name);
        Assert.Equal("r1", context.Run);
        Assert.Equal(Environment.ProcessId, harness.OrchestrationStore.ReadOwner(run)!.ProcessId);
        Assert.True(harness.FileSystem.DirectoryExists(run.TempDirectory), $"{run.TempDirectory} is where the run's launches keep their temporary directories");
        Assert.True(harness.FileSystem.DirectoryExists(run.ArtifactsDirectory), $"{run.ArtifactsDirectory} is where the run keeps its artifacts");
        Assert.True(harness.FileSystem.DirectoryExists(run.InputsDirectory), $"{run.InputsDirectory} is where the run keeps its file inputs' copies");

        var record = harness.OrchestrationStore.ReadOrchestrator(run);

        Assert.NotNull(record);
        Assert.Equal("flow-engine", record.Model);
        Assert.Equal(2, record.Parallel);

        var status = harness.OrchestrationStore.ReadWorkflowStatus(run);
        var plan = harness.OrchestrationStore.ReadWorkflowPlan(run);

        Assert.NotNull(status);
        Assert.NotNull(plan);
        Assert.Equal("Running", status.Status);
        Assert.Equal(["one", "two"], plan.Steps.Select(step => step.Name));
        Assert.All(plan.Steps, step => Assert.Equal(("NotStarted", new WorkflowInstances()), (step.Status, step.Instances)));

        // The next run takes one more than the highest name there, whatever lies between.
        Released(harness, run);
        Directory.CreateDirectory(Path.Combine(layout.OrchestratorsDirectory, "r7"));
        Directory.Delete(run.Directory, recursive: true);

        Assert.Equal("r8", (await sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), cancellationToken: Token)).Run.Name);
    }

    /// <summary>A <c>--run</c> name that is taken is refused, naming its record and the way on with that one, by the one sentence create-orchestrator says it with.</summary>
    [Fact]
    public async Task ARunNameThatIsTakenIsRefused_NamingItsRecordAndTheWayOn()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);

        var (mine, _) = await sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "mine", cancellationToken: Token);
        Released(harness, mine);

        var raised = await Assert.ThrowsAsync<HarnessException>(() => sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "mine", cancellationToken: Token));

        Assert.Equal(HarnessExit.Refused, raised.ExitCode);
        Assert.Equal(OrchestrationReports.RunExists(mine), raised.Message);
        Assert.Equal($"run 'mine' exists - '{mine.RecordFile}' is its record; --run names a new run, and resume-orchestrator mine goes on with that one. Nothing was changed.", raised.Message);
    }

    /// <summary>
    /// A <c>--run</c> name whose run is being deleted - the mark of its deletion begun beside its record (agent.json.deleting), as delete-orchestrator
    /// puts it down - is refused (13) as being deleted, in the words of the one owner of a run gone, never as a run that exists
    /// with a resume that is refused in turn; nothing written. Red where the start's look at its name
    /// (FlowSessions.New) does not ask the one owner of a name a run holds (OrchestrationStore.NameTaken), or where that owner
    /// does not ask OrchestrationStore.Gone first.
    /// </summary>
    [Fact]
    public async Task ARunNameWhoseRunIsBeingDeleted_IsRefusedAsBeingDeleted_NothingWritten()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);

        var (mine, _) = await sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "mine", cancellationToken: Token);
        Released(harness, mine);
        harness.OrchestrationStore.MarkDeleting(mine, harness.OrchestrationStore.ReadOrchestrator(mine)!, deleteEvidence: false);
        var before = Files(layout.OrchestratorsDirectory);

        var raised = await Assert.ThrowsAsync<HarnessException>(() => sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "mine", cancellationToken: Token));

        Assert.Equal(
            (HarnessExit.Refused, $"Orchestrator 'mine' is being deleted: its deletion began and removes its record, then the mark beside it ({OrchestratorLayout.DeletionMarkFileName}), last, so 'dssharness delete-orchestrator mine' run again finishes a deletion that stopped part way. Nothing was changed."),
            (raised.ExitCode, raised.Message));
        Assert.Equal($"{OrchestrationReports.BeingDeleted("mine")} Nothing was changed.", raised.Message);
        Assert.Equal(before, Files(layout.OrchestratorsDirectory));

        static string[] Files(string directory)
            => [.. Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(file => $"{file}: {File.ReadAllText(file)}")];
    }

    /// <summary>
    /// A <c>--run</c> name whose record does not read beside the mark of a deletion begun is refused in the record's own failure
    /// (13), naming the mark and the way on - never as being deleted, whose way on the deletion refuses in turn, nor as a run
    /// that exists; nothing written. Red where the start's look at its name reads such a record past the mark
    /// (OrchestrationStore.NameTaken through OrchestrationStore.Gone's catch of the record's read).
    /// </summary>
    [Fact]
    public async Task ARunNameWhoseRecordDoesNotReadBesideAMark_IsRefusedInTheRecordsOwnFailure_NothingWritten()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);

        var (mine, _) = await sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "mine", cancellationToken: Token);
        Released(harness, mine);
        harness.OrchestrationStore.MarkDeleting(mine, harness.OrchestrationStore.ReadOrchestrator(mine)!, deleteEvidence: false);
        var record = File.ReadAllText(mine.RecordFile);
        File.WriteAllText(mine.RecordFile, record.Replace("\"kind\": \"orchestrator\"", "\"kind\": \"other\"", StringComparison.Ordinal));
        var before = Files(layout.OrchestratorsDirectory);

        var raised = await Assert.ThrowsAsync<HarnessException>(() => sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "mine", cancellationToken: Token));

        Assert.Equal(
            (HarnessExit.Refused, OrchestratorServiceTests.BesideTheMark(mine, $"'{mine.RecordFile}' is {OrchestrationStore.OrchestratorRecordKind}, and does not read as one: its kind is 'other', not 'orchestrator'.", asOne: true)),
            (raised.ExitCode, raised.Message));
        Assert.Equal(before, Files(layout.OrchestratorsDirectory));

        static string[] Files(string directory)
            => [.. Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(file => $"{file}: {File.ReadAllText(file)}")];
    }

    /// <summary>
    /// A <c>--run</c> name whose folder holds nothing but the mark an old run's deletion left - one that does not read, as an
    /// earlier build or a hand may leave it - is taken over, the mark removed first: the new run stands, never read as being
    /// deleted, and its folder holds no other run's mark. Red where the start does not remove it
    /// (FlowSessions.CreateAsync through OrchestrationStore.RemoveLeftMark).
    /// </summary>
    [Fact]
    public async Task ARunNameWhoseFolderHoldsOnlyAnOldMark_IsTakenOver_TheMarkRemovedFirst()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);
        var left = OrchestratorLayout.Of(layout, "left");

        Directory.CreateDirectory(left.Directory);
        File.WriteAllText(left.DeletionMarkFile, "not a mark\n");

        var (run, _) = await sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "left", cancellationToken: Token);
        Released(harness, run);

        Assert.Equal("left", run.Name);
        Assert.False(File.Exists(left.DeletionMarkFile));
        Assert.Null(harness.OrchestrationStore.Gone(run));
    }

    /// <summary>
    /// A <c>--run</c> name whose record this process may not look at is refused as the store's failure to read it (16), naming
    /// the record, never raised as the system's bare failure; nothing is made. Red where the look at the name's record is made
    /// past the store (OrchestrationStore.NameTaken through the file system's own KindOf).
    /// </summary>
    [Fact]
    public async Task ARunNameWhoseRecordCannotBeLookedAt_IsTheStoresFailure_NamingTheRecord()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var run = OrchestratorLayout.Of(layout, "hidden");
        var files = new UnlookedRecord(harness.FileSystem, run.RecordFile);
        var sessions = new FlowSessions(new OrchestrationStore(files, harness.Output), files, harness.Identity, harness.GitClient, harness.Platform);

        var raised = await Assert.ThrowsAsync<HarnessException>(() => sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "hidden", cancellationToken: Token));

        Assert.Equal(
            (HarnessExit.FileFailed, $"'{run.RecordFile}', {OrchestrationStore.OrchestratorRecordKind}, could not be read: {UnlookedRecord.Why} Nothing was changed."),
            (raised.ExitCode, raised.Message));
        Assert.False(Directory.Exists(run.Directory));
    }

    /// <summary>A file system on which this process may not look at one record.</summary>
    private sealed class UnlookedRecord(IFileSystem inner, string record) : PassThroughFileSystem(inner)
    {
        /// <summary>What the look raises.</summary>
        public const string Why = "Access to the path is denied.";

        public override PathKind KindOf(string path)
            => string.Equals(path, record, StringComparison.Ordinal) ? throw new UnauthorizedAccessException(Why) : base.KindOf(path);
    }

    /// <summary>A <c>--run</c> name whose directory is there holding no run's record is refused: a run is never made over what something else left there.</summary>
    [Fact]
    public async Task ARunNameWhoseDirectoryHoldsNoRecordIsRefused()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);
        var left = OrchestratorLayout.Of(layout, "left");

        Directory.CreateDirectory(left.Directory);
        File.WriteAllText(left.DefinitionFile, "{}");

        var raised = await Assert.ThrowsAsync<HarnessException>(() => sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "left", cancellationToken: Token));

        Assert.Equal(HarnessExit.Refused, raised.ExitCode);
        Assert.Equal(
            $"'{left.Directory}' is there and holds no run's record ('{left.RecordFile}'); --run names a new run, and a run is never made over what something else left there. "
            + "Nothing was changed: remove it, or name the run otherwise.",
            raised.Message);
        Assert.Equal("{}", File.ReadAllText(left.DefinitionFile));
    }

    /// <summary>
    /// A start whose run's places meet a place the walk could not see past - bare, or carried by a refusal - refuses the start
    /// in the place's own words, the place carried on, and takes back what it had made, as any failure making them does: never
    /// a refusal that drops the place, nor one that leaves a directory holding no run's record behind.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStartWhosePlacesMeetAPlace_IsRefusedInThePlacesWords_ThePlaceCarried_WhatItMadeTakenBack(bool carried)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var run = OrchestratorLayout.Of(layout, "r1");
        var untold = new DssHarness.Core.FileSystem.UntoldPathException(run.InputsDirectory, run.Directory, UntoldPast.Why);
        Exception met = carried ? KnownCauses.Refusal(untold) : untold;
        var files = new MakingMeets(harness.FileSystem, run.InputsDirectory, met);
        var sessions = new FlowSessions(new OrchestrationStore(files, harness.Output), files, harness.Identity, harness.GitClient, harness.Platform);

        var raised = await Assert.ThrowsAsync<HarnessException>(() => sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), cancellationToken: Token));

        Assert.Equal(
            (HarnessExit.Refused, $"{KnownCauses.Refusal(untold).Message.TrimEnd('.')}; what the start had made of run 'r1' was removed. No run was started."),
            (raised.ExitCode, raised.Message));
        Assert.Same(untold, raised.Untold);
        Assert.False(Directory.Exists(run.Directory), $"{run.Directory} holds no run's record, and a later start of r1 would be refused over it");
    }

    /// <summary>A file system whose making of one directory meets what a test gives - a place, a refusal carrying one.</summary>
    private sealed class MakingMeets(DssHarness.Core.FileSystem.IFileSystem inner, string directory, Exception met) : PassThroughFileSystem(inner)
    {
        public override void CreateDirectory(string path)
        {
            if (string.Equals(path, directory, StringComparison.Ordinal))
            {
                throw met;
            }

            base.CreateDirectory(path);
        }
    }

    /// <summary>A start that its refusal check refuses - its path budget - writes nothing: the name is chosen, and nothing of a run is made by it.</summary>
    [Fact]
    public async Task AStartItsCheckRefuses_WritesNothing()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);

        var raised = await Assert.ThrowsAsync<HarnessException>(() => sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), refusal: name => $"run '{name}' is too deep", cancellationToken: Token));

        Assert.Equal("run 'r1' is too deep", raised.Message);
        Assert.False(Directory.Exists(OrchestratorLayout.Of(layout, "r1").Directory));
        Assert.False(File.Exists(OrchestratorLayout.Of(layout, "r1").OwnerFile));
    }

    /// <summary>
    /// A start sweeps every run of the repository only once every refusal of it has passed - the name --run gives, taken or
    /// being deleted, the start's own check, whose the name still is - a live engine over its folder emptied by hand, or an
    /// owner that does not read - and each file input, one outside the repository among them - so a refused start ends
    /// nothing and removes no record, as its "Nothing was changed." says: the sweep is never asked. Red where the sweep
    /// comes before any of them (FlowSessions.CreateAsync).
    /// </summary>
    /// <param name="refusing">What refuses the start.</param>
    [Theory]
    [InlineData("taken")]
    [InlineData("being deleted")]
    [InlineData("its check")]
    [InlineData("a live owner over an emptied folder")]
    [InlineData("an owner that does not read")]
    [InlineData("a file input outside the repository")]
    public async Task ARefusedStart_SweepsNothing(string refusing)
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);
        var made = await sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "mine", cancellationToken: Token);
        var mine = made.Run;
        var absolute = outside.WriteFile("plan.md", "a plan outside\n");
        var swept = 0;

        if (refusing == "a live owner over an emptied folder")
        {
            // The engine that made it still holds the name: its folder emptied by hand while it works.
            Directory.Delete(mine.Directory, recursive: true);
            _ = Directory.CreateDirectory(mine.Directory);
        }
        else if (refusing == "an owner that does not read")
        {
            Directory.Delete(mine.Directory, recursive: true);
            File.WriteAllText(mine.OwnerFile, "null");
        }
        else
        {
            Released(harness, mine);
        }

        if (refusing == "being deleted")
        {
            harness.OrchestrationStore.MarkDeleting(mine, harness.OrchestrationStore.ReadOrchestrator(mine)!, deleteEvidence: false);
        }

        var files = refusing == "a file input outside the repository";
        var raised = await Assert.ThrowsAsync<HarnessException>(() => sessions.CreateAsync(
            layout,
            files ? WithFiles() : Definition(),
            () =>
            {
                swept++;
                return ChildSweep.None;
            },
            FlowService.RunCommand,
            InputGround(layout),
            wantedName: refusing is "its check" or "a file input outside the repository" ? "other" : "mine",
            inputs: files ? new Dictionary<string, string>(StringComparer.Ordinal) { ["plan"] = absolute } : null,
            refusal: refusing == "its check" ? name => $"run '{name}' is too deep" : null,
            cancellationToken: Token));

        Assert.Equal(
            (HarnessExit.Refused, refusing switch
            {
                "taken" => OrchestrationReports.RunExists(mine),
                "being deleted" => OrchestrationReports.BeingDeleted("mine") + " Nothing was changed.",
                "its check" => "run 'other' is too deep",
                "a live owner over an emptied folder" => $"run 'mine' is still owned by a live engine ({new FlowRunOwner(harness.OrchestrationStore, harness.Identity).Named(made.Owner)}), "
                    + "though its folder stands empty; wait for that engine to end, or name another run with --run. Nothing was changed. No run was started.",
                "an owner that does not read" => $"run 'mine' was not claimed: its owner '{mine.OwnerFile}' does not read, and every claim of run 'mine' is refused while it stays so - "
                    + "once the process that wrote it has ended, removing it lets run 'mine' be claimed again: "
                    + $"'{mine.OwnerFile}' is {OrchestrationStore.OwnerKind}, and does not read as one: it holds null. Nothing was changed: a record is never guessed at.",
                _ => $"input 'plan' is '{absolute}', {ReadRefused($"'{absolute}' is outside the roots of this agent: {temp.Path}")}; a file input names a file inside the repository that an agent "
                    + $"may read, by its path from the repository's root ('{layout.MainCheckoutRoot}') or an absolute one inside it, and the run keeps a copy of it from its start. No run was started.",
            }, 0),
            (raised.ExitCode, raised.Message, swept));
    }

    /// <summary>
    /// A session's claim sweeps every run of the repository only once every refusal of it has passed - a live owner, and
    /// what stop.json asks and the run's state, each read before the claim decides anything - so a refused claim ends
    /// nothing and removes no record: the sweep is never asked. Red where the sweep comes before the claim reads stop.json
    /// or the state (FlowRunOwner.Claim, Marked).
    /// </summary>
    /// <param name="refusing">What refuses the claim.</param>
    [Theory]
    [InlineData("a live owner")]
    [InlineData("a stop.json that does not read")]
    [InlineData("a state that does not read")]
    public async Task AClaimRefusedAtItsReads_SweepsNothing(string refusing)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var store = harness.OrchestrationStore;
        var sessions = new FlowSessions(store, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);
        var (run, _) = await sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), cancellationToken: Token);
        var swept = 0;

        if (refusing != "a live owner")
        {
            Released(harness, run);
            File.WriteAllText(refusing == "a stop.json that does not read" ? run.StopFile : run.FlowFile, "{ not one");
        }

        var why = refusing switch
        {
            "a stop.json that does not read" => FlowStopAsked.NotTaken(run.Name, run.StopFile, Assert.Throws<HarnessException>(() => store.ReadStopFile(run)).Message),
            "a state that does not read" => Assert.Throws<HarnessException>(() => store.ReadFlowState(run)).Message,
            _ => $"run '{run.Name}' is owned by a live engine ({new FlowRunOwner(store, harness.Identity).Named(store.ReadOwner(run)!)}); "
                + $"stop-orchestrator {run.Name} ends it, or wait for the engine to leave it. Nothing was changed.",
        };

        var raised = await Assert.ThrowsAsync<HarnessException>(() => sessions.ClaimAsync(
            layout,
            run,
            () =>
            {
                swept++;
                return ChildSweep.None;
            },
            FlowService.ResumeCommand,
            Token));

        Assert.Equal((HarnessExit.Refused, why, 0), (raised.ExitCode, raised.Message, swept));
    }

    /// <summary>
    /// A session's claim reads the run's record once - the read handed to the one owner of a run gone beside the run as its
    /// command read it (OrchestrationStore.GoneAsRead), no second read or look of its own - and holds the record to that run:
    /// one made again by its name since the command read it is refused as another, and no owner is written beside it. The
    /// claim's listings of the repository's runs, each of which looks at every run's record once, are counted apart: one
    /// before the claim's section (FlowSessions.DifferingAsync), and one inside it past the gone check
    /// (FlowSessions.RefuseAnotherUnfinished). Red where the
    /// claim reads or looks at the record a second time, or judges it against a layout read as the record just read, which
    /// agrees with it by construction (FlowSessions.ClaimAsync).
    /// </summary>
    /// <param name="madeAgain">Whether the run was made again by its name since its command read it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AClaim_ReadsTheRunsRecordOnce_HeldToTheRunItsCommandRead(bool madeAgain)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var (run, _) = await new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform)
            .CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), cancellationToken: Token);
        Released(harness, run);

        if (madeAgain)
        {
            harness.OrchestrationStore.WriteOrchestrator(run, harness.OrchestrationStore.ReadOrchestrator(run)! with { CreatedAt = run.Made!.Value.AddTicks(1) });
        }

        var counted = new OrchestratorServiceTests.CountedRecord(harness.FileSystem, run.RecordFile);
        var store = new OrchestrationStore(counted, harness.Output);
        var sessions = new FlowSessions(store, counted, harness.Identity, harness.GitClient, harness.Platform);
        _ = store.ReadOrchestrator(run);
        var once = counted.Asked;
        _ = store.Orchestrators(layout);
        var listed = counted.Asked - once;
        var before = counted.Asked;

        Assert.True(once > 0 && listed > 0, "the read of the record and a listing's look at it are counted");

        if (madeAgain)
        {
            var refused = await Assert.ThrowsAsync<HarnessException>(() => sessions.ClaimAsync(layout, run, () => ChildSweep.None, FlowService.ResumeCommand, Token));

            Assert.Equal((HarnessExit.Refused, OrchestrationReports.AnotherMade(run.Name), once + listed), (refused.ExitCode, refused.Message, counted.Asked - before));
            Assert.False(File.Exists(run.OwnerFile));
        }
        else
        {
            _ = await sessions.ClaimAsync(layout, run, () => ChildSweep.None, FlowService.ResumeCommand, Token);
            var asked = counted.Asked - before;

            Assert.Equal((once + (2 * listed), Environment.ProcessId), (asked, harness.OrchestrationStore.ReadOwner(run)!.ProcessId));
        }
    }

    /// <summary>A workflow whose run takes a plan as a file, a spec as a file it may leave empty, and a request in words.</summary>
    private static WorkflowDefinition WithFiles()
        => Parse("""
            name: flow
            inputs:
              - name: plan
                kind: file
              - name: spec
                kind: file
                default: ''
              - name: request
            steps:
              - name: one
                type: orient
            """);

    /// <summary>
    /// A run's own file input is held at the start to a file inside the repository - one nothing ever committed, in a
    /// directory that is no repository at all - and its bytes are copied into the run's inputs, under the input's name and
    /// the file's own, before the run's record is written: the context keeps the values as they were given, and what the
    /// run's steps read for the input is the copy's full path. A file input left empty copies nothing and reads empty.
    /// </summary>
    [Fact]
    public async Task ARunsFileInput_IsCopiedIntoTheRunAsItStarts_ItsValueKeptAsGiven_AndItsStepsReadTheCopy()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);
        var definition = WithFiles();
        var given = new Dictionary<string, string>(StringComparer.Ordinal) { ["plan"] = "notes/plan.md", ["request"] = "build it" };

        temp.WriteFile(Path.Combine("notes", "plan.md"), "the plan as it was given\n");

        var (run, context) = await sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), inputs: given, cancellationToken: Token);
        var copy = Path.Combine(run.Directory, HarnessLayout.OrchestratorInputsDirectoryName, "plan", "plan.md");

        Assert.Equal(Path.Combine(run.Directory, "inputs"), run.InputsDirectory);
        Assert.Equal(copy, run.InputCopy("plan", "notes/plan.md"));
        Assert.Equal([copy], Directory.GetFiles(run.InputsDirectory, "*", SearchOption.AllDirectories));
        Assert.Equal("the plan as it was given\n", File.ReadAllText(copy));
        Assert.Equal(given, context.Inputs);
        Assert.Equal(
            new Dictionary<string, string>(StringComparer.Ordinal) { ["plan"] = copy, ["spec"] = string.Empty, ["request"] = "build it" },
            FlowInputs.AsRead(definition, context.Inputs, run));
    }

    /// <summary>
    /// A run's own file input that names no file inside the repository an agent may read refuses the start, naming the
    /// input and the path and saying that no run was started, and nothing of the run is made - its directory, its record,
    /// its owner: a path that is not there, one that is a directory, an absolute one outside the repository, one that
    /// climbs out of it by '..', and one in a credential slot of the tool, which no agent of a run reads and so no copy may
    /// hand one - each refused as an agent's read of it is, in the deciders' own words.
    /// </summary>
    [Fact]
    public async Task AFileInputThatNamesNoFileInsideTheRepository_RefusesTheStart_NothingOfTheRunMade()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);
        var key = Path.Combine(temp.Path, ".harness-config", "runner", ".secrets", "key");

        temp.WriteFile(Path.Combine("notes", "kept.md"), "a file beside\n");
        temp.WriteFile(Path.Combine(".harness-config", "runner", ".secrets", "key"), "the secret\n");
        var absolute = outside.WriteFile("plan.md", "a plan outside\n");

        foreach (var (value, why) in new[]
        {
            ("notes/plan.md", $"and '{Path.Combine(temp.Path, "notes", "plan.md")}' is not there"),
            ("notes", $"and '{Path.Combine(temp.Path, "notes")}' is a directory"),
            (absolute, ReadRefused($"'{absolute}' is outside the roots of this agent: {temp.Path}")),
            ("../plan.md", ReadRefused($"'{Path.Combine(Path.GetDirectoryName(temp.Path)!, "plan.md")}' is outside the roots of this agent: {temp.Path}")),
            (".harness-config/runner/.secrets/key", ReadRefused($"'{key}' is a credential slot of this tool: no file tool of an agent reads or writes one")),
        })
        {
            await RefusedAsync(sessions, layout, value, why);
        }

        Assert.Equal("a plan outside\n", File.ReadAllText(absolute));
    }

    /// <summary>
    /// A file input whose path leads out of the repository through a link inside it - a directory on its way that is a
    /// link to a place outside, or one into a credential slot of the tool - refuses the start as an agent's read of it is
    /// refused, by where it leads, and nothing of the run is made: the link is followed to decide, never to copy what lies
    /// beyond it, for every agent of the run would read the copy.
    /// </summary>
    [Fact]
    public async Task AFileInputWhoseDirectoryOnItsWayIsALinkLeadingOut_RefusesTheStart_ByWhereItLeads()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);
        var secrets = Path.Combine(temp.Path, ".harness-config", "runner", ".secrets");

        outside.WriteFile("plan.md", "a plan outside\n");
        temp.WriteFile(Path.Combine(".harness-config", "runner", ".secrets", "key"), "the secret\n");
        Directory.CreateDirectory(temp.Combine("notes"));
        TestLinks.DirectoryLink(temp.Combine("notes", "away"), outside.Path);
        TestLinks.DirectoryLink(temp.Combine("notes", "keys"), secrets);

        await RefusedAsync(
            sessions,
            layout,
            "notes/away/plan.md",
            ReadRefused($"'{temp.Combine("notes", "away", "plan.md")}' leads to '{Path.Combine(outside.Path, "plan.md")}', outside the roots of this agent: {temp.Path}"));
        await RefusedAsync(
            sessions,
            layout,
            "notes/keys/key",
            ReadRefused($"'{Path.Combine(secrets, "key")}' is a credential slot of this tool: no file tool of an agent reads or writes one"));
    }

    /// <summary>
    /// A file input that is itself a link inside the repository to a file outside it refuses the start by where it leads,
    /// nothing of the run made - and the file it leads to is never copied, for every agent of the run would read the copy.
    /// Where this machine does not let this user make a file link the test is skipped: a directory's link on the way, which
    /// needs no privilege, is held by its own test.
    /// </summary>
    [Fact]
    public async Task AFileInputThatIsALinkLeadingOut_RefusesTheStart_ByWhereItLeads()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);
        var secret = outside.WriteFile("id_rsa", "the secret outside\n");
        var plan = temp.Combine("notes", "plan.md");

        Directory.CreateDirectory(temp.Combine("notes"));
        TestLinks.OrSkip(() => File.CreateSymbolicLink(plan, secret));

        await RefusedAsync(sessions, layout, "notes/plan.md", ReadRefused($"'{plan}' leads to '{secret}', outside the roots of this agent: {temp.Path}"));
    }

    /// <summary>
    /// A file input that reaches its file inside the repository through a link that stays inside it - a directory on its
    /// way that is a link to another of the repository's - is copied as any other, the bytes of the file it leads to; and
    /// one given by its absolute path inside the repository is copied too, its value kept as given and its copy named by the
    /// file's own name.
    /// </summary>
    [Fact]
    public async Task AFileInputThroughALinkThatStaysInside_OrGivenAbsoluteInsideTheRepository_IsCopied()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);
        var definition = WithFiles();
        var spec = temp.WriteFile(Path.Combine("docs", "spec.md"), "the spec, given whole\n");
        var given = new Dictionary<string, string>(StringComparer.Ordinal) { ["plan"] = "notes/plan.md", ["spec"] = spec };

        temp.WriteFile(Path.Combine("real", "plan.md"), "the plan, through a link\n");
        TestLinks.DirectoryLink(temp.Combine("notes"), temp.Combine("real"));

        var (run, context) = await sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), inputs: given, cancellationToken: Token);
        var plan = run.InputCopy("plan", "notes/plan.md");
        var copied = run.InputCopy("spec", spec);

        Assert.Equal(Path.Combine(run.InputsDirectory, "spec", "spec.md"), copied);
        Assert.Equal([plan, copied], Directory.GetFiles(run.InputsDirectory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal));
        Assert.Equal(["the plan, through a link\n", "the spec, given whole\n"], [File.ReadAllText(plan), File.ReadAllText(copied)]);
        Assert.Equal(given, context.Inputs);
    }

    /// <summary>
    /// A file input whose directory on its way is made a link out of the repository after its path was decided and before
    /// it is opened - swapped in between the check and the act - keeps nothing of where the link leads: the file is read
    /// through itself as it was opened, where it stands decided again before a byte passes, so the start is refused naming
    /// where the open file stood, nothing of the run is made and the file outside is left as it was.
    /// </summary>
    [Fact]
    public async Task AFileInputWhoseWayIsMadeALinkAtItsOpen_RefusesTheStart_WhereTheOpenFileStands()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var notes = temp.Combine("notes");
        var sessions = new FlowSessions(harness.OrchestrationStore, new LinkedAtOpen(harness.FileSystem, notes, outside.Path), harness.Identity, harness.GitClient, harness.Platform);
        var opened = outside.WriteFile("plan.md", "the plan outside\n");
        var plan = temp.WriteFile(Path.Combine("notes", "plan.md"), "the plan as it was decided\n");

        await RefusedAsync(
            sessions,
            layout,
            "notes/plan.md",
            ReadRefused($"'{plan}' was opened as '{opened}', where a link put on its way after it was decided leads; nothing was read: '{opened}' is where the open file stands, outside the roots of this agent: {temp.Path}"));
        Assert.Equal("the plan outside\n", File.ReadAllText(opened));
    }

    /// <summary>
    /// A file input whose copy cannot be made as the run starts - its bytes first read there, a full disk refusing the
    /// write - ends the start in the code of a file failure the harness met, never a refusal of what was asked, naming the
    /// input and why and saying no run was started, and takes back what the start had
    /// made of the run: no directory is left holding no run's record, so a start of that name made after it is made.
    /// </summary>
    [Fact]
    public async Task AFileInputWhoseCopyCannotBeMade_EndsTheStartInTheCodeOfAFileFailure_AndTakesBackWhatItMade()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var run = OrchestratorLayout.Of(layout, "r1");
        var sessions = new FlowSessions(harness.OrchestrationStore, new FullUnder(harness.FileSystem, run.InputsDirectory), harness.Identity, harness.GitClient, harness.Platform);
        var given = new Dictionary<string, string>(StringComparer.Ordinal) { ["plan"] = "notes/plan.md" };

        temp.WriteFile(Path.Combine("notes", "plan.md"), "the plan as it was given\n");

        var raised = await Assert.ThrowsAsync<HarnessException>(() => sessions.CreateAsync(layout, WithFiles(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), inputs: given, cancellationToken: Token));

        Assert.Equal(
            (HarnessExit.FileFailed, $"input 'plan' is 'notes/plan.md', and the copy the run keeps of it could not be made: {FullUnder.Said}; what the start had made of run 'r1' was removed. No run was started."),
            (raised.ExitCode, raised.Message));
        Assert.False(Directory.Exists(run.Directory), "the start left a directory of the run it did not make");
        Assert.False(File.Exists(run.OwnerFile));

        // Nothing stands in the way of the next start of that name.
        var (made, _) = await new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform)
            .CreateAsync(layout, WithFiles(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "r1", inputs: given, cancellationToken: Token);

        Assert.Equal("the plan as it was given\n", File.ReadAllText(made.InputCopy("plan", "notes/plan.md")));
    }

    /// <summary>
    /// A file input whose file, opened to be read, leads past a place the walk could not see past raises that place - never
    /// refused as a file that could not be read, an input the person named wrongly.
    /// </summary>
    [Fact]
    public void AFileInputUntoldPastAPlace_IsRaisedNamingIt_NeverAFileThatCouldNotBeRead()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var plan = temp.WriteFile(Path.Combine("notes", "plan.md"), "the plan as it was given\n");
        var untold = new UntoldOn(harness.FileSystem, nameof(DssHarness.Core.FileSystem.IFileSystem.OpenRead), plan);
        var definition = WithFiles();
        var values = FlowInputs.Resolve(definition, new Dictionary<string, string>(StringComparer.Ordinal) { ["plan"] = "notes/plan.md" });

        var raised = Assert.Throws<DssHarness.Core.FileSystem.UntoldPathException>(() => FlowInputs.OpenFiles(untold, harness.Platform, definition, values, InputGround(layout)));

        Assert.Same(Assert.Single(untold.Raised), raised);
    }

    /// <summary>
    /// A start whose file input's copy cannot be made, and whose directory then cannot be taken back, says so in its
    /// refusal - the directory it left and why, and what to do - never leaving it unsaid.
    /// </summary>
    [Fact]
    public async Task AFileInputWhoseCopyCannotBeMade_WhereWhatTheStartMadeCannotBeRemoved_SaysWhatItLeft()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var run = OrchestratorLayout.Of(layout, "r1");
        var sessions = new FlowSessions(harness.OrchestrationStore, new FullUnder(harness.FileSystem, run.InputsDirectory, removes: false), harness.Identity, harness.GitClient, harness.Platform);

        temp.WriteFile(Path.Combine("notes", "plan.md"), "the plan as it was given\n");

        var raised = await Assert.ThrowsAsync<HarnessException>(() => sessions.CreateAsync(
            layout,
            WithFiles(),
            () => ChildSweep.None,
            FlowService.RunCommand,
            InputGround(layout),
            inputs: new Dictionary<string, string>(StringComparer.Ordinal) { ["plan"] = "notes/plan.md" },
            cancellationToken: Token));

        Assert.Equal(
            (HarnessExit.FileFailed, $"input 'plan' is 'notes/plan.md', and the copy the run keeps of it could not be made: {FullUnder.Said}; what the start had made of run 'r1', '{run.Directory}', could not be removed ({FullUnder.Held}): remove it, for a run of that name is refused while it stands. No run was started."),
            (raised.ExitCode, raised.Message));
        Assert.True(Directory.Exists(run.Directory));
        Assert.Null(harness.OrchestrationStore.ReadOrchestrator(run));
    }

    /// <summary>
    /// A start stopped as a file input's copy is put in place - the start's stop ending the copy's wait on another program
    /// holding its place (StoppedWhileHeld) - takes back what the start had made of the run, as a copy that cannot be made does, and is the
    /// stop it is: where the run's directory cannot be removed the stop carries the directory it left, why, and what to do
    /// (StoppedLeavingException), never leaving it unsaid. No record and no owner are written. Red where the copy is handed
    /// no stop (FlowInputFiles.Keep), or the stop is let through with nothing taken back (FlowSessions.CreateAsync).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStartStoppedAsAFileInputsCopyWaits_TakesBackWhatItMade_TheStopSayingWhatItLeft(bool removes)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var run = OrchestratorLayout.Of(layout, "r1");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var files = new StoppedWhileHeld(new FullUnder(harness.FileSystem, under: null, removes), nameof(DssHarness.Core.FileSystem.IFileSystem.WriteAtomic), stop);
        var sessions = new FlowSessions(harness.OrchestrationStore, files, harness.Identity, harness.GitClient, harness.Platform);

        temp.WriteFile(Path.Combine("notes", "plan.md"), "the plan as it was given\n");

        var raised = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sessions.CreateAsync(
            layout,
            WithFiles(),
            () => ChildSweep.None,
            FlowService.RunCommand,
            InputGround(layout),
            inputs: new Dictionary<string, string>(StringComparer.Ordinal) { ["plan"] = "notes/plan.md" },
            cancellationToken: stop.Token));

        Assert.Equal(
            (removes ? typeof(OperationCanceledException) : typeof(StoppedLeavingException),
                removes ? null : $"what the start had made of run 'r1', '{run.Directory}', could not be removed ({FullUnder.Held}): remove it, for a run of that name is refused while it stands",
                stop.Token,
                !removes),
            (raised.GetType(), (raised as StoppedLeavingException)?.Left, raised.CancellationToken, Directory.Exists(run.Directory)));
        Assert.Equal((run.InputCopy("plan", "notes/plan.md"), true), (files.Held, files.Stopped));
        Assert.False(File.Exists(run.OwnerFile));
        Assert.Null(harness.OrchestrationStore.ReadOrchestrator(run));
    }

    /// <summary>
    /// A start whose run's places cannot all be made - its temp directory denied - takes back what it had made of the run
    /// and ends in the code of a file failure the harness met (16), saying which run's places and why, and that no run was
    /// started: no directory is left holding no run's record. Red where the start refuses it (13), a second rule of a file
    /// failure's code beside its one owner's.
    /// </summary>
    [Fact]
    public async Task AStartWhoseRunsPlacesCannotBeMade_EndsInTheCodeOfAFileFailure_AndTakesBackWhatItMade()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var run = OrchestratorLayout.Of(layout, "r1");
        var sessions = new FlowSessions(harness.OrchestrationStore, new UnmadeDirectory(harness.FileSystem, run.TempDirectory), harness.Identity, harness.GitClient, harness.Platform);

        var raised = await Assert.ThrowsAsync<HarnessException>(() => sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), cancellationToken: Token));

        Assert.Equal(
            (HarnessExit.FileFailed, $"the places of run 'r1' could not be made: {UnmadeDirectory.Said}; what the start had made of run 'r1' was removed. No run was started."),
            (raised.ExitCode, raised.Message));
        Assert.False(Directory.Exists(run.Directory), "the start left a directory of the run it did not make");
        Assert.False(File.Exists(run.OwnerFile));
    }

    /// <summary>
    /// A start that cannot write one of the run's first records - its record, its first status or its owner, a full disk or a
    /// place the walk could not see past - is refused naming the file and why, by the failure's own code, and takes back
    /// everything it had made of the run, or says what it could not: no run was started, never a claim refused of a run that
    /// stands, and the name starts a run again.
    /// </summary>
    /// <param name="record">The record that cannot be written.</param>
    /// <param name="place">Whether its write meets a place; else the disk is full.</param>
    /// <param name="removes">Whether what the start had made can be removed.</param>
    [Theory]
    [InlineData("record", false, true)]
    [InlineData("status", false, true)]
    [InlineData("plan", false, true)]
    [InlineData("owner", false, true)]
    [InlineData("owner", false, false)]
    [InlineData("record", true, true)]
    [InlineData("status", true, true)]
    [InlineData("owner", true, true)]
    [InlineData("status", true, false)]
    public async Task AStartThatCannotWriteOneOfItsRunsFirstRecords_IsRefused_AndTakesBackAllItMade(string record, bool place, bool removes)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var run = OrchestratorLayout.Of(layout, "r1");
        var file = record switch { "record" => run.RecordFile, "status" => run.WorkflowStatusFile, "plan" => run.WorkflowPlanFile, _ => run.OwnerFile };
        var untold = new DssHarness.Core.FileSystem.UntoldPathException(file, run.Directory, UntoldPast.Why);
        var files = new WritingMeets(harness.FileSystem, file, place ? untold : new IOException($"{FullUnder.Said}."), removes);
        var sessions = new FlowSessions(new OrchestrationStore(files, harness.Output), files, harness.Identity, harness.GitClient, harness.Platform);

        var raised = await Assert.ThrowsAsync<HarnessException>(() => sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "r1", cancellationToken: Token));

        var why = place ? KnownCauses.Refusal(untold).Message.TrimEnd('.') : $"the {record} of run 'r1', '{file}', could not be written: {FullUnder.Said}";
        var left = removes
            ? "what the start had made of run 'r1' was removed."
            : $"what the start had made of run 'r1', '{run.Directory}', could not be removed ({FullUnder.Held}): remove it, for a run of that name is refused while it stands.";
        Assert.Equal(
            (place ? HarnessExit.Refused : HarnessExit.FileFailed, $"{why}; {left} No run was started."),
            (raised.ExitCode, raised.Message));
        Assert.Same(place ? untold : null, raised.Untold);
        Assert.Equal((!removes, false), (Directory.Exists(run.Directory), File.Exists(run.OwnerFile)));

        if (removes)
        {
            var again = await new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform)
                .CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "r1", cancellationToken: Token);
            Assert.Equal((run.Name, run.Directory), (again.Run.Name, again.Run.Directory));
        }
    }

    /// <summary>
    /// A start refused whose take-back meets a place the walk could not see past removing what it had made keeps its own end,
    /// what is left and why said beside it: never the place raised in the end's place.
    /// </summary>
    [Fact]
    public async Task AStartRefused_WhoseTakeBackMeetsAPlace_KeepsItsOwnEnd_WhatIsLeftSaid()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var run = OrchestratorLayout.Of(layout, "r1");
        var untold = new DssHarness.Core.FileSystem.UntoldPathException(run.Directory, layout.OrchestratorsDirectory, UntoldPast.Why);
        var files = new WritingMeets(harness.FileSystem, run.RecordFile, new IOException($"{FullUnder.Said}."), removes: false, removing: untold);
        var sessions = new FlowSessions(new OrchestrationStore(files, harness.Output), files, harness.Identity, harness.GitClient, harness.Platform);

        var raised = await Assert.ThrowsAsync<HarnessException>(() => sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), cancellationToken: Token));

        Assert.Equal(
            (HarnessExit.FileFailed,
                $"the record of run 'r1', '{run.RecordFile}', could not be written: {FullUnder.Said}; what the start had made of run 'r1', '{run.Directory}', could not be removed ({KnownCauses.Refusal(untold).Message.TrimEnd('.')}): remove it, for a run of that name is refused while it stands. No run was started."),
            (raised.ExitCode, raised.Message));
    }

    /// <summary>
    /// A start refused whose take-back empties the run's folder and cannot remove it says the folder stands empty and holds
    /// no run - never that a run of that name is refused - and the next start of that name takes it over.
    /// </summary>
    [Fact]
    public async Task AStartWhoseTakeBackLeavesItsFolderEmpty_SaysItHoldsNoRun_AndTheNextStartTakesItOver()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var run = OrchestratorLayout.Of(layout, "r1");
        var files = new EmptiedNotRemoved(harness.FileSystem, run.RecordFile, run.Directory);
        var refusing = new FlowSessions(new OrchestrationStore(files, harness.Output), files, harness.Identity, harness.GitClient, harness.Platform);

        var raised = await Assert.ThrowsAsync<HarnessException>(() => refusing.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), cancellationToken: Token));

        Assert.Equal(
            (HarnessExit.FileFailed,
                $"the record of run 'r1', '{run.RecordFile}', could not be written: {FullUnder.Said}; what the start had made of run 'r1' was removed, but not its folder '{run.Directory}' ({FullUnder.Held}): it stands empty and holds no run, so a start of that name takes it over and delete-orchestrator r1 removes it. No run was started."),
            (raised.ExitCode, raised.Message));
        Assert.Empty(Directory.EnumerateFileSystemEntries(run.Directory));

        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);
        var made = await sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "r1", cancellationToken: Token);

        Assert.Equal("r1", made.Run.Name);
        Assert.True(File.Exists(run.RecordFile));
    }

    /// <summary>
    /// A start refused whose take-back cannot remove the run's folder, and whose look at whether it stands empty fails too,
    /// says what the look met in the clause of what is left - never dropped - and the folder as one to remove. Red where the
    /// look's failure is taken and left unsaid (FlowSessions.Emptied).
    /// </summary>
    [Fact]
    public async Task AStartWhoseTakeBackLeavesAFolderItCannotLookInto_SaysWhatTheLookMet()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var run = OrchestratorLayout.Of(layout, "r1");
        var files = new EmptiedNotRemoved(harness.FileSystem, run.RecordFile, run.Directory, unlooked: true);
        var refusing = new FlowSessions(new OrchestrationStore(files, harness.Output), files, harness.Identity, harness.GitClient, harness.Platform);

        var raised = await Assert.ThrowsAsync<HarnessException>(() => refusing.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), cancellationToken: Token));

        Assert.Equal(
            (HarnessExit.FileFailed,
                $"the record of run 'r1', '{run.RecordFile}', could not be written: {FullUnder.Said}; what the start had made of run 'r1', '{run.Directory}', could not be removed ({FullUnder.Held}; whether it stands empty could not be told: {EmptiedNotRemoved.Unlooked}): remove it, for a run of that name is refused while it stands. No run was started."),
            (raised.ExitCode, raised.Message));
    }

    /// <summary>
    /// A start that fails takes back what it made inside the run's own section, where the one door every command writes of a
    /// run through makes its look and its write: a line of the run's log, held between the two as the start takes back, is
    /// written before what the start made goes and goes with it. No folder of a run that never began comes back, and the
    /// name starts a run again.
    /// </summary>
    [Fact]
    public async Task AStartThatFails_AsACommandWritesALineOfItsRun_TakesTheLineBackToo_AndLeavesNoFolder()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var run = OrchestratorLayout.Of(layout, "r1");
        using var raced = new LineAtTheDoor(harness.FileSystem, new MachineWideSections(harness.FileSystem, harness.Output), run);
        var log = new OrchestrationLog(raced, TimeProvider.System, harness.Output, harness.OrchestrationStore);
        raced.Line = () => log.Append(run, "r1", FlowService.PauseCommand, CommandOutcome.Refused("Nothing was paused."), Token);
        var sessions = new FlowSessions(new OrchestrationStore(raced, harness.Output, raced), raced, harness.Identity, harness.GitClient, harness.Platform);

        var raised = await Assert.ThrowsAsync<HarnessException>(() => sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "r1", cancellationToken: Token));

        Assert.Equal(
            (HarnessExit.FileFailed, $"the owner of run 'r1', '{run.OwnerFile}', could not be written: {FullUnder.Said}; what the start had made of run 'r1' was removed. No run was started."),
            (raised.ExitCode, raised.Message));
        Assert.Equal(run.LogFile("r1"), await raced.WrittenAsync());
        Assert.Equal((false, false), (Directory.Exists(run.Directory), File.Exists(run.OwnerFile)));

        var again = await new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform)
            .CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "r1", cancellationToken: Token);
        Assert.Equal((run.Name, run.Directory), (again.Run.Name, again.Run.Directory));
    }

    /// <summary>
    /// A start that fails and cannot enter the run's own section removes nothing outside it: what it made is said left, the
    /// section's refusal the reason, beside the start's own end in its own code.
    /// </summary>
    [Fact]
    public async Task AStartThatFails_WhoseRunsSectionCannotBeEntered_SaysWhatItLeft()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var run = OrchestratorLayout.Of(layout, "r1");
        var shut = new HarnessException(HarnessExit.CommandFailed, "the lock of the run's records could not be taken.");
        using var files = new LineAtTheDoor(harness.FileSystem, new MachineWideSections(harness.FileSystem, harness.Output), run) { Shut = shut };
        var sessions = new FlowSessions(new OrchestrationStore(files, harness.Output, files), files, harness.Identity, harness.GitClient, harness.Platform);

        var raised = await Assert.ThrowsAsync<HarnessException>(() => sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "r1", cancellationToken: Token));

        Assert.Equal(
            (HarnessExit.FileFailed,
                $"the owner of run 'r1', '{run.OwnerFile}', could not be written: {FullUnder.Said}; what the start had made of run 'r1', '{run.Directory}', could not be removed "
                    + "(the lock of the run's records could not be taken): remove it, for a run of that name is refused while it stands. No run was started."),
            (raised.ExitCode, raised.Message));
        Assert.True(File.Exists(run.RecordFile));
    }

    /// <summary>
    /// The file system and the sections of a start whose owner cannot be written, the disk full. As that write fails,
    /// <see cref="Line"/> is begun on a thread of its own, this its file system, and held at the write of the run's log,
    /// past the door's look at the run's record; it goes on as the start asks for the run's own section, or, where the start
    /// removes the run's directory without it, once the directory is gone. From the failure on, the run's own section
    /// raises <see cref="Shut"/> where one is given.
    /// </summary>
    private sealed class LineAtTheDoor(DssHarness.Core.FileSystem.IFileSystem inner, IRecordSections sections, OrchestratorLayout run) : PassThroughFileSystem(inner), IRecordSections, IDisposable
    {
        private readonly TaskCompletionSource _looked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ManualResetEventSlim _goesOn = new();
        private Task<string>? _written;
        private bool _failed;

        /// <summary>Writes the line, answering the log's path; null for none.</summary>
        public Func<string>? Line { get; set; }

        /// <summary>What the run's own section raises once the owner's write failed; null while it is entered.</summary>
        public Exception? Shut { get; init; }

        /// <summary>The line written, let go on wherever it is held still: the log it was written to.</summary>
        public Task<string> WrittenAsync()
        {
            _goesOn.Set();
            return _written ?? throw new InvalidOperationException("No line was begun.");
        }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (string.Equals(path, run.OwnerFile, StringComparison.Ordinal))
            {
                if (Line is { } line)
                {
                    _written = Task.Run(line, cancellationToken);
                    _ = Task.WaitAny([_written, _looked.Task], cancellationToken);
                }

                _failed = true;
                throw new IOException($"{FullUnder.Said}.");
            }

            if (string.Equals(path, run.LogFile(run.Name), StringComparison.Ordinal))
            {
                _ = _looked.TrySetResult();
                _goesOn.Wait(cancellationToken);
            }

            base.WriteAtomic(path, write, cancellationToken);
        }

        public override void DeleteDirectory(string path)
        {
            base.DeleteDirectory(path);
            _goesOn.Set();
            _written?.Wait(Token);
        }

        public T Within<T>(string file, Func<T> work, CancellationToken cancellationToken)
        {
            if (_failed && string.Equals(file, run.RecordFile, StringComparison.Ordinal))
            {
                if (Shut is { } shut)
                {
                    throw shut;
                }

                _goesOn.Set();
            }

            return sections.Within(file, work, cancellationToken);
        }

        public void Dispose() => _goesOn.Dispose();
    }

    /// <summary>
    /// A file system whose whole write of <paramref name="file"/> meets <paramref name="met"/>, and whose removal of a
    /// directory fails where <paramref name="removes"/> is false - as one held open does, or by <paramref name="removing"/>.
    /// </summary>
    private sealed class WritingMeets(DssHarness.Core.FileSystem.IFileSystem inner, string file, Exception met, bool removes, Exception? removing = null) : PassThroughFileSystem(inner)
    {
        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (string.Equals(path, file, StringComparison.Ordinal))
            {
                throw met;
            }

            base.WriteAtomic(path, write, cancellationToken);
        }

        public override void DeleteDirectory(string path)
        {
            if (!removes)
            {
                throw removing ?? new IOException($"{FullUnder.Held}.");
            }

            base.DeleteDirectory(path);
        }
    }

    /// <summary>
    /// A file system whose whole write of <paramref name="file"/> fails as a full disk's does, and whose removal of
    /// <paramref name="directory"/> takes everything in it and then fails as one held open does: a folder left emptied - and,
    /// where <paramref name="unlooked"/>, one whose kind cannot be told once that removal failed.
    /// </summary>
    private sealed class EmptiedNotRemoved(DssHarness.Core.FileSystem.IFileSystem inner, string file, string directory, bool unlooked = false) : PassThroughFileSystem(inner)
    {
        /// <summary>What a look at the folder meets once its removal failed, where it is not to be looked into.</summary>
        public const string Unlooked = "the disk would not say";

        private bool _removalFailed;

        public override DssHarness.Core.FileSystem.PathKind KindOf(string path)
            => unlooked && _removalFailed && string.Equals(Path.GetFullPath(path), Path.GetFullPath(directory), StringComparison.OrdinalIgnoreCase)
                ? throw new IOException($"{Unlooked}.")
                : base.KindOf(path);

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (string.Equals(path, file, StringComparison.Ordinal))
            {
                throw new IOException($"{FullUnder.Said}.");
            }

            base.WriteAtomic(path, write, cancellationToken);
        }

        public override void DeleteDirectory(string path)
        {
            if (!string.Equals(Path.GetFullPath(path), Path.GetFullPath(directory), StringComparison.OrdinalIgnoreCase))
            {
                base.DeleteDirectory(path);
                return;
            }

            foreach (var child in Directory.EnumerateDirectories(path))
            {
                base.DeleteDirectory(child);
            }

            foreach (var held in Directory.EnumerateFiles(path))
            {
                base.DeleteFile(held);
            }

            _removalFailed = true;
            throw new IOException($"{FullUnder.Held}.");
        }
    }

    /// <summary>A file system that refuses to make the directory <paramref name="refused"/>, as one denied access does.</summary>
    private sealed class UnmadeDirectory(DssHarness.Core.FileSystem.IFileSystem inner, string refused) : PassThroughFileSystem(inner)
    {
        /// <summary>What the refusal says.</summary>
        public const string Said = "Access to the path is denied";

        public override void CreateDirectory(string path)
        {
            if (string.Equals(path, refused, StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException($"{Said}.");
            }

            base.CreateDirectory(path);
        }
    }

    /// <summary>
    /// A file system whose every whole write beneath <paramref name="under"/>, where one is given, fails as a full disk's
    /// does, and whose removal of a directory fails as one held open does where <paramref name="removes"/> is false.
    /// </summary>
    private sealed class FullUnder(DssHarness.Core.FileSystem.IFileSystem inner, string? under, bool removes = true) : PassThroughFileSystem(inner)
    {
        /// <summary>What the full disk says.</summary>
        public const string Said = "There is not enough space on the disk";

        /// <summary>What a directory held open says.</summary>
        public const string Held = "the directory is held open by another process";

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (under is not null && path.StartsWith(under + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                throw new IOException($"{Said}.");
            }

            base.WriteAtomic(path, write, cancellationToken);
        }

        public override void DeleteDirectory(string path)
        {
            if (!removes)
            {
                throw new IOException($"{Held}.");
            }

            base.DeleteDirectory(path);
        }
    }

    /// <summary>The refusal's clause for a file input an agent's read of which is refused for <paramref name="reason"/>.</summary>
    private static string ReadRefused(string reason) => $"which is refused as an agent's read of it would be: {reason}";

    /// <summary>
    /// Starts a run whose input <c>plan</c> is <paramref name="value"/> and holds it refused (13) for <paramref name="why"/>,
    /// naming the input, the path and the repository's root and saying that no run was started, with nothing of the run made;
    /// decided on <paramref name="ground"/>, or the ground of a configuration that restricts nothing where none is given.
    /// </summary>
    private static async Task RefusedAsync(FlowSessions sessions, HarnessLayout layout, string value, string why, DssHarness.Core.Agents.Policy.AgentPolicyGround? ground = null)
    {
        var raised = await Assert.ThrowsAsync<HarnessException>(() => sessions.CreateAsync(
            layout,
            WithFiles(),
            () => ChildSweep.None,
            FlowService.RunCommand,
            ground ?? InputGround(layout),
            inputs: new Dictionary<string, string>(StringComparer.Ordinal) { ["plan"] = value },
            cancellationToken: Token));

        Assert.Equal(
            (HarnessExit.Refused, $"input 'plan' is '{value}', {why}; a file input names a file inside the repository that an agent may read, by its path from the repository's root ('{layout.MainCheckoutRoot}') or an absolute one inside it, and the run keeps a copy of it from its start. No run was started."),
            (raised.ExitCode, raised.Message));
        Assert.False(Directory.Exists(OrchestratorLayout.Of(layout, "r1").Directory), $"'{value}' made nothing of the run");
        Assert.False(File.Exists(OrchestratorLayout.Of(layout, "r1").OwnerFile));
    }

    /// <summary>
    /// A start over a ground holding a place no reader can tell decides no file input: it is refused (13) in that place's
    /// words and its remedy, never an input's, as each launch of the run would be, and nothing of the run is made.
    /// </summary>
    [Fact]
    public async Task AFileInputOverAPlaceNoReaderCanTell_RefusesTheStartInThatPlacesWords()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);
        File.WriteAllText(Path.Combine(temp.Path, "plan.md"), "the plan\n");
        const string Why = "GNUPGHOME names 'gnupg', which is no whole path, read from wherever each program reading it starts, so GnuPG's private keys there cannot be hidden";
        const string Remedy = "set GNUPGHOME to a whole path before this tool starts, or unset it";
        var ground = InputGround(layout, hidden: DssHarness.Core.Agents.Isolation.HiddenGround.Of([], [new DssHarness.Core.Agents.Isolation.UnplacedPlace("gnupg", Why, Remedy)]));

        var raised = await Assert.ThrowsAsync<HarnessException>(() => sessions.CreateAsync(
            layout,
            WithFiles(),
            () => ChildSweep.None,
            FlowService.RunCommand,
            ground,
            inputs: new Dictionary<string, string>(StringComparer.Ordinal) { ["plan"] = "plan.md" },
            cancellationToken: Token));

        Assert.Equal(
            (HarnessExit.Refused, $"No file input of the run is read: {Why}, and no read of an agent's could be kept from that place; {Remedy}. No run was started."),
            (raised.ExitCode, raised.Message));
        Assert.False(Directory.Exists(OrchestratorLayout.Of(layout, "r1").Directory));
    }

    /// <summary>A session is refused while another run of the repository is unfinished over a live owner, and the refusal names the run and the ways on with it.</summary>
    [Fact]
    public async Task ASessionIsRefusedWhileAnotherRuns_OverALiveOwner()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);

        // The run's engine holds it: its owner was claimed with it.
        _ = await sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), cancellationToken: Token);

        var raised = await Assert.ThrowsAsync<HarnessException>(() => sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "second", cancellationToken: Token));

        Assert.Equal(HarnessExit.Refused, raised.ExitCode);
        Assert.Contains("run 'r1' of this repository is unfinished (running; owned by a live engine)", raised.Message, StringComparison.Ordinal);
        Assert.Contains("resume-orchestrator r1 or answer-orchestrator r1 goes on with it, delete-orchestrator r1 ends it", raised.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A paused run whose agents still hold worktrees whose work is folded is unfinished; one whose agents hold none is not -
    /// an agent that only reads has no work in the tree, its own tree there or not.
    /// </summary>
    [Fact]
    public async Task APausedRunIsUnfinishedOnlyWhereItsAgentsHoldWorktrees()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);
        var definition = Definition();

        var (other, context) = await sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), cancellationToken: Token);

        // Its session has ended: nothing holds it but its records.
        Released(harness, other);

        // The run pauses with an agent still open: its state file says Paused, and its agent holds a worktree.
        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, other, context))
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new Facts(), records: records);
            var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Done, end.Status);

            harness.OrchestrationStore.WriteAgent(
                other,
                new AgentRecord
                {
                    Kind = AgentRecord.KindName,
                    Name = "a1",
                    Orchestrator = other.Name,
                    Model = "m",
                    CreatedAt = DateTimeOffset.UtcNow,
                    State = AgentStates.Live,
                    Worktree = "r1/a1",
                    Tree = AgentRecord.TreeRepository,
                    WorktreesRoot = ".harness-config/worktrees",
                });
        }

        // The run's own status says Paused - written by hand as a pause would have, for the test is of the scan, not of the pause.
        var flow = harness.OrchestrationStore.ReadFlow(other)!;
        harness.OrchestrationStore.WriteFlow(other, flow with { Status = "Paused" });

        var held = await Assert.ThrowsAsync<HarnessException>(() => sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "second", cancellationToken: Token));

        Assert.Contains("paused; 1 agent with worktree still open", held.Message, StringComparison.Ordinal);

        // The agent is one that only reads, its tree of its own still there: nothing in it is ever folded, so the run holds
        // nothing in the tree, and a second run may start.
        var agent = harness.OrchestrationStore.ReadAgent(other, "a1")!;
        harness.OrchestrationStore.WriteAgent(other, agent with { Access = AgentRecord.AccessRead, Tree = AgentRecord.TreeRepository });

        var second = await sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "second", cancellationToken: Token);

        Assert.Equal("second", second.Run.Name);

        // One an older tool wrote, with no tree, holds nothing either.
        harness.OrchestrationStore.WriteAgent(other, agent with { Access = AgentRecord.AccessRead, Tree = null, Worktree = null, WorktreesRoot = null });
        Released(harness, second.Run);

        var third = await sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "third", cancellationToken: Token);

        Assert.Equal("third", third.Run.Name);
    }

    /// <summary>
    /// The test is made at the start of every session - a resume, an answer alike - and leaves out the run the session
    /// is for; the session's owner is claimed in the same section, and a stop asked of an engine that ended before it
    /// took it is taken by the claim and handed on to this session in the run's state, before <c>stop.json</c> is removed;
    /// a run that holds no state yet keeps it in <c>stop.json</c>, for its engine's first poll.
    /// </summary>
    [Fact]
    public async Task TheTestIsMadeAtTheStartOfEverySession_LeavingOutTheRunItself()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);

        var definition = Definition();
        var (first, context) = await sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), cancellationToken: Token);
        Released(harness, first);
        var (second, _) = await sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), cancellationToken: Token);
        Released(harness, second);

        // While the first runs, a session of the second is refused.
        _ = new FlowRunOwner(harness.OrchestrationStore, harness.Identity).Claim(first);

        var raised = await Assert.ThrowsAsync<HarnessException>(() => sessions.ClaimAsync(layout, second, () => ChildSweep.None, FlowService.ResumeCommand, Token));

        Assert.Contains($"run '{first.Name}' of this repository is unfinished", raised.Message, StringComparison.Ordinal);
        Assert.Null(harness.OrchestrationStore.ReadOwner(second));

        // Once its engine has left, a session of the first is not refused - the test leaves out the run it is for. A stop
        // asked of the engine that left, while the run holds no state, stays in stop.json for the first poll of the session.
        Released(harness, first);
        var asked = new FlowStopFile(1, Stop: new FlowStopStop(DateTimeOffset.UnixEpoch));
        _ = harness.OrchestrationStore.AskStopFile(first, asked);

        var stateless = await sessions.ClaimAsync(layout, first, () => ChildSweep.None, FlowService.ResumeCommand, Token);
        Assert.Equal(new FlowRunClaimed(harness.OrchestrationStore.ReadOwner(first)!, null), stateless with { Owner = AsWritten(stateless.Owner) });
        Assert.Equal(asked, harness.OrchestrationStore.ReadStopFile(first));
        Released(harness, first);

        // Once the run holds a state, the claim hands the stop on to this session in it, for its engine to apply as its
        // drive begins, and only then removes stop.json.
        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, first, context))
        {
            _ = await TestAdvice.Coordinator(definition, new Runner(), new Facts(), records: records).RunAsync(Token);
        }

        // A state its session left paused - a done one closes what is asked of it, and hands no session anything.
        harness.OrchestrationStore.WriteFlow(first, harness.OrchestrationStore.ReadFlow(first)! with { Status = nameof(FlowRunStatus.Paused) });
        var claimed = await sessions.ClaimAsync(layout, first, () => ChildSweep.None, FlowService.ResumeCommand, Token);

        Assert.Equal((null, asked, Environment.ProcessId, null), (claimed.Said, claimed.Handed?.Asked, claimed.Handed?.To.ProcessId, claimed.TakenUp));
        Assert.Equal((asked, Environment.ProcessId, true), (harness.OrchestrationStore.ReadSpeltFlow(first)!.Handed?.Asked, harness.OrchestrationStore.ReadSpeltFlow(first)!.Handed?.To.ProcessId, harness.OrchestrationStore.ReadSpeltFlow(first)!.Starting));
        Assert.Equal(Environment.ProcessId, harness.OrchestrationStore.ReadOwner(first)!.ProcessId);
        Assert.False(File.Exists(first.StopFile));
    }

    /// <summary>
    /// A request a claim hands on to its session is held in the run's state, never in the claiming process alone: where that
    /// process dies before its engine acts on it, the next claim of the run takes it up - joined with one asked since by the
    /// one rule of two requests - and says so, and nothing is taken twice: <c>stop.json</c> is removed once the state holds it.
    /// </summary>
    [Fact]
    public async Task ARequestHandedToASessionWhoseProcessDies_IsTakenUpByTheNextClaim_AndSaid()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var store = harness.OrchestrationStore;
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(store, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);
        var definition = Definition();
        var (run, context) = await sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), cancellationToken: Token);
        Released(harness, run);

        using (var records = new FlowRunRecords(harness.FileSystem, store, run, context))
        {
            _ = await TestAdvice.Coordinator(definition, new Runner(), new Facts(), records: records).RunAsync(Token);
        }

        // A run its session left paused - a done one closes what is asked of it, and is never paused by a request.
        store.WriteFlow(run, store.ReadFlow(run)! with { Status = nameof(FlowRunStatus.Paused) });
        var pause = new FlowStopFile(1, new FlowStopPause(All: false, DateTimeOffset.UnixEpoch));
        _ = store.AskStopFile(run, pause);

        // A claim by another process of this machine, which dies before its engine acts on what it was handed.
        var dying = Substitute.For<IProcessIdentity>();
        dying.CurrentMachine.Returns(harness.Identity.CurrentMachine);
        dying.CurrentSystem.Returns(harness.Identity.CurrentSystem);
        dying.CurrentId.Returns(Dying);
        dying.Current.Returns((string?)"its start");
        var handed = new FlowRunOwner(store, dying).Claim(run).Handed;

        Assert.Equal((pause, Dying), (handed?.Asked, handed?.To.ProcessId));
        Assert.Equal((pause, Dying), (store.ReadSpeltFlow(run)!.Handed?.Asked, store.ReadSpeltFlow(run)!.Handed?.To.ProcessId));
        Assert.False(File.Exists(run.StopFile));

        // A stop asked since joins it; the next claim, the dead owner reclaimed, takes both up as one, and says so.
        var stop = new FlowStopFile(1, Stop: new FlowStopStop(DateTimeOffset.UnixEpoch));
        _ = store.AskStopFile(run, stop);
        var claimed = await sessions.ClaimAsync(layout, run, () => ChildSweep.None, FlowService.ResumeCommand, Token);
        var dead = $"process {Dying.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

        Assert.Equal(
            ($"the owner recorded for run '{run.Name}' ({dead}) has gone; it was reclaimed", pause.With(stop), Environment.ProcessId, $"the stop is taken up by this session: the pause asked of the run before, handed to the session of {dead}, which ended before its engine acted on it, joined by the stop asked since - it is asked over the pause asked before, which ends with it"),
            (claimed.Said, claimed.Handed?.Asked, claimed.Handed?.To.ProcessId, claimed.TakenUp));
        Assert.Equal(pause.With(stop), store.ReadSpeltFlow(run)!.Handed?.Asked);
        Assert.False(File.Exists(run.StopFile));
    }

    /// <summary>
    /// A request the engine's poll takes is as durable as one a claim hands on: written into the run's state as handed to
    /// that engine before <c>stop.json</c> loses it, so where the engine dies before it acts on it, the next claim of the run
    /// takes it up and says it was taken at that engine's poll.
    /// </summary>
    [Fact]
    public async Task ARequestAnEnginesPollTook_WhoseEngineDiesBeforeActingOnIt_IsTakenUpByTheNextClaim_AndSaid()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var store = harness.OrchestrationStore;
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(store, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);
        var definition = Definition();
        var (run, context) = await sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), cancellationToken: Token);
        Released(harness, run);

        var pause = new FlowStopFile(1, new FlowStopPause(All: false, DateTimeOffset.UnixEpoch));
        var engine = new RunOwner(harness.Identity.CurrentMachine, Dying, DateTimeOffset.UnixEpoch, "its start");

        using (var records = new FlowRunRecords(harness.FileSystem, store, run, context))
        {
            _ = await TestAdvice.Coordinator(definition, new Runner(), new Facts(), records: records).RunAsync(Token);
        }

        // A run its session left paused - a done one closes what is asked of it - whose next session's poll takes the pause.
        store.WriteFlow(run, store.ReadFlow(run)! with { Status = nameof(FlowRunStatus.Paused) });
        _ = store.AskStopFile(run, pause);

        using (var records = new FlowRunRecords(harness.FileSystem, store, run, context))
        {
            // The poll of an engine of another process of this machine, which dies before it acts on what it took.
            Assert.Equal(((FlowTake?)new FlowTake(pause, FlowTaken.Handed), (Exception?)null), ((IFlowRecords)records).Hand(engine));
        }

        Assert.Equal((pause, Dying, (bool?)true), (store.ReadSpeltFlow(run)!.Handed?.Asked, store.ReadSpeltFlow(run)!.Handed?.To.ProcessId, store.ReadSpeltFlow(run)!.Handed?.Polled));
        Assert.False(File.Exists(run.StopFile));

        var claimed = await sessions.ClaimAsync(layout, run, () => ChildSweep.None, FlowService.ResumeCommand, Token);
        var dead = $"process {Dying.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

        Assert.Equal(
            (pause, Environment.ProcessId, (bool?)null, $"the pause asked of the run before, taken by the engine of {dead} at its poll, which ended before it acted on it, is taken up by this session"),
            (claimed.Handed?.Asked, claimed.Handed?.To.ProcessId, claimed.Handed?.Polled, claimed.TakenUp));
        Assert.Equal(pause, store.ReadSpeltFlow(run)!.Handed?.Asked);
    }

    /// <summary>
    /// What the standings of a start serve stays handed on in the run's state, joined, the stronger kept - the claim's pause,
    /// and the stop, or the pause that stops the machine steps too, the engine's poll took since - marked as stood on as far
    /// as a standing serves it: the pause alone until a later standing serves the two. Where the start never goes on, the
    /// state holds them handed on as they were, the mark taken off and nothing asked in <c>stop.json</c> a second time, and
    /// says of the engine what it said before the start; the next claim takes the two up as one.
    /// </summary>
    /// <param name="stop">Whether the poll took a stop, rather than a pause that stops the machine steps too.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EveryRequestTheStandingsOfAStartThatNeverWentOnServed_StaysHandedOnJoined(bool stop)
    {
        var (temp, harness, store, run, context) = await PausedRunAsync();
        using var disposed = temp;
        var pause = new FlowStopFile(1, new FlowStopPause(All: false, DateTimeOffset.UnixEpoch));
        var later = stop
            ? new FlowStopFile(1, Stop: new FlowStopStop(DateTimeOffset.UnixEpoch.AddSeconds(1)))
            : new FlowStopFile(1, new FlowStopPause(All: true, DateTimeOffset.UnixEpoch.AddSeconds(1)));
        var joined = pause.With(later);
        var owner = Owner(harness);
        var before = store.ReadFlow(run)!;

        using (var records = new FlowRunRecords(harness.FileSystem, store, run, context, held: new FlowRequestsHeld(new FlowHanded(pause, owner))))
        {
            IFlowRecords written = records;
            written.Stand(new FlowStartsStanding(DateTimeOffset.UnixEpoch, new FlowPauseRequest("command", All: false)), []);

            Assert.Equal(new FlowHanded(pause, owner, StoodOn: pause), store.ReadFlow(run)!.Handed);

            _ = store.AskStopFile(run, later);

            Assert.Equal(((FlowTake?)new FlowTake(later, FlowTaken.Handed), (Exception?)null), written.Hand(owner));
            Assert.Equal(new FlowHanded(joined, owner, Polled: true, StoodOn: pause), store.ReadFlow(run)!.Handed);

            written.Stand(new FlowStartsStanding(DateTimeOffset.UnixEpoch.AddSeconds(1), stop ? null : new FlowPauseRequest("command", All: true)), []);

            Assert.Equal((new FlowHanded(joined, owner, Polled: true, StoodOn: joined), (FlowActed?)null), (store.ReadFlow(run)!.Handed, store.ReadFlow(run)!.Acted));

            written.Unstand();
        }

        var flow = store.ReadSpeltFlow(run)!;

        Assert.Equal(
            (new FlowHanded(joined, owner, Polled: true), (FlowActed?)null, before.StoppingSince, before.Pause, false),
            (flow.Handed, flow.Acted, flow.StoppingSince, flow.Pause, File.Exists(run.StopFile)));
        Assert.Equal(joined, new FlowRunOwner(store, harness.Identity).Claim(run).Handed?.Asked);
    }

    /// <summary>
    /// A request the engine's poll takes while its session's start stands on a stop is stood on as it is written into the
    /// run's state, in the one write of its take: what the start stands on serves it, so no later standing is needed to say
    /// so, and the write that ends the start says it acted on.
    /// </summary>
    [Fact]
    public async Task ARequestThePollTakesWhileTheStartStandsOnAStop_IsStoodOnAsItIsTaken()
    {
        var (temp, harness, store, run, context) = await PausedRunAsync();
        using var disposed = temp;
        var pause = new FlowStopFile(1, new FlowStopPause(All: true, DateTimeOffset.UnixEpoch));
        var owner = Owner(harness);

        using var records = new FlowRunRecords(harness.FileSystem, store, run, context);
        IFlowRecords written = records;
        written.Stand(new FlowStartsStanding(DateTimeOffset.UnixEpoch, Pause: null), []);
        _ = store.AskStopFile(run, pause);

        Assert.Equal(((FlowTake?)new FlowTake(pause, FlowTaken.Handed), (Exception?)null), written.Hand(owner));
        Assert.Equal(new FlowHanded(pause, owner, Polled: true, StoodOn: pause), store.ReadSpeltFlow(run)!.Handed);

        GoesOn(written, stop: true);

        Assert.Equal(((FlowHanded?)null, (FlowActed?)null), (store.ReadSpeltFlow(run)!.Handed, store.ReadSpeltFlow(run)!.Acted));
    }

    /// <summary>
    /// A request asked over the copy <c>stop.json</c> still holds of one the engine acted on is a request of its own: written
    /// alone with its own identity, never joined with the copy, so the next claim hands it on alone and takes the one acted
    /// on no second time.
    /// </summary>
    [Fact]
    public async Task ARequestAskedOverTheCopyOfOneActedOn_StandsAlone_AndIsHandedOnOnce()
    {
        var (temp, harness, _, run, context) = await PausedRunAsync();
        using var disposed = temp;
        var files = new Undeletable(harness.FileSystem, run.StopFile);
        var store = new OrchestrationStore(files, harness.Output);
        var stop = FlowStopFile.Asked(pause: null, new FlowStopStop(DateTimeOffset.UnixEpoch));
        var pause = FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch.AddSeconds(1)), stop: null);
        _ = store.AskStopFile(run, stop);

        using (var records = new FlowRunRecords(files, store, run, context))
        {
            IFlowRecords written = records;
            _ = written.Hand(Owner(harness));

            // The engine acts on the stop while stop.json still holds its copy.
            written.Stand(new FlowStartsStanding(DateTimeOffset.UnixEpoch, Pause: null), []);
            GoesOn(written, stop: true);
        }

        var before = store.AskStopFile(run, pause);

        Assert.Equal(((FlowStopFile?)null, pause, new FlowActed(stop)), (before, store.ReadStopFile(run), store.ReadSpeltFlow(run)!.Acted));

        files.Deleting = true;
        var claimed = new FlowRunOwner(store, harness.Identity).Claim(run);

        Assert.Equal((pause, (FlowActed?)null), (claimed.Handed?.Asked, claimed.Held?.Acted));
    }

    /// <summary>
    /// What the engine acted on is known for it in the run's state, never in the process alone: a stop the poll took, whose
    /// file could not lose it, is written with the copy the file holds; acted on - the stop applied - the state keeps it,
    /// marked acted on, while the file holds the copy; and the next claim removes that copy as the same request - told by its
    /// identity within the state's record, never by its kind or its time - takes nothing, and says so - never a stop taken a
    /// second time.
    /// </summary>
    [Fact]
    public async Task ARequestTheEngineActedOn_WhoseCopyStopJsonKept_IsNeverTakenAgain_ByTheNextClaim()
    {
        var (temp, harness, _, run, context) = await PausedRunAsync();
        using var disposed = temp;
        var files = new Undeletable(harness.FileSystem, run.StopFile);
        var store = new OrchestrationStore(files, harness.Output);
        var stop = new FlowStopFile(1, Stop: new FlowStopStop(DateTimeOffset.UnixEpoch));
        _ = store.AskStopFile(run, stop);

        using (var records = new FlowRunRecords(files, store, run, context))
        {
            IFlowRecords written = records;
            var (taken, unremoved) = written.Hand(Owner(harness));

            Assert.Equal((new FlowTake(stop, FlowTaken.Handed), true), (taken, unremoved is not null));

            // The engine acts on it - its start standing on the stop, and going on - while stop.json still holds its copy.
            written.Stand(new FlowStartsStanding(DateTimeOffset.UnixEpoch, Pause: null), []);
            GoesOn(written, stop: true);
        }

        Assert.Equal(((FlowHanded?)null, new FlowActed(stop), stop), (store.ReadSpeltFlow(run)!.Handed, store.ReadSpeltFlow(run)!.Acted, store.ReadStopFile(run)));

        files.Deleting = true;
        var claimed = new FlowRunOwner(store, harness.Identity).Claim(run);

        Assert.Equal(
            ((FlowHanded?)null, $"the stop, which the run's engine acted on already, was still in '{run.StopFile}': it is removed there, never taken a second time", (FlowHanded?)null, false),
            (claimed.Handed, claimed.TakenUp, store.ReadSpeltFlow(run)!.Handed, File.Exists(run.StopFile)));
    }

    /// <summary>
    /// The copy of a request <c>stop-orchestrator --now</c> took back, which <c>stop.json</c> kept as the run's state recorded
    /// it taken back, asks nothing - the next claim removes it as the same request, told by its identity within the state's
    /// record, hands its session nothing, and says what it removed for what it is, in the one wording of it - never a copy it
    /// removes unsaid, nor a request taken a second time.
    /// </summary>
    [Fact]
    public async Task TheCopyOfARequestNowTookBack_WhichStopJsonKept_IsRemovedByTheNextClaim_AndSaidForWhatItIs()
    {
        var (temp, harness, store, run, _) = await PausedRunAsync();
        using var disposed = temp;
        var stop = new FlowStopFile(1, Stop: new FlowStopStop(DateTimeOffset.UnixEpoch));
        store.WriteFlow(run, store.ReadFlow(run)! with { TakenBack = stop });
        _ = store.AskStopFile(run, stop);

        var claimed = new FlowRunOwner(store, harness.Identity).Claim(run);

        Assert.Equal(
            (
                (FlowHanded?)null,
                $"the stop was taken back by stop-orchestrator --now, with the engine it ended, and was still in '{run.StopFile}': it is removed there, never taken a second time",
                (FlowHanded?)null,
                stop,
                false),
            (claimed.Handed, claimed.TakenUp, store.ReadSpeltFlow(run)!.Handed, store.ReadSpeltFlow(run)!.TakenBack, File.Exists(run.StopFile)));
    }

    /// <summary>
    /// A run that ends done closes every request still standing: the pause the session's claim handed on, never acted on,
    /// is taken out of the run's state at the session's end and written closed; and a pause its last poll takes after that
    /// end is closed too - written closed with it, out of <c>stop.json</c>, handed to no session - in the one wording of it.
    /// </summary>
    [Fact]
    public async Task EveryRequestStandingAtTheDoneEndOfARun_IsClosed_NeverHandedOn()
    {
        var (temp, harness, store, run, context, definition) = await MadeRunAsync();
        using var disposed = temp;
        var pause = new FlowStopFile(1, new FlowStopPause(All: false, DateTimeOffset.UnixEpoch));
        var stop = new FlowStopFile(1, Stop: new FlowStopStop(DateTimeOffset.UnixEpoch.AddSeconds(1)));
        var owner = Owner(harness);

        using (var records = new FlowRunRecords(harness.FileSystem, store, run, context, held: new FlowRequestsHeld(new FlowHanded(pause, owner))))
        {
            _ = await TestAdvice.Coordinator(definition, new Runner(), new Facts(), records: records).RunAsync(Token);

            Assert.Equal((nameof(FlowRunStatus.Done), pause, (FlowHanded?)null), (store.ReadSpeltFlow(run)!.Status, store.ReadSpeltFlow(run)!.Closed, store.ReadSpeltFlow(run)!.Handed));

            // The last poll, after the done end.
            _ = store.AskStopFile(run, stop);

            Assert.Equal(((FlowTake?)new FlowTake(stop, FlowTaken.Closed), (Exception?)null), ((IFlowRecords)records).Hand(owner));
        }

        Assert.Equal((pause.With(stop), (FlowHanded?)null, false), (store.ReadSpeltFlow(run)!.Closed, store.ReadSpeltFlow(run)!.Handed, File.Exists(run.StopFile)));
        Assert.Equal(
            "the stop was asked after the run's last step; the run ended done, so there was nothing left to stop",
            FlowStopAsked.AtTheEnd(new FlowTake(stop, FlowTaken.Closed)));
    }

    /// <summary>
    /// A session that drives on a run that ended done closes what its poll takes while it runs - before the session has any
    /// end of its own - for the run's state reads done as the poll takes it, and a done run is never paused or stopped by a
    /// request: the pause written closed, out of <c>stop.json</c>, never handed on beside a done status, which no state
    /// holds (<see cref="FlowRequestsHeld.Problem"/>).
    /// </summary>
    [Fact]
    public async Task APollInASessionThatDrivesADoneRunOn_ClosesWhatItTakes_BeforeTheSessionEnds()
    {
        var (temp, harness, store, run, context, definition) = await MadeRunAsync();
        using var disposed = temp;
        var pause = new FlowStopFile(1, new FlowStopPause(All: false, DateTimeOffset.UnixEpoch));
        var owner = Owner(harness);

        using (var ended = new FlowRunRecords(harness.FileSystem, store, run, context))
        {
            _ = await TestAdvice.Coordinator(definition, new Runner(), new Facts(), records: ended).RunAsync(Token);
        }

        Assert.Equal(nameof(FlowRunStatus.Done), store.ReadSpeltFlow(run)!.Status);

        using (var records = new FlowRunRecords(harness.FileSystem, store, run, context))
        {
            // The poll of a session over the done run, which has written nothing of its own end.
            _ = store.AskStopFile(run, pause);

            Assert.Equal(((FlowTake?)new FlowTake(pause, FlowTaken.Closed), (Exception?)null), ((IFlowRecords)records).Hand(owner));
            Assert.Equal((nameof(FlowRunStatus.Done), pause, (FlowHanded?)null, false), (store.ReadSpeltFlow(run)!.Status, store.ReadSpeltFlow(run)!.Closed, store.ReadSpeltFlow(run)!.Handed, File.Exists(run.StopFile)));
        }
    }

    /// <summary>
    /// A claim of a run that ended done hands its session nothing: a pause, and a stop asked beside it in <c>stop.json</c>,
    /// were both asked after the run's last step, so the claim closes them as one - written closed into the state, out of
    /// <c>stop.json</c>, nothing handed on - and says so in the one wording of it: a done run is never paused or stopped by a
    /// request, and its state never hands one on (FlowRequestsHeld.Problem).
    /// </summary>
    [Fact]
    public async Task AClaimOfADoneRun_ClosesWhatIsAskedOfIt_HandingItsSessionNothing()
    {
        var (temp, harness, store, run, context, definition) = await MadeRunAsync();
        using var disposed = temp;
        var pause = new FlowStopFile(1, new FlowStopPause(All: false, DateTimeOffset.UnixEpoch));
        var stop = new FlowStopFile(1, Stop: new FlowStopStop(DateTimeOffset.UnixEpoch.AddSeconds(1)));

        using (var records = new FlowRunRecords(harness.FileSystem, store, run, context))
        {
            _ = await TestAdvice.Coordinator(definition, new Runner(), new Facts(), records: records).RunAsync(Token);
        }

        // A done run, of which a pause was asked, and a stop beside it: joined, the pause no copy the stop is written over.
        _ = store.AskStopFile(run, pause);
        _ = store.AskStopFile(run, stop);
        var asked = store.ReadStopFile(run)!;

        Assert.Equal(pause.With(stop), asked);

        var claimed = new FlowRunOwner(store, harness.Identity).Claim(run);

        Assert.Equal(
            ((FlowHanded?)null, $"the stop was asked after the run's last step; the run ended done, so there was nothing left to stop: it is removed from '{run.StopFile}'"),
            (claimed.Handed, claimed.TakenUp));
        Assert.Equal((nameof(FlowRunStatus.Done), asked, (FlowHanded?)null, false), (store.ReadSpeltFlow(run)!.Status, store.ReadSpeltFlow(run)!.Closed, store.ReadSpeltFlow(run)!.Handed, File.Exists(run.StopFile)));
    }

    /// <summary>
    /// A pause the last poll takes once the session has ended stopped was acted on by that end - a stop ends every pause with
    /// it - so it is handed to no session: out of <c>stop.json</c>, nothing left handed in the run's state, said in the one
    /// wording of it.
    /// </summary>
    [Fact]
    public async Task APauseTheLastPollOfAStoppedSessionTakes_IsServedByItsEnd_NeverHandedOn()
    {
        var (temp, harness, store, run, context, definition) = await MadeRunAsync();
        using var disposed = temp;
        var pause = new FlowStopFile(1, new FlowStopPause(All: false, DateTimeOffset.UnixEpoch));

        using (var records = new FlowRunRecords(harness.FileSystem, store, run, context))
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new Facts(), records: records);
            coordinator.RequestStop();
            _ = await coordinator.RunAsync(Token);
            _ = store.AskStopFile(run, pause);

            Assert.Equal(((FlowTake?)new FlowTake(pause, FlowTaken.Served), (Exception?)null), ((IFlowRecords)records).Hand(Owner(harness)));
        }

        Assert.Equal((nameof(FlowRunStatus.Stopped), (FlowHanded?)null, false), (store.ReadSpeltFlow(run)!.Status, store.ReadSpeltFlow(run)!.Handed, File.Exists(run.StopFile)));
        Assert.Equal(
            "the pause asked as the session ended was taken, and the session's end had acted on it already: the run ended stopped",
            FlowStopAsked.AtTheEnd(new FlowTake(pause, FlowTaken.Served)));
    }

    /// <summary>
    /// The last poll of a session that ended stopped, over a pause its end acted on, removes the pause from <c>stop.json</c>
    /// and - where the run's state cannot then be written to lose the record naming its copy - warns once, in the failure's
    /// own words, that the state names it still, which asks nothing, and the run's next claim drops it.
    /// </summary>
    [Fact]
    public async Task TheLastPollWhoseStateCannotLoseTheCopyItRemoved_WarnsOnce_InTheFailuresWords()
    {
        var (temp, harness, _, run, context, definition) = await MadeRunAsync();
        using var disposed = temp;
        var files = new FullOnceRemoved(harness.FileSystem, run.StopFile, run.FlowFile);
        var store = new OrchestrationStore(files, harness.Output);
        var pause = new FlowStopFile(1, new FlowStopPause(All: false, DateTimeOffset.UnixEpoch));
        List<string> warnings = [];

        using (var records = new FlowRunRecords(files, store, run, context, warn: warnings.Add))
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new Facts(), records: records);
            coordinator.RequestStop();
            _ = await coordinator.RunAsync(Token);
            _ = store.AskStopFile(run, pause);

            Assert.Equal(((FlowTake?)new FlowTake(pause, FlowTaken.Served), (Exception?)null), ((IFlowRecords)records).Hand(Owner(harness)));
        }

        Assert.Equal(
            [$"'{run.FlowFile}' could not lose the copy of the pause it names, which '{run.StopFile}' has lost: {FullUnder.Said}; it names it still, which asks nothing - whatever the file holds anew is asked anew - and the run's next claim drops it"],
            warnings);
        Assert.False(File.Exists(run.StopFile));
    }

    /// <summary>
    /// What <c>stop.json</c> asks is taken inside the run's own section - by the claim that hands it on to its session and by
    /// the engine's poll alike - where every asker joins its request to what is there and every take-back removes it: never
    /// removed between another's read of it and the write that read decides, so no request asked beside it is lost.
    /// </summary>
    /// <param name="claim">Whether the claim takes it; else the engine's poll.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatStopJsonAsks_IsTakenInsideTheRunsOwnSection(bool claim)
    {
        var (temp, harness, _, run, context) = await PausedRunAsync();
        using var disposed = temp;
        bool? held = null;
        var files = new Undeletable(harness.FileSystem, run.StopFile) { Deleting = true };
        files.AsDeleted = () => held = FlowServiceTests.HeldElsewhere(run.RecordFile);
        var store = new OrchestrationStore(files, harness.Output);
        _ = store.AskStopFile(run, new FlowStopFile(1, Stop: new FlowStopStop(DateTimeOffset.UnixEpoch)));

        if (claim)
        {
            _ = new FlowRunOwner(store, harness.Identity).Claim(run);
        }
        else
        {
            using var records = new FlowRunRecords(files, store, run, context);
            _ = ((IFlowRecords)records).Hand(Owner(harness));
        }

        Assert.Equal(((bool?)true, false), (held, File.Exists(run.StopFile)));
    }

    /// <summary>
    /// A stop the engine's poll takes after the session's loop has made its last pass - as the session's end waits for its
    /// deletions - ends the session stopped though no pass of the loop applied it: the stopped end still says when its stop
    /// applied, so its record serves the stop the poll handed on, which no write leaves handed nor asked in
    /// <c>stop.json</c> - never a stop left for the next session to act on a second time.
    /// </summary>
    [Fact]
    public async Task AStopThePollTakesAfterTheLoopsLastPass_IsServedByTheStoppedEnd_NeverLeftHanded()
    {
        var (temp, harness, store, run, context, definition) = await MadeRunAsync();
        using var disposed = temp;
        var stop = new FlowStopFile(1, Stop: new FlowStopStop(DateTimeOffset.UnixEpoch));

        using (var records = new FlowRunRecords(harness.FileSystem, store, run, context, held: new FlowRequestsHeld(new FlowHanded(stop, Owner(harness), Polled: true))))
        {
            FlowCoordinator? coordinator = null;
            coordinator = TestAdvice.Coordinator(definition, new Runner(), new Facts(), records: records, beforeTheDeletionsAreWaitedFor: () => coordinator!.RequestStop());

            Assert.Equal(FlowRunStatus.Stopped, (await coordinator.RunAsync(Token)).Status);
        }

        Assert.Equal((nameof(FlowRunStatus.Stopped), true, (FlowHanded?)null, false), (store.ReadSpeltFlow(run)!.Status, store.ReadSpeltFlow(run)!.StoppingSince is not null, store.ReadSpeltFlow(run)!.Handed, File.Exists(run.StopFile)));
    }

    /// <summary>
    /// A stop the last poll of a session that ended paused takes is handed on, and a pause it takes after that, which the
    /// paused end served, never takes the stop's place: the stop stays handed, the pause leaves no record of one acted on
    /// once <c>stop.json</c> lost it - whatever the precision of the owner's start in memory, which the run's state writes
    /// to the whole second: what the file lost is told by the request, never by the owner.
    /// </summary>
    /// <param name="subSecond">Whether the session's owner started within a second, as a claim's own clock makes it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APauseTheLastPollTakesAfterAStopItHandedOn_IsServedByThePausedEnd_TheStopStayingHanded(bool subSecond)
    {
        var (temp, harness, store, run, context, definition) = await MadeRunAsync();
        using var disposed = temp;
        var stop = FlowStopFile.Asked(pause: null, new FlowStopStop(DateTimeOffset.UnixEpoch));
        var pause = FlowStopFile.Asked(new FlowStopPause(All: false, DateTimeOffset.UnixEpoch.AddSeconds(1)), stop: null);
        var engine = subSecond ? Owner(harness) with { StartedAt = DateTimeOffset.UnixEpoch.AddTicks(1_234_567) } : Owner(harness);

        using (var records = new FlowRunRecords(harness.FileSystem, store, run, context))
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new Facts(), records: records);
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token)).Status);

            IFlowRecords written = records;
            _ = store.AskStopFile(run, stop);

            Assert.Equal(((FlowTake?)new FlowTake(stop, FlowTaken.Handed), (Exception?)null), written.Hand(engine));

            _ = store.AskStopFile(run, pause);

            Assert.Equal(((FlowTake?)new FlowTake(pause, FlowTaken.Served, Paused: true), (Exception?)null), written.Hand(engine));
        }

        var flow = store.ReadSpeltFlow(run)!;

        Assert.Equal(
            (nameof(FlowRunStatus.Paused), stop, (bool?)true, (FlowStopFile?)null, (FlowActed?)null, false),
            (flow.Status, flow.Handed?.Asked, flow.Handed?.Polled, flow.Handed?.Unremoved, flow.Acted, File.Exists(run.StopFile)));
    }

    /// <summary>
    /// The letting go answers for what was handed to the session whoever holds the run by then: over a run whose state is
    /// gone, the pause is asked in <c>stop.json</c> again and said to stay there - where this process let its owner go, where
    /// the owner was removed with the state, and where the owner could not be let go, which is said beside it - staying for a
    /// wait on it to take back, never for a session, for none takes up a run that holds no state.
    /// </summary>
    /// <param name="owner">What becomes of the run's owner: let go, gone before, or left standing.</param>
    [Theory]
    [InlineData("let go")]
    [InlineData("gone")]
    [InlineData("standing")]
    public async Task ARunLeftOverAStateThatIsGone_AsksWhatWasHandedToTheSessionAgain_WhateverBecomesOfItsOwner(string owner)
    {
        var (temp, harness, store, run, _) = await PausedRunAsync();
        using var disposed = temp;
        var pause = FlowStopFile.Asked(new FlowStopPause(All: false, DateTimeOffset.UnixEpoch), stop: null);
        var files = new Undeletable(harness.FileSystem, run.OwnerFile) { Deleting = owner != "standing" };
        var runOwner = new FlowRunOwner(new OrchestrationStore(files, harness.Output), harness.Identity);
        var mine = runOwner.Claim(run).Owner;
        File.Delete(run.FlowFile);

        if (owner == "gone")
        {
            File.Delete(run.OwnerFile);
        }

        var leaving = new FlowRunLeaving(runOwner, run, new FlowHanded(pause, mine));
        var (let, lines) = leaving.Answer((came, said) => (came, said), before: null);

        Assert.Equal(
            [$"the pause was handed to the session of process {mine.ProcessId}, which ended before its engine acted on it: it stays asked, and no session takes up a run that holds no state: a wait on it whose engine left takes it back"],
            lines);
        Assert.Equal((pause, owner == "standing", owner == "standing"), (store.ReadStopFile(run), let!.Kept is not null, store.ReadOwner(run) is not null));
        Assert.Null(store.ReadFlow(run));
    }

    /// <summary>
    /// An owner that could not be let go leaves what was handed to the session where it is, in the run's state, and the
    /// answer says both: the owner left standing, and the pause that stays for the run's next session.
    /// </summary>
    [Fact]
    public async Task ARunWhoseOwnerCouldNotBeLetGo_SaysWhatWasHandedToTheSessionStays()
    {
        var (temp, harness, store, run, _) = await PausedRunAsync();
        using var disposed = temp;
        var pause = FlowStopFile.Asked(new FlowStopPause(All: false, DateTimeOffset.UnixEpoch), stop: null);
        _ = store.AskStopFile(run, pause);
        var runOwner = new FlowRunOwner(new OrchestrationStore(new Undeletable(harness.FileSystem, run.OwnerFile), harness.Output), harness.Identity);
        var claimed = runOwner.Claim(run);

        var let = runOwner.Release(run, claimed.Handed);

        Assert.Equal((pause, false, (string?)null), (let.Handed.Stays?.Asked, let.Handed.Stateless, let.Handed.LostAs));
        Assert.StartsWith("run 'r1' was not let go, its owner ", let.Kept?.Message, StringComparison.Ordinal);
        Assert.Equal((pause, (FlowStopFile?)null, true), (store.ReadFlow(run)!.Handed?.Asked, store.ReadStopFile(run), store.ReadOwner(run) is not null));
    }

    /// <summary>
    /// The engine's poll never takes a second time what it took before: where <c>stop.json</c> could not lose the request,
    /// the next poll finds the copy - of the request handed to the engine, or of one it acted on since - and only removes it
    /// again, taking nothing, the state as it stood.
    /// </summary>
    /// <param name="stood">Whether the engine acted on the request before the next poll; else it stays handed.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThePollOverTheCopyOfARequestItTookBefore_TakesNothingASecondTime(bool stood)
    {
        var (temp, harness, _, run, context) = await PausedRunAsync();
        using var disposed = temp;
        var files = new Undeletable(harness.FileSystem, run.StopFile);
        var store = new OrchestrationStore(files, harness.Output);
        var pause = FlowStopFile.Asked(new FlowStopPause(All: false, DateTimeOffset.UnixEpoch), stop: null);
        var owner = Owner(harness);
        _ = store.AskStopFile(run, pause);

        using (var records = new FlowRunRecords(files, store, run, context))
        {
            IFlowRecords written = records;
            var (taken, unremoved) = written.Hand(owner);

            Assert.Equal((new FlowTake(pause, FlowTaken.Handed), true), (taken, unremoved is not null));

            if (stood)
            {
                written.Stand(new FlowStartsStanding(DateTimeOffset.UnixEpoch, new FlowPauseRequest("command", All: false)), []);
                GoesOn(written, stop: false);
            }

            (taken, unremoved) = written.Hand(owner);

            Assert.Equal(((FlowTake?)null, true), (taken, unremoved is not null));
        }

        Assert.Equal(
            stood
                ? ((FlowHanded?)null, new FlowActed(pause), pause)
                : (new FlowHanded(pause, owner, Polled: true, Unremoved: pause), (FlowActed?)null, pause),
            (store.ReadSpeltFlow(run)!.Handed, store.ReadSpeltFlow(run)!.Acted, store.ReadStopFile(run)));
    }

    /// <summary>
    /// A claim over a request a session left handed, joined, whose stop <c>stop.json</c> still holds as the copy its poll
    /// could not remove, takes the joined request up as it was left - the copy, part of it by identity, removed, never
    /// asked anew beside it - and says it taken up once.
    /// </summary>
    [Fact]
    public async Task AClaimOverAJoinedRequestLeftHanded_WhoseStopStopJsonStillHolds_TakesItUpOnce()
    {
        var (temp, harness, store, run, _) = await PausedRunAsync();
        using var disposed = temp;
        var pause = FlowStopFile.Asked(new FlowStopPause(All: false, DateTimeOffset.UnixEpoch), stop: null);
        var stop = FlowStopFile.Asked(pause: null, new FlowStopStop(DateTimeOffset.UnixEpoch.AddSeconds(1)));
        var joined = pause.With(stop);
        _ = store.AskStopFile(run, stop);
        store.WriteFlow(run, store.ReadFlow(run)! with
        {
            Handed = new FlowHanded(joined, new RunOwner(harness.Identity.CurrentMachine, Dying, DateTimeOffset.UnixEpoch, "its start"), Polled: true, Unremoved: stop),
        });

        var claimed = new FlowRunOwner(store, harness.Identity).Claim(run);

        Assert.Equal(
            (joined, $"the stop asked of the run before, taken by the engine of process {Dying} at its poll, which ended before it acted on it, is taken up by this session", false),
            (claimed.Handed?.Asked, claimed.TakenUp, File.Exists(run.StopFile)));
    }

    /// <summary>A run made and released, its records not yet written by any session.</summary>
    private static async Task<(TempDirectory Temp, HarnessFactory Harness, OrchestrationStore Store, OrchestratorLayout Run, FlowRunContext Context, WorkflowDefinition Definition)> MadeRunAsync()
    {
        var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);
        var definition = Definition();
        var (run, context) = await sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), cancellationToken: Token);
        Released(harness, run);
        return (temp, harness, harness.OrchestrationStore, run, context, definition);
    }

    /// <summary>A run whose session ran it through and left it paused, as an end on a question leaves it: one a later session claims and drives on.</summary>
    private static async Task<(TempDirectory Temp, HarnessFactory Harness, OrchestrationStore Store, OrchestratorLayout Run, FlowRunContext Context)> PausedRunAsync()
    {
        var (temp, harness, store, run, context, definition) = await MadeRunAsync();

        using (var records = new FlowRunRecords(harness.FileSystem, store, run, context))
        {
            _ = await TestAdvice.Coordinator(definition, new Runner(), new Facts(), records: records).RunAsync(Token);
        }

        store.WriteFlow(run, store.ReadFlow(run)! with { Status = nameof(FlowRunStatus.Paused) });
        return (temp, harness, store, run, context);
    }

    /// <summary>
    /// The session's start going on, as its records are told it: the write that ends the start, the run as the engine then
    /// drives it - stopping, or pausing as a command asked it to.
    /// </summary>
    /// <param name="records">The session's records.</param>
    /// <param name="stop">Whether the engine is stopping; else the pause a command asked is under way.</param>
    private static void GoesOn(IFlowRecords records, bool stop)
        => records.Write(
            FlowChangeKind.StartEnded,
            new FlowSnapshot(
                FlowRunStatus.Running,
                null,
                new FlowBudgetRecord(0, 0, 0),
                0,
                stop ? null : new FlowPauseRecord("command", false, DateTimeOffset.UnixEpoch, []),
                [],
                [],
                StoppingSince: stop ? DateTimeOffset.UnixEpoch : null)
            {
                Ids = OrchestrationKit.Spelt,
            });

    /// <summary>The owner of a session of this process, as its claim writes it.</summary>
    private static RunOwner Owner(HarnessFactory harness)
        => new(harness.Identity.CurrentMachine, Environment.ProcessId, DateTimeOffset.UnixEpoch, "its start");

    /// <summary>A process id no process of this machine carries: the owner of a claim whose process dies.</summary>
    private const int Dying = 999_999_003;

    /// <summary>
    /// A session's claim marks the run's state as its engine's start before it writes the owner, once no live owner holds
    /// the run: what the session before left the state saying of its engine - the stop it ended with, the pause it was
    /// left under - stands as written, the run's record of where it stood, and a reader that finds the owner live reads its
    /// engine as starting - never stopping, nor recording what a pause left - so a question still owing its recommendation
    /// is named with the start's own step, its answer taken as the start seeks it. A claim a live owner refuses marks
    /// nothing, and a claim let go before its session wrote anything takes its mark back, leaving the state as it found it.
    /// </summary>
    [Fact]
    public async Task ASessionsClaim_MarksTheRunStartingBeforeItsOwner_AndItsReleaseTakesTheMarkBack()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var files = new WriteOrder(harness.FileSystem);
        var store = new OrchestrationStore(files, harness.Output);
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(store, files, harness.Identity, harness.GitClient, harness.Platform);
        var definition = Definition();
        var (run, context) = await sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), cancellationToken: Token);
        var owner = new FlowRunOwner(store, harness.Identity);
        owner.Release(run);

        using (var records = new FlowRunRecords(files, store, run, context))
        {
            _ = await TestAdvice.Coordinator(definition, new Runner(), new Facts(), records: records).RunAsync(Token);
        }

        // The state as a session that stopped once its pause was complete leaves it.
        var at = DateTimeOffset.UnixEpoch;
        store.WriteFlow(run, store.ReadFlow(run)! with { Status = "Paused", Pause = new FlowPauseRecord("command", true, at, [], at), StoppingSince = at });

        // Read back as written: a state written whole appends its steps to the log, and its facts name the log's new end.
        var left = store.ReadFlow(run)!;
        var before = File.ReadAllText(run.FlowFile);

        // A live owner refuses the claim, and nothing is marked.
        _ = owner.Claim(run);
        files.Written.Clear();

        _ = await Assert.ThrowsAsync<HarnessException>(() => sessions.ClaimAsync(layout, run, () => ChildSweep.None, FlowService.ResumeCommand, Token));
        Assert.Empty(files.Written);

        owner.Release(run);
        Assert.Equal(before, File.ReadAllText(run.FlowFile));
        files.Written.Clear();

        var claimed = await sessions.ClaimAsync(layout, run, () => ChildSweep.None, FlowService.ResumeCommand, Token);
        Assert.Equal(new FlowRunClaimed(store.ReadOwner(run)!, null, new FlowRequestsHeld()), claimed with { Owner = AsWritten(claimed.Owner) });

        var (marked, engine) = OrchestratorService.EngineOf(store, owner, run)!.Value;
        var deferred = new FlowQuestionEntry(
            "q1",
            "open",
            "pause",
            at,
            [],
            [new FlowQuestionOption("stay", "it stays"), new FlowQuestionOption("go", "it goes")],
            [],
            Recommendation: new FlowRecommendation("deferred", Why: "the run was stopped once its pause was complete: the recommendation is sought when the run is resumed with this question still open"));

        Assert.Equal(
            System.Text.Json.JsonSerializer.Serialize(left with { Starting = true }, DssHarness.Core.FileSystem.JsonStateFile.Options),
            System.Text.Json.JsonSerializer.Serialize(marked, DssHarness.Core.FileSystem.JsonStateFile.Options));
        // The owner's system beside its file first, never in it, as a release before this one reads an owner file strictly.
        Assert.Equal([Path.GetFullPath(run.FlowFile), Path.GetFullPath(DssHarness.Core.Execution.RecordedSystems.FileOf(run.OwnerFile)), Path.GetFullPath(run.OwnerFile)], files.Written);
        Assert.Equal((FlowEngineState.Starting, $"its engine (process {Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)}) is starting"), (engine.State, engine.Said));
        Assert.Equal(FlowNextStep.AnswerWhileAdvised, FlowAnswerRules.NextStepOf(deferred, engine));

        // The session never wrote: its release takes the mark back, and the state is as the claim found it.
        owner.Release(run);

        Assert.Equal(before, File.ReadAllText(run.FlowFile));
        Assert.Null(store.ReadOwner(run));
    }

    /// <summary>A file system that keeps, in order, every file written whole.</summary>
    private sealed class WriteOrder(DssHarness.Core.FileSystem.IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>Every file written whole, by its full path, in the order written.</summary>
        public List<string> Written { get; } = [];

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            base.WriteAtomic(path, write, cancellationToken);
            Written.Add(Path.GetFullPath(path));
        }
    }

    /// <summary>
    /// What another run holds that cannot be told - an agent whose record does not read - refuses a session as work in
    /// the tree does, by a sentence that says so: it is never read as nothing. An agent's folder that holds no record names no
    /// agent, whatever else it holds, so it refuses nothing. Red where the two are told alike (FlowSessions.Unfinished).
    /// </summary>
    /// <param name="recorded">Whether a record is there, which does not read; false where the folder holds none.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnotherRunsUnreadableAgent_RefusesBySayingSo_AndAFolderWithNoRecordRefusesNothing(bool recorded)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);
        var definition = Definition();

        var (other, context) = await sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), cancellationToken: Token);
        Released(harness, other);

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, other, context))
        {
            _ = await TestAdvice.Coordinator(definition, new Runner(), new Facts(), records: records).RunAsync(TestContext.Current.CancellationToken);
        }

        harness.OrchestrationStore.WriteFlow(other, harness.OrchestrationStore.ReadFlow(other)! with { Status = "Paused" });
        Directory.CreateDirectory(other.AgentDirectory("a1"));
        File.WriteAllText(recorded ? other.AgentRecordFile("a1") : Path.Combine(other.AgentDirectory("a1"), "left.txt"), "not a record");

        if (!recorded)
        {
            var (second, _) = await sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "second", cancellationToken: Token);
            Assert.Equal("second", second.Name);
            return;
        }

        var raised = await Assert.ThrowsAsync<HarnessException>(() => sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "second", cancellationToken: Token));

        Assert.StartsWith("run 'r1' of this repository is unfinished (paused, and whether its agent 'a1' holds a worktree cannot be told: ", raised.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A start over another run whose state does not read is refused naming that run, why, and the ways on, for it may hold
    /// work in the tree. Red where the state's own refusal ends the start, naming neither (FlowSessions.Unfinished).
    /// </summary>
    [Fact]
    public async Task AnotherRunWhoseStateDoesNotRead_RefusesTheStart_NamingItAndTheWaysOn()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);
        var (other, _) = await sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), cancellationToken: Token);
        Released(harness, other);
        File.WriteAllText(other.FlowFile, "not a state");

        var raised = await Assert.ThrowsAsync<HarnessException>(() => sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "second", cancellationToken: Token));

        Assert.Equal(HarnessExit.Refused, raised.ExitCode);
        Assert.StartsWith($"whether run 'r1' of this repository is unfinished cannot be told: '{other.FlowFile}'", raised.Message, StringComparison.Ordinal);
        Assert.EndsWith($"The way on: put right what it names, or {OrchestrationReports.Line(OrchestratorService.DeleteCommand, "r1")} deletes it", raised.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A start over another unfinished run removed between the look at its agents' directory and the listing of it goes on:
    /// what the other run holds is read as one held to it, and a run gone as it is read is no unfinished run - never its
    /// removal failing this start. Red where the start reads the other run's agents bare (FlowSessions.Unfinished not held
    /// by OrchestrationStore.RecordsOfTheRun), which raises the file system's failure past the start.
    /// </summary>
    [Fact]
    public async Task AnotherRunRemovedAsItsAgentsAreRead_IsPassedOver_AndTheStartGoesOn()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);
        var definition = Definition();

        var (other, context) = await sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), cancellationToken: Token);
        Released(harness, other);

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, other, context))
        {
            _ = await TestAdvice.Coordinator(definition, new Runner(), new Facts(), records: records).RunAsync(TestContext.Current.CancellationToken);
        }

        harness.OrchestrationStore.WriteFlow(other, harness.OrchestrationStore.ReadFlow(other)! with { Status = "Paused" });
        Directory.CreateDirectory(other.AgentDirectory("a1"));

        // The other run is removed whole, by hand, once the start has looked at its agents' directory.
        var files = new AfterTheLookAt(harness.FileSystem, other.AgentsDirectory, () => Directory.Delete(other.Directory, recursive: true));
        var starting = new FlowSessions(new OrchestrationStore(files, harness.Output), files, harness.Identity, harness.GitClient, harness.Platform);

        var (second, _) = await starting.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "second", cancellationToken: Token);
        Released(harness, second);

        Assert.Equal("second", second.Name);
        Assert.True(File.Exists(second.RecordFile));
        Assert.False(Directory.Exists(other.Directory));
    }

    /// <summary>
    /// Two starts at once on two threads - the section is a machine-wide one, which lets the same thread in twice - make
    /// one run: the other is refused, naming it.
    /// </summary>
    [Fact]
    public void TwoStartsAtOnce_OneIsRefusedNamingTheOther()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);
        var results = AtOnce(
            async () => (await sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "left", cancellationToken: Token)).Run.Name,
            async () => (await sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "right", cancellationToken: Token)).Run.Name);

        var made = Assert.Single(results, result => result.Made is not null).Made!;
        var refused = Assert.Single(results, result => result.Refused is not null).Refused!;

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith($"run '{made}' of this repository is unfinished (running; owned by a live engine)", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A start over a name whose run's folder was removed by hand while its engine still lives - named, or the next one given
    /// again - or emptied by hand, named, is refused before anything of the run is made, in the start's own words: the
    /// process, what stands of the folder, and to wait for it or name another run; nothing is made, nothing taken back, and
    /// the live engine's owner stays. Red where an emptied folder is said gone (FlowRunOwner.Unowned).
    /// </summary>
    /// <param name="named">Whether the start names the run, or takes the next name.</param>
    /// <param name="emptied">Whether the folder is emptied rather than removed.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task AStartOverANameALiveEngineHoldsWhoseFolderIsGone_IsRefusedBeforeAnythingIsMade(bool named, bool emptied)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);
        var made = await sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), cancellationToken: Token);
        Directory.Delete(made.Run.Directory, recursive: true);

        if (emptied)
        {
            _ = Directory.CreateDirectory(made.Run.Directory);
        }

        var owner = File.ReadAllText(made.Run.OwnerFile);

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: named ? "r1" : null, cancellationToken: Token));

        Assert.Equal(
            (HarnessExit.Refused, $"run 'r1' is still owned by a live engine ({new FlowRunOwner(harness.OrchestrationStore, harness.Identity).Named(made.Owner)}), though its folder {(emptied ? "stands empty" : "is gone")}; wait for that engine to end, or name another run with --run. Nothing was changed. No run was started."),
            (refused.ExitCode, refused.Message));
        Assert.Equal(emptied, Directory.Exists(made.Run.Directory));
        Assert.Equal(owner, File.ReadAllText(made.Run.OwnerFile));
    }

    /// <summary>
    /// A start over a name whose run's folder was removed by hand, its owner left beside it holding what is no owner, is
    /// refused before anything of the run is made, in the claim's own words for an owner that does not read: nothing is
    /// made, nothing taken back - no take-back clause in its words - and the owner stays as it was. Red where the start's
    /// look at the owner reads one that does not read as none (FlowRunOwner.Unowned, ProcessOwner.Looked): the end's claim
    /// would refuse it then, after the run was made, and say what it took back.
    /// </summary>
    [Fact]
    public async Task AStartOverANameWhoseOwnerDoesNotRead_IsRefusedBeforeAnythingIsMade()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);
        var made = await sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), cancellationToken: Token);
        Directory.Delete(made.Run.Directory, recursive: true);
        File.WriteAllText(made.Run.OwnerFile, "null");

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), wantedName: "r1", cancellationToken: Token));

        Assert.Equal(
            (HarnessExit.Refused,
                $"run 'r1' was not claimed: its owner '{made.Run.OwnerFile}' does not read, and every claim of run 'r1' is refused while it stays so - "
                    + "once the process that wrote it has ended, removing it lets run 'r1' be claimed again: "
                    + $"'{made.Run.OwnerFile}' is {OrchestrationStore.OwnerKind}, and does not read as one: it holds null. Nothing was changed: a record is never guessed at."),
            (refused.ExitCode, refused.Message));
        Assert.False(Directory.Exists(made.Run.Directory));
        Assert.Equal("null", File.ReadAllText(made.Run.OwnerFile));
    }

    /// <summary>Two sessions of one run at once, on two threads, claim it once: the other is refused by the live owner the first wrote.</summary>
    [Fact]
    public async Task TwoResumesAtOnce_OnlyOneClaimsTheRun()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);
        var (run, _) = await sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), cancellationToken: Token);
        Released(harness, run);

        var results = AtOnce(
            async () => (await sessions.ClaimAsync(layout, run, () => ChildSweep.None, FlowService.ResumeCommand, Token)).Said ?? "claimed",
            async () => (await sessions.ClaimAsync(layout, run, () => ChildSweep.None, FlowService.ResumeCommand, Token)).Said ?? "claimed");

        Assert.Single(results, result => result.Made == "claimed");
        Assert.StartsWith("run 'r1' is owned by a live engine (process ", Assert.Single(results, result => result.Refused is not null).Refused!.Message, StringComparison.Ordinal);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// Runs two pieces of work on two threads of their own, let go at one moment, and says what each made or why it was
    /// refused: each thread waits on its own work, so neither ever runs on the other's.
    /// </summary>
    private static IReadOnlyList<(string? Made, HarnessException? Refused)> AtOnce(Func<Task<string>> left, Func<Task<string>> right)
    {
        using var barrier = new Barrier(2);
        var results = new (string? Made, HarnessException? Refused)[2];
        var works = new[] { left, right };
        var threads = Enumerable.Range(0, 2).Select(at => TestThread.Start(() =>
        {
            barrier.SignalAndWait(TimeSpan.FromSeconds(30));

            try
            {
                results[at] = (works[at]().GetAwaiter().GetResult(), null);
            }
            catch (HarnessException ex)
            {
                results[at] = (null, ex);
            }
        })).ToList();

        Assert.All(threads, thread => Assert.True(thread.Join(TestBound.Hang.Span), "a thread never ended"));

        return results;
    }

    /// <summary>
    /// The path budget at a run's start counts each copy and worker its work keeps inside its deepest tree, as a copy's
    /// own check counts it - its build below it, once - and the longest of them is what it is held to.
    /// </summary>
    [Fact]
    public void ThePathBudgetAtAStartCountsEachCopyAndWorker_AsACopysOwnCheckDoes()
    {
        var budget = new PathBudget(new HostPlatform());
        var settings = new WorktreeSettings { PathLimit = 600 };
        var tree = Path.Combine(Path.GetTempPath(), "trees", "r1", "a99");
        var plain = new VariantKey("x64", "gcc", "Debug", null);
        var longer = new VariantKey("x64", "gcc-with-a-much-longer-toolchain-name", "RelWithDebInfo", "address");

        var reserves = TestReserves.Of(settings);
        var (copied, counted) = FlowRunPaths.Check(budget, settings, tree, [plain], [], reserves);
        var copy = DssHarness.Core.Legs.LegCopies.PathOf(tree, plain);

        Assert.True(copied.IsWithinBudget);
        Assert.Equal(DssHarness.Core.Legs.CopyPathBudget.Check(budget, settings, copy, plain.DirectoryUnder(copy), TestReserves.Longest).RequiredLength, copied.RequiredLength);
        Assert.Equal((plain.DirectoryName, TestReserves.Longest), (counted!.Variant, counted.Length));

        // A worker is reckoned beside the copy, and the longest variant is what the run is held to.
        var (swept, _) = FlowRunPaths.Check(budget, settings, tree, [plain], [plain], reserves);
        var workers = DssHarness.Core.Mutations.MutationWorkers.Of(tree, plain);

        Assert.Equal(
            Math.Max(copied.RequiredLength, DssHarness.Core.Legs.CopyPathBudget.Check(budget, settings, workers.PathOf(1), workers.BuildDirectoryOf(1), TestReserves.Longest).RequiredLength),
            swept.RequiredLength);
        Assert.True(FlowRunPaths.Check(budget, settings, tree, [plain, longer], [], reserves).Result.RequiredLength > copied.RequiredLength, "the longer variant is the one reckoned");

        var (over, _) = FlowRunPaths.Check(budget, new WorktreeSettings { PathLimit = copied.RequiredLength }, tree, [plain], [], reserves);

        Assert.False(over.IsWithinBudget);
    }

    /// <summary>
    /// A run whose deepest agent's tree would hold a git directory git on Windows cannot be given, or borrow from a store it cannot follow, is refused as it starts, naming that place, its length and how much
    /// shorter the repository's path must be - whatever limit the repository declares, and by no character more than git's own: one shorter starts. The deepest
    /// is in the copy a sweep of a commit works on where the run has one, else in the one an advisor runs tests in where a submodule is held, else in the main checkout; a copy a leg works in borrows nothing and is not counted, though its path is longer; no other system is held to it.
    /// </summary>
    [Theory]
    [InlineData(false, false, "build")]
    [InlineData(true, false, "build")]
    [InlineData(true, true, "build")]
    [InlineData(false, false, "check-mutations")]
    [InlineData(true, false, "check-mutations")]
    public void ARunWhoseAgentsWouldBorrowPastWhatGitFollows_IsRefusedAsItStarts(bool submodule, bool copied, string type)
    {
        var sweeps = type == "check-mutations";
        var definition = Parse($"""
            name: flow
            advisor:
              agent: advisor
              prompt: recommend.md
              tier: best
            steps:
              - name: make
                type: create-agent
                agent: worker.md
              - name: work
                type: {type}{(sweeps ? "\n    base: HEAD" : string.Empty)}
            """);
        var leg = new LegConfig { Os = PlatformNames.Windows, Processor = "x64", Toolchain = "gcc", Config = "Debug", LocalCopy = copied };
        var config = new HarnessConfig { Legs = new Dictionary<string, LegConfig>(StringComparer.Ordinal) { ["local"] = leg }, Worktrees = new WorktreeSettings { PathLimit = 5000 } };
        var held = submodule ? "modules/lib" : null;

        string? Refused(int length, string platform)
        {
            var root = Path.Combine(Path.GetTempPath(), "r");
            root += new string('r', length - root.Length);

            return FlowRunPaths.RefusalAtStart(new PathBudget(new HostPlatform()), new HarnessContext(new HarnessLayout(root, root), config), "r1", definition, platform, PathReserves.None, submodule: held);
        }

        var short_ = Path.GetTempPath().Length + 2;
        var at = Enumerable.Range(short_, 259).First(length => Refused(length, PlatformNames.Windows) is not null);
        var refused = Refused(at, PlatformNames.Windows)!;
        var store = System.Text.RegularExpressions.Regex.Match(refused, "and '([^']+)' would be 221: move the repository to a path at least 1 character").Groups[1].Value;

        Assert.StartsWith("run 'r1' of 'flow' would work in paths too long for this machine - ", refused, StringComparison.Ordinal);
        Assert.Equal(221, store.Length);
        var tree = store[..store.IndexOf(Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar, StringComparison.Ordinal)];
        var deepest = sweeps ? "sweep-_" + new string('0', 32) : submodule ? "advisor-tests-9" : null;

        // The names a digest gives are of one length whatever they are of.
        Assert.Equal(deepest?.Length ?? at, deepest is null ? tree.Length : Path.GetFileName(tree).Length);
        Assert.Equal(submodule || !sweeps, store.Contains("below", StringComparison.Ordinal));
        Assert.DoesNotContain(".legs", store, StringComparison.Ordinal);
        Assert.Equal("git", Path.GetFileName(store));
        Assert.Null(Refused(at, PlatformNames.Linux));
    }

    /// <summary>
    /// What git must follow is asked of each tree a step of the run can make, and of no other: a run of no agent is refused where its test step would run red tests again in a copy of the main
    /// checkout's, where its advisor would read one, and where its sweep works on a commit's; one whose steps make none of them is not asked, however deep the repository. Red where the copies are
    /// counted only of a run that makes an agent: the work is paid, and then the copy is refused.
    /// </summary>
    [Theory]
    [InlineData("type: test", false, "rerun")]
    [InlineData("type: build", true, "advisor-tests-9")]
    [InlineData("type: check-mutations\n    base: HEAD", false, "sweep-_00000000000000000000000000000000")]
    [InlineData("type: build", false, null)]
    [InlineData("type: check-mutations", false, null)]
    public void ARunOfNoAgent_IsAskedOfTheCopiesItsStepsMake_AndOfNoOther(string step, bool advised, string? deepest)
    {
        var definition = Parse($"""
            name: flow{(advised ? "\nadvisor:\n  agent: advisor\n  prompt: recommend.md\n  tier: best" : string.Empty)}
            steps:
              - name: work
                {step}
            """);
        var config = new HarnessConfig { Worktrees = new WorktreeSettings { PathLimit = 5000 } };
        var root = Path.Combine(Path.GetTempPath(), new string('r', 250));

        var refused = FlowRunPaths.RefusalAtStart(new PathBudget(new HostPlatform()), new HarnessContext(new HarnessLayout(root, root), config), "r1", definition, PlatformNames.Windows, PathReserves.None, submodule: "modules/lib");

        if (deepest is null)
        {
            Assert.Null(refused);
            return;
        }

        var place = System.Text.RegularExpressions.Regex.Match(refused!, "and '([^']+)' would be ").Groups[1].Value;
        var tree = Path.GetFileName(place[..place.IndexOf(Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar, StringComparison.Ordinal)]);

        Assert.Equal((deepest.Length, deepest[..5]), (tree.Length, tree[..5]));
    }

    /// <summary>
    /// A copy whose builds would be too deep and that no step of the work needs refuses no start: the run says so as it begins, each copy by its name and its length, with what it does without it. Where each
    /// fits, and where no step can make one, nothing is said. Red where the run tells it only after the tests ran.
    /// </summary>
    [Fact]
    public void ACopyTooDeepForItsBuilds_IsToldAsTheRunStarts_AndRefusesNothing()
    {
        var platform = new HostPlatform();
        var layout = new HarnessLayout(Path.Combine(Path.GetTempPath(), "repo"), Path.Combine(Path.GetTempPath(), "repo"));
        var reserves = TestReserves.Of(new WorktreeSettings());
        var leg = new LegConfig { Os = platform.PlatformKey, Processor = "x64", Toolchain = "gcc", Config = "Debug" };
        HarnessContext Limited(int limit) => new(layout, new() { Legs = new Dictionary<string, LegConfig>(StringComparer.Ordinal) { ["local"] = leg }, Worktrees = new WorktreeSettings { PathLimit = limit } });
        IReadOnlyList<string> Told(string type, bool advised, int limit) => FlowRunPaths.WarningsAtStart(
            new PathBudget(platform), Limited(limit), "r1", Parse($"name: flow\n{(advised ? "advisor:\n  agent: advisor\n  prompt: recommend.md\n  tier: best\n" : string.Empty)}steps:\n  - name: work\n    type: {type}\n"), platform.PlatformKey, reserves);

        var both = Told("test", advised: true, 40);
        var run = OrchestratorLayout.Of(layout, "r1");

        Assert.Equal(2, both.Count);
        Assert.StartsWith($"run 'r1' of 'flow' goes on, but the copy its red tests are run again in is too deep for a build on this machine: '{run.RerunCopy(agent: null)}'", both[0], StringComparison.Ordinal);
        Assert.EndsWith(" Until it fits, such a test is left untold, and its step ends red.", both[0], StringComparison.Ordinal);
        Assert.StartsWith($"run 'r1' of 'flow' goes on, but the worktree its advisor runs tests in is too deep for a build on this machine: '{run.AdvisorTests(OrchestratorLayout.AskingAtOnce)}'", both[1], StringComparison.Ordinal);
        Assert.EndsWith(" Until it fits, the advisor is told why and answers without them.", both[1], StringComparison.Ordinal);
        Assert.Empty(Told("test", advised: true, 5000));
        Assert.Empty(Told("build", advised: false, 40));
    }

    /// <summary>
    /// A run's start is held to the path budget of the legs this machine runs that its leg steps may name, under its
    /// deepest agent's worktree: refused by a sentence naming that worktree where it passes the limit. A leg that works
    /// in its tree rather than a copy keeps no copy to count, and its build in the tree is counted as the worktree's own
    /// check counts it; a file the tree holds is counted where it lies.
    /// </summary>
    [Fact]
    public void ARunsStartIsHeldToThePathBudgetOfItsLegSteps()
    {
        var platform = new HostPlatform();
        var layout = new HarnessLayout(Path.Combine(Path.GetTempPath(), "repo"), Path.Combine(Path.GetTempPath(), "repo"));
        var definition = Parse("""
            name: flow
            steps:
              - name: make
                type: create-agent
                agent: worker.md
              - name: build
                type: build
                in: make
            """);
        var reserves = TestReserves.Of(new WorktreeSettings());
        // Its os written in another case is this machine's all the same, as the configuration's check reads it.
        var leg = new LegConfig { Os = platform.PlatformKey.ToUpperInvariant(), Processor = "x64", Toolchain = "gcc", Config = "Debug", LocalCopy = true };
        HarnessConfig Limited(int limit) => new() { Legs = new Dictionary<string, LegConfig>(StringComparer.Ordinal) { ["local"] = leg }, Worktrees = new WorktreeSettings { PathLimit = limit } };
        var config = Limited(40);

        var refusal = FlowRunPaths.RefusalAtStart(new PathBudget(platform), new HarnessContext(layout, config), "r1", definition, platform.PlatformKey, reserves);
        var (inCopy, tree, _, _) = FlowRunPaths.AtStart(new PathBudget(platform), new HarnessContext(layout, config), "r1", definition, platform.PlatformKey, reserves)!;

        Assert.NotNull(refusal);
        Assert.StartsWith("run 'r1' of 'flow' would work in paths too long for this machine - the deepest of its agents' worktrees with the copies and workers its leg steps keep inside it: ", refusal, StringComparison.Ordinal);
        Assert.EndsWith(" Nothing was made.", refusal, StringComparison.Ordinal);
        Assert.Contains($"'{tree}'", refusal, StringComparison.Ordinal);
        Assert.Null(FlowRunPaths.RefusalAtStart(new PathBudget(platform), new HarnessContext(layout, Limited(2000)), "r1", definition, platform.PlatformKey, reserves));

        // A limit the reserve alone passes names the longest reserve that fits, and a run counted by it fits.
        var near = new HarnessContext(layout, Limited(inCopy.RequiredLength - 9));
        var mended = FlowRunPaths.RefusalAtStart(new PathBudget(platform), near, "r1", definition, platform.PlatformKey, reserves);

        Assert.EndsWith(
            " 163 of those characters are worktrees.pathBudgetReserve, the longest path a build makes below its build directory: where no build of "
            + "yours makes one longer than 153, set it to 153 in config.json, and this fits. Nothing was made.",
            mended,
            StringComparison.Ordinal);
        Assert.True(FlowRunPaths.AtStart(new PathBudget(platform), near, "r1", definition, platform.PlatformKey, reserves.With(153))!.Result.IsWithinBudget);
        Assert.False(FlowRunPaths.AtStart(new PathBudget(platform), near, "r1", definition, platform.PlatformKey, reserves.With(154))!.Result.IsWithinBudget);

        var inTree = Limited(40);
        inTree.Legs["local"] = new LegConfig { Os = platform.PlatformKey, Processor = "x64", Toolchain = "gcc", Config = "Debug" };
        var (alone, _, _, _) = FlowRunPaths.AtStart(new PathBudget(platform), new HarnessContext(layout, inTree), "r1", definition, platform.PlatformKey, reserves)!;

        // A leg working in its tree keeps no copy to count, and builds in the tree: one separator, build/<variant>/, and
        // the reserve below that.
        var variant = VariantKey.For(inTree, inTree.Legs["local"], platform.PlatformKey);
        Assert.True(alone.RequiredLength < inCopy.RequiredLength, "a leg working in its tree keeps no copy to count");
        Assert.Equal(
            Path.TrimEndingDirectorySeparator(tree).Length + 1 + "build".Length + 1 + variant.DirectoryName.Length + 1 + TestReserves.Longest + inTree.Worktrees.PathBudgetMargin,
            alone.RequiredLength);

        // A step that keeps a shard form runs legs too, whichever one its expression yields.
        var keeping = Parse("""
            name: flow
            steps:
              - name: make
                type: create-agent
                agent: worker.md
              - name: keep
                type: shard-form
                in: made
                leg: 'input.leg'
                shards: '2'
                form: 'input.form'
            """);
        Assert.Equal(inCopy.RequiredLength, FlowRunPaths.AtStart(new PathBudget(platform), new HarnessContext(layout, config), "r1", keeping, platform.PlatformKey, reserves)!.Result.RequiredLength);

        // A file the tree holds is counted as it lies below the tree: its path after one separator - alone where no leg
        // builds on this machine, and where one does only as it is the deeper.
        var bare = Limited(40);
        bare.Legs.Clear();
        var (written, _, _, _) = FlowRunPaths.AtStart(new PathBudget(platform), new HarnessContext(layout, bare), "r1", definition, platform.PlatformKey, reserves, written: 10)!;
        var (deeper, _, _, _) = FlowRunPaths.AtStart(new PathBudget(platform), new HarnessContext(layout, inTree), "r1", definition, platform.PlatformKey, reserves, written: 1000)!;
        Assert.Equal(Path.TrimEndingDirectorySeparator(tree).Length + 1 + 10 + bare.Worktrees.PathBudgetMargin, written.RequiredLength);
        Assert.Equal(Path.TrimEndingDirectorySeparator(tree).Length + 1 + 1000 + inTree.Worktrees.PathBudgetMargin, deeper.RequiredLength);
    }

    /// <summary>
    /// The deepest worktree a run's start is reckoned from is named by the cap that governs the steps making its agents: that
    /// of the use they are steps of, in the place of the run's own. Where none makes one no worktree is reckoned, and no other tree: the run is asked for none.
    /// </summary>
    /// <param name="type">The used workflow's one step.</param>
    /// <param name="name">The name the worktree is reckoned by.</param>
    [Theory]
    [InlineData("create-agent\n    agent: worker.md", "a99")]
    [InlineData("orient", null)]
    public void ARunsStart_IsReckonedByTheCapThatGovernsTheStepsMakingItsAgents(string type, string? name)
    {
        var platform = new HostPlatform();
        var layout = new HarnessLayout(Path.Combine(Path.GetTempPath(), "repo"), Path.Combine(Path.GetTempPath(), "repo"));
        var definition = WorkflowResolver.Resolve(
            Parse("name: flow\nsteps:\n  - name: items\n    use: ./pipeline/pipeline.yml\n    useParentLimits: false\n"),
            "flow",
            path => path == "flow/pipeline/pipeline.yml" ? $"name: pipeline\nmaxInstances: 50\nsteps:\n  - name: make\n    type: {type}\n" : null).Definition;

        Assert.Equal(name, Path.GetFileName(FlowRunPaths.AtStart(new PathBudget(platform), new HarnessContext(layout, new HarnessConfig()), "r1", definition, platform.PlatformKey, PathReserves.None)?.Tree));
    }

    /// <summary>
    /// A session's release that cannot read the run's state back as it takes its mark back still says the request this
    /// process left handed to the session - from what its records carried as they closed - never leaves it unsaid; one
    /// handed to another process is never said as this session's.
    /// </summary>
    [Fact]
    public async Task AReleaseThatCannotReadTheStateBack_SaysTheRequestThisProcessLeftHanded()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var files = new Untellable(harness.FileSystem);
        var store = new OrchestrationStore(files, harness.Output);
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(store, files, harness.Identity, harness.GitClient, harness.Platform);
        var (run, _, owner) = await sessions.CreateAsync(layout, Definition(), () => ChildSweep.None, FlowService.RunCommand, InputGround(layout), cancellationToken: Token);
        var handed = new FlowHanded(new FlowStopFile(1, Stop: new FlowStopStop(DateTimeOffset.UnixEpoch)), owner, Polled: true);
        var runOwner = new FlowRunOwner(store, harness.Identity);
        files.File = run.FlowFile;

        Assert.Equal(new FlowRunLet(null, null, FlowHandedFate.InState(handed)), runOwner.Release(run, handed));
        Assert.Null(store.ReadOwner(run));

        store.WriteOwner(run, owner);
        Assert.Equal(new FlowRunLet(null, null, FlowHandedFate.None), runOwner.Release(run, handed with { To = owner with { ProcessId = Dying } }));
    }

    /// <summary>A file system that cannot tell whether one file is there, once it is named: every look at it fails, as a file another process holds does.</summary>
    private sealed class Untellable(DssHarness.Core.FileSystem.IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>The file no look can tell of; none where null.</summary>
        public string? File { get; set; }

        public override DssHarness.Core.FileSystem.PathKind KindOf(string path)
            => File is not null && string.Equals(Path.GetFullPath(path), Path.GetFullPath(File), StringComparison.OrdinalIgnoreCase)
                ? throw new IOException($"The process cannot access the file '{path}' because it is being used by another process.")
                : base.KindOf(path);
    }

    /// <summary>
    /// A file system whose first whole write of <paramref name="file"/> after <paramref name="removed"/> is deleted fails, as
    /// a full disk's does: once, every write before and after it made.
    /// </summary>
    private sealed class FullOnceRemoved(DssHarness.Core.FileSystem.IFileSystem inner, string removed, string file) : PassThroughFileSystem(inner)
    {
        /// <summary>Whether the next write of the file fails.</summary>
        private bool _failing;

        public override void DeleteFile(string path)
        {
            base.DeleteFile(path);
            _failing |= string.Equals(Path.GetFullPath(path), Path.GetFullPath(removed), StringComparison.OrdinalIgnoreCase);
        }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (_failing && string.Equals(Path.GetFullPath(path), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase))
            {
                _failing = false;
                throw new IOException($"{FullUnder.Said}.");
            }

            base.WriteAtomic(path, write, cancellationToken);
        }
    }

    /// <summary>A file system whose deletion of one file fails, as a file another process keeps open does, until it is let delete it.</summary>
    private sealed class Undeletable(DssHarness.Core.FileSystem.IFileSystem inner, string file) : PassThroughFileSystem(inner)
    {
        /// <summary>Whether the file is deleted as it is again.</summary>
        public bool Deleting { get; set; }

        /// <summary>What a test does as the file is deleted, before it goes; nothing where none is given.</summary>
        public Action? AsDeleted { get; set; }

        public override void DeleteFile(string path)
        {
            var named = string.Equals(Path.GetFullPath(path), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase);

            if (!Deleting && named)
            {
                throw new IOException($"The process cannot access the file '{path}' because it is being used by another process.");
            }

            if (named)
            {
                AsDeleted?.Invoke();
            }

            base.DeleteFile(path);
        }
    }

    /// <summary>A runner that answers every step as asked.</summary>
    private sealed class Runner : IFlowStepRunner
    {
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
            => Task.FromResult(FlowStepResult.Ended(passed: true, 0));

        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
            => Task.FromResult<string?>(null);
    }

    /// <summary>The facts every run of these tests asks of its runners.</summary>
    private sealed class Facts : IFlowRunnerFacts
    {
        public bool WritesTree(string runner) => false;
    }
}
