using DssHarness.Core.Codebase;
using DssHarness.Core.Json;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// Which of a strategy's units hold each test the codebase graph finds (<see cref="ITestShardStrategy.Holding"/>), for every
/// strategy this build has, taken from <see cref="TestShardStrategies.All"/> and never by name: one with no fixture, or one
/// that leaves <c>Holding</c> to the interface, which answers none for every test, is red.
/// </summary>
/// <remarks>
/// A strategy's fixture is listed by the one class that names it (<see cref="IListsItsFixture{TStrategy}"/>): the project the
/// graph reads, as a sync reads it (<see cref="AffectedTree"/>), and what its runner really listed of it. Beside it,
/// <c>fixtures/affected/&lt;its type's name&gt;/holds.json</c> says of each unit the runner listed where it is declared - its
/// file, the line its test begins on where the unit is a test or a case of one, and the type that runs it where several do
/// - and why no test is held by it (<c>unheld</c>), where the strategy cannot tell it by what the graph says of its test or
/// the graph finds no test in it; or that the strategy holds its test by its file, whose units then all run (<c>byFile</c>:
/// code makes the test's name). A strategy that can tell no unit by any test says so and why (<c>none</c>), and is held to
/// answer none for every test of its project, so that one that starts to guess is red. So a printed name is held to the
/// runner, a declaration to the graph, and the strategy to both. Whether its units run programs nothing says which unit runs
/// (<see cref="ITestShardStrategy.RunsPrograms"/>) is its fixture's word too (<c>runsPrograms</c>, false where it says none).
/// </remarks>
public sealed class AffectedStrategyTests
{
    /// <summary>Every strategy of this build, by its type's name.</summary>
    public static TheoryData<string> Strategies() => new(TestShardStrategies.All.Select(strategy => strategy.GetType().Name));

    /// <summary>
    /// For each test the graph finds in a strategy's fixture, the strategy names exactly the units declared where the test
    /// is - in its file, at a line it spans where a unit says one, run by the type a unit names where one does - and none
    /// where the fixture says it cannot tell them; every unit the runner listed is declared, at least one is told, and each
    /// one told is where a test the graph finds is. A test it holds is of a framework it names, so that one like it no unit
    /// holds is never passed over as another leg's; every framework it names is one the graph reads; and it says its units run
    /// programs exactly where its fixture does.
    /// </summary>
    /// <param name="name">The strategy's type's name.</param>
    [Theory]
    [MemberData(nameof(Strategies))]
    public async Task EachStrategy_SaysWhichOfItsUnitsHoldEachTestTheGraphFinds(string name)
    {
        var strategy = TestShardStrategies.All.Single(one => one.GetType().Name == name);
        var holds = Path.Combine(Prose.RepositoryRoot(), "tests", "dss-harness-test", "fixtures", "affected", name, "holds.json");
        var listers = typeof(AffectedStrategyTests).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && type.GetInterfaces().Contains(typeof(IListsItsFixture<>).MakeGenericType(strategy.GetType())))
            .ToList();

        if (!File.Exists(holds) || listers.Count != 1)
        {
            Assert.Fail(
                $"{strategy.Runner} ({name}) has no fixture of which of its units hold a test the graph finds: fixtures/affected/{name}/holds.json "
                + $"must say, and one class must list its project as the runner did (IListsItsFixture<{name}>; {listers.Count} do).");
        }

        Assert.True(
            Declares(strategy),
            $"{strategy.Runner} ({name}) leaves Holding to the interface, which answers none for every test: it says itself which units hold a test, or that none can be told, and why.");
        Assert.Empty(strategy.Frameworks.Except(CodeTestFrameworks.All, StringComparer.Ordinal));

        var fixture = Fixture.Read(holds);

        Assert.True(
            strategy.RunsPrograms == fixture.RunsPrograms,
            $"{strategy.Runner} ({name}) says its units {(strategy.RunsPrograms ? "run" : "do not run")} programs, and its fixture that they {(fixture.RunsPrograms ? "do" : "do not")}.");
        var lister = (IListsItsFixture)Activator.CreateInstance(listers[0])!;
        IReadOnlyList<(string Path, string Text)> project;
        TestListing listing;

        try
        {
            project = lister.Project;

            // Its tests start at the project's root, which is the tree's, as a leg's listing says where they start in its tree.
            listing = (await lister.ListedAsync(TestContext.Current.CancellationToken)) with { StartsIn = string.Empty };
        }
        finally
        {
            (lister as IDisposable)?.Dispose();
        }

        var tree = AffectedTree.Of([.. project]);
        var tests = tree.Affected([.. project.Select(file => new GraphAffecting(file.Path))]).Tests;

        Assert.NotEmpty(tests);

        if (fixture.None is not null)
        {
            Assert.Empty(fixture.Units);
            Assert.All(tests, test => Assert.Empty(strategy.Holding(listing, AffectedTest.Of(test))));
            return;
        }

        Assert.Equal(
            fixture.Units.Select(unit => unit.Unit).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal),
            listing.Units.Select(unit => unit.Name).Order(StringComparer.Ordinal));
        Assert.Contains(fixture.Units, unit => unit.Unheld is null);

        var wrong = new List<string>();

        foreach (var test in tests)
        {
            var flattened = AffectedTest.Of(test);
            var held = strategy.Holding(listing, flattened).Select(unit => unit.Name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            var want = Expected(fixture.Units, test).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            var said = $"{test.Path}:{test.Start} {test.Listed.Name ?? "(a name code makes)"}{(test.Types.Count > 0 ? $" run by {test.Types[^1]}" : string.Empty)}";

            if (!held.SequenceEqual(want, StringComparer.Ordinal))
            {
                wrong.Add($"{said}: held by [{string.Join(", ", held)}], where the fixture says [{string.Join(", ", want)}]");
            }

            if (held.Count > 0 && AffectedTests.IsElsewhere(strategy, flattened))
            {
                wrong.Add($"{said}: held, and of [{string.Join(", ", flattened.Frameworks)}], none of which {strategy.Runner} names");
            }
        }

        // A unit the strategy can tell is held by a test the graph finds where it is declared: one the graph finds none at
        // would hold no test of any change, and nothing would show it.
        wrong.AddRange(fixture.Units.Where(unit => unit.Unheld is null && !tests.Any(unit.At)).Select(unit => $"{unit.Unit}: the graph finds no test where it is declared, {unit.File}:{unit.Line}"));

        Assert.Empty(wrong);
    }

    /// <summary>
    /// A strategy whose fixture is listed from its runner's real output is red, never skipped, where nothing of it is
    /// captured: the registry test passes over no strategy.
    /// </summary>
    [Fact]
    public void AFixtureWhoseCaptureIsMissing_IsRed_NeverSkipped()
    {
        var missing = Record.Exception(() => ShardCaptures.Captured("jest", new JestShards(), _ => false));

        Assert.Equal("jest's fixture is listed from its runner's real output, and none is in fixtures/shards/jest.", Assert.IsType<Xunit.Sdk.FailException>(missing).Message);
        Assert.Null(Record.Exception(() => ShardCaptures.Captured("jest", new JestShards(), _ => true)));
    }

    /// <summary>Whether <paramref name="strategy"/> says itself which units hold a test, rather than leaving it to the interface.</summary>
    private static bool Declares(ITestShardStrategy strategy)
    {
        var map = strategy.GetType().GetInterfaceMap(typeof(ITestShardStrategy));
        var holding = typeof(ITestShardStrategy).GetMethod(nameof(ITestShardStrategy.Holding))!;

        return map.TargetMethods[Array.IndexOf(map.InterfaceMethods, holding)].DeclaringType != typeof(ITestShardStrategy);
    }

    /// <summary>
    /// The units a fixture says hold <paramref name="test"/>: those declared where it is; every unit of its file where one
    /// there is held by its file, for code makes its name; none where each there is unheld. A test no type runs that a helper
    /// of another file makes runs in the files that call the helper (<see cref="GraphAffectedTest.Files"/>): every unit that
    /// is one of those files holds it.
    /// </summary>
    private static IEnumerable<string> Expected(IReadOnlyList<Declaration> declared, GraphAffectedTest test)
    {
        if (test.RunBy is null && test.Files.Any(file => file != test.Path))
        {
            return declared.Where(unit => test.Files.Contains(unit.File, StringComparer.Ordinal) && unit.Line is null && unit.Unheld is null).Select(unit => unit.Unit);
        }

        var there = declared.Where(unit => unit.At(test)).ToList();

        if (there.Any(unit => unit.ByFile))
        {
            return declared.Where(unit => unit.File == test.Path && unit.Unheld is null).Select(unit => unit.Unit);
        }

        return there.Where(unit => unit.Unheld is null).Select(unit => unit.Unit);
    }

    /// <summary>A fixture's <c>holds.json</c>.</summary>
    /// <param name="None">Why the strategy can tell no unit by any test; <see langword="null"/> where it tells them.</param>
    /// <param name="Units">Each unit the runner listed, where it is declared, in its order.</param>
    /// <param name="RunsPrograms">Whether its units run programs nothing says which unit runs.</param>
    private sealed record Fixture(string? None, IReadOnlyList<Declaration> Units, bool RunsPrograms)
    {
        /// <summary>The fixture at <paramref name="holds"/>.</summary>
        public static Fixture Read(string holds)
        {
            using var document = JsonDepth.ParseDocument(File.ReadAllText(holds));
            var root = document.RootElement;

            return new Fixture(
                root.TryGetProperty("none", out var none) ? none.GetString() : null,
                [.. root.GetProperty("units").EnumerateArray().Select(unit => new Declaration(
                    unit.GetProperty("unit").GetString()!,
                    unit.GetProperty("file").GetString()!,
                    unit.TryGetProperty("line", out var line) ? line.GetInt32() : null,
                    unit.TryGetProperty("type", out var type) ? type.GetString() : null,
                    unit.TryGetProperty("unheld", out var unheld) ? unheld.GetString() : null,
                    unit.TryGetProperty("byFile", out var byFile) && byFile.GetBoolean()))],
                root.TryGetProperty("runsPrograms", out var runs) && runs.GetBoolean());
        }
    }

    /// <summary>A unit a runner listed, where it is declared.</summary>
    /// <param name="Unit">Its name, as the listing gives it.</param>
    /// <param name="File">The file it is declared in, from the project's root, with <c>/</c> between.</param>
    /// <param name="Line">The line its test begins on; <see langword="null"/> where the unit is the file, or a class of it.</param>
    /// <param name="Type">The name of the type that runs it, where several run the tests of its file; <see langword="null"/> where it says none.</param>
    /// <param name="Unheld">
    /// Why no test the graph finds is held by it: the strategy cannot tell it by what the graph says of its test, which is a
    /// doubt, or the graph finds no test in it; <see langword="null"/> where its tests are held by it.
    /// </param>
    /// <param name="ByFile">Whether code makes its test's name, so that the strategy holds the test by every unit of its file: more run, never fewer.</param>
    private sealed record Declaration(string Unit, string File, int? Line, string? Type, string? Unheld, bool ByFile)
    {
        /// <summary>Whether it is where <paramref name="test"/> is: in its file, at a line it spans, and run by its type, where it says them.</summary>
        public bool At(GraphAffectedTest test)
            => test.Path == File
                && (Line is not { } line || (test.Start <= line && line <= test.End))
                && (Type is null || (test.Types.Count > 0 && test.Types[^1] == Type));
    }
}
