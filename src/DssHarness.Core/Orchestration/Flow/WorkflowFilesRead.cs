using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Results;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>One file a workflow's check read, as it was written.</summary>
/// <param name="Path">Where it lies: relative to the repository, with forward separators.</param>
/// <param name="Digest">The SHA-256 of its text.</param>
/// <param name="Defines">Whether it says the workflow's steps - its own definition's file, or a used workflow's -, and not a prompt, a schema or the configuration.</param>
public sealed record WorkflowFileRead(string Path, string Digest, bool Defines);

/// <summary>
/// Whether the files a run's workflow was read from are still as they were written: the one proof, asked where a run is taken
/// up, that parts a workflow someone changed from one this version of the tool only reads, or judges, in another way.
/// </summary>
internal static class WorkflowFilesRead
{
    /// <summary>
    /// Whether <paramref name="began"/> and <paramref name="now"/> were read from the same definition files, each written as it
    /// was: null files, of a run begun before they were kept, are never the same.
    /// </summary>
    /// <param name="began">The definition a run began with.</param>
    /// <param name="now">The repository's entry, as it reads now.</param>
    public static bool SameDefinition(WorkflowDefinition began, WorkflowDefinition now)
        => Defining(began) is { Count: > 0 } before && Defining(now) is { } after && before.SetEquals(after);

    private static HashSet<WorkflowFileRead>? Defining(WorkflowDefinition definition) => definition.FilesRead?.Where(file => file.Defines).ToHashSet();

    /// <summary>
    /// Whether every file the check of <paramref name="began"/> read stands in <paramref name="tree"/> as it was written: its
    /// definition's, those it names and the configuration.
    /// </summary>
    /// <param name="fileSystem">Reads them.</param>
    /// <param name="tree">The tree the workflow is declared in.</param>
    /// <param name="began">The definition a run began with.</param>
    public static bool AllAsWritten(IFileSystem fileSystem, string tree, WorkflowDefinition began)
        => began.FilesRead is { Count: > 0 } files && files.All(file =>
        {
            var path = Path.Combine(tree, file.Path);

            try
            {
                return fileSystem.IsFileOrUnlooked(path) && DigestOf(fileSystem.ReadAllText(path)) == file.Digest;
            }
            catch (Exception exception) when (KnownCauses.FileFailure(exception))
            {
                // A file the disk does not give is not proven to be as it was.
                return false;
            }
        });

    /// <summary>
    /// What two readings of the same definition files say differently: each key, with every step it differs on, the
    /// workflow's own keys first.
    /// </summary>
    /// <param name="began">The definition as the version that began the run read it.</param>
    /// <param name="now">The definition as this version reads it.</param>
    public static IReadOnlyList<string> ReadDifferently(WorkflowDefinition began, WorkflowDefinition now)
    {
        var (before, after) = (FlowResume.Compared(began), FlowResume.Compared(now));
        var said = Differing(before.Definition, after.Definition).ToList();
        var steps = new List<(string Key, string Step)>();

        for (var at = 0; at < Math.Max(before.Steps.Count, after.Steps.Count); at++)
        {
            // One step of the work: each step is compared with the one in its place.
            Work.Step();

            var (one, other) = (before.Steps.ElementAtOrDefault(at)?.Step, after.Steps.ElementAtOrDefault(at)?.Step);

            if (one is null || other is null || one.Name != other.Name)
            {
                // The two no longer stand step by step beside each other: which steps there are is itself what differs.
                return [.. said, "steps"];
            }

            steps.AddRange(Differing(one, other).Select(key => (key, one.Name)));
        }

        return [.. said, .. steps.GroupBy(found => found.Key, StringComparer.Ordinal).Select(key => $"{key.Key} (on {string.Join(", ", key.Select(found => found.Step).Distinct(StringComparer.Ordinal))})")];
    }

    private static IEnumerable<string> Differing<T>(T one, T other)
    {
        var (left, right) = (Members(one), Members(other));

        return left.Select(member => member.Key).Union(right.Select(member => member.Key), StringComparer.Ordinal)
            .Where(key => !JsonWalk.Same(left[key], right[key]));
    }

    private static JsonObject Members<T>(T value) => JsonDepth.ToNode(value, Written)!.AsObject();

    /// <summary>How a definition is written to be compared, at any depth.</summary>
    private static readonly JsonSerializerOptions Written = JsonDepth.Serializer(JsonStateFile.Options);

    /// <summary>The digest a file's text is kept by.</summary>
    /// <param name="text">The text, as the check read it.</param>
    public static string DigestOf(string text) => ShippedCopies.DigestOf(System.Text.Encoding.UTF8.GetBytes(text));
}
