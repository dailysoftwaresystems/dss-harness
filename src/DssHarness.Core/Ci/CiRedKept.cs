using System.Globalization;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Ci;

/// <summary>
/// A red check as it is kept and digested: the one owner of where its job's log is kept, masked, and of what it digested to,
/// for a <c>ci-wait</c> step and for <c>read-ci-failures</c>.
/// </summary>
/// <param name="Log">The file its log is kept in, whole and masked; null where it is no job or its log was not read.</param>
/// <param name="Text">What that file holds; null with it.</param>
/// <param name="Digest">What it digested to (<see cref="CiDigest"/>); null where nothing of it holds anything a digest says.</param>
internal sealed record CiRedKept(string? Log, string? Text, ResultDigest? Digest)
{
    /// <summary>Keeps <paramref name="check"/>'s log in <paramref name="directory"/>, where it has one, and digests it.</summary>
    /// <param name="fileSystem">Writes the log.</param>
    /// <param name="directory">The directory it is kept in, made where a log is kept.</param>
    /// <param name="check">The red check.</param>
    /// <param name="mask">Masks what the log and its annotations say.</param>
    /// <param name="matchers">The configured matchers, which read a CI log as they read every log.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    public static CiRedKept Of(IFileSystem fileSystem, string directory, CiRedCheck check, Func<string, string> mask, IReadOnlyList<ProblemMatcher> matchers, CancellationToken cancellationToken)
    {
        string? kept = null;
        string? masked = null;

        // Named for its job and the job's id: two red jobs of one name - in two workflows, or named apart only by
        // case or by a character no path carries - would otherwise keep one file, each the other's log.
        if (check.Log is { } log && check.Check.JobId is { } jobId)
        {
            masked = mask(log);
            kept = Path.Combine(directory, $"{PhaseLogs.NameFor(check.Job ?? check.Check.Name)}.{jobId.ToString(CultureInfo.InvariantCulture)}{PhaseLogs.Extension}");
            fileSystem.CreateDirectory(directory);
            fileSystem.WriteAllTextAtomic(kept, masked, cancellationToken);
        }

        // Its annotations with a place first, then its kept log read by every form a CI log holds, each path placed against the
        // job's own workspace on its runner - so what is said of it starts from what failed, not from a page.
        return new CiRedKept(kept, masked, CiDigest.Of(masked, check.Annotations, check.Check.Repository, mask, matchers));
    }
}
