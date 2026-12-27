using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>
/// The table of what selects a test, held to the code: every implementation of the graph's contract has a fixture
/// (<see cref="AffectedFixture"/>), a new one's missing fixture a failing test; and in each, a file changed, added and
/// taken out selects the one test its language or its build binds it to and no other - an import, an <c>#embed</c>, a project
/// as it is built - and none that names it by a text - its path, through a helper, its folder, a pattern, the name it is
/// embedded or copied by - which the graph shows all the same.
/// </summary>
public sealed class CodebaseAffectedFixtureTests
{
    private static readonly string[] OfCode = [AffectedBy.Path, AffectedBy.Helper, AffectedBy.Folder, AffectedBy.Pattern];

    /// <summary>The name of every implementation of this build.</summary>
    public static TheoryData<string> Languages => [.. CodeGraphExtractors.OfThisBuild.All.Select(extractor => extractor.Language)];

    /// <summary>Every kind of file the graph reads has one fixture, with a file of that kind.</summary>
    [Fact]
    public void EveryKindOfFileTheGraphReads_HasOneFixture()
    {
        Assert.Equal(CodeGraphExtractors.OfThisBuild.All.Select(extractor => extractor.Language), AffectedFixture.All.Select(fixture => fixture.Language));
        Assert.Equal(
            AffectedFixture.All.Select(fixture => fixture.Language),
            AffectedFixture.All.Select(fixture => CodeGraphExtractors.OfThisBuild.Route(fixture.Sample.Name, fixture.Sample.Text).Extractor?.Language));
    }

    /// <summary>
    /// Each fixture holds every way its kind of file leads to a test: code, each way it reads a file; a project, by its
    /// own file and by what it is built with; every other kind, by what it names - but the fallback's, which says nothing, and
    /// a document's, whose links carry no change to what reads it (<see cref="ICodeGraphExtractor.LinksAlone"/>).
    /// What is built of some kinds can hold a file besides, and an MSBuild project can copy one.
    /// </summary>
    [Fact]
    public void EachFixture_HoldsEveryWayItsKindLeadsToATest()
    {
        foreach (var fixture in AffectedFixture.All)
        {
            var extractor = CodeGraphExtractors.OfThisBuild.Find(fixture.Language)!;
            var project = extractor.Extract(new CodeFileInput(fixture.Sample.Name, fixture.Sample.Text)).Nodes.Any(node => node.Kind == CodeNodeKinds.Project);
            string[] ways = extractor.BuiltBy is not null ? OfCode : project ? [AffectedBy.Project, AffectedBy.Link] : extractor.Claims.Fallback || extractor.LinksAlone ? [] : [AffectedBy.Link];
            var held = Ways(fixture);

            Assert.Equal((fixture.Language, string.Join(' ', ways)), (fixture.Language, string.Join(' ', ways.Where(held.Contains))));
        }

        Assert.Equal(["c", "cpp", "csharp", "dart", "javascript", "msbuild", "razor", "typescript"], With(AffectedBy.Embedded));
        Assert.Equal(["msbuild"], With(AffectedBy.Copied));

        static HashSet<string> Ways(AffectedFixture fixture) => fixture.Changes.Where(change => change.Test is not null).Select(change => change.By).ToHashSet(StringComparer.Ordinal);

        static IEnumerable<string> With(string way) => AffectedFixture.All.Where(fixture => Ways(fixture).Contains(way)).Select(fixture => fixture.Language);
    }

    /// <summary>
    /// A file of every kind the graph reads selects no test that names it by a text, however that does, and what names it is
    /// shown: what kind of file one is says nothing of how it is read.
    /// </summary>
    /// <param name="language">The implementation that reads the kind.</param>
    [Theory]
    [MemberData(nameof(Languages))]
    public void AFileOfEachKind_SelectsNoTestThatNamesItByAText_AndTheGraphShowsWhatDoes(string language)
    {
        const string Tests = "reading/ReadTests.cs";
        var (name, text) = Fixture(language).Sample;

        Selects(
            [
                ($"samples/path/{name}", text),
                ($"samples/helper/{name}", text),
                ($"samples/folder/{name}", text),
                ($"samples/pattern/{name}", text),
                ($"samples/embedded/{name}", text),
                ($"samples/other/{name}", text),
                ("samples/folder/kept.none", "kept\n"),
                ("samples/pattern/other.none", "other\n"),
                ("reading/Reading.csproj", $"""
                    <Project Sdk="Microsoft.NET.Sdk">
                      <ItemGroup>
                        <EmbeddedResource Include="../samples/embedded/{name}" LogicalName="the-sample" />
                      </ItemGroup>
                    </Project>
                    """),
                ("reading/Root.cs", """
                    using System.IO;

                    public static class Root
                    {
                        public static string Read(string path) => File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(), path));
                    }
                    """),
                (Tests, $$"""
                    using System.IO;

                    public class ReadTests
                    {
                        [Fact] public void ByPath() { File.ReadAllText(Path.Combine("samples", "path", "{{name}}")); }
                        [Fact] public void ByHelper() { Root.Read("samples/helper/{{name}}"); }
                        [Fact] public void ByFolder() { Directory.GetFiles(Path.Combine("samples", "folder")); }
                        [Fact] public void ByPattern() { Directory.GetFiles("samples/pattern", "*{{name[name.LastIndexOf('.')..]}}"); }
                        [Fact] public void Embedded() { typeof(ReadTests).Assembly.GetManifestResourceStream("the-sample"); }
                        [Fact] public void Nothing() { }
                    }
                    """),
            ],
            [
                new(AffectedBy.Path, $"samples/path/{name}", $"{Tests} ByPath"),
                new(AffectedBy.Helper, $"samples/helper/{name}", $"{Tests} ByHelper"),
                new(AffectedBy.Folder, $"samples/folder/{name}", $"{Tests} ByFolder"),
                new(AffectedBy.Pattern, $"samples/pattern/{name}", $"{Tests} ByPattern"),
                new(AffectedBy.Pattern, "samples/pattern/other.none", null),
                new(AffectedBy.Embedded, $"samples/embedded/{name}", $"{Tests} Embedded"),
                new(AffectedBy.Path, $"samples/other/{name}", null),
            ]);
    }

    /// <summary>
    /// What a kind of file says leads from a file to the one test that meets it, and where it says nothing of one, to none.
    /// </summary>
    /// <param name="language">The implementation that reads the kind.</param>
    [Theory]
    [MemberData(nameof(Languages))]
    public void WhatEachKindSays_LeadsFromAFileToItsTest_AndToNoOther(string language) => Selects(Fixture(language).Files, Fixture(language).Changes);

    private static AffectedFixture Fixture(string language) => Assert.Single(AffectedFixture.All, fixture => fixture.Language == language);

    /// <summary>
    /// Holds each of <paramref name="changes"/> to the test it selects - the one bound to it (<see cref="AffectedChange.Bound"/>) -
    /// and to no doubt but of a C# file no project took in, where its file's text is changed, where the file is added, and where it is taken out; and what
    /// names a file by a text to being shown as its reader.
    /// </summary>
    private static void Selects(IReadOnlyList<(string Path, string Text)> files, IReadOnlyList<AffectedChange> changes)
    {
        var tree = AffectedTree.Of([.. files]);
        var expected = new List<string>();
        var told = new List<string>();

        foreach (var change in changes)
        {
            var text = tree.TextOf(change.Path);
            var without = tree.Without(change.Path);
            var file = new GraphAffecting(change.Path);

            if (change is { Bound: false, By: not AffectedBy.Link })
            {
                expected.Add($"{change.By}: {change.Path} read: {change.Test is not null}");
                told.Add($"{change.By}: {change.Path} read: {tree.Queries.Steps(CodeGraphIds.FileId(change.Path), GraphRelations.Edges(GraphRelations.Readers)).Any()}");
            }

            foreach (var (made, affected) in new[]
            {
                ("changed", tree.With((change.Path, text + "\n")).AffectedSince(tree, file)),
                ("added", without.With((change.Path, text)).AffectedSince(without, file)),
                ("taken out", without.AffectedSince(tree, file)),
            })
            {
                // A C# file taken out that no project took in, nor embeds, is said: a value no project file tells may have named it.
                var said = made == "taken out" && change.By != AffectedBy.Embedded && change.Path.StartsWith("samples/", StringComparison.Ordinal) && change.Path.EndsWith(".cs", StringComparison.Ordinal)
                    ? $", {GraphAffectedDoubts.Unheld} {change.Path}: {CSharpExtractor.TakenInByNone}" : string.Empty;
                expected.Add($"{change.By}: {change.Path} {made}: {(change.Bound ? change.Test : null) ?? "reaches no test"}{said}");
                told.Add($"{change.By}: {change.Path} {made}: {Told(affected)}");
            }
        }

        Assert.Equal(expected, told);
    }

    /// <summary>Each test <paramref name="affected"/> says is reached, as a change names it, and each doubt after them; where the one change reaches none, that.</summary>
    private static string Told(CodebaseAffected affected)
        => string.Join(", ", affected.Tests.Select(test => $"{test.Path} {test.Listed.Name ?? "(file)"}").Order(StringComparer.Ordinal)
            .Concat(affected.Untested.Select(_ => "reaches no test"))
            .Concat(affected.Doubts.Select(doubt => $"{doubt.Kind} {doubt.Id ?? doubt.Path}: {doubt.Why}")));
}
