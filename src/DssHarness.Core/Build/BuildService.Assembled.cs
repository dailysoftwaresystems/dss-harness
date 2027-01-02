using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Build;

/// <summary>What of a build is made of files that an assembler takes in, of which no compiler tells ninja: made again by the harness for each that changed.</summary>
public sealed partial class BuildService
{
    /// <summary>
    /// Each object that an earlier build in <paramref name="buildDirectory"/> made, and that is not of what a file its assembler took in holds now: removed ahead of the build, it is made again by it, and so is all that is made of it, as ninja makes what
    /// is gone.
    /// </summary>
    /// <param name="request">The leg's build.</param>
    /// <param name="buildDirectory">The build directory.</param>
    /// <param name="making">What this build has had made again.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    private async Task<IReadOnlyList<Doubt>> AssembledOtherwiseAsync(BuildRequest request, string buildDirectory, Making making, CancellationToken cancellationToken)
    {
        var kept = AssembledObjects.In(_fileSystem, buildDirectory);
        var held = await HeldByAsync(request, kept.Objects.Values.SelectMany(one => one.TakenIn.Keys), cancellationToken).ConfigureAwait(false);
        var doubted = new List<Doubt>();

        foreach (var (output, made) in kept.Objects.OrderBy(one => one.Key, StringComparer.Ordinal))
        {
            if (made.TakenIn.Where(one => held[one.Key] != one.Value).Select(one => one.Key).Order(StringComparer.Ordinal).FirstOrDefault() is { } changed && OutputStands(making, output))
            {
                doubted.Add(AssembledAgain(request, buildDirectory, output, made.Source, changed, known: true));
            }
        }

        return doubted;
    }

    /// <summary>
    /// What the build recorded that its objects read (<see cref="ReadDependenciesAsync"/>), now that it has run, with each object of an assembler's source held to what its assembler takes in; and whether any was removed, for the build phase to make again.
    /// </summary>
    private async Task<((NinjaDependencyReport? Report, string? Unreadable) Read, bool Again)> SettleAssembledAsync(
        BuildRequest request,
        string buildDirectory,
        IReadOnlyDictionary<string, string?> environment,
        Making making,
        CancellationToken cancellationToken)
    {
        var read = await ReadDependenciesAsync(request, buildDirectory, environment, cancellationToken).ConfigureAwait(false);

        if (read.Report is not { Skipped: null } report)
        {
            return (read, false);
        }

        try
        {
            var (doubted, never) = await AssembledSinceAsync(request, buildDirectory, report.Assembled, environment, making, cancellationToken).ConfigureAwait(false);

            Remove(request, buildDirectory, doubted, making);

            return ((report with { Unrecorded = report.Unrecorded.Concat(never).ToDictionary(StringComparer.Ordinal) }, null), doubted.Count > 0);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return ((null, $"what its assembler's sources take in could not be held to what was made of them: {ex.Message.TrimEnd('.')}"), false);
        }
    }

    /// <summary>
    /// Holds each object of an assembler's source, now that the build has run, to what its assembler takes in: which are not known to be made of what is there, for the build to make again, and which can never be, each with why as a clause. What the others
    /// are made of is kept for the next build.
    /// </summary>
    /// <remarks>
    /// One is of what is there where it stands as it stood when it was kept, and each file holds what it was kept to be of; or where its command makes the same object of what is there now, byte for byte, with nothing changed as it ran; or where the build made
    /// it between two readings of those files that say the same. No date says it: an object is dated as its assembler ends, and what that read can have been written since it did. Each is made again once at most, so the build ends.
    /// </remarks>
    /// <param name="request">The leg's build.</param>
    /// <param name="buildDirectory">The build directory.</param>
    /// <param name="read">What each takes in that ninja is not told of (<see cref="NinjaDependencyReport.Assembled"/>).</param>
    /// <param name="environment">What its phases are given.</param>
    /// <param name="making">What this build has had made again.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="IOException">What is kept could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not write it.</exception>
    private async Task<(IReadOnlyList<Doubt> Doubted, IReadOnlyDictionary<string, string> Never)> AssembledSinceAsync(
        BuildRequest request,
        string buildDirectory,
        IReadOnlyDictionary<string, AssembledRead> read,
        IReadOnlyDictionary<string, string?> environment,
        Making making,
        CancellationToken cancellationToken)
    {
        var before = AssembledObjects.In(_fileSystem, buildDirectory);
        var held = await HeldByAsync(request, read.Values.SelectMany(one => one.Files), cancellationToken).ConfigureAwait(false);
        var kept = new Dictionary<string, AssembledObject>(StringComparer.Ordinal);
        var doubted = new List<Doubt>();
        var never = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (name, one) in read)
        {
            if (SpeltPath.Whole(name, buildDirectory) is not { } output || AssembledObjects.Standing(_fileSystem, output) is not { } standing)
            {
                continue;
            }

            var takenIn = one.Files.Distinct(StringComparer.Ordinal).ToDictionary(file => file, file => held[file], StringComparer.Ordinal);
            var last = before.Of(_fileSystem, output);

            if (OtherThan(last?.TakenIn, takenIn) is null
                || (making.Assembled.TryGetValue(output, out var ahead) && OtherThan(ahead, takenIn) is null)
                || (await _dependencyCheck.MakesAsync(one, output, buildDirectory, request.ProgramDirectories, Said(request), environment, Told(request), cancellationToken).ConfigureAwait(false)
                    && OtherThan(await HeldByAsync(request, one.Files, cancellationToken).ConfigureAwait(false), takenIn) is null))
            {
                kept[output] = new(one.Source, standing.Written, standing.Length, takenIn);
                continue;
            }

            var changed = OtherThan(last?.TakenIn, takenIn)!;

            if (making.Assembled.TryAdd(output, takenIn) && AssembledAgain(request, buildDirectory, output, one.Source, changed, known: last is not null) is { Again: not null } again)
            {
                doubted.Add(again);
            }
            else
            {
                never[name] = $"takes in '{changed}', which is not as it was once the object is made, or the object is reached through a link";
            }
        }

        new AssembledObjects(kept).Keep(_fileSystem, request.TreeRoot, buildDirectory);

        return (doubted, never);
    }

    /// <summary>One file by which <paramref name="now"/> is not what <paramref name="then"/> was, or that nothing says of; null where they are the same, and all of it is known.</summary>
    private static string? OtherThan(IReadOnlyDictionary<string, string>? then, IReadOnlyDictionary<string, string> now)
        => now.Where(one => one.Value is BuildRecord.Absent or BuildRecord.Untold || then?.GetValueOrDefault(one.Key) != one.Value).Select(one => one.Key)
            .Concat(then?.Keys.Where(file => !now.ContainsKey(file)) ?? [])
            .Order(StringComparer.Ordinal).FirstOrDefault();

    private Task<IReadOnlyDictionary<string, string>> HeldByAsync(BuildRequest request, IEnumerable<string> files, CancellationToken cancellationToken)
        => BuildRecord.HeldAsync(_fileSystem, request.TreeRoot, files.Distinct(StringComparer.Ordinal), cancellationToken);

    /// <summary>What has <paramref name="output"/> made again for <paramref name="changed"/>, with the line of CMake's that has ninja do so.</summary>
    private Doubt AssembledAgain(BuildRequest request, string buildDirectory, string output, string source, string changed, bool known)
    {
        var comparison = PathCase.ComparisonOf(PathCase.In(_fileSystem, request.TreeRoot));
        var project = SpeltPath.Whole(request.Project.Path, request.TreeRoot) ?? request.TreeRoot;
        string In(string root, string file, string from) => SpeltPath.Holds(root, file, comparison) ? from + Below(root, file, comparison) : PathContainment.Forward(file);
        var canGo = PathContainment.IsBelow(buildDirectory, output, comparison) && UnfollowedFiles.LinkOnTheWay(_fileSystem, request.TreeRoot, output, itself: false) is null;

        return new Doubt(
            output,
            $"'{In(request.TreeRoot, changed, string.Empty)}', which its assembler takes in, is not {(known ? "as it was" : "known to be as it was")}",
            canGo ? [] : null)
        {
            Remedy = "no compiler tells ninja what an assembler takes in, and this in its CMakeLists.txt would: "
                + $"set_source_files_properties({In(project, source, string.Empty)} PROPERTIES OBJECT_DEPENDS \"{In(project, changed, "${CMAKE_SOURCE_DIR}/")}\")",
        };
    }
}
