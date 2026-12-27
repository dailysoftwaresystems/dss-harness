using System.Reflection;
using System.Text;
using DssHarness.Core.Codebase;
using DssHarness.Core.Configuration;
using DssHarness.Core.Mutations;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Repository;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// The record of this repository's arms, which prove-affected-tests alone runs: each arm's change, made in memory and asked
/// of a graph of this tree as the proof asks of a leg's copy (<see cref="ArmChange"/>), selects every unit its C rows and G
/// rows name - the classes of this suite, listed from the suite itself - with no build and no test run. A row whose test the
/// change no longer selects goes red here, in the ordinary suite, before the proof is ever run. Beside them, the changes of
/// this tree only a run decides the tests of - a file read as text, a program started: no reference the compiler bound leads
/// from them to a test, so they are no arm of the registry, whose changes must select what they redden.
/// </summary>
/// <param name="tree">The graph of this tree every change is asked of: made once for all.</param>
[Collection(MemoryMeasured.Name)]
public sealed class AffectedArmsRecordTests(AffectedArmsRecordTests.GraphOfThisTree tree) : IClassFixture<AffectedArmsRecordTests.GraphOfThisTree>
{
    /// <summary>The registry, from the repository's root.</summary>
    public const string Registry = "tests/affected-arms/arms.txt";

    /// <summary>The directory of its texts, from the repository's root.</summary>
    public const string TextDirectory = "tests/affected-arms/texts";

    /// <summary>
    /// The arms by what their changes are of, each group asked by a row of its own that stands alone: a runner that deals the rows out gives
    /// each its own process. The graph of this tree is made once a process and is the larger part of a row's time, so the groups are few and of
    /// about as many arms each.
    /// </summary>
    private static readonly string[] Topics = ["help-gate-note", "proof-help-miss", "anchor-resource", "gtest-disabled"];
    private static readonly string[] Services = ["sweep-refusal", "proof-only-arm", "jest-red"];

    /// <summary>
    /// Each arm of the registry is in one group and one alone, and each group names arms of it alone: no arm is left unasked by the rows
    /// that ask a group.
    /// </summary>
    [Fact]
    public async Task EveryArmOfTheRegistry_IsInOneGroup_AndInNoOther()
    {
        var registry = await ReadAsync();

        Assert.NotEmpty(registry.Arms);
        Assert.Equal(registry.Arms.Select(arm => arm.Id).Order(StringComparer.Ordinal), Topics.Concat(Services).Order(StringComparer.Ordinal));
    }

    /// <summary>The changes of the help topics, a project file and a shard strategy select the class of every test their rows name (<see cref="SelectAsync"/>).</summary>
    [Fact]
    public Task EachArmOfTheTopics_SelectsTheClassOfEveryTestItsRowsName() => SelectAsync(Topics);

    /// <summary>The changes of the services and the readers of the proof and its reports select the class of every test their rows name (<see cref="SelectAsync"/>).</summary>
    [Fact]
    public Task EachArmOfTheServices_SelectsTheClassOfEveryTestItsRowsName() => SelectAsync(Services);

    /// <summary>The registry, read and verified as every reader of a registry reads it.</summary>
    private static async Task<MutationRegistry> ReadAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var root = Prose.RepositoryRoot();
        var settings = new MutationSettings { Registry = Registry, TextDirectory = TextDirectory };
        var validation = await MutationRegistryValidation.ValidateAsync(
            await File.ReadAllTextAsync(Path.Combine(root, Registry), cancellationToken),
            new TreeFiles(root),
            settings,
            new HarnessConfig(),
            cancellationToken);

        Assert.True(validation.Valid, string.Join(Environment.NewLine, validation.Refusal(Registry)));
        return validation.Registry;
    }

    /// <summary>
    /// Every arm <paramref name="group"/> names is one the proof alone reads, is made in this tree as its texts say, and selects the class of
    /// every test its C and G rows name - never the suite whole, which would prove nothing of the selection.
    /// </summary>
    private async Task SelectAsync(IReadOnlyCollection<string> group)
    {
        var root = Prose.RepositoryRoot();
        var registry = await ReadAsync();
        var listing = Listing();
        var problems = new List<string>();

        foreach (var arm in registry.Arms.Where(arm => group.Contains(arm.Id, StringComparer.Ordinal)))
        {
            if (!arm.OnlyProved)
            {
                problems.Add($"arm '{arm.Id}' names its target, runner, cases or diag: this repository's arms are read by prove-affected-tests alone");
            }

            var (made, unmade) = ArmChange.Made(tree.Harness.FileSystem, root, arm);

            if (unmade is { } why)
            {
                problems.Add($"arm '{arm.Id}' is not made in this tree: {why}");
                continue;
            }

            var ask = await tree.AskAsync(arm.Id, made);
            var selected = AffectedTests.Units("suite", ask, new XunitShards(), listing);
            var held = selected.Names.Select(Comparable).ToHashSet(StringComparer.Ordinal);

            if (arm.Reds.Count == 0)
            {
                problems.Add($"arm '{arm.Id}' names no test its change reddens");
            }

            // A change that runs the suite whole selects nothing the proof could find too small: its rows prove nothing.
            if (selected.Whole)
            {
                problems.Add($"arm '{arm.Id}': its change runs the suite whole ({selected.WholeBecause}), so its rows prove nothing of what it selects");
                continue;
            }

            foreach (var (row, test) in arm.Reds.Select(test => ("C", test)).Concat(arm.Greens.Select(test => ("G", test))))
            {
                var unit = Comparable(test[..Math.Max(0, test.LastIndexOf('.'))]);

                if (!held.Contains(unit))
                {
                    problems.Add(
                        $"arm '{arm.Id}': its {row} row's test '{test}' is of '{unit}', which its change does not select - it selects "
                        + $"{(selected.Names.Count == 0 ? "nothing" : string.Join(", ", selected.Names))}");
                }
            }
        }

        // Each problem whole, one to a line: a list's assertion cuts every item short, and a cut why tells nothing.
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    /// <summary>
    /// The changes of this tree that are no arm, each of which the graph alone answers, in one row for they share its graph:
    /// one whose tests only a run decides chooses none and is said by its own node as one no test is reached from - a template and a
    /// document a test reads as text, and an option a test sees in what the started tool prints -, for the suite run whole covers it; and a
    /// heading of the exit codes' topic chooses the classes whose code calls what renders it (<c>HelpTopics.Render</c>), as the compiler bound
    /// them, and never the class that reads the topic from the tool it starts: no reference leads there.
    /// </summary>
    [Fact]
    public async Task AChangeOnlyARunTellsTheTestsOf_ChoosesNone_AndAHelpHeadingTheClassesThatRenderIt()
    {
        foreach (var (site, before, after, node) in OnlyARunTells)
        {
            var answer = (await tree.AskAsync("a-run-decides", [Edited(site, before, after)])).Answer;

            Assert.True(answer.Tests.Count == 0, $"{site}: it chooses {answer.Tests.Count} test(s)");
            Assert.Equal([(site, node)], answer.Untested.Select(untested => (untested.Change.Path, untested.Change.Id)));
        }

        var ask = await tree.AskAsync(
            "exit-codes-heading",
            [Edited("src/DssHarness.Core/Help/HelpTopics.Overview.cs", "builder.AppendLine(\"  build, test, run, clean\");", "builder.AppendLine(\"  build, test, run and clean\");")]);
        var selected = AffectedTests.Units("suite", ask, new XunitShards(), Listing());
        var classes = selected.Names.Select(Comparable).ToHashSet(StringComparer.Ordinal);

        Assert.False(selected.Whole);
        Assert.Empty(ask.Answer.Untested);
        Assert.All(
            [typeof(HelpTests), typeof(CliEndToEndTests), typeof(MachineWideMutexTests), typeof(HostSecretsStoreTests), typeof(SyncServeHandlerTests), typeof(WorkflowTemplatesTests), typeof(AnchorArmsServiceTests)],
            (Type rendering) => Assert.Contains(rendering.FullName!, classes));
        Assert.DoesNotContain(typeof(ExitCodeContractTests).FullName!, classes);
    }

    /// <summary>The changes whose tests only a run decides: the file, what of it is changed, there once, what that becomes, and the node the change is of.</summary>
    private static readonly (string Site, string Before, string After, string Node)[] OnlyARunTells =
    [
        (
            "src/DssHarness.Core/Orchestration/Flow/Templates/implementation/implementation.yml",
            "noTests: 'no work item built in this run kept a test its change affects'",
            "noTests: 'no work item built in this run kept a test'",
            "yaml:src/DssHarness.Core/Orchestration/Flow/Templates/implementation/implementation.yml#steps[9].steps[5].noTests"),
        (
            "src/DssHarness.Core/Anchors/Templates/anchor-registry.md",
            "it by its id, for example `{{example}}`.",
            "it by its id, for example {{example}}.",
            "markdown:src/DssHarness.Core/Anchors/Templates/anchor-registry.md#{{title}}/How the registries work"),
        (
            "src/DssHarness.Cli/Commands/UpdateToolCommand.cs",
            "HelpName = \"directory\",",
            "HelpName = \"dir\",",
            "csharp:/dssharness/DssHarness.Cli.Commands.UpdateToolCommand.ToolPathOption"),
        (
            "docs/architecture.md",
            "had no start time, when some processes on this machine started, so a process id",
            "had no start time, when some processes on this machine started, so an id",
            "markdown:docs/architecture.md#DssHarness architecture/Leg integrity/One run per build directory"),
    ];

    /// <summary>The file at <paramref name="site"/> with <paramref name="before"/>, which must stand in it once, made <paramref name="after"/>.</summary>
    private static ArmFile Edited(string site, string before, string after)
    {
        var bytes = File.ReadAllBytes(Path.Combine(Prose.RepositoryRoot(), site));
        var text = Encoding.UTF8.GetString(bytes);

        Assert.Equal(2, text.Split(before).Length);

        return new ArmFile(site, bytes, Encoding.UTF8.GetBytes(text.Replace(before, after, StringComparison.Ordinal)));
    }

    /// <summary>A graph of this tree, kept in a directory of its own for the changes asked of it.</summary>
    public sealed class GraphOfThisTree : IDisposable
    {
        private readonly TempDirectory _graph = new();
        private readonly CodebaseGraphService _graphs;
        private readonly CodebaseGraphSync _request;

        /// <summary>The graph's service over this tree; the graph is made as the first change is asked.</summary>
        public GraphOfThisTree()
        {
            var root = Prose.RepositoryRoot();
            _graphs = new(
                Harness.GitClient, Harness.FileSystem, Harness.OrchestrationStore, CodeGraphExtractors.OfThisBuild, Harness.Platform, new RunningToolDouble(), Harness.Output, TimeProvider.System, CodeGraphResolvers.OfThisBuild(Harness.ProcessRunner, Harness.FileSystem, Harness.OrchestrationStore, TestHost.System), Harness.GraphToolchains(Harness.FileSystem));
            _request = new(
                new HarnessLayout(root, root),
                OrchestratorLayout.RecordLessGraph("affected-arms-record", _graph.Path),
                CodebaseGraphShape.Default,
                WorktreeSettings.DefaultRoot,
                Rebuild: false,
                "the record of this repository's arms");
        }

        internal HarnessFactory Harness { get; } = new();

        /// <summary>What the change <paramref name="files"/> make, asked as the proof asks it (<see cref="ArmChange.AskAsync"/>), named <paramref name="name"/>.</summary>
        internal Task<AffectedAsk> AskAsync(string name, IReadOnlyList<ArmFile> files)
            => ArmChange.AskAsync(_graphs, Harness.FileSystem, _request, name, files, Path.Combine(_graph.Path, "sides", name), programs: false, TestContext.Current.CancellationToken);

        /// <inheritdoc/>
        public void Dispose() => _graph.Dispose();
    }

    /// <summary>
    /// This suite's units as its runner lists them: each class that runs a test, named as a .NET runner names a class - a
    /// nested one after its outer's <c>+</c>.
    /// </summary>
    private static TestListing Listing()
        => new([
            .. typeof(AffectedArmsRecordTests).Assembly.GetTypes()
                .Where(type => type is { IsClass: true, IsAbstract: false, IsGenericTypeDefinition: false }
                    && type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static).Any(method => method.IsDefined(typeof(FactAttribute), inherit: true)))
                .Select(type => new TestUnit(type.FullName!, []))
                .OrderBy(unit => unit.Name, StringComparer.Ordinal),
        ]);

    /// <summary>A class's name as a row and a listing both say it: a nested class's '+' read as the '.' a row writes.</summary>
    private static string Comparable(string name) => name.Replace('+', '.');

    /// <summary>This tree as a registry reads it: its files as they stand, and nothing withheld - git ignores none of them.</summary>
    private sealed class TreeFiles(string root) : IRegistryFiles
    {
        /// <inheritdoc/>
        public StringComparer Names => StringComparer.Ordinal;

        /// <inheritdoc/>
        public bool Exists(string path) => File.Exists(Path.Combine(root, path));

        /// <inheritdoc/>
        public Task<byte[]> ReadAsync(string path, CancellationToken cancellationToken) => File.ReadAllBytesAsync(Path.Combine(root, path), cancellationToken);

        /// <inheritdoc/>
        public bool IsWithheld(string path) => false;

        /// <inheritdoc/>
        public TextDirectoryListing? List(string? textDirectory)
            => textDirectory is null
                ? null
                : new TextDirectoryListing(textDirectory, [.. Directory.EnumerateFiles(Path.Combine(root, textDirectory)).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)]);
    }
}
