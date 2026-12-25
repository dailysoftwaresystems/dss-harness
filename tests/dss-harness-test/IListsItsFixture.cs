using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// What a strategy's fixture of <c>fixtures/affected</c> is listed from: the project the codebase graph reads, and what the
/// strategy lists of it as its runner really answered - what <see cref="AffectedStrategyTests"/> asks which units hold each
/// test the graph finds there.
/// </summary>
internal interface IListsItsFixture
{
    /// <summary>Every file of the project, by its path from the tree's root, with <c>/</c> between, and its text.</summary>
    IReadOnlyList<(string Path, string Text)> Project { get; }

    /// <summary>What the strategy lists of <see cref="Project"/>, as its runner answered when it was measured.</summary>
    /// <param name="cancellationToken">Stops the listing.</param>
    Task<TestListing> ListedAsync(CancellationToken cancellationToken);
}

/// <summary>What lists the fixture of the strategy <typeparamref name="TStrategy"/> (<see cref="IListsItsFixture"/>): one for each strategy.</summary>
/// <typeparam name="TStrategy">The strategy.</typeparam>
internal interface IListsItsFixture<TStrategy> : IListsItsFixture
    where TStrategy : ITestShardStrategy
{
}
