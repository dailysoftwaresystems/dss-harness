using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// This repository's own case of what a change of a file affects: its tests that read its documents, its workflows and
/// what its tool embeds by a text - a path, the name one is embedded by - are chosen by a change of none, for a text may be a
/// path or not, while what reads each is shown through the real code and projects that lead there. Such a test is named.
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
    /// Each of the files, changed and taken out, chooses neither the test that reads it by a text nor one that reads nothing,
    /// and has what reads it shown.
    /// </summary>
    [Fact]
    public void AFileItsTestsReadByAText_ChoosesNone_AndWhatReadsItIsShown()
    {
        var tree = AffectedTree.Of(
        [
            .. Code.Select(path => (path, File.ReadAllText(Path.Combine(Prose.RepositoryRoot(), path)).ReplaceLineEndings("\n"))),
            .. Read.Select(read => (read.Path, "text\n")),
        ]);

        foreach (var (path, test) in Read)
        {
            Assert.True(File.Exists(Path.Combine(Prose.RepositoryRoot(), path)), path);

            Assert.NotEmpty(tree.Queries.Steps(CodeGraphIds.FileId(path), GraphRelations.Edges(GraphRelations.Readers)));

            foreach (var affected in new[] { tree.Affected(path), tree.AffectedWithout(tree.Without(path), path) })
            {
                var reached = affected.Tests.Select(one => one.Listed.Name).ToList();

                Assert.DoesNotContain(test, reached);
                Assert.DoesNotContain(nameof(SamplingLimitsTests.TheTwoThatAlwaysHold_AreTheRelativeToolAndTheHiddenCommandLine), reached);
            }
        }
    }
}
