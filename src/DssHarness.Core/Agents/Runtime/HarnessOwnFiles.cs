using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// The harness's own files below a directory a tool searches or lists: those of its configuration and workflows
/// (<see cref="HarnessLayout.DirectoryName"/>) and of its state (<see cref="HarnessLayout.StatePaths"/>), under each tree the
/// agent touches. A search from above them is a question about the project, whose answer they would bury - on a small one
/// they are nine files of ten - so it leaves them out and says so in one line (<see cref="Note"/>), with the path that
/// reaches them; a search of a directory inside one of them holds none below it, and leaves nothing of it out, nor does one
/// of a file by its own path, whatever file it is.
/// </summary>
internal sealed class HarnessOwnFiles
{
    private readonly StringComparison _comparison;
    private readonly IReadOnlyList<string> _below;
    private readonly HashSet<string> _met = new(StringComparer.Ordinal);

    private HarnessOwnFiles(IReadOnlyList<string> below, StringComparison comparison) => (_below, _comparison) = (below, comparison);

    /// <summary>How many files were left out.</summary>
    public int Count { get; private set; }

    /// <summary>What an answer that took no other file says, in place of what it says where nothing at all was taken.</summary>
    public const string NoOther = "no file but the harness's own is taken";

    /// <summary>The harness's own places below <paramref name="searched"/>, none of their files met yet: none where it is a file, so a file named is searched whatever it is.</summary>
    /// <param name="ground">The agent's ground: the trees it touches, and the harness's state under each.</param>
    /// <param name="searched">What the call names, absolute: the directory searched or listed, or the one file searched.</param>
    /// <param name="comparison">How the platform compares paths.</param>
    public static HarnessOwnFiles Below(AgentPolicyGround ground, string searched, StringComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentNullException.ThrowIfNull(searched);

        var below = new List<string>();

        // The configuration directory first, so what the state keeps inside it is that one place's.
        foreach (var place in (ground.Trees ?? ground.Roots(comparison)).Select(tree => Path.Combine(tree, HarnessLayout.DirectoryName)).Concat(ground.StateDirectories))
        {
            if (AgentPolicy.Beneath(searched, place, comparison) is { } relative && !below.Any(held => Holds(held, relative, comparison)))
            {
                below.Add(relative);
            }
        }

        return new HarnessOwnFiles(below, comparison);
    }

    /// <summary>Whether <paramref name="path"/> is one of the harness's own; counted as left out where it is.</summary>
    /// <param name="path">A file's path relative to the directory, with forward separators.</param>
    public bool LeavesOut(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (_below.FirstOrDefault(place => Holds(place, path, _comparison)) is not { } own)
        {
            return false;
        }

        Count++;
        _met.Add(own);
        return true;
    }

    /// <summary>The one line that says how many files were left out and the path that reaches them; null where none was.</summary>
    /// <param name="said">How a place is said, from its path relative to the directory.</param>
    public string? Note(Func<string, string> said)
    {
        ArgumentNullException.ThrowIfNull(said);

        return Count == 0 ? null
            : $"[{ReportText.Counted(Count, "file")} of the harness's own left out: path {string.Join(" or ", _below.Where(_met.Contains).Select(place => $"'{said(place)}'"))} reaches them]";
    }

    private static bool Holds(string place, string path, StringComparison comparison)
        => path.StartsWith(place, comparison) && (path.Length == place.Length || path[place.Length] == '/');
}
