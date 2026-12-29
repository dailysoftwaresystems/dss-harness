using System.Runtime.CompilerServices;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// The files an agent's tools list and search, and the one search they run: <c>find_files</c> and <c>search_files</c>
/// list a directory by it. In a git work tree a directory's files are what git lists there - tracked and untracked, git's ignore rules applied; where git
/// names nothing - a directory git ignores, or none of git's - the files the directory holds, walked without following a
/// link. Where git names anything, its listing stands, though no name it gives be one a file opens by. A search reads text alone, every file whatever its size, streamed a line at a time (<see cref="StreamedText"/>):
/// a binary file and one that is no text this tool reads are passed over and counted, and one that could not be read is
/// counted apart, with why the first was not.
/// The one way the tools read and write a file's bytes besides (<see cref="OpenDecided(string, Func{string, AgentPolicyAnswer.Denied?})"/>, <see cref="ReadAsync"/>,
/// <see cref="Write(string, string, Action{Stream}, Func{string, AgentPolicyAnswer.Denied?}, HeldBaseline, CancellationToken)"/>): a read through the file as
/// it was opened, where it stands decided again before a byte passes; a write relative to its directory held from its
/// writable root with no link on the way (<see cref="HeldDirectory"/>). A directory is listed by its path, so what a link put
/// in place of one since leads to is what it lists - names, never a byte of a file, each file read through its own open.
/// </summary>
/// <param name="git">Lists a work tree's files.</param>
/// <param name="fileSystem">Walks a directory git does not list, and reads and writes each file.</param>
public sealed class AgentFiles(IGitClient git, IFileSystem fileSystem)
{
    /// <summary>The refusal a search's own decision stands for, where it only says whether a place may be read: counted, never said.</summary>
    private static readonly AgentPolicyAnswer.Denied NotToBeRead = new(ConfinedPaths.RootsRule, AgentPolicySource.Builtin, "a place the reader may not read");

    private readonly IGitClient _git = git ?? throw new ArgumentNullException(nameof(git));
    private readonly IFileSystem _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));

    /// <summary>
    /// Every file under <paramref name="directory"/>, relative to it with forward separators, in ordinal order: what git
    /// lists there, else - where git names nothing there - what the directory holds; a link and a directory are never among
    /// them, nor a file whose name no pattern reads - one git names in no UTF-8 among them - which is counted by why
    /// (<see cref="AgentNamesLeftOut"/>). A listing whose every name git gives in no UTF-8 is git's still, with no file: the
    /// directory's own files, those git's ignore rules leave out among them, are never taken in its place.
    /// </summary>
    /// <param name="directory">The directory, absolute.</param>
    /// <param name="cancellationToken">Stops the listing.</param>
    public async Task<AgentListing> ListAsync(string directory, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(directory);

        // Git's listing, where git names anything there.
        IReadOnlyList<string>? listed = null;
        var unnamed = new AgentNamesLeftOut();

        if (await _git.GetRepositoryRootAsync(directory, cancellationToken).ConfigureAwait(false) is not null)
        {
            var names = await _git.ListTreeFilesAsync(directory, cancellationToken: cancellationToken).ConfigureAwait(false);

            // Whether git named anything is asked of what it gave, before any name is dropped: one it gives in no UTF-8 is
            // counted, never taken by the text it decodes to, which names another file or none - and git's listing stands
            // though it held only such names.
            if (names.Count > 0)
            {
                listed = [.. names.Where(unnamed.IsUtf8).Select(name => name.Text).Distinct(StringComparer.Ordinal)];
            }
        }

        var unread = 0;
        AgentSearchUnread? firstUnread = null;

        // A place under the directory that cannot be read is passed by and counted, as a file a search cannot read is:
        // one such place never takes the listing of the rest with it.
        void Unread(string path, Exception ex)
        {
            unread++;
            firstUnread ??= new AgentSearchUnread(path, ex.Message);
        }

        // Where git named nothing - a directory git ignores, or none of git's - the files the directory holds.
        listed ??= _fileSystem.EnumerateReachableFiles(directory, (place, ex) => Unread(PathContainment.Forward(Path.GetRelativePath(directory, place)), ex))
            .Select(file => PathContainment.Forward(Path.GetRelativePath(directory, file)))
            .Where(path => !path.Split('/').Contains(".git", StringComparer.OrdinalIgnoreCase))
            .ToList();

        var files = new List<string>();
        var repositories = new List<string>();

        foreach (var path in listed)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var place = Path.Combine(directory, path.Replace('/', Path.DirectorySeparatorChar));
                var kind = _fileSystem.KindOf(place);

                if (kind == PathKind.File)
                {
                    files.Add(path);
                }
                else if (kind == PathKind.Directory && _fileSystem.StandsAtNameOrUnlooked(Path.Combine(place, GitFile.Name)))
                {
                    // git lists a repository of its own, a submodule or a clone, as itself, and none of its files.
                    repositories.Add(path.TrimEnd('/'));
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                Unread(path, ex);
            }
        }

        return AgentListing.Named(files, unnamed, unread, firstUnread) with { Repositories = [.. repositories.Order(StringComparer.Ordinal)] };
    }

    /// <summary>
    /// The lines under <paramref name="directory"/> that <paramref name="holds"/> takes - a pattern's matches, a word looked for by
    /// its characters - file by file in the listing's order: each file <paramref name="take"/> takes and <paramref name="mayRead"/>
    /// allows - one it does not counted as left out - read as text a line at a time, whatever it holds, each hit with
    /// <paramref name="context"/> lines on either side handed to <paramref name="found"/> as it is found, in order. No hit is held
    /// past its handing on, so a search of a million hits holds no more than one hit's lines at a time. Each file read to its end is handed to
    /// <paramref name="read"/> once it is: a file passed over, not read, or gone since its listing is never handed on, so a
    /// caller counts what was searched from what was read and never from what it chose. Every file is told by the one path
    /// its listing names it by - what <paramref name="take"/> takes it by, each hit's and each read's - never by one made again
    /// from where it stands.
    /// </summary>
    /// <param name="directory">The directory, absolute.</param>
    /// <param name="holds">Whether a line is a hit, asked of each line.</param>
    /// <param name="take">
    /// Whether a file is searched, by its path relative to <paramref name="directory"/> as the listing names it - a glob's, a
    /// scope its caller chose - asked before whether the agent may read it, so a file not taken is passed over by the caller's
    /// own will and counted nowhere, never among those it may not read; null for every one.
    /// </param>
    /// <param name="context">How many lines before and after each hit are given, any number.</param>
    /// <param name="mayRead">Whether the agent may read a file, by its absolute path.</param>
    /// <param name="mayReadOpened">Whether the agent may read the file open at a place, as the system names where it stands (<see cref="IFileSystem.FinalPathOf"/>).</param>
    /// <param name="found">Takes each hit, as it is found.</param>
    /// <param name="read">Takes each file read to its end, by its path relative to <paramref name="directory"/> with forward separators, after its hits; null where none is told.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <param name="charsetOf">What says the character set of a file, by its path relative to the directory (<see cref="CharsetStream"/>); null where nothing does.</param>
    public Task<AgentSearch> SearchAsync(
        string directory,
        Func<string, bool> holds,
        Func<string, bool>? take,
        int context,
        Func<string, bool> mayRead,
        Func<string, bool> mayReadOpened,
        Func<AgentSearchHit, CancellationToken, ValueTask> found,
        Action<string>? read,
        CancellationToken cancellationToken,
        Func<string, Func<CharacterSet?>?>? charsetOf = null)
    {
        ArgumentNullException.ThrowIfNull(holds);
        return SearchAsync(directory, _ => holds, take, context, mayRead, mayReadOpened, found, read, cancellationToken, charsetOf);
    }

    /// <summary>
    /// The same search, each file's lines asked by what <paramref name="holdsIn"/> gives for that file - by its path relative to
    /// <paramref name="directory"/> as the listing names it - so a search may read each file as its language reads names: a
    /// <c>sites</c> answer's (<see cref="Codebase.GraphSitesSearch.OfFile(string, Codebase.CodeText)"/>).
    /// </summary>
    /// <param name="directory">The directory, absolute.</param>
    /// <param name="holdsIn">Of a file, whether a line of it is a hit, asked of each line; asked once a file, before it is read.</param>
    /// <param name="take">Whether a file is searched, as the search by one rule of every line takes it.</param>
    /// <param name="context">How many lines before and after each hit are given, any number.</param>
    /// <param name="mayRead">Whether the agent may read a file, by its absolute path.</param>
    /// <param name="mayReadOpened">Whether the agent may read the file open at a place, as the system names where it stands (<see cref="IFileSystem.FinalPathOf"/>).</param>
    /// <param name="found">Takes each hit, as it is found.</param>
    /// <param name="read">Takes each file read to its end, as the search by one rule of every line hands it on.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <param name="charsetOf">What says the character set of a file, by its path relative to the directory (<see cref="CharsetStream"/>); null where nothing does.</param>
    public Task<AgentSearch> SearchAsync(
        string directory,
        Func<string, Func<string, bool>> holdsIn,
        Func<string, bool>? take,
        int context,
        Func<string, bool> mayRead,
        Func<string, bool> mayReadOpened,
        Func<AgentSearchHit, CancellationToken, ValueTask> found,
        Action<string>? read,
        CancellationToken cancellationToken,
        Func<string, Func<CharacterSet?>?>? charsetOf = null)
        => SearchAsync(directory, ListAsync, holdsIn, take, context, mayRead, mayReadOpened, found, read, charsetOf, cancellationToken);

    /// <summary>
    /// The lines of the one file <paramref name="file"/> that <paramref name="holds"/> takes, as a search of its directory
    /// that took it alone finds them - each hit named by the file's own name - whether or not git lists it there: a file named
    /// is read, one its ignore rules leave out of a listing among them.
    /// </summary>
    /// <param name="file">The file, absolute.</param>
    /// <param name="holds">Whether a line is a hit, asked of each line.</param>
    /// <param name="take">Whether the file is searched, by its name, as the search of a directory takes one.</param>
    /// <param name="context">How many lines before and after each hit are given, any number.</param>
    /// <param name="mayRead">Whether the agent may read a file, by its absolute path.</param>
    /// <param name="mayReadOpened">Whether the agent may read the file open at a place, as the system names where it stands.</param>
    /// <param name="found">Takes each hit, as it is found.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <param name="charsetOf">What says the character set of a file, by its path relative to the directory (<see cref="CharsetStream"/>); null where nothing does.</param>
    public Task<AgentSearch> SearchFileAsync(
        string file,
        Func<string, bool> holds,
        Func<string, bool>? take,
        int context,
        Func<string, bool> mayRead,
        Func<string, bool> mayReadOpened,
        Func<AgentSearchHit, CancellationToken, ValueTask> found,
        CancellationToken cancellationToken,
        Func<string, Func<CharacterSet?>?>? charsetOf = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        ArgumentNullException.ThrowIfNull(holds);

        return SearchAsync(
            Path.GetDirectoryName(file)!,
            (_, _) => Task.FromResult(AgentListing.Named([Path.GetFileName(file)], new AgentNamesLeftOut(), 0, null)),
            _ => holds,
            take,
            context,
            mayRead,
            mayReadOpened,
            found,
            read: null,
            charsetOf,
            cancellationToken);
    }

    /// <summary>The one search every other is: of the files <paramref name="list"/> names under <paramref name="directory"/>.</summary>
    private async Task<AgentSearch> SearchAsync(
        string directory,
        Func<string, CancellationToken, Task<AgentListing>> list,
        Func<string, Func<string, bool>> holdsIn,
        Func<string, bool>? take,
        int context,
        Func<string, bool> mayRead,
        Func<string, bool> mayReadOpened,
        Func<AgentSearchHit, CancellationToken, ValueTask> found,
        Action<string>? read,
        Func<string, Func<CharacterSet?>?>? charsetOf,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(holdsIn);
        ArgumentNullException.ThrowIfNull(mayRead);
        ArgumentNullException.ThrowIfNull(mayReadOpened);
        ArgumentNullException.ThrowIfNull(found);
        ArgumentOutOfRangeException.ThrowIfNegative(context);

        var count = new AgentSearchCount();
        var listing = (await list(directory, cancellationToken).ConfigureAwait(false)).HeldTo(path => mayRead(Path.Combine(directory, path.Replace('/', Path.DirectorySeparatorChar))));

        // One file is no progress to show.
        using var progress = listing.Files.Count > 1 ? CallProgress.Current?.Begin(new WorkUnderWay("searching", Unit: "file", Done: 0, Total: listing.Files.Count)) : null;

        foreach (var path in listing.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.One();

            if (take is not null && !take(path))
            {
                continue;
            }

            count.Took();

            var file = Path.Combine(directory, path.Replace('/', Path.DirectorySeparatorChar));

            if (!mayRead(file))
            {
                count.Refused();
                continue;
            }

            try
            {
                // A file the listing names that is no longer there - gone since, or a deletion git still lists - is none to search.
                if (_fileSystem.StandingOf(file) is not { })
                {
                    continue;
                }

                // Read through the file as it was opened, where it stands decided again by the rule of an open file's place, for the
                // system may name a root otherwise than its path is spelt: one a link put on its way since leads to a place the
                // reader may not read is left out as one it may not.
                var (stream, _) = OpenDecided(file, place => mayReadOpened(place) ? null : NotToBeRead);

                if (stream is null)
                {
                    count.Refused();
                    continue;
                }

                await using (stream.ConfigureAwait(false))
                {
                    if (await count.ReadAsync(stream, file, path, holdsIn(path), context, found, charsetOf?.Invoke(path), cancellationToken).ConfigureAwait(false))
                    {
                        read?.Invoke(path);
                    }
                }
            }
            catch (Exception ex) when (!count.Handing && KnownCauses.FileFailure(ex))
            {
                count.NotRead(path, ex.Message);
            }
        }

        return count.Search(listing);
    }

    /// <summary>
    /// The hits of a file's <paramref name="lines"/>, in order: each line <paramref name="holds"/> takes, with the
    /// <paramref name="context"/> lines before it and after it - the lines before held as they pass, a hit's lines after it
    /// taken as they come, and the hit given once it has them, or at the file's end.
    /// </summary>
    internal static async IAsyncEnumerable<AgentSearchHit> HitsAsync(
        IAsyncEnumerable<string> lines,
        string path,
        Func<string, bool> holds,
        int context,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var before = new Queue<AgentSearchLine>();
        var waiting = new Queue<(AgentSearchHit Hit, List<AgentSearchLine> After)>();
        long number = 0;

        await foreach (var line in lines.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            number++;
            var read = new AgentSearchLine(number, line);

            foreach (var (_, after) in waiting)
            {
                after.Add(read);
            }

            while (waiting.TryPeek(out var first) && first.After.Count >= context)
            {
                waiting.Dequeue();
                yield return first.Hit with { After = first.After };
            }

            if (holds(line))
            {
                var hit = new AgentSearchHit(path, number, line, [.. before], []);

                if (context == 0)
                {
                    yield return hit;
                }
                else
                {
                    waiting.Enqueue((hit, []));
                }
            }

            if (context > 0)
            {
                before.Enqueue(read);

                if (before.Count > context)
                {
                    before.Dequeue();
                }
            }
        }

        while (waiting.TryDequeue(out var rest))
        {
            yield return rest.Hit with { After = rest.After };
        }
    }

    /// <summary>
    /// The file at <paramref name="file"/> opened to read - opened as itself, never by its path again - once the place the
    /// open file stands at (<see cref="IFileSystem.FinalPathOf"/>) is decided again by <paramref name="refusal"/>, as the
    /// path was decided before the open: a link put in place of the file, or of a directory on its way, after that decision
    /// reaches nothing the decision refuses. Opened never to wait - a pipe put there is refused before a byte is read
    /// (<see cref="IFileSystem.OpenRead"/>). The one way an agent's file tools open a file to read. A second name of the
    /// same file - a hard link - is a place of its own, and decided as one.
    /// </summary>
    /// <param name="file">The file, absolute, as it was decided.</param>
    /// <param name="refusal">Why a place may not be read, by its absolute path; null where it may.</param>
    /// <returns>The open file, which its caller closes; or, where it stands at a place <paramref name="refusal"/> refuses, why - nothing read, nothing left open.</returns>
    /// <exception cref="IOException">The file could not be opened or named, or is no regular file.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public (Stream? Stream, AgentPolicyAnswer.Denied? Denied) OpenDecided(string file, Func<string, AgentPolicyAnswer.Denied?> refusal)
        => OpenDecided(_fileSystem, file, refusal);

    /// <summary>
    /// The file at <paramref name="file"/> opened to read by <paramref name="fileSystem"/>, as the instance's
    /// <see cref="OpenDecided(string, Func{string, AgentPolicyAnswer.Denied?})"/> opens it - its body, for a reader that
    /// lists no tree and so has no git to hand the files: a run's own file inputs, read as an agent's read of each is
    /// decided, since every agent of the run reads the copy (<see cref="Orchestration.Flow.FlowInputs.OpenFiles"/>).
    /// </summary>
    /// <param name="fileSystem">Opens the file and names where it stands.</param>
    /// <param name="file">The file, absolute, as it was decided.</param>
    /// <param name="refusal">Why a place may not be read, by its absolute path; null where it may.</param>
    /// <returns>The open file, which its caller closes; or, where it stands at a place <paramref name="refusal"/> refuses, why - nothing read, nothing left open.</returns>
    /// <exception cref="IOException">The file could not be opened or named, or is no regular file.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public static (Stream? Stream, AgentPolicyAnswer.Denied? Denied) OpenDecided(IFileSystem fileSystem, string file, Func<string, AgentPolicyAnswer.Denied?> refusal)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(refusal);

        var stream = fileSystem.OpenRead(file);

        try
        {
            var opened = fileSystem.FinalPathOf(stream);

            if (refusal(opened) is { } denied)
            {
                stream.Dispose();

                return (null, denied with
                {
                    Reason = $"'{file}' was opened as '{opened}', where a link put on its way after it was decided leads; nothing was read: {denied.Reason}",
                });
            }

            return (stream, null);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>
    /// The file at <paramref name="file"/> opened to read as <see cref="OpenDecided(string, Func{string, AgentPolicyAnswer.Denied?})"/> opens it, for a reader that is handed
    /// an opener: one that stands at a place <paramref name="refusal"/> refuses raises its refusal
    /// (<see cref="AgentReadRefusedException"/>), nothing read.
    /// </summary>
    /// <param name="file">The file, absolute, as it was decided.</param>
    /// <param name="refusal">Why a place may not be read, by its absolute path; null where it may.</param>
    /// <exception cref="AgentReadRefusedException">The open file stands at a place the refusal refuses.</exception>
    public Stream OpenedOrRefused(string file, Func<string, AgentPolicyAnswer.Denied?> refusal) => OpenedOrRefused(_fileSystem, file, refusal);

    /// <summary>
    /// The file at <paramref name="file"/> opened to read by <paramref name="fileSystem"/> as
    /// <see cref="OpenDecided(IFileSystem, string, Func{string, AgentPolicyAnswer.Denied?})"/> opens it, for a reader that is
    /// handed an opener and holds no tree's git: one that stands at a place <paramref name="refusal"/> refuses raises its
    /// refusal (<see cref="AgentReadRefusedException"/>), nothing read, nothing left open - the body the instance's
    /// <see cref="OpenedOrRefused(string, Func{string, AgentPolicyAnswer.Denied?})"/> and a value's reader
    /// (<see cref="AgentValueReach.OpenRead"/>) open a file by.
    /// </summary>
    /// <param name="fileSystem">Opens the file and names where it stands.</param>
    /// <param name="file">The file, absolute, as it was decided.</param>
    /// <param name="refusal">Why a place may not be read, by its absolute path; null where it may.</param>
    /// <exception cref="AgentReadRefusedException">The open file stands at a place the refusal refuses.</exception>
    /// <exception cref="IOException">The file could not be opened or named, or is no regular file.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public static Stream OpenedOrRefused(IFileSystem fileSystem, string file, Func<string, AgentPolicyAnswer.Denied?> refusal)
    {
        var (stream, denied) = OpenDecided(fileSystem, file, refusal);

        return stream ?? throw new AgentReadRefusedException(denied!);
    }

    /// <summary>
    /// The bytes of the file at <paramref name="file"/>, read through the file as it was opened, decided again where it
    /// stands (<see cref="OpenDecided(string, Func{string, AgentPolicyAnswer.Denied?})"/>), and read to its end, never more than <paramref name="most"/> bytes however much it
    /// grew since it was measured, held as it is read: nothing is set aside for bytes the file does not hold.
    /// </summary>
    /// <param name="file">The file, absolute, as it was decided.</param>
    /// <param name="most">The most bytes read; a file holding more is refused, nothing of it given. <see cref="long.MaxValue"/> reads the file whatever it holds.</param>
    /// <param name="refusal">Why a place may not be read, by its absolute path; null where it may.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The bytes; or, where the open file stands at a place <paramref name="refusal"/> refuses, why - nothing read.</returns>
    /// <exception cref="IOException">The file could not be opened, named or read, is no regular file, or holds more than <paramref name="most"/> bytes.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public async Task<AgentFileRead> ReadAsync(string file, long most, Func<string, AgentPolicyAnswer.Denied?> refusal, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(most);

        var (stream, denied) = OpenDecided(file, refusal);

        if (stream is null)
        {
            return new AgentFileRead(null, denied);
        }

        await using (stream.ConfigureAwait(false))
        {
            // Read to the end, a byte past the bound told rather than cut: a file grown past it since it was measured is
            // refused whole.
            using var held = new MemoryStream();
            var chunk = new byte[81920];

            while (await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false) is var read and > 0)
            {
                if (read > most - held.Length)
                {
                    throw new IOException($"'{file}' holds more than {DiskSpace.Size(most)} now, past what it held when it was measured, and nothing of it was read");
                }

                held.Write(chunk, 0, read);
            }

            return new AgentFileRead(held.ToArray(), null);
        }
    }

    /// <summary>Writes <paramref name="bytes"/> to <paramref name="file"/> as <see cref="Write(string, string, Action{Stream}, Func{string, AgentPolicyAnswer.Denied?}, HeldBaseline, CancellationToken)"/> writes a file.</summary>
    /// <param name="root">The writable root <paramref name="file"/> was decided in, as the decision spells it.</param>
    /// <param name="file">The file, absolute, as it was decided.</param>
    /// <param name="bytes">What it is to hold.</param>
    /// <param name="refusal">Why a place may not be written, by its absolute path; null where it may.</param>
    /// <param name="over">What the file there was as the write was decided: one that is no longer that, after a wait, is left as it stands.</param>
    /// <param name="cancellationToken">Ends a wait for another program that holds the file there (<see cref="HeldDirectory.Write"/>).</param>
    /// <returns>Null where it was written; else why not, the file as it was.</returns>
    /// <exception cref="IOException">The file could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not write it.</exception>
    public AgentPolicyAnswer.Denied? Write(string root, string file, byte[] bytes, Func<string, AgentPolicyAnswer.Denied?> refusal, HeldBaseline over, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        return Write(root, file, stream => stream.Write(bytes), refusal, over, cancellationToken);
    }

    /// <summary>
    /// Writes <paramref name="file"/> whole and atomically from what <paramref name="write"/> writes, relative to its
    /// directory held from <paramref name="root"/> - the writable root it was decided in - with no link on the way
    /// (<see cref="HeldDirectory"/>), the directories missing on the way made: a file made new in that directory, then
    /// renamed over the file there, a link at its place replaced as itself; what <paramref name="write"/> raises leaves the
    /// file as it was. Before a byte is written, the place it lands at - the file's name in the directory held, as the
    /// system names it - is decided again by <paramref name="refusal"/>, as the path was decided before. A link put on the
    /// way after that decision, or swapped in while it writes, reaches nothing. The one way an agent's file tools write a
    /// file, an edit copied through it among them.
    /// </summary>
    /// <param name="root">The writable root <paramref name="file"/> was decided in, as the decision spells it.</param>
    /// <param name="file">The file, absolute, as it was decided.</param>
    /// <param name="write">Writes what it is to hold, a little at a time.</param>
    /// <param name="refusal">Why a place may not be written, by its absolute path; null where it may.</param>
    /// <param name="over">What the file there was as the write was decided: one that is no longer that, after a wait, is left as it stands.</param>
    /// <param name="cancellationToken">Ends a wait for another program that holds the file there (<see cref="HeldDirectory.Write"/>).</param>
    /// <returns>Null where it was written; else why not, the file as it was.</returns>
    /// <exception cref="IOException">The file could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not write it.</exception>
    public AgentPolicyAnswer.Denied? Write(string root, string file, Action<Stream> write, Func<string, AgentPolicyAnswer.Denied?> refusal, HeldBaseline over, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(write);
        ArgumentNullException.ThrowIfNull(refusal);
        ArgumentNullException.ThrowIfNull(over);

        HeldDirectory held;

        try
        {
            // Made whole by what it says alone, as the hold takes it: what is below the root is the agent's to name.
            held = _fileSystem.Hold(root, Path.GetDirectoryName(Execution.SpeltPath.ByName(file))!, make: true, file);
        }
        catch (LinkOnTheWayException link)
        {
            return Linked(link);
        }

        using (held)
        {
            var landing = Path.Join(held.FinalPath(), Path.GetFileName(file));

            if (refusal(landing) is { } denied)
            {
                return denied with
                {
                    Reason = $"'{file}' would be written as '{landing}', where a link put on its way after it was decided leads; nothing was written: {denied.Reason}",
                };
            }

            held.Write(Path.GetFileName(file), write, stop: cancellationToken, over: over);
            return null;
        }
    }

    /// <summary>
    /// The refusal of a write or a removal a link put on its way since it was decided stopped (<see cref="LinkOnTheWayException"/>):
    /// by the rule that refuses a write through a link, nothing done.
    /// </summary>
    /// <param name="link">What stopped it.</param>
    public static AgentPolicyAnswer.Denied Linked(LinkOnTheWayException link)
    {
        ArgumentNullException.ThrowIfNull(link);

        return new AgentPolicyAnswer.Denied(ConfinedPaths.LinksRule, AgentPolicySource.Builtin, $"{ReportText.Clause(link.Message)}; nothing was done");
    }
}

/// <summary>A file read for an agent's tool, or why it was not: one or the other.</summary>
/// <param name="Bytes">What the file holds; null where it was refused.</param>
/// <param name="Denied">Why it was refused; null where it was read.</param>
public sealed record AgentFileRead(byte[]? Bytes, AgentPolicyAnswer.Denied? Denied);

/// <summary>
/// The files under a directory, as a listing gives them, and those it left out by their names, counted by why. Made only
/// by <see cref="Named"/>, the one rule a listing's files are named by.
/// </summary>
public sealed record AgentListing
{
    /// <summary>The files left out by their names: each cause, with how many (<see cref="AgentNamesLeftOut.Counts"/>).</summary>
    private readonly IReadOnlyList<(string Cause, int Count)> _unnamed;

    private AgentListing(IReadOnlyList<string> files, IReadOnlyList<(string Cause, int Count)> unnamed, int unread, AgentSearchUnread? firstUnread)
    {
        Files = files;
        _unnamed = unnamed;
        Unread = unread;
        FirstUnread = firstUnread;
    }

    /// <summary>Every file, relative to the directory with forward separators, in ordinal order.</summary>
    public IReadOnlyList<string> Files { get; }

    /// <summary>How many places under the directory could not be read: a directory beneath it, or what a listed path is.</summary>
    public int Unread { get; }

    /// <summary>The first of them and why; <see langword="null"/> where every place was read.</summary>
    public AgentSearchUnread? FirstUnread { get; }

    /// <summary>
    /// The repositories of their own under the directory, a submodule or a clone, relative to it: git lists each as itself, so
    /// none of its files is among <see cref="Files"/>, and an agent told nothing takes what is there for what is nowhere.
    /// </summary>
    public IReadOnlyList<string> Repositories { get; init; } = [];

    /// <summary>How many repositories of their own the reader may not read: counted and never named, as a file is.</summary>
    private int RefusedRepositories { get; init; }

    /// <summary>The listing with each of <see cref="Repositories"/> the reader may not read counted in place of named, so none is named to be looked in and then refused.</summary>
    /// <param name="mayRead">Whether the reader may read a directory, by its path relative to the one listed.</param>
    internal AgentListing HeldTo(Func<string, bool> mayRead)
    {
        // A rule of what lies beneath a directory ('Read(vault/**)') never matches the directory, so a name in it is asked too:
        // any will do, for a rule that names one file there leaves the rest to be looked in.
        var read = Repositories.Where(path => mayRead(path) && mayRead($"{path}/any")).ToList();

        return this with { Repositories = read, RefusedRepositories = RefusedRepositories + Repositories.Count - read.Count };
    }

    /// <summary>The listing without each of <see cref="Repositories"/> that <paramref name="leavesOut"/> takes, as the files it takes are left out.</summary>
    /// <param name="leavesOut">Whether a place is left out, by its path relative to the directory listed.</param>
    internal AgentListing Without(Func<string, bool> leavesOut) => this with { Repositories = [.. Repositories.Where(path => !leavesOut(path))] };

    /// <summary>
    /// The listing of <paramref name="files"/>: each whose name a pattern reads, in ordinal order, every other counted in
    /// <paramref name="unnamed"/> by why (<see cref="AgentNamesLeftOut.Reads(string)"/>) - one with a name of white space
    /// alone, wherever the listing begins; on Windows one a git listing names with a '\' in it, a separator there, which a
    /// name made on Linux or macOS can hold, spelling a '.' or '..' segment - beside those the lister counted there itself,
    /// each git gave in no UTF-8. The one rule a listing's files are named by, a directory's and a commit's alike.
    /// </summary>
    /// <param name="files">Every file listed by a name in UTF-8, relative to what was listed with forward separators.</param>
    /// <param name="unnamed">What the lister left out by their names, which those of <paramref name="files"/> no pattern reads are counted into.</param>
    /// <param name="unread">How many places could not be read.</param>
    /// <param name="firstUnread">The first of them and why; <see langword="null"/> where every place was read.</param>
    internal static AgentListing Named(IEnumerable<string> files, AgentNamesLeftOut unnamed, int unread, AgentSearchUnread? firstUnread)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(unnamed);

        var named = files.Where(unnamed.Reads).Order(StringComparer.Ordinal).ToList();

        return new AgentListing(named, unnamed.Counts, unread, firstUnread);
    }

    /// <summary>The note that <paramref name="count"/> <paramref name="kind"/>s the reader may not read were left out.</summary>
    /// <param name="count">How many.</param>
    /// <param name="kind">What they are: a file, or a path a call named.</param>
    public static string Refused(int count, string kind = "file") => $"[{ReportText.Counted(count, kind)} you may not read were left out]";

    /// <summary>
    /// What the listing left out, a note each: the files whose names no pattern reads, a note for each cause
    /// (<see cref="AgentNamesLeftOut.Note"/>), each repository of its own by its directory, and the places it could not read,
    /// with why the first was not.
    /// </summary>
    /// <param name="said">How a place is said, from its path relative to the directory listed.</param>
    public IEnumerable<string> LeftOut(Func<string, string> said)
    {
        ArgumentNullException.ThrowIfNull(said);

        foreach (var (cause, count) in _unnamed)
        {
            yield return AgentNamesLeftOut.Note(cause, count);
        }

        if (RefusedRepositories > 0)
        {
            yield return Refused(RefusedRepositories, "path");
        }

        if (Repositories.Count > 0)
        {
            yield return $"[not looked in, as each is a repository of its own: {string.Join(", ", Repositories.Select(said))}; find_files and search_files look in one given as path]";
        }

        if (FirstUnread is { } first)
        {
            yield return first.Note(Unread, "place", said);
        }
    }
}

/// <summary>
/// Counts the files a listing or a history answer leaves out by their names, by why: one whose name no pattern reads
/// (<see cref="GlobPattern.Unread"/>), by its cause (<see cref="GlobPattern.Cause"/>), and one git gives in no UTF-8
/// (<see cref="NotUtf8"/>), which names no place a decision is of either. Each count is said with its cause
/// (<see cref="Note"/>), so an agent is told why each file it was not given was left out.
/// </summary>
internal sealed class AgentNamesLeftOut
{
    /// <summary>Why a file git gives in no UTF-8 is left out, as a note says it.</summary>
    internal const string NotUtf8 = "it is not UTF-8";

    /// <summary>How many were left out, by the cause said of them.</summary>
    private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);

    /// <summary>Whether any file was left out.</summary>
    public bool Any => _counts.Count > 0;

    /// <summary>
    /// Each cause a file was left out for, with how many, in the order the causes are asked (<see cref="UnreadPath"/>), one
    /// not UTF-8 last; none that left none out.
    /// </summary>
    public IReadOnlyList<(string Cause, int Count)> Counts
        => [.. Enum.GetValues<UnreadPath>().Select(GlobPattern.Cause).Append(NotUtf8).Where(_counts.ContainsKey).Select(cause => (cause, _counts[cause]))];

    /// <summary>The note that <paramref name="count"/> files were left out because no pattern reads their names, for <paramref name="cause"/>.</summary>
    /// <param name="cause">Why, as <see cref="GlobPattern.Cause"/> says it, or <see cref="NotUtf8"/>.</param>
    /// <param name="count">How many.</param>
    public static string Note(string cause, int count) => $"[{ReportText.Counted(count, "file")} whose names no pattern reads were left out: {cause}]";

    /// <summary>Each count said with its cause (<see cref="Note"/>), in the order of <see cref="Counts"/>.</summary>
    public IEnumerable<string> Notes => Counts.Select(each => Note(each.Cause, each.Count));

    /// <summary>Whether a pattern reads <paramref name="path"/> (<see cref="GlobPattern.Unread"/>); where none does, it is counted by its cause.</summary>
    /// <param name="path">A path relative to what was listed, with forward separators.</param>
    public bool Reads(string path)
    {
        if (GlobPattern.Unread(path) is not { } why)
        {
            return true;
        }

        Count(GlobPattern.Cause(why));
        return false;
    }

    /// <summary>
    /// Whether a pattern reads the path git gives as <paramref name="name"/>: one in UTF-8 that a pattern reads
    /// (<see cref="Reads(string)"/>); where none does, it is counted by its cause.
    /// </summary>
    /// <param name="name">The name, as git gives it.</param>
    public bool Reads(GitName name) => IsUtf8(name) && Reads(name.Text);

    /// <summary>Whether git gives <paramref name="name"/> in UTF-8; where it does not, it is counted (<see cref="NotUtf8"/>).</summary>
    /// <param name="name">The name, as git gives it.</param>
    public bool IsUtf8(GitName name)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (name.IsUtf8)
        {
            return true;
        }

        Count(NotUtf8);
        return false;
    }

    private void Count(string cause) => _counts[cause] = _counts.GetValueOrDefault(cause) + 1;
}

/// <summary>What one search found: its hits, how many more there were, and the files it did not read.</summary>
/// <param name="Hits">The hits given, file by file, each file's in its lines' order.</param>
/// <param name="More">How many more lines matched than were held; none for a search that hands each hit on as it is found.</param>
/// <param name="Refused">How many files the agent may not read were left out.</param>
/// <param name="Passed">How many files were passed over: binary, past the bound its caller gave, or no text this tool reads.</param>
/// <param name="Searched">How many files were read.</param>
/// <param name="Listing">The listing searched: what it left out by name, and the places it could not read (<see cref="AgentListing"/>).</param>
/// <param name="Unread">How many files could not be looked up or read.</param>
/// <param name="FirstUnread">The first of them and why; <see langword="null"/> where every file was read.</param>
public sealed record AgentSearch(
    IReadOnlyList<AgentSearchHit> Hits,
    long More,
    int Refused,
    int Passed,
    int Searched,
    AgentListing Listing,
    int Unread,
    AgentSearchUnread? FirstUnread)
{
    /// <summary>How many hits the search found, every one counted: those held and those past them, or those handed on.</summary>
    public long Found { get; init; }

    /// <summary>How many of the files listed the search took to read, whether or not it read them: those its glob, or its caller's own choice, takes.</summary>
    public int Taken { get; init; }

    /// <summary>
    /// What an answer that found no hit says: that the glob takes no file, where it is why (<see cref="AgentGlob.TookNone"/>);
    /// else that no line matched, in how many files read.
    /// </summary>
    /// <param name="glob">The glob the files were narrowed by; null where none was given.</param>
    /// <param name="where">Where the files were looked for, as <see cref="AgentGlob.TookNone"/> says it.</param>
    public string NoneMatched(AgentGlob? glob, string where)
        => glob is not null && Taken == 0 ? glob.TookNone(where) : $"no line matches, in {ReportText.Counted(Searched, "file")} read";

    /// <summary>
    /// What the search did not read, a note each: the files the reader may not read, those passed over, what its listing
    /// left out, and the files it could not read, with why the first was not.
    /// </summary>
    /// <param name="said">How a file is said, from its path relative to the directory searched.</param>
    public IEnumerable<string> LeftOut(Func<string, string> said)
    {
        ArgumentNullException.ThrowIfNull(said);

        if (Refused > 0)
        {
            yield return AgentListing.Refused(Refused);
        }

        if (Passed > 0)
        {
            yield return $"[{ReportText.Counted(Passed, "file")} passed over: binary, or no text this tool reads]";
        }

        foreach (var note in Listing.LeftOut(said))
        {
            yield return note;
        }

        if (FirstUnread is { } first)
        {
            yield return first.Note(Unread, "file", said);
        }
    }
}

/// <summary>A place a listing or a search could not read, and why.</summary>
/// <param name="Path">The place, relative to the directory listed or searched with forward separators.</param>
/// <param name="Reason">Why, as the file system said it.</param>
public sealed record AgentSearchUnread(string Path, string Reason)
{
    /// <summary>The note that <paramref name="count"/> <paramref name="kind"/>s could not be read, and why this, the first, was not.</summary>
    /// <param name="count">How many could not be read.</param>
    /// <param name="kind">What they are: a file, a place.</param>
    /// <param name="said">How this place is said, from its path.</param>
    public string Note(int count, string kind, Func<string, string> said)
    {
        ArgumentNullException.ThrowIfNull(said);

        return $"[{ReportText.Counted(count, kind)} could not be read, the first '{said(Path)}': {Reason.TrimEnd('.')}]";
    }
}

/// <summary>A line a search matched, with the lines around it.</summary>
/// <param name="Path">Its file, relative to the directory searched with forward separators.</param>
/// <param name="Line">Its line number, from 1, as a file viewed counts them.</param>
/// <param name="Text">The line.</param>
/// <param name="Before">The lines before it given as context.</param>
/// <param name="After">The lines after it given as context.</param>
public sealed record AgentSearchHit(string Path, long Line, string Text, IReadOnlyList<AgentSearchLine> Before, IReadOnlyList<AgentSearchLine> After)
{
    /// <summary>
    /// The hit's lines as an answer gives them, in order, its file said as <paramref name="said"/>: each line before it as
    /// <c>path-line- text</c>, its own as <c>path:line: text</c>, each after it as those before it. The one form a search's hit
    /// is given in, a directory's and a commit's alike.
    /// </summary>
    /// <param name="said">Its file, as the answer says it.</param>
    public IEnumerable<string> Lines(string said)
    {
        ArgumentNullException.ThrowIfNull(said);

        foreach (var line in Before)
        {
            yield return $"{said}-{Number(line.Line)}- {line.Text}";
        }

        yield return $"{said}:{Number(Line)}: {Text}";

        foreach (var line in After)
        {
            yield return $"{said}-{Number(line.Line)}- {line.Text}";
        }
    }

    private static string Number(long line) => line.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>
/// The count a search keeps as it reads its files, and the one reading of a file's text for hits (<see cref="ReadAsync"/>):
/// what each file came to - read to its end, passed over as no text from its first lines, given its first hits and then not
/// read to its end, not read, or left out as one the reader may not read - and what the search came to once every file is
/// read (<see cref="Search"/>). A search of a directory's files and one of a commit's keep it alike.
/// </summary>
public sealed class AgentSearchCount
{
    private long _found;
    private int _taken;
    private int _refused;
    private int _passed;
    private int _searched;
    private int _unread;
    private AgentSearchUnread? _firstUnread;

    /// <summary>
    /// Whether a hit is being handed to whoever takes it: what is raised then is the taker's - an answer's file that cannot be
    /// written - and ends the search as it came, never the searched file's own, one more that could not be read.
    /// </summary>
    internal bool Handing { get; private set; }

    /// <summary>Counts a file the search takes to read, whatever comes of it.</summary>
    public void Took() => _taken++;

    /// <summary>Counts a file left out as one the reader may not read.</summary>
    public void Refused() => _refused++;

    /// <summary>Counts a file that could not be read, keeping why where it is the first.</summary>
    /// <param name="path">The file, as its listing names it.</param>
    /// <param name="reason">Why it could not be read.</param>
    public void NotRead(string path, string reason)
    {
        _unread++;
        _firstUnread ??= new AgentSearchUnread(path, reason);
    }

    /// <summary>
    /// Reads <paramref name="stream"/> as text a line at a time, whatever its size, and hands each line
    /// <paramref name="holds"/> takes to <paramref name="found"/> as it is found, with <paramref name="context"/> lines on
    /// either side; and counts what the file came to. A file that is no text from its first lines is passed over; one that
    /// stops being text after it gave hits gave them, and is counted as not read to its end, with why; one that could not be
    /// read is counted apart, with why - a file not read may hold what was searched for.
    /// </summary>
    /// <param name="stream">The file's bytes, which the caller closes.</param>
    /// <param name="file">The file as a reason names it.</param>
    /// <param name="path">The file as its listing names it, each hit's path.</param>
    /// <param name="holds">Whether a line is a hit, asked of each line.</param>
    /// <param name="context">How many lines before and after each hit are given, any number.</param>
    /// <param name="found">Takes each hit, as it is found.</param>
    /// <param name="said">What says the character set of a file that is neither UTF-8 nor UTF-16 by its mark; null where nothing does.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>Whether the file was read to its end.</returns>
    public async Task<bool> ReadAsync(
        Stream stream,
        string file,
        string path,
        Func<string, bool> holds,
        int context,
        Func<AgentSearchHit, CancellationToken, ValueTask> found,
        Func<CharacterSet?>? said,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(holds);
        ArgumentNullException.ThrowIfNull(found);
        ArgumentOutOfRangeException.ThrowIfNegative(context);

        long ofFile = 0;

        try
        {
            var read = CharsetStream.Opened(stream, file, said, out var unread);
            await using var closing = read.ConfigureAwait(false);
            using var text = await StreamedText.OpenAsync(read, file, null, cancellationToken, unread).ConfigureAwait(false);

            await foreach (var hit in AgentFiles.HitsAsync(text.LinesAsync(cancellationToken), path, holds, context, cancellationToken).ConfigureAwait(false))
            {
                Handing = true;
                await found(hit, cancellationToken).ConfigureAwait(false);
                Handing = false;
                ofFile++;
            }

            _searched++;
            return true;
        }
        catch (StreamedTextUnreadException ex)
        {
            if (ofFile == 0)
            {
                _passed++;
            }
            else
            {
                NotRead(path, $"it stopped reading as text after its first hits, which are given: {ex.Why}");
            }

            return false;
        }
        catch (Exception ex) when (!Handing && KnownCauses.FileFailure(ex))
        {
            NotRead(path, ex.Message);
            return false;
        }
        finally
        {
            _found += ofFile;
        }
    }

    /// <summary>What the search came to, every file read: the hits handed on, counted, and what it did not read of <paramref name="listing"/>.</summary>
    /// <param name="listing">The listing searched.</param>
    public AgentSearch Search(AgentListing listing) => new([], 0, _refused, _passed, _searched, listing, _unread, _firstUnread) { Found = _found, Taken = _taken };
}

/// <summary>A line given around a hit.</summary>
/// <param name="Line">Its line number, from 1.</param>
/// <param name="Text">The line.</param>
public sealed record AgentSearchLine(long Line, string Text);

/// <summary>
/// A file an opener handed to a reader stood at a place the read's own refusal refuses (<see cref="AgentFiles.OpenedOrRefused(IFileSystem, string, Func{string, AgentPolicyAnswer.Denied?})"/>):
/// nothing of it read, and why, as the refusal said it.
/// </summary>
/// <param name="denied">Why it was refused.</param>
public sealed class AgentReadRefusedException(AgentPolicyAnswer.Denied denied) : IOException(denied.Reason)
{
    /// <summary>Why it was refused.</summary>
    public AgentPolicyAnswer.Denied Denied { get; } = denied;
}
