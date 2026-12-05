using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// This repository's own case of what a change of a file affects: its tests that read its documents, its workflows and
/// what its tool embeds are reached by a change of each, through the real code and projects that lead there. A file that
/// is only read is held by its own path, whatever is in it.
/// </summary>
public sealed class CodebaseAffectedRepositoryTests
{
    private const string Core = "src/DssHarness.Core";
    private const string Tests = "tests/dss-harness-test";

    /// <summary>The code and the projects that lead from the files to the tests.</summary>
    private static readonly string[] Code =
    [
        $"{Core}/Anchors/AnchorRegistrySkeleton.cs",
        $"{Core}/DssHarness.Core.csproj",
        $"{Core}/Mutations/MutationFixture.cs",
        $"{Tests}/AnchorRegistryDocumentTests.cs",
        $"{Tests}/BuildToolsTests.cs",
        $"{Tests}/HelpTests.Skills.cs",
        $"{Tests}/MutationFixtureTests.cs",
        $"{Tests}/PackagePipelineTests.cs",
        $"{Tests}/Prose.cs",
        $"{Tests}/SamplingLimitsTests.cs",
        $"{Tests}/ToolsDocumentTests.cs",
        $"{Tests}/WorkflowFiles.cs",
        $"{Tests}/dss-harness-test.csproj",
    ];

    /// <summary>The files read, with a test that reads each.</summary>
    private static readonly (string Path, string Test)[] Read =
    [
        // By its name, given to a helper.
        ("docs/architecture.md", nameof(SamplingLimitsTests.TheArchitecture_NamesTheFourLimits_InTheirOwnWords)),
        ("README.md", nameof(HelpTests.TheSkillsTopic_SaysThePlaceholderThePlacesAndTheFolderHandedToTheStep)),
        ("docs/tools.md", nameof(ToolsDocumentTests.TheToolsChapter_SaysEveryToolOfTheRegistry_InItsOrder_AndNoOther)),

        // Embedded in the tests, found by a name code ends.
        (".github/workflows/deploy.yml", nameof(PackagePipelineTests.WhatDeployStarts_PublishesWhatItPromoted_FromTheCommitItPinned_AndNoOther)),
        (".github/workflows/pipeline-pkg.yml", nameof(PackagePipelineTests.WhatDeployStarts_PublishesWhatItPromoted_FromTheCommitItPinned_AndNoOther)),
        (".github/workflows/test.yml", nameof(BuildToolsTests.EachWorkflowRunningThisSuite_SaysItsRunnerHoldsEveryBuildTool)),

        // Embedded in the tool, found by a constant, whole or as what its names begin with.
        ($"{Core}/Anchors/Templates/anchor-registry.md", nameof(AnchorRegistryDocumentTests.TheSkeleton_SpellsItsExampleWithTheConfiguredRule)),
        ("tests/mutation-fixture/texts/charge.after", nameof(MutationFixtureTests.EveryFileOfTheFixture_IsEmbedded_UnderItsPathInIt)),
    ];

    /// <summary>
    /// Each of the files reaches the test that reads it, changed and taken out, and none a test that reads nothing - which
    /// is in the same class as one that does.
    /// </summary>
    [Fact]
    public void AFileItsTestsRead_ReachesThem()
    {
        var tree = AffectedTree.Of(
        [
            .. Code.Select(path => (path, File.ReadAllText(Path.Combine(Prose.RepositoryRoot(), path)).ReplaceLineEndings("\n"))),
            .. Read.Select(read => (read.Path, "text\n")),
        ]);

        foreach (var (path, test) in Read)
        {
            Assert.True(File.Exists(Path.Combine(Prose.RepositoryRoot(), path)), path);

            foreach (var affected in new[] { tree.Affected(path), tree.AffectedWithout(tree.Without(path), path) })
            {
                var reached = affected.Tests.Select(one => one.Listed.Name).ToList();

                Assert.Contains(test, reached);
                Assert.DoesNotContain(nameof(SamplingLimitsTests.TheTwoThatAlwaysHold_AreTheRelativeToolAndTheHiddenCommandLine), reached);
            }
        }
    }

    /// <summary>
    /// A change of the tool's program reaches, through the key this suite's project gives the path of what it builds
    /// under and the code that reads that key, every test that runs the built program - and no test that does not, though
    /// both are of the one project that builds the program to run it - with no doubt of which tests run it.
    /// </summary>
    [Fact]
    public void AChangeOfTheProgram_ReachesTheTestsThatRunIt_ThroughTheKeyItsPathIsGivenUnder()
    {
        string[] files =
        [
            "src/DssHarness.Cli/DssHarness.Cli.csproj",
            "src/DssHarness.Cli/Program.cs",
            $"{Tests}/dss-harness-test.csproj",
            $"{Tests}/CliRunner.cs",
            $"{Tests}/WorkflowCacheCommandTests.cs",
            $"{Tests}/SamplingLimitsTests.cs",
        ];

        var tree = AffectedTree.Of([.. files.Select(path => (path, File.ReadAllText(Path.Combine(Prose.RepositoryRoot(), path)).ReplaceLineEndings("\n")))]);
        var affected = tree.Affected("src/DssHarness.Cli/Program.cs");

        Assert.Equal(
            [
                nameof(WorkflowCacheCommandTests.List_NamesTheCachesDirectory_InTextAndInJson),
                nameof(WorkflowCacheCommandTests.PruneUnusedDaysOfAHundredThousand_PrunesEveryUnused),
                nameof(WorkflowCacheCommandTests.Prune_WithDaysBelowNone_IsAUsageError_NamingTheCache_AndRemovesNothing),
                nameof(WorkflowCacheCommandTests.Prune_WithoutItsDays_IsAUsageError),
                nameof(WorkflowCacheCommandTests.TheCliATestStarts_KeepsItsStateInTheTestProcesssOwn_NeverTheMachineUsersOwn),
            ],
            affected.Tests.Select(test => string.Join('.', test.Types) is var type && type == nameof(WorkflowCacheCommandTests) ? test.Listed.Name ?? string.Empty : $"{type}.{test.Listed.Name}").Distinct().Order(StringComparer.Ordinal));
        Assert.DoesNotContain(affected.Doubts, doubt => doubt.Kind == GraphAffectedDoubts.Program);
        Assert.Empty(affected.DoubtTests);
    }
}
