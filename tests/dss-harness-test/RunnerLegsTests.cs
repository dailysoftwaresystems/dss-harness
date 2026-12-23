using DssHarness.Core.Application;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Runs;
using Microsoft.Extensions.DependencyInjection;

namespace DssHarness.Tests;

/// <summary>
/// run's use case, in process: every refusal it makes before any leg is placed or any host is measured - a runner
/// nobody declared, a manual step of a runner with no action, a runner or a run check that writes the tree where a leg
/// would work in a copy, --local-copy with --in-place, and an input with no value or one it refuses - each with nothing
/// run and no run kept; and the run checks a leg's run gives its checks' runners, to any depth.
/// </summary>
public sealed partial class RunnerLegsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A run given where to read its runner's action from - a leg tool's, the commit the tree's HEAD named as a leg tool's
    /// call began, before its check (CommittedHarness), as its copy in the run's own place holds it - reads it there, never the tree's actions
    /// directory: an action that commit holds none of refuses the run, naming the commit's file - never the call's records
    /// copy - nothing placed. Red where the run plans by the tree's (RunnerLegs.StepsAsync), or names the copy
    /// (CommittedHarness.Named).
    /// </summary>
    [Fact]
    public async Task ARunGivenHowToReadItsAction_ReadsItSo_NeverTheTreesFile()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (inspector, record) = await CompilingAsync(temp, harness);
        var committed = temp.Combine("committed");
        var read = new JsonConfigStore(harness.FileSystem).Load(temp.Combine(".harness-config", "config.json"));
        var held = CommittedHarness.Of(temp.Path, "c0", committed, read, read.Worktrees.Root, PathCase.Compared);
        Directory.CreateDirectory(held.ActionsDirectory);

        var refused = await RefusedAsync(harness, Sources(temp, 43) with { Committed = held }, inspector, record);

        Assert.Equal(
            (HarnessExit.ConfigInvalid, $"1 runner action(s) could not be read:{Environment.NewLine}  - predefined runner 'compile': 'c0:.harness-config/runner/actions/compile/compile.yml' does not exist."),
            (refused.ExitCode, refused.Message));
        NeverPlaced(temp, harness, inspector, record);
    }

    /// <summary>
    /// A run given the commit its configuration is read from - a leg tool's, the commit the tree's HEAD named as a leg tool's
    /// call began, before its check (CommittedHarness) - reads it as that commit holds it, never
    /// the tree's file: a runner the tree's file declares, as a write after the check would, and the commit's does not, is
    /// none, refused naming the runners the commit declares, nothing run.
    /// </summary>
    [Fact]
    public async Task ARunGivenHowToReadItsConfiguration_ReadsItSo_NeverTheTreesFile()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeHarnessAsync(temp.Path, Token, Config(harness));
        var committed = Config(harness);
        committed.PredefinedRunners.Remove("format");

        var refused = await RefusedAsync(harness, new RunnerLegsRequest { Directory = temp.Path, Runner = "format", Committed = CommittedHarness.Of(temp.Path, "c0", temp.Combine("committed"), committed, committed.Worktrees.Root, PathCase.Compared) });

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal("'format' is not declared under predefinedRunners. Declared: probe.", refused.Message);
        NothingWasRun(temp);
    }

    /// <summary>
    /// A runner named blank is a runner nobody declared: a usage error naming what predefinedRunners declares, as any
    /// other name nobody declared is - never a defect of the tool.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("nobody")]
    public async Task ARunnerNobodyDeclared_IsAUsageError_NamingTheRunnersDeclared(string runner)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeHarnessAsync(temp.Path, Token, Config(harness));

        var refused = await RefusedAsync(harness, new RunnerLegsRequest { Directory = temp.Path, Runner = runner });

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal($"'{runner}' is not declared under predefinedRunners. Declared: format, probe.", refused.Message);
        NothingWasRun(temp);
    }

    /// <summary>A manual step of a runner that runs phases of its own names nothing it could run: a usage error.</summary>
    [Fact]
    public async Task AManualStepOfARunnerWithPhases_IsAUsageError()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeHarnessAsync(temp.Path, Token, Config(harness));

        var refused = await RefusedAsync(harness, new RunnerLegsRequest { Directory = temp.Path, Runner = "probe", ManualSteps = ["look"] });

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal(
            $"Runner 'probe' runs phases of its own, and only an action's steps can be manual, so {StepSelection.Option} names nothing it could run.",
            refused.Message);
        NothingWasRun(temp);
    }

    /// <summary>
    /// A runner that writes the tree is refused for --local-copy, a usage error, and for a leg another machine would run,
    /// refused: the copy there is what the next sync makes the tree again.
    /// </summary>
    [Fact]
    public async Task ARunnerThatWritesTheTree_IsRefusedForLocalCopy_AndForALegAnotherMachineWouldRun()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeHarnessAsync(temp.Path, Token, Config(harness));

        var askedForACopy = await RefusedAsync(harness, new RunnerLegsRequest { Directory = temp.Path, Runner = "format", LegNames = ["native"], LocalCopy = true });
        var onAHost = await RefusedAsync(harness, new RunnerLegsRequest { Directory = temp.Path, Runner = "format", LegNames = ["there"] });

        Assert.Equal(HarnessExit.UsageError, askedForACopy.ExitCode);
        Assert.Equal(
            "Runner 'format' writes the tree (writesTree), which --local-copy would have it write in a copy. Leave --local-copy out.",
            askedForACopy.Message);
        Assert.Equal(HarnessExit.Refused, onAHost.ExitCode);
        Assert.Equal(
            "Runner 'format' writes the tree (writesTree), and leg 'there' would work in a copy of it on ssh vps, which the next sync "
                + "makes the tree again. Nothing was run. Run it on a leg this machine runs itself.",
            onAHost.Message);
        NothingWasRun(temp);
    }

    /// <summary>
    /// A run check's runner that writes the tree is refused wherever the leg it checks would work in a copy: in a copy of
    /// its own, as its localCopy key says; on a host; and with --local-copy, a usage error.
    /// </summary>
    [Fact]
    public async Task ARunCheckWhoseRunnerWritesTheTree_IsRefusedWhereverItsLegWouldWorkInACopy()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeHarnessAsync(temp.Path, Token, Config(harness, checkedByFormat: true));

        var inACopy = await RefusedAsync(harness, new RunnerLegsRequest { Directory = temp.Path, Runner = "probe", LegNames = ["native"] });
        var onAHost = await RefusedAsync(harness, new RunnerLegsRequest { Directory = temp.Path, Runner = "probe", LegNames = ["there"] });
        var askedForACopy = await RefusedAsync(harness, new RunnerLegsRequest { Directory = temp.Path, Runner = "probe", LegNames = ["there"], LocalCopy = true });

        Assert.Equal(HarnessExit.Refused, inACopy.ExitCode);
        Assert.Equal(
            "Run check 'format' of runner 'probe' writes the tree (writesTree), and leg 'native' would work in a copy of it, as its own "
                + "localCopy key or the repository's default says. Nothing was run. Run it with --in-place.",
            inACopy.Message);
        Assert.Equal(HarnessExit.Refused, onAHost.ExitCode);
        Assert.Equal(
            "Run check 'format' of runner 'probe' writes the tree (writesTree), and leg 'there' would work in a copy of it on ssh vps, "
                + "which the next sync makes the tree again. Nothing was run. Run it on a leg this machine runs itself.",
            onAHost.Message);
        Assert.Equal(HarnessExit.UsageError, askedForACopy.ExitCode);
        Assert.Equal(
            "Run check 'format' of runner 'probe' writes the tree (writesTree), which --local-copy would have it write in a copy. "
                + "Leave --local-copy out.",
            askedForACopy.Message);
        NothingWasRun(temp);
    }

    /// <summary>
    /// --local-copy with --in-place is a usage error for a run too, made once the runner it names is read - whether that
    /// runner writes the tree is part of where its legs work - and so after its configuration, which an empty directory
    /// refuses first.
    /// </summary>
    [Fact]
    public async Task LocalCopyAndInPlaceTogether_AreAUsageError_OnceTheRunnerIsRead()
    {
        using var temp = new TempDirectory();
        using var empty = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeHarnessAsync(temp.Path, Token, Config(harness));

        var refused = await RefusedAsync(harness, new RunnerLegsRequest { Directory = temp.Path, Runner = "probe", LegNames = ["native"], LocalCopy = true, InPlace = true });
        var unread = await RefusedAsync(harness, new RunnerLegsRequest { Directory = empty.Path, Runner = "probe", LocalCopy = true, InPlace = true });

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal("--local-copy and --in-place say opposite things about where this run's own legs work. Give one.", refused.Message);
        LegUseCases.IsTheConfigurationsRead(unread, empty);
        NothingWasRun(temp);
    }

    /// <summary>
    /// A value its input refuses - 43 sources where the action takes at most 32, the consumer's case - is refused before
    /// any leg is placed: no host measured, no run kept, and the heavy-leg slot this machine's only one is held by
    /// another run never waited for, as a usage error naming the input, where its value came from and why.
    /// </summary>
    [Fact]
    public async Task AValueItsInputRefuses_IsRefusedBeforeAnyLegIsPlaced_NeverWaitingForTheSlotAnotherRunHolds()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (inspector, record) = await CompilingAsync(temp, harness);

        var refused = await RefusedAsync(harness, Sources(temp, 43), inspector, record);

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal(
            $"'{await ActionPathAsync(temp, harness)}' declares what its inputs take, and this run's are not that: input 'sources', "
                + "given with --input, holds 43 item(s) parted by white space, and it takes at most 32. Nothing was run.",
            refused.Message);
        NeverPlaced(temp, harness, inspector, record);
    }

    /// <summary>
    /// An agent's values are held to more before any leg is placed, by the same rule: a value for an input this machine's
    /// .env supplies is refused naming the input, nothing placed; the same value a person gives stands over the .env's, as it
    /// always did, and goes on to wait for its slot.
    /// </summary>
    [Fact]
    public async Task AnAgentsValueForAnInputTheEnvSupplies_IsRefusedBeforeAnyLegIsPlaced_APersonsGoesOn()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (inspector, record) = await CompilingAsync(temp, harness);
        temp.WriteFile(Path.Combine(".harness-config", "runner", ".env", "a.env"), "sources=a.c\n");

        var refused = await RefusedAsync(harness, GivenBy(Sources(temp, 2), InputsGivenBy.Agent), inspector, record);

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal(
            $"'{await ActionPathAsync(temp, harness)}' declares what its inputs take, and this run's are not that: input 'sources', "
                + "given by an agent's call, is one the runner's .env supplies, which an agent's call never overrides: leave it out "
                + "of the call. Nothing was run.",
            refused.Message);
        NeverPlaced(temp, harness, inspector, record);

        await using var services = Services(harness, inspector, record);
        var person = await services.GetRequiredService<IRunnerLegs>().RunAsync(Sources(temp, 2), RunId.New(), Token);

        Assert.Equal(LegExit.NotAdmitted, person.ExitCode);
    }

    /// <summary>
    /// A workflow's run step's value read from what an agent produced is held as an agent's call's is, before any leg is
    /// placed: one for an input this machine's .env supplies is refused in the step's words, nothing placed; the same value
    /// the step read from the person's own configuration stands over the .env's, as a person's does, and goes on to wait for
    /// its slot.
    /// </summary>
    [Fact]
    public async Task ARunStepsValueAnAgentProduced_ForAnInputTheEnvSupplies_IsRefusedBeforeAnyLegIsPlaced_AConfiguredOneGoesOn()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (inspector, record) = await CompilingAsync(temp, harness);
        temp.WriteFile(Path.Combine(".harness-config", "runner", ".env", "a.env"), "sources=a.c\n");

        var refused = await RefusedAsync(harness, GivenBy(Sources(temp, 2), InputsGivenBy.Step, "sources"), inspector, record);

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal(
            $"'{await ActionPathAsync(temp, harness)}' declares what its inputs take, and this run's are not that: input 'sources', "
                + "read by the run step's inputs from what an agent produced, is one the runner's .env supplies, which a value an "
                + "agent produced never overrides: give it none in the step's inputs. Nothing was run.",
            refused.Message);
        NeverPlaced(temp, harness, inspector, record);

        await using var services = Services(harness, inspector, record);
        var configured = await services.GetRequiredService<IRunnerLegs>().RunAsync(GivenBy(Sources(temp, 2), InputsGivenBy.Step), RunId.New(), Token);

        Assert.Equal(LegExit.NotAdmitted, configured.ExitCode);
    }

    /// <summary>
    /// A commit an agent's call names by the start of its id - alone, and each of a list of them - is resolved once, in the
    /// tree the run is started in, and every leg is handed that commit's full id (InputCommits.GivenAsync, which
    /// RunnerLegs asks), so no leg - a host's shallow copy among them - reads the start against a history of its own; one
    /// that begins the id of no commit there is refused before any leg is placed, naming the commit and the tree.
    /// </summary>
    [Fact]
    public async Task AnAgentsCommitStart_IsResolvedOnceForTheRun_EveryLegHandedItsFullId_AndOneNoCommitBegins_IsRefusedBeforeAnyLegIsPlaced()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (inspector, record) = await CompilingAsync(temp, harness);
        await harness.CommitAllAsync(temp.Path, "base", Token);
        var head = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token);
        var root = (await harness.ContextLoader.LoadAsync(temp.Path, Token)).Layout.RepositoryRoot;
        var vetted = new VettedRuns();

        RunnerLegsRequest Given(string commit) => Sources(temp, 0) with
        {
            Runner = "compile-commits",
            Inputs = ActionKit.ByAnAgent(new Dictionary<string, string> { ["base"] = commit, ["tips"] = $"{head![..8]} {head}" }),
        };

        var refused = await RefusedAsync(harness, Given("abcdef12"), inspector, record);

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal(
            $"'{await ActionPathAsync(temp, harness, "commits")}' declares what its inputs take, and this run's are not that: input "
                + $"'base' names the commit 'abcdef12' in the tree at '{root}', which begins the id of no commit the repository holds. "
                + "Nothing was run.",
            refused.Message);
        NeverPlaced(temp, harness, inspector, record);

        await using var services = Services(harness, inspector, record, vetted);
        var ran = await services.GetRequiredService<IRunnerLegs>().RunAsync(Given(head![..7]), RunId.New(), Token);

        Assert.Equal(LegExit.NotAdmitted, ran.ExitCode);
        Assert.Equal(
            [("native", $"base={head} tips={head} {head}")],
            vetted.Vetted.Select(request => (request.Leg, string.Join(' ', request.Inputs.Values.OrderBy(input => input.Key, StringComparer.Ordinal).Select(input => $"{input.Key}={input.Value}")))));
    }

    /// <summary>
    /// A name one step of the action declares a commit and another a name keeps its value as given (InputCommits.GivenAsync):
    /// every leg is handed the start of the id the call gave, each resolving it where it runs, since a full id would change
    /// what the other step is given.
    /// </summary>
    [Fact]
    public async Task ANameOneStepTakesAsACommitAndAnotherAsAName_IsHandedEveryLegAsGiven()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (inspector, record) = await CompilingAsync(temp, harness);

        temp.WriteFile(
            Path.Combine(".harness-config", "runner", "actions", "commits", "commits.yml"),
            """
            steps:
              - name: measure
                heavy: true
                inputs:
                  base:
                    kind: commit
                run:
                  - [tools/measure, '{base}']
              - name: label
                inputs:
                  base:
                    kind: name
                run:
                  - [tools/label, '{base}']
            """);
        await harness.CommitAllAsync(temp.Path, "base", Token);

        var head = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token);
        var vetted = new VettedRuns();

        await using var services = Services(harness, inspector, record, vetted);
        var ran = await services.GetRequiredService<IRunnerLegs>().RunAsync(
            Sources(temp, 0) with
            {
                Runner = "compile-commits",
                Inputs = ActionKit.ByAnAgent(new Dictionary<string, string> { ["base"] = head![..7] }),
            },
            RunId.New(),
            Token);

        Assert.Equal(LegExit.NotAdmitted, ran.ExitCode);
        Assert.Equal([("native", $"base={head[..7]}")], vetted.Vetted.Select(request => (request.Leg, string.Join(' ', request.Inputs.Values.Select(input => $"{input.Key}={input.Value}")))));
    }

    /// <summary>
    /// A path an agent's call gives is asked of the agent's own policy as its input declares it - here a write - before any
    /// leg is placed, by the place tables the caller hands the run with its values (InputsGiven.Agent): one it refuses is refused naming the
    /// path and why, nothing placed.
    /// </summary>
    [Fact]
    public async Task AnAgentsPathItsPolicyRefuses_IsRefusedBeforeAnyLegIsPlaced()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (inspector, record) = await CompilingAsync(temp, harness);
        var asked = new List<(string, PathAccess)>();

        string? Places(string path, PathAccess access)
        {
            asked.Add((path, access));
            return "it is a place the policy keeps";
        }

        var refused = await RefusedAsync(
            harness,
            Sources(temp, 2) with
            {
                Runner = "compile-pathed",
                Inputs = InputsGiven.Agent(new Dictionary<string, string> { ["report"] = "out/report.json" }, Places),
            },
            inspector,
            record);

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal(
            $"'{await ActionPathAsync(temp, harness, "pathed")}' declares what its inputs take, and this run's are not that: input 'report', "
                + "given by an agent's call, names 'out/report.json', which the agent may not write: it is a place the policy keeps. Nothing was run.",
            refused.Message);
        Assert.Equal([("out/report.json", PathAccess.Write)], asked);
        NeverPlaced(temp, harness, inspector, record);
    }

    /// <summary>
    /// A runner that names its legs runs on them alone: a leg named beside them - with --legs, and in an agent's call alike,
    /// one request - is refused before any leg is placed, naming the runner's own and every leg outside them, nothing run.
    /// </summary>
    [Fact]
    public async Task ALegOutsideTheLegsARunnerNames_IsRefusedBeforeAnyLegIsPlaced()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (inspector, record) = await CompilingAsync(temp, harness);

        var refused = await RefusedAsync(harness, Sources(temp, 2) with { LegNames = ["NATIVE", "there"] }, inspector, record);

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal(
            "Runner 'compile' runs on its own legs alone (native), and 'there' is not among them. Nothing was run. Name legs "
                + "among its own, or none to run them all.",
            refused.Message);
        NeverPlaced(temp, harness, inspector, record);
    }

    /// <summary>
    /// A value for an input no step of the run reads is refused before any leg is placed, in the words of who gave it:
    /// --input, an agent's run_runner call's inputs, or a workflow's run step's - never an option the call or the step does
    /// not type.
    /// </summary>
    [Theory]
    [InlineData(InputsGivenBy.Person, "--input names")]
    [InlineData(InputsGivenBy.Agent, "the run_runner call's inputs name")]
    [InlineData(InputsGivenBy.Step, "the run step's inputs name")]
    public async Task AValueForAnInputNoStepReads_IsRefusedBeforeAnyLegIsPlaced_InItsGiversWords(InputsGivenBy givenBy, string naming)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (inspector, record) = await CompilingAsync(temp, harness);

        var refused = await RefusedAsync(
            harness,
            Sources(temp, 2) with { Inputs = ActionKit.GivenBy(givenBy, new Dictionary<string, string> { ["depth"] = "3" }) },
            inspector,
            record);

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal(
            $"{naming} 'depth', which '{await ActionPathAsync(temp, harness)}' does not declare under inputs; it declares sources.",
            refused.Message);
        NeverPlaced(temp, harness, inspector, record);
    }

    /// <summary>
    /// Whether a run writes the tree is decided here alone, by the configuration its legs run with: a caller that says what
    /// it lets a writer do is asked of each that writes - the runner itself, or a run check of it - before any leg is placed
    /// and before the command's own refusals of where a writer would work, and what it refuses refuses the run, as a
    /// refusal, nothing run.
    /// </summary>
    [Fact]
    public async Task AWriterOfTheTree_IsAskedOfItsCaller_ByTheDeclarationTheLegsRunWith_AndItsRefusalRefusesTheRun()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeHarnessAsync(temp.Path, Token, Config(harness, checkedByFormat: true));
        var asked = new List<string>();

        string? Refuse(string who)
        {
            asked.Add(who);
            return $"{who} may not write here. Nothing was run.";
        }

        var own = await RefusedAsync(harness, new RunnerLegsRequest { Directory = temp.Path, Runner = "format", LegNames = ["native"], LocalCopy = true, WritesTheTree = Refuse });
        var check = await RefusedAsync(harness, new RunnerLegsRequest { Directory = temp.Path, Runner = "probe", LegNames = ["there"], WritesTheTree = Refuse });

        Assert.Equal((HarnessExit.Refused, "the runner 'format' may not write here. Nothing was run."), (own.ExitCode, own.Message));
        Assert.Equal((HarnessExit.Refused, "the run check 'format' of the runner 'probe' may not write here. Nothing was run."), (check.ExitCode, check.Message));
        Assert.Equal(["the runner 'format'", "the run check 'format' of the runner 'probe'"], asked);
        NothingWasRun(temp);
    }

    /// <summary>
    /// A writer its caller lets works in the tree itself - the command's own refusal of a copy never made, for the caller
    /// decided where it works - and a runner that writes nothing is never asked about.
    /// </summary>
    [Fact]
    public async Task AWriterItsCallerLets_WorksInTheTree_AndARunnerThatWritesNothingIsNeverAsked()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (inspector, record) = await CompilingAsync(temp, harness);
        var asked = new List<string>();

        string? Let(string who)
        {
            asked.Add(who);
            return null;
        }

        await using var services = Services(harness, inspector, record);
        var legs = services.GetRequiredService<IRunnerLegs>();

        var written = await legs.RunAsync(Sources(temp, 2) with { Runner = "compile-writing", InPlace = false, LocalCopy = true, WritesTheTree = Let }, RunId.New(), Token);
        var plain = await legs.RunAsync(Sources(temp, 2) with { InPlace = false, WritesTheTree = Let }, RunId.New(), Token);

        Assert.Equal((LegExit.NotAdmitted, LegExit.NotAdmitted), (written.ExitCode, plain.ExitCode));
        Assert.Equal(["the runner 'compile-writing'"], asked);
    }

    /// <summary>
    /// A required input with no value anywhere is refused before any leg is placed too, naming where a value could have
    /// come from - with this machine's .env, which the leg this machine runs reads, and as the run's giver gives one: a
    /// person with --input, an agent's call in its run_runner call's inputs - rather than once the leg had waited for its
    /// slot and its runner started.
    /// </summary>
    [Theory]
    [InlineData(InputsGivenBy.Person, "with --input")]
    [InlineData(InputsGivenBy.Agent, "in the run_runner call's inputs")]
    public async Task ARequiredInputWithNoValue_IsRefusedBeforeAnyLegIsPlaced(InputsGivenBy givenBy, string way)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (inspector, record) = await CompilingAsync(temp, harness);

        var refused = await RefusedAsync(harness, GivenBy(Sources(temp, 2), givenBy) with { Runner = "compile-rooted" }, inspector, record);

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal(
            $"'{await ActionPathAsync(temp, harness, "rooted")}' requires input(s) root, and none was given {way}, found in "
                + $"{(await harness.ContextLoader.LoadAsync(temp.Path, Token)).Layout.RunnerEnvDirectory} or declared as a default, "
                + "so its steps would run with nothing where a value belongs. Nothing was run.",
            refused.Message);
        NeverPlaced(temp, harness, inspector, record);
    }

    /// <summary>
    /// What the steps of every system a run reaches find is said once: a run of legs this machine runs and another machine
    /// runs resolves the same steps for each - by this machine's .env for its own, by none for the other's - and each finds
    /// the same required input with no value and the same value its input refuses, each named once in the one refusal,
    /// before any leg is placed. Red where what each system's steps found is said again (RunnerLegs.RequireInputsAsync's
    /// set of what was said, a missing name's and a refusal's kept apart).
    /// </summary>
    [Fact]
    public async Task WhatTheStepsOfEverySystemReachedFind_IsSaidOnce()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (inspector, record) = await CompilingAsync(temp, harness);
        var path = await ActionPathAsync(temp, harness, "rooted");

        var refused = await RefusedAsync(harness, Sources(temp, 33) with { Runner = "compile-rooted" }, inspector, record);

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal(
            $"'{path}' requires input(s) root, and none was given with --input, found in "
                + $"{(await harness.ContextLoader.LoadAsync(temp.Path, Token)).Layout.RunnerEnvDirectory} or declared as a default, "
                + $"so its steps would run with nothing where a value belongs. '{path}' declares what its inputs take, and this run's "
                + "are not that: input 'sources', given with --input, holds 33 item(s) parted by white space, and it takes at most 32. Nothing was run.",
            refused.Message);
        NeverPlaced(temp, harness, inspector, record);
    }

    /// <summary>
    /// Two legs of this machine whose operating systems differ only by case run one system, as every leg is placed by - a
    /// leg's <c>os</c> compared by letter, whatever its case - so the steps of that system are resolved once, by this
    /// machine's .env, and what they find said once: the required input with no value named once in the one refusal.
    /// Red where the systems a run reaches tell two names of one system apart by case (RunnerLegs.RequireInputsAsync's
    /// systems, by PlatformNames.Comparer).
    /// </summary>
    [Fact]
    public async Task TwoLegsOfThisMachine_WhoseSystemsDifferOnlyByCase_AreOneSystem_WhatItsStepsFindSaidOnce()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (inspector, record) = await CompilingAsync(temp, harness);
        var path = await ActionPathAsync(temp, harness, "rooted");

        var refused = await RefusedAsync(harness, Sources(temp, 2) with { Runner = "compile-rooted-shouting" }, inspector, record);

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal(
            $"'{path}' requires input(s) root, and none was given with --input, found in "
                + $"{(await harness.ContextLoader.LoadAsync(temp.Path, Token)).Layout.RunnerEnvDirectory} or declared as a default, "
                + "so its steps would run with nothing where a value belongs. Nothing was run.",
            refused.Message);
        NeverPlaced(temp, harness, inspector, record);
    }

    /// <summary>
    /// A value its input takes goes on: the leg is placed - its host measured - and waits for the slot another run holds
    /// until its machine's bound, and is not admitted. The scene the refusals above are made in is one whose run reaches
    /// admission, so what refused them came before it.
    /// </summary>
    [Fact]
    public async Task AValueItsInputTakes_GoesOnToWaitForItsSlot()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (inspector, record) = await CompilingAsync(temp, harness);

        await using var services = Services(harness, inspector, record);
        var result = await services.GetRequiredService<IRunnerLegs>().RunAsync(Sources(temp, 32), RunId.New(), Token);

        Assert.Equal(LegExit.NotAdmitted, result.ExitCode);
        Assert.Equal(LegVerdict.NotAdmitted, Assert.Single(result.Report.Lines).Verdict);
        Assert.Equal([HostId.Local], inspector.Inspected);
        Assert.Equal(["other"], AdmissionKit.Read(record).Select(entry => entry.Leg));
    }

    /// <summary>
    /// The registrations a test builds keep this machine's settings file and its dispatch queue in the test process's own
    /// state, below the suite's temporary root, never in the machine user's - whose settings file may raise the machine's
    /// heavy legs past the one slot this scene's repository declares, and would have its leg admitted and its step run:
    /// the file they read declares nothing, so the repository's rule is the one in force and the leg waits and is not
    /// admitted, on any machine, whatever its user keeps.
    /// </summary>
    [Fact]
    public async Task TheRegistrationsATestBuilds_KeepTheMachinesSettingsAndQueueInTheTestProcesssOwnState()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (inspector, record) = await CompilingAsync(temp, harness);

        await using var services = Services(harness, inspector, record);
        var settings = services.GetRequiredService<MachineSettingsFile>();
        var queue = services.GetRequiredService<MachineDispatchQueue>();
        var machine = harness.Platform.MachineId.Id;

        Assert.Equal(
            (Path.Combine(TestHost.UserStateDirectory, MachineSettingsFile.FileNameFor(machine)), Path.Combine(TestHost.UserStateDirectory, MachineDispatchQueue.FileNameFor(machine))),
            (settings.Location, queue.Location));
        TestHost.IsKeptInTheProcesssOwnState(settings.Location!);
        TestHost.IsKeptInTheProcesssOwnState(queue.Location);
        Assert.Null(settings.Read().Admission);

        var result = await services.GetRequiredService<IRunnerLegs>().RunAsync(Sources(temp, 32), RunId.New(), Token);

        Assert.Equal(LegExit.NotAdmitted, result.ExitCode);
        Assert.Equal(LegVerdict.NotAdmitted, Assert.Single(result.Report.Lines).Verdict);
    }

    /// <summary>
    /// A leg another machine runs reads that machine's .env, never this one's: before it is placed, only what --input gave
    /// is held to its input - refused here as for a leg of this machine - and this machine's runner values are not read at
    /// all, so a run of another machine's legs is never refused over them, a .env here that defines a name twice included.
    /// </summary>
    [Fact]
    public async Task ALegAnotherMachineRuns_IsHeldOnlyToWhatTheCommandLineGave_AndThisMachinesValuesAreNotRead()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (inspector, record) = await CompilingAsync(temp, harness);
        temp.WriteFile(Path.Combine(".harness-config", "runner", ".env", "a.env"), "root=here\nroot=again\n");

        var refused = await RefusedAsync(harness, Sources(temp, 33) with { LegNames = ["there"], Runner = "compile-rooted" }, inspector, record);

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal(
            $"'{await ActionPathAsync(temp, harness, "rooted")}' declares what its inputs take, and this run's are not that: input "
                + "'sources', given with --input, holds 33 item(s) parted by white space, and it takes at most 32. Nothing was run.",
            refused.Message);
        NeverPlaced(temp, harness, inspector, record);
    }

    /// <summary>
    /// A line's program word this machine's .env makes python, a kinded value among its words, is refused before any leg
    /// is placed where a leg this machine runs would run it - judged on its words as the .env as it stands then fills them,
    /// as the leg's run judges them again as it starts - naming the line, the word, the program and the input; a leg
    /// another machine runs is filled by that machine's .env, never this one's, so a run of it alone is held only to what
    /// --input gave. The step runs on this machine's system alone, so the .env fills it only as that system's. Red where the
    /// run's plan judges the file's lines as written (RunnerLegs.RequireInputsAsync asking ActionFileParser.RefuseHandedKinds
    /// by this machine's .env), by this machine's .env for a leg it does not run, or for a system its legs do not run.
    /// </summary>
    [Fact]
    public async Task AProgramWordThisMachinesEnvMakesPython_RefusesAKindedValueAmongItsWords_BeforeAnyLegIsPlaced()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (inspector, record) = await CompilingAsync(temp, harness);
        temp.WriteFile(Path.Combine(".harness-config", "runner", ".env", "a.env"), "PY=python\n");

        RunnerLegsRequest Given(int count, IReadOnlyList<string> legs) => Sources(temp, count) with
        {
            Runner = "compile-python",
            LegNames = legs,
            Inputs = InputsGiven.Person(new Dictionary<string, string>
            {
                ["sources"] = string.Join(" ", Enumerable.Range(1, count).Select(index => $"s{index}.c")),
                ["report"] = "out/report.json",
            }),
        };

        var refused = await RefusedAsync(harness, Given(2, ["native"]), inspector, record);

        Assert.Equal(HarnessExit.ConfigInvalid, refused.ExitCode);
        Assert.Equal(
            $"'{await ActionPathAsync(temp, harness, "python")}' has 1 problem(s):{Environment.NewLine}  - line 13: [\"{{PY}}\", \"{{report}}\"] "
                + $"places {{report}} among the words of '{{PY}}', which is python, which {ProgramTable.RowOf("python")!.Said}; input 'report' is a path, "
                + "whose value stands only as a word of its own, whole, after the name of a program that runs none of its words as code or as a command.",
            refused.Message);
        NeverPlaced(temp, harness, inspector, record);

        var there = await RefusedAsync(harness, Given(33, ["there"]), inspector, record);

        Assert.Equal(HarnessExit.UsageError, there.ExitCode);
        Assert.Equal(
            $"'{await ActionPathAsync(temp, harness, "python")}' declares what its inputs take, and this run's are not that: input "
                + "'sources', given with --input, holds 33 item(s) parted by white space, and it takes at most 32. Nothing was run.",
            there.Message);
        NeverPlaced(temp, harness, inspector, record);
    }

    /// <summary>
    /// A step naming an input that is neither required nor given a default, which this run gave no value, is refused
    /// before any leg is placed too - after every input was found to have a value it takes where it needs one - as the
    /// leg's runner would refuse it: the file lets the input go without a value, a configuration error naming the line,
    /// the input and how it can have one - as the run's giver gives one: a person with --input, an agent's call in its
    /// run_runner call's inputs - rather than once the leg had waited for its slot.
    /// </summary>
    [Theory]
    [InlineData(InputsGivenBy.Person, "with --input label=<value>")]
    [InlineData(InputsGivenBy.Agent, "in the run_runner call's inputs, named 'label',")]
    public async Task AStepNamingAnInputWithNoValue_IsRefusedBeforeAnyLegIsPlaced(InputsGivenBy givenBy, string way)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (inspector, record) = await CompilingAsync(temp, harness);

        var refused = await RefusedAsync(harness, GivenBy(Sources(temp, 2), givenBy) with { Runner = "compile-labelled" }, inspector, record);

        Assert.Equal(HarnessExit.ConfigInvalid, refused.ExitCode);
        Assert.Equal(
            $"'compile' run line names '{{label}}', an input of the action, which has no value: give it one {way} or in "
                + $"{(await harness.ContextLoader.LoadAsync(temp.Path, Token)).Layout.RunnerEnvDirectory}, or declare a default for it.",
            refused.Message);
        NeverPlaced(temp, harness, inspector, record);
    }

    /// <summary>
    /// A program nothing declares, which the leg's runner refuses before its first step, is refused before the leg waits
    /// for its slot: the leg placed and its tree locked, and then refused as its runner would refuse it, in the same words
    /// and with its code, the slot another run holds never waited for and nothing run.
    /// </summary>
    [Fact]
    public async Task AProgramNothingDeclares_IsRefusedBeforeTheLegWaitsForItsSlot()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (inspector, record) = await CompilingAsync(temp, harness);

        await using var services = Services(harness, inspector, record);
        var result = await services.GetRequiredService<IRunnerLegs>().RunAsync(Sources(temp, 2) with { Runner = "compile-undeclared" }, RunId.New(), Token);

        Assert.Equal(HarnessExit.Refused, result.ExitCode);
        Assert.Equal(
            $"'{await ActionPathAsync(temp, harness, "undeclared")}' names 1 program(s) that may not run:{Environment.NewLine}"
                + "  - line 10: 'make' is not declared under 'tools' and is not a path inside the repository (declared: 'dotnet').",
            result.Message);
        WaitedForNothing(harness, inspector, record, result);
    }

    /// <summary>
    /// A run line naming what nothing fills in, which the leg's runner refuses before its first step, is refused before
    /// the leg waits for its slot too, as its runner would refuse it.
    /// </summary>
    [Fact]
    public async Task ANameNothingFillsIn_IsRefusedBeforeTheLegWaitsForItsSlot()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (inspector, record) = await CompilingAsync(temp, harness);

        await using var services = Services(harness, inspector, record);
        var result = await services.GetRequiredService<IRunnerLegs>().RunAsync(Sources(temp, 2) with { Runner = "compile-unfilled" }, RunId.New(), Token);

        Assert.Equal(HarnessExit.ConfigInvalid, result.ExitCode);
        Assert.StartsWith("'compile' run line names '{nothing}', which nothing here can fill in.", result.Message, StringComparison.Ordinal);
        WaitedForNothing(harness, inspector, record, result);
    }

    /// <summary>
    /// A line that would put a secret in its arguments, which the leg's runner refuses as its steps would start, is
    /// refused before the leg waits for its slot as well - by the same check and in the same words, the secret never said,
    /// the slot another run holds never waited for and nothing run.
    /// </summary>
    [Fact]
    public async Task ASecretALineWouldCarry_IsRefusedBeforeTheLegWaitsForItsSlot()
    {
        const string Secret = "not-a-real-secret-4f2a";
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (inspector, record) = await CompilingAsync(temp, harness);
        temp.WriteFile(Path.Combine(".harness-config", "runner", ".secrets", "ci.env"), $"HARNESS_TOKEN={Secret}\n");
        temp.WriteFile(Path.Combine(".harness-config", "runner", ".env", "a.env"), $"DB_URL=https://reader:{Secret}@db\n");

        await using var services = Services(harness, inspector, record);
        var result = await services.GetRequiredService<IRunnerLegs>().RunAsync(Sources(temp, 2) with { Runner = "compile-leaking" }, RunId.New(), Token);

        Assert.Equal(HarnessExit.Refused, result.ExitCode);
        Assert.Equal(
            "Step 'compile' of runner 'compile-leaking' puts a secret in its argument list, where the log header, the "
                + "process table and any error quoting the command would all carry it. Hand it over through the environment instead.",
            result.Message);
        Assert.DoesNotContain(Secret, harness.StandardOutput.ToString() + harness.StandardError.ToString(), StringComparison.Ordinal);
        WaitedForNothing(harness, inspector, record, result);
    }

    /// <summary>
    /// A run check whose runner its own steps would refuse is said before the leg waits for its slot, and the run goes
    /// on: the check runs only where a failure matches the expected exception it confirms, so a run whose check may never
    /// run is not refused over it - one that starts it is refused by it then, leaving the failure unexcused. A check's
    /// runner the run's values never reach is offered none, said in the words of the run's giver: a person's --input, an
    /// agent's run_runner call's inputs.
    /// </summary>
    [Theory]
    [InlineData(InputsGivenBy.Person, "--input reaches only the runner the command line names")]
    [InlineData(InputsGivenBy.Agent, "a run_runner call's inputs reach only the runner it names")]
    public async Task ARunCheckItsOwnStepsWouldRefuse_IsSaidBeforeTheLegWaits_AndTheRunGoesOn(InputsGivenBy givenBy, string reaches)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (inspector, record) = await CompilingAsync(temp, harness);

        await using var services = Services(harness, inspector, record);
        var result = await services.GetRequiredService<IRunnerLegs>().RunAsync(GivenBy(Sources(temp, 2), givenBy) with { Runner = "compile-checked" }, RunId.New(), Token);

        Assert.Equal(LegExit.NotAdmitted, result.ExitCode);
        Assert.Equal(LegVerdict.NotAdmitted, Assert.Single(result.Report.Lines).Verdict);
        Assert.Contains(
            "run: WARN - native: run check 'check-undeclared' of runner 'compile-checked' would be refused were a failure it "
                + $"confirms to start it, leaving that failure unexcused: '{await ActionPathAsync(temp, harness, "undeclared")}' "
                + "names 1 program(s) that may not run:",
            harness.StandardError.ToString(),
            StringComparison.Ordinal);
        Assert.Contains(
            "run: WARN - native: run check 'check-labelled' of runner 'compile-checked' would be refused were a failure it "
                + "confirms to start it, leaving that failure unexcused: 'compile' run line names '{label}', an input of the action, "
                + $"which has no value: give it one in {(await harness.ContextLoader.LoadAsync(temp.Path, Token)).Layout.RunnerEnvDirectory}, "
                + $"or declare a default for it. A run check started this runner, and {reaches}.",
            harness.StandardError.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// What a WSL distribution is asked before the machine it runs on takes its leg's slot: the run's own line with
    /// --here and the check's option, which holds the leg - one that machine runs now - to that machine's own .env, by
    /// the same rule and in the same terms the run would, and to everything else its runner would refuse before its first
    /// step that does not wait on its build, and runs nothing: what its inputs refuse refused before its host is measured,
    /// the rest once it is placed, no slot asked for and no run kept.
    /// </summary>
    [Fact]
    public async Task ACheckBeforeAdmission_HoldsTheLegToTheValuesOfTheMachineItRunsOn_AndRunsNothing()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (inspector, record) = await CompilingAsync(temp, harness);
        temp.WriteFile(
            Path.Combine(".harness-config", "runner", ".env", "a.env"),
            $"sources={string.Join(" ", Enumerable.Range(1, 33).Select(index => $"s{index}.c"))}\n");

        var request = new RunnerLegsRequest
        {
            Directory = temp.Path,
            Runner = "compile-rooted",
            LegNames = ["there"],
            Here = HostId.Ssh("vps"),
            Inputs = InputsGiven.Person(new Dictionary<string, string> { ["root"] = "/srv" }),
        };

        await using var services = Services(harness, inspector, record);
        var legs = services.GetRequiredService<IRunnerLegs>();

        var refused = await Assert.ThrowsAsync<HarnessException>(() => legs.CheckBeforeAdmissionAsync(request, Token));

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal(
            $"'{await ActionPathAsync(temp, harness, "rooted")}' declares what its inputs take, and this run's are not that: input "
                + "'sources', from the runner's .env, holds 33 item(s) parted by white space, and it takes at most 32. Nothing was run.",
            refused.Message);
        NeverPlaced(temp, harness, inspector, record);

        temp.WriteFile(Path.Combine(".harness-config", "runner", ".env", "a.env"), "sources=a.c b.c\n");

        var passed = await legs.CheckBeforeAdmissionAsync(request, Token);

        Assert.Equal(
            (HarnessExit.Success, true, (RunId?)null, (string?)null),
            (passed.ExitCode, passed.Stopped, passed.Run, passed.RunDirectory));
        Assert.Equal(
            "runner 'compile-rooted': nothing a run of it would refuse before its legs wait for their slots was found, "
                + "checking leg(s) there; nothing was run",
            passed.Message);
        Assert.Empty(passed.Report.Lines);
        Assert.Equal([HostId.Local], inspector.Inspected);
        Assert.Equal([AdmissionKit.Holder(harness, "other")], AdmissionKit.Read(record));
        NothingWasRun(temp);

        var undeclared = await Assert.ThrowsAsync<HarnessException>(() => legs.CheckBeforeAdmissionAsync(
            request with { Runner = "undeclared-anywhere", Inputs = InputsGiven.None },
            Token));

        Assert.Equal(HarnessExit.Refused, undeclared.ExitCode);
        Assert.StartsWith($"'{await ActionPathAsync(temp, harness, "undeclared")}' names 1 program(s) that may not run:", undeclared.Message, StringComparison.Ordinal);
        Assert.Equal([AdmissionKit.Holder(harness, "other")], AdmissionKit.Read(record));
        NothingWasRun(temp);
    }

    /// <summary>
    /// A repository whose runners run an action of a heavy step bounding its sources at 32 - a list of names, which a person
    /// and an agent's call alike may give - one of them requiring a root
    /// besides, on this machine's leg and the ssh host's, or on two of this machine's whose systems differ only by case,
    /// another naming an input nothing need give a value, another writing the tree - on a leg of this machine and one of an
    /// ssh host, this machine declaring one heavy-leg slot, which
    /// another run holds; with the survey that measures this machine as it is, and the slots' record the test's own.
    /// </summary>
    private static async Task<(RecordingInspector Inspector, string Record)> CompilingAsync(TempDirectory temp, HarnessFactory harness)
    {
        var platform = harness.Platform;

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Tools = { new ToolConfig { Name = "dotnet" } },
            SshItems = { "vps" },
            Hosts = new HostsConfig { Ssh = { ["vps"] = new SshHostConfig { RepositoryPath = "/home/dev/repo" } } },
            Defaults = new HarnessDefaults { Admission = new AdmissionSettings { HeavyLegs = 1, MaxWaitMinutes = 1 } },
            Legs =
            {
                ["native"] = HostDoubles.Leg(platform.PlatformKey, platform.Processor),
                ["there"] = new LegConfig { Os = platform.PlatformKey, Processor = platform.Processor, Config = "debug", Ssh = "vps" },
                ["shouting"] = HostDoubles.Leg(platform.PlatformKey.ToUpperInvariant(), platform.Processor),
            },
            PredefinedRunners =
            {
                ["compile"] = new RunnerConfig { Action = "compile/compile.yml", Legs = ["native"] },
                ["compile-rooted"] = new RunnerConfig { Action = "rooted/rooted.yml", Legs = ["native", "there"] },
                ["compile-rooted-shouting"] = new RunnerConfig { Action = "rooted/rooted.yml", Legs = ["native", "shouting"] },
                ["compile-writing"] = new RunnerConfig { Action = "compile/compile.yml", Legs = ["native"], WritesTree = true },
                ["compile-labelled"] = new RunnerConfig { Action = "labelled/labelled.yml", Legs = ["native"] },
                ["compile-undeclared"] = new RunnerConfig { Action = "undeclared/undeclared.yml", Legs = ["native"] },
                ["undeclared-anywhere"] = new RunnerConfig { Action = "undeclared/undeclared.yml", Legs = ["native", "there"] },
                ["compile-unfilled"] = new RunnerConfig { Action = "unfilled/unfilled.yml", Legs = ["native"] },
                ["compile-leaking"] = new RunnerConfig { Action = "leaking/leaking.yml", Legs = ["native"] },
                ["compile-pathed"] = new RunnerConfig { Action = "pathed/pathed.yml", Legs = ["native"] },
                ["compile-commits"] = new RunnerConfig { Action = "commits/commits.yml", Legs = ["native"] },
                ["compile-python"] = new RunnerConfig { Action = "python/python.yml", Legs = ["native", "there"] },
                ["compile-checked"] = new RunnerConfig
                {
                    Action = "compile/compile.yml",
                    Legs = ["native"],
                    ExpectedExceptions =
                    [
                        new ExpectedException
                        {
                            ExceptionType = "Flake",
                            Messages = ["it flaked"],
                            Message = "excused: the device was busy",
                            EarnedOn = "2026-10-13",
                            EarnedAt = "local",
                            Mechanism = "the device is shared",
                            Anchor = "D-AREA-TOPIC-ONE",
                            RunChecks = [new RunCheck { PredefinedRunner = "check-undeclared" }, new RunCheck { PredefinedRunner = "check-labelled" }],
                        },
                    ],
                },
                ["check-undeclared"] = new RunnerConfig { Action = "undeclared/undeclared.yml", Legs = ["native"] },
                ["check-labelled"] = new RunnerConfig { Action = "labelled/labelled.yml", Legs = ["native"] },
            },
        });

        const string Steps = """
            steps:
              - name: compile
                heavy: true
                run:
                  - [dotnet, --version]
            """;

        temp.WriteFile(
            Path.Combine(".harness-config", "runner", "actions", "compile", "compile.yml"),
            "inputs:\n  sources:\n    kind: list\n    items: name\n    maxItems: 32\n" + Steps);
        temp.WriteFile(
            Path.Combine(".harness-config", "runner", "actions", "rooted", "rooted.yml"),
            "inputs:\n  sources:\n    kind: list\n    items: name\n    maxItems: 32\n  root:\n    required: true\n" + Steps);
        temp.WriteFile(
            Path.Combine(".harness-config", "runner", "actions", "labelled", "labelled.yml"),
            "inputs:\n  sources:\n    kind: list\n    items: name\n    maxItems: 32\n  label:\n    description: what the build is called\n"
                + Steps.Replace("dotnet, --version", "dotnet, --version, '{label}'", StringComparison.Ordinal));
        temp.WriteFile(
            Path.Combine(".harness-config", "runner", "actions", "undeclared", "undeclared.yml"),
            "inputs:\n  sources:\n    kind: list\n    items: name\n    maxItems: 32\n" + Steps.Replace("dotnet, --version", "make, --version", StringComparison.Ordinal));
        temp.WriteFile(
            Path.Combine(".harness-config", "runner", "actions", "unfilled", "unfilled.yml"),
            "inputs:\n  sources:\n    kind: list\n    items: name\n    maxItems: 32\n" + Steps.Replace("dotnet, --version", "dotnet, --version, '{nothing}'", StringComparison.Ordinal));

        temp.WriteFile(
            Path.Combine(".harness-config", "runner", "actions", "leaking", "leaking.yml"),
            "inputs:\n  sources:\n    kind: list\n    items: name\n    maxItems: 32\n" + Steps.Replace("dotnet, --version", "dotnet, --version, '{DB_URL}'", StringComparison.Ordinal));

        temp.WriteFile(
            Path.Combine(".harness-config", "runner", "actions", "pathed", "pathed.yml"),
            "inputs:\n  report:\n    kind: path\n    access: write\n" + Steps.Replace("dotnet, --version", "tools/report, '{report}'", StringComparison.Ordinal));

        temp.WriteFile(
            Path.Combine(".harness-config", "runner", "actions", "commits", "commits.yml"),
            "inputs:\n  base:\n    kind: commit\n  tips:\n    kind: list\n    items: commit\n"
                + Steps.Replace("dotnet, --version", "tools/measure, '{base}', '{tips}'", StringComparison.Ordinal));

        temp.WriteFile(
            Path.Combine(".harness-config", "runner", "actions", "python", "python.yml"),
            "inputs:\n  sources:\n    kind: list\n    items: name\n    maxItems: 32\n  report:\n    kind: path\n"
                + Steps
                    .Replace("heavy: true\n", $"heavy: true\n    runOn: [{platform.PlatformKey}]\n", StringComparison.Ordinal)
                    .Replace("dotnet, --version", "'{PY}', '{report}'", StringComparison.Ordinal));

        var record = temp.Combine("state", "admission.json");
        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "other"));

        return (new RecordingInspector(host => new HostReport { Host = host, Os = platform.PlatformKey, Processor = platform.Processor }), record);
    }

    /// <summary>A run of 'compile' in place on its own legs, giving <paramref name="count"/> sources.</summary>
    private static RunnerLegsRequest Sources(TempDirectory temp, int count) => new()
    {
        Directory = temp.Path,
        Runner = "compile",
        InPlace = true,
        Inputs = InputsGiven.Person(new Dictionary<string, string>
        {
            ["sources"] = string.Join(" ", Enumerable.Range(1, count).Select(index => $"s{index}.c")),
        }),
    };

    /// <summary><paramref name="request"/>, its values given by <paramref name="by"/>: a run step's those among <paramref name="agentMade"/> an agent produced.</summary>
    private static RunnerLegsRequest GivenBy(RunnerLegsRequest request, InputsGivenBy by, params string[] agentMade)
        => request with { Inputs = ActionKit.GivenBy(by, request.Inputs.Values, agentMade) };

    /// <summary>Where the action file of <paramref name="action"/> is read from, every link followed, as a refusal names it.</summary>
    private static async Task<string> ActionPathAsync(TempDirectory temp, HarnessFactory harness, string action = "compile")
        => harness.FileSystem.ResolveLinks(Path.Combine(
            (await harness.ContextLoader.LoadAsync(temp.Path, Token)).Layout.RunnerActionsDirectory,
            action,
            $"{action}.yml"));

    /// <summary>
    /// That a run was refused before any of its legs was placed: no host measured, the slots' record as another run left
    /// it, and no run kept.
    /// </summary>
    private static void NeverPlaced(TempDirectory temp, HarnessFactory harness, RecordingInspector inspector, string record)
    {
        Assert.Empty(inspector.Inspected);
        Assert.Equal([AdmissionKit.Holder(harness, "other")], AdmissionKit.Read(record));
        NothingWasRun(temp);
    }

    /// <summary>
    /// That a run was refused once its leg was placed and before the leg waited for its slot: this machine measured, the
    /// slots' record as another run left it, and no leg's line, its work never started.
    /// </summary>
    private static void WaitedForNothing(HarnessFactory harness, RecordingInspector inspector, string record, LegRunResult result)
    {
        Assert.Equal([HostId.Local], inspector.Inspected);
        Assert.Equal([AdmissionKit.Holder(harness, "other")], AdmissionKit.Read(record));
        Assert.Empty(result.Report.Lines);
    }

    /// <summary>
    /// run's use case as the tool's own registrations build it in a test (<see cref="TestRegistrations"/>), save that this
    /// machine is measured by <paramref name="inspector"/> and its heavy-leg slots are kept at <paramref name="record"/>
    /// under a clock every wait moves: a run that goes on reaches only what the test holds, and a leg admitted by mistake
    /// runs its step through the built CLI and fails the test's assertion rather than hanging it; and each leg's runner
    /// <paramref name="runners"/>, where given.
    /// </summary>
    private static ServiceProvider Services(HarnessFactory harness, RecordingInspector inspector, string record, IRunnerRunService? runners = null)
    {
        var services = TestRegistrations.Of(new SessionOptions { Command = RunnerRunService.CommandName, Prompting = false }, OperationId.New(), output: _ => harness.Output);

        services.AddSingleton<IHostInspector>(inspector);
        services.AddSingleton(AdmissionKit.Admission(harness, record, new ScriptedGauge(10), new ManualClock()));

        if (runners is not null)
        {
            services.AddSingleton(runners);
        }

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
    }

    private static async Task<HarnessException> RefusedAsync(HarnessFactory harness, RunnerLegsRequest request, RecordingInspector inspector, string record)
    {
        await using var services = Services(harness, inspector, record);

        return await Assert.ThrowsAsync<HarnessException>(() => services.GetRequiredService<IRunnerLegs>().RunAsync(request, RunId.New(), Token));
    }

    /// <summary>
    /// A run check's runner that carries checks of its own runs them at the leg, to any depth - three deep here, each
    /// check's runner run inside the one before it, on the leg, as built as the leg's own run left it, each given the
    /// commit and what of the leg's environment its host's env declares, which a run given the commit hands through it -
    /// and a chain that leads back to a runner it is confirming for is refused, naming the chain, before that runner runs
    /// again. Red where a run is given none of its host's env as declared (RunnerLegs.RequestFor).
    /// </summary>
    [Fact]
    public async Task ARunChecksOwnChecks_RunAtTheLegToAnyDepth_AndAChainBackToOneItConfirmsFor_IsRefused()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = Config(harness);

        foreach (var name in new[] { "a", "b", "c", "d", "e" })
        {
            config.PredefinedRunners[name] = new RunnerConfig { Phases = [new RunnerPhase { Name = "look", Command = ["dotnet", "--version"] }] };
        }

        var leg = config.Legs["native"];
        var variant = VariantKey.For(config, leg, harness.Platform.PlatformKey);
        var host = new HostReport { Host = HostId.Local, Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor };
        var work = new LegWork(
            new PlacedLeg(
                "native",
                leg,
                host,
                null,
                variant,
                temp.Path,
                temp.Path,
                variant.DirectoryUnder(temp.Path),
                new LocalHostConfig { Env = new EnvironmentVariables { ["HOOK"] = ".harness-config/tools/hook.sh" } },
                Emulated: false),
            new HarnessContext(new HarnessLayout(temp.Path, temp.Path), config),
            RunId.New(),
            temp.Combine("runs", "r1"),
            Time: false);
        var runs = new ChainedRuns(new Dictionary<string, string>(StringComparer.Ordinal) { ["a"] = "b", ["b"] = "c", ["d"] = "e", ["e"] = "d" });
        var toolchains = new CMakeToolchainReader(new PhysicalFileSystem(FilePermissionsFactory.Create()), new HostPlatform());

        // Where a leg tool's run reads each action from, the commit the tree's HEAD named as a leg tool's call began, before
        // its check (CommittedHarness): handed to every check's run alike.
        var read = CommittedHarness.Of(temp.Path, "c0", temp.Combine("committed"), config, config.Worktrees.Root, PathCase.Compared);
        var started = ActionKit.ByAnAgent(new Dictionary<string, string> { ["size"] = "3" });

        work = work with { Context = work.Context with { Committed = read } };

        var confirmed = await RunnerLegs.ConfirmAsync(runs, toolchains, config, work, new RunCheckCall("a", "a"), built: true, [new RunCheckCall("probe", "probe")], started, Token);

        Assert.True(confirmed.Success);
        Assert.Equal(["a", "b", "c"], runs.Ran.Select(request => request.RunnerName));
        Assert.All(runs.Ran, request => Assert.Same(read, request.Committed));
        Assert.Equal(["a", "a > b (1/2)", "a > b (1/2) > c (1/2)"], runs.Ran.Select(request => string.Join(" > ", request.Checks)));
        Assert.All(runs.Ran, request => Assert.Equal([("HOOK", ".harness-config/tools/hook.sh")], request.LegEnvironment.HeldAsConfigured.Select(variable => (variable.Key, variable.Value))));

        // Each started by the run its giver started, given none of its values: what each refuses says so in that giver's words.
        Assert.All(runs.Ran, request => Assert.Equal(("native", true, temp.Path, InputsGivenBy.Agent, 0), (request.Leg, request.Built, request.TreeRoot, request.Inputs.By, request.Inputs.Values.Count)));

        runs.Ran.Clear();
        var refused = await Assert.ThrowsAsync<HarnessException>(() => RunnerLegs.ConfirmAsync(runs, toolchains, config, work, new RunCheckCall("d", "d"), built: true, [new RunCheckCall("probe", "probe")], InputsGiven.None, Token));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            "a run check leads back to predefined runner 'd' through 'probe' -> 'd' -> 'e', so it would confirm itself; nothing it gates is excused",
            refused.Message);
        Assert.Equal(["d", "e"], runs.Ran.Select(request => request.RunnerName));
    }

    /// <summary>
    /// Runs a runner as a run of it whose check names <paramref name="checks"/>' runner for it would: the check run, through
    /// the request's own way to run it, before the run answers - each request kept, in the order the runs began.
    /// </summary>
    private sealed class ChainedRuns(IReadOnlyDictionary<string, string> checks) : IRunnerRunService
    {
        public List<RunnerRunRequest> Ran { get; } = [];

        public async Task<RunnerLegResult> RunAsync(HarnessConfig config, RunnerRunRequest request, CancellationToken cancellationToken = default)
        {
            Ran.Add(request);

            var outcome = checks.TryGetValue(request.RunnerName, out var check)
                ? await request.InvokeRunner!(new RunCheckCall(check, $"{check} (1/2)"), cancellationToken)
                : RunOutcome.Ok($"{request.RunnerName} ran");

            return new RunnerLegResult(
                ReachedVerdict.Of(LegVerdict.Passed),
                outcome,
                new LegEntry { Leg = request.Leg, Verdict = LegVerdict.Passed },
                [],
                new Dictionary<string, RunOutcome>(StringComparer.Ordinal),
                ExpectedException: null,
                Gate: null,
                PerformedActions: []);
        }

        public Task VetAsync(HarnessConfig config, RunnerRunRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("a check's run is never vetted before admission");
    }

    /// <summary>
    /// Keeps what each leg's runner is asked to vet before the leg waits for its slot, refusing nothing; a leg never admitted
    /// runs nothing.
    /// </summary>
    private sealed class VettedRuns : IRunnerRunService
    {
        public List<RunnerRunRequest> Vetted { get; } = [];

        public Task<RunnerLegResult> RunAsync(HarnessConfig config, RunnerRunRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("a leg never admitted runs nothing");

        public Task VetAsync(HarnessConfig config, RunnerRunRequest request, CancellationToken cancellationToken = default)
        {
            Vetted.Add(request);

            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// A repository with a leg this machine runs in a copy of its own, a leg pinned to a host, a runner that writes the
    /// tree and one that does not - which a run check of the writing one checks, where asked.
    /// </summary>
    private static HarnessConfig Config(HarnessFactory harness, bool checkedByFormat = false)
    {
        var platform = harness.Platform;

        return new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            SshItems = { "vps" },
            Hosts = new HostsConfig { Ssh = { ["vps"] = new SshHostConfig { RepositoryPath = "/home/dev/repo" } } },
            Legs =
            {
                ["native"] = new LegConfig { Os = platform.PlatformKey, Processor = platform.Processor, Config = "debug", LocalCopy = true },
                ["there"] = new LegConfig { Os = platform.PlatformKey, Processor = platform.Processor, Config = "debug", Ssh = "vps" },
            },
            PredefinedRunners =
            {
                ["format"] = new RunnerConfig
                {
                    WritesTree = true,
                    Phases = [new RunnerPhase { Name = "tidy", Command = ["dotnet", "--version"] }],
                },
                ["probe"] = new RunnerConfig
                {
                    Phases = [new RunnerPhase { Name = "look", Command = ["dotnet", "--version"] }],
                    ExpectedExceptions = checkedByFormat
                        ?
                        [
                            new ExpectedException
                            {
                                ExceptionType = "Flake",
                                Messages = ["it flaked"],
                                Message = "excused: the device was busy",
                                EarnedOn = "2026-10-13",
                                EarnedAt = "local",
                                Mechanism = "the device is shared",
                                Anchor = "D-AREA-TOPIC-ONE",
                                RunChecks = [new RunCheck { PredefinedRunner = "format" }],
                            },
                        ]
                        : [],
                },
            },
        };
    }

    /// <summary>
    /// A run of a runner writes the tree where the runner says writesTree, or a runner its run checks name does - each
    /// found whatever case it is named in - and not otherwise, nor for a runner nobody declared, which is refused where it
    /// is run: the one rule a run step's claim and its place read.
    /// </summary>
    [Fact]
    public void ARunWritesTheTree_WhereItsRunnerOrARunnerItsRunChecksNameSaysSo()
    {
        var harness = new HarnessFactory();
        var checkedByFormat = Config(harness, checkedByFormat: true);
        var plain = Config(harness);

        Assert.Equal([("format", false)], plain.WritingRunners("format"));
        Assert.Equal([("FORMAT", false)], plain.WritingRunners("FORMAT"));
        Assert.Equal([("format", true)], checkedByFormat.WritingRunners("probe"));
        Assert.Empty(plain.WritingRunners("probe"));
        Assert.Empty(plain.WritingRunners("nobody"));
        Assert.True(new ConfiguredRunnerFacts(checkedByFormat).WritesTree("Probe"));
        Assert.False(new ConfiguredRunnerFacts(plain).WritesTree("probe"));
    }

    private static async Task<HarnessException> RefusedAsync(HarnessFactory harness, RunnerLegsRequest request)
    {
        await using var services = LegUseCases.Of(harness, RunnerRunService.CommandName);

        return await Assert.ThrowsAsync<HarnessException>(() => services.GetRequiredService<IRunnerLegs>().RunAsync(request, RunId.New(), Token));
    }

    /// <summary>That no run began in <paramref name="temp"/>: no directory of records was made for one.</summary>
    private static void NothingWasRun(TempDirectory temp)
    {
        var runs = Path.Combine(temp.Path, HarnessLayout.DirectoryName, "runs");

        Assert.Empty(Directory.Exists(runs) ? Directory.EnumerateDirectories(runs) : []);
    }
}
