using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;

using NSubstitute;

namespace DssHarness.Tests;

/// <summary>The kit's guard that no run names a step by its key (<see cref="SaidKeys"/>): where a key is said, and every surface it is looked for on.</summary>
public sealed class SaidKeysTests
{
    private const string Key = "_0123456789abcdef0123456789abcdef";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// What a test's services say is read whole while they say more, as a row that waits for a line reads it: every read ends
    /// at a line's end and none fails. Red where the writer is a text builder no lock holds: the read fails as it grows.
    /// </summary>
    [Fact]
    public void WhatIsSaid_IsReadWhole_WhileMoreIsSaid()
    {
        const int Lines = 20_000;
        using var said = SaidKeys.Writer("a test's output");
        var writing = TestThread.Start(() =>
        {
            for (var line = 0; line < Lines; line++)
            {
                said.WriteLine("a line of a run, long enough that the builder grows");
            }
        });

        try
        {
            string read;

            do
            {
                read = said.ToString();
                Assert.True(read.Length == 0 || read.EndsWith(said.NewLine, StringComparison.Ordinal), "a read ended within a line");
            }
            while (!writing.Join(TimeSpan.Zero));
        }
        finally
        {
            // It writes a count of lines, so it ends by itself, and before the writer is let go of.
            writing.Join();
        }

        Assert.Equal(Lines, said.ToString().Split(said.NewLine, StringSplitOptions.RemoveEmptyEntries).Length);
    }

    /// <summary>A key is said where a text names one, whole or by its first digits - never where it is a path's, the directory its step is kept in, nor where it is the end of a longer name.</summary>
    [Theory]
    [InlineData($"step '{Key}' failed", 6)]
    [InlineData(Key, 0)]
    [InlineData($"waits on one, {Key}", 14)]
    [InlineData("step _01234567 failed", 5)]
    [InlineData($@"its record: C:\run\steps\{Key}\step.json", null)]
    [InlineData($"read run/agents/a1/steps/{Key}/notes.md of '{Key}'", 72)]
    [InlineData($"sweep{Key}", null)]
    [InlineData("rounds#2.items[0].build_0", null)]
    public void AKey_IsFoundWhereATextNamesIt(string said, int? at)
        => Assert.Equal(at, SaidKeys.KeyIn(said, conversation: false));

    /// <summary>
    /// The guard reads a key by the layout's own mark and count of digits (<c>OrchestratorLayout.StepDirectoryMark</c>,
    /// <c>OrchestratorLayout.StepDirectoryDigits</c>): a key the layout makes is found whole, a start of it long enough to be
    /// one's is found, and the mark with one digit more than a key holds is no key. Red where the guard's pattern spells a
    /// key's mark or count apart from the layout's, so a key the layout makes could pass it unseen.
    /// </summary>
    [Fact]
    public void AKeyAsTheLayoutMakesOne_IsFoundWhole_AndOneDigitMoreIsNoKey()
    {
        var key = FlowInstanceId.KeyOf("build");

        Assert.Equal(Core.Orchestration.OrchestratorLayout.StepDirectoryMark.Length + Core.Orchestration.OrchestratorLayout.StepDirectoryDigits, key.Length);
        Assert.Equal(key, SaidKeys.KeysPattern.Match($"step '{key}' failed").Value);
        Assert.Equal(key[..9], SaidKeys.KeysPattern.Match($"step '{key[..9]}' failed").Value);
        Assert.DoesNotMatch(SaidKeys.KeysPattern, $"step '{key}0' failed");
        Assert.DoesNotMatch(SaidKeys.KeysPattern, $"step '{key[..8]}' failed");
    }

    /// <summary>
    /// The keys row an agent that reads a run's records is given (<see cref="FlowStatus.Keys"/>) is a key's place in an
    /// agent's kept conversation: each of its lines - the one its label opens and each after it - begins with a step's key.
    /// The same key anywhere else in it is found: in another row, after a step's name in the row, or on a line that goes on
    /// another row. Red where the guard reads the row's lines as any text (SaidKeys.KeysRowKeys), and where it lets a key by
    /// on a line no keys row opens.
    /// </summary>
    /// <param name="said">The text.</param>
    /// <param name="at">Where a key is found; null where none is.</param>
    [Theory]
    [InlineData($"run 'r' as of now\nkeys      {Key} gate", null)]
    [InlineData($"run 'r' as of now\nkeys      {Key} gate\n          {Key} gate.s1\nThe records:", null)]
    [InlineData($"run 'r' as of now\nkeys      agents/a1/steps/{Key} gate\n          steps/{Key} gate.s1", null)]
    [InlineData($"run 'r' as of now\nwaits     {Key} gate", 28)]
    [InlineData($"keys      gate {Key}", 15)]
    [InlineData($"waits     gate\n          {Key} gate", 25)]
    [InlineData($"keys      {Key} gate\nThe records:\n          {Key} gate", 72)]
    public void AKeyInTheKeysRow_IsInItsPlace_AndTheSameKeyElsewhereIsFound(string said, int? at)
        => Assert.Equal(at, SaidKeys.KeyIn(said, conversation: true));

    /// <summary>
    /// The keys row is a key's place only where an agent's prompt or conversation is kept - its first message (user.md), a
    /// stored stream, a file in a sessions directory - for there the prompt a reporter or an analyst was given is kept; in
    /// what a person is shown the same row is a key said: a command's line, and the facts a call keeps (facts.md). Red where
    /// the guard lets the row by in every text it holds (SaidKeys.KeyIn, SaidKeys.HoldRecords, SaidKeys.Hold).
    /// </summary>
    [Fact]
    public void AKeysRow_IsInItsPlaceInAnAgentsKeptConversationAlone_AndFoundInACommandsLineAndInFacts()
    {
        var row = $"run 'r' as of now\nkeys      {Key} gate";
        var message = System.Text.Json.JsonSerializer.Serialize(new[] { new { role = "user", content = row } });

        Assert.Equal(28, SaidKeys.KeyIn(row, conversation: false));
        Assert.Equal(34, SaidKeys.KeyIn($"run 'r' as of now\nkeys      steps/{Key} gate", conversation: false));
        SaidKeys.Hold("a command's line", row);

        using (var temp = new TempDirectory())
        {
            var call = Path.Combine(temp.Path, DssHarness.Core.Repository.HarnessLayout.OrchestratorsDirectoryName, "r", DssHarness.Core.Orchestration.OrchestratorLayout.AsksDirectoryName, "20261219-000000");
            var session = Path.Combine(call, DssHarness.Core.Orchestration.OrchestratorLayout.SessionsDirectoryName, "s1");

            Directory.CreateDirectory(session);
            File.WriteAllText(Path.Combine(call, "facts.md"), row);
            File.WriteAllText(Path.Combine(call, DssHarness.Core.Orchestration.OrchestratorLayout.StepUserFileName), row);
            File.WriteAllText(Path.Combine(session, DssHarness.Core.Agents.StoredConversation.ConversationFileName), message + "\n");
            File.WriteAllText(Path.Combine(call, DssHarness.Core.Agents.StoredStream.FileName), message + "\n");
        }

        Assert.Equal(
            [$"a command's line names a step by its key, never by its spelling: {row}", $"facts.md names a step by its key, never by its spelling: {row}"],
            SaidKeys.Taken().Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A key a run says is found wherever the kit looks: in what a step's own record keeps, in the run's report, in what a
    /// command answers and its output says, and in what an engine held in memory keeps - so a test that asks nothing of
    /// those fails all the same. A record that names a step by its key whole says none.
    /// </summary>
    [Fact]
    public async Task AKeyARunSays_IsFoundOnEverySurface()
    {
        const string Flow = """
            name: flow
            steps:
              - name: one
                type: orient
            """;
        var failed = FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: $"'{Key}' is red");
        var (repository, runner) = await FlowServiceTests.RepositoryAsync(Flow);
        runner.On("one", failed);

        using (repository)
        {
            _ = await FlowServiceTests.Service(repository.Harness, runner)
                .RunAsync(repository.Path, FlowServiceTests.Workflow, run: "r1", inputs: null, json: false, cancellationToken: Token)
                .WaitAsync(FlowServiceTests.Bound, Token);
        }

        var kept = SaidKeys.Taken();

        foreach (var file in new[] { "step.json", "report.md" })
        {
            Assert.Contains(kept, said => said.StartsWith($"{file} names a step by its key", StringComparison.Ordinal));
        }

        Assert.All(kept, said => Assert.Contains(Key, said, StringComparison.Ordinal));

        var engine = TestAdvice.Coordinator(WorkflowFileParser.Parse("workflows/flow/flow.yml", Flow), runner, Substitute.For<IFlowRunnerFacts>());
        _ = await engine.RunAsync(Token).WaitAsync(FlowServiceTests.Bound, Token);
        Assert.Contains(SaidKeys.Taken(), said => said.StartsWith("the engine names a step by its key", StringComparison.Ordinal));

        SaidKeys.Writer("the standard output").WriteLine($"'{Key}' is red");
        _ = await SaidKeys.Answered(Task.FromResult(new CommandOutcome(HarnessExit.Success, "done", [$"next: {Key}"]) { Data = [$$"""{"next":["{{Key}}"]}"""] }));
        Assert.Equal(
            ["the standard output", "a command's line", "a command's answer"],
            SaidKeys.Taken().Select(said => said[..said.IndexOf(" names a step", StringComparison.Ordinal)]));
    }

    /// <summary>A key in what a step's agent is given is found as the kit's runner is asked the step, whatever the test asks of it: in its prompt, its handoff and what an answer says.</summary>
    [Fact]
    public async Task AKeyAStepsAgentIsGiven_IsFoundAsItsRunnerIsAsked()
    {
        var runner = Substitute.For<IFlowStepRunner>();
        var run = new FlowStepRun(
            new WorkflowStep { Name = "one", Type = "reason" },
            "one",
            Attempt: 1,
            FlowValue.Missing,
            Index: null,
            Iteration: null,
            [new FlowAnswerGiven("q1", "answer", $"as '{Key}' did", "ask", Attempt: 1)],
            Substitute.For<IFlowRunEvents>(),
            Handoff: $"'{Key}' was left",
            Prompts: new Dictionary<string, IReadOnlyList<FlowTemplate.Piece>>(StringComparer.Ordinal)
            {
                ["prompt"] = FlowTemplate.FillAroundSkills($"go on from '{Key}'", _ => new(FlowValue.Missing, 0), out _)!,
            })
        {
            Held = SpeltRun.HeldAmong(OrchestrationKit.Spelt),
        };

        _ = await SaidKeys.Held(runner).RunAsync(run, Token);

        _ = runner.Received(1).RunAsync(run, Token);
        Assert.Equal(
            ["a step's prompt", "a step's handoff", "an answer a step was given"],
            SaidKeys.Taken().Select(said => said[..said.IndexOf(" names a step", StringComparison.Ordinal)]));
    }
}
