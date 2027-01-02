using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Agents.SideTasks;
using DssHarness.Core.Anchors;
using DssHarness.Core.Help;
using DssHarness.Core.Legs;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Processes;
using DssHarness.Core.Runs;

namespace DssHarness.Tests;

public sealed partial class AgentToolRuntimeTests
{
    /// <summary>
    /// harness_read's verb runs as a child of the tool with the environment every child of an agent has - every name
    /// appointed for a key and every secret-shaped name gone but those agentPolicy.keepEnvironment gives back, the rest
    /// kept - and the agent's mark set; its command line is the verb and <c>--json</c>, where the verb answers in a document.
    /// </summary>
    [Fact]
    public async Task HarnessRead_TheChild_CarriesTheAgentMark_AndLosesSecretShapedNames()
    {
        var tag = "DH_HR_" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        string[] names = [$"{tag}_API_KEY", $"{tag}_TOKEN", $"{tag}_APPOINTED", $"{tag}_PLAIN"];

        foreach (var name in names)
        {
            Environment.SetEnvironmentVariable(name, "value");
        }

        try
        {
            var runtime = Open(
                child: AgentChildSettings.Default with { KeepEnvironment = [$"{tag}_TOKEN"] },
                withheld: [$"{tag}_APPOINTED"],
                self: Echoing([.. names, AgentChildEnvironment.AgentMarker]));

            var expected = OperatingSystem.IsWindows()
                ? $"[%{tag}_API_KEY%][value][%{tag}_APPOINTED%][value][1] {SideTaskService.ListCommand} --json"
                : $"[][value][][value][1] {SideTaskService.ListCommand} --json";
            Assert.Equal((true, expected), Said(await Call(runtime, AgentTools.HarnessRead, ("verb", SideTaskService.ListCommand))));
        }
        finally
        {
            foreach (var name in names)
            {
                Environment.SetEnvironmentVariable(name, null);
            }
        }
    }

    /// <summary>
    /// A verb's command line is the verb, each option given - a flag by itself where it is true, every other one word with
    /// its value, each of a list's its own - <c>--json</c> where the verb answers in a document, then <c>--</c> and its
    /// argument: so a value that begins with '-' is that value, never an option the verb reads.
    /// </summary>
    [Fact]
    public async Task HarnessRead_TheVerbsLine_IsItsOptions_ThenJson_ThenItsArgument()
    {
        var runtime = Open(self: Echoing([]));

        Assert.Equal(
            (true, "read-anchor --pending --json -- A-1 B-2"),
            Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "read-anchor"), ("ids", new[] { "A-1", "B-2" }), ("pending", true), ("done", false))));
        Assert.Equal(
            (true, "read-anchor --json -- A-1 --pending"),
            Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "read-anchor"), ("ids", new[] { "A-1", "--pending" }))));
        Assert.Equal(
            (true, "read-orchestrator-report --steps=s1 --steps=s2 --by=step --top=3 --json -- run-1"),
            Said(await Call(
                runtime,
                AgentTools.HarnessRead,
                ("verb", "read-orchestrator-report"),
                ("orchestrator", "run-1"),
                ("steps", new[] { "s1", "s2" }),
                ("by", "step"),
                ("top", 3))));
        Assert.Equal(
            (true, "read-orchestrator-state --steps=s1 --raw=stream -- run-1"),
            Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "read-orchestrator-state"), ("orchestrator", "run-1"), ("steps", new[] { "s1" }), ("all", false), ("raw", "stream"))));
        Assert.Equal(
            (true, "read-run-state --raw=log --phase=native/test --lines=40 -- 20261022-035935-e6571255"),
            Said(await Call(
                runtime,
                AgentTools.HarnessRead,
                ("verb", "read-run-state"),
                ("run", "20261022-035935-e6571255"),
                ("raw", "log"),
                ("phase", "native/test"),
                ("lines", 40))));

        // A verb with both forms answers in its text, and in its document where the call asks it.
        Assert.Equal((true, "list-orchestrator --steps -- run-1"), Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "list-orchestrator"), ("orchestrator", "run-1"), ("steps", true), ("json", false))));
        Assert.Equal((true, "list-orchestrator --steps --json -- run-1"), Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "list-orchestrator"), ("orchestrator", "run-1"), ("steps", true), ("json", true))));
        Assert.StartsWith("queue does not take json: it takes no other member; ", (await Call(runtime, AgentTools.HarnessRead, ("verb", "queue"), ("json", true))).Text, StringComparison.Ordinal);
        Assert.Equal((true, "read-anchors --band=P0 --band=P2 --json"), Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "read-anchors"), ("band", new[] { "P0", "P2" }))));
        Assert.Equal((true, "check-anchor-arms --legs=-a --json"), Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "check-anchor-arms"), ("legs", new[] { "-a" }))));
        Assert.Equal((true, "help -- agent-clients"), Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "help"), ("topic", "agent-clients"))));
        Assert.Equal((true, "help"), Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "help"))));
    }

    /// <summary>
    /// A control character in an answer in text - a program's colours in a log it reads - reaches the agent as its escape, and a
    /// document is given as the verb wrote it.
    /// </summary>
    [Fact]
    public async Task HarnessRead_AControlCharacterOfATextAnswer_IsSaidAsItsEscape()
    {
        const string Red = "\u001b[31mred";
        var runtime = Open(self: () => OperatingSystem.IsWindows() ? ("cmd", ["/c", "echo", Red]) : ("sh", ["-c", "echo \"$*\"", "sh", Red]));

        Assert.Equal((true, $"{DssHarness.Core.Output.ReportText.Visible(Red)} list-orchestrator"), Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "list-orchestrator"))));
        Assert.DoesNotContain('\u001b', DssHarness.Core.Output.ReportText.Visible(Red));
        Assert.Equal((true, $"{Red} list-orchestrator --json"), Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "list-orchestrator"), ("json", true))));
    }

    /// <summary>
    /// A member whose values are a few the harness knows lists them in the schema, and one none of them is refused by it
    /// before anything starts: what read-orchestrator-report's totals are grouped by, read-anchors' bands and help's
    /// topics, each read from its own owner.
    /// </summary>
    [Fact]
    public async Task HarnessRead_AChoice_IsOneTheSchemaLists_FromItsOwner()
    {
        var runtime = Open(self: () => throw new InvalidOperationException("a refused call started a verb"));
        var properties = JsonNode.Parse(HarnessReadVerbs.Schema)!["properties"]!;
        var topics = HelpTopics.Described.Select(topic => topic.Name).ToList();

        Assert.Equal(FlowRunReport.Groupings, properties["by"]!["enum"]!.AsArray().Select(choice => choice!.GetValue<string>()));
        Assert.Equal(AnchorPriority.Bands, properties["band"]!["items"]!["enum"]!.AsArray().Select(choice => choice!.GetValue<string>()));
        Assert.Equal(topics, properties["topic"]!["enum"]!.AsArray().Select(choice => choice!.GetValue<string>()));

        foreach (var (member, verb, given, at, choices) in new (string, string, object, string, IReadOnlyList<string>)[]
        {
            ("by", "read-orchestrator-report", "cost", "$.by", FlowRunReport.Groupings),
            ("band", "read-anchors", new[] { "P0", "P9" }, "$.band[1]", AnchorPriority.Bands),
            ("topic", "help", "--version", "$.topic", topics),
            ("raw", "read-run-state", "ledger", "$.raw", [.. OrchestratorStateService.RawNames.Concat(RunStateService.RawChoices).Distinct(StringComparer.Ordinal)]),
        })
        {
            var (ok, text) = Said(verb == "read-orchestrator-report"
                ? await Call(runtime, AgentTools.HarnessRead, ("verb", verb), ("orchestrator", "r"), (member, given))
                : await Call(runtime, AgentTools.HarnessRead, ("verb", verb), (member, given)));
            var said = given is string one ? one : ((string[])given)[1];

            Assert.False(ok);
            Assert.StartsWith(
                $"harness_read's input does not hold: {at}: \"{said}\" is not one of {string.Join(", ", choices.Select(choice => $"\"{choice}\""))}",
                text,
                StringComparison.Ordinal);
        }

        // A name two verbs take with choices of their own lists them all in the schema; each verb holds its own.
        Assert.Equal(
            $"read-run-state's raw 'plan' is none of {string.Join(", ", RunStateService.RawChoices)}",
            HarnessReadVerbs.Problem(
                HarnessReadVerbs.Served.Single(verb => verb.Name == "read-run-state"),
                new JsonObject { ["verb"] = "read-run-state", ["run"] = "20261022-035935-e6571255", ["raw"] = "plan" }));
        Assert.Equal(
            $"read-orchestrator-report's by 'cost' is none of {string.Join(", ", FlowRunReport.Groupings)}",
            HarnessReadVerbs.Problem(
                HarnessReadVerbs.Served.Single(verb => verb.Name == "read-orchestrator-report"),
                new JsonObject { ["verb"] = "read-orchestrator-report", ["orchestrator"] = "r", ["by"] = "cost" }));
    }

    /// <summary>
    /// A member that names a thing of the run's or the repository's - a run, a step instance, an anchor, a leg or a leg
    /// set, a workflow - is held to the rule of what it names, by that thing's own owner, before anything starts: a name
    /// none of them could hold is refused saying why, whatever else it holds.
    /// </summary>
    [Fact]
    public async Task HarnessRead_AName_IsHeldToTheRuleOfWhatItNames_BeforeAnythingStarts()
    {
        var runtime = Open(self: () => throw new InvalidOperationException("a refused call started a verb"));

        foreach (var (verb, member, given, said, problem) in new (string, string, object, string, string?)[]
        {
            ("read-orchestrator-report", "orchestrator", "-x", "-x", OrchestrationRules.NameProblem("-x")),
            ("list-orchestrator", "orchestrator", "Run 1", "Run 1", OrchestrationRules.NameProblem("Run 1")),
            ("read-orchestrator-report", "steps", new[] { "s1", "a..b" }, "a..b", FlowInstanceId.Problem("a..b")),
            ("read-anchor", "ids", new[] { "A-1", "A 2" }, "A 2", AnchorRowCell.IdProblem("A 2")),
            ("check-anchor-arms", "legs", new[] { "a,b" }, "a,b", LegSelection.NameProblem("a,b")),
            ("validate-workflow", "workflow", "../w", "../w", WorkflowName.Problem("../w")),
            ("read-orchestrator-state", "orchestrator", "-x", "-x", OrchestrationRules.NameProblem("-x")),
            ("read-orchestrator-state", "steps", new[] { "s1", "a..b" }, "a..b", FlowInstanceId.Problem("a..b")),
            ("read-run-state", "run", "run 1", "run 1", "a run is named as the line its command began with names it, 'run 20261022-035935-e6571255'"),
            ("read-run-state", "phase", "test", "test", "a phase is named with its leg, <leg>/<phase>"),
            ("read-run-state", "from", "line 3", "line 3", "a place to read on from is the next an earlier reading of the same file answered"),
            ("read-run-state", "legs", new[] { "a,b" }, "a,b", LegSelection.NameProblem("a,b")),
        })
        {
            Assert.NotNull(problem);

            var call = verb == "read-orchestrator-report" && member != "orchestrator"
                ? await Call(runtime, AgentTools.HarnessRead, ("verb", verb), ("orchestrator", "r"), (member, given))
                : await Call(runtime, AgentTools.HarnessRead, ("verb", verb), (member, given));

            Assert.Equal((false, $"{verb}'s {member} '{said}' names none it may: {problem}"), Said(call));
        }

        Assert.Equal("a name is never empty", LegSelection.NameProblem(string.Empty));
        Assert.Equal("a name holds no comma and no space, which part names", LegSelection.NameProblem("a b"));
        Assert.Null(LegSelection.NameProblem("-a"));
    }

    /// <summary>
    /// A verb of the tool's that is not served is refused before anything starts, saying why and naming the verbs served;
    /// so is an option of a served verb's that is not given; a verb the tool lacks is refused by the schema.
    /// </summary>
    [Fact]
    public async Task HarnessRead_AVerbNotServed_IsRefusedNamingWhy()
    {
        var runtime = Open(self: () => throw new InvalidOperationException("a refused call started a verb"));
        var served = string.Join(", ", HarnessReadVerbs.Served.Select(verb => verb.Name));

        foreach (var (verb, why) in new[]
        {
            ("export-workflow", "it writes a file"),
            ("write-anchor", "it writes the tree, which the file tools do"),
            ("check", "it asks a remote and GitHub with the person's own credential, for a run a person starts"),
            ("follow-submodules", "it commits and pushes, with the person's own credential"),
            ("check-ci-legs", "it reaches GitHub with the person's own credential, and a run's ci-read and ci-wait steps read CI"),
            ("read-ci-failures", "it reaches GitHub with the person's own credential, and a run's ci-read and ci-wait steps read CI"),
            ("init", "it reads a credential slot or writes this tool's own state or install, which a person runs"),
            (SideTaskService.RunCommand, SideTaskService.NoAgentStartsOne),
        })
        {
            var refused = await Call(runtime, AgentTools.HarnessRead, ("verb", verb));

            Assert.False(refused.Ok);
            Assert.StartsWith($"'{verb}' is not served: {why}; it serves {served}; harness_read takes verb (string), ", refused.Text, StringComparison.Ordinal);
        }

        var hosts = await Call(runtime, AgentTools.HarnessRead, ("verb", "list-worktree"), ("hosts", true));
        Assert.StartsWith("list-worktree's hosts is not given: it asks each declared host over ssh, with the person's own access; ", hosts.Text, StringComparison.Ordinal);

        var unknown = await Call(runtime, AgentTools.HarnessRead, ("verb", "frobnicate"));
        Assert.StartsWith("harness_read's input does not hold: ", unknown.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// A commit a verb hands git is never a text: one given as a word of git's revision grammar - a search of the commits'
    /// messages, which git matches by an expression in time no bound holds, a reflog's entry, a range, a path in a tree -
    /// is refused by the schema before anything starts; one whose form names none is refused naming how a commit is named.
    /// </summary>
    [Fact]
    public async Task HarnessRead_ABaseGivenAsAText_OrInNoFormOfACommit_IsRefusedBeforeAnythingStarts()
    {
        var started = 0;
        var runtime = Open(self: () =>
        {
            started++;
            throw new InvalidOperationException("a refused call started a verb");
        });

        foreach (var named in new[] { ":/^(a|aa)*$", "HEAD^{/(x+x+)+y}", "main@{1}", "main..HEAD", "HEAD:README.md", "HEAD~1" })
        {
            var (ok, text) = Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "check-anchor-balance"), ("base", named)));

            Assert.False(ok);
            Assert.StartsWith("harness_read's input does not hold: $.base: ", text, StringComparison.Ordinal);
            Assert.Contains(" is not an object; harness_read takes ", text, StringComparison.Ordinal);
        }

        Assert.Equal(
            (false, $"check-anchor-balance's base gives neither id nor ref: name a commit by one, {AgentCommit.Named}"),
            Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "check-anchor-balance"), ("base", new JsonObject { ["ancestor"] = 1 }))));
        Assert.Equal(
            (false, $"check-anchor-balance's base id 'main' is no commit's id: it holds 'm', which is no hex digit 0-9 or a-f; {AgentCommit.Named}"),
            Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "check-anchor-balance"), ("base", new JsonObject { ["id"] = "main" }))));
        Assert.Equal(0, started);
    }

    /// <summary>
    /// A commit a verb hands git is resolved by the harness, in the repository the verb runs in, before it runs: the verb's
    /// command line holds its id alone, never the call's words; a ref no listing holds, a step past the history, and a
    /// working directory in no work tree are refused before anything starts.
    /// </summary>
    [Fact]
    public async Task HarnessRead_ABase_IsResolvedByTheHarness_AndTheVerbIsGivenItsIdAlone()
    {
        var outside = Open(self: () => throw new InvalidOperationException("a refused call started a verb"));

        Assert.Equal(
            (false, "check-anchor-balance's base names a commit, and your working directory '.' is in no git work tree"),
            Said(await Call(outside, AgentTools.HarnessRead, ("verb", "check-anchor-balance"), ("base", new JsonObject { ["ref"] = "HEAD" }))));

        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        var first = (await _harness.GitClient.ResolveCommitAsync(_worktree, "HEAD", Token))!;
        await _harness.CommitAllAsync(_worktree, "second", Token);
        var head = (await _harness.GitClient.ResolveCommitAsync(_worktree, "HEAD", Token))!;
        var runtime = Open(self: Echoing([]));

        Assert.Equal(
            (true, $"check-anchor-balance --base={first} --json"),
            Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "check-anchor-balance"), ("base", new JsonObject { ["ref"] = "HEAD", ["ancestor"] = 1 }))));
        Assert.Equal(
            (true, $"check-anchor-balance --base={head} --json"),
            Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "check-anchor-balance"), ("base", new JsonObject { ["id"] = head[..12] }))));
        Assert.Equal((true, "check-anchor-balance --json"), Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "check-anchor-balance"))));
        Assert.Equal(
            (false, "check-anchor-balance's base ref 'main' is no ref the repository lists: name one exactly as git_history's refs lists it (refs/heads/main), or HEAD"),
            Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "check-anchor-balance"), ("base", new JsonObject { ["ref"] = "main" }))));
        Assert.Equal(
            (false, "check-anchor-balance's base HEAD has no commit 2 first parent(s) back: its history ends 1 first parent(s) back"),
            Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "check-anchor-balance"), ("base", new JsonObject { ["ref"] = "HEAD", ["ancestor"] = 2 }))));
    }

    /// <summary>
    /// Each verb takes its own members alone, each of the kind it takes: one it does not take - said in the verb's own words,
    /// before the schema, which lists that member's choices for the verb that takes it, reads it - one it needs left out, one
    /// of another kind - a member two verbs take as two kinds among them - and a list given empty are refused before
    /// anything starts, and a whole number past its bounds by the schema - read-orchestrator-report's top from 1, as the
    /// verb's own rule says, to the most its option holds; a whole number held to the verb's kind by the one reading of a
    /// whole number the schema's integer reads by - 2.0 is one, 2.5 none - never a test of its own, and to the verb's own
    /// least by the schema's own check, whatever least another verb taking the name gives the schema; a text that begins with
    /// '@' is that text, the tool's parser reading no file of words.
    /// </summary>
    [Fact]
    public async Task HarnessRead_EachVerb_TakesItsOwnMembersAlone()
    {
        var runtime = Open(self: () => throw new InvalidOperationException("a refused call started a verb"));

        var (taken, notTaken) = Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "queue"), ("topic", "x")));

        Assert.False(taken);
        Assert.StartsWith("queue does not take topic: it takes no other member; harness_read takes ", notTaken, StringComparison.Ordinal);
        Assert.Equal((false, "read-anchor needs ids: it takes ids, pending, done"), Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "read-anchor"), ("pending", true))));
        Assert.Equal(
            (false, "read-orchestrator-report's steps is a list of texts"),
            Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "read-orchestrator-report"), ("orchestrator", "r"), ("steps", true))));
        Assert.Equal(
            (false, "list-orchestrator's steps is a flag, true or false"),
            Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "list-orchestrator"), ("steps", new[] { "s" }))));
        Assert.Equal(
            (false, "read-anchor's ids is empty: name one at least, or leave it out"),
            Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "read-anchor"), ("ids", Array.Empty<string>()))));
        Assert.Null(HarnessReadVerbs.Problem(HarnessReadVerbs.Served.Single(verb => verb.Name == "read-anchor"), new JsonObject { ["verb"] = "read-anchor", ["ids"] = new JsonArray("@words") }));
        Assert.Equal(
            [null, "read-orchestrator-report's top is a whole number", "read-orchestrator-report's top is a whole number", "read-orchestrator-report's top: 0 is less than 1, the least it may be"],
            new[] { "2.0", "2.5", "\"2\"", "0" }.Select(top => HarnessReadVerbs.Problem(
                HarnessReadVerbs.Served.Single(verb => verb.Name == "read-orchestrator-report"),
                new JsonObject { ["verb"] = "read-orchestrator-report", ["orchestrator"] = "r", ["top"] = JsonNode.Parse(top) })));
        Assert.Equal(
            (false, "check-anchor-balance's base ref holds a control character, which no ref's name holds"),
            Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "check-anchor-balance"), ("base", new JsonObject { ["ref"] = "main\nx" }))));
        foreach (var (top, problem) in new[] { (3_000_000_000L, "3000000000 is more than 2147483647, the most it may be"), (0L, "0 is less than 1, the least it may be") })
        {
            var (ok, text) = Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "read-orchestrator-report"), ("orchestrator", "r"), ("top", top)));

            Assert.False(ok);
            Assert.StartsWith($"harness_read's input does not hold: $.top: {problem}; harness_read takes ", text, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A command line holding a secret of the run's is refused before anything starts, as the mask says it, and recorded
    /// as every refusal is - masked: its log, which writes the line, is never begun.
    /// </summary>
    [Fact]
    public async Task HarnessRead_ALineHoldingASecret_IsRefusedBeforeItRuns()
    {
        var runtime = Open(mask: new Masking("s3cr3t"), self: () => throw new InvalidOperationException("a refused call started a verb"));

        var secret = await Call(runtime, AgentTools.HarnessRead, "secret", ("verb", "read-anchor"), ("ids", new[] { "s3cr3t" }));

        Assert.Equal((false, "the call holds a secret of this run's, which the command line of a verb it runs never carries"), Said(secret));
        Assert.Equal((AgentToolRuntime.MaskRule, "read-anchor --json -- ***"), _events.All.OfType<PermissionDenied>().Select(denied => (denied.Rule, denied.Subject)).Single());
        Assert.False(File.Exists(AgentCallRecords.PhaseLogFile(_step, "secret")));
    }

    /// <summary>
    /// The answer is the verb's own document, as the tool's command gives it: the queue's on its exit 0, and a verb that
    /// exits otherwise answered as a failed call, its exit said before its document, which says the same exit - nothing of
    /// what it says on its error output among it, which the call's log keeps beside, with the verb's command line.
    /// </summary>
    [Fact]
    public async Task HarnessRead_TheAnswer_IsTheVerbsOwnJsonDocument()
    {
        var runtime = Open();

        var queue = await Call(runtime, AgentTools.HarnessRead, "queue", ("verb", "queue"));
        Assert.True(queue.Ok, queue.Text);

        var document = JsonNode.Parse(queue.Text)!.AsObject();
        Assert.Equal(0, document["exitCode"]!.GetValue<int>());
        Assert.Equal(["heavy", "process", "agent"], document["queue"]!.AsArray().Select(@class => @class!["class"]!.GetValue<string>()));

        var report = await Call(runtime, AgentTools.HarnessRead, "report", ("verb", "read-orchestrator-report"), ("orchestrator", "absent"));
        Assert.False(report.Ok);

        var exit = report.Text[..report.Text.IndexOf('\n', StringComparison.Ordinal)];
        var failed = JsonNode.Parse(report.Text[(exit.Length + 1)..])!.AsObject();
        Assert.Equal($"exit {failed["exitCode"]!.GetValue<int>()}:", exit);
        Assert.NotEqual(0, failed["exitCode"]!.GetValue<int>());

        var log = File.ReadAllText(AgentCallRecords.PhaseLogFile(_step, "report"));
        Assert.Contains("read-orchestrator-report --json -- absent", log, StringComparison.Ordinal);
        Assert.Contains("read-orchestrator-report: FAIL", log, StringComparison.Ordinal);
        Assert.DoesNotContain("FAIL", report.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// A verb whose phase's lines beside its log cannot be told - both its warnings, a line read in pieces and a process
    /// holding its output, the output failing - has them raised together once it has ended, and the call is told them as
    /// its fault, as it is told one alone - the one full disk both met said once, as no reader says one failure twice
    /// (KnownCauses.EachKept): never a defect that ends the run (AgentToolRuntime.Faulted, KnownCauses.EachIs). Red where the
    /// fault is read by the type they were raised together as.
    /// </summary>
    [Fact]
    public async Task HarnessRead_LinesOfItsPhaseThatFailTogether_AreToldAsItsFault()
    {
        var full = new IOException("There is not enough space on the disk.");
        var output = new UntellableOutput(_harness.Output, _ => true, full);
        var runtime = Open(processes: new InPiecesLeavingItsOutputHeld(), phaseOutput: output);

        Assert.Equal(
            (false, $"{AgentTools.HarnessRead} failed: There is not enough space on the disk"),
            Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "queue"))));
        Assert.Equal(
            [
                string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"{AgentToolRuntime.ChildLeg}: a line of its output ran past the longest text .NET holds ({ProcessRunner.LongestLine:N0} characters), and was kept and matched in pieces"),
                $"{AgentToolRuntime.ChildLeg}: {InPiecesLeavingItsOutputHeld.Held}",
            ],
            output.Untold);
    }

    /// <summary>
    /// A verb whose phase's lines beside its log cannot be told for different reasons - the first a line no UTF-8 can hold,
    /// the second the output failing - has them raised together, as the defect a failure that is no file's makes them
    /// (KnownCauses.Together), and the call is still told them as its fault, each in its own words, the first first: each
    /// is such a fault (AgentToolRuntime.Faulted, KnownCauses.EachIs, KnownCauses.EachSaid). Red where the fault is read,
    /// or said, by the type they were raised together as.
    /// </summary>
    [Fact]
    public async Task HarnessRead_LinesOfItsPhaseThatFailEachItsOwnWay_AreToldAsItsFault()
    {
        var unencodable = new System.Text.EncoderFallbackException("A lone surrogate cannot be written as UTF-8.");
        var full = new IOException("There is not enough space on the disk.");
        var output = new UntellableOutput(_harness.Output, line => line.EndsWith(InPiecesLeavingItsOutputHeld.Held, StringComparison.Ordinal) ? full : unencodable);
        var runtime = Open(processes: new InPiecesLeavingItsOutputHeld(), phaseOutput: output);

        Assert.Equal(
            (false, $"{AgentTools.HarnessRead} failed: A lone surrogate cannot be written as UTF-8. Then, met beside it: There is not enough space on the disk"),
            Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "queue"))));
        Assert.Equal(2, output.Untold.Count);
        Assert.EndsWith(InPiecesLeavingItsOutputHeld.Held, output.Untold[1], StringComparison.Ordinal);
    }

    /// <summary>
    /// A program that prints a line too long to hold whole, read in pieces, and exits 0, a process it left running holding
    /// its output (<see cref="Held"/>).
    /// </summary>
    private sealed class InPiecesLeavingItsOutputHeld : IProcessRunner
    {
        /// <summary>What the process it left running holds, as its result says it.</summary>
        public const string Held = "a process it left running holds its output";

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            request.OnStarted?.Invoke();
            request.OnLineInPieces?.Invoke();

            return Task.FromResult(new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false) { OutputHeld = Held });
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>
    /// A stand-in for the tool, started as it would be: a shell that prints each of <paramref name="names"/>' values, as
    /// the child was given them, then the command line it was given after its program.
    /// </summary>
    private static Func<(string Program, IReadOnlyList<string> Prefix)> Echoing(IReadOnlyList<string> names)
    {
        IReadOnlyList<string> prefix = OperatingSystem.IsWindows()
            ? ["/c", "echo", .. names.Count == 0 ? Array.Empty<string>() : [string.Concat(names.Select(name => $"[%{name}%]"))]]
            : ["-c", $"echo \"{string.Concat(names.Select(name => $"[${name}]"))}{(names.Count == 0 ? string.Empty : " ")}$*\"", "sh"];

        return () => (OperatingSystem.IsWindows() ? "cmd" : "sh", prefix);
    }
}
