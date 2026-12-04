using System.Reflection;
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
/// change no longer selects goes red here, in the ordinary suite, before the proof is ever run.
/// </summary>
public sealed class AffectedArmsRecordTests
{
    /// <summary>The registry, from the repository's root.</summary>
    public const string Registry = "tests/affected-arms/arms.txt";

    /// <summary>The directory of its texts, from the repository's root.</summary>
    public const string TextDirectory = "tests/affected-arms/texts";

    /// <summary>
    /// Every arm of the registry, read and verified as every reader of a registry reads it, is one the proof alone reads,
    /// is made in this tree as its texts say, and selects the class of every test its C and G rows name - never the suite
    /// whole, which would prove nothing of the selection.
    /// </summary>
    [Fact]
    public async Task EachArmsChange_SelectsTheClassOfEveryTestItsRowsName()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var root = Prose.RepositoryRoot();
        var harness = new HarnessFactory();
        var settings = new MutationSettings { Registry = Registry, TextDirectory = TextDirectory };
        var validation = await MutationRegistryValidation.ValidateAsync(
            await File.ReadAllTextAsync(Path.Combine(root, Registry), cancellationToken),
            new TreeFiles(root),
            settings,
            new HarnessConfig(),
            cancellationToken);

        Assert.True(validation.Valid, string.Join(Environment.NewLine, validation.Refusal(Registry)));
        Assert.NotEmpty(validation.Registry.Arms);

        using var graph = new TempDirectory();
        var graphs = new CodebaseGraphService(
            harness.GitClient, harness.FileSystem, harness.OrchestrationStore, CodeGraphExtractors.OfThisBuild, harness.Platform, new RunningToolDouble(), harness.Output, TimeProvider.System);
        var request = new CodebaseGraphSync(
            new HarnessLayout(root, root),
            new OrchestratorLayout("affected-arms-record", graph.Path),
            CodebaseGraphShape.Default,
            WorktreeSettings.DefaultRoot,
            Rebuild: false,
            "the record of this repository's arms");
        var listing = Listing();
        var problems = new List<string>();

        foreach (var arm in validation.Registry.Arms)
        {
            if (!arm.OnlyProved)
            {
                problems.Add($"arm '{arm.Id}' names its target, runner, cases or diag: this repository's arms are read by prove-affected-tests alone");
            }

            var (made, unmade) = ArmChange.Made(harness.FileSystem, root, arm);

            if (unmade is { } why)
            {
                problems.Add($"arm '{arm.Id}' is not made in this tree: {why}");
                continue;
            }

            var ask = await ArmChange.AskAsync(graphs, harness.FileSystem, request, arm.Id, made, Path.Combine(graph.Path, "sides", arm.Id), cancellationToken);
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
