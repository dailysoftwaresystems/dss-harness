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
    /// answers why one could not be read whole, or that there is none; <see langword="null"/> where all were.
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
    public static string? Read(IFileSystem files, ShardRun run, string pattern, SourceFiles sources, Action<ReportedTest> each, string? merged = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(each);

        string? unread = null;
        var read = 0;

        // What its runner merged the reports into repeats every test among them: no report of a process's own.
        string? merge = merged is null ? null : Path.GetFullPath(Path.Combine(run.Results, merged));

        // A test of a run given one file alone is of that file, where its report names none (ShardRun.Source).
        void Named(ReportedTest test) => each((test.Source ?? run.Source) is { } source ? test with { Source = sources.Name(source) } : test);

        try
        {
            var reports = run.Report is { } only
                ? new[] { only }.Where(files.FileExists)
                : files.EnumerateFiles(run.Results, recursive: true)
                    .Where(file => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(pattern, Path.GetFileName(file)))
                    .Where(file => merge is null || !PathContainment.IsInsideOrSame(merge, file, StringComparison.Ordinal))
                    .Order(StringComparer.Ordinal);

            foreach (var report in reports)
            {
                read++;

                try
                {
                    // Never through a link: what is read is what the run wrote in its own directory.
                    if (ResultFiles.ReadTests(() => UnfollowedFiles.OpenRead(files, run.Results, report), Named) is { } problem)
                    {
                        unread ??= $"its report '{Path.GetRelativePath(run.Results, report).Replace('\\', '/')}' could not be read whole: {problem}";
                    }
                }
                catch (Exception ex) when (ex is LinkOnTheWayException or IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    unread ??= $"its report '{Path.GetRelativePath(run.Results, report).Replace('\\', '/')}' could not be read: {ex.Message.TrimEnd('.')}";
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"its results directory could not be read: {ex.Message.TrimEnd('.')}";
        }

        return unread ?? (read == 0 ? "it wrote no report of the tests it ran" : null);
    }
}
