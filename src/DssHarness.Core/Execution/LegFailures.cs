using DssHarness.Core.Results;

namespace DssHarness.Core.Execution;

/// <summary>
/// The one owner of which failures of a leg's digest are of a red test its line names: a test is named by the runner's id, or by its class and its name, as the run's reports spell it.
/// </summary>
public static class LegFailures
{
    /// <summary>One failure of a leg's digest.</summary>
    /// <param name="Index">Its place in <see cref="ResultDigest.Failures"/>.</param>
    /// <param name="Failure">What the digest says of it.</param>
    public readonly record struct Found(int Index, TestFailure Failure);

    /// <summary>
    /// The failures <paramref name="line"/>'s digest holds, by every name a red test may be given there, each name's in the digest's order; empty where the line holds no digest. One pass over them, read
    /// once for all the leg's tests.
    /// </summary>
    /// <param name="line">The leg's line; null where it has none.</param>
    public static IReadOnlyDictionary<string, IReadOnlyList<Found>> ByName(LedgerLine? line)
    {
        var named = new Dictionary<string, IReadOnlyList<Found>>(StringComparer.Ordinal);
        var failures = line?.Digest?.Failures ?? [];

        for (var at = 0; at < failures.Count; at++)
        {
            var failure = failures[at];
            var joined = failure.Name is { } name ? failure.Class is { } owner ? $"{owner}.{name}" : name : failure.Id;

            Add(failure.Id);

            if (!string.Equals(joined, failure.Id, StringComparison.Ordinal))
            {
                Add(joined);
            }

            void Add(string given)
            {
                if (!named.TryGetValue(given, out var found))
                {
                    named[given] = found = new List<Found>();
                }

                ((List<Found>)found).Add(new Found(at, failure));
            }
        }

        return named;
    }
}
