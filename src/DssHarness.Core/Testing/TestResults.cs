using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Testing;

/// <summary>
/// The structured results a test invocation declared, read where they are: one owner of what <c>test.results</c> names
/// and of the directory it names it in. Each run of an invocation has a results directory of its own,
/// <c>{resultsDir}</c> - inside the leg's records of the run, made empty before the runner starts - which its args point
/// its runner at and its <c>results</c> name paths under, so a file read there is that run's and never an earlier one's.
/// Where the invocation does not pass, each named file - a TRX, a JUnit XML, Dart's JSON stream, a SARIF log, by its own
/// shape and never by its name - is read as a stream, never through a link, masked as the phase's log is, and digested
/// with every other into the typed diagnostics and failures the leg's entry carries, the phase's log read beside them
/// for what they lack (<see cref="PhaseDigest"/>) - and so a shard's own report, where it takes the place of what its runner
/// prints, whose failures its log does not say. Nothing is copied and nothing is
/// refused: the verdict is already reached, and what a path could not give is said in the digest's unparsed lines - a
/// path naming nothing may mean the failure came before it was written, and a file no form owns is a line to fix.
/// </summary>
public static class TestResults
{
    /// <summary>What the leg's records of a run call the directories its test runs write their results into: <c>results</c>, one per phase below it.</summary>
    public const string DirectoryName = "results";

    /// <summary>
    /// The results directory of the test phase <paramref name="phase"/> of leg <paramref name="leg"/> in the run whose
    /// directory is <paramref name="runDirectory"/>: <c>&lt;run&gt;/&lt;leg&gt;/results/&lt;phase&gt;</c>, as that run's
    /// machine spells it.
    /// </summary>
    /// <param name="runDirectory">The run's own directory.</param>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <param name="phase">The test phase, as its log is named for it.</param>
    public static string DirectoryFor(string runDirectory, string leg, string phase)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);
        ArgumentException.ThrowIfNullOrWhiteSpace(phase);

        return new LegRecords(runDirectory, leg).Under(DirectoryName, PhaseLogs.NameFor(phase));
    }

    /// <summary>
    /// Makes <paramref name="directory"/> the empty results directory a run of a test invocation starts with: whatever an
    /// earlier run of the same phase left there removed, and the directory made - before the runner starts, so nothing it
    /// does not write this run is ever read as its. A runner inside the isolation writes there and may leave a link, so it is removed and made
    /// through none.
    /// </summary>
    /// <param name="fileSystem">The file system the run's records are on.</param>
    /// <param name="root">A directory above it that no work of the leg's writes, made where it is not there: the leg's records.</param>
    /// <param name="directory">The run's results directory.</param>
    /// <exception cref="LinkOnTheWayException">A link stands on the way to it from <paramref name="root"/>.</exception>
    public static void MakeEmpty(IFileSystem fileSystem, string root, string directory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        UnfollowedFiles.MakeRoot(fileSystem, root);
        UnfollowedFiles.DeleteDirectory(fileSystem, root, directory);
        UnfollowedFiles.CreateDirectory(fileSystem, root, directory);
    }

    /// <summary>
    /// Has the isolation the leg's work holds, where it holds one, let what is started until the answer is disposed write <paramref name="directory"/>,
    /// the results directory of the phase under way (<see cref="PhaseIsolation.Writing"/>): the one place of the run's records any of the leg's work
    /// writes, and no longer than its own phase - no other phase's, no other leg's, and none of the logs, which the tool writes itself.
    /// </summary>
    /// <param name="fileSystem">The file system the run's records are on.</param>
    /// <param name="root">The directory above it that no work of the leg's writes.</param>
    /// <param name="directory">The phase's results directory.</param>
    public static IDisposable Written(IFileSystem fileSystem, string root, string directory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        // There before anything is started with it to write: what is asked of the tests before the phase makes it empty is started so too.
        if (PhaseIsolation.Current is not null)
        {
            UnfollowedFiles.MakeRoot(fileSystem, root);
            UnfollowedFiles.CreateDirectory(fileSystem, root, directory);
        }

        var writing = PhaseIsolation.Writing(Path.Combine(fileSystem.ResolveLinks(root), Path.GetRelativePath(root, directory)), Led);

        return PhaseIsolation.Current is null ? writing : new Closing(writing, Close);

        // What the phase left is evidence once it ended: no later work writes it, whatever access list the phase's own work gave what it made there.
        void Close()
        {
            using var whole = PhaseIsolation.Leave();

            UnfollowedFiles.CloseToContainers(fileSystem, root, directory, below: true, CancellationToken.None);
        }

        // Asked outside the work's own view of the machine, as every root it writes is (IsolationProfile.LedAway).
        string? Led()
        {
            using var whole = PhaseIsolation.Leave();

            return UnfollowedFiles.LinkOnTheWay(fileSystem, root, directory, itself: true) is { } link
                ? $"'{link}' is a link where the leg's tests write their results, and what a link there leads to is not theirs to write"
                : null;
        }
    }

    /// <summary>Ends what lets the phase's work write its results, and then closes them.</summary>
    private sealed class Closing(IDisposable writing, Action close) : IDisposable
    {
        private Action? _close = close;

        /// <inheritdoc/>
        public void Dispose()
        {
            writing.Dispose();
            Interlocked.Exchange(ref _close, null)?.Invoke();
        }
    }

    /// <summary>
    /// Reads what <paramref name="declared"/> names under <paramref name="resultsDirectory"/> into
    /// <paramref name="into"/>: every file that reads - each file's findings gathered with every other's before the
    /// digest is made, so its counts are over all of them, a case's own output read by <paramref name="parsers"/>
    /// (<see cref="ResultFiles.Read"/>) - and what every path could not give said beside them, all of it masked through
    /// <paramref name="mask"/> as it is gathered; and so each of <paramref name="own"/> beside them, the run's own report,
    /// each file once. Answers whether anything was read or said; false where nothing was declared and the run has no
    /// report of its own.
    /// </summary>
    /// <param name="fileSystem">The file system the files are read on.</param>
    /// <param name="declared">The declared paths, as the invocation names them, relative to the results directory - <c>{resultsDir}</c> among the names they use.</param>
    /// <param name="paths">The leg's paths, the placeholders' own.</param>
    /// <param name="root">The directory above it that no work of the leg's writes, which each file is read from down through no link: the leg's records.</param>
    /// <param name="resultsDirectory">The run's results directory, the root the paths are read under and no link is followed beneath.</param>
    /// <param name="parsers">The parsers chosen for the phase, which read what a case's own test printed.</param>
    /// <param name="into">Gathers what the files hold.</param>
    /// <param name="mask">The mask the phase's log is written through; null where it is written through none.</param>
    /// <param name="own">
    /// The run's own reports, by their paths below <paramref name="resultsDirectory"/>: what a shard's runner was given to
    /// write in place of what it prints (<see cref="Shards.ITestShardStrategy.PrintsItsSummary"/>), whose failures its log
    /// does not say. One the run did not write is passed by: its shard's verdict says so.
    /// </param>
    /// <param name="folder">What a file is named by in the folder of the test application that wrote it (<see cref="DeclaredFiles.Find"/>); none where each writes to the directory itself.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    public static bool Read(
        IFileSystem fileSystem,
        IReadOnlyList<string>? declared,
        LegPaths paths,
        string root,
        string resultsDirectory,
        IReadOnlyList<IResultParser> parsers,
        ResultDigest.Gathering into,
        ILineMask? mask,
        IReadOnlyList<string>? own = null,
        Func<string, string?>? folder = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(resultsDirectory);
        ArgumentNullException.ThrowIfNull(parsers);
        ArgumentNullException.ThrowIfNull(into);

        if (declared is not { Count: > 0 } && own is not { Count: > 0 })
        {
            return false;
        }

        var found = declared is { Count: > 0 }
            ? DeclaredFiles.Find(fileSystem, declared, paths, resultsDirectory, resultsDirectory, "test.results", folder)
            : new DeclaredFiles([], [], [], [], []);
        var gathering = into.Through(mask);
        var said = 0;

        void Say(string line)
        {
            gathering.Unparsed(line);
            said++;
        }

        foreach (var entry in found.NamedNothing)
        {
            Say($"results: '{entry}' named no file");
        }

        foreach (var link in found.Links)
        {
            Say($"results: '{link}' is a link, never read through");
        }

        foreach (var unreadable in found.Unreadable)
        {
            Say($"results: '{unreadable}' could not be read");
        }

        foreach (var directory in found.UnreadableDirectories)
        {
            Say($"results: the directory '{directory}' could not be read");
        }

        foreach (var name in found.Unnamed)
        {
            Say($"results: '{name.Path}' is no path a pattern reads ({name.Cause}), so whether an entry names it cannot be asked");
        }

        var read = 0;
        var files = new List<string>(found.Files);
        var named = new HashSet<string>(found.Files, StringComparer.Ordinal);

        // The run's own report, where the declared paths did not name it already, and where it wrote one.
        foreach (var report in own ?? [])
        {
            var relative = PathContainment.Forward(Path.GetRelativePath(resultsDirectory, report));

            if (fileSystem.IsFileOrUnlooked(report) && named.Add(relative))
            {
                files.Add(relative);
            }
        }

        foreach (var relative in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var file = Path.Combine(resultsDirectory, relative);

            try
            {
                if (ResultFiles.Read(() => UnfollowedFiles.OpenRead(fileSystem, root, file), gathering, parsers) is { } problem)
                {
                    Say($"results: '{relative}': {problem}");
                }

                read++;
            }
            catch (LinkOnTheWayException)
            {
                Say($"results: '{relative}' is a link, never read through");
            }
            catch (Exception unreadable) when (KnownCauses.FileFailure(unreadable) || unreadable is NotSupportedException)
            {
                Say($"results: '{relative}' could not be read");
            }
        }

        return read > 0 || said > 0;
    }
}
