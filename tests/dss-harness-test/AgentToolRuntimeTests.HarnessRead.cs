using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Agents.SideTasks;
using DssHarness.Core.Git;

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
    /// A verb's command line is the verb, each option given - a flag by itself where it is true, a text after its option,
    /// each of a list's after its own - <c>--json</c> where the verb answers in a document, then its argument.
    /// </summary>
    [Fact]
    public async Task HarnessRead_TheVerbsLine_IsItsOptions_ThenJson_ThenItsArgument()
    {
        var runtime = Open(self: Echoing([]));

        Assert.Equal(
            (true, "read-anchor --pending --json A-1 B-2"),
            Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "read-anchor"), ("ids", new[] { "A-1", "B-2" }), ("pending", true), ("done", false))));
        Assert.Equal(
            (true, "read-orchestrator-report --steps s1 --steps s2 --by step --top 3 --json run-1"),
            Said(await Call(
                runtime,
                AgentTools.HarnessRead,
                ("verb", "read-orchestrator-report"),
                ("orchestrator", "run-1"),
                ("steps", new[] { "s1", "s2" }),
                ("by", "step"),
                ("top", 3))));
        Assert.Equal((true, "help agent-clients"), Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "help"), ("topic", "agent-clients"))));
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
            ("check-ci-legs", "it reaches GitHub with the person's own credential, and a run's ci-read and ci-wait steps read CI"),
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
    /// A commit's name a verb hands git as a revision is held to the one check of every name a tool hands git: one that
    /// asks more of git's revision grammar than a ref's name or a hash with steps to an ancestor - a search of the
    /// commits' messages, which git matches by an expression in time no bound holds, a reflog's entry, a range - is
    /// refused before anything starts, naming what names a commit.
    /// </summary>
    [Fact]
    public async Task HarnessRead_ABaseThatAsksMoreOfGitsRevisionGrammar_IsRefusedBeforeAnythingStarts()
    {
        var started = 0;
        var runtime = Open(self: () =>
        {
            started++;
            throw new InvalidOperationException("a refused call started a verb");
        });

        foreach (var named in new[] { ":/^(a|aa)*$", "HEAD^{/(x+x+)+y}", "main@{1}", "main..HEAD", "HEAD:README.md" })
        {
            var (ok, text) = Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "check-anchor-balance"), ("base", named)));

            Assert.False(ok);
            Assert.StartsWith($"check-anchor-balance's base '{named}' is no commit's name: ", text, StringComparison.Ordinal);
            Assert.EndsWith($"; name {GitRefName.CommitNamed}", text, StringComparison.Ordinal);
        }

        Assert.Equal(0, started);
    }

    /// <summary>
    /// Each verb takes its own members alone, each of the kind it takes: one it does not take, one it needs left out, one
    /// of another kind - a member two verbs take as two kinds among them - and a list given empty are refused, and so is a
    /// text the verb's parser would read as an option or as a file of words to read, before anything starts.
    /// </summary>
    [Fact]
    public async Task HarnessRead_EachVerb_TakesItsOwnMembersAlone_AndNoWordItWouldReadAsAnOptionOrAFile()
    {
        var runtime = Open(self: () => throw new InvalidOperationException("a refused call started a verb"));
        const string Read = "the verb would read a word that begins with '-' as an option, and one that begins with '@' as a file of words to read";

        Assert.Equal((false, "queue does not take topic: it takes no other member"), Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "queue"), ("topic", "x"))));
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
        Assert.Equal(
            (false, $"read-anchor's ids '--pending' begins with '-': {Read}"),
            Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "read-anchor"), ("ids", new[] { "A-1", "--pending" }))));
        Assert.Equal(
            (false, $"help's topic '@words' begins with '@': {Read}"),
            Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "help"), ("topic", "@words"))));
        Assert.Equal(
            (false, "check-anchor-balance's base holds a control character"),
            Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "check-anchor-balance"), ("base", "main\nx"))));
        Assert.Equal(
            (false, "read-orchestrator-report's top is 3000000000, past the whole number its option holds"),
            Said(await Call(runtime, AgentTools.HarnessRead, ("verb", "read-orchestrator-report"), ("orchestrator", "r"), ("top", 3_000_000_000L))));
    }

    /// <summary>
    /// A command line holding a secret of the run's is refused before anything starts, as the mask says it, and recorded
    /// as every refusal is - masked: its log, which writes the line, is never begun.
    /// </summary>
    [Fact]
    public async Task HarnessRead_ALineHoldingASecret_IsRefusedBeforeItRuns()
    {
        var runtime = Open(mask: new Masking("s3cr3t"), self: () => throw new InvalidOperationException("a refused call started a verb"));

        var secret = await Call(runtime, AgentTools.HarnessRead, "secret", ("verb", "help"), ("topic", "s3cr3t"));

        Assert.Equal((false, "the call holds a secret of this run's, which the command line of a verb it runs never carries"), Said(secret));
        Assert.Equal((AgentToolRuntime.MaskRule, "help ***"), _events.All.OfType<PermissionDenied>().Select(denied => (denied.Rule, denied.Subject)).Single());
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
        Assert.Contains("read-orchestrator-report --json absent", log, StringComparison.Ordinal);
        Assert.Contains("read-orchestrator-report: FAIL", log, StringComparison.Ordinal);
        Assert.DoesNotContain("FAIL", report.Text, StringComparison.Ordinal);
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
