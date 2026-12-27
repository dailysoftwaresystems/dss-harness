using System.Text.Json.Serialization;

namespace DssHarness.Core.Mutations;

/// <summary>What the proof of affected tests says of one arm on one leg (<see cref="ProofEntry.Verdict"/>).</summary>
public static class ProofVerdicts
{
    /// <summary>Every test the arm reddened in the leg's whole run ran in the run of what its change selects.</summary>
    public const string Caught = "caught";

    /// <summary>A test the arm reddened in the leg's whole run did not run in the run of what its change selects: the selection missed it.</summary>
    public const string Missed = "missed";

    /// <summary>
    /// What the arm does could not be judged: its texts did not apply in the leg's copy, its mutant did not build, a
    /// run wrote no report the proof reads, or a test its C rows say it reddens did not redden.
    /// </summary>
    public const string Unjudged = "unjudged";

    /// <summary>The arm is BUILD-RED: it reddens no test, so the proof has nothing of it to judge, and leaves it out.</summary>
    public const string LeftOut = "leftOut";

    /// <summary>Every verdict, in the order a reader meets them, worst last but one.</summary>
    public static IReadOnlyList<string> All { get; } = [Caught, Missed, Unjudged, LeftOut];
}

/// <summary>One test an arm reddened that the run of what its change selects did not run, with what the graph knows of it.</summary>
/// <param name="Test">The test, as its report names it: its class and its name.</param>
/// <param name="Known">
/// Where the codebase graph knows a test of that name - its file and line - which the walk from the arm's change did not
/// reach; <see langword="null"/> where it knows none, and the graph does not read the test at all.
/// </param>
public sealed record ProofMiss([property: JsonRequired] string Test, string? Known = null);

/// <summary>A test the arm's change reached, with the walk's path to it from what the arm changed.</summary>
/// <param name="Test">The test, by its qualified name as the graph holds it.</param>
/// <param name="Path">Each step of the walk, from the change: how each node stands to the one before it.</param>
public sealed record ProofReach([property: JsonRequired] string Test, [property: JsonRequired] IReadOnlyList<string> Path);

/// <summary>
/// What <c>prove-affected-tests</c> found of one arm on one leg: the arm's change given to the selection the shipped flow
/// makes of a work item's changes, the run of what it selects, the leg's whole run, and whether every test the arm
/// reddened in the whole run ran in the selected one.
/// </summary>
public sealed record ProofEntry
{
    /// <summary>The arm, by its id.</summary>
    public required string Arm { get; init; }

    /// <summary>What it came to: one of <see cref="ProofVerdicts.All"/>.</summary>
    public required string Verdict { get; init; }

    /// <summary>What it came to, said in a line.</summary>
    public string Detail { get; init; } = string.Empty;

    /// <summary>How many units the leg's runner listed, where the selection was made of a listing; <see langword="null"/> otherwise.</summary>
    public int? Listed { get; init; }

    /// <summary>The units the arm's change selected, each once, in the order chosen; none where the selection ran the leg whole.</summary>
    public IReadOnlyList<string> Selected { get; init; } = [];

    /// <summary>Why the selection ran the leg whole; <see langword="null"/> where it chose among its units.</summary>
    public string? WholeBecause { get; init; }

    /// <summary>The tests the arm reddened in the leg's whole run, each by its class and its name, in the order reported.</summary>
    public IReadOnlyList<string> Red { get; init; } = [];

    /// <summary>Each red test the selected run did not run, with what the graph knows of it: none unless it was missed.</summary>
    public IReadOnlyList<ProofMiss> Missed { get; init; } = [];

    /// <summary>What the arm's change reached, each test with the walk's path to it: said where it was missed, for the fix to start from.</summary>
    public IReadOnlyList<ProofReach> Reached { get; init; } = [];

    /// <summary>The seconds the selected run's tests took, as its runner ran them; <see langword="null"/> where they did not run.</summary>
    public double? SelectedSeconds { get; init; }

    /// <summary>The seconds the whole run's tests took; <see langword="null"/> where they did not run.</summary>
    public double? WholeSeconds { get; init; }

    /// <summary>Where the arm's records on the leg are kept: its sides, both runs' records and its own document; <see langword="null"/> where none were.</summary>
    public string? Records { get; init; }
}
