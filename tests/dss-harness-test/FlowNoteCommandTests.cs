using DssHarness.Core.Agents;
using DssHarness.Core.Configuration;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary><c>note-agent</c>: a person's hint to the agent of one work item, kept masked, given by the engine that runs the run, and refused where nobody can read it.</summary>
public sealed class FlowNoteCommandTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly TestBound Bound = FlowServiceTests.Bound;

    /// <summary>
    /// A note given while an engine runs the run is read at its poll and given to the agent at work, with the run's secrets
    /// masked; the same one again is sent once; the report says when it was given; and once the item is over, one is refused.
    /// </summary>
    [Fact]
    public async Task ANote_IsGivenByTheRunningEngine_AndRefusedOnceTheItemIsOver()
    {
        const string Key = "a-test-value-in-a-persons-note-7731";
        var (repository, runner, service) = await ReadyAsync();
        using var disposed = repository;
        _ = FlowServiceTests.Appoint(repository, Key);
        var run = FlowServiceTests.RunOf(repository);
        var session = service.RunAsync(repository.Path, FlowServiceTests.Workflow, run: null, inputs: null, json: false, cancellationToken: Token);
        var asked = runner.AskedAsync("build");

        // A run that ends before its agent is asked says why, rather than being waited for.
        if (await Task.WhenAny(asked, session) == session)
        {
            var ended = await session;
            Assert.Fail(string.Join("\n", [ended.Message, .. ended.Details ?? []]));
        }

        var build = await asked;

        var sent = await service.NoteAsync(repository.Path, "r1", "lexer", $"The table is in docs/table.md, {Key}", json: false, Token);

        Assert.Equal((HarnessExit.Success, "note n1 is sent to the agent of work item 'lexer' of run 'r1'"), (sent.ExitCode, sent.Message));
        Assert.Contains("read-orchestrator-report r1 says when it was given, which is not that it was acted on", sent.Details!);
        Assert.Contains("it is a hint and changes nothing of the plan: amend-orchestrator-request r1 \"<what to do instead>\" --item \"lexer\" does", sent.Details!);
        Assert.Contains($"notes: {run.NotesFile}", sent.Details!);

        var taken = await FlowNotesTests.TakenAsync(build).WaitAsync(Bound, Token);
        Assert.Equal(("n1", AgentMessageKind.Note), (taken.Id, taken.Kind));
        Assert.StartsWith("<note id=\"n1\" from=\"the person who runs this work\">\nThe table is in docs/table.md, ***\n</note>\n", taken.Text, StringComparison.Ordinal);

        var again = await service.NoteAsync(repository.Path, "r1", "lexer", $"The table is in docs/table.md, {Key}", json: false, Token);
        Assert.Equal((HarnessExit.Success, "work item 'lexer' of run 'r1' was sent the same note before, as n1; nothing was sent again"), (again.ExitCode, again.Message));

        var none = await service.NoteAsync(repository.Path, "r1", "parser", "x", json: false, Token);
        Assert.Equal(HarnessExit.UsageError, none.ExitCode);
        Assert.StartsWith("--item names 'parser', a work item run 'r1' does not hold: it holds 'lexer'", none.Message, StringComparison.Ordinal);
        Assert.Equal(HarnessExit.UsageError, (await service.NoteAsync(repository.Path, "r1", "lexer", " ", json: false, Token)).ExitCode);

        build.Answer();
        (await runner.AskedAsync("review").WaitAsync(Bound, Token)).Answer();
        (await runner.AskedAsync("mend").WaitAsync(Bound, Token)).Answer();
        _ = await session.WaitAsync(Bound, Token);

        var over = await service.NoteAsync(repository.Path, "r1", "lexer", "too late", json: false, Token);
        Assert.Equal(HarnessExit.Refused, over.ExitCode);
        Assert.StartsWith("work item 'lexer' is over, so no agent is left to read a note and nothing was sent; amend-orchestrator-request r1 ", over.Message, StringComparison.Ordinal);
        Assert.Single(repository.Harness.OrchestrationStore.ReadNotes(run)!.Notes);

        var status = await service.AskStatusAsync(repository.Path, "r1", json: false, Token);
        Assert.Contains("1 of 1 given", string.Join('\n', [status.Message, .. status.Details ?? []]), StringComparison.Ordinal);

        var report = await service.ReadReportAsync(repository.Path, "r1", cancellationToken: Token);
        Assert.Contains("n1 from a person to 'lexer'; given to items[0].build at ", report.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A scanner at the run's state, at its notes or at what a step was told refuses no note and changes no word of what became
    /// of one: each is read once it is let go. Red where the read of <c>note-agent</c>, or the notes' own, takes a held file for
    /// one that does not read.
    /// </summary>
    /// <param name="record">The file held.</param>
    [Theory]
    [InlineData("state")]
    [InlineData("notes as one is sent")]
    [InlineData("notes")]
    [InlineData("told")]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public async Task ANotesFileAnotherProgramHolds_IsReadOnceItIsLetGo(string record)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses a read for another program's hold.");

        var (repository, runner, service) = await ReadyAsync();
        using var disposed = repository;
        var harness = repository.Harness;
        var run = FlowServiceTests.RunOf(repository);
        var session = service.RunAsync(repository.Path, FlowServiceTests.Workflow, run: null, inputs: null, json: false, cancellationToken: Token);
        var build = await runner.AskedAsync("build").WaitAsync(Bound, Token);
        _ = await service.NoteAsync(repository.Path, "r1", "lexer", "a hint", json: false, Token);
        _ = await FlowNotesTests.TakenAsync(build).WaitAsync(Bound, Token);
        build.Answer();
        (await runner.AskedAsync("review").WaitAsync(Bound, Token)).Answer();
        (await runner.AskedAsync("mend").WaitAsync(Bound, Token)).Answer();
        _ = await session.WaitAsync(Bound, Token);
        var told = Assert.Single(Directory.EnumerateFiles(run.Directory, OrchestratorLayout.StepToldFileName, SearchOption.AllDirectories));

        var to = Assert.Single(harness.OrchestrationStore.ReadNotes(run)!.Notes).To;

        using var files = new FlowServiceTests.RunsGone.HeldUntilRead(harness.FileSystem, record switch { "state" => run.FlowFile, "told" => told, _ => run.NotesFile });
        var store = new OrchestrationStore(files, harness.Output);

        switch (record)
        {
            case "state":
                var over = await FlowServiceTests.Service(harness, runner, fileSystem: files).NoteAsync(repository.Path, "r1", "lexer", "too late", json: false, Token);
                Assert.Equal(HarnessExit.Refused, over.ExitCode);
                Assert.StartsWith("work item 'lexer' is over", over.Message, StringComparison.Ordinal);
                break;

            case "notes as one is sent":
                Assert.Equal("n2", store.AddNote(run, id => new FlowNote(id, DateTimeOffset.UtcNow, to, "another")).Note.Id);
                break;

            default:
                Assert.Equal("given", Assert.Single(store.NotesOf(run, harness.OrchestrationStore.ReadFlow(run)!)).State);
                break;
        }

        Assert.Equal(1, files.Refused);
    }

    private static async Task<(FlowServiceTests.Repository Repository, FlowNotesTests.Runner Runner, IFlowService Service)> ReadyAsync()
    {
        var agents = AgentProviderTemplates.Read();
        const string Schema = "{ \"type\": \"object\", \"additionalProperties\": false, \"properties\": { } }";
        var (repository, _) = await FlowServiceTests.RepositoryAsync(
            FlowNotesTests.Flow,
            new HarnessConfig
            {
                Workflows = [FlowServiceTests.Workflow],
                Defaults = new() { AgentTier = agents.AgentTier },
                Providers = [.. agents.Providers],
                TierConfig = new Dictionary<string, List<string>>(agents.TierConfig, StringComparer.OrdinalIgnoreCase),
            },
            new Dictionary<string, string>
            {
                ["plan.md"] = "plan it\n",
                ["plan.json"] = "{ \"type\": \"object\", \"additionalProperties\": false, \"required\": [\"list\"], \"properties\": { \"list\": { \"type\": \"array\", \"items\": { \"type\": \"object\", \"additionalProperties\": false, \"required\": [\"name\"], \"properties\": { \"name\": { \"type\": \"string\" } } } } } }",
                ["agents/worker.md"] = "---\nname: worker\ndescription: builds it\n---\nYou build it.\n",
                ["agents/reader.md"] = "---\nname: reader\ndescription: reads it\n---\nYou read it.\n",
                ["work.md"] = "build it\n",
                ["review.md"] = "review it\n",
                ["mend.md"] = "mend it\n",
                ["work.json"] = Schema,
                ["review.json"] = Schema,
                ["mend.json"] = Schema,
            });
        var runner = new FlowNotesTests.Runner();
        return (repository, runner, FlowServiceTests.Service(repository.Harness, runner));
    }
}
