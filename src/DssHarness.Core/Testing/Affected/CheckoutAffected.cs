using DssHarness.Core.Build;
using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Testing.Affected;

/// <summary>What a person asks by <c>test --affected [ref]</c>: the tests what a checkout changed affects.</summary>
/// <param name="Reference">The commit or branch the change is measured against; <see langword="null"/> for the repository's default branch.</param>
public sealed record AffectedSince(string? Reference)
{
    /// <summary>The option a person types.</summary>
    public const string Option = "--affected";
}

/// <summary>The ask of what a checkout changed, and what it was measured against.</summary>
/// <param name="Ask">The ask, as each leg takes it.</param>
/// <param name="Reference">The commit or branch the change was measured against, as it was given or found.</param>
/// <param name="Commit">The commit the change began from.</param>
/// <param name="Files">How many files the checkout holds otherwise than that commit.</param>
public sealed record CheckoutAsk(AffectedAsk Ask, string Reference, string Commit, int Files);

/// <summary>Asks what a checkout's own changes affect, with no run (<see cref="CheckoutAffected"/>).</summary>
public interface ICheckoutAffected
{
    /// <summary>What the checkout at <paramref name="tree"/> holds otherwise than where its change began, as each leg's ask.</summary>
    /// <param name="tree">The checkout: the main one, or a linked worktree.</param>
    /// <param name="since">What the change is measured against.</param>
    /// <param name="programs">
    /// Whether a leg the ask is made for starts programs (<see cref="AffectedRunners.StartPrograms"/>), as the configuration that
    /// selected the legs says it: a worktree's own may say otherwise, and selected none of them.
    /// </param>
    /// <param name="cancellationToken">Stops git, the sync and the reads.</param>
    /// <exception cref="HarnessException">
    /// No branch is here to measure against, or HEAD names no commit (<see cref="HarnessExit.Refused"/>); the reference names
    /// no commit or shares no history with HEAD (<see cref="HarnessExit.CommandFailed"/>); or the tree or its graph could not
    /// be read, by its cause.
    /// </exception>
    Task<CheckoutAsk> AskAsync(string tree, AffectedSince since, bool programs, CancellationToken cancellationToken = default);
}

/// <summary>
/// The giver of a person's ask: every path the checkout holds otherwise than the commit its change began from
/// (<see cref="GitChangeBase.ChangeBeganAtAsync"/>) - committed or not, each untracked file git does not ignore among them
/// (<see cref="GitDiffering"/>) - each by its two sides, the commit's blob and the file as it stands, asked of the
/// checkout's own graph (<see cref="CheckoutGraph"/>) as any change given by its sides is (<see cref="SidesAffected"/>).
/// It chooses nothing: which units of a leg hold the tests is each leg's to say, after its own build, as for a work item's.
/// </summary>
/// <param name="contexts">Finds the checkout's root and its configuration.</param>
/// <param name="graphs">The one graph service every graph is read and written by.</param>
/// <param name="git">Says what the checkout changed.</param>
/// <param name="fileSystem">Reads each changed file as it stands.</param>
/// <param name="permissions">How a copy of one is kept while it is read.</param>
/// <param name="platform">How the checkout compares names.</param>
/// <param name="output">Says that a copy could not be removed.</param>
public sealed class CheckoutAffected(
    IHarnessContextLoader contexts,
    ICodebaseGraphService graphs,
    IGitClient git,
    IFileSystem fileSystem,
    IFilePermissions permissions,
    IHostPlatform platform,
    IHarnessOutput output) : ICheckoutAffected
{
    /// <summary>What stands for a work item in the ask: no item's instance, which none is spelt as.</summary>
    public const string Item = "the checkout";

    /// <summary>Why a submodule, or a repository inside the checkout, has no sides.</summary>
    private const string OwnRepository = "it is a repository of its own, whose files are none of this one's";

    /// <inheritdoc/>
    public async Task<CheckoutAsk> AskAsync(string tree, AffectedSince since, bool programs, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentNullException.ThrowIfNull(since);

        var context = await contexts.LoadAsync(tree, cancellationToken).ConfigureAwait(false);
        var root = context.Layout.RepositoryRoot;
        var reference = since.Reference ?? await git.RequireDefaultBranchAsync(root, $"name the commit to compare with: {AffectedSince.Option} <ref>", cancellationToken).ConfigureAwait(false);
        var began = await git.ChangeBeganAtAsync(root, reference, cancellationToken).ConfigureAwait(false);
        var names = await GitDiffering.NamesAsync(git, root, began.Commit, cancellationToken).ConfigureAwait(false);
        var name = $"what changed since '{reference}'";

        // Nothing changed reaches nothing: no graph is made to say so.
        if (names.Count == 0)
        {
            return new CheckoutAsk(new AffectedAsk(Item, name, [], AffectedAnswer.None), reference, began.Commit, 0);
        }

        // A file another program may write while it is read is read from a copy of what it was weighed to hold.
        using var scratch = new ScratchDirectory(fileSystem, "changes", why => output.Warn(TestService.CommandName, why));
        var copies = new KeptContents(fileSystem, permissions, digest => Path.Combine(scratch.Path, digest));
        var (sides, untold) = await SidesAsync(root, began.Commit, names, copies, scratch.Path, cancellationToken).ConfigureAwait(false);

        using var checkout = new CheckoutGraph(graphs, git, fileSystem, platform, context, $"{TestService.CommandName} {AffectedSince.Option}");
        var ask = await SidesAffected.AskAsync(graphs, checkout.Asked(), Item, name, sides, untold, programs, token => BeforeAsync(root, sides, untold, token), cancellationToken).ConfigureAwait(false);

        return new CheckoutAsk(ask, reference, began.Commit, names.Count);
    }

    /// <summary>
    /// Both sides of each of <paramref name="names"/>: what <paramref name="commit"/> holds there, and what the checkout holds
    /// now - a link its target, as git stores one - and whether what can be run changed. A name no path spells, and a directory - a submodule, or a repository of
    /// its own - have none, each said with why.
    /// </summary>
    private async Task<(IReadOnlyList<CodeFileSides> Sides, IReadOnlyList<FlowOwnDoubt> Untold)> SidesAsync(
        string root,
        string commit,
        IReadOnlyList<GitName> names,
        KeptContents copies,
        string kept,
        CancellationToken cancellationToken)
    {
        var untold = new List<FlowOwnDoubt>(names.Where(name => !name.IsUtf8).Select(name => new FlowOwnDoubt(name.Quoted, "its name is not UTF-8, so it is not read")));

        // git names a repository of its own it does not follow by its directory, a separator at its end.
        IReadOnlyList<string> paths = [.. names.Where(name => name.IsUtf8 && !name.Text.EndsWith('/')).Select(name => name.Text)];
        untold.AddRange(names.Where(name => name.IsUtf8 && name.Text.EndsWith('/')).Select(name => new FlowOwnDoubt(name.Text.TrimEnd('/'), OwnRepository)));

        if (paths.Count == 0)
        {
            return ([], untold);
        }

        // Whether a file can be run is git's word of it, now as before: what the work tree holds where that is not what is
        // committed, and else what HEAD does.
        var held = await git.ListEntriesAtAsync(root, commit, paths, cancellationToken).ConfigureAwait(false);
        var tip = await git.ResolveCommitAsync(root, "HEAD", cancellationToken).ConfigureAwait(false) ?? commit;
        var head = await git.ListEntriesAtAsync(root, tip, paths, cancellationToken).ConfigureAwait(false);
        var modes = (await git.ListWorkingFilesAsync(root, cancellationToken).ConfigureAwait(false))
            .Where(file => file.Name.IsUtf8)
            .GroupBy(file => file.Name.Text, StringComparer.Ordinal)
            .ToDictionary(files => files.Key, files => files.First().Mode, StringComparer.Ordinal);
        var sides = new List<CodeFileSides>(paths.Count);

        foreach (var path in paths)
        {
            var before = held.GetValueOrDefault(path);
            var blob = before is { IsBlob: true } ? before.ObjectId : null;
            var file = OwnContents.In(root, path);
            var kind = fileSystem.KindOf(file);

            // What the tree holds beneath a directory that took a file's place is listed by its own names.
            if (before is { IsSubmodule: true } || (kind == PathKind.Directory && blob is null))
            {
                // Every name here is one git tracks: what the projects around a submodule compile of it moved with it.
                untold.Add(new FlowOwnDoubt(path, OwnRepository) { Below = true });
                continue;
            }

            sides.Add(new CodeFileSides(
                path,
                blob is not null ? new CodeFileSide.Blob(blob) : CodeFileSide.Nothing,
                kind switch
                {
                    PathKind.File => await StandingAsync(root, file, copies, kept, cancellationToken).ConfigureAwait(false),
                    PathKind.Link => LinkOf(file, copies, kept),
                    _ => CodeFileSide.Nothing,
                })
            {
                WasLink = before is { IsLink: true },
                Runs = blob is not null && kind == PathKind.File
                    && (modes.TryGetValue(path, out var mode) ? mode : head.GetValueOrDefault(path)?.Mode) is { } now
                    && now == GitEntry.ExecutableMode != before!.IsExecutable,
            });
        }

        return (sides, untold);
    }

    /// <summary>What each file of <paramref name="sides"/> was, as the commit holds it, and why that is not known of each of <paramref name="untold"/>.</summary>
    private async Task<IReadOnlyList<FileBefore>> BeforeAsync(string root, IReadOnlyList<CodeFileSides> sides, IReadOnlyList<FlowOwnDoubt> untold, CancellationToken cancellationToken)
    {
        IReadOnlyList<(string Path, string Id)> blobs = [.. sides.Select(file => (file.Path, Id: (file.Before as CodeFileSide.Blob)?.Id)).Where(file => file.Id is not null).Select(file => (file.Path, file.Id!))];
        var held = await git.ReadBlobsAsync(root, [.. blobs.Select(blob => blob.Id)], cancellationToken).ConfigureAwait(false);

        return
        [
            .. blobs.Zip(held, (blob, bytes) => bytes is null ? new FileBefore(blob.Path, true, null, "git holds none of it here") : FileBefore.Of(blob.Path, bytes)),
            .. sides.Where(file => file.Before is not CodeFileSide.Blob).Select(file => new FileBefore(file.Path, false, null)),
            .. untold.Where(doubt => doubt.Path is not null).DistinctBy(doubt => doubt.Path, StringComparer.Ordinal).Select(doubt => new FileBefore(doubt.Path!, true, null, doubt.Why)),
        ];
    }

    /// <summary>The file at <paramref name="file"/> as it stands, by what it holds now; or why it cannot be read.</summary>
    private async Task<CodeFileSide> StandingAsync(string root, string file, KeptContents copies, string kept, CancellationToken cancellationToken)
    {
        string digest;

        try
        {
            digest = (await FileContentHash.OfAsync(fileSystem, file, cancellationToken).ConfigureAwait(false)).Content;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return new CodeFileSide.Unread($"it could not be read: {ex.Message.TrimEnd('.')}");
        }

        return new CodeFileSide.Copied(digest, async token => await copies.KeepAsync(digest, root, file, token).ConfigureAwait(false) is { } why
            ? (null, $"it could not be read as it was weighed: {why}")
            : (Path.Combine(kept, digest), null));
    }

    /// <summary>The symbolic link at <paramref name="file"/>, by the target it names; or why that cannot be read.</summary>
    private CodeFileSide LinkOf(string file, KeptContents copies, string kept)
    {
        byte[] target;

        try
        {
            if (fileSystem.SymbolicLinkTarget(file) is not { } named)
            {
                return new CodeFileSide.Unread("it is a link of a kind git does not hold");
            }

            target = WholeFiles.BytesOf(named);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return new CodeFileSide.Unread($"its link could not be read: {ex.Message.TrimEnd('.')}");
        }

        var digest = FileContentHash.Of(target);

        return new CodeFileSide.Copied(digest, async token => (await copies.KeepAsync(target, token).ConfigureAwait(false)).Why is { } why
            ? (null, $"its link could not be kept: {why}")
            : (Path.Combine(kept, digest), null));
    }
}
