using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// How the source files of a leg's tests are named: by their paths from where the tests start, with <c>/</c> between, so a
/// file is named alike whether a listing or a report names it, whole or not, and on every machine that lists the same
/// tests. The one owner of it, and of the units of the runners that are given files.
/// </summary>
/// <param name="files">The file system they are on.</param>
/// <param name="start">Where the tests start, whole.</param>
internal sealed class SourceFiles(IFileSystem files, string start)
{
    private readonly string _start = start;
    private readonly Lazy<string> _reached = new(() => Reached(files, start));

    /// <summary>The name of the file a runner names <paramref name="path"/>.</summary>
    /// <param name="path">The path as the runner writes it: whole, as a <c>file:</c> URI, or from where the tests start.</param>
    public string Name(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        // A runner names a file where its links lead, as Node's do, or where it was told of it.
        return PlatformPaths.RelativeAsWritten(_start, path, _start)
            ?? PlatformPaths.RelativeAsWritten(_reached.Value, path, _start)
            ?? Path.GetRelativePath(_reached.Value, Path.GetFullPath(PlatformPaths.AsAPath(path) ?? path, _start)).Replace(Path.DirectorySeparatorChar, '/');
    }

    /// <summary>A unit of each of the files at <paramref name="paths"/>, once, that its runner is given by its path as it wrote it.</summary>
    /// <param name="paths">The files, as the runner lists them.</param>
    public IReadOnlyList<TestUnit> Units(IEnumerable<string> paths)
        =>
        [
            .. paths.Select(path => (Name: Name(path), Path: path))
                .DistinctBy(file => file.Name, StringComparer.Ordinal)
                .Select(file => new TestUnit(file.Name, []) { Source = file.Name, Given = file.Path }),
        ];

    /// <summary>The unit a test of such a runner was listed in: its source file, named as <see cref="Name"/> names it.</summary>
    /// <param name="test">A test a report names, its source file named so.</param>
    public static IEnumerable<string> ListedAs(ReportedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        return test.Source is { } source ? [source] : [];
    }

    private static string Reached(IFileSystem files, string start)
    {
        try
        {
            return files.ResolveLinks(start);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return start;
        }
    }
}
