using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Repository;

/// <summary>
/// The mark an agent's repository carries in its own configuration file, and the one rule that reads it: a repository is
/// an agent's repository of a main checkout only where its own <c>.git/config</c> names that checkout and the agent's
/// address, that checkout is a non-bare repository's own main checkout and carries no mark itself, and the repository
/// borrows that checkout's objects.
/// </summary>
/// <param name="MainCheckout">The main checkout the mark names, as the tool wrote it: as git spells that checkout's root.</param>
/// <param name="Agent">The agent's address the mark names, <c>orchestrator/agent</c>; empty where the mark names none.</param>
/// <remarks>
/// Read from the repository's own configuration file alone, never through the main checkout's configuration it includes,
/// so no key of the main checkout's can mark a repository, nor the main checkout itself.
/// </remarks>
public sealed record AgentRepositoryMark(string MainCheckout, string Agent)
{
    /// <summary>The section of the configuration the mark is written in.</summary>
    public const string SectionName = "harness";

    /// <summary>The key naming the main checkout, as git lists it.</summary>
    public const string MainCheckoutKey = SectionName + ".maincheckout";

    /// <summary>The key naming the agent's address, as git lists it.</summary>
    public const string AgentKey = SectionName + ".agent";

    /// <summary>The section that writes this mark into a repository's configuration file.</summary>
    internal string Section => GitConfigText.Section(SectionName, [("mainCheckout", MainCheckout), ("agent", Agent)]);

    /// <summary>
    /// The mark the repository at <paramref name="tree"/> carries in its own configuration file, or <see langword="null"/>
    /// where it carries none - its <c>.git</c> is no directory, or the file names no key of the mark's section. Read by the
    /// tool itself, as git's own parser reads the file (<see cref="GitConfigText.Read"/>), through the <c>.git</c> directory
    /// held (<see cref="GitDirectoryFiles"/>): a <c>.git</c> that is a link is refused, never followed, where a live launch's
    /// work writes the tree - it could have put the link there to have a mark of its choosing read - and followed as git follows
    /// it where none does, the person's own repository with its git directory kept elsewhere; the file is opened only where it
    /// is a regular file, so a pipe the work put in a git directory it writes is refused, never waited on - and no git is
    /// started for it, so none is handed the file's real name to open.
    /// </summary>
    /// <param name="fileSystem">Holds the repository's <c>.git</c> directory.</param>
    /// <param name="tree">The repository's root.</param>
    /// <param name="workWrites">Whether any live launch's work may write a place, whole (<see cref="GitDirectoryPins.WorkWrites"/>).</param>
    /// <exception cref="HarnessException">
    /// The configuration file could not be read - a file failure the harness met, in the code its one owner gives it
    /// (<see cref="KnownCauses.OfADirectory"/>, <see cref="HarnessExit.FileFailed"/>) - or is none git reads
    /// (<see cref="GitFailure.Exit"/>): either the repository's own (<see cref="HarnessException.OneDirectorys"/>).
    /// </exception>
    public static AgentRepositoryMark? Read(IFileSystem fileSystem, string tree, Func<string, bool> workWrites)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var configuration = Path.Combine(tree, ".git", "config");
        string text;

        try
        {
            if (GitDirectoryFiles.Read(fileSystem, tree, configuration, workWrites) is not { } bytes)
            {
                // No .git directory - nothing, or a linked worktree's file - or no file in it, as it stands now.
                return null;
            }

            text = Encoding.UTF8.GetString(bytes);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.OfADirectory(ex, why => UnreadWords(tree, why));
        }

        // A file that holds no header opening the section holds none of its keys, and is not parsed - whatever its values
        // spell: a user's address, a remote's name or a path naming the tool.
        if (!GitConfigText.MayOpenSection(text, SectionName))
        {
            return null;
        }

        IReadOnlyList<GitConfigEntry> entries;

        try
        {
            entries = GitConfigText.Read(text);
        }
        catch (FormatException ex)
        {
            throw Unread(tree, $"'{ReportText.Printable(configuration)}' is none git reads: {ex.Message}");
        }

        // Any key of the section marks it, a subsection's among them; of each of the mark's keys, the last value given is
        // the one git reads, and one given no value names nothing.
        if (!entries.Any(entry => entry.Section == SectionName))
        {
            return null;
        }

        // Where the work writes the file, a checkout it names on another machine is none the tool wrote there: no reader so much as looks for it.
        var checkout = Last(entries, MainCheckoutKey);

        try
        {
            checkout = Path.IsPathFullyQualified(checkout) && workWrites(configuration) && GitPointers.IsAway(fileSystem, Path.GetFullPath(checkout), Path.GetFullPath(tree)) ? string.Empty : checkout;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.OfADirectory(ex, why => UnreadWords(tree, why));
        }

        return new AgentRepositoryMark(checkout, Last(entries, AgentKey));
    }

    /// <summary>
    /// The mark of a repository met on the way, whoever's it is, never followed through a link; <see langword="null"/> where it carries none,
    /// or none that can be read. One the tool made has a git directory of its own and a configuration the tool can read, so a repository whose
    /// <c>.git</c> is a link, or whose configuration cannot be read here, is no agent's, and is as any other.
    /// </summary>
    /// <param name="fileSystem">Holds the repository's <c>.git</c> directory.</param>
    /// <param name="repository">The repository's root.</param>
    /// <exception cref="HarnessException">A place on the way cannot be told (<see cref="HarnessException.Untold"/>).</exception>
    public static AgentRepositoryMark? OfMet(IFileSystem fileSystem, string repository)
    {
        try
        {
            return Read(fileSystem, repository, workWrites: _ => true);
        }
        catch (HarnessException unread) when (KnownCauses.Answerable(unread) && unread.Untold is null)
        {
            return null;
        }
    }

    /// <summary>
    /// Why the main checkout this mark names does not lend the repository at <paramref name="tree"/> its objects, to follow
    /// "which"; <see langword="null"/> where it does: it is there, a non-bare repository's own main checkout carrying no mark
    /// itself, and the repository borrows its objects.
    /// </summary>
    /// <param name="gitClient">Asks both repositories.</param>
    /// <param name="fileSystem">Looks for the main checkout.</param>
    /// <param name="tree">The marked repository's root.</param>
    /// <param name="workWrites">Whether any live launch's work may write a place, whole (<see cref="GitDirectoryPins.WorkWrites"/>): the main checkout's own mark is read by it.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <exception cref="HarnessException">git could not be asked (<see cref="GitFailure.Exit"/>).</exception>
    public async Task<string?> NotLentAsync(IGitClient gitClient, IFileSystem fileSystem, string tree, Func<string, bool> workWrites, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(gitClient);
        ArgumentNullException.ThrowIfNull(fileSystem);

        if (!Path.IsPathFullyQualified(MainCheckout))
        {
            return "is no whole path, and so no checkout the tool made it from";
        }

        if (!fileSystem.IsDirectory(MainCheckout, out var unlooked))
        {
            return !LookedFiles.MayBeThere(unlooked) ? "is not there" : $"could not be looked at: {unlooked.Message.TrimEnd('.')}";
        }

        // A main checkout the engine's session located already is one: no bare repository and no agent's repository, which
        // names another (SessionTrees.IsMainCheckout) - what the three questions below ask, answered by the session.
        if (SessionTrees.OfSession()?.IsMainCheckout(MainCheckout, fileSystem) is not true)
        {
            var main = await gitClient.GetMainWorktreeAsync(MainCheckout, cancellationToken).ConfigureAwait(false);

            if (main is null)
            {
                return "is no repository's main checkout";
            }

            if (main.IsBare)
            {
                return "is a bare repository, which has no checkout";
            }

            if (!PathContainment.AreSame(main.Path, MainCheckout, PathCase.Compared))
            {
                return $"is no main checkout: git answers for it with '{ReportText.Printable(main.Path)}'";
            }

            if (Read(fileSystem, MainCheckout, workWrites) is not null)
            {
                return "is itself an agent's repository";
            }
        }

        var objects = await ObjectsOfAsync(gitClient, fileSystem, MainCheckout, cancellationToken).ConfigureAwait(false);

        return await BorrowsAsync(gitClient, tree, objects, cancellationToken).ConfigureAwait(false)
            ? null
            : $"does not lend it its objects: '{ReportText.Printable(objects)}' is not among the object directories git reads there";
    }

    /// <summary>
    /// Whether the repository at <paramref name="tree"/>, which carries this mark, is an agent's repository made from the main
    /// checkout at <paramref name="mainCheckout"/>: the mark names that checkout, and the repository's own file names that
    /// checkout's objects among those it borrows. Its git directory is its own, so nothing git says of either tells that the
    /// two are one repository's; and no git is asked in it, whose configuration is whoever's made it.
    /// </summary>
    /// <param name="fileSystem">Reads what it borrows.</param>
    /// <param name="tree">The marked repository's root.</param>
    /// <param name="mainCheckout">The main checkout, as git spells its root.</param>
    /// <param name="objects">That checkout's object directory (<see cref="ObjectsOfAsync"/>).</param>
    public bool IsMadeFrom(IFileSystem fileSystem, string tree, string mainCheckout, string objects)
        => MainCheckout.Length > 0
            && PathContainment.AreSame(MainCheckout, mainCheckout, PathCase.Compared)
            && SessionTrees.StampOf(tree, fileSystem) is { } stands
            && stands.Borrows(objects);

    /// <summary>
    /// The object directory of the repository whose checkout is <paramref name="mainCheckout"/>: <c>objects</c> joined to its
    /// common directory made whole (<see cref="CommonDirectoryAsync"/>) - asked once in an engine's session, which keeps it
    /// (<see cref="SessionTrees.ObjectsAsync"/>).
    /// </summary>
    /// <param name="gitClient">Asks git.</param>
    /// <param name="fileSystem">Looks for the checkout's <c>.git</c>, which the session's answer is served while it holds.</param>
    /// <param name="mainCheckout">The checkout.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <exception cref="HarnessException">
    /// git could not say, or answered a common directory no reader can tell, which is never trimmed into another
    /// (<see cref="CommonDirectoryAsync"/>, <see cref="GitFailure.Exit"/>).
    /// </exception>
    public static Task<string> ObjectsOfAsync(IGitClient gitClient, IFileSystem fileSystem, string mainCheckout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(gitClient);
        ArgumentNullException.ThrowIfNull(fileSystem);

        return SessionTrees.ObjectsAsync(
            mainCheckout,
            fileSystem,
            async () => Path.Join(await CommonDirectoryAsync(gitClient, mainCheckout, "keeps its objects", cancellationToken).ConfigureAwait(false), "objects"));
    }

    /// <summary>
    /// The common directory of the repository whose work tree <paramref name="tree"/> is - the one git directory a main
    /// checkout and every worktree git keeps of it share, a bare repository's own for a worktree of one, and an agent's
    /// repository's own, which is a repository of its own - read as git printed it, never trimmed, and made whole by the one
    /// reading of a place git prints (<see cref="GitClient.Placed"/>).
    /// </summary>
    /// <param name="gitClient">Asks git.</param>
    /// <param name="tree">A directory of the work tree.</param>
    /// <param name="asked">What the refusal says could not be read of it, after "where the repository of the tree".</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <exception cref="HarnessException">
    /// git could not say, or answered a place no reader can tell - no whole path, or a form Windows reads as another place -
    /// which is never trimmed into another (<see cref="GitFailure.Exit"/>).
    /// </exception>
    public static async Task<string> CommonDirectoryAsync(IGitClient gitClient, string tree, string asked, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(gitClient);

        var answer = await gitClient
            .RunAsync(tree, ["rev-parse", "--path-format=absolute", "--git-common-dir"], cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return answer.Succeeded && answer.OutputLines is [var common]
            ? GitClient.Placed(common, $"for the common directory of '{tree}'", GitPlaceRemedy.Moving("that git directory"))
            : throw GitFailure.Of(
                $"Where the repository of '{ReportText.Printable(tree)}' {asked} could not be read: {answer.FailureSentence}", met: answer);
    }

    /// <summary>
    /// Whether git, asked in the repository at <paramref name="tree"/>, reads <paramref name="objects"/> as one of the object
    /// directories it borrows from (<c>git count-objects -v</c>'s <c>alternate:</c> lines): each read as git printed it, never
    /// trimmed, and made whole by the one reading of a directory (<see cref="PlatformPaths.MadeWhole"/>). One that reading
    /// makes none of - on Windows one whose last name ends in a space, whose objects git reads in the directory of that name
    /// while every reader handed it whole reads the directory without the space - is a place no reader can tell, so never
    /// <paramref name="objects"/>, which is one.
    /// </summary>
    /// <param name="gitClient">Asks git.</param>
    /// <param name="tree">The repository's root.</param>
    /// <param name="objects">The object directory.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <exception cref="HarnessException">git could not say (<see cref="GitFailure.Exit"/>).</exception>
    public static async Task<bool> BorrowsAsync(IGitClient gitClient, string tree, string objects, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(gitClient);

        var counted = await gitClient
            .RunAsync(tree, ["-c", "core.quotePath=false", "count-objects", "-v"], cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (!counted.Succeeded)
        {
            throw GitFailure.Of(
                $"Which objects the repository at '{ReportText.Printable(tree)}' borrows could not be read: {counted.FailureSentence}", met: counted);
        }

        const string Alternate = "alternate: ";

        return counted.OutputLines
            .Where(line => line.StartsWith(Alternate, StringComparison.Ordinal))
            .Select(line => Unquoted(line[Alternate.Length..]))
            .Any(borrowed => PlatformPaths.MadeWhole(borrowed, OperatingSystem.IsWindows(), directory: true) is { } whole
                && PathContainment.AreSame(whole, Path.GetFullPath(objects), PathCase.Compared));
    }

    /// <summary>The last value <paramref name="entries"/> give the key <paramref name="name"/>; empty where they give none.</summary>
    private static string Last(IReadOnlyList<GitConfigEntry> entries, string name)
        => entries.LastOrDefault(entry => entry.Value is not null && string.Equals(entry.Name, name, StringComparison.Ordinal))?.Value ?? string.Empty;

    /// <summary>The refusal of a configuration file of the repository at <paramref name="tree"/> that is none git reads, saying <paramref name="why"/>.</summary>
    private static HarnessException Unread(string tree, string why) => GitFailure.Of(UnreadWords(tree, ReportText.Sentence(why)), oneDirectorys: true);

    /// <summary>What a configuration file of the repository at <paramref name="tree"/> that could not be read says, <paramref name="why"/> a sentence.</summary>
    private static string UnreadWords(string tree, string why) => $"The configuration of the repository at '{ReportText.Printable(tree)}' could not be read: {why}";

    /// <summary>
    /// A path git printed, read back: one in double quotes as git reads one back, by the one reader of its quoting
    /// (<see cref="GitName.Unquoted"/>), its bytes UTF-8; any other as printed, as git reads such a text as it stands.
    /// </summary>
    private static string Unquoted(string printed)
    {
        var bytes = Encoding.UTF8.GetBytes(printed);

        return GitName.Unquoted(bytes, out var end) is { } unquoted && end == bytes.Length ? Encoding.UTF8.GetString(unquoted) : printed;
    }
}
