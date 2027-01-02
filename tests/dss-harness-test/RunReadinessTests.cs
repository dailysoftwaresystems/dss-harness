using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.ClaudeCode;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Ci;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Secrets;
using DssHarness.Core.Web.Search;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// The one look at whether a repository is ready for a run: what <c>check</c> says, a run's start refuses by, in the same words
/// and with the same code, before anything of the run is made; and a session over a run already made is held to what its steps
/// still to come need, and to nothing a step already done needed.
/// </summary>
public sealed class RunReadinessTests
{
    private const string Key = "_0123456789abcdef0123456789abcdef";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>A workflow that reasons, pushes and opens a pull request, as the shipped one does at its end.</summary>
    private const string Publishes = """
        name: flow
        steps:
          - name: think
            type: reason
            agent: worker
            prompt: work.md
            outputs: work.json
            tier: balanced
          - name: push
            type: push
            remote: origin
            dependsOn: [think]
          - name: request
            type: pull-request
            title: a title
            body: body.md
            dependsOn: [push]
        """;

    private static readonly Dictionary<string, string> Files = new(StringComparer.Ordinal)
    {
        ["agents/worker.md"] = "---\nname: worker\ndescription: works\n---\nYou work.\n",
        ["work.md"] = "Do the work.\n",
        ["work.json"] = """{ "type": "object", "additionalProperties": false, "properties": { "ok": { "type": "boolean" } } }""",
        ["body.md"] = "What changed.\n",
    };

    /// <summary>The machine, the remote and the forge a look asks, each as a test sets it.</summary>
    private sealed class Around
    {
        public IHostPlatform Platform { get; set; } = Elevation.User;

        /// <summary>A remote that takes the push, on a forge that answers: each unless a test says otherwise.</summary>
        public IGitPublisher Publisher { get; } = Answering();

        private static IGitPublisher Answering()
        {
            var publisher = Substitute.For<IGitPublisher>();

            publisher.PushRefusedAsync(default!, default!, default!, default!, Token).ReturnsForAnyArgs((string?)null);
            publisher.FindPullRequestAsync(default!, default!, default, Token).ReturnsForAnyArgs((GitPullRequest?)null);
            return publisher;
        }

        public bool Gh { get; set; } = true;

        public Func<string, string?> Environment { get; set; } = _ => null;

        public RunReadiness Over(HarnessFactory harness)
        {
            var keys = new AgentKeyStore(harness.FileSystem, harness.FilePermissions, harness.Platform);
            var gh = new GhProcess(new GhStands(harness.ProcessRunner, this), harness.LocalVariables);

            return new RunReadiness(
                harness.GitClient,
                harness.FileSystem,
                Platform,
                harness.PathBudget,
                new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform),
                new TestIsolation { GroundReader = new HiddenGroundReader(harness.FileSystem, Elevation.User, keys, Environment) },
                Publisher,
                gh,
                new SshHostNames(harness.ProcessRunner, harness.Platform),
                new WebSearchKeys(keys, gh),
                new ClaudeCodeUpdateService(harness.ProcessTable, harness.ProcessRunner, harness.FileSystem, harness.FilePermissions, harness.Platform, harness.Identity, keys));
        }

        public CheckService Check(HarnessFactory harness)
            => new(
                harness.ContextLoader,
                harness.Platform,
                new WorkflowValidationService(harness.ContextLoader, harness.FileSystem, harness.Platform, new AgentKeyStore(harness.FileSystem, harness.FilePermissions, harness.Platform), DssHarness.Core.Codebase.CodeGraphExtractors.OfThisBuild),
                Over(harness),
                harness.ShippedCopiesUpdate,
                TimeProvider.System);
    }

    /// <summary>This machine's programs, but for <c>gh</c>: whether it is one of them is the test's, and it answers a made-up login, never this user's.</summary>
    private sealed class GhStands(IProcessRunner inner, Around around) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default) => request.FileName == GhProcess.Executable
            ? Task.FromResult(new ProcessResult(0, Key, string.Empty, TimeSpan.Zero, TimedOut: false))
            : inner.RunAsync(request, cancellationToken);

        public ProgramLocation Locate(string command) => command == GhProcess.Executable
            ? new ProgramLocation(command, around.Gh ? ProgramFound.OnPath : ProgramFound.Nowhere)
            : inner.Locate(command);

        public ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }

    /// <summary>A look at what a run over <paramref name="harness"/>'s repository needs, where everything around it stands, for the tests of a run's sessions.</summary>
    internal static RunReadiness WhereAllStands(HarnessFactory harness) => new Around().Over(harness);

    /// <summary>A repository ready in everything a look asks: on a branch of its own, its remote on a forge, its keys in the slot.</summary>
    private static async Task<(FlowServiceTests.Repository Repository, FlowServiceTests.SteppedRunner Runner)> ReadyAsync(string flow = Publishes)
    {
        var (repository, runner) = await FlowServiceTests.RepositoryAsync(flow, files: Files);
        var config = Path.Combine(repository.Path, ".harness-config", "config.json");

        File.WriteAllText(config, File.ReadAllText(config).Replace("\"client\": \"claude-code\"", "\"client\": \"claude-api\"", StringComparison.Ordinal));
        WriteSlot(repository, $"ANTHROPIC_API_KEY={Key}\nZAI_API_KEY={Key}\n");
        await GitAsync(repository, "checkout", "--quiet", "-b", "work");
        await GitAsync(repository, "remote", "add", "origin", "https://github.com/example/repository.git");
        await GitAsync(repository, "update-ref", "refs/remotes/origin/main", "HEAD");
        await GitAsync(repository, "symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/main");

        return (repository, runner);
    }

    private static Task GitAsync(FlowServiceTests.Repository repository, params string[] arguments) => repository.Harness.RunGitAsync(repository.Path, arguments, Token);

    private static void WriteSlot(FlowServiceTests.Repository repository, string text)
    {
        var slot = Path.Combine(repository.Path, ".harness-config", "workflows", ".env", "keys.env");

        File.WriteAllText(slot, text);
        repository.Harness.FilePermissions.ProtectSecret(slot);
    }

    /// <summary>
    /// Each thing a run would stop at, by its name: what puts it there, the check that finds it, the code, words of it, and why an
    /// agent is not started for it where that is so.
    /// </summary>
    private static readonly Dictionary<string, (Func<FlowServiceTests.Repository, Around, Task> Put, string Check, int Code, string Says, AgentNotStartedBecause? Because)> Faults = new(StringComparer.Ordinal)
    {
        ["a workflow that does not hold"] = (async (repository, _) => await File.AppendAllTextAsync(Path.Combine(repository.Path, ".harness-config", "workflows", "flow", "flow.yml"), "\n  - name: lost\n    type: orient\n    dependsOn: [nobody]\n", Token),
            ReadinessChecks.Workflow, HarnessExit.ConfigInvalid, "nobody", AgentNotStartedBecause.ConfigurationWrong),
        ["a key slot git does not ignore"] = (async (repository, _) =>
            {
                var file = Path.Combine(repository.Path, ".gitignore");
                await File.WriteAllLinesAsync(file, (await File.ReadAllLinesAsync(file, Token)).Where(line => !line.Contains("workflows/.env", StringComparison.Ordinal)), Token);
            },
            ReadinessChecks.SetUp, HarnessExit.Refused, "where keys are kept, so a commit could hold one", null),
        ["a detached HEAD"] = (async (repository, _) => await GitAsync(repository, "checkout", "--quiet", "--detach"),
            ReadinessChecks.Checkout, HarnessExit.Refused, "HEAD is detached", null),
        ["the base checked out"] = (async (repository, _) => await GitAsync(repository, "checkout", "--quiet", "-B", "main"),
            ReadinessChecks.Checkout, HarnessExit.Refused, "the branch the run's pull request is opened against", null),
        ["changes staged"] = (async (repository, _) =>
            {
                repository.Tree.WriteFile("staged.txt", "staged\n");
                await GitAsync(repository, "add", "staged.txt");
            },
            ReadinessChecks.Checkout, HarnessExit.Refused, "has staged changes (1 path(s): staged.txt)", null),
        ["no key of a step's first model"] = ((repository, _) =>
            {
                WriteSlot(repository, $"ZAI_API_KEY={Key}\n");
                return Task.CompletedTask;
            },
            ReadinessChecks.Keys, HarnessExit.Refused, "can be used (ANTHROPIC_API_KEY)", AgentNotStartedBecause.KeyMissing),
        ["the tool run elevated"] = ((_, around) =>
            {
                around.Platform = new Elevation(elevated: true);
                return Task.CompletedTask;
            },
            ReadinessChecks.Agents, HarnessExit.Refused, "elevated", AgentNotStartedBecause.Elevated),
        ["a Claude Code that is not there"] = ((repository, _) =>
            {
                var config = Path.Combine(repository.Path, ".harness-config", "config.json");

                File.WriteAllText(config, File.ReadAllText(config).Replace("\"client\": \"claude-api\"", "\"client\": \"claude-code\"", StringComparison.Ordinal));
                WriteSlot(repository, $"ZAI_API_KEY={Key}\nCLAUDE_EXECUTABLE={Path.Combine(repository.Path, "no-claude")}\n");
                return Task.CompletedTask;
            },
            ReadinessChecks.Agents, HarnessExit.ToolMissing, "no-claude", AgentNotStartedBecause.ProgramMissing),
        ["a place to hide nobody can tell"] = ((_, around) =>
            {
                around.Environment = name => name == "CLAUDE_CONFIG_DIR" ? "not/whole" : null;
                return Task.CompletedTask;
            },
            ReadinessChecks.Agents, HarnessExit.Refused, "CLAUDE_CONFIG_DIR", null),
        ["a push the remote would not take"] = ((_, around) =>
            {
                around.Publisher.PushRefusedAsync(default!, default!, default!, default!, Token).ReturnsForAnyArgs("git failed: permission denied to you");
                return Task.CompletedTask;
            },
            ReadinessChecks.Publish, HarnessExit.Refused, "step 'push' cannot push: remote 'origin' answered, when asked, that it would not take the branch 'work': git failed: permission denied to you", null),
        ["no remote of that name"] = (async (repository, _) => await GitAsync(repository, "remote", "rename", "origin", "other"),
            ReadinessChecks.Publish, HarnessExit.Refused, "step 'push' cannot push: ", null),
        ["a remote on no forge"] = (async (repository, _) => await GitAsync(repository, "remote", "set-url", "origin", repository.Path),
            ReadinessChecks.Publish, HarnessExit.Refused, "step 'request' cannot open a pull request: ", null),
        ["no gh"] = ((_, around) =>
            {
                around.Gh = false;
                return Task.CompletedTask;
            },
            ReadinessChecks.Publish, HarnessExit.ToolMissing, "step 'request' cannot open a pull request: gh, which opens it, is not on this machine's PATH", null),
        ["gh signed out"] = ((_, around) =>
            {
                around.Publisher.FindPullRequestAsync(default!, default!, default, Token).ReturnsForAnyArgs<Task<GitPullRequest?>>(_ => throw new HarnessException(HarnessExit.CommandFailed, "gh failed: To get started with GitHub CLI, please run: gh auth login"));
                return Task.CompletedTask;
            },
            ReadinessChecks.Publish, HarnessExit.Refused, "was refused: gh failed: To get started with GitHub CLI, please run: gh auth login", null),
    };

    public static TheoryData<string> FaultNames => [.. Faults.Keys];

    /// <summary>
    /// Each fault is said by <c>check</c> with its code, and the start of a run refuses by it with that code and in those very
    /// words, no step begun and no run made. Red where either leaves the question out: the start's engine reaches its first step.
    /// </summary>
    /// <param name="fault">What is wrong.</param>
    [Theory]
    [MemberData(nameof(FaultNames))]
    public async Task WhatCheckCallsAFault_RefusesAStart_InTheSameWords_BeforeAnythingIsMade(string fault)
    {
        var (repository, runner) = await ReadyAsync();
        using var disposed = repository;
        var around = new Around();
        var (put, check, code, says, _) = Faults[fault];

        await put(repository, around);

        var report = await around.Check(repository.Harness).CheckAsync(repository.Path, FlowServiceTests.Workflow, Token);
        var found = Assert.Single(report.Findings, finding => finding.Kind == ReadinessKind.Fault && finding.Check == check && finding.What.Contains(says, StringComparison.Ordinal));

        Assert.Equal(code, found.Code);
        Assert.Equal(report.Findings.First(finding => finding.Kind == ReadinessKind.Fault).Code, ReadinessReports.Render(report, json: false).ExitCode);

        var service = FlowServiceTests.Service(repository.Harness, runner, readiness: around.Over(repository.Harness));
        var refused = await service.RunAsync(repository.Path, FlowServiceTests.Workflow, run: null, inputs: null, json: false, cancellationToken: Token).WaitAsync(FlowServiceTests.Bound, Token);

        Assert.Equal(code, refused.ExitCode);
        Assert.Contains(found.What, string.Join('\n', [refused.Message, .. refused.Details ?? []]), StringComparison.Ordinal);
        Assert.Empty(runner.Started);
        Assert.False(Directory.Exists(FlowServiceTests.RunOf(repository).Directory));
    }

    /// <summary>Every reason an agent is not started for has a row above, so that a reason added is asked before a run or said why it cannot be.</summary>
    [Fact]
    public void EveryReasonAnAgentIsNotStartedFor_IsAskedBeforeARun()
        => Assert.Equal(Enum.GetValues<AgentNotStartedBecause>().Order(), Faults.Values.Select(fault => fault.Because).OfType<AgentNotStartedBecause>().Distinct().Order());

    /// <summary>With nothing wrong, <c>check</c> finds nothing at all and exits 0, and a start goes through to its first step: the control of every row above.</summary>
    [Fact]
    public async Task ARepositoryReadyInEverything_IsSaidReady_AndItsRunStarts()
    {
        var (repository, runner) = await ReadyAsync();
        using var disposed = repository;
        var around = new Around();

        var report = await around.Check(repository.Harness).CheckAsync(repository.Path, named: null, Token);

        Assert.Empty(report.Findings.Select(finding => finding.Line));
        Assert.Equal(HarnessExit.Success, ReadinessReports.Render(report, json: false).ExitCode);

        var service = FlowServiceTests.Service(repository.Harness, runner, readiness: around.Over(repository.Harness));
        _ = await service.RunAsync(repository.Path, FlowServiceTests.Workflow, run: null, inputs: null, json: false, cancellationToken: Token).WaitAsync(FlowServiceTests.Bound, Token);

        Assert.Equal("think", runner.Started[0]);
        await around.Publisher.ReceivedWithAnyArgs().PushRefusedAsync(default!, default!, default!, default!, Token);
        await around.Publisher.DidNotReceiveWithAnyArgs().PushAsync(default!, default!, default!, default!, default, default, Token);
    }

    /// <summary>Every fault is said at once, the first a start weighs giving the code, and the document holds each with what mends it.</summary>
    [Fact]
    public async Task SeveralFaults_AreSaidAtOnce_TheFirstGivingTheCode()
    {
        var (repository, runner) = await ReadyAsync();
        using var disposed = repository;
        var around = new Around { Gh = false };

        await GitAsync(repository, "checkout", "--quiet", "--detach");
        repository.Tree.WriteFile("staged.txt", "staged\n");
        await GitAsync(repository, "add", "staged.txt");

        var rendered = ReadinessReports.Render(await around.Check(repository.Harness).CheckAsync(repository.Path, named: null, Token), json: true);
        var document = JsonNode.Parse(Assert.Single(rendered.Data!))!.AsObject();

        Assert.Equal(["exitCode", "summary", "answer", "workflows", "findings", "milliseconds"], document.Select(member => member.Key));
        Assert.Equal((HarnessExit.Refused, "not ready"), (document["exitCode"]!.GetValue<int>(), document["answer"]!.GetValue<string>()));
        Assert.Equal(["checkout", "checkout", "publish", "web-search"], document["findings"]!.AsArray().Select(finding => finding!["check"]!.GetValue<string>()));

        var service = FlowServiceTests.Service(repository.Harness, runner, readiness: around.Over(repository.Harness));
        var refused = await service.RunAsync(repository.Path, FlowServiceTests.Workflow, run: null, inputs: null, json: true, cancellationToken: Token).WaitAsync(FlowServiceTests.Bound, Token);

        // The staged paths are whole in the document, though the detached HEAD is what the refusal says first.
        Assert.Equal(["staged.txt"], JsonNode.Parse(Assert.Single(refused.Data!))!["named"]![FlowCheckout.StagedList]!.AsArray().Select(path => path!.GetValue<string>()));
    }

    /// <summary>What could not be asked is no fault: <c>check</c> answers that it is not known, 21, and a start warns of it and goes on.</summary>
    [Fact]
    public async Task ARemoteThatDoesNotAnswer_IsNotKnown_AndHoldsNoStart()
    {
        var (repository, runner) = await ReadyAsync();
        using var disposed = repository;
        var around = new Around();
        _ = around.Publisher.HeadsAsync(default!, default!, Token).ReturnsForAnyArgs<Task<GitRemoteHeads>>(_ => throw new HarnessException(HarnessExit.CommandFailed, "git could not list the branches of origin: no network"));

        var report = await around.Check(repository.Harness).CheckAsync(repository.Path, named: null, Token);
        var rendered = ReadinessReports.Render(report, json: false);

        Assert.Equal(HarnessExit.Incomplete, rendered.ExitCode);
        Assert.StartsWith("not known: ", rendered.Message, StringComparison.Ordinal);
        Assert.Equal((ReadinessChecks.Publish, ReadinessKind.Unknown), (Assert.Single(report.Findings).Check, report.Findings[0].Kind));

        var service = FlowServiceTests.Service(repository.Harness, runner, readiness: around.Over(repository.Harness));
        _ = await service.RunAsync(repository.Path, FlowServiceTests.Workflow, run: null, inputs: null, json: false, cancellationToken: Token).WaitAsync(FlowServiceTests.Bound, Token);

        Assert.Equal("think", runner.Started[0]);
        Assert.Contains(report.Findings[0].What, repository.Harness.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// What a step lacks refuses a start only where the step surely comes: a condition the inputs answer is answered, by what the start is
    /// given; one the run itself decides, and a handler, are warned of with what decides, and the run starts.
    /// </summary>
    /// <param name="push">What the push step says of when it comes.</param>
    /// <param name="given">What the start is given for <c>publish</c>.</param>
    /// <param name="weighs">What it is at that start; null where it is not asked at all.</param>
    [Theory]
    [InlineData("when: input.publish == 'yes'", "no", null)]
    [InlineData("when: input.publish == 'yes'", "yes", ReadinessKind.Fault)]
    [InlineData("when: think.ok", "yes", ReadinessKind.Warning)]
    [InlineData("when: input.publish == 'yes' && think.ok", "no", null)]
    [InlineData("when: look.hasRemote", "no", ReadinessKind.Fault)]
    public async Task APushTheRunMayNotReach_RefusesNoStart(string push, string given, ReadinessKind? weighs)
    {
        var (repository, runner) = await ReadyAsync($$"""
            name: flow
            inputs:
              - name: publish
                default: 'yes'
            steps:
              - name: look
                type: orient
              - name: think
                type: reason
                agent: worker
                prompt: work.md
                outputs: work.json
                tier: balanced
                dependsOn: [look]
              - name: push
                type: push
                remote: origin
                dependsOn: [think]
                {{push}}
            """);
        using var disposed = repository;
        var around = new Around();
        _ = around.Publisher.PushRefusedAsync(default!, default!, default!, default!, Token).ReturnsForAnyArgs("remote: Permission denied");

        var service = FlowServiceTests.Service(repository.Harness, runner, readiness: around.Over(repository.Harness));
        var ended = await service.RunAsync(repository.Path, FlowServiceTests.Workflow, run: null, inputs: [$"publish={given}"], json: false, cancellationToken: Token).WaitAsync(FlowServiceTests.Bound, Token);
        var said = repository.Harness.StandardError.ToString();

        Assert.Equal(weighs == ReadinessKind.Fault, runner.Started.Count == 0);
        Assert.Equal(weighs == ReadinessKind.Fault, ended.ExitCode == HarnessExit.Refused && ended.Message.Contains("step 'push' cannot push", StringComparison.Ordinal));
        Assert.Equal(weighs == ReadinessKind.Warning, said.Contains("Permission denied (step 'push' comes only when think.ok)", StringComparison.Ordinal));
        Assert.Equal(weighs is null, around.Publisher.ReceivedCalls().All(call => call.GetMethodInfo().Name != nameof(IGitPublisher.PushRefusedAsync)));
    }

    /// <summary>A handler's model without a key is a warning, at a start and at a resume after the step it waits on: nothing says its cause will come.</summary>
    [Fact]
    public async Task AHandlersMissingKey_RefusesNoStart_AndNoResume()
    {
        var (repository, runner) = await ReadyAsync("""
            name: flow
            steps:
              - name: look
                type: orient
              - name: mend
                type: reason
                agent: worker
                prompt: work.md
                outputs: work.json
                tier: balanced
                on: {step: look, outcome: failure}
                then: hold
              - name: hold
                type: pause
                question: go on?
                options: [go]
                dependsOn: [look]
            """);
        using var disposed = repository;
        WriteSlot(repository, "OTHER=1\n");
        var service = FlowServiceTests.Service(repository.Harness, runner, readiness: new Around().Over(repository.Harness));

        var paused = await service.RunAsync(repository.Path, FlowServiceTests.Workflow, run: null, inputs: null, json: false, cancellationToken: Token).WaitAsync(FlowServiceTests.Bound, Token);

        Assert.True(paused.ExitCode == FlowExit.Paused, string.Join('\n', [paused.Message, .. paused.Details ?? []]));
        Assert.Contains("step 'mend' comes only after the ending it waits for", repository.Harness.StandardError.ToString(), StringComparison.Ordinal);

        var resumed = await service.ResumeAsync(repository.Path, "r1", json: false, cancellationToken: Token).WaitAsync(FlowServiceTests.Bound, Token);

        Assert.DoesNotContain("cannot go on", resumed.Message, StringComparison.Ordinal);
    }

    /// <summary>A later model of a tier without its key, and a shipped directory not there, are warnings: said, and the repository is ready.</summary>
    [Fact]
    public async Task ALaterModelsMissingKey_IsAWarning()
    {
        var (repository, _) = await ReadyAsync();
        using var disposed = repository;
        WriteSlot(repository, $"ANTHROPIC_API_KEY={Key}\n");

        var report = await new Around().Check(repository.Harness).CheckAsync(repository.Path, named: null, Token);

        Assert.All(report.Findings, finding => Assert.Equal((ReadinessChecks.Keys, ReadinessKind.Warning), (finding.Check, finding.Kind)));
        Assert.Contains(report.Findings, finding => finding.What.Contains("can never take over for step 'think'", StringComparison.Ordinal));
        Assert.Equal(HarnessExit.Success, ReadinessReports.Render(report, json: false).ExitCode);
    }

    /// <summary>An input a start must be given is said as due, never as a fault of the repository's.</summary>
    [Fact]
    public async Task ARequiredInput_IsDue()
    {
        var (repository, _) = await ReadyAsync("name: flow\ninputs:\n  - name: request\n    required: true\nsteps:\n  - name: look\n    type: orient\n");
        using var disposed = repository;

        var report = await new Around().Check(repository.Harness).CheckAsync(repository.Path, named: null, Token);

        Assert.Equal((ReadinessKind.Due, "its start asks for input 'request'"), (Assert.Single(report.Findings).Kind, report.Findings[0].What));
        Assert.Equal(HarnessExit.Success, ReadinessReports.Render(report, json: false).ExitCode);
    }

    private static string Gated(string around, string group) => $"""
        name: flow
        steps:
          - name: {group}
        {around}    steps:
              - name: think
                type: reason
                agent: worker
                prompt: work.md
                outputs: work.json
              - name: hold
                type: pause
                question: go on?
                options: [go]
                dependsOn: [think]
        """;

    /// <summary>
    /// A session over a run is held to what its steps still to come need: with the agent's step done, none starts while the tool
    /// runs elevated and the answer goes on all the same; inside a group that may open another round, or with the agent's step
    /// behind the question, it is refused, and the run stands as it was - and the answer that stops the run is taken.
    /// </summary>
    /// <param name="where">Where the agent's step stands.</param>
    /// <param name="answer">The answer given.</param>
    /// <param name="refused">Whether the answer is refused.</param>
    [Theory]
    [InlineData("before, in a group", "go", false)]
    [InlineData("before, in rounds", "go", true)]
    [InlineData("after", "go", true)]
    [InlineData("after", "abort", false)]
    public async Task AnAnswerThatBeginsASession_IsHeldToTheStepsStillToCome(string where, string answer, bool refused)
    {
        var (repository, runner) = await ReadyAsync(where switch
        {
            "before, in a group" => Gated(string.Empty, "part"),
            "before, in rounds" => Gated("    repeat: {until: 'think.ok ?? false', maxIterations: 3}\n", "rounds"),
            _ => """
                name: flow
                steps:
                  - name: hold
                    type: pause
                    question: go on?
                    options: [go]
                  - name: think
                    type: reason
                    agent: worker
                    prompt: work.md
                    outputs: work.json
                    dependsOn: [hold]
                """,
        });
        using var disposed = repository;
        var harness = repository.Harness;
        var first = FlowServiceTests.Service(harness, runner, readiness: new Around().Over(harness));
        var paused = await first.RunAsync(repository.Path, FlowServiceTests.Workflow, run: null, inputs: null, json: false, cancellationToken: Token).WaitAsync(FlowServiceTests.Bound, Token);
        Assert.True(paused.ExitCode == FlowExit.Paused, string.Join('\n', [paused.Message, .. paused.Details ?? []]));

        var run = FlowServiceTests.RunOf(repository);
        var before = File.ReadAllText(run.FlowFile);
        var elevated = FlowServiceTests.Service(harness, runner, readiness: new Around { Platform = new Elevation(elevated: true) }.Over(harness));
        var ended = await elevated.AnswerAsync(repository.Path, "r1", answer, question: null, text: null, textFile: null, again: false, json: false, cancellationToken: Token).WaitAsync(FlowServiceTests.Bound, Token);

        Assert.Equal(refused, ended.Message.Contains("run 'r1' cannot go on: ", StringComparison.Ordinal));

        if (refused)
        {
            Assert.Equal(HarnessExit.Refused, ended.ExitCode);
            Assert.Equal(before, File.ReadAllText(run.FlowFile));
            Assert.Equal("open", harness.OrchestrationStore.ReadSpeltQuestions(run)!.Questions[0].State);
        }
        else
        {
            Assert.NotEqual(before, File.ReadAllText(run.FlowFile));
        }
    }

    /// <summary>A resume and a changed answer are held to the same: each is refused before the run is claimed, and goes on once nothing stands in the way.</summary>
    /// <param name="changes">Whether an answer is changed, in place of a resume.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AResumeAndAChangedAnswer_AreRefusedBeforeTheRunIsClaimed(bool changes)
    {
        var (repository, _, runner) = await FlowServiceTests.AmendedAsync();
        using var disposed = repository;
        var harness = repository.Harness;
        var service = FlowServiceTests.Service(harness, runner);
        _ = await service.RunAsync(repository.Path, FlowServiceTests.Workflow, run: null, inputs: ["request=build the thing"], json: false, cancellationToken: Token).WaitAsync(FlowServiceTests.Bound, Token);
        _ = await service.AnswerAsync(repository.Path, "r1", "go", question: null, text: null, textFile: null, again: false, json: false, cancellationToken: Token).WaitAsync(FlowServiceTests.Bound, Token);
        var run = FlowServiceTests.RunOf(repository);
        var before = File.ReadAllText(run.FlowFile);

        Assert.Contains("run 'r1' cannot go on: ", (await GoOnAsync(elevated: true)).Message, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllText(run.FlowFile));
        Assert.DoesNotContain("cannot go on", (await GoOnAsync(elevated: false)).Message, StringComparison.Ordinal);

        Task<CommandOutcome> GoOnAsync(bool elevated)
        {
            var around = new Around { Platform = new Elevation(elevated) };
            WriteSlot(repository, $"CLAUDE_EXECUTABLE={harness.ProcessRunner.Locate("dotnet").Path}\n");
            var asked = FlowServiceTests.Service(harness, runner, readiness: around.Over(harness));

            return (changes
                ? asked.AnswerAsync(repository.Path, "r1", "stay", question: null, text: null, textFile: null, again: true, json: false, cancellationToken: Token)
                : asked.ResumeAsync(repository.Path, "r1", json: false, cancellationToken: Token)).WaitAsync(FlowServiceTests.Bound, Token);
        }
    }

    /// <summary>The command itself, over a repository <c>init</c> made on its base with no remote: one document, its code the process's, and nothing written.</summary>
    [Fact]
    public async Task TheCommand_AnswersWithOneDocument_AndWritesNothing()
    {
        var (repository, _) = await ReadyAsync("name: flow\nsteps:\n  - name: look\n    type: orient\n");
        using var disposed = repository;
        await GitAsync(repository, "remote", "remove", "origin");
        await GitAsync(repository, "add", "-A");
        await GitAsync(repository, "commit", "--quiet", "-m", "all");

        var answered = await CliRunner.RunAsync(["check", "--directory", repository.Path, "--json"], Token);
        var document = JsonNode.Parse(answered.StandardOutput)!.AsObject();

        Assert.Equal((HarnessExit.Success, "ready"), (answered.ExitCode, document["answer"]!.GetValue<string>()));
        Assert.Equal(["flow"], document["workflows"]!.AsArray().Select(name => name!.GetValue<string>()));
        Assert.Empty((await repository.Harness.RunGitAsync(repository.Path, ["status", "--porcelain"], Token)).StandardOutput);

        File.WriteAllText(Path.Combine(repository.Path, ".harness-config", "config.json"), "{");

        var unread = await CliRunner.RunAsync(["check", "--directory", repository.Path, "--json"], Token);
        var said = JsonNode.Parse(unread.StandardOutput)!.AsObject();

        Assert.Equal((HarnessExit.ConfigInvalid, "not ready"), (unread.ExitCode, said["answer"]!.GetValue<string>()));
        Assert.Equal(("repository", "fault", ".harness-config/config.json"), (said["findings"]![0]!["check"]!.GetValue<string>(), said["findings"]![0]!["kind"]!.GetValue<string>(), said["findings"]![0]!["file"]!.GetValue<string>()));
    }

    /// <summary>A workflow nobody declares is no finding of the repository's: a name given wrongly, 10.</summary>
    [Fact]
    public async Task AWorkflowNobodyDeclares_IsAUsageError()
    {
        var (repository, _) = await ReadyAsync();
        using var disposed = repository;

        Assert.Equal(HarnessExit.UsageError, (await CliRunner.RunAsync(["check", "nosuch", "--directory", repository.Path], Token)).ExitCode);
    }
}
