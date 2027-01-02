using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <summary>
/// Lists the files of each repository nested in a tree (<see cref="NestedRepository"/>) by its own index and its own ignore
/// rules, and what that index lists. The git of the tree is handed copies of the files of its git directory that say those,
/// which the tool reads as it reads any file - never through a link, and never waiting on what is no regular file - and keeps
/// where nothing isolated writes, so git opens nothing that whoever made the repository named.
/// </summary>
/// <remarks>
/// <para>
/// Where the tool has no index to hand over, or git cannot read the one it is handed, the files are listed as of no index:
/// where none is there, or a link or a hidden place is in its place, so nobody learns from what is listed whether that leads
/// to something; where it names objects otherwise than the tree's, which git would not tell; and where it is damaged, or
/// split in two, as git is handed no more of it. While the work is isolated (<see cref="PhaseIsolation"/>), the index
/// opened is held to what is hidden by the name the system gives it as opened; where the system will not say whether it
/// is hidden, it is none as well, and that is said through <c>warn</c>, naming why. With no isolation held nothing is
/// hidden, and that name is not asked. Where the index, or a file that says what is ignored, leads past a place the walk
/// could not see past (<see cref="UntoldPathException"/>), that is raised, naming the place - never taken for none, nor
/// for a file left out.
/// </para>
/// <para>
/// What is ignored is what git ignores there, in its order: what the <c>.gitignore</c> files of its work tree say, then its
/// own <c>info/exclude</c>, and then the file that the person names for each repository of theirs. The tree's own
/// <c>info/exclude</c> is of the tree's paths, and a file that the tree's configuration names is the tree's.
/// </para>
/// </remarks>
/// <param name="gitClient">Git.</param>
/// <param name="fileSystem">Reads each repository's files, and keeps the copies.</param>
/// <param name="root">The tree's root.</param>
/// <param name="warn">
/// Says that the copies could not be removed, or that an index is taken for none as the system will not say whether it is
/// hidden, and why.
/// </param>
/// <param name="environment">Reads this process's environment; itself where null.</param>
internal sealed class NestedRepositoryFiles(
    IGitClient gitClient,
    IFileSystem fileSystem,
    string root,
    Action<string> warn,
    Func<string, string?>? environment = null)
{
    /// <summary>A name of the tool's own for git to make whole, as it does each path a setting says, from its own home.</summary>
    private const string DefaultExcludes = "dssharness.excludes";

    /// <summary>The setting that names the person's file, as git says its name.</summary>
    private const string Excludes = "core.excludesfile";

    private readonly Func<string, string?> _environment = environment ?? Environment.GetEnvironmentVariable;
    private Task<string?>? _persons;
    private string? _treeNamesObjectsBy;

    /// <summary>
    /// The files git tracks in <paramref name="nested"/> and would add there, and those it is told to ignore one by one, as
    /// <see cref="GitTreeFiles"/> lists a tree's, each by its own root.
    /// </summary>
    /// <param name="nested">A repository in the tree.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <exception cref="HarnessException">
    /// git could not list them, or names the person's excludes file by a place no reader can tell (<see cref="GitClient.Placed"/>).
    /// </exception>
    /// <exception cref="IOException">The tree's own configuration could not be read, or a copy not written.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read the one, or write the other.</exception>
    /// <exception cref="UntoldPathException">The index, or a file that says what is ignored, leads past a place the walk could not see past, which is named.</exception>
    public Task<(IReadOnlyList<GitName> Listed, IReadOnlyList<GitName> Ignored)> ListAsync(NestedRepository nested, CancellationToken cancellationToken)
        => AskedAsync(
            nested,
            async asked => (await gitClient.ListTreeFilesAsync(root, cancellationToken: cancellationToken, nested: asked).ConfigureAwait(false),
                await gitClient.ListIgnoredFilesAsync(root, cancellationToken, asked).ConfigureAwait(false)),
            cancellationToken);

    /// <summary>
    /// What <paramref name="nested"/> is told to ignore of what lies in its work tree and its index does not hold, by its own
    /// root: each file, and each directory left out whole as itself with a separator after it. As <see cref="ListAsync"/> asks.
    /// </summary>
    /// <param name="nested">A repository in the tree.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    public Task<IReadOnlyList<GitName>> ListIgnoredAsync(NestedRepository nested, CancellationToken cancellationToken)
        => AskedAsync(nested, asked => gitClient.ListIgnoredAsync(root, cancellationToken, asked), cancellationToken);

    /// <summary>
    /// What <paramref name="ask"/> answers of <paramref name="nested"/>, handed copies of the files that say what it holds and
    /// what it ignores; asked again as of no index where git cannot read the one it was handed.
    /// </summary>
    private async Task<T> AskedAsync<T>(NestedRepository nested, Func<NestedRepository, Task<T>> ask, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(nested);

        _treeNamesObjectsBy ??= (await NestedRepository.AtAsync(fileSystem, root, cancellationToken).ConfigureAwait(false)).NamesObjectsBy(fileSystem);

        var persons = await (_persons ??= PersonsAsync(cancellationToken)).ConfigureAwait(false);
        using var scratch = new ScratchDirectory(fileSystem, "nested", warn);

        fileSystem.CreateDirectory(scratch.Path);

        // git asks the last one first. The person's file is read as git printed it, never trimmed, from the repository's work
        // tree where it is named relatively, and made whole by the one reading of a place git prints: one no reader can tell
        // is refused, never read as another file.
        var excludes = new List<string>();
        await KeepAsync(
                "persons",
                persons is { Length: > 0 }
                    ? GitClient.Placed(persons, $"for the excludes file read in '{nested.WorkTree}'", GitPlaceRemedy.Setting(GitClient.ExcludesFileSetting), directory: false, from: nested.WorkTree)
                    : null)
            .ConfigureAwait(false);
        await KeepAsync("own", nested.IsUnlooked(fileSystem, gitClient.Pins) ? null : Path.Combine(NestedRepository.SharedBy(nested.GitDirectory), "info", "exclude")).ConfigureAwait(false);

        var asked = nested with { Index = Path.Combine(scratch.Path, "index"), Excludes = excludes };

        if (await IndexOfAsync(nested, cancellationToken).ConfigureAwait(false) is { } index)
        {
            await fileSystem.WriteAllBytesAtomicAsync(asked.Index, index, cancellationToken).ConfigureAwait(false);

            try
            {
                return await ask(asked).ConfigureAwait(false);
            }
            catch (HarnessException caught) when (KnownCauses.Answerable(caught))
            {
                // One that git cannot read, so there is none.
                fileSystem.DeleteFile(asked.Index);
            }
        }

        return await ask(asked).ConfigureAwait(false);

        async Task KeepAsync(string name, string? from)
        {
            byte[] content;

            try
            {
                if (from is null || !fileSystem.IsFileOrUnlooked(from))
                {
                    return;
                }

                content = await fileSystem.ReadAllBytesAsync(from, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // Left out as git leaves out one it cannot read: what it would ignore is then listed, and not missed. One past
                // a place the walk could not see past is raised, naming it: nothing says it is not there to be read.
                return;
            }

            var file = Path.Combine(scratch.Path, name);

            await fileSystem.WriteAllBytesAtomicAsync(file, content, cancellationToken).ConfigureAwait(false);
            excludes.Add(file);
        }
    }

    /// <summary>
    /// What the index of <paramref name="nested"/> lists, as <see cref="IGitClient.ListIndexAsync(string, CancellationToken, NestedRepository?)"/>
    /// lists it, asked of the git of the tree over a copy of it, as <see cref="ListAsync"/> asks: so git opens nothing of that
    /// repository's - an index that is a pipe, which git would wait on for ever, among it. Nothing where there is no index to
    /// hand over, or git cannot read the one it is handed.
    /// </summary>
    /// <param name="nested">A repository in the tree.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <exception cref="IOException">The tree's own configuration could not be read, or the copy not written.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read the one, or write the other.</exception>
    /// <exception cref="UntoldPathException">The index leads past a place the walk could not see past, which is named.</exception>
    public async Task<IReadOnlyList<GitIndexEntry>> ListIndexAsync(NestedRepository nested, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(nested);

        _treeNamesObjectsBy ??= (await NestedRepository.AtAsync(fileSystem, root, cancellationToken).ConfigureAwait(false)).NamesObjectsBy(fileSystem);

        if (await IndexOfAsync(nested, cancellationToken).ConfigureAwait(false) is not { } index)
        {
            return [];
        }

        using var scratch = new ScratchDirectory(fileSystem, "nested", warn);

        fileSystem.CreateDirectory(scratch.Path);

        var asked = nested with { Index = Path.Combine(scratch.Path, "index") };

        await fileSystem.WriteAllBytesAtomicAsync(asked.Index, index, cancellationToken).ConfigureAwait(false);

        try
        {
            return await gitClient.ListIndexAsync(root, cancellationToken, asked).ConfigureAwait(false);
        }
        catch (HarnessException caught) when (KnownCauses.Answerable(caught))
        {
            // One that git cannot read, so there is none.
            return [];
        }
    }

    /// <summary>
    /// What the index of <paramref name="nested"/> holds, where the tree's git can read it and no link is at its place;
    /// <see langword="null"/> where not, and while the work is isolated where it is hidden or the system will not say whether
    /// it is (<see cref="Hidden"/>).
    /// </summary>
    /// <exception cref="UntoldPathException">The index leads past a place the walk could not see past, which is named: never taken for none.</exception>
    private async Task<byte[]?> IndexOfAsync(NestedRepository nested, CancellationToken cancellationToken)
    {
        try
        {
            // Where a file names its git directory, that can be anywhere.
            if (nested.IsUnlooked(fileSystem, gitClient.Pins) || !fileSystem.IsDirectoryOrUnlooked(nested.GitDirectory) || nested.NamesObjectsBy(fileSystem) != _treeNamesObjectsBy)
            {
                return null;
            }

            var opened = UnfollowedFiles.OpenRead(fileSystem, nested.GitDirectory, nested.Index);

            await using (opened.ConfigureAwait(false))
            {
                // Nothing is hidden but while the work is isolated, so only then is the name of what was opened asked.
                if (PhaseIsolation.Held is not null && Hidden(nested, opened))
                {
                    return null;
                }

                using var content = new MemoryStream();

                await opened.CopyToAsync(content, cancellationToken).ConfigureAwait(false);

                return content.ToArray();
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// Whether the index of <paramref name="nested"/>, as <paramref name="opened"/>, lies in a hidden place: what was opened
    /// is what is held to what is hidden, by the name the system gives it as opened (<see cref="IFileSystem.FinalPathOf"/>),
    /// whatever its way led to as it was asked about. One the system will not say is hidden or not is taken for hidden -
    /// never read - and said through <c>warn</c>, naming why, so no index is taken for none in silence.
    /// </summary>
    /// <exception cref="UntoldPathException">Whether it is hidden cannot be told past a place the walk could not see past, which is named: never taken for hidden.</exception>
    private bool Hidden(NestedRepository nested, Stream opened)
    {
        try
        {
            return fileSystem.IsHidden(fileSystem.FinalPathOf(opened));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            warn(ReportText.Sentence($"'{nested.Index}' is taken for no index, as whether it is kept from the work could not be read: {ex.Message}"));

            return true;
        }
    }

    /// <summary>
    /// The file that says what the person wants ignored in each repository: the one their own configuration names or the
    /// machine's, and not the tree's, and otherwise the one git reads where none is named, which need not be there - as git
    /// printed it, never trimmed, relative to the repository's work tree where it is named so. Empty where they name none
    /// to be read, and <see langword="null"/> where git cannot say, as where it has no home.
    /// </summary>
    private async Task<string?> PersonsAsync(CancellationToken cancellationToken)
    {
        var home = _environment(UserCredentials.ConfigHomeVariable) is { Length: > 0 } named ? named : "~/.config";
        var said = await gitClient
            .RunAsync(
                root,
                ["-c", $"{DefaultExcludes}={home}/git/ignore", "config", "-z", "--show-scope", "--path", "--get-regexp", @"^(core\.excludesfile|dssharness\.excludes)$"],
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (!said.Succeeded)
        {
            return null;
        }

        // Each as where it is set, a NUL, its name, a line break, what it says and a NUL, the one that counts last.
        var parts = said.StandardOutput.Split('\0');
        var settings = Enumerable.Range(0, parts.Length / 2)
            .Where(at => parts[2 * at] is not ("local" or "worktree"))
            .Select(at => parts[(2 * at) + 1].Split('\n', 2))
            .Where(setting => setting.Length == 2)
            .ToList();

        return (settings.FindLast(setting => setting[0] == Excludes) ?? settings.Find(setting => setting[0] == DefaultExcludes))?[1];
    }
}
