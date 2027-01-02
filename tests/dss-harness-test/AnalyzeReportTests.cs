using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The analysis of a run's report: one agent reads the deterministic report and brings its pain points, its answer
/// held to the schema the tool ships and to the report's own numbers - a citation the report does not hold asked
/// again for while a retry of its model is left, then refused - the analysis kept beside the report it read with the report's hash, its
/// spend the person's and never the run's, and the verb refused where tierConfig names no reporting tier.
/// </summary>
public sealed class AnalyzeReportTests
{
    /// <summary>
    /// What one analysis was answered with holds an analysis or a reason with its code, never both: given, it holds no reason
    /// and the code that says it passed, and a run made - never given over a run no launch of which began; ungiven, no
    /// analysis and a code that never says it passed - each made by its one factory, whether a run was made, the model that
    /// served it and what it cost read from the run's spend alone by their one owner (FlowAskedCost): a run was made only
    /// where a launch of it began, so an ungiven one whose run was never begun - no spend, or one whose turns were counted
    /// with no launch begun - holds no model and no cost, in the answer and in its document alike, and one whose launch
    /// began with no turn reported is a run made at no cost counted - and a command stopped before any analyst was asked
    /// holds no cost. Red where a given analysis keeps a reason or takes an unbegun run (FlowAnalysed.Given), an ungiven
    /// one an analysis or a passing code (FlowAnalysed.Ungiven), a run is read as made, or a model or a cost said, without
    /// a launch of it begun (FlowAskedCost), the refused document's cost is read otherwise (FlowReports.AnalysisObject), or
    /// the stopped document holds a cost.
    /// </summary>
    [Fact]
    public async Task WhatAnAnalysisWasAnsweredWith_HoldsAnAnalysisOrAReason_NeverBoth()
    {
        var providers = PricedProviders();
        var turn = new AgentUsage(InputTokens: 100_000, OutputTokens: 0, CacheReadTokens: 0, CacheWriteTokens: 0, CacheWrite1hTokens: 0, Searches: 0);
        var spend = await BegunAsync(providers, "m");
        var unbegun = new AgentRunSpend(providers, "m");

        await spend.EmitAsync(new UsageReported(turn, turn));
        await unbegun.EmitAsync(new UsageReported(turn, turn));

        var analysis = new FlowAnalysis("the summary", [], []);
        var given = FlowAnalysed.Given(analysis, spend);
        var ungiven = FlowAnalysed.Ungiven("no key", HarnessExit.Refused, spend: null);
        var neverBegun = FlowAnalysed.Ungiven("stopped before its launch", HarnessExit.Cancelled, unbegun);
        var unreported = FlowAnalysed.Ungiven("no answer held", HarnessExit.CommandFailed, await BegunAsync(providers, "m"));
        var stopped = JsonNode.Parse(FlowReports.AnalysisStopped(HarnessExit.Refused, "stopped"))!;
        var refusedUnbegun = JsonNode.Parse(FlowReports.AnalysisRefused(HarnessExit.Cancelled, "stopped", "hash", neverBegun, "the record"))!;
        var refusedUnreported = JsonNode.Parse(FlowReports.AnalysisRefused(HarnessExit.CommandFailed, "refused", "hash", unreported, "the record"))!;

        Assert.Equal<(FlowAnalysis?, string?, int, bool, string?, double?, long?, string?)>(
            (analysis, null, HarnessExit.Success, true, "m", 0.5, 100_000, null),
            (given.Analysis, given.WhyNot, given.ExitCode, given.Cost.Ran, given.Cost.Model, given.Cost.Usd, given.Cost.Tokens, given.Cost.Uncounted));
        Assert.Equal<(FlowAnalysis?, string?, int, bool, string?, double?, long?, string?)>(
            (null, "no key", HarnessExit.Refused, false, null, null, null, null),
            (ungiven.Analysis, ungiven.WhyNot, ungiven.ExitCode, ungiven.Cost.Ran, ungiven.Cost.Model, ungiven.Cost.Usd, ungiven.Cost.Tokens, ungiven.Cost.Uncounted));
        Assert.Equal<(bool, string?, double?, long?)>((false, null, null, null), (neverBegun.Cost.Ran, neverBegun.Cost.Model, neverBegun.Cost.Usd, neverBegun.Cost.Tokens));
        Assert.Equal<(bool, string?, double?, long?, double)>((true, "m", null, null, 0), (unreported.Cost.Ran, unreported.Cost.Model, unreported.Cost.Usd, unreported.Cost.Tokens, unreported.Cost.Dollars.Counted));
        Assert.Throws<ArgumentOutOfRangeException>(() => FlowAnalysed.Ungiven("it passed", HarnessExit.Success, spend));
        Assert.Throws<ArgumentException>(() => FlowAnalysed.Given(analysis, unbegun));
        Assert.Equal<(JsonNode?, JsonNode?)>((null, null), (stopped["analysis"], stopped["cost"]));
        Assert.True(stopped.AsObject().ContainsKey("cost"));
        Assert.Null(refusedUnbegun["cost"]);
        Assert.Equal("m", (string?)refusedUnreported["cost"]?["model"]);
    }

    /// <summary>A configuration's providers holding one priced model, <c>m</c>, on the <c>reporting</c> tier: a million input tokens cost 5 dollars.</summary>
    internal static AgentProviders PricedProviders()
    {
        var (providers, problems) = AgentProviders.Resolve(new HarnessConfig
        {
            TierConfig = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase) { ["reporting"] = ["m"] },
            Providers =
            [
                new AgentProviderConfig
                {
                    Name = "priced",
                    Type = "anthropic",
                    Api = "https://api.anthropic.com",
                    ApiKeyNames = ["PRICED_KEY"],
                    Client = "claude-api",
                    Currency = "USD",
                    ReadOn = "2026-10-12",
                    Models = [new AgentModelConfig { Code = "m", Name = "M", Tiers = ["reporting"], Efforts = ["high"], ContextTokens = 200000, MaxOutputTokens = 32000, PriceInputMiss = 5, PriceInputHit = 0.5, PriceOutput = 25 }],
                },
            ],
        });

        Assert.Empty(problems);
        return providers!;
    }

    /// <summary>A spend over <paramref name="providers"/> whose run's launch began on <paramref name="model"/>: its session started.</summary>
    internal static async Task<AgentRunSpend> BegunAsync(AgentProviders providers, string model)
    {
        var spend = new AgentRunSpend(providers, model);
        await spend.EmitAsync(new SessionStarted("claude-api", model, "hash", [], [], HandedConversation: false, "priced"));
        return spend;
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Every bound a test of the command waits for: the one of every row that drives the service, which starts git (<see cref="FlowServiceTests.Bound"/>).</summary>
    private static TestBound Bound => FlowServiceTests.Bound;

    private const string Workflow = "flow";

    /// <summary>
    /// One analysis that cites the report's own numbers: the gate's state and the run's status, both as the report
    /// holds them.
    /// </summary>
    private const string Held = """
        {
          "summary": "The run waits on its gate; nothing else has cost it anything.",
          "painPoints": [
            {
              "title": "The run waits on a person",
              "severity": "low",
              "where": ["gate"],
              "evidence": [
                { "section": "steps", "row": "gate", "of": "state" }
              ],
              "impact": "The whole wall time so far, which the report names.",
              "cause": "The gate step asked its question and the run paused for the answer.",
              "recommendation": "Answer the question with answer-orchestrator.",
              "days": 0,
              "workaround": null
            }
          ],
          "noted": []
        }
        """;

    /// <summary>One analysis whose citation names a number the report does not hold.</summary>
    private const string Invented = """
        {
          "summary": "A step cost the run dearly.",
          "painPoints": [
            {
              "title": "A slow step",
              "severity": "high",
              "where": ["gate"],
              "evidence": [
                { "section": "steps", "row": "gate", "of": "tokens" }
              ],
              "impact": "Many dollars.",
              "cause": "It waited.",
              "recommendation": "Raise defaults.report.top.",
              "days": 1,
              "workaround": null
            }
          ],
          "noted": []
        }
        """;

    /// <summary>
    /// A frozen definition the disk will not give is said as one this process could not read, never as one that does not
    /// read, and the analysis answers the failure the store's own read answers (exit 20), never a refusal: the kind of the
    /// store's why is carried to the verb (<see cref="StoreUnread"/>). Red where the kind is dropped.
    /// </summary>
    [Fact]
    public async Task ADefinitionTheDiskWillNotGive_FailsTheAnalysis_SayingItCouldNotBeRead()
    {
        var (harness, temp, _, _, run) = await AnalyzableAsync();
        using var disposed = temp;
        var definition = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), run).DefinitionFile;
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(harness.FileSystem);
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(DssHarness.Core.FileSystem.IFileSystem.OpenRead) && arguments?[0] is string path && path == definition)
            {
                throw new IOException("the disk is unreadable");
            }
        };

        var outcome = await FlowServiceTests.Service(harness, new AskingRunner(), fileSystem: files).AnalyzeReportAsync(temp.Path, run, json: false, cancellationToken: Token).WaitAsync(Bound, Token);

        Assert.Equal(
            (HarnessExit.FileFailed, $"'{definition}' could not be read: the disk is unreadable, so run '{run}' holds no definition to analyse"),
            (outcome.ExitCode, outcome.Message));
    }

    /// <summary>
    /// A good analysis is kept with the report it read - the very bytes its hash names, beside it - and its spend is its
    /// own, never the run's; the analyst is run by the one runner of the records agents, tried again where it fails as
    /// the run's reasoning steps are, given each step's key with its name beside the report, its answer held to the report
    /// by the gate's own check, and every record it left is named.
    /// </summary>
    [Fact]
    public async Task AGoodAnalysis_IsKeptWithTheReportItRead_ByItsHash_AndItsSpendIsItsOwn()
    {
        var (harness, temp, analyst, service, run) = await AnalyzableAsync();
        using var disposed = temp;
        var runDirectory = Path.Combine(temp.Path, ".orchestrators", run);
        var flowBefore = File.ReadAllBytes(Path.Combine(runDirectory, "flow.json"));
        analyst.Answer = step => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: Held);
        analyst.Says.Add(new UsageReported(new AgentUsage(100, 40, 0, 0, 0, 0), new AgentUsage(100, 40, 0, 0, 0, 0)));

        var outcome = await service.AnalyzeReportAsync(temp.Path, run, json: false, cancellationToken: Token).WaitAsync(Bound, Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Contains("This analysis cost", outcome.Message, StringComparison.Ordinal);
        Assert.Contains("It is not counted in the run's budget", outcome.Message, StringComparison.Ordinal);

        // The run's own state is untouched: its spend is not the analysis's.
        Assert.Equal(flowBefore, File.ReadAllBytes(Path.Combine(runDirectory, "flow.json")));

        var asked = Assert.Single(analyst.Asked);
        var directory = asked.RecordDirectory!;

        Assert.StartsWith(runDirectory, directory, StringComparison.Ordinal);
        Assert.Contains($"{Path.DirectorySeparatorChar}analysis{Path.DirectorySeparatorChar}", directory, StringComparison.Ordinal);
        Assert.Equal(runDirectory, asked.Ground!.ReporterRoot);
        Assert.Contains("\"steps\"", asked.Prompt, StringComparison.Ordinal);

        // A step's own record keeps its link alone, never its name: the analyst is given each step's key - its records'
        // directory's name - with its name beside the report, whose rows name the step by its name alone.
        Assert.Contains($"```text\nkeys      steps/{new FlowInstanceTree(keyed: true).Member(null, "gate", 1)} gate\n", asked.Prompt, StringComparison.Ordinal);

        // The prompt is filled as a template, so the placeholder it names is written there with its braces doubled.
        Assert.Contains("each figure a placeholder naming one of its citations by its place in the evidence, `{1}` the first,", Prose.Words(asked.Prompt), StringComparison.Ordinal);
        Assert.Equal((WorkflowDefinition.DefaultMaxRetries, (int?)null), (asked.Retries, asked.BackoffSeconds));
        Assert.NotNull(asked.Output!.Holds);

        // The analysis is kept beside the report it read, the bytes it was given, named by their hash - the same
        // document the verb answers, so the same bytes hash to the same name.
        var analysis = JsonNode.Parse(File.ReadAllText(Path.Combine(directory, "analysis.json")))!;
        Assert.StartsWith("{\n  \"schema\": 1,\n  \"run\": ", File.ReadAllText(Path.Combine(directory, "analysis.json")), StringComparison.Ordinal);
        var report = (await ReportOf(harness, temp, run)).ToJsonString(ReportJson.Options);
        var kept = File.ReadAllText(Path.Combine(directory, OrchestratorLayout.AnalysisReportFileName));

        Assert.Equal(report, kept);
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(kept))), analysis["reportHash"]!.GetValue<string>());
        Assert.True(File.Exists(Path.Combine(directory, "analysis.md")));
        Assert.Equal(100 + 40, analysis["tokens"]!.GetValue<long>());
        Assert.EndsWith(
            string.Join(
                "\n",
                $"records: {directory}",
                $"analysis: {Path.Combine(directory, "analysis.json")}",
                $"analysisMarkdown: {Path.Combine(directory, "analysis.md")}",
                $"report: {Path.Combine(directory, "report.json")}"),
            outcome.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// An analysis paid for stands whatever became of the run as the analyst worked: over a run deleted meanwhile its record is
    /// said not kept, after its cost and in the <c>--json</c> document's summary, which names no record - and no folder of the
    /// run comes back for it.
    /// </summary>
    /// <param name="json">Whether the command answers with its document.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAnalysisWhoseRunIsDeletedAsTheAnalystWorks_Stands_ItsRecordSaidUnkept(bool json)
    {
        var (_, temp, analyst, service, run) = await AnalyzableAsync();
        using var disposed = temp;
        var runDirectory = Path.Combine(temp.Path, ".orchestrators", run);
        analyst.Answer = _ =>
        {
            Directory.Delete(runDirectory, recursive: true);
            return new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: Held);
        };

        var outcome = await service.AnalyzeReportAsync(temp.Path, run, json, cancellationToken: Token).WaitAsync(Bound, Token);
        var unkept = $"the analysis's record '{Assert.Single(analyst.Asked).RecordDirectory}' could not be kept: {OrchestrationReports.NoOrchestrator(run).TrimEnd('.')}";

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.False(Directory.Exists(runDirectory));

        if (json)
        {
            var document = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();
            Assert.Equal(
                ($"the run's report was analysed; {unkept}", string.Empty),
                ((string)document["summary"]!, (string)document["record"]!));
            Assert.NotNull(document["analysis"]);
            return;
        }

        Assert.EndsWith($"\n\n{unkept}", outcome.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// An analysis whose own record a place keeps from being written - <c>analysis.json</c> past a place the walk cannot see
    /// past - stands, paid for, and ends 13 naming the place after it, in text and in its <c>--json</c> summary, its record
    /// said not kept: never an analysis that ends 0 with the place unsaid.
    /// </summary>
    /// <param name="json">Whether the command answers with its document.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAnalysisWhoseRecordAPlaceKeepsUnwritten_Ends13_NamingThePlaceAfterIt(bool json)
    {
        UntoldAtWrite? disk = null;
        var (_, temp, analyst, service, run) = await AnalyzableAsync(files: inner => disk = new UntoldAtWrite(inner, OrchestratorLayout.AnalysisFileName));
        using var disposed = temp;
        analyst.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: Held);

        var outcome = await service.AnalyzeReportAsync(temp.Path, run, json, cancellationToken: Token).WaitAsync(Bound, Token);
        var raised = disk?.Raised;
        Assert.NotNull(raised);
        var unkept = $"the analysis's record '{Assert.Single(analyst.Asked).RecordDirectory}' could not be kept";

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);

        if (json)
        {
            var document = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();
            Assert.Equal(KnownCauses.AfterTheEnd(CommandOutcome.Ok($"the run's report was analysed; {unkept}"), raised, byThePlace: false).Message, outcome.Message);
            Assert.Equal(outcome.Message, (string)document["summary"]!);
            Assert.NotNull(document["analysis"]);
            return;
        }

        Assert.Contains($"\n\n{unkept}\n", outcome.Message, StringComparison.Ordinal);
        Assert.EndsWith(KnownCauses.ThenMet(KnownCauses.Words(raised)), outcome.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The analyst works in its analysis's place, made once through the run's door and held made as it works: the place
    /// stands as the model begins, and once the run is deleted no writer of the model's run makes it, or the run's folder,
    /// again - refused naming the place and the file it was to write - while the analysis it was paid for stands and is
    /// told. Red where a whole write's removal names the directory it was to make (PhysicalFileSystem.Beside).
    /// </summary>
    [Fact]
    public async Task AnAnalysissPlace_IsMadeOnce_AndNoWriterBringsItsRunBackOnceDeleted()
    {
        var (harness, temp, analyst, service, run) = await AnalyzableAsync();
        using var disposed = temp;
        var runDirectory = Path.Combine(temp.Path, ".orchestrators", run);
        var stood = false;
        Exception? writer = null;
        analyst.Answer = step =>
        {
            stood = Directory.Exists(step.RecordDirectory);
            Directory.Delete(runDirectory, recursive: true);
            writer = Record.Exception(() => harness.FileSystem.WriteAllTextAtomic(Path.Combine(step.RecordDirectory!, "result.json"), "{}", Token));
            return new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: Held);
        };

        var outcome = await service.AnalyzeReportAsync(temp.Path, run, json: false, cancellationToken: Token).WaitAsync(Bound, Token);
        var served = Assert.Single(analyst.Asked);

        Assert.True(stood);
        Assert.Equal(
            $"'{served.RecordDirectory}' was removed, and is not made again, so '{Path.Combine(served.RecordDirectory!, "result.json")}' at or beneath it was not made",
            Assert.IsType<PlaceRemovedException>(writer).Message);
        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.False(Directory.Exists(runDirectory));
    }

    /// <summary>
    /// A run deleted after an analysis's place is made and before its analyst's run begins - as the analyst's work folder is
    /// made - refuses the analysis (13) in the removal's words, no model asked, no record written and no folder of the run
    /// made again. Red where the removal is read as a defect (RecordsAgentRunner, KnownCauses.Meaning).
    /// </summary>
    [Fact]
    public async Task AnAnalysisWhoseRunIsDeletedBeforeItsAnalystBegins_IsRefusedInTheRemovalsWords_NoModelAsked()
    {
        string? work = null;
        string? runDirectory = null;
        // The run's own advisor makes a work folder as the run is made, before the analysis is asked: passed over.
        var (_, temp, analyst, service, run) = await AnalyzableAsync(files: inner => new AtTheMakeOf(inner, OrchestratorLayout.WorkDirectoryName, made =>
        {
            if (runDirectory is null)
            {
                return;
            }

            work = Path.GetFullPath(made);
            Directory.Delete(runDirectory, recursive: true);
        }));
        using var disposed = temp;
        runDirectory = Path.Combine(temp.Path, ".orchestrators", run);

        var outcome = await service.AnalyzeReportAsync(temp.Path, run, json: false, cancellationToken: Token).WaitAsync(Bound, Token);

        Assert.NotNull(work);
        Assert.Equal(
            (HarnessExit.Refused, $"analyze-orchestrator-report was refused: no model analysed it: '{Path.GetDirectoryName(work)}' was removed, and is not made again, so '{work}' at or beneath it was not made"),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal(["records: none was written, for no analyst ran"], outcome.Details);
        Assert.Empty(analyst.Asked);
        Assert.False(Directory.Exists(runDirectory));
    }

    /// <summary>
    /// An analysis whose run is deleted - or made again by its name - just before its place is made is refused (13) as gone,
    /// in the analysis's words, no model asked and nothing written: its place is made only through the run's door, so no
    /// folder of the run comes back, and nothing is made in the one made since. Red where the analysis's place is made
    /// outside that door (FlowService.CallPlace).
    /// </summary>
    /// <param name="remade">Whether another run is made by its name.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAnalysisWhoseRunGoesBeforeItsPlaceIsMade_IsRefusedAsGone_NoFolderBack(bool remade)
    {
        var sections = new BeforeTheSection(new HarnessFactory().Output);
        var (harness, temp, analyst, service, run) = await AnalyzableAsync(sections: sections);
        using var disposed = temp;
        var gone = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), run);
        sections.Of = gone.RecordFile;
        sections.Before = () =>
        {
            Directory.Delete(gone.Directory, recursive: true);

            if (remade)
            {
                harness.RunStands(gone);
            }
        };

        var outcome = await service.AnalyzeReportAsync(temp.Path, run, json: false, cancellationToken: Token).WaitAsync(Bound, Token);

        Assert.Equal(
            (HarnessExit.Refused, $"analyze-orchestrator-report was refused: no model analysed it: {(remade ? OrchestrationReports.AnotherMade(run) : OrchestrationReports.NoOrchestrator(run))}"),
            (outcome.ExitCode, outcome.Message));
        Assert.Null(sections.Before);
        Assert.Empty(analyst.Asked);

        if (remade)
        {
            Assert.Equal([gone.RecordFile], Directory.EnumerateFiles(gone.Directory, "*", SearchOption.AllDirectories));
            return;
        }

        Assert.False(Directory.Exists(gone.Directory));
    }

    /// <summary>
    /// A run deleted as the analyst's runner opens its records - its stored stream, the analysis's place gone before the run
    /// was begun - refuses the analysis (13) in the removal's words as an analyst that never ran: no cost said, no record
    /// kept, "none was written". Red where the run counts as made before the runner began it (RecordsAgentRunner): the
    /// analyst's run said to have given no analysis, at an unknown cost.
    /// </summary>
    [Fact]
    public async Task AnAnalysisWhoseRunIsDeletedAsItsAnalystOpensItsStream_IsRefusedAsNoAnalystRan()
    {
        string? place = null;
        var (harness, temp, analyst, service, run) = await AnalyzableAsync();
        using var disposed = temp;
        var runDirectory = Path.Combine(temp.Path, ".orchestrators", run);
        analyst.Opens = step =>
        {
            place = Path.TrimEndingDirectorySeparator(Path.GetFullPath(step.RecordDirectory!));
            Directory.Delete(runDirectory, recursive: true);
            StoredStream.Open(harness.FileSystem, step.RecordDirectory!, new Masking()).Dispose();
        };

        var outcome = await service.AnalyzeReportAsync(temp.Path, run, json: false, cancellationToken: Token).WaitAsync(Bound, Token);

        Assert.NotNull(place);
        Assert.Equal(
            (HarnessExit.Refused, $"analyze-orchestrator-report was refused: no model analysed it: '{place}' was removed, and is not made again, so '{place}' at or beneath it was not made"),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal(["records: none was written, for no analyst ran"], outcome.Details);
        Assert.Empty(analyst.Asked);
        Assert.False(Directory.Exists(runDirectory));
    }

    /// <summary>
    /// An analysis whose analyst's stream meets a full disk as it opens ends in the failure's own code and words (16) as an
    /// analyst that never ran: no cost said, and no <c>analysis.json</c> kept for a run that was never made. Red where the run
    /// counts as made before the runner began it (RecordsAgentRunner): an unknown cost said, and a record kept of it.
    /// </summary>
    [Fact]
    public async Task AnAnalysisWhoseAnalystsStreamMeetsAFullDisk_EndsInItsOwnCodeAndWords_NoAnalystRan()
    {
        const string Full = "There is not enough space on the disk.";
        string? record = null;
        var (_, temp, analyst, service, run) = await AnalyzableAsync();
        using var disposed = temp;
        analyst.Opens = step =>
        {
            record = step.RecordDirectory;
            throw new IOException(Full);
        };

        var outcome = await service.AnalyzeReportAsync(temp.Path, run, json: false, cancellationToken: Token).WaitAsync(Bound, Token);

        Assert.NotNull(record);
        Assert.Equal((HarnessExit.FileFailed, $"analyze-orchestrator-report was refused: no model analysed it: {Full}"), (outcome.ExitCode, outcome.Message));
        Assert.DoesNotContain(outcome.Details!, line => line.StartsWith("This analysis cost", StringComparison.Ordinal));
        Assert.False(File.Exists(Path.Combine(record, OrchestratorLayout.AnalysisFileName)));
        Assert.Empty(analyst.Asked);
    }

    /// <summary>
    /// An analysis whose analyst's run was begun but whose setup met a full disk before any launch of it began - the step's
    /// first message not written - ends in the failure's own code and words (16) as an analyst that never ran: no model
    /// named, no cost said, "none was written", and no <c>analysis.json</c> kept. Red where the run counts as made at its
    /// runner's first event rather than once a launch of it began (FlowAskedCost's reading of AgentRunSpend.Began): an unknown cost on
    /// the model it was resolved to, and a record kept of a run never made; or where the failure is read as a defect
    /// (RecordsAgentRunner, KnownCauses.MeaningAmong).
    /// </summary>
    [Fact]
    public async Task AnAnalysisWhoseAnalystsSetupMeetsAFullDisk_EndsInItsOwnCodeAndWords_NoAnalystRan()
    {
        const string Full = "There is not enough space on the disk.";
        var (_, temp, analyst, service, run) = await AnalyzableAsync();
        using var disposed = temp;
        analyst.SetsUp = _ => throw new IOException(Full);

        var outcome = await service.AnalyzeReportAsync(temp.Path, run, json: false, cancellationToken: Token).WaitAsync(Bound, Token);
        var record = Assert.Single(analyst.Asked).RecordDirectory!;

        Assert.Equal((HarnessExit.FileFailed, $"analyze-orchestrator-report was refused: no model analysed it: {Full}"), (outcome.ExitCode, outcome.Message));
        Assert.DoesNotContain(outcome.Details!, line => line.StartsWith("This analysis cost", StringComparison.Ordinal));
        Assert.Equal("records: none was written, for no analyst ran", outcome.Details![^1]);
        Assert.False(File.Exists(Path.Combine(record, OrchestratorLayout.AnalysisFileName)));
    }

    /// <summary>
    /// An analysis whose analyst's launch opened its session on a model its provider served no answer of - the run's end
    /// saying it never started - ends in that run's own code and words as an analyst that never ran: no model named, no
    /// cost said, "none was written", and no <c>analysis.json</c> kept, in the text and in the <c>--json</c> document
    /// alike. The one gate of a run made is FlowAskedCost's reading of AgentRunSpend.Began, which every ending of the
    /// runner reads (RecordsAgentRunner): red where a launch's end that never started leaves its beginning standing.
    /// </summary>
    [Fact]
    public async Task AnAnalysisWhoseAnalystsModelWasServedNoAnswer_NamesNoModel_KeepsNoRecord()
    {
        const string Unserved = "the account is not served the model";
        var (_, temp, analyst, service, run) = await AnalyzableAsync();
        using var disposed = temp;
        var unserved = new AgentRunResult(AgentRunStatus.NotStarted, AgentNotStartedBecause.ConfigurationWrong, Error: Unserved);
        analyst.Answer = step => unserved with { Model = step.Model };

        var text = await service.AnalyzeReportAsync(temp.Path, run, json: false, cancellationToken: Token).WaitAsync(Bound, Token);
        var json = await service.AnalyzeReportAsync(temp.Path, run, json: true, cancellationToken: Token).WaitAsync(Bound, Token);
        var document = JsonNode.Parse(Assert.Single(json.Data))!.AsObject();

        Assert.NotNull(analyst.Asked[0].Model);
        Assert.Equal(
            (unserved.ToOutcome().ExitCode, $"analyze-orchestrator-report was refused: no model analysed it: {Unserved}"),
            (text.ExitCode, text.Message));
        Assert.DoesNotContain(text.Details!, line => line.StartsWith("This analysis cost", StringComparison.Ordinal));
        Assert.Equal("records: none was written, for no analyst ran", text.Details![^1]);
        Assert.Null((JsonNode?)document["cost"]);
        Assert.All(analyst.Asked, asked => Assert.False(File.Exists(Path.Combine(asked.RecordDirectory!, OrchestratorLayout.AnalysisFileName))));
    }

    /// <summary>
    /// The copy of the configuration made for an analyst no model was asked for that cannot be deleted - a place its way
    /// cannot be seen past, or a file another program holds - is said after why there is no analysis, in the text and in the
    /// <c>--json</c> summary, which keeps its own code and words. Red where what kept the copy is told to nobody.
    /// </summary>
    /// <param name="untold">Whether an untold place keeps it, or a program that holds it.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AConfigurationsCopyThatCannotBeDeleted_IsSaidAfterWhyNoModelAnalysed_WhoseCodeStays(bool untold)
    {
        const string Unserved = "the account is not served the model";
        var (_, temp, analyst, service, run) = await AnalyzableAsync(files: inner => new CopyKept(inner, untold));
        using var disposed = temp;
        var unserved = new AgentRunResult(AgentRunStatus.NotStarted, AgentNotStartedBecause.ConfigurationWrong, Error: Unserved);
        analyst.Answer = step => unserved with { Model = step.Model };

        foreach (var json in new[] { false, true })
        {
            var outcome = await service.AnalyzeReportAsync(temp.Path, run, json, cancellationToken: Token).WaitAsync(Bound, Token);
            var copy = Path.Combine(analyst.Asked[^1].RecordDirectory!, HarnessLayout.ConfigFileName);
            var line = $"analyze-orchestrator-report was refused: no model analysed it: {Unserved}; the copy of the configuration made for it, '{copy}', could not be deleted: {KnownCauses.Words(CopyKept.Kept(copy, untold))}";

            Assert.True(File.Exists(copy));
            Assert.Equal((unserved.ToOutcome().ExitCode, line), (outcome.ExitCode, outcome.Message));

            if (json)
            {
                Assert.Equal(line, (string)JsonNode.Parse(Assert.Single(outcome.Data))!["summary"]!);
            }
        }
    }

    /// <summary>A disk that deletes no copy of the configuration kept beside an analysis's records.</summary>
    private sealed class CopyKept(IFileSystem inner, bool untold) : PassThroughFileSystem(inner)
    {
        public static Exception Kept(string path, bool untold)
            => untold ? new UntoldPathException(path, Path.GetDirectoryName(path)!, "is a directory this process may not look in") : new IOException("another program holds it open");

        public override void DeleteFile(string path)
        {
            if (Path.GetFileName(path) == HarnessLayout.ConfigFileName && path.Contains(OrchestratorLayout.AnalysisDirectoryName, StringComparison.Ordinal))
            {
                throw Kept(path, untold);
            }

            base.DeleteFile(path);
        }
    }

    /// <summary>
    /// An analysis whose analyst is stopped before a launch of it began - before its runner is asked, as its launch's
    /// isolation is; as its runner opens its records, its stream opened; or once its run is begun and before its session
    /// starts - ends interrupted (130) as a stopped call does: no model and no cost said, no <c>analysis.json</c> kept, and
    /// its records named, in the text and in the <c>--json</c> document. Red where a stop before a launch began is raised
    /// past the command (RecordsAgentRunner.RunAsync), no record named - wherever it came, its runner asked or not; or where
    /// the run counts as made before a launch of it began (FlowAskedCost's reading of AgentRunSpend.Began), a cost said of it.
    /// </summary>
    /// <param name="stop">Where the stop comes: <c>unasked</c> as the launch's isolation is asked, before its runner is; <c>opens</c> as its runner opens its records; <c>begun</c> once its run is begun (its first event said).</param>
    [Theory]
    [InlineData("unasked")]
    [InlineData("opens")]
    [InlineData("begun")]
    public async Task AnAnalysisWhoseAnalystIsStoppedBeforeItsLaunchBegan_EndsInterrupted_ItsRecordsNamed_NoAnalystRan(string stop)
    {
        var records = new List<string>();
        var stopping = false;
        HarnessFactory? made = null;
        TestIsolation? isolation = null;

        // The isolation of a Claude Code launch is asked before the runner is, over the call's own directory: armed once the
        // run has paused, for the run's own launches asked theirs before.
        isolation = new TestIsolation((config, _) =>
        {
            if (stopping)
            {
                Stopped(made!, isolation!.Asked[^1].LaunchDirectory);
            }

            return LaunchIsolation.Unneeded(AgentIsolationMode.Of(config));
        });
        var (harness, temp, analyst, service, run) = stop == "unasked"
            ? await AnalyzableAsync(claudeCode: await RunReporterTests.DotnetAsync(new HarnessFactory()), isolation: isolation)
            : await AnalyzableAsync();
        using var disposed = temp;
        made = harness;

        // The stop leaves the call's stream opened, so its records stand to be named.
        void Stopped(HarnessFactory factory, string directory)
        {
            records.Add(directory);
            StoredStream.Open(factory.FileSystem, directory, new Masking()).Dispose();
            throw new OperationCanceledException("the person interrupted the run", new CancellationToken(canceled: true));
        }

        switch (stop)
        {
            case "unasked":
                stopping = true;
                break;
            case "opens":
                analyst.Opens = step => Stopped(harness, step.RecordDirectory!);
                break;
            default:
                analyst.SetsUp = step => Stopped(harness, step.RecordDirectory!);
                break;
        }

        var outcome = await service.AnalyzeReportAsync(temp.Path, run, json: false, cancellationToken: Token).WaitAsync(Bound, Token);
        var json = await service.AnalyzeReportAsync(temp.Path, run, json: true, cancellationToken: Token).WaitAsync(Bound, Token);
        var document = JsonNode.Parse(Assert.Single(json.Data))!.AsObject();

        Assert.Equal((HarnessExit.Cancelled, "analyze-orchestrator-report was refused: no model analysed it: Interrupted before completion."), (outcome.ExitCode, outcome.Message));
        Assert.Equal([$"records: {records[0]}", $"stream: {Path.Combine(records[0], StoredStream.FileName)}"], outcome.Details);
        Assert.False(File.Exists(Path.Combine(records[0], OrchestratorLayout.AnalysisFileName)));
        Assert.Equal((HarnessExit.Cancelled, records[1]), ((int)document["exitCode"]!, (string)document["record"]!));
        Assert.Null(document["cost"]);
    }

    /// <summary>
    /// A refused analysis over a run deleted just after the look that found its record standing names that record in its
    /// text's records line as its <c>--json</c> document does: one look at it, for both. Red where the text looks again
    /// (FlowService.AnalysisRecordsOf), which then says no record where the document names one.
    /// </summary>
    [Fact]
    public async Task AnAnalysisWhoseRunGoesAfterItsRecordIsLookedAt_NamesItInItsTextAsInItsDocument()
    {
        RemovedAfterTheWalk? removing = null;
        var (_, temp, analyst, service, run) = await AnalyzableAsync(files: inner => removing = new RemovedAfterTheWalk(inner));
        using var disposed = temp;
        var runDirectory = Path.Combine(temp.Path, ".orchestrators", run);
        removing!.Above = Path.Combine(runDirectory, OrchestratorLayout.AnalysisDirectoryName);
        removing.Removed = runDirectory;
        analyst.Answer = step => new AgentRunResult(AgentRunStatus.InvalidOutput, Error: "no answer held") { Model = step.Model };

        var outcome = await service.AnalyzeReportAsync(temp.Path, run, json: true, cancellationToken: Token).WaitAsync(Bound, Token);
        var directory = Assert.Single(analyst.Asked).RecordDirectory!;
        var document = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();

        Assert.False(Directory.Exists(runDirectory));
        Assert.Equal(directory, (string)document["record"]!);
        Assert.Equal($"records: {directory}", outcome.Details![^1]);
    }

    /// <summary>
    /// A refused analysis paid for over a run deleted as the analyst worked says in its <c>--json</c> summary, as a held one
    /// does, that its record could not be kept - the document's only line - and names no directory, for no file of it stands.
    /// </summary>
    [Fact]
    public async Task ARefusedAnalysisWhoseRunIsDeletedAsTheAnalystWorks_SaysItsRecordUnkeptInItsSummary()
    {
        var (_, temp, analyst, service, run) = await AnalyzableAsync();
        using var disposed = temp;
        var runDirectory = Path.Combine(temp.Path, ".orchestrators", run);
        analyst.Answer = step =>
        {
            Directory.Delete(runDirectory, recursive: true);
            return new AgentRunResult(AgentRunStatus.InvalidOutput, Error: "no answer held") { Model = step.Model };
        };

        var outcome = await service.AnalyzeReportAsync(temp.Path, run, json: true, cancellationToken: Token).WaitAsync(Bound, Token);
        var unkept = $"the analysis's record '{Assert.Single(analyst.Asked).RecordDirectory}' could not be kept: {OrchestrationReports.NoOrchestrator(run).TrimEnd('.')}";
        var document = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();

        Assert.Equal(HarnessExit.CommandFailed, outcome.ExitCode);
        Assert.Equal(
            ($"analyze-orchestrator-report was refused: the analyst's run gave no analysis that holds: no answer held; {unkept}", string.Empty),
            ((string)document["summary"]!, (string)document["record"]!));
        Assert.False(Directory.Exists(runDirectory));
    }

    /// <summary>
    /// An analysis paid for over a run deleted and made again by its name as the analyst worked is the run's it was asked of:
    /// its record is kept in neither - said not kept, for the one by that name now is another - and the new run holds nothing
    /// of it.
    /// </summary>
    [Fact]
    public async Task AnAnalysisWhoseRunIsMadeAgainAsTheAnalystWorks_Stands_ItsRecordKeptInNeither()
    {
        var (harness, temp, analyst, service, run) = await AnalyzableAsync();
        using var disposed = temp;
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), run);
        var made = harness.OrchestrationStore.ReadOrchestrator(layout)!.CreatedAt;
        analyst.Answer = _ =>
        {
            Directory.Delete(layout.Directory, recursive: true);
            harness.RunStands(layout, made.AddTicks(1));
            return new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: Held);
        };

        var outcome = await service.AnalyzeReportAsync(temp.Path, run, json: false, cancellationToken: Token).WaitAsync(Bound, Token);
        var directory = Assert.Single(analyst.Asked).RecordDirectory;

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.EndsWith($"\n\nthe analysis's record '{directory}' could not be kept: {OrchestrationReports.AnotherMade(run).TrimEnd('.')}", outcome.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(directory));
    }

    /// <summary>
    /// The analyst is handed the report as the read verb answers it, what the run's engine is doing read with the records:
    /// a live engine whose advisor seeks an open question's recommendation now is handed that question's answer, taken at
    /// once, as its next step - never the resume, which the live owner refuses.
    /// </summary>
    [Fact]
    public async Task TheAnalyst_IsHandedTheNextStepAsTheLiveEngineTakesIt()
    {
        var (harness, temp, analyst, service, run) = await AnalyzableAsync();
        using var disposed = temp;
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), run);
        var store = harness.OrchestrationStore;
        var questions = store.ReadFlowQuestions(layout)!;
        store.WriteFlowQuestions(layout, questions with { Questions = [questions.Questions[0] with { Recommendation = new FlowRecommendation("sought", Why: "a recommendation is being sought from the advisor") }] });
        store.WriteOwner(layout, new RunOwner(harness.Identity.CurrentMachine, harness.Identity.CurrentId, DateTimeOffset.UtcNow, harness.Identity.Current));
        analyst.Answer = step => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: Held);

        Assert.Equal(HarnessExit.Success, (await service.AnalyzeReportAsync(temp.Path, run, json: false, cancellationToken: Token).WaitAsync(Bound, Token)).ExitCode);

        var kept = JsonNode.Parse(File.ReadAllText(Path.Combine(Assert.Single(analyst.Asked).RecordDirectory!, OrchestratorLayout.AnalysisReportFileName)))!;

        Assert.Equal(
            "question q1 (pause) is open: what now?; a recommendation is being sought from the advisor - its recommendation is being sought: answer with answer-orchestrator r1 <answer> --question q1, taken now and ending the asking",
            Assert.Single(kept["leftForAPerson"]!.AsArray())!.GetValue<string>());
    }

    /// <summary>
    /// A paid analysis whose client moved, inside its launch, past an entry its provider does not serve is given: the launch
    /// that answered began, whatever entry it passed over. Red where an entry not served takes the launch's beginning back
    /// (AgentRunSpend.EmitAsync), which no analysis given can be of (FlowAnalysed.Given).
    /// </summary>
    [Fact]
    public async Task AnAnalysisWhoseClientMovedPastAnEntryNotServed_IsGiven()
    {
        var (_, temp, analyst, service, run) = await AnalyzableAsync();
        using var disposed = temp;
        var turn = new AgentUsage(100, 40, 0, 0, 0, 0);
        analyst.SaysFirst = step =>
        [
            new UsageReported(turn, turn),
            new FallbackStarted(step.Model!, "p", "c", "not-served", "p", "c", "limit", AgentFallback.SentAgain, 1, ThrewAway: false, CreditAsked: false),
            new FallbackPassedOver("not-served", "the model is not given this organization", Unserved: true),
        ];
        analyst.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: Held);

        var json = await service.AnalyzeReportAsync(temp.Path, run, json: true, cancellationToken: Token).WaitAsync(Bound, Token);
        var document = JsonNode.Parse(Assert.Single(json.Data))!.AsObject();

        Assert.Equal(HarnessExit.Success, json.ExitCode);
        Assert.NotNull((JsonNode?)document["analysis"]);
        Assert.Equal((analyst.Asked[0].Model!, 140L), ((string)document["cost"]!["model"]!, (long)document["cost"]!["tokens"]!));
    }

    /// <summary>
    /// What the analyst wrote before its run was stopped is said after why it was, in the text, in <c>--json</c> and in
    /// analysis.json alike: its last refused answer, else its messages, else that it wrote no word, with its calls. Red where a
    /// run that was paid for is said by why it ended alone (RecordsAgentRunner's HeardWords).
    /// </summary>
    /// <param name="wrote">What the analyst did.</param>
    /// <param name="said">What is said after why it ended.</param>
    [Theory]
    [InlineData("answer", "; the last answer it gave, which was refused: {\"summary\":\"it waited\"}")]
    [InlineData("words", "; what it wrote before it ended: I read the report.\nThe gate waited.")]
    [InlineData("calls", "; it wrote no word before it ended, and its 2 call(s), with what each answered, stand in its stream")]
    public async Task WhatTheAnalystWroteBeforeItsRunWasStopped_IsKeptAndSaid(string wrote, string said)
    {
        const string Why = "the client was stopped";
        var (_, temp, analyst, service, run) = await AnalyzableAsync();
        using var disposed = temp;
        analyst.SaysFirst = _ =>
        [
            new ToolCallFinished("t1", true, TimeSpan.Zero, "{}", "found"),
            new ToolCallFinished("t2", true, TimeSpan.Zero, "{}", "found"),
            .. wrote is "calls" ? Array.Empty<AgentEvent>() : [new AssistantMessage("I read the report.", []), new AssistantMessage("The gate waited.", [])],
            .. wrote is "answer" ? [new OutputRepair(1, ["$.output.painPoints: is missing"], """{"summary":"it waited"}""")] : Array.Empty<AgentEvent>(),
        ];
        analyst.Answer = step => new AgentRunResult(AgentRunStatus.Failed, Error: Why) { Model = step.Model };

        var outcome = await service.AnalyzeReportAsync(temp.Path, run, json: true, cancellationToken: Token).WaitAsync(Bound, Token);
        var line = $"analyze-orchestrator-report was refused: the analyst's run gave no analysis that holds: {Why}{said}";
        var kept = JsonNode.Parse(File.ReadAllText(Path.Combine(Assert.Single(analyst.Asked).RecordDirectory!, "analysis.json")))!;

        Assert.Equal((HarnessExit.CommandFailed, line), (outcome.ExitCode, outcome.Message));
        Assert.Equal(line, (string)JsonNode.Parse(Assert.Single(outcome.Data))!["summary"]!);
        Assert.Equal(Why + said, (string)kept["refused"]!);
    }

    /// <summary>
    /// The analyst is held to no count of turns and no minutes, for a paid analysis cut at a bound gives nothing, and is given
    /// what it would look for: its prompt names the workflow the run ran, and the repository's configuration, a copy of which
    /// stands where its reads reach. Red where the shipped agent names a bound (report-analyst.md) and where the copy is not
    /// made (RecordsAgentRunner).
    /// </summary>
    [Fact]
    public async Task TheAnalyst_IsHeldToNoBound_AndGivenTheConfigurationItNames()
    {
        var (_, temp, analyst, service, run) = await AnalyzableAsync();
        using var disposed = temp;
        analyst.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: Held);

        Assert.Equal(HarnessExit.Success, (await service.AnalyzeReportAsync(temp.Path, run, json: false, cancellationToken: Token).WaitAsync(Bound, Token)).ExitCode);

        var asked = Assert.Single(analyst.Asked);
        var config = Path.Combine(asked.RecordDirectory!, HarnessLayout.ConfigFileName);

        Assert.Equal((null, null, null), (asked.Limits.MaxTurns, asked.Limits.MaxBudgetUsd, asked.Limits.MaxDuration));
        Assert.Equal(File.ReadAllText(new HarnessLayout(temp.Path, temp.Path).ConfigFile), File.ReadAllText(config));
        Assert.Contains($"`{config}` is the repository's `config.json` as it is now;", Prose.Words(asked.Prompt), StringComparison.Ordinal);
        Assert.Contains($"`{Path.Combine(temp.Path, ".orchestrators", run)}/{OrchestratorLayout.DefinitionFileName}` holds each step of the workflow", Prose.Words(asked.Prompt), StringComparison.Ordinal);
    }

    /// <summary>
    /// An analyst's client that throws after paid turns is refused with why, and what it spent is still said and kept:
    /// the run's spend and its model outlive the throw, so the cost names them, analysis.json is written with them, and
    /// the refusal names the directory its records are in - in the text and in the --json document alike - where the
    /// throw lost the spend with the result it kept the engine from reading.
    /// </summary>
    [Fact]
    public async Task AClientThatThrowsAfterPaidTurns_StillSaysAndKeepsWhatItSpent()
    {
        var (harness, temp, analyst, service, run) = await AnalyzableAsync();
        using var disposed = temp;
        var turn = new AgentUsage(100, 40, 0, 0, 0, 0);
        analyst.Says.Add(new UsageReported(turn, turn));
        analyst.Throws = true;

        var text = await service.AnalyzeReportAsync(temp.Path, run, json: false, cancellationToken: Token).WaitAsync(Bound, Token);
        var json = await service.AnalyzeReportAsync(temp.Path, run, json: true, cancellationToken: Token).WaitAsync(Bound, Token);

        var served = analyst.Asked[0].Model!;
        var priced = AgentProviders.Resolve(harness.ConfigStore.Load(HarnessFactory.ConfigPath(temp.Path)))!.Providers!.Of(served)
            ?? throw new InvalidOperationException($"'{served}' is no model the configuration lists");
        var document = JsonNode.Parse(Assert.Single(json.Data))!.AsObject();

        Assert.Equal(HarnessExit.InternalError, text.ExitCode);
        Assert.StartsWith("analyze-orchestrator-report was refused: the analyst's run gave no analysis that holds: Unexpected InvalidOperationException: ", text.Message, StringComparison.Ordinal);

        var said = string.Join("\n", text.Details!);

        // The cost names the model that served the turns, as an ask's does.
        Assert.Equal($"This analysis cost {new FlowDollars(AgentPrices.CostOf(priced.Provider, priced.Model, turn)!.Value).Said(format: "0.####")} ({served}, 140 tokens). It is not counted in the run's budget.", text.Details![0]);
        Assert.Contains($"records: {analyst.Asked[0].RecordDirectory!}", said, StringComparison.Ordinal);

        Assert.Equal(HarnessExit.InternalError, (int)document["exitCode"]!);
        Assert.Null((JsonNode?)document["analysis"]!);
        Assert.Equal(
            (served, AgentPrices.CostOf(priced.Provider, priced.Model, turn), turn.AllTokens),
            ((string)document["cost"]!["model"]!, (double?)document["cost"]!["usd"], (long)document["cost"]!["tokens"]!));
        Assert.Equal(analyst.Asked[1].RecordDirectory!, (string)document["record"]!);

        var kept = JsonNode.Parse(File.ReadAllText(Path.Combine(analyst.Asked[0].RecordDirectory!, "analysis.json")))!;

        Assert.Equal((AgentPrices.CostOf(priced.Provider, priced.Model, turn), turn.AllTokens), ((double?)kept["usd"]!, (long)kept["tokens"]!));
    }

    /// <summary>
    /// An analysis a person interrupts after paid turns is answered with what it spent, as every other run that gave no
    /// analysis is: the command ends interrupted, says what it cost and names every record it left - analysis.json written
    /// with the spend, the model that served it and why no analysis holds - in the text and in the --json document alike,
    /// where the interrupt would lose the spend with the run it stopped.
    /// </summary>
    [Fact]
    public async Task AnAnalysisInterruptedAfterPaidTurns_SaysAndKeepsWhatItSpent()
    {
        var (harness, temp, analyst, service, run) = await AnalyzableAsync();
        using var disposed = temp;
        var turn = new AgentUsage(100, 40, 0, 0, 0, 0);
        analyst.Says.Add(new UsageReported(turn, turn));
        analyst.Interrupted = true;

        var text = await service.AnalyzeReportAsync(temp.Path, run, json: false, cancellationToken: Token).WaitAsync(Bound, Token);
        var json = await service.AnalyzeReportAsync(temp.Path, run, json: true, cancellationToken: Token).WaitAsync(Bound, Token);

        var served = analyst.Asked[0].Model!;
        var priced = AgentProviders.Resolve(harness.ConfigStore.Load(HarnessFactory.ConfigPath(temp.Path)))!.Providers!.Of(served)
            ?? throw new InvalidOperationException($"'{served}' is no model the configuration lists");
        var usd = AgentPrices.CostOf(priced.Provider, priced.Model, turn);
        var directory = analyst.Asked[0].RecordDirectory!;
        var document = JsonNode.Parse(Assert.Single(json.Data))!.AsObject();
        var kept = JsonNode.Parse(File.ReadAllText(Path.Combine(directory, "analysis.json")))!;

        Assert.Equal(HarnessExit.Cancelled, text.ExitCode);
        Assert.Equal("analyze-orchestrator-report was refused: the analyst's run gave no analysis that holds: Interrupted before completion.", text.Message);
        Assert.Equal(
            [
                $"This analysis cost {new FlowDollars(usd!.Value).Said(format: "0.####")} ({served}, 140 tokens). It is not counted in the run's budget.",
                $"records: {directory}",
                $"analysis: {Path.Combine(directory, "analysis.json")}",
                $"report: {Path.Combine(directory, "report.json")}",
            ],
            text.Details!);
        Assert.Equal(
            (served, usd, 140L, "Interrupted before completion."),
            ((string)kept["model"]!, (double?)kept["usd"], (long)kept["tokens"]!, (string)kept["refused"]!));

        Assert.Equal(HarnessExit.Cancelled, (int)document["exitCode"]!);
        Assert.Null((JsonNode?)document["analysis"]);
        Assert.Equal((served, usd, 140L), ((string)document["cost"]!["model"]!, (double?)document["cost"]!["usd"], (long)document["cost"]!["tokens"]!));
        Assert.Equal(analyst.Asked[1].RecordDirectory!, (string)document["record"]!);
    }

    /// <summary>
    /// A run that fell back to another model before its client threw is said and kept at the model that served it - the
    /// one its spend's own account priced every turn at - never the model it was resolved to: analysis.json and the --json
    /// document name the model that took over, and what they say it cost is that model's price of the turn.
    /// </summary>
    [Fact]
    public async Task ARunThatFellBackAndThenThrew_IsKeptAtTheModelThatServedIt()
    {
        var (harness, temp, analyst, service, run) = await AnalyzableAsync();
        using var disposed = temp;
        var config = harness.ConfigStore.Load(HarnessFactory.ConfigPath(temp.Path));
        var turn = new AgentUsage(100, 40, 0, 0, 0, 0);
        analyst.SaysFirst = step =>
        {
            var (provider, model) = config.Providers.SelectMany(provider => provider.Models.Select(model => (provider, model))).First(entry => entry.model.Code != step.Model && entry.model.PriceInputMiss is not null);
            return [new FallbackStarted(step.Model!, "first", "first", model.Code, provider.Name, provider.Client, "key refused", AgentFallback.SentAgain, 1, ThrewAway: false, CreditAsked: false)];
        };
        analyst.Says.Add(new UsageReported(turn, turn));
        analyst.Throws = true;

        _ = await service.AnalyzeReportAsync(temp.Path, run, json: false, cancellationToken: Token).WaitAsync(Bound, Token);
        var json = await service.AnalyzeReportAsync(temp.Path, run, json: true, cancellationToken: Token).WaitAsync(Bound, Token);

        var providers = AgentProviders.Resolve(config)!.Providers!;
        var resolved = analyst.Asked[0].Model!;
        var took = ((FallbackStarted)analyst.SaysFirst(analyst.Asked[0])[0]).ToModel;
        var served = providers.Of(took) ?? throw new InvalidOperationException($"'{took}' is no model the configuration lists");
        var first = providers.Of(resolved) ?? throw new InvalidOperationException($"'{resolved}' is no model the configuration lists");
        var usd = AgentPrices.CostOf(served.Provider, served.Model, turn);
        var kept = JsonNode.Parse(File.ReadAllText(Path.Combine(analyst.Asked[0].RecordDirectory!, "analysis.json")))!;
        var document = JsonNode.Parse(Assert.Single(json.Data))!.AsObject();

        // The two models' prices differ, so the cost itself says which model's turn it is.
        Assert.NotEqual(AgentPrices.CostOf(first.Provider, first.Model, turn), usd);
        Assert.Equal((took, usd), ((string)kept["model"]!, (double?)kept["usd"]));
        Assert.Equal((took, usd), ((string)document["cost"]!["model"]!, (double?)document["cost"]!["usd"]));
    }

    /// <summary>
    /// The analyst's answer is held to the report by the structured-output gate itself - the check the runner gives its
    /// output (<see cref="AgentOutput.Holds"/>), asked again for in the analyst's own conversation under the schema's
    /// count of repairs, never by a run asked anew: a citation the report does not hold is a problem at its path; the
    /// check reads only an answer the schema holds; the schema states every rule a text must keep; and an answer that
    /// names no pain point reads.
    /// </summary>
    [Fact]
    public async Task TheAnalystsAnswer_IsHeldToTheReportByTheGate_InItsOwnConversation()
    {
        var (_, temp, analyst, service, run) = await AnalyzableAsync();
        using var disposed = temp;
        analyst.Answer = step => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: Held);

        Assert.Equal(HarnessExit.Success, (await service.AnalyzeReportAsync(temp.Path, run, json: false, cancellationToken: Token).WaitAsync(Bound, Token)).ExitCode);

        var gate = new StructuredOutputGate(Assert.Single(analyst.Asked).Output!, new Masking());
        IReadOnlyList<string> ProblemsOf(string output) => gate.Problems(Envelopes.Of(JsonNode.Parse(output)));

        Assert.Empty(ProblemsOf(Held));
        Assert.Equal(["$.output.painPoints[0].evidence[0]: 'steps', gate.tokens holds nothing in the report"], ProblemsOf(Invented));
        Assert.Equal(["$.output.painPoints[0].evidence[0].row: 3 is not a string"], ProblemsOf(Held.Replace("\"row\": \"gate\"", "\"row\": 3", StringComparison.Ordinal)));
        Assert.Equal(["$.output.summary: \" \" does not match its pattern"], ProblemsOf(Held.Replace("\"The run waits on its gate; nothing else has cost it anything.\"", "\" \"", StringComparison.Ordinal)));
        Assert.Empty(ProblemsOf("""{"summary":"Nothing in the report would have paid for a change.","painPoints":[],"noted":[]}"""));
    }

    /// <summary>
    /// An analysis whose answer the gate refused after its repairs was a paid run: the command is refused naming why,
    /// what it cost and every record it left - the report it read, and analysis.json with why it was refused and its
    /// spend - in text and in --json alike, and the analyst is asked once, its repairs its own conversation's.
    /// </summary>
    [Fact]
    public async Task ARefusedAnalysis_SaysWhatItCostAndNamesEveryRecordItLeft()
    {
        const string Why = "the answer did not read against its schema after 2 repairs: $.output.painPoints[0].evidence[0]: 'steps', gate.tokens holds nothing in the report";
        var (_, temp, analyst, service, run) = await AnalyzableAsync();
        using var disposed = temp;
        analyst.Answer = step => new AgentRunResult(AgentRunStatus.InvalidOutput, Error: Why) { Model = step.Model };
        analyst.Says.Add(new UsageReported(new AgentUsage(100, 40, 0, 0, 0, 0), new AgentUsage(100, 40, 0, 0, 0, 0)));

        var refused = await service.AnalyzeReportAsync(temp.Path, run, json: false, cancellationToken: Token).WaitAsync(Bound, Token);
        var directory = Assert.Single(analyst.Asked).RecordDirectory!;

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.Equal($"analyze-orchestrator-report was refused: the analyst's run gave no analysis that holds: {Why}", refused.Message);
        Assert.StartsWith("This analysis cost ", refused.Details![0], StringComparison.Ordinal);
        Assert.EndsWith($" ({analyst.Asked[0].Model}, 140 tokens). It is not counted in the run's budget.", refused.Details[0], StringComparison.Ordinal);
        Assert.Equal([$"records: {directory}", $"analysis: {Path.Combine(directory, "analysis.json")}", $"report: {Path.Combine(directory, "report.json")}"], refused.Details.Skip(1));

        var analysis = JsonNode.Parse(File.ReadAllText(Path.Combine(directory, "analysis.json")))!;
        Assert.Equal((Why, 140L, (JsonNode?)null), (analysis["refused"]!.GetValue<string>(), analysis["tokens"]!.GetValue<long>(), analysis["analysis"]));

        var json = await service.AnalyzeReportAsync(temp.Path, run, json: true, cancellationToken: Token).WaitAsync(Bound, Token);
        var document = JsonNode.Parse(Assert.Single(json.Data))!;

        Assert.Equal(["exitCode", "summary", "analysis", "reportHash", "cost", "record"], ((JsonObject)document).Select(member => member.Key));
        Assert.Equal((HarnessExit.CommandFailed, (JsonNode?)null, 140L), (document["exitCode"]!.GetValue<int>(), document["analysis"], document["cost"]!["tokens"]!.GetValue<long>()));
        Assert.Equal(analyst.Asked[1].RecordDirectory, document["record"]!.GetValue<string>());
        Assert.Equal(2, analyst.Asked.Count);
    }
    /// <summary>
    /// Where tierConfig names no reporting tier no model is asked: the verb is refused naming the key, says that nothing
    /// was written, and its --json holds no cost and no record.
    /// </summary>
    [Fact]
    public async Task WhereTierConfigNamesNoReportingTier_TheVerbIsRefused_NamingTheKey()
    {
        var (_, temp, analyst, service, run) = await AnalyzableAsync(reporting: false);
        using var disposed = temp;
        analyst.Answer = step => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: Held);

        var outcome = await service.AnalyzeReportAsync(temp.Path, run, json: false, cancellationToken: Token).WaitAsync(Bound, Token);
        var json = await service.AnalyzeReportAsync(temp.Path, run, json: true, cancellationToken: Token).WaitAsync(Bound, Token);
        var document = JsonNode.Parse(Assert.Single(json.Data))!;

        Assert.True(HarnessExit.ConfigInvalid == outcome.ExitCode, $"{outcome.ExitCode}: {outcome.Message}");
        Assert.StartsWith("analyze-orchestrator-report was refused: no model analysed it: tierConfig names no 'reporting' tier", outcome.Message, StringComparison.Ordinal);
        Assert.Equal(["records: none was written, for no analyst ran"], outcome.Details);
        Assert.Equal(((JsonNode?)null, string.Empty), (document["cost"], document["record"]!.GetValue<string>()));
        Assert.Empty(analyst.Asked);
    }

    [Fact]
    public async Task TheJsonAnswer_HoldsTheAnalysisApartFromItsCostAndRecord()
    {
        var (_, temp, analyst, service, run) = await AnalyzableAsync();
        using var disposed = temp;
        analyst.Answer = step => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: Held);

        var outcome = await service.AnalyzeReportAsync(temp.Path, run, json: true, cancellationToken: Token).WaitAsync(Bound, Token);
        var document = JsonNode.Parse(Assert.Single(outcome.Data!))!;

        Assert.Equal(["exitCode", "summary", "analysis", "reportHash", "cost", "record"], ((JsonObject)document).Select(member => member.Key));
        Assert.Equal("The run waits on its gate; nothing else has cost it anything.", document["analysis"]!["summary"]!.GetValue<string>());
        Assert.Contains($"{Path.DirectorySeparatorChar}analysis{Path.DirectorySeparatorChar}", document["record"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A citation is held by the report as its JSON holds it: a row by its id in every section - the second signal of a
    /// kind, a failed attempt, a dollars group inside the totals - a member by its path, a number as a number whatever
    /// form it is written in (an integer, a fraction, thousands grouped) and a text word for word; the steps a point
    /// names are rows of the report's steps, and its impact writes its figures as placeholders of its citations. Each
    /// one that is not is a problem at its path.
    /// </summary>
    [Fact]
    public void EachCitation_IsHeldByARowsId_AMembersPath_AndTheValueTheReportHolds()
    {
        var report = FlowRunReport.Of(FlowRunReportTests.Source());
        JsonNode Analysis(string where, string evidence, string impact)
            => JsonNode.Parse($$"""{"summary":"s","painPoints":[{"title":"t","severity":"high","where":{{where}},"evidence":[{{evidence}}],"impact":"{{impact}}","cause":"c","recommendation":"r"}],"noted":[]}""")!;
        static string Cited(string section, string row, string of, string said)
            => $$"""{"section":"{{section}}","row":"{{row}}","of":"{{of}}","said":"{{said}}"}""";

        Assert.Empty(FlowAnalysisEvidence.Problems(
            Analysis(
                """["b", "a"]""",
                string.Join(
                    ",",
                    Cited("steps", "b", "tokens", "100500"),
                    Cited("steps", "a", "usd", "0.0100"),
                    Cited("errors", "c@1", "exit", "20"),
                    Cited("signals", "slowestStep#2", "said", "a took 10.0 s from its start to its end, its waits in it: its run time was not measured"),
                    Cited("totals", string.Empty, "tokens.input", "180000"),
                    Cited("theRun", string.Empty, "budget.usd", "0.03"),
                    Cited("totals", "model-y", "usd", "0.02"),
                    Cited("people", "q1", "waitedSeconds", "60"),
                    Cited("criticalPath", "b", "seconds", "30.0")),
                "b took {9} and cost {7} of the {6} spent; a cost {2}, and {1} went to b."),
            report));

        Assert.Equal(
            [
                "painPoints[0].where[1]: the report's steps hold no row 'nope' - name a step by its row's id",
                "painPoints[0].evidence[0]: 'steps', b.tokens is 100500, not '999'",
                "painPoints[0].evidence[1]: the section 'steps' is a list: name its row by its id",
                "painPoints[0].evidence[2]: the section 'signals' holds no row 'slowestStep' - name a row by its id",
                "painPoints[0].evidence[3]: 'totals'.tokens is no value: cite a member inside it",
                "painPoints[0].evidence[4]: 'totals'.nothing is no member the report holds",
                "painPoints[0].evidence[5]: 'steps', c.tokens holds nothing in the report",
                "painPoints[0].evidence[6]: 'steps', b.state is \"Done\", not 'done'",
                "painPoints[0].evidence[7]: 'signals', classReopenedTwice#1.said is \"'c-rate' of agent 'item-1' was reopened twice\", not 'reopened'",
                $"painPoints[0].impact: writes '7', {OfItsOwn}",
            ],
            FlowAnalysisEvidence.Problems(
                Analysis(
                    """["b", "nope"]""",
                    string.Join(
                        ",",
                        Cited("steps", "b", "tokens", "999"),
                        Cited("steps", string.Empty, "tokens", "1"),
                        Cited("signals", "slowestStep", "said", "x"),
                        Cited("totals", string.Empty, "tokens", "1"),
                        Cited("totals", string.Empty, "nothing", "1"),
                        Cited("steps", "c", "tokens", "1"),
                        Cited("steps", "b", "state", "done"),
                        Cited("signals", "classReopenedTwice#1", "said", "reopened")),
                    "it cost 7 USD"),
                report));
    }

    /// <summary>
    /// Each placeholder of an impact is written by the tool as the value of the citation it names, in the unit the report
    /// holds that member in and as the report's own words say a value of that unit: a wait and a step's run - a text that
    /// is one number whole - in seconds, the budget's reasoning in minutes, a cost in dollars, a cache share in percent,
    /// tokens as tokens and any other count as the report writes it. The analysis keeps the written impact and, beside it,
    /// the template it was written from, in every form.
    /// </summary>
    [Fact]
    public void EachPlaceholder_IsWrittenAsItsCitedValue_InTheUnitTheReportHoldsItIn()
    {
        const string Template = "q1 waited {1} and b {2} on the path; the run reasoned {3} and spent {4} on model-y, {5} of its input read from the cache; b used {6} over {7}, a ran {8} and c-rate had {9}.";
        var source = FlowRunReportTests.Source();
        var report = FlowRunReport.Of(source with
        {
            Flow = source.Flow with
            {
                Spent = source.Flow.Spent with { Minutes = 90 },
                Steps = [.. source.Flow.Steps.Select(step => step.Instance == "a" ? step with { Measure = step.Measure! with { Ran = 10 } } : step)],
            },
        });
        var answer = AnalysisOf(
            string.Join(
                ",",
                Cited("people", "q1", "waitedSeconds", "60"),
                Cited("criticalPath", "b", "seconds", "30.0"),
                Cited("theRun", string.Empty, "budget.minutes", "90"),
                Cited("totals", "model-y", "usd", "0.02"),
                Cited("totals", string.Empty, "cacheSharePercent", "28.0"),
                Cited("steps", "b", "tokens", "100500"),
                Cited("steps", "b", "tries", "2"),
                Cited("steps", "a", "ran", "10.0"),
                Cited("convergence", "classesReopened:item-1:c-rate", "reopens", "2")),
            Template);

        var rendered = FlowAnalysisEvidence.Rendered(answer, report, out var problems)!;

        // An analysis names what it cites and copies no value: the tool writes each from the report.
        var unsaid = answer.DeepClone();

        foreach (var citation in unsaid["painPoints"]![0]!["evidence"]!.AsArray())
        {
            citation!.AsObject().Remove("said");
        }

        Assert.Equal(rendered["painPoints"]![0]!["impact"]!.GetValue<string>(), FlowAnalysisEvidence.Rendered(unsaid, report, out _)!["painPoints"]![0]!["impact"]!.GetValue<string>());
        Assert.Equal("30", FlowAnalysisEvidence.Rendered(unsaid, report, out _)!["painPoints"]![0]!["evidence"]![1]!["said"]!.GetValue<string>());
        var analysis = System.Text.Json.JsonSerializer.Deserialize<FlowAnalysis>(rendered, DssHarness.Core.FileSystem.JsonStateFile.Options)!;
        var point = Assert.Single(analysis.PainPoints);
        const string Written = "q1 waited 60.0 s and b 30.0 s on the path; the run reasoned 90.0 minutes and spent 0.0200 USD on model-y, 28.0% of its input read from the cache; b used 100500 tokens over 2 tries, a ran 10.0 s and c-rate had 2 reopens.";

        Assert.Empty(problems);
        Assert.Equal((Written, Template), (point.Impact, point.ImpactTemplate));
        Assert.Equal(
            ["title", "severity", "where", "evidence", "impact", "impactTemplate", "cause", "recommendation", "days", "workaround"],
            ((JsonObject)analysis.Document()["painPoints"]![0]!).Select(member => member.Key));
        Assert.Equal((Written, Template), (analysis.Document()["painPoints"]![0]!["impact"]!.GetValue<string>(), analysis.Document()["painPoints"]![0]!["impactTemplate"]!.GetValue<string>()));
        Assert.Contains($"\n  impact: {Written}\n", analysis.Text(), StringComparison.Ordinal);
        Assert.Contains($"\n- impact: {Written}\n", analysis.Markdown(), StringComparison.Ordinal);
    }

    /// <summary>
    /// An impact states no number of its own: a digit anywhere outside a placeholder and an id the report holds is
    /// refused, once for each word it stands in - a bare one, one joined to its unit, one after an id the report holds,
    /// one in brackets or after a currency's sign, any numeral Unicode names, and one glued to a placeholder - while the
    /// report's own ids and the placeholders say nothing; so no measurement passes by how it is written.
    /// </summary>
    [Fact]
    public void ANumberOfTheImpactsOwn_IsRefused_HoweverItIsWritten()
    {
        var report = FlowRunReport.Of(FlowRunReportTests.Source());
        var evidence = string.Join(
            ",",
            Cited("people", "q1", "waitedSeconds", "60"),
            Cited("errors", "c@1", "exit", "20"));

        Assert.Empty(FlowAnalysisEvidence.Problems(AnalysisOf(evidence, "q1 waited {1}; c@1 exited {2}, as c@1.exit says - b@1 and slowestStep#2 are the report's rows."), report));
        Assert.Equal(
            [
                $"painPoints[0].impact: writes '60', {OfItsOwn}",
                $"painPoints[0].impact: writes '3600s', {OfItsOwn}",
                $"painPoints[0].impact: writes 'q1:3600s;', {OfItsOwn}",
                $"painPoints[0].impact: writes '(20)', {OfItsOwn}",
                $"painPoints[0].impact: writes '$0.02,', {OfItsOwn}",
                $"painPoints[0].impact: writes '½', {OfItsOwn}",
                $"painPoints[0].impact: {{1}} touches '0' after it - {Touches}",
                $"painPoints[0].impact: writes '{{1}}0', {OfItsOwn}",
                $"painPoints[0].impact: writes 'b@3', {OfItsOwn}",
            ],
            FlowAnalysisEvidence.Problems(AnalysisOf(evidence, "q1 waited 60 s, the gate 3600s and q1:3600s; c@1 exited (20) for $0.02, ½ of it {1}0 in all, as b@3 did."), report));
    }

    /// <summary>
    /// A word the report holds as an id is written whole, its digits no number of the impact's own: a step whose instance
    /// holds digits - a build2, a windows-2022 - is named as the report names it, while a word the report holds as no id
    /// - a step it never had - is refused, every digit of it read.
    /// </summary>
    [Fact]
    public void AReportsIdWithDigits_IsWrittenWhole_AndAWordItHoldsAsNoIdIsRefused()
    {
        var source = FlowRunReportTests.Source();
        var report = FlowRunReport.Of(source with
        {
            Flow = source.Flow with
            {
                Steps = [.. source.Flow.Steps.Select(step => step.Instance switch { "a" => step with { Instance = "build2" }, "c" => step with { Instance = "windows-2022" }, _ => step })],
            },
        });
        var evidence = Cited("criticalPath", "b", "seconds", "30.0");

        Assert.Equal(["build2", "b", "windows-2022"], report["steps"]!.AsArray().Select(row => row!["id"]!.GetValue<string>()));
        Assert.Empty(FlowAnalysisEvidence.Problems(AnalysisOf(evidence, "build2 and windows-2022 waited on b for {1}; windows-2022's attempt windows-2022@1 failed."), report));
        Assert.Equal(
            [$"painPoints[0].impact: writes 'build3', {OfItsOwn}", $"painPoints[0].impact: writes 'windows-2023', {OfItsOwn}", $"painPoints[0].impact: writes 'build2-fast', {OfItsOwn}"],
            FlowAnalysisEvidence.Problems(AnalysisOf(evidence, "build3 and windows-2023 waited on b for {1}, as build2-fast did."), report));
    }

    /// <summary>
    /// A word is an id only where the report holds it as one - a row's id, a name the id is made of as the row's own
    /// members hold it (a hotspot's item and path), a section's or a member's name - or a citation writes it as its path,
    /// and an id is written whole, its <c>: + @ # /</c> and brackets included, its digits no number of the impact's own: a
    /// hotspot's path whose file name starts with a date, a forEach step's instance, its failed attempt and that attempt's
    /// cited member. The same characters in a word the report holds as no id are refused for their digits: an attempt or a
    /// signal the report never had, and the hotspot's path where the report holds no such hotspot - an analysis cannot pass
    /// a number off as part of a name the report does not hold.
    /// </summary>
    [Fact]
    public void AWordIsAnIdOnlyWhereTheReportOrACitationHoldsIt_AndEveryOtherDigitIsRefused()
    {
        const string Hotspot = "hotspots:rounds#2.items[0]:c-rate:db/migrate/20240101_users.rb";
        var source = FlowRunReportTests.Source();
        var report = FlowRunReport.Of(source with
        {
            Flow = source.Flow with
            {
                Steps = [.. source.Flow.Steps.Select(step => step.Instance == "c"
                    ? step with { Instance = "rounds#2.items[0].fix+2", State = "Done", Output = JsonNode.Parse("""{"hotspots":[{"class":"c-rate","path":"db/migrate/20240101_users.rb","touches":6}]}""") }
                    : step)],
            },
        });
        var evidence = string.Join(
            ",",
            Cited("criticalPath", "b", "seconds", "30.0"),
            Cited("errors", "rounds#2.items[0].fix+2@1", "exit", "20"),
            Cited("convergence", Hotspot, "touches", "6"));

        static IEnumerable<string> Ids(JsonNode? rows)
            => rows!.AsArray().Select(row => row!["id"]!.GetValue<string>());

        // The rows the impact names are the report's own: the step's instance, its failed attempt, its hotspot, a signal.
        Assert.Equal(["a", "b", "rounds#2.items[0].fix+2"], Ids(report["steps"]));
        Assert.Equal(["b@1", "rounds#2.items[0].fix+2@1"], Ids(report["errors"]));
        Assert.Equal([Hotspot], Ids(report["convergence"]!["hotspots"]));
        Assert.Contains("slowestStep#2", Ids(report["signals"]));
        Assert.Empty(FlowAnalysisEvidence.Problems(
            AnalysisOf(evidence, $"the hotspot `db/migrate/20240101_users.rb` of item rounds#2.items[0] ({Hotspot}.touches says {{3}}) cost the gate {{1}}; rounds#2.items[0].fix+2's attempt rounds#2.items[0].fix+2@1 exited {{2}}, as rounds#2.items[0].fix+2@1.exit says - b@1, slowestStep#2 and classesReopened:item-1:c-rate are the report's rows."),
            report));
        Assert.Equal(
            [$"painPoints[0].impact: writes 'b@3,', {OfItsOwn}", $"painPoints[0].impact: writes 'slowestStep#9', {OfItsOwn}", $"painPoints[0].impact: writes 'rounds#2.items[0].fix+2@2.', {OfItsOwn}"],
            FlowAnalysisEvidence.Problems(AnalysisOf(evidence, "the gate waited on b@3, slowestStep#9 and rounds#2.items[0].fix+2@2."), report));
        Assert.Equal(
            [$"painPoints[0].impact: writes '`db/migrate/20240101_users.rb`', {OfItsOwn}"],
            FlowAnalysisEvidence.Problems(
                AnalysisOf(Cited("criticalPath", "b", "seconds", "30.0"), "the hotspot `db/migrate/20240101_users.rb` cost the gate {1}."),
                FlowRunReport.Of(source)));
    }

    /// <summary>
    /// A placeholder names one of its pain point's citations by its place in the evidence, and only one that holds a number
    /// the report measures: <c>{3}</c> past two citations and <c>{0}</c> name none, and one that names a text of words is
    /// refused; one whose citation the report does not hold says nothing more than that citation's own problem.
    /// </summary>
    [Fact]
    public void APlaceholderPastItsEvidence_OrNamingNoNumber_IsRefused()
    {
        var report = FlowRunReport.Of(FlowRunReportTests.Source());

        Assert.Equal(
            [
                "painPoints[0].impact: {2} names 'steps', b.model, which holds no number the report measures - a placeholder is written as a cited number in its unit; cite a number of the report's, or say it in words",
                "painPoints[0].impact: {3} names no citation - its evidence holds 2, and {n} names the n-th of them, from {1}",
                "painPoints[0].impact: {0} names no citation - its evidence holds 2, and {n} names the n-th of them, from {1}",
            ],
            FlowAnalysisEvidence.Problems(
                AnalysisOf(string.Join(",", Cited("criticalPath", "b", "seconds", "30.0"), Cited("steps", "b", "model", "model-y")), "b waited {1} on {2}, {3} in all and {0} more."),
                report));
        Assert.Equal(
            ["painPoints[0].evidence[0]: 'steps', b.tokens is 100500, not '999'"],
            FlowAnalysisEvidence.Problems(AnalysisOf(Cited("steps", "b", "tokens", "999"), "b used {1}."), report));
    }

    /// <summary>
    /// Every count the report holds is said with what it counts, one and more than one, and every number that is no
    /// amount after its label - a failed attempt's exception and first error after the path of the member that holds it -
    /// so no figure of an impact is ever written as a bare number a word beside it could make a cost or a time. Pinned for
    /// every such member of the report's one table of units.
    /// </summary>
    [Fact]
    public void EveryCountTheReportHolds_IsSaidWithWhatItCounts()
    {
        static string Said(string path, string member)
        {
            var unit = FlowRunReport.Units[path];
            return $"{path}: {FlowRunReport.SaidIn(unit, JsonValue.Create(1), member)} / {FlowRunReport.SaidIn(unit, JsonValue.Create(2), member)}";
        }

        Assert.Equal(
            [
                "theRun.sessions: 1 session / 2 sessions",
                "totals.tokens.searches: 1 search / 2 searches",
                "totals.agents: 1 agent / 2 agents",
                "totals.stepsRun: 1 step run / 2 steps run",
                "totals.stepsSkipped: 1 step skipped / 2 steps skipped",
                "totals.stepsFailed: 1 step failed / 2 steps failed",
                "totals.retries: 1 retry / 2 retries",
                "totals.fallbacks: 1 fallback / 2 fallbacks",
                "totals.graph.steps: 1 step given a graph / 2 steps given a graph",
                "totals.graph.pulled.map.pages: 1 map page pulled / 2 map pages pulled",
                "totals.graph.pulled.pack.pages: 1 pack page pulled / 2 pack pages pulled",
                "totals.graph.pulled.pack.nodes: 1 pulled pack node / 2 pulled pack nodes",
                "totals.graph.pulled.pack.used: 1 pulled pack node used / 2 pulled pack nodes used",
                "totals.graph.calls: 1 graph call / 2 graph calls",
                "totals.graph.bodies: 1 body served / 2 bodies served",
                "totals.graph.textHits: 1 text hit / 2 text hits",
                "totals.graph.edits.made: 1 graph edit made / 2 graph edits made",
                "totals.graph.edits.refused: 1 graph edit refused / 2 graph edits refused",
                "totals.graph.wholeFileReads.count: 1 whole-file read / 2 whole-file reads",
                "totals.graph.outlinedReads.count: 1 outlined read / 2 outlined reads",
                "totals.graph.escapes.count: 1 graph escape / 2 graph escapes",
                "totals.graph.escapes.lowConfidence: 1 low-confidence escape / 2 low-confidence escapes",
                "totals.graph.escapes.stated: 1 stated escape / 2 stated escapes",
                "steps[].tries: 1 try / 2 tries",
                "steps[].exit: exit 1 / exit 2",
                "steps[].graph.pack.seeds: 1 pack seed / 2 pack seeds",
                "steps[].graph.pack.nodes: 1 pack node / 2 pack nodes",
                "steps[].graph.pack.used: 1 pack node used / 2 pack nodes used",
                "steps[].graph.pulled.map.pages: 1 map page pulled / 2 map pages pulled",
                "steps[].graph.pulled.pack.pages: 1 pack page pulled / 2 pack pages pulled",
                "steps[].graph.pulled.pack.nodes: 1 pulled pack node / 2 pulled pack nodes",
                "steps[].graph.pulled.pack.used: 1 pulled pack node used / 2 pulled pack nodes used",
                "steps[].graph.calls: 1 graph call / 2 graph calls",
                "steps[].graph.bodies: 1 body served / 2 bodies served",
                "steps[].graph.textHits: 1 text hit / 2 text hits",
                "steps[].graph.edits.made: 1 graph edit made / 2 graph edits made",
                "steps[].graph.edits.refused: 1 graph edit refused / 2 graph edits refused",
                "steps[].graph.wholeFileReads.count: 1 whole-file read / 2 whole-file reads",
                "steps[].graph.outlinedReads.count: 1 outlined read / 2 outlined reads",
                "steps[].graph.escapes.count: 1 graph escape / 2 graph escapes",
                "steps[].graph.escapes.lowConfidence: 1 low-confidence escape / 2 low-confidence escapes",
                "steps[].graph.escapes.stated: 1 stated escape / 2 stated escapes",
                "attempts[].attempt: attempt 1 / attempt 2",
                "attempts[].exit: exit 1 / exit 2",
                "errors[].attempt: attempt 1 / attempt 2",
                "errors[].exit: exit 1 / exit 2",
                "errors[].exception: exception causes level 1 / exception causes level 2",
                "errors[].firstError: firstError line 1 / firstError line 2",
                "convergence.items[].reviewRounds: 1 review round / 2 review rounds",
                "convergence.items[].homeAudits: 1 home audit / 2 home audits",
                "convergence.items[].classes[].sitesConsolidated: 1 site consolidated / 2 sites consolidated",
                "convergence.items[].classes[].sitesDeleted: 1 site deleted / 2 sites deleted",
                "convergence.items[].classes[].cellsPinned: 1 cell pinned / 2 cells pinned",
                "convergence.items[].classes[].neighboursMeasured: 1 neighbour measured / 2 neighbours measured",
                "convergence.items[].classes[].neighboursUnmeasured: 1 neighbour unmeasured / 2 neighbours unmeasured",
                "convergence.items[].classes[].sendBacks: 1 send-back / 2 send-backs",
                "convergence.classesReopened[].reopens: 1 reopen / 2 reopens",
                "convergence.hotspots[].touches: 1 touch / 2 touches",
            ],
            FlowRunReport.Units
                .Where(entry => entry.Value.Kind is FlowUnitKind.Counted or FlowUnitKind.Labelled)
                .Select(entry => Said(entry.Key, entry.Key switch { "errors[].exception" => "exception.causes.level", "errors[].firstError" => "firstError.line", _ => "unread" })));
    }

    /// <summary>
    /// A placeholder stands apart from what would make its figure another measure: a letter, a number, a currency's sign,
    /// a percent or another placeholder touching it on either side, or a sign before it, is refused - a cited count of
    /// tries written after a dollar's sign is no cost of two dollars, a wait glued to an h no hours, and two figures
    /// written together no one figure - while brackets, Markdown's marks and punctuation leave it its own, and a cited
    /// count is written with what it counts.
    /// </summary>
    [Fact]
    public void APlaceholderTouchingALetterANumberASignOrPercent_IsRefused()
    {
        var report = FlowRunReport.Of(FlowRunReportTests.Source());
        var evidence = string.Join(",", Cited("steps", "b", "tries", "2"), Cited("criticalPath", "b", "seconds", "30.0"));

        Assert.Equal(
            "b ran 2 tries (30.0 s), **2 tries**, `30.0 s`; 2 tries - 30.0 s.",
            FlowAnalysisEvidence.Rendered(AnalysisOf(evidence, "b ran {1} ({2}), **{1}**, `{2}`; {1} - {2}."), report, out var problems)!["painPoints"]![0]!["impact"]!.GetValue<string>());
        Assert.Empty(problems);
        Assert.Equal(
            [
                $"painPoints[0].impact: {{1}} touches '$' before it - {Touches}",
                $"painPoints[0].impact: {{2}} touches 'h' after it - {Touches}",
                $"painPoints[0].impact: {{1}} touches 'k' after it - {Touches}",
                $"painPoints[0].impact: {{1}} touches '%' after it - {Touches}",
                $"painPoints[0].impact: {{2}} touches '$' before it - {Touches}",
                $"painPoints[0].impact: {{1}} touches '€' before it - {Touches}",
                $"painPoints[0].impact: {{2}} touches '-' before it - {Touches}",
                $"painPoints[0].impact: {{1}} touches 'z' before it and 'z' after it - {Touches}",
                $"painPoints[0].impact: {{2}} touches '{{1}}' after it - {Touches}",
                $"painPoints[0].impact: {{1}} touches '{{2}}' before it - {Touches}",
            ],
            FlowAnalysisEvidence.Problems(AnalysisOf(evidence, "b's retries cost ${1}, took {2}h, {1}k, {1}%, US${2}, €{1}, -{2}, z{1}z and {2}{1}."), report));
    }

    /// <summary>
    /// A recommendation says what it takes in a person's working days, and the one quick win beside it is a workaround by its
    /// name in the text, the Markdown and the JSON alike, with its days and what it leaves; one that takes no work says so,
    /// with none beside it. Red where a form leaves the estimate or the workaround out, or calls it anything else.
    /// </summary>
    [Fact]
    public void ARecommendation_SaysItsDays_AndAWorkaroundIsCalledOne_InEveryForm()
    {
        var report = FlowRunReport.Of(FlowRunReportTests.Source());
        var kept = Analysed("0.5", """{"does":"Set maxParallel: 2.","days":1,"leaves":"The queue still grows."}""");
        const string quick = "workaround, not the solution: Set maxParallel: 2. Takes: 1 day of a person's work. Leaves unsolved: The queue still grows.";

        Assert.Contains($"\n  recommendation: r\n  takes: 0.5 days of a person's work\n  {quick}", kept.Text(), StringComparison.Ordinal);
        Assert.Contains($"\n- recommendation: r\n- takes: 0.5 days of a person's work\n- {quick}\n- evidence: ", kept.Markdown(), StringComparison.Ordinal);
        Assert.Equal(
            """{"days":0.5,"workaround":{"does":"Set maxParallel: 2.","days":1,"leaves":"The queue still grows."}}""",
            Said(kept));

        var none = Analysed("0", "null");

        Assert.EndsWith("\n  recommendation: r\n  takes: no work", none.Text(), StringComparison.Ordinal);
        Assert.Contains("\n- recommendation: r\n- takes: no work\n- evidence: ", none.Markdown(), StringComparison.Ordinal);
        Assert.Equal("""{"days":0,"workaround":null}""", Said(none));

        FlowAnalysis Analysed(string days, string workaround)
        {
            var rendered = FlowAnalysisEvidence.Rendered(Estimated(days, workaround), report, out var problems);

            Assert.Empty(problems);
            return System.Text.Json.JsonSerializer.Deserialize<FlowAnalysis>(rendered, DssHarness.Core.FileSystem.JsonStateFile.Options)!;
        }

        static string Said(FlowAnalysis analysis)
        {
            var point = analysis.Document()["painPoints"]![0]!;

            return new JsonObject { ["days"] = point["days"]!.DeepClone(), ["workaround"] = point["workaround"]?.DeepClone() }.ToJsonString();
        }
    }

    /// <summary>
    /// An estimate is one a person's work can take, and a workaround says what it does and leaves and stands only beside work:
    /// each that does not is a problem at its member, sent back to the analyst. Red where one is kept as it came.
    /// </summary>
    /// <param name="days">The recommendation's days.</param>
    /// <param name="workaround">The workaround.</param>
    /// <param name="problem">What is said of it.</param>
    [Theory]
    [InlineData("-1", "null", "painPoints[0].days: its estimate is -1 days, and work takes more than none; 0 says that nothing is to be changed")]
    [InlineData("1e400", "null", "painPoints[0].days: 1e400 is no number of a person's working days")]
    [InlineData("0", """{"does":"d","days":1,"leaves":"l"}""", "painPoints[0].workaround: its recommendation takes no work, so there is nothing to work around - say null")]
    [InlineData("2", """{"does":"d","days":0,"leaves":"l"}""", "painPoints[0]: its workaround: its estimate is 0 days, and work takes more than none")]
    [InlineData("2", """{"does":"d","days":1e400,"leaves":"l"}""", "painPoints[0].workaround.days: 1e400 is no number of a person's working days")]
    [InlineData("2", """{"does":"d","days":1,"leaves":" "}""", "painPoints[0]: its workaround says not what it leaves unsolved")]
    public void AnEstimateNoWorkTakes_AndAWorkaroundThatSaysNotWhatItLeaves_AreRefused(string days, string workaround, string problem)
        => Assert.Equal([problem], FlowAnalysisEvidence.Problems(Estimated(days, workaround), FlowRunReport.Of(FlowRunReportTests.Source())));

    /// <summary>The shipped schema asks for each recommendation's days and for a workaround or null. Red where the analyst may leave one out unasked.</summary>
    /// <param name="left">The member left out.</param>
    [Theory]
    [InlineData("days")]
    [InlineData("workaround")]
    public void TheShippedSchema_AsksForTheDaysAndTheWorkaround(string left)
    {
        var schema = JsonNode.Parse(WorkflowTemplates.TextOf($"schemas/{WorkflowTemplates.AnalystSchema}.schema.json")!)!;

        Assert.Contains(left, schema["properties"]!["painPoints"]!["items"]!["required"]!.AsArray().Select(name => name!.GetValue<string>()));
    }

    /// <summary>One analysis whose recommendation takes <paramref name="days"/>, with <paramref name="workaround"/> beside it.</summary>
    private static JsonNode Estimated(string days, string workaround)
        => JsonNode.Parse($$"""{"summary":"s","painPoints":[{"title":"t","severity":"high","where":["b"],"evidence":[{{Cited("criticalPath", "b", "seconds", "30.0")}}],"impact":"b waited {1}.","cause":"c","recommendation":"r","days":{{days}},"workaround":{{workaround}}}],"noted":[]}""")!;

    /// <summary>
    /// The analysis as a whole states no number of its own: the summary, each pain point's title and cause, and each thing
    /// noted and why are refused for a numeral outside an id the report or a citation holds, each at its member, for its
    /// figures are its impacts' and its citations'; a recommendation states the values it proposes and is held as written.
    /// </summary>
    [Fact]
    public void EveryTextOfTheAnalysisButItsRecommendation_HoldsNoNumberOfItsOwn()
    {
        var report = FlowRunReport.Of(FlowRunReportTests.Source());
        JsonNode Analysis(string summary, string title, string cause, string what, string why)
            => new JsonObject
            {
                ["summary"] = summary,
                ["painPoints"] = new JsonArray(new JsonObject
                {
                    ["title"] = title,
                    ["severity"] = "high",
                    ["where"] = new JsonArray("b"),
                    ["evidence"] = JsonNode.Parse($"[{Cited("criticalPath", "b", "seconds", "30.0")}]"),
                    ["impact"] = "b waited {1}.",
                    ["cause"] = cause,
                    ["recommendation"] = "Set maxRetries: 2 and defaults.report.top: 5 in flow.yml.",
                }),
                ["noted"] = new JsonArray(new JsonObject { ["what"] = what, ["why"] = why }),
            };

        Assert.Empty(FlowAnalysisEvidence.Problems(
            Analysis("b's wait on the queue cost the run most, as q1's did.", "b waits on the machine's queue", "b@1 failed and c@1 failed after it, as b.seconds says.", "q1 waited on a person", "q2 is still open"),
            report));
        Assert.Equal(
            [
                $"summary: writes '3600', {Free}",
                $"painPoints[0].title: writes '2', {Free}",
                $"painPoints[0].cause: writes '20', {Free}",
                $"noted[0].what: writes '{{1}}', {Free}",
                $"noted[0].why: writes '2nd', {Free}",
            ],
            FlowAnalysisEvidence.Problems(
                Analysis("The build alone wasted 3600 s on the queue, as q1 did.", "b retried 2 times", "b@1 failed and c@1 exited 20", "q1 waited {1}", "the 2nd answer is not in the records"),
                report));
    }

    /// <summary>
    /// Every word the report holds - in its texts too - that starts with a letter and holds a digit is an id every checked
    /// member may repeat: a failed attempt's first error's code and file, a leg only a signal's text names, a model a
    /// fallback moved off that spent nothing and so is no dollars group, and a zone and a model its reason names in
    /// brackets and before a stop, each read without them; a word that starts with a digit is none, whatever text of the
    /// report holds it, and a number of the analysis's own is refused beside them.
    /// </summary>
    [Fact]
    public void AWordTheReportsTextsHold_StartingWithALetterAndHoldingADigit_IsAnIdOfEveryCheckedMember()
    {
        var source = FlowRunReportTests.Source();
        var report = FlowRunReport.Of(source with
        {
            Flow = source.Flow with
            {
                Steps = [.. source.Flow.Steps.Select(step => step.Instance switch
                {
                    "b" => step with { Measure = step.Measure! with { Attempts = [step.Measure.Attempts![0], step.Measure.Attempts[1] with { FallbackFrom = "glm-4.6", FallbackReason = "zone [eu-west2] refused the key for model-y2." }] } },
                    "c" => step with
                    {
                        Measure = step.Measure! with
                        {
                            Attempts = [step.Measure.Attempts![0] with { Legs = [new FlowStepLeg("win-arm64", "Failed", Unparsed: 4)], FirstError = JsonNode.Parse("""{"code":"CS0246","file":"src/Parser2.cs","line":12}""")!.AsObject() }],
                        },
                    },
                    _ => step,
                })],
            },
        });
        string Said(string signal)
            => report["signals"]!.AsArray().Single(row => row!["id"]!.GetValue<string>() == signal)!["said"]!.GetValue<string>();
        var began = report["theRun"]!["beganAt"]!.GetValue<string>();

        // The words are held by the report's texts alone: no row, section or member of it is named so.
        Assert.Equal("c attempt 1: leg 'win-arm64' printed 4 line(s) that look like errors and no parser read", Said("unparsedOutput#1"));
        Assert.Equal("b attempt 2 moved from glm-4.6 to model-y: zone [eu-west2] refused the key for model-y2.", Said("fallback#1"));
        Assert.Equal("""{"code":"CS0246","file":"src/Parser2.cs","line":12}""", report["errors"]![1]!["firstError"]!.ToJsonString());

        JsonNode Analysis(string summary, string why)
            => new JsonObject
            {
                ["summary"] = summary,
                ["painPoints"] = new JsonArray(new JsonObject
                {
                    ["title"] = "Fix CS0246 in Parser2.cs",
                    ["severity"] = "high",
                    ["where"] = new JsonArray("c", "b"),
                    ["evidence"] = JsonNode.Parse($"[{string.Join(",", Cited("errors", "c@1", "firstError.code", "CS0246"), Cited("signals", "unparsedOutput#1", "said", Said("unparsedOutput#1")), Cited("signals", "fallback#1", "said", Said("fallback#1")), Cited("criticalPath", "b", "seconds", "30.0"))}]"),
                    ["impact"] = "c@1 stopped on CS0246 in src/Parser2.cs, its win-arm64 leg unread, after b waited {4} - b's first try on glm-4.6 refused.",
                    ["cause"] = "c@1 failed to compile on CS0246; b's first try on glm-4.6 was refused, so it moved to model-y.",
                    ["recommendation"] = "r",
                }),
                ["noted"] = new JsonArray(new JsonObject { ["what"] = "b moved off glm-4.6 before any token", ["why"] = why }),
            };

        Assert.Empty(FlowAnalysisEvidence.Problems(Analysis("Most of the run went to c, whose win-arm64 leg printed errors no parser read.", "the records hold no usage for glm-4.6, as eu-west2 refused model-y2"), report));
        Assert.Equal(
            [$"summary: writes '3600', {Free}", .. began.Split(' ').Select(word => $"noted[0].why: writes '{word}', {Free}")],
            FlowAnalysisEvidence.Problems(Analysis("Most of the run went to c, whose win-arm64 leg printed errors no parser read, and 3600 s to the queue.", $"the stream ends at {began} with no result line"), report));
    }

    /// <summary>
    /// A word of the report's texts is held whole between white space as well as in its pieces, and a word of the
    /// analysis is read whole first: a parameterized test's id, a first error's file under a directory that starts with a
    /// digit, an SDK's header path and a compiler's C++20 - each a word whose pieces after a slash, a backslash or a plus
    /// start with a digit - are written as the report holds them in a title, a cause, the summary and a thing noted, in
    /// Markdown's marks too, while a number of the analysis's own, a numeral glued to either end of a word the report holds
    /// (<c>C++20²</c>, <c>½src/3rdparty/zlib/inflate.c</c>, refused once as the whole word), a word the report holds
    /// nowhere and a figure glued to a placeholder are still refused.
    /// </summary>
    [Fact]
    public void AWordOfTheReportsTexts_IsHeldWhole_AndTheAnalysissWordIsReadWholeFirst()
    {
        const string Parameterized = "Sizes/ParserTest.ReadsItsForm/1";
        const string Inflate = "src/3rdparty/zlib/inflate.c";
        const string Sdk = @"C:\Program Files (x86)\Windows Kits\10\Include\10.0.22621.0\um\winnt.h";
        var source = FlowRunReportTests.Source();
        var report = FlowRunReport.Of(source with
        {
            Flow = source.Flow with
            {
                Steps = [.. source.Flow.Steps.Select(step => step.Instance switch
                {
                    "b" => step with { Measure = step.Measure! with { Attempts = [step.Measure.Attempts![0] with { FirstError = new JsonObject { ["file"] = Sdk, ["line"] = 3 } }, step.Measure.Attempts[1]] } },
                    "c" => step with
                    {
                        Measure = step.Measure! with
                        {
                            Attempts = [step.Measure.Attempts![0] with { FirstError = new JsonObject { ["id"] = Parameterized, ["file"] = Inflate, ["line"] = 42, ["message"] = "designated initializers are a C++20 extension" } }],
                        },
                    },
                    _ => step,
                })],
            },
        });
        var summary = $"Most of the run went to c, whose test {Parameterized} fails on a **C++20** feature.";
        JsonNode Analysis(string summary, string title, string impact, string cause)
            => new JsonObject
            {
                ["summary"] = summary,
                ["painPoints"] = new JsonArray(new JsonObject
                {
                    ["title"] = title,
                    ["severity"] = "high",
                    ["where"] = new JsonArray("c", "b"),
                    ["evidence"] = JsonNode.Parse($"[{Cited("criticalPath", "b", "seconds", "30.0")}]"),
                    ["impact"] = impact,
                    ["cause"] = cause,
                    ["recommendation"] = "r",
                }),
                ["noted"] = new JsonArray(new JsonObject { ["what"] = $"c@1 stops in `{Inflate}`.", ["why"] = $"the records say only that the code uses a C++20 extension, read from {Sdk}" }),
            };

        // Each is a text of the report alone: no row, section or member of it is named so.
        Assert.Equal(
            [Sdk, Parameterized, Inflate, "designated initializers are a C++20 extension"],
            [report["errors"]![0]!["firstError"]!["file"]!.GetValue<string>(), .. new[] { "id", "file", "message" }.Select(member => report["errors"]![1]!["firstError"]![member]!.GetValue<string>())]);
        Assert.Empty(FlowAnalysisEvidence.Problems(Analysis(summary, $"Fix {Parameterized} and its _C++20_ use", "c@1 failed after b waited {1}.", $"c@1 stops in {Inflate} and b@1 in {Sdk}."), report));
        Assert.Equal(
            [
                $"summary: writes '3600', {Free}",
                $"painPoints[0].title: writes 'C++20²', {Free}",
                $"painPoints[0].impact: {{1}} touches '0' after it - {Touches}",
                $"painPoints[0].impact: writes '{{1}}0.', {OfItsOwn}",
                $"painPoints[0].cause: writes '½{Inflate}', {Free}",
                $"painPoints[0].cause: writes 't+3600', {Free}",
            ],
            FlowAnalysisEvidence.Problems(Analysis($"{summary} It lost 3600 s.", $"Fix {Parameterized} and its C++20² use", "c@1 failed after b waited {1}0.", $"c@1 stops in ½{Inflate} and b@1 in {Sdk} at t+3600 s."), report));
    }

    /// <summary>
    /// The paths the citations write are ids of the members they stand for: the summary and what was noted, which belong
    /// to no pain point, are read with every citation's, and a pain point's title and cause with its own - so c@1.exit,
    /// which the first point cites, is written whole in the summary, a thing noted and why, and the first point's title and
    /// cause, while the second point's title, whose evidence writes no such path, writes it as a number of its own.
    /// </summary>
    [Fact]
    public void ACitationsPath_IsAnIdOfTheSummaryAndTheNoted_AndOfItsOwnPointsTitleAndCause()
    {
        var report = FlowRunReport.Of(FlowRunReportTests.Source());
        static JsonObject Point(string title, string cause, string evidence, string impact)
            => new()
            {
                ["title"] = title,
                ["severity"] = "high",
                ["where"] = new JsonArray("c"),
                ["evidence"] = JsonNode.Parse($"[{evidence}]"),
                ["impact"] = impact,
                ["cause"] = cause,
                ["recommendation"] = "r",
            };
        var analysis = new JsonObject
        {
            ["summary"] = "c@1.exit says why the run failed.",
            ["painPoints"] = new JsonArray(
                Point("c@1.exit is the run's failure", "c@1.exit repeats in every attempt.", Cited("errors", "c@1", "exit", "20"), "c ended {1}."),
                Point("c@1.exit again", "c waited on b.", Cited("criticalPath", "b", "seconds", "30.0"), "b waited {1}.")),
            ["noted"] = new JsonArray(new JsonObject { ["what"] = "c@1.exit is the same in the records", ["why"] = "c@1.exit is all the records hold" }),
        };

        Assert.Equal([$"painPoints[1].title: writes 'c@1.exit', {Free}"], FlowAnalysisEvidence.Problems(analysis, report));
    }

    /// <summary>
    /// An impact the gate refuses is asked again for in the analyst's own conversation, under the gate's one count of
    /// repairs, naming what is wrong: a number of its own is sent back, the answer written with a placeholder in its place
    /// is held on the second turn, and the analysis is kept with its impact as the tool wrote it and the template beside
    /// it, in analysis.json, analysis.md and the text alike.
    /// </summary>
    [Fact]
    public async Task AnImpactRefusedForANumberOfItsOwn_IsRepairedInTheSameConversation_AndKeptAsTheToolWroteIt()
    {
        var (_, temp, analyst, service, run) = await AnalyzableAsync();
        using var disposed = temp;
        const string Template = "The run has spent {1} waiting on its gate.";
        const string Written = "The run has spent 1 session waiting on its gate.";
        string Answer(string impact)
            => Held.Replace("\"The whole wall time so far, which the report names.\"", $"\"{impact}\"", StringComparison.Ordinal)
                .Replace("""{ "section": "steps", "row": "gate", "of": "state" }""", """{ "section": "theRun", "row": "", "of": "sessions" }""", StringComparison.Ordinal);
        analyst.Gated.AddRange([Answer(Written), Answer(Template)]);

        var outcome = await service.AnalyzeReportAsync(temp.Path, run, json: false, cancellationToken: Token).WaitAsync(Bound, Token);
        var directory = Assert.Single(analyst.Asked).RecordDirectory!;
        var kept = JsonNode.Parse(File.ReadAllText(Path.Combine(directory, "analysis.json")))!["analysis"]!["painPoints"]![0]!;

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal([StructuredOutputGate.Repair([$"$.output.painPoints[0].impact: writes '1', {OfItsOwn}"], keeps: true)], analyst.SentBack);
        Assert.Equal((Written, Template), (kept["impact"]!.GetValue<string>(), kept["impactTemplate"]!.GetValue<string>()));
        Assert.Contains($"\n- impact: {Written}\n", File.ReadAllText(Path.Combine(directory, "analysis.md")), StringComparison.Ordinal);
        Assert.Contains($"\n  impact: {Written}\n", outcome.Message, StringComparison.Ordinal);
    }

    /// <summary>What every refusal of a number a member but an impact writes of its own says after the word it stands in.</summary>
    private const string Free = "a number of its own - an analysis's figures are its impacts', each a placeholder of a citation the tool writes, and its evidence's; say this without one, a digit standing only in an id the report holds";

    /// <summary>What every refusal of a placeholder something touches says after what touches it.</summary>
    private const string Touches = "a placeholder stands apart from every letter, number, currency's sign, % and other placeholder, and from a sign before it, for the tool writes the figure with its own unit; leave the unit to it";

    /// <summary>What every refusal of a number an impact writes of its own says after the word it stands in.</summary>
    private const string OfItsOwn = "a number of its own - write each figure as the placeholder of the citation that holds it ({1} the first of its evidence), which the tool writes as the report does; a digit stands only in a placeholder or in an id the report holds";

    /// <summary>An analysis of one pain point, of step b, resting on <paramref name="evidence"/>, whose impact says <paramref name="impact"/>.</summary>
    private static JsonNode AnalysisOf(string evidence, string impact)
        => new JsonObject
        {
            ["summary"] = "s",
            ["painPoints"] = new JsonArray(new JsonObject
            {
                ["title"] = "t",
                ["severity"] = "high",
                ["where"] = new JsonArray("b"),
                ["evidence"] = JsonNode.Parse($"[{evidence}]"),
                ["impact"] = impact,
                ["cause"] = "c",
                ["recommendation"] = "r",
            }),
            ["noted"] = new JsonArray(),
        };

    /// <summary>One citation, as an analysis writes it.</summary>
    private static string Cited(string section, string row, string of, string said)
        => $$"""{"section":"{{section}}","row":"{{row}}","of":"{{of}}","said":"{{said}}"}""";

    /// <summary>
    /// The sections a citation may name are the schema's one list, and each is a section of the report that holds rows or
    /// members - so the schema refuses a section the report does not hold before the report is read.
    /// </summary>
    [Fact]
    public void TheSectionsACitationMayName_AreTheReportsOwn()
    {
        var schema = JsonNode.Parse(WorkflowTemplates.TextOf($"schemas/{WorkflowTemplates.AnalystSchema}.schema.json")!)!;
        var sections = schema["properties"]!["painPoints"]!["items"]!["properties"]!["evidence"]!["items"]!["properties"]!["section"]!["enum"]!.AsArray().Select(name => name!.GetValue<string>()).ToList();
        var report = FlowRunReport.Of(FlowRunReportTests.Source());

        Assert.Equal(["theRun", "totals", "steps", "criticalPath", "attempts", "errors", "people", "convergence", "signals"], sections);
        Assert.All(sections, section => Assert.True(report[section] is JsonObject or JsonArray, section));
    }

    /// <summary>The report the verb analyses, recomputed from the run's records as the verb reads them.</summary>
    private static async Task<JsonNode> ReportOf(HarnessFactory harness, TempDirectory temp, string run)
    {
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), run);
        var store = harness.OrchestrationStore;
        var flow = store.ReadFlow(layout)!;

        return FlowRunReport.Of(new FlowRunReportSource(
            layout,
            flow,
            store.ReadFlowQuestions(layout),
            store.ReadFlowUpdates(layout),
            SpeltRun.ReadEvents(layout).Events,
            [],
            store.ReadDefinition(layout)));
    }

    /// <summary>
    /// A run paused on its gate question, with its analyst wired, in a repository whose agent sections are the ones init
    /// writes - its reporting tier the one init seeds, unless <paramref name="reporting"/> is false and it was taken out.
    /// </summary>
    private static async Task<(HarnessFactory Harness, TempDirectory Tree, Agents Analyst, HeldFlowService Service, string Run)> AnalyzableAsync(TempDirectory? temp = null, bool reporting = true, Func<IFileSystem, IFileSystem>? files = null, string? claudeCode = null, IAgentIsolation? isolation = null, IRecordSections? sections = null)
    {
        temp ??= new TempDirectory();
        var harness = new HarnessFactory();
        var agents = DssHarness.Core.Agents.AgentProviderTemplates.Read();
        var tiers = new Dictionary<string, List<string>>(agents.TierConfig, StringComparer.OrdinalIgnoreCase);

        // The agent sections init writes seed the reporting tier, as they seed every tier; a configuration that names none
        // is one a person took it out of - its models' lists of tiers with it, so the configuration reads.
        if (!reporting)
        {
            tiers.Remove("reporting");

            foreach (var model in agents.Providers.SelectMany(provider => provider.Models))
            {
                model.Tiers.Remove("reporting");
            }
        }

        temp.WriteFile("file.txt", "content\n");
        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig
        {
            Workflows = [Workflow],
            Defaults = new() { AgentTier = agents.AgentTier },
            Providers = [.. agents.Providers],
            TierConfig = tiers,
        });
        await harness.CommitAllAsync(temp.Path, "initial", Token);
        TestAdvice.WriteWorkflow(
            temp,
            Workflow,
            "name: flow\n"
            + "steps:\n"
            + "  - name: gate\n"
            + "    type: pause\n"
            + "    question: what now?\n"
            + "    options: [stay, go]\n");
        OrchestrationKit.Write(temp.Path, Path.Combine(".harness-config", "workflows", ".env", "a.env"), "ZAI_API_KEY=sk-test-one\n" + (claudeCode is null ? string.Empty : $"CLAUDE_EXECUTABLE={claudeCode}\n"));
        harness.FilePermissions.ProtectSecret(Path.Combine(temp.Path, ".harness-config", "workflows", ".env", "a.env"));

        var analyst = new Agents();
        var store = sections is null ? harness.OrchestrationStore : new OrchestrationStore(harness.FileSystem, harness.Output, sections);
        var service = SaidKeys.Held(new FlowService(
            harness.ContextLoader,
            harness.Platform,
            files?.Invoke(harness.FileSystem) ?? harness.FileSystem,
            store,
            harness.Identity,
            new FlowSessions(store, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform),
            new WorkflowValidationService(harness.ContextLoader, harness.FileSystem, harness.Platform, new DssHarness.Core.Secrets.AgentKeyStore(harness.FileSystem, harness.FilePermissions, harness.Platform), DssHarness.Core.Codebase.CodeGraphExtractors.OfThisBuild),
            new AskingRunner(),
            harness.OrchestrationLog,
            harness.ChildSessions,
            harness.PathBudget,
            harness.Output,
            harness.GitClient,
            harness.WorktreeService,
            harness.AgentService,
            analyst,
            new DssHarness.Core.Secrets.AgentKeyStore(harness.FileSystem, harness.FilePermissions, harness.Platform),
            isolation ?? new TestIsolation(),
            updates: claudeCode is null
                ? null
                : new DssHarness.Core.Agents.ClaudeCode.ClaudeCodeUpdateService(
                    harness.ProcessTable,
                    harness.ProcessRunner,
                    harness.FileSystem,
                    harness.FilePermissions,
                    harness.Platform,
                    harness.Identity,
                    new DssHarness.Core.Secrets.AgentKeyStore(harness.FileSystem, harness.FilePermissions, harness.Platform)))
        {
            Looks = TestAdvice.Looks,
        });

        var started = await service.RunAsync(temp.Path, Workflow, run: null, inputs: null, json: false, cancellationToken: Token).WaitAsync(Bound, Token);
        Assert.Equal(FlowExit.Paused, started.ExitCode);

        return (harness, temp, analyst, service, "r1");
    }

    /// <summary>The agent runner as a fake, keeping every request it was asked and answering as a test says.</summary>
    private sealed class Agents : IAgentRunner
    {
        /// <summary>Every request the runner built, in order, but the run's advisor's.</summary>
        public List<AgentStepRequest> Asked { get; } = [];

        /// <summary>Every request of the run's advisor, asked of the questions the run raised, in order: kept apart, and recommending nothing.</summary>
        public List<AgentStepRequest> Advised { get; } = [];

        /// <summary>How the run answers; a completed run with no output unless a test changes it.</summary>
        public Func<AgentStepRequest, AgentRunResult> Answer { get; set; } = _ => new AgentRunResult(AgentRunStatus.Completed);

        /// <summary>The events the run says before it answers, as a client says them.</summary>
        public List<AgentEvent> Says { get; } = [];

        /// <summary>The events the run says first, made of the request it was asked - a fallback from the model it was resolved to; none unless a test sets them.</summary>
        public Func<AgentStepRequest, IReadOnlyList<AgentEvent>> SaysFirst { get; set; } = _ => [];

        /// <summary>Whether the run throws once its events are said, as a client that fails after paid turns.</summary>
        public bool Throws { get; set; }

        /// <summary>Whether the run is stopped once its events are said, as a person's interrupt stops a client after paid turns.</summary>
        public bool Interrupted { get; set; }

        /// <summary>The answers the run gives in turn, each held by the request's own gate in its one conversation; none unless a test gives them.</summary>
        public List<string> Gated { get; } = [];

        /// <summary>Every message the gate sent back to the run, in order.</summary>
        public List<string> SentBack { get; } = [];

        /// <summary>
        /// What the run does as it opens its records, before it begins - as the agent runner opens the step's stored stream
        /// before its first event: what it raises is raised there, no model asked; nothing unless a test gives it.
        /// </summary>
        public Action<AgentStepRequest>? Opens { get; set; }

        /// <summary>
        /// What the run does once begun, before its launch's session starts - as the agent runner writes the step's first
        /// message and a client makes its launch's place: what it raises is raised there, no launch begun; nothing unless a
        /// test gives it.
        /// </summary>
        public Action<AgentStepRequest>? SetsUp { get; set; }

        public async Task<AgentRunResult> RunAsync(AgentStepRequest step, IAgentEventSink? events, CancellationToken cancellationToken)
        {
            if (step.AgentDefinition == TestAdvice.Advisor.Agent)
            {
                Advised.Add(step);
                return new AgentRunResult(AgentRunStatus.Completed);
            }

            Opens?.Invoke(step);
            Asked.Add(step);

            // Begun as the agent runner begins every run, once its records are open; its launch's session started on the
            // model the run was resolved to, as a client starts one once the run's setup is written.
            if (events is not null)
            {
                await events.EmitAsync(new RunStarted(step.Attempt));
            }

            SetsUp?.Invoke(step);

            if (events is not null)
            {
                await events.EmitAsync(new SessionStarted(step.Client ?? "fake", step.Model!, "unhashed", [], [], HandedConversation: false));
            }

            foreach (var said in SaysFirst(step).Concat(Says))
            {
                await events!.EmitAsync(said);
            }

            if (Throws)
            {
                throw new InvalidOperationException("the client failed after paid turns");
            }

            if (Interrupted)
            {
                throw new OperationCanceledException("the person interrupted the run", new CancellationToken(canceled: true));
            }

            // Each answer given in turn is held by the request's own gate, as a client holds its agent's, in the one
            // conversation: one the gate sends back is answered again by the next.
            if (Gated.Count > 0)
            {
                var gate = new StructuredOutputGate(step.Output!, new Masking());

                foreach (var answer in Gated)
                {
                    if (await gate.CheckedAsync(Envelopes.Of(JsonNode.Parse(answer)), "answered", new RecordedEvents(), text => { SentBack.Add(text); return Task.CompletedTask; }) is { } ended)
                    {
                        return await EndedAsync(ended, events);
                    }
                }
            }

            return await EndedAsync(Answer(step), events);
        }

        /// <summary>The run's answer, its end said last as the agent runner says every run's (<see cref="RunFinished"/>).</summary>
        private static async Task<AgentRunResult> EndedAsync(AgentRunResult result, IAgentEventSink? events)
        {
            if (events is not null)
            {
                await events.EmitAsync(new RunFinished(result.Status, result.Error));
            }

            return result;
        }

        public async IAsyncEnumerable<AgentEvent> Stream(AgentStepRequest step, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await foreach (var @event in One(RunAsync(step, null, cancellationToken)))
            {
                yield return @event;
            }

            static async IAsyncEnumerable<AgentEvent> One(Task<AgentRunResult> run)
            {
                _ = await run;
                yield break;
            }
        }
    }

    /// <summary>A runner that asks on the pause step and passes every other, so a run pauses for its analysis.</summary>
    private sealed class AskingRunner : IFlowStepRunner
    {
        /// <inheritdoc/>
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
            => Task.FromResult(run.Step.Type == "pause"
                ? FlowStepResult.Asking(new FlowQuestion("asked", "pause", run.Instance, "what now?", ["stay", "go"]))
                : FlowStepResult.Ended(passed: true, 0));

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
            => Task.FromResult<string?>(null);
    }
}
