using DssHarness.Core.Git;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Anchors;

/// <summary>Finds the registry files a command works on.</summary>
public interface IAnchorRegistryLocator
{
    /// <summary>Locates both registries for the tree <paramref name="context"/> describes.</summary>
    Task<AnchorRegistries> LocateAsync(HarnessContext context, CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="IAnchorRegistryLocator"/>
/// <remarks>
/// A registry git tracks is part of the branch, so it is read and changed in the tree the command
/// runs in: a change made in a worktree travels with that worktree's branch. A registry git ignores
/// belongs to no branch and a worktree has no copy of it, so it is found where ignored harness state
/// always lives, in the main checkout.
/// </remarks>
public sealed class AnchorRegistryLocator(IGitClient gitClient) : IAnchorRegistryLocator
{
    private readonly IGitClient _gitClient = gitClient;

    public async Task<AnchorRegistries> LocateAsync(HarnessContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        var settings = context.Config.Anchors;

        var pending = await LocateAsync(context.Layout, AnchorRegistryKind.Pending, settings.PendingAnchorsPath, cancellationToken)
            .ConfigureAwait(false);
        var done = await LocateAsync(context.Layout, AnchorRegistryKind.Done, settings.DoneAnchorsPath, cancellationToken)
            .ConfigureAwait(false);

        return new AnchorRegistries(pending, done);
    }

    private async Task<AnchorRegistry> LocateAsync(
        HarnessLayout layout,
        AnchorRegistryKind kind,
        string configuredPath,
        CancellationToken cancellationToken)
    {
        // Read as the configuration reads every path it writes (PathPatterns.Normalize), its misspellings refused at load.
        var relative = PathPatterns.Normalize(configuredPath);

        var ignored = await _gitClient
            .IsIgnoredAsync(layout.RepositoryRoot, relative, cancellationToken)
            .ConfigureAwait(false);

        var root = ignored ? layout.MainCheckoutRoot : layout.RepositoryRoot;

        return new AnchorRegistry(kind, relative, Path.GetFullPath(Path.Combine(root, relative)), ignored);
    }
}
