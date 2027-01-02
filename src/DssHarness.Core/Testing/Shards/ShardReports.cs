using System.Text.Json;
using System.Xml;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// Where a shard's report of each test goes: under its run's own results directory, whether the leg's command already
/// writes it there or the strategy adds it. The one owner of telling which, and of reading it back.
/// </summary>
internal static class ShardReports
{
    /// <summary>
    /// Why a report written to <paramref name="path"/> cannot be each shard's own, to end a sentence that names the leg's
    /// tests, or <see langword="null"/> where it is under the results directory, which is.
    /// </summary>
    /// <param name="tests">The leg's tests, whose command names the path.</param>
    /// <param name="path">What its command names.</param>
    /// <param name="from">What a relative one is read against; where the tests start, where left out.</param>
    public static string? Apart(SplitTests tests, string path, string? from = null)
        => PathContainment.IsInsideOrSame(tests.Results, At(tests, path, from), StringComparison.Ordinal)
            ? null
            : $"its args write a report to '{path}', where each shard would write over the others': name it "
                + "under '{resultsDir}', which is each shard's own";

    /// <summary>Where the report a command writes to <paramref name="path"/> is, whole.</summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="path">What the command names.</param>
    /// <param name="from">What a relative one is read against; where the tests start, where left out.</param>
    public static string At(SplitTests tests, string path, string? from = null)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return Path.GetFullPath(path, Path.GetFullPath(from ?? tests.Start, tests.Start));
    }

    /// <summary>
    /// Tells <paramref name="each"/> every test the reports of <paramref name="run"/> name, in the order of their paths, and
    /// answers why one could not be read whole, or that there is none - a results directory the run's own work removed, or
    /// put a file in the place of, holds none; <see langword="null"/> where all were. What the harness met reading them is no report the run wrote
    /// that could not be read whole, and is raised (<see cref="Unread"/>).
    /// </summary>
    /// <param name="files">The file system they are on.</param>
    /// <param name="run">The run, ended.</param>
    /// <param name="pattern">
    /// Which files of its results directory are reports, where the run says no one file: <c>*</c>, with an extension or none.
    /// </param>
    /// <param name="sources">Names the source file of each test.</param>
    /// <param name="each">Told each test.</param>
    /// <param name="merged">
    /// The folder under the run's results directory that holds a merge of its reports
    /// (<see cref="ITestShardStrategy.MergedReports"/>), which repeats them and is read of none; <see langword="null"/>
    /// where there is none.
    /// </param>
    /// <exception cref="HarnessException">
    /// A report, or the results directory, could not be looked at or read: in the code the one owner of a failure in a
    /// leg's place gives it (<see cref="Unread"/>).
    /// </exception>
    public static string? Read(IFileSystem files, ShardRun run, string pattern, SourceFiles sources, Action<ReportedTest> each, string? merged = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(each);

        string? unread = null;
        var read = 0;

        // A test of a run given one file alone is of that file, where its report names none (ShardRun.Source).
        void Named(ReportedTest test) => each((test.Source ?? run.Source) is { } source ? test with { Source = sources.Name(source) } : test);

        try
        {
            foreach (var report in FilesOf(files, run, pattern, merged))
            {
                read++;

                try
                {
                    // Never through a link: what is read is what the run wrote in its own directory.
                    if (ResultFiles.ReadTests(() => UnfollowedFiles.OpenRead(files, run.Root, report), Named) is { } problem)
                    {
                        unread ??= $"its report '{PathContainment.Forward(Path.GetRelativePath(run.Results, report))}' could not be read whole: {problem}";
                    }
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex))
                {
                    throw Unread(ex, report);
                }
                catch (NotSupportedException ex)
                {
                    // A name the run wrote that this platform opens nothing by: the run's report, which could not be read.
                    unread ??= $"its report '{PathContainment.Forward(Path.GetRelativePath(run.Results, report))}' could not be read: {ex.Message.TrimEnd('.')}";
                }
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw Unread(ex, run.Results);
        }

        return unread ?? (read == 0 ? "it wrote no report of the tests it ran" : null);
    }

    /// <summary>
    /// Why what the report at <paramref name="path"/> says of its run, beside its tests, is not read, as a clause, where it is
    /// not of the form its runner writes; <see langword="null"/> where <paramref name="read"/> read it. Read as
    /// <see cref="Read"/> reads one: never through a link in its place.
    /// </summary>
    /// <param name="files">The file system it is on.</param>
    /// <param name="root">The directory above it that no work of the leg's writes (<see cref="SplitTests.Root"/>).</param>
    /// <param name="path">The report, whole; <see langword="null"/> where the run names no one file.</param>
    /// <param name="read">Reads it.</param>
    /// <exception cref="HarnessException">It could not be looked at or read (<see cref="Unread"/>).</exception>
    internal static string? SaysOfItsRun(IFileSystem files, string root, string? path, Action<Stream> read)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(read);

        if (path is null)
        {
            return "no one file is its report, so what that says of its run is not read";
        }

        try
        {
            using var stream = UnfollowedFiles.OpenRead(files, root, path);

            read(stream);

            return null;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // Not the harness's failure: the run, or its tests, took it away or never wrote it.
            return "its report is not there, so what that says of its run is not read";
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw Unread(ex, path);
        }
        catch (Exception ex) when (ex is XmlException or JsonException)
        {
            return $"what its report says of its run could not be read: {ex.Message.TrimEnd('.')}";
        }
    }

    /// <summary>
    /// The reports of <paramref name="run"/>, whole, in the order of their paths, each looked for as they are read: the one rule
    /// of which files of a run's results directory are its reports of each test (<see cref="Read"/>).
    /// </summary>
    /// <param name="files">The file system they are on.</param>
    /// <param name="run">The run, ended.</param>
    /// <param name="pattern">Which files of its results directory are reports, where the run says no one file.</param>
    /// <param name="merged">The folder that holds a merge of them, which repeats them; <see langword="null"/> where there is none.</param>
    internal static IEnumerable<string> FilesOf(IFileSystem files, ShardRun run, string pattern, string? merged)
    {
        if (run.Report is { } only)
        {
            // A file that could not be looked at is no report the run did not write.
            return files.IsFile(only, out var unlooked) ? [only] : unlooked is null ? [] : throw Unread(unlooked, only);
        }

        // What its runner merged the reports into repeats every test among them: no report of a process's own.
        string? merge = merged is null ? null : Path.GetFullPath(Path.Combine(run.Results, merged));

        // A results directory the run's own work removed, or put a file in the place of, holds no report it wrote.
        return files.KindOf(run.Results) is PathKind.None or PathKind.File
            ? []
            : files.EnumerateFiles(run.Results, recursive: true)
                .Where(file => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(pattern, Path.GetFileName(file)))
                .Where(file => merge is null || !PathContainment.IsInsideOrSame(merge, file, StringComparison.Ordinal))
                .Order(StringComparer.Ordinal);
    }

    /// <summary>The reports of <paramref name="run"/> (<see cref="FilesOf"/>), as <paramref name="strategy"/> names them.</summary>
    /// <exception cref="HarnessException">Its results directory could not be looked at (<see cref="Unread"/>).</exception>
    internal static IReadOnlyList<string> Of(IFileSystem files, ShardRun run, ITestShardStrategy strategy)
    {
        try
        {
            return [.. FilesOf(files, run, strategy.Reports, strategy.MergedReports)];
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw Unread(ex, run.Results);
        }
    }

    /// <summary>
    /// What a report of a leg's tests at <paramref name="path"/>, or the results directory it is under, that could not be
    /// looked at or read comes to: a link on its way (<see cref="LinkOnTheWayException"/>), which no report is read
    /// through, is the leg's own work, the leg failing; anything else - another program's hold, a right this account lacks,
    /// a full disk - a file failure the harness met, in its own code: through the one owner of a failure in a leg's place
    /// (<see cref="KnownCauses.InALegsPlace"/>), never a report the run wrote that could not be read whole. The one rule of
    /// every reader of a leg's reports - each shard's, the whole command's and one process's.
    /// </summary>
    /// <param name="met">What the look or the read met.</param>
    /// <param name="path">The report or the results directory, whole.</param>
    internal static HarnessException Unread(Exception met, string path)
        => KnownCauses.InALegsPlace(met, why => $"What a run of the leg's tests wrote at '{path}' could not be read: {why}");
}
