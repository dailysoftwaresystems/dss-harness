using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// A strategy's test class, which knows how its runner was asked and what it answered, listing the project of the
/// strategy's fixture in <c>fixtures/affected</c> as the runner really did: what <c>AffectedStrategyTests</c> asks
/// which units hold each test the codebase graph finds there.
/// </summary>
internal interface IListsItsFixture
{
    /// <summary>What the strategy lists of the fixture's project, as its runner answered when it was measured.</summary>
    /// <param name="project">The project, whole: what a runner that lists files finds; one that was asked answers from its capture.</param>
    /// <param name="cancellationToken">Stops the listing.</param>
    Task<TestListing> ListedAsync(string project, CancellationToken cancellationToken);
}

/// <summary>What a test class that lists a fixture of <c>fixtures/affected</c> does with its project.</summary>
internal static class AffectedProjects
{
    /// <summary>Writes every file of <paramref name="project"/> below <paramref name="temp"/>, at its path there: for a runner that finds its tests' files.</summary>
    /// <param name="project">The fixture's project.</param>
    /// <param name="temp">Where the runner's tests start.</param>
    public static void CopyTo(string project, TempDirectory temp)
    {
        foreach (var file in Directory.EnumerateFiles(project, "*", SearchOption.AllDirectories))
        {
            temp.WriteFile(Path.GetRelativePath(project, file), File.ReadAllText(file));
        }
    }
}

/// <summary>A test class that lists the fixture of the strategy <typeparamref name="TStrategy"/> (<see cref="IListsItsFixture"/>).</summary>
/// <typeparam name="TStrategy">The strategy.</typeparam>
internal interface IListsItsFixture<TStrategy> : IListsItsFixture
    where TStrategy : ITestShardStrategy
{
}
