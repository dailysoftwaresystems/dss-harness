using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>
/// The run's list of issues it found and left, <c>pre-existing-issues.jsonl</c>: a log made empty with the run, a line for
/// each change of the list (<see cref="OwnedRecordTests"/>), each issue of it numbered in the order added and proven, with
/// a title and a description, its quote or output whole.
/// </summary>
public sealed class PreExistingIssuesTests
{
    private static readonly DateTimeOffset At = new(2026, 10, 19, 12, 0, 0, TimeSpan.Zero);

    private static WorkflowDefinition Parse(string text)
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", text);

    /// <summary>The run's records in a directory of its own.</summary>
    private static (HarnessFactory Harness, OrchestratorLayout Layout, FlowRunRecords Records) Run(string directory)
    {
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(directory, directory), "r1");
        var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", Parse("name: flow\nsteps:\n  - name: one\n    type: orient\n")));
        return (harness, layout, records);
    }

    private static PreExistingIssuesFile Of(params PreExistingIssue[] issues) => new(1, "r1", At, issues);

    private static PreExistingIssue Issue(int n, PreExistingProof proof)
        => new(PreExistingIssue.IdOf(n), "One", "What it is.", ["src/A.cs"], proof, "not critical, and in no step's way", "one", At);

    /// <summary>
    /// The list is created empty with the run, as a log of its first line alone, which a resume that finds it missing asks
    /// for by name, and reads back as exactly that.
    /// </summary>
    [Fact]
    public void TheListOfIssuesIsCreatedEmptyWithTheRun()
    {
        using var temp = new TempDirectory();
        var (harness, layout, records) = Run(temp.Path);

        using (records)
        {
            var issues = harness.OrchestrationStore.ReadSpeltPreExistingIssues(layout);

            Assert.NotNull(issues);
            Assert.Equal((1, "r1"), (issues.Schema, issues.Run));
            Assert.Empty(issues.Issues);
            Assert.Equal(Path.Combine(layout.Directory, "pre-existing-issues.jsonl"), layout.PreExistingIssuesFile);
            Assert.StartsWith("{\"schema\":2,\"run\":\"r1\",\"log\":\"", Assert.Single(File.ReadAllLines(layout.PreExistingIssuesFile)), StringComparison.Ordinal);
            Assert.StartsWith("{\"schema\":2,\"run\":\"r1\",\"log\":\"", Assert.Single(File.ReadAllLines(layout.NextRoundFile)), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// What earlier runs decided is read from each run's own list once, again only where that list stands otherwise, and an id
    /// has the list of the one run it names read alone - a run the repository lists, never a path an id spells. The asking run's
    /// own list is not among them. Red where each lookup reads every run's list.
    /// </summary>
    [Fact]
    public void EarlierRunsIssues_AreReadOnce_AndAnIdReadsTheRunItNamesAlone()
    {
        using var temp = new TempDirectory();
        var layouts = new Dictionary<string, OrchestratorLayout>(StringComparer.Ordinal);
        var harness = new HarnessFactory();
        var repository = new HarnessLayout(temp.Path, temp.Path);

        foreach (var name in new[] { "r1", "r2", "r3" })
        {
            var layout = layouts[name] = OrchestratorLayout.Of(repository, name);
            harness.OrchestrationStore.WriteOrchestrator(layout, new OrchestratorRecord { Kind = OrchestratorRecord.KindName, Name = name, Model = "some-model", CreatedAt = DateTimeOffset.UnixEpoch, Parallel = 1 });
            harness.OrchestrationStore.WritePreExistingIssues(layout, new PreExistingIssuesFile(1, name, At, [Issue(1, new PreExistingProof("read", "3e0b8f5", "src/A.cs", "1-2", Quote: "q")) with { Decided = new("ignore", "a person") }]));
        }

        var files = new ReadsOfLists(harness.FileSystem);
        var earlier = new FlowEarlierIssues(new OrchestrationStore(files, harness.Output), files, repository, "r3");

        Assert.Equal("r2/pe-1", earlier.Named("r2/pe-1")?.Id);
        Assert.Equal(["r2"], files.Read.Distinct());
        var once = files.Read.Count;
        Assert.Equal(["r1/pe-1", "r2/pe-1"], earlier.All().Select(issue => issue.Id));
        Assert.Equal((once, once), (files.Read.Count(run => run == "r1"), files.Read.Count(run => run == "r2")));
        _ = earlier.All();
        Assert.Null(earlier.Named("r1/pe-2"));
        Assert.Null(earlier.Named("r3/pe-1"));
        Assert.Null(earlier.Named("../r1/pe-1"));
        Assert.Equal(2 * once, files.Read.Count);
    }

    /// <summary>Says which run's list of issues is read, each time it is.</summary>
    private sealed class ReadsOfLists(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public List<string> Read { get; } = [];

        public override Stream OpenRead(string path)
        {
            Told(path);
            return base.OpenRead(path);
        }

        private void Told(string path)
        {
            if (Path.GetFileName(path) == OrchestratorLayout.PreExistingIssuesFileName)
            {
                Read.Add(Path.GetFileName(Path.GetDirectoryName(path)!));
            }
        }
    }

    /// <summary>
    /// A quote and an output of two megabytes each are a proof like any other, written to the run's list and read back
    /// whole: no length makes a proof wrong, and none is cut.
    /// </summary>
    [Fact]
    public void ATwoMegabyteQuoteAndOutput_AreKeptWhole()
    {
        using var temp = new TempDirectory();
        var (harness, layout, records) = Run(temp.Path);
        var quote = new string('q', 2 * 1024 * 1024);
        // Sixteen characters a line with its separator, and one line more than 2 MiB holds: the join names a
        // separator only between lines, so 2 MiB / 16 lines alone is one character short of 2 MiB.
        var output = string.Join("\n", Enumerable.Range(1, 2 * 1024 * 1024 / 16 + 1).Select(line => $"line {line,10}"));

        using (records)
        {
            harness.OrchestrationStore.WritePreExistingIssues(layout, Of(
                Issue(1, new PreExistingProof("read", "3e0b8f5", "src/A.cs", "1-65536", Quote: quote)),
                Issue(2, new PreExistingProof("ran", "3e0b8f5", Command: "make test", Output: output))));
        }

        var read = new HarnessFactory().OrchestrationStore.ReadSpeltPreExistingIssues(layout)!.Issues;

        Assert.Equal((quote, output), (read[0].Proof.Quote, read[1].Proof.Output));
        Assert.True(output.Length >= 2 * 1024 * 1024, $"{output.Length} characters");
    }

    /// <summary>
    /// What a proof must say to be one, each left out by itself and said: its kind, the commit it was made on, and - by its
    /// kind - the file, the lines and what they say, or the call and what it answered. A member of the other kind is asked
    /// for by neither.
    /// </summary>
    [Theory]
    [InlineData("read", "c", "f", "1", "q", null, null, null)]
    [InlineData("ran", "c", null, null, null, "cmd", "out", null)]
    [InlineData("said", "c", "f", "1", "q", "cmd", "out", "'said' is not what a proof is")]
    [InlineData("READ", "c", "f", "1", "q", null, null, "'READ' is not what a proof is")]
    [InlineData("read", " ", "f", "1", "q", null, null, "it says no commit it was made on")]
    [InlineData("ran", "", null, null, null, "cmd", "out", "it says no commit it was made on")]
    [InlineData("read", "c", null, "1", "q", "cmd", "out", "a proof that reads names the file, the lines and what they say")]
    [InlineData("read", "c", "f", " ", "q", "cmd", "out", "a proof that reads names the file, the lines and what they say")]
    [InlineData("read", "c", "f", "1", "", "cmd", "out", "a proof that reads names the file, the lines and what they say")]
    [InlineData("ran", "c", "f", "1", "q", null, "out", "a proof that runs names the call and what it answered")]
    [InlineData("ran", "c", "f", "1", "q", "cmd", " ", "a proof that runs names the call and what it answered")]
    public void AProofSaysAllItsKindNames_OrWhatItLacks(string kind, string at, string? file, string? lines, string? quote, string? command, string? output, string? problem)
        => Assert.Equal(problem, new PreExistingProof(kind, at, file, lines, quote, command, output).Problem());

    /// <summary>
    /// Every entry is proven: what the triage read or ran on the base commit, never what the reporting agent said. A proof
    /// that names nothing of its kind is refused, with nothing written; so is an entry out of its place, as it is written
    /// and as it is read.
    /// </summary>
    [Fact]
    public void EveryEntryIsProvenAndInItsPlace_OrRefused()
    {
        using var temp = new TempDirectory();
        var (harness, layout, records) = Run(temp.Path);
        var store = harness.OrchestrationStore;
        var ran = new PreExistingProof("ran", "c", Command: "cmd", Output: "out");

        using (records)
        {
            var begun = File.ReadAllText(layout.PreExistingIssuesFile);
            var unproven = Issue(1, new PreExistingProof("read", "3e0b8f5", null, "1-2", "quote", null, null));

            Assert.Equal(
                $"Refusing to write '{layout.PreExistingIssuesFile}', which would not read back: a proof that reads names the file, the lines and what they say.",
                Assert.Throws<InvalidOperationException>(() => store.WritePreExistingIssues(layout, Of(unproven))).Message);
            Assert.Equal(
                $"Refusing to write '{layout.PreExistingIssuesFile}', which would not read back: ids are pe-<n>, in the order added.",
                Assert.Throws<InvalidOperationException>(() => store.WritePreExistingIssues(layout, Of(Issue(2, ran)))).Message);
            Assert.Equal("ids are pe-<n>, in the order added", Of(Issue(2, ran)).Problem());
            Assert.Equal("ids are pe-<n>, in the order added", Of(Issue(1, ran), Issue(1, ran)).Problem());
            Assert.Null(Of(Issue(1, ran), Issue(2, ran)).Problem());
            Assert.Equal(begun, File.ReadAllText(layout.PreExistingIssuesFile));
        }
    }

    /// <summary>An issue the list holds is never taken out of it: a list without one it held is the engine's fault, said before anything is written.</summary>
    [Fact]
    public void AnIssueIsNeverTakenOut()
    {
        using var temp = new TempDirectory();
        var (harness, layout, records) = Run(temp.Path);
        var store = harness.OrchestrationStore;
        var ran = new PreExistingProof("ran", "c", Command: "cmd", Output: "out");

        using (records)
        {
            store.WritePreExistingIssues(layout, Of(Issue(1, ran), Issue(2, ran)));
            var written = File.ReadAllText(layout.PreExistingIssuesFile);

            Assert.Equal(
                "The entry 'pe-2' is gone, and nothing takes an entry out of its record.",
                Assert.Throws<InvalidOperationException>(() => store.WritePreExistingIssues(layout, Of(Issue(1, ran)))).Message);
            Assert.Equal(written, File.ReadAllText(layout.PreExistingIssuesFile));
        }
    }
}
