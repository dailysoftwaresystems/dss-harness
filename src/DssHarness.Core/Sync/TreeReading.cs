using DssHarness.Core.Execution;
using DssHarness.Core.Output;

namespace DssHarness.Core.Sync;

/// <summary>
/// What one reading of a tree read: the tree, the commit its HEAD named, and how many of the paths a sync of it carries
/// git calls changed - what every copy made from the reading holds, and what a leg on one of them says it tested.
/// </summary>
/// <param name="Tree">The tree, as the run names it.</param>
/// <param name="Commit">The commit its HEAD named; <see langword="null"/> where it named none yet.</param>
/// <param name="UncommittedChanges">
/// How many paths git's status called changed - modified, staged, deleted or untracked - that a sync does not withhold.
/// </param>
public sealed record TreeReading(string Tree, string? Commit, int UncommittedChanges)
{
    /// <summary>What a run says once it has read the tree: <c>'&lt;tree&gt;' was read at commit &lt;12&gt; with N uncommitted change(s)</c>.</summary>
    public string Said => $"'{Tree}' was read {At(Commit, UncommittedChanges)}";

    /// <summary>What a copy made from this reading by <paramref name="run"/> records of it.</summary>
    /// <param name="run">The run that read it, or <see langword="null"/> for a command that keeps no run.</param>
    public CopyReading By(RunId? run) => new(run?.Value, Commit, UncommittedChanges);

    /// <summary>
    /// Where a reading stood: <c>at commit &lt;12&gt;</c> - or <c>at &lt;12&gt;</c>, where the word is said already -
    /// with <c>with N uncommitted change(s)</c> after it where there were any, or <c>with no commit yet</c>. One spelling,
    /// for the line a run says and for each leg's.
    /// </summary>
    /// <param name="commit">The commit, or <see langword="null"/> for none yet.</param>
    /// <param name="uncommittedChanges">How many paths git called changed.</param>
    /// <param name="named">Whether the commit is named as one, as the line a run says names it; a leg's says the tree's.</param>
    internal static string At(string? commit, int uncommittedChanges, bool named = true)
        => commit is null
            ? "with no commit yet"
            : $"at {(named ? "commit " : string.Empty)}{ReportText.Commit(commit)}"
                + (uncommittedChanges > 0 ? $" with {ReportText.Counted(uncommittedChanges, "uncommitted change")}" : string.Empty);
}

/// <summary>
/// Which reading a copy holds, as its marker records it once a sync of it finishes: the run that read the tree, the
/// commit and the count of uncommitted changes. Spelt <c>readBy</c>, <c>commit</c> and <c>uncommittedChanges</c>
/// wherever it is written - the marker, a host's answer, a leg's <c>tree</c> - so one reading is spelt one way.
/// </summary>
/// <param name="ReadBy">The run whose reading it is; <see langword="null"/> where the sync kept no run - the sync command.</param>
/// <param name="Commit">The commit the tree's HEAD named; <see langword="null"/> where it named none yet.</param>
/// <param name="UncommittedChanges">How many paths git called changed, as <see cref="TreeReading"/> counts them.</param>
public sealed record CopyReading(string? ReadBy, string? Commit, int UncommittedChanges)
{
    /// <summary>Whether this is the reading <paramref name="run"/> made: a copy holding another's is no tree that run read.</summary>
    /// <param name="run">The run.</param>
    public bool IsBy(RunId run)
    {
        ArgumentNullException.ThrowIfNull(run);

        return string.Equals(ReadBy, run.Value, StringComparison.Ordinal);
    }

    /// <summary>
    /// What a leg on the copy says it tested: <c>tree read at &lt;12&gt;</c> for the reading of its own run, and
    /// <c>tree staged at &lt;12&gt; by run &lt;id&gt;</c> for what a run on what is staged found there.
    /// </summary>
    /// <param name="staged">Whether the leg ran on what was staged, finding this there, rather than reading it itself.</param>
    public string Said(bool staged)
        => staged
            ? $"tree staged {TreeReading.At(Commit, UncommittedChanges, named: false)}" + (ReadBy is { } run ? $" by {RunLine.Message(run)}" : string.Empty)
            : $"tree read {TreeReading.At(Commit, UncommittedChanges, named: false)}";
}

/// <summary>
/// Which tree of which machine a host's copy is a copy of, as its marker records it once a sync of it finishes: the one
/// thing that tells a sync into it from another tree - a separate clone of the repository, which is its own main checkout
/// and so names the same copy - from one of its own, wherever that tree keeps its record of copies.
/// </summary>
/// <param name="Tree">The tree, as the machine that synced it spells it.</param>
/// <param name="Machine">
/// The machine the tree lies on, by what tells it from every other - its system's own identifier, the Windows machine's
/// <c>MachineGuid</c> for a tree a WSL distribution reaches on one of its places (<see cref="Hosts.TreeMachines"/>) - never
/// its name; <see langword="null"/> where the marker names none, written by a release that recorded the tree alone.
/// </param>
/// <param name="Place">
/// The tree as the Windows machine it lies on names it, where a WSL distribution of that machine spelt it through its mount
/// of that machine's drive (<see cref="Hosts.WindowsMountTable.PlaceOf"/>): <c>D:\work\repo</c> for <c>/mnt/d/work/repo</c>.
/// <see langword="null"/> where it lies on none, where it is spelt by Windows itself, and where the marker names none.
/// </param>
public sealed record CopiedFrom(string Tree, string? Machine, string? Place = null)
{
    /// <summary>
    /// Which tree it is, whatever system spelt it: its place on the Windows machine it lies on where one is named, and
    /// otherwise the tree as spelt - so one checkout synced from Windows and from its WSL is one tree. Never sent: what a
    /// host's answer holds is what the copy's marker says.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Identity => Place ?? Tree;
}
