using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;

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
            ?? PathContainment.Forward(Path.GetRelativePath(_reached.Value, Path.GetFullPath(PlatformPaths.AsAPath(path) ?? path, _start)));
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

    /// <summary>
    /// Every name a unit's file may have that holds the file at <paramref name="path"/> - from the tree's root, with
    /// <c>/</c> between - where the leg's tests start in <paramref name="startsIn"/> (<see cref="TestListing.StartsIn"/>): the
    /// path below that folder, and none where the file is outside it; where that is not known, the path whole and each end
    /// of it after a <c>/</c>, every folder they may start in - more, never fewer. The one rule a unit's file is held to a
    /// test's by.
    /// </summary>
    /// <param name="path">A test's file, from the tree's root.</param>
    /// <param name="startsIn">The folder of the tree the leg's tests start in, empty for its root; <see langword="null"/> where it is not known.</param>
    public static IEnumerable<string> Holders(string path, string? startsIn)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (startsIn is not null)
        {
            return startsIn.Length == 0 ? [path]
                : path.StartsWith(startsIn + "/", StringComparison.Ordinal) ? [path[(startsIn.Length + 1)..]]
                : [];
        }

        return Ends(path);

        static IEnumerable<string> Ends(string path)
        {
            for (var from = 0; from < path.Length;)
            {
                yield return path[from..];

                var slash = path.IndexOf('/', from);

                if (slash < 0)
                {
                    yield break;
                }

                from = slash + 1;
            }
        }
    }

    /// <summary>
    /// The units of <paramref name="listing"/> of a runner whose units are files that hold <paramref name="test"/>: those
    /// whose files hold one of the files that declare the type that runs it, or its own where no type does
    /// (<see cref="Holders"/>). None where it is declared in a file no unit is, which the selection says as a doubt.
    /// </summary>
    /// <param name="listing">What the strategy listed.</param>
    /// <param name="test">A test the codebase graph says a change reaches.</param>
    public static IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(test);

        return OfAny(listing, test.Files.Count > 0 ? test.Files : [test.Path]);
    }

    /// <summary>The units of <paramref name="listing"/> whose files hold one of <paramref name="files"/>, each once.</summary>
    /// <param name="listing">What the strategy listed.</param>
    /// <param name="files">Files, from the tree's root, with <c>/</c> between.</param>
    public static IEnumerable<TestUnit> OfAny(TestListing listing, IEnumerable<string> files)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(files);

        return files.SelectMany(file => ListingIndex.OfFile(listing, file)).Distinct<TestUnit>(ReferenceEqualityComparer.Instance);
    }

    /// <summary>
    /// The units of <paramref name="listing"/>, of a runner whose units are files, that name no file: whatever the test, which
    /// of them holds it is not told (<see cref="ITestShardStrategy.MayHold"/>). A step for each unit (<see cref="Work.Step"/>).
    /// </summary>
    /// <param name="listing">What the strategy listed.</param>
    public static IEnumerable<UntoldUnit> MayHold(TestListing listing)
    {
        ArgumentNullException.ThrowIfNull(listing);

        return listing.Units
            .Where(unit =>
            {
                Work.Step();

                return unit.Sources.Count == 0;
            })
            .Select(unit => new UntoldUnit(unit, "the listing does not name the file of each test of theirs, which would tell it"));
    }

    /// <summary>
    /// Where <paramref name="start"/> leads, its links followed: as spelt where they cannot be, but never past a place the
    /// walk could not see past (<see cref="UntoldPathException"/>), which is raised - a file named from a start it cannot
    /// tell would name another unit's, and the tests reached would be told wrong.
    /// </summary>
    private static string Reached(IFileSystem files, string start)
    {
        try
        {
            return files.ResolveLinks(start);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return start;
        }
    }
}
