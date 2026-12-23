using System.Text.Json.Serialization;
using DssHarness.Core.Codebase;

namespace DssHarness.Core.Testing.Affected;

/// <summary>
/// One test the codebase graph says a change reaches, in the selection's own storable shape: the graph's
/// <see cref="GraphAffectedTest"/> with what a runner lists it by (<see cref="ExtractTest"/>) flattened, so it travels in a
/// record and to a machine that has no graph. Which unit of a runner's listing holds it is that runner's strategy's to
/// say (<see cref="Shards.ITestShardStrategy.Holding"/>); this record knows no runner.
/// </summary>
/// <param name="Id">The graph's id of the test.</param>
/// <param name="Qualified">Its qualified name: where the graph declares it, whatever type runs it.</param>
/// <param name="Path">The declaring file, from the tree's root, with <c>/</c> between.</param>
/// <param name="Start">The line its declaration begins on.</param>
/// <param name="End">The line its declaration ends on.</param>
/// <param name="Frameworks">The frameworks it may be of (<see cref="CodeTestFrameworks"/>); empty where nothing says any.</param>
public sealed record AffectedTest(string Id, string Qualified, string Path, int Start, int End, IReadOnlyList<string> Frameworks)
{
    /// <summary>
    /// The names a runner prints before its own, outermost first - a <see langword="null"/> item where code makes one;
    /// <see langword="null"/> where there are none. Stored with its null items as they are (<see cref="AffectedNamesConverter"/>):
    /// every other list of a record refuses one.
    /// </summary>
    [JsonConverter(typeof(AffectedNamesConverter))]
    public IReadOnlyList<string?>? Groups { get; init; }

    /// <summary>Its own name; <see langword="null"/> where code makes it.</summary>
    public string? Name { get; init; }

    /// <summary>The title a runner prints in the place of its name; <see langword="null"/> where its marks give none.</summary>
    public string? Title { get; init; }

    /// <summary>Whether a runner makes several cases of it.</summary>
    public bool Cases { get; init; }

    /// <summary>Whether only a test type runs it.</summary>
    public bool ByType { get; init; }

    /// <summary>The tags it carries; <see langword="null"/> where it carries none.</summary>
    public IReadOnlyList<string>? Tags { get; init; }

    /// <summary>The type that runs it, by the graph's id; <see langword="null"/> where no type declares it.</summary>
    public string? RunBy { get; init; }

    /// <summary>The running type's name after the names of the types around it, outermost first; none where no type declares it.</summary>
    public IReadOnlyList<string> Types { get; init; } = [];

    /// <summary>The namespace or other scope the outermost of <see cref="Types"/> is declared in; <see langword="null"/> where it is the repository's own.</summary>
    public string? Scope { get; init; }

    /// <summary>
    /// The files that run it: those that declare the running type; where no type declares it, those of the code that calls the
    /// function it is made in for its caller, else the test's own.
    /// </summary>
    public IReadOnlyList<string> Files { get; init; } = [];

    /// <summary>
    /// Whether each file that runs it is built only where what is not seen takes it in - only projects kept whole hold it, as
    /// what they import may say more of their code than their items do, which leave it out, or every project above it that
    /// builds its language leaves it out by its own items (<see cref="GraphAffectedTest.BuiltUntold"/>): a runner's listing
    /// says whether it is built, so one no unit holds is built by none, never a reason to run a leg whole.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool BuiltUntold { get; init; }

    /// <summary>
    /// <paramref name="test"/> in the selection's words: the one place a graph's test is flattened, so a strategy is asked of
    /// one shape whoever made it - the selection, a record read back, a machine that runs a leg for another.
    /// </summary>
    /// <param name="test">A test the graph says a change reaches.</param>
    public static AffectedTest Of(GraphAffectedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        return new AffectedTest(test.Id, test.Qualified, test.Path, test.Start, test.End, [.. test.Listed.Frameworks])
        {
            Groups = test.Listed.Groups is { } groups ? [.. groups] : null,
            Name = test.Listed.Name,
            Title = test.Listed.Title,
            Cases = test.Listed.Cases,
            ByType = test.Listed.ByType,
            Tags = test.Listed.Tags is { } tags ? [.. tags] : null,
            RunBy = test.RunBy,
            Types = [.. test.Types],
            Scope = test.Scope,
            Files = [.. test.Files],
            BuiltUntold = test.BuiltUntold,
        };
    }

    /// <summary>What is wrong with it, to follow its id; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Id) ? "a test names no id"
            : string.IsNullOrWhiteSpace(Path) ? $"the test '{Id}' names no file"
            : Start < 1 || End < Start ? $"the test '{Id}' spans no lines"
            : Frameworks.FirstOrDefault(framework => !CodeTestFrameworks.All.Contains(framework, StringComparer.Ordinal)) is { } unknown ? $"the test '{Id}' names '{unknown}', no framework this build reads"
            : Name is { Length: 0 } || Title is { Length: 0 } ? $"the test '{Id}' is listed by a name that is empty"
            : null;
}
