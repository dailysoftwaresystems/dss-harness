using System.Collections.Concurrent;
using System.Globalization;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>
/// What stands of a row's work as one of its waits meets <see cref="TestBound.Hang"/>, said with it: a run that did not end
/// is told by its records and by what still runs, for the machine it did not end on is seldom at hand.
/// </summary>
internal static class TestStands
{
    /// <summary>How many of the last lines of a run's event log are said.</summary>
    private const int LastEvents = 8;

    /// <summary>What says each part of what stands, by the id of the test under way.</summary>
    private static readonly ConcurrentDictionary<string, ConcurrentQueue<Func<string>>> Kept = new(StringComparer.Ordinal);

    /// <summary>Has every wait of the test under way that meets its bound say the orchestrators' runs of <paramref name="main"/> as they then stand.</summary>
    public static void KeepRunsOf(HarnessFactory harness, string main) => Keep(() => RunsOf(harness, main));

    /// <summary>Has every wait of the test under way that meets its bound say what <paramref name="says"/> then answers.</summary>
    public static void Keep(Func<string> says)
    {
        if (TestContext.Current.Test?.UniqueID is { } test)
        {
            Kept.GetOrAdd(test, _ => []).Enqueue(says);
        }
    }

    /// <summary>What stands of the test under way, each part on lines of its own: nothing where it kept none.</summary>
    public static string Said()
        => TestContext.Current.Test?.UniqueID is { } test && Kept.TryGetValue(test, out var says)
            ? string.Concat(says.Select(say => "\n" + Told(say)))
            : string.Empty;

    /// <summary>Forgets what the test <paramref name="test"/> kept, once it has ended.</summary>
    public static void Ended(string test) => Kept.TryRemove(test, out _);

    /// <summary>What <paramref name="say"/> answers, or what kept it from answering: never a failure in the place of the wait's own.</summary>
    private static string Told(Func<string> say)
    {
        try
        {
            return say();
        }
        catch (Exception ex)
        {
            return $"not told: {ex.GetType().Name}: {ex.Message}";
        }
    }

    private static string RunsOf(HarnessFactory harness, string main)
    {
        var root = Path.Combine(main, HarnessLayout.OrchestratorsDirectoryName);
        var lines = new List<string>
        {
            string.Create(CultureInfo.InvariantCulture, $"thread pool: {ThreadPool.ThreadCount} threads, {ThreadPool.PendingWorkItemCount} waiting"),
        };

        foreach (var name in Directory.Exists(root) ? Directory.GetDirectories(root).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray() : [])
        {
            var layout = OrchestratorLayout.Of(new HarnessLayout(main, main), name!);

            lines.Add($"run '{name}': " + Told(() => harness.OrchestrationStore.ReadSpeltFlow(layout) is { } flow
                ? $"{flow.Status}; {string.Join(", ", flow.Steps.Select(step => $"{step.Instance} {step.State}"))}"
                : "no state"));
            lines.Add(Told(() => string.Join('\n', LastOf(layout.EventsFile))));
        }

        lines.Add("processes this one started that run: " + Told(() =>
        {
            using var most = new CancellationTokenSource(TestBound.Hang.Span);
            var table = harness.ProcessTable.ReadAsync(most.Token).GetAwaiter().GetResult();

            // Each with its own, and by the words it was started with: what one that hangs is at.
            var children = table.Processes.Where(process => process.ParentId is not null).ToLookup(process => process.ParentId!.Value);

            return string.Join(", ", DssHarness.Core.Walks.Walk.Visit(children[Environment.ProcessId], process => process.Id, process => children[process.Id])
                .Select(process => $"{process.Name} {process.Id.ToString(CultureInfo.InvariantCulture)}{(process.ParentId == Environment.ProcessId ? string.Empty : $" of {process.ParentId?.ToString(CultureInfo.InvariantCulture)}")} since {process.StartedUtc:HH:mm:ss}{(process.CommandLine is { } words ? $" '{words}'" : string.Empty)}"));
        }));

        return string.Join('\n', lines);
    }

    /// <summary>The last lines of <paramref name="file"/>, which its writer may hold open.</summary>
    private static IEnumerable<string> LastOf(string file)
    {
        using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));

        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).TakeLast(LastEvents);
    }
}
