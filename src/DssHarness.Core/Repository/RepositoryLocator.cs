using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Repository;

/// <inheritdoc cref="IRepositoryLocator"/>
/// <remarks>
/// Inside an engine session, a tree located from its root is located once: the session keeps where it is
/// (<see cref="SessionTrees"/>), for nothing it holds can move while the engine holds the run - served while the tree
/// holds its <c>.git</c>.
/// </remarks>
/// <param name="gitClient">Asks git where the tree and its main checkout are.</param>
/// <param name="fileSystem">Looks for an agent's repository's own configuration, and for a kept tree's <c>.git</c>.</param>
/// <param name="pins">
/// What every live launch's work writes (<see cref="GitDirectoryPins.WorkWrites"/>): where it writes the tree, a <c>.git</c>
/// that is a link is refused, never followed, and elsewhere followed as git follows it; none known where null.
/// </param>
public sealed class RepositoryLocator(IGitClient gitClient, IFileSystem fileSystem, GitDirectoryPins? pins = null) : IRepositoryLocator
{
    private readonly IGitClient _gitClient = gitClient;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly GitDirectoryPins? _pins = pins;

    public async Task<HarnessLayout?> LocateAsync(
        string startDirectory,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startDirectory);

        var known = SessionTrees.OfSession();

        if (known?.Find(startDirectory, _fileSystem) is { } found)
        {
            return found;
        }

        // What its files hold is read before anything is asked of it: what is found is kept for as long as they hold it.
        var stamp = known is null ? null : SessionTrees.StampOf(startDirectory, _fileSystem);

        // An agent's tree the session told by its mark and its git directory, as a deletion does before it reads the tree's
        // configuration, is located by those: git would answer its questions the same.
        var layout = known?.AgentTreeOf(startDirectory, _fileSystem) ?? await LocatedAsync(startDirectory, cancellationToken).ConfigureAwait(false);

        if (layout is not null)
        {
            known?.Keep(startDirectory, layout, stamp);
        }

        return layout;
    }

    /// <summary>Where git places <paramref name="startDirectory"/>, asked of it now.</summary>
    private async Task<HarnessLayout?> LocatedAsync(string startDirectory, CancellationToken cancellationToken)
    {
        if (await _gitClient.GetRepositoryRootAndPrefixAsync(startDirectory, cancellationToken).ConfigureAwait(false) is not var (repositoryRoot, prefix))
        {
            return null;
        }

        await RefuseAWorkTreeElsewhereAsync(startDirectory, cancellationToken).ConfigureAwait(false);

        // Asking git for the main worktree is what makes worktree handling correct
        // without parsing the ".git" file ourselves. A worktree created on Windows
        // records a drive-lettered gitdir path that a POSIX git cannot follow, and
        // hand-rolled parsing of it is a defect this avoids entirely. Told the tree's top, git is
        // asked twice where the tree is a main checkout, as most are, and more only of the others.
        var told = await _gitClient
            .GetMainWorktreeAsync(startDirectory, repositoryRoot, cancellationToken)
            .ConfigureAwait(false);

        // There is deliberately no fallback to the tree itself. Inside a linked
        // worktree that guess is wrong, and every path derived from it moves with it:
        // worktrees would nest, and the run lock and ssh secrets would resolve inside
        // the worktree, where two runs of the same leg could no longer see each other.
        if (told is not var (main, listed))
        {
            throw GitFailure.Of(
                $"git found a repository at '{repositoryRoot}' but names no checkout as its main worktree - "
                + "as for a worktree of one whose git directory was made apart from it, which records none - "
                + "so the main checkout cannot be located. Run it from the main checkout, or record that "
                + "checkout as the git directory's core.worktree.");
        }

        if (main.IsBare)
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"'{repositoryRoot}' is a worktree of the bare repository '{main.Path}'. "
                + "DssHarness keeps its state in the main checkout, and a bare repository has none.");
        }

        // An agent's tree is a repository of its own, which git names its own main checkout: its mark names the main
        // checkout it was made from, taken as the tree's only where that checkout still lends it its objects. One whose
        // checkout does not is refused, never taken for a main checkout: every path derived from it would be the agent's.
        if (!PathContainment.AreSame(main.Path, repositoryRoot, PathCase.Compared))
        {
            return new HarnessLayout(repositoryRoot, main.Path);
        }

        // A mark an engine's session found lent - here, or where an agent's tree was told (AgentRepositories.IsAtAsync) - by
        // a main checkout the session located is the tree's still: what NotLentAsync asks, answered by the session.
        var known = SessionTrees.OfSession();

        if (known?.LentMarkOf(repositoryRoot, _fileSystem) is { } lent && known.IsMainCheckout(lent.MainCheckout, _fileSystem))
        {
            return new HarnessLayout(repositoryRoot, lent.MainCheckout);
        }

        var stamp = known is null ? null : SessionTrees.StampOf(repositoryRoot, _fileSystem);

        if (AgentRepositoryMark.Read(_fileSystem, repositoryRoot, WorkWrites) is { } mark)
        {
            // One whose deletion began has its git directory whole until its files are gone, and nothing done in it outlasts it.
            if (_gitClient.DeletionBegan(repositoryRoot, mark.MainCheckout, mark.Agent))
            {
                throw new HarnessException(
                    HarnessExit.Refused,
                    $"'{ReportText.Printable(repositoryRoot)}' is an agent's repository of '{ReportText.Printable(mark.MainCheckout)}' whose deletion has begun and is not finished, so nothing is run from here. "
                    + $"Where no command is at it, '{ToolPackage.Command} {Worktrees.WorktreeService.DeleteCommand} {mark.Agent}', from that checkout, finishes it.");
            }

            if (await mark.NotLentAsync(_gitClient, _fileSystem, repositoryRoot, WorkWrites, cancellationToken).ConfigureAwait(false) is { } why)
            {
                throw new HarnessException(
                    HarnessExit.Refused,
                    $"'{ReportText.Printable(repositoryRoot)}' is an agent's repository of '{ReportText.Printable(mark.MainCheckout)}', which {why}. "
                    + "DssHarness keeps its state in the main checkout, and so runs nothing from here; run it from a main checkout, "
                    + $"and delete '{ReportText.Printable(repositoryRoot)}' once nothing in it is needed.");
            }

            if (known is not null && stamp is not null)
            {
                known.KeepLentMark(repositoryRoot, mark, await AgentRepositoryMark.ObjectsOfAsync(_gitClient, _fileSystem, mark.MainCheckout, cancellationToken).ConfigureAwait(false), stamp);
            }

            return new HarnessLayout(repositoryRoot, mark.MainCheckout);
        }

        // A start below the top may stand where a worktree lost its .git: what git told of it and of the worktrees is kept for the one rule of that (WorktreeStart).
        return new HarnessLayout(repositoryRoot, main.Path)
        {
            Start = prefix.Length > 0 ? new HarnessLayout.StartBelow(prefix.Split('/', StringSplitOptions.RemoveEmptyEntries), listed) : null,
        };
    }

    /// <summary>
    /// Refuses a start in a checkout whose own configuration has git take another place for its work tree: every path of the run would be there, and what the command builds,
    /// cleans or writes too. Asked of the checkout itself, never of what git tells of it: a place above the checkout holds the start as the checkout does.
    /// </summary>
    /// <param name="startDirectory">Where the command was started.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    private async Task RefuseAWorkTreeElsewhereAsync(string startDirectory, CancellationToken cancellationToken)
    {
        for (var checkout = Path.GetFullPath(startDirectory); checkout is not null; checkout = Path.GetDirectoryName(checkout))
        {
            (string File, string Named)? elsewhere;

            try
            {
                if (await GitDirectoryOfAsync(checkout, cancellationToken).ConfigureAwait(false) is not { } git)
                {
                    continue;
                }

                elsewhere = GitOwnReach.WorkTreeElsewhere(_fileSystem, git, checkout);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                throw KnownCauses.OfADirectory(ex, why => $"which place git takes for the work tree of '{ReportText.Printable(checkout)}' could not be read: {why}");
            }

            if (elsewhere is var (file, named))
            {
                throw new HarnessException(
                    HarnessExit.Refused,
                    $"'{ReportText.Printable(checkout)}' is a checkout whose '{ReportText.Printable(file)}' names '{ReportText.Printable(named)}' as its work tree (core.worktree), "
                    + "so every command here would read, build and write there. Take that setting out, or run it from there.");
            }

            return;
        }
    }

    /// <summary>
    /// The git directory of <paramref name="checkout"/>, as git finds it from there: its <c>.git</c>, every link followed, or the one a <c>.git</c> file names; null where git looks
    /// on above, for there is none, or a directory with no HEAD, which is no repository to git.
    /// </summary>
    private async Task<string?> GitDirectoryOfAsync(string checkout, CancellationToken cancellationToken)
    {
        var git = Path.Combine(checkout, GitFile.Name);

        if (_fileSystem.KindOf(git) == PathKind.None)
        {
            return null;
        }

        if (await GitFile.NamedAsync(_fileSystem, checkout, cancellationToken).ConfigureAwait(false) is { } named)
        {
            return _fileSystem.ResolveLinks(named);
        }

        return _fileSystem.StandsAtNameOrUnlooked(Path.Combine(git, "HEAD")) ? _fileSystem.ResolveLinks(git) : null;
    }

    /// <summary>Whether any live launch's work may write <paramref name="place"/>, whole: none known where no pins are given.</summary>
    private bool WorkWrites(string place) => GitDirectoryPins.WorkWritesOf(_pins, place);
}
