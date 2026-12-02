using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// The projects of the selection's fixtures (<see cref="AffectedStrategyTests"/>), each by its paths from the tree's root:
/// the projects of the runners started by no .NET (<see cref="ShardProjects"/>), and the two .NET test applications whose
/// listings are captured in <c>fixtures/shards</c>.
/// </summary>
internal static class AffectedProjects
{
    /// <summary>
    /// The tests of the first .NET application, T, as its captured listings name them (<c>vstest/names.txt</c>,
    /// <c>xunit-v3/list-4.0.2.json</c>, <c>testing-platform/T.json</c>): a class of no namespace and one named outside ASCII,
    /// a class of the same name in two namespaces, a theory, a nested class, a test two classes inherit from a generic base,
    /// a test named for display and a skipped one. What it was built from is not kept; these declare each name its
    /// listings print.
    /// </summary>
    public static IReadOnlyList<(string Path, string Text)> DotnetT { get; } =
    [
        ("T/Global.cs", """
            public class Global
            {
                [Fact] public void Here() { }
            }

            public class Réservé
            {
                [Fact] public void Ça() { }
            }

            """),
        ("T/Beta.cs", """
            namespace Beta.Alpha;

            public class Plain
            {
                [Fact] public void One() { }
                [Fact] public void Three() { }
            }

            """),
        ("T/Alpha.cs", """
            namespace Alpha;

            public partial class Plain
            {
                [Fact] public void One() { }
                [Fact] public void Two() { }
            }

            public class Plainer
            {
                [Fact] public void One() { }
            }

            public class Rows
            {
                [Theory]
                [InlineData("a|b & c", 1)]
                [InlineData("é 你好", 4)]
                public void Each(string text, int number) { }
            }

            public class Outer
            {
                [Fact] public void Shallow() { }

                public class Inner
                {
                    [Fact] public void Deep() { }
                }
            }

            public class Named
            {
                [Fact(DisplayName = "a name, with | pipes (and) more = signs")] public void Said() { }
                [Fact(Skip = "not now")] public void Skipped() { }
            }

            """),
        ("T/Bases.cs", """
            namespace Alpha;

            public abstract class Based<T>
            {
                [Fact] public void Inherited() { }
            }

            public class OfInt : Based<int>
            {
                [Fact] public void Own() { }
            }

            public class OfText : Based<string>
            {
            }

            """),
    ];

    /// <summary>The tests of the second .NET application, U (<c>vstest/names.txt</c>' last two, <c>testing-platform/U.json</c>): a class of its own, and one T has as well.</summary>
    public static IReadOnlyList<(string Path, string Text)> DotnetU { get; } =
    [
        ("U/Plain.cs", """
            namespace Alpha;

            public partial class Plain
            {
                [Fact] public void Four() { }
            }

            """),
        ("U/Gamma.cs", """
            namespace Gamma;

            public class Only
            {
                [Fact] public void InU() { }
            }

            """),
    ];

    /// <summary>The files of <paramref name="project"/>, as its runners are given them.</summary>
    /// <param name="project">A project of tests of a runner started by no .NET.</param>
    public static IReadOnlyList<(string Path, string Text)> Of(ShardProject project) => [.. project.Files.Select(file => (file.Path, file.Text + "\n"))];
}

/// <summary>
/// A fixture whose listing is a capture of <c>fixtures/shards</c>, answered as a leg's shards ask it
/// (<see cref="ShardCaptures"/>); its project is the tree's own, so its tests start at the tree's root.
/// </summary>
/// <param name="folder">Its captures' directory.</param>
/// <param name="project">The project they are of.</param>
internal abstract class CapturedFixture(string folder, ShardProject project) : IListsItsFixture
{
    /// <inheritdoc/>
    public IReadOnlyList<(string Path, string Text)> Project { get; } = AffectedProjects.Of(project);

    /// <inheritdoc/>
    public async Task<TestListing> ListedAsync(CancellationToken cancellationToken)
    {
        using var captures = new ShardCaptures();

        return (await captures.ListedAsync(folder, cancellationToken)) with { StartsIn = string.Empty };
    }
}

/// <summary>
/// A fixture of a runner none of whose output is captured here yet: listed by the names its end-to-end test holds the
/// runner to (<see cref="ShardsEndToEndTests"/>), each a unit as <paramref name="unit"/> makes it.
/// </summary>
/// <param name="project">The project.</param>
/// <param name="unit">The unit of a name.</param>
internal abstract class NamedFixture(ShardProject project, Func<string, TestUnit> unit) : IListsItsFixture
{
    private readonly IReadOnlyList<TestUnit> _units = [.. project.Units.Select(unit)];

    /// <inheritdoc/>
    public IReadOnlyList<(string Path, string Text)> Project { get; } = AffectedProjects.Of(project);

    /// <inheritdoc/>
    public Task<TestListing> ListedAsync(CancellationToken cancellationToken) => Task.FromResult(new TestListing(_units) { StartsIn = string.Empty });
}

/// <summary>jest's (<see cref="JestShards"/>).</summary>
internal sealed class JestFixture() : CapturedFixture("jest", ShardProjects.Jest), IListsItsFixture<JestShards>;

/// <summary>vitest's (<see cref="VitestShards"/>).</summary>
internal sealed class VitestFixture() : CapturedFixture("vitest", ShardProjects.Vitest), IListsItsFixture<VitestShards>;

/// <summary>Playwright's (<see cref="PlaywrightShards"/>).</summary>
internal sealed class PlaywrightFixture() : CapturedFixture("playwright", ShardProjects.Playwright), IListsItsFixture<PlaywrightShards>;

/// <summary><c>dart test</c>'s (<see cref="DartShards"/>).</summary>
internal sealed class DartFixture() : CapturedFixture("dart", ShardProjects.Dart), IListsItsFixture<DartShards>;

/// <summary><c>flutter test</c>'s (<see cref="FlutterShards"/>).</summary>
internal sealed class FlutterFixture() : CapturedFixture("flutter", ShardProjects.Flutter), IListsItsFixture<FlutterShards>;

/// <summary>PHPUnit 13's, whose listing names each class's file (<see cref="PhpUnitShards"/>).</summary>
internal sealed class PhpUnitFixture() : CapturedFixture("phpunit", ShardProjects.PhpUnit), IListsItsFixture<PhpUnitShards>;

/// <summary>GoogleTest's (<see cref="GoogleTestShards"/>).</summary>
internal sealed class GoogleTestFixture() : NamedFixture(ShardProjects.GoogleTest, name => new TestUnit(name, [])), IListsItsFixture<GoogleTestShards>;

/// <summary>Catch2's (<see cref="Catch2Shards"/>).</summary>
internal sealed class Catch2Fixture() : NamedFixture(ShardProjects.Catch2, name => new TestUnit(name, [])), IListsItsFixture<Catch2Shards>;

/// <summary>
/// ctest's (<see cref="CtestShards"/>), which says no unit holds any test: listed by the very names GoogleTest prints of the
/// project's tests, each of its one file - the names a strategy that guessed would take.
/// </summary>
internal sealed class CtestFixture() : NamedFixture(ShardProjects.GoogleTest, name => new TestUnit(name, []) { Source = "units.cpp" }), IListsItsFixture<CtestShards>;

/// <summary>
/// A shard form's (<see cref="ConfiguredShardStrategy"/>), which says no unit holds any test: listed by the files of jest's
/// project, each named as its file - the units a strategy that guessed would take.
/// </summary>
internal sealed class FormFixture() : NamedFixture(ShardProjects.Jest, name => new TestUnit(name, []) { Source = name }), IListsItsFixture<ConfiguredShardStrategy>;

/// <summary>VSTest's: the classes of the names it listed of T and U (<c>vstest/names.txt</c>), made as it makes them (<see cref="VstestShards"/>).</summary>
internal sealed class VstestFixture : IListsItsFixture<VstestShards>
{
    /// <inheritdoc/>
    public IReadOnlyList<(string Path, string Text)> Project { get; } = [.. AffectedProjects.DotnetT, .. AffectedProjects.DotnetU];

    /// <inheritdoc/>
    public Task<TestListing> ListedAsync(CancellationToken cancellationToken)
    {
        var names = ShardFixtures.Text("vstest", "names.txt").Split('\n', StringSplitOptions.RemoveEmptyEntries);

        return Task.FromResult(new TestListing(DotnetClasses.Of(names.Select(name => (VstestShards.ClassOf(name), new ListedTest(name, name))))) { StartsIn = string.Empty });
    }
}

/// <summary>Microsoft.Testing.Platform's: the classes of what T and U listed as JSON (<c>testing-platform/T.json</c>, <c>U.json</c>), made as it makes them (<see cref="TestingPlatformShards"/>).</summary>
internal sealed class TestingPlatformFixture : IListsItsFixture<TestingPlatformShards>
{
    /// <inheritdoc/>
    public IReadOnlyList<(string Path, string Text)> Project { get; } = [.. AffectedProjects.DotnetT, .. AffectedProjects.DotnetU];

    /// <inheritdoc/>
    public Task<TestListing> ListedAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<ApplicationTest> tests =
        [
            .. new[] { "T", "U" }.SelectMany(application => TestApplications.ReadPlatform(ShardFixtures.Text("testing-platform", $"{application}.json"), $"{application}.dll").Listed!),
        ];

        return Task.FromResult(new TestListing(TestApplications.UnitsOf(tests, TestApplications.ById)) { StartsIn = string.Empty });
    }
}

/// <summary>xUnit v3's own executable's: the classes of what T listed as JSON (<c>xunit-v3/list-4.0.2.json</c>), made as it makes them (<see cref="XunitShards"/>).</summary>
internal sealed class XunitFixture : IListsItsFixture<XunitShards>
{
    /// <inheritdoc/>
    public IReadOnlyList<(string Path, string Text)> Project { get; } = AffectedProjects.DotnetT;

    /// <inheritdoc/>
    public Task<TestListing> ListedAsync(CancellationToken cancellationToken)
    {
        var (tests, _) = TestApplications.ReadXunit(ShardFixtures.Text("xunit-v3", "list-4.0.2.json"), "T.dll", explicitly: null);

        return Task.FromResult(new TestListing(TestApplications.UnitsOf(tests!, TestApplications.ById)) { StartsIn = string.Empty });
    }
}
