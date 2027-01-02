namespace DssHarness.Core.Testing.Shards;

/// <summary>One test of a <see cref="TestUnit"/>, as its runner listed it.</summary>
/// <param name="Name">
/// The test as its runner's results name it. Several listed tests may share one - a theory's rows, where the runner lists
/// each, or one test two assemblies hold - and its results then say it as often.
/// </param>
/// <param name="Given">What the runner is given to run it: what only the strategy that listed it reads.</param>
public sealed record ListedTest(string Name, string Given)
{
    /// <summary>
    /// Whether the listing says that the runner, given it, runs nothing of it: it is disabled or skipped, or is run only
    /// where that is asked for and the command does not. Never where the listing cannot say.
    /// </summary>
    public bool Off { get; init; }

    /// <summary>
    /// What the runner is given to run it, with every other test of its name, and no more of its unit
    /// (<see cref="TestUnit.Part"/>); <see langword="null"/> where it is given no less than the unit.
    /// </summary>
    public string? Alone { get; init; }
}

/// <summary>The fixtures of its runner's own that a unit sets up, needs and cleans up, by their names, and what a way names the unit by.</summary>
/// <param name="Id">The unit's step of a way.</param>
/// <param name="Said">How that step reads.</param>
/// <param name="SetsUp">Those it sets up.</param>
/// <param name="Needs">Those it needs set up.</param>
/// <param name="CleansUp">Those it cleans up.</param>
public sealed record UnitFixtures(string Id, string Said, IReadOnlyList<string> SetsUp, IReadOnlyList<string> Needs, IReadOnlyList<string> CleansUp);

/// <summary>
/// What a leg's tests are dealt by, and the least of them that is ever chosen: a test for ctest, GoogleTest and Catch2, a
/// test class for the .NET runners and PHPUnit, whatever its list names one for an invocation that has a form of its own,
/// a source file for the others. Listed by its runner's strategy (<see cref="ITestShardStrategy.ListAsync"/>), which alone
/// knows how the runner is given it.
/// </summary>
/// <param name="Name">The unit, as a line names it: one of a name in a leg's listing.</param>
/// <param name="Tests">The tests it holds, each as its runner listed it; none where the runner lists no more than the unit.</param>
public sealed record TestUnit(string Name, IReadOnlyList<ListedTest> Tests)
{
    /// <summary>
    /// What it shares with the units it must run in one process with - one fixture's tests, a test and what it depends on -
    /// which are dealt as one; <see langword="null"/> where it may run apart from every other.
    /// </summary>
    public string? Together { get; init; }

    /// <summary>The fixtures it sets up, needs and cleans up, where its runner has such and it has any: by them one chosen brings what runs of it (<see cref="Affected.AffectedTests.Units"/>).</summary>
    public UnitFixtures? Fixtures { get; init; }

    /// <summary>
    /// The source file that holds its tests, by its path from where the leg's tests start, with <c>/</c> between;
    /// <see langword="null"/> where its runner's listing says none, or a test rather than a file is what it names. Several
    /// units may be of one file.
    /// </summary>
    public string? Source { get; init; }

    /// <summary>
    /// Every source file its tests are in, each once, as <see cref="Source"/> names one: the one file of a unit that is a file,
    /// and each file a unit of several files holds tests in - a class over two partials, an inherited test, whatever a
    /// <c>shard</c> form's list names (<see cref="ConfiguredShardStrategy"/>). Where none is given it is <see cref="Source"/>
    /// alone, and empty where the unit names none: a listing names one file at most, and a form's list names every one.
    /// </summary>
    public IReadOnlyList<string> Sources
    {
        get
        {
            if (_sources is { } given)
            {
                return given;
            }

            if (Source is not { } source)
            {
                return [];
            }

            return [source];
        }

        init => _sources = value;
    }

    private readonly IReadOnlyList<string>? _sources;

    /// <summary>
    /// What the runner is given to run it, where its tests are not listed: what only the strategy that listed it reads.
    /// </summary>
    public string? Given { get; init; }

    /// <summary>
    /// Whether it is a part of the unit its runner listed (<see cref="Of"/>): the runner is given each of its tests by what
    /// runs that alone (<see cref="ListedTest.Alone"/>), never by the unit.
    /// </summary>
    public bool Part { get; init; }

    /// <summary>It with no test but those of <paramref name="names"/>, each of which its runner can be given alone (<see cref="ListedTest.Alone"/>). A step for each test it lists (<see cref="Work.Step"/>).</summary>
    /// <param name="names">Names its tests are listed by.</param>
    public TestUnit Of(IReadOnlySet<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);

        return this with { Part = true, Tests = [.. Work.Each(Tests).Where(test => names.Contains(test.Name))] };
    }

    /// <summary>Whether nothing else of its leg's tests may run while it does, another shard's among them.</summary>
    public bool Alone { get; init; }

    /// <summary>The names its tests are reported by, each once; its own where the runner lists none of them.</summary>
    public IEnumerable<string> Names => Tests.Count == 0 ? [Name] : Tests.Select(test => test.Name).Distinct(StringComparer.Ordinal);

    /// <summary>
    /// Whether its listing says that its runner runs none of its tests: each is skipped or disabled, or runs only where that
    /// is asked for (<see cref="ListedTest.Off"/>). Never where its runner lists no more than the unit.
    /// </summary>
    public bool RunsNone => Tests.Count > 0 && Tests.All(test => test.Off);

    /// <summary>
    /// The names its tests are listed by that its runner runs no test of, as its listing says - every test of that name
    /// skipped or disabled, or run only where that is asked for (<see cref="ListedTest.Off"/>), so a name two tests share
    /// runs where either does - each once, in the listing's order. The one owner of which of its names run nothing: what
    /// <c>list_tests</c> says of the unit (<see cref="Affected.LegListedUnit.Of"/>) and what a call naming one is refused for
    /// (<see cref="Affected.AffectedTests.Asked"/>) are both read from it. A step for each test (<see cref="Work.Step"/>):
    /// linear in what it lists.
    /// </summary>
    public IReadOnlyList<string> NamesOff()
    {
        var runs = new Dictionary<string, bool>(StringComparer.Ordinal);
        var names = new List<string>();

        foreach (var test in Tests)
        {
            Work.Step();

            if (!runs.TryGetValue(test.Name, out var ran))
            {
                names.Add(test.Name);
            }

            runs[test.Name] = ran || !test.Off;
        }

        return [.. names.Where(name => !runs[name])];
    }
}
