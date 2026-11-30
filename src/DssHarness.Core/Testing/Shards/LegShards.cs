using System.Globalization;
using DssHarness.Core.Execution;
using DssHarness.Core.Output;

namespace DssHarness.Core.Testing.Shards;

/// <summary>What a leg's tests ran as where they were split into shards, as its line in the ledger keeps it.</summary>
/// <param name="Asked">How many shards were asked for.</param>
/// <param name="Shard">The one shard that was run, where only one was; <see langword="null"/> where every one was.</param>
/// <param name="Units">
/// How many units the leg's command chose, over every shard; <see langword="null"/> where the runner split its tests itself,
/// and listed none.
/// </param>
/// <param name="Ran">Each shard that was run here, in order: no more than were asked for, and fewer where the units fill no more.</param>
public sealed record LegShards(int Asked, int? Shard, int? Units, IReadOnlyList<LegShard> Ran)
{
    /// <summary>The split as the leg's line says it: how many shards of how many units, and that fewer ran than were asked for.</summary>
    public string Describe()
    {
        if (Shard is { } only)
        {
            return Units is null
                ? $"shard {Number(only)} of {Number(Asked)}, as its runner splits its tests"
                : $"shard {Number(only)} of {Number(Asked)}, {ReportText.Counted(Ran.Sum(shard => shard.Units ?? 0), "unit")} of its {Number(Units.Value)}";
        }

        var ran = ReportText.Counted(Ran.Count, "shard");

        return Units is not { } units ? $"{ran}, as its runner splits its tests"
            : Ran.Count < Asked ? $"{ran} of the {Number(Asked)} asked for: its {ReportText.Counted(units, "unit")} can be dealt to no more"
            : $"{ran} of {ReportText.Counted(units, "unit")}";
    }

    /// <summary>The slowest shard's time, in seconds: how long the leg's tests took, with every shard beside the others.</summary>
    public double SlowestSeconds => Ran.Count == 0 ? 0 : Ran.Max(shard => shard.Seconds);

    /// <inheritdoc/>
    public bool Equals(LegShards? other)
        => other is not null && Asked == other.Asked && Shard == other.Shard && Units == other.Units && Ran.SequenceEqual(other.Ran);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Asked, Shard, Units, Ran.Count);

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>One shard of a leg's tests, as it ran.</summary>
/// <param name="Index">Which it is, from one.</param>
/// <param name="Count">How many shards the leg's units were dealt to.</param>
/// <param name="Units">How many units it was dealt; <see langword="null"/> where the runner split its tests itself.</param>
/// <param name="Tests">How many tests it was dealt, as its runner listed them; <see langword="null"/> where it listed none.</param>
/// <param name="Seconds">How long its runner worked, its waits left out.</param>
/// <param name="Verdict">What it came to, as a verdict is shown (<see cref="Verdicts.Display"/>).</param>
/// <param name="Detail">Why, where it did not pass.</param>
/// <param name="Unreported">Every unit it was dealt and did not report whole, by name, in order.</param>
/// <param name="Phase">
/// The phase whose log says why, where it did not pass: its last process's that did not, else its last's.
/// <see langword="null"/> where it passed, or no process of it started.
/// </param>
/// <param name="LogBroughtBack">That phase's log, brought back to this machine from the one that ran the leg, where another did.</param>
public sealed record LegShard(
    int Index,
    int Count,
    int? Units,
    int? Tests,
    double Seconds,
    string Verdict,
    string? Detail = null,
    IReadOnlyList<string>? Unreported = null,
    string? Phase = null,
    string? LogBroughtBack = null)
{
    /// <summary>The shard as its records are named for it: <c>s2of4</c>.</summary>
    /// <param name="index">Which it is, from one.</param>
    /// <param name="count">How many there are.</param>
    public static string NameOf(int index, int count) => string.Create(CultureInfo.InvariantCulture, $"s{index}of{count}");

    /// <summary>The shard as a line below the ledger's table says it: which it is, what it came to and in how long, and what it was dealt.</summary>
    public string Describe()
    {
        var dealt = Units is not { } units ? string.Empty
            : Tests is { } tests ? $", {ReportText.Counted(units, "unit")} holding {ReportText.Counted(tests, "test")}"
            : $", {ReportText.Counted(units, "unit")}";
        var why = Detail is null ? string.Empty : $": {Detail}";

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{NameOf(Index, Count)}  {Verdict} in {LedgerReport.SaidDuration(TimeSpan.FromSeconds(Seconds))}{dealt}{why}");
    }

    /// <inheritdoc/>
    public bool Equals(LegShard? other)
        => other is not null
            && Index == other.Index
            && Count == other.Count
            && Units == other.Units
            && Tests == other.Tests
            && Seconds.Equals(other.Seconds)
            && string.Equals(Verdict, other.Verdict, StringComparison.Ordinal)
            && string.Equals(Detail, other.Detail, StringComparison.Ordinal)
            && string.Equals(Phase, other.Phase, StringComparison.Ordinal)
            && string.Equals(LogBroughtBack, other.LogBroughtBack, StringComparison.Ordinal)
            && (Unreported ?? []).SequenceEqual(other.Unreported ?? [], StringComparer.Ordinal);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Index, Count, Units, Tests, Seconds, Verdict, Detail);
}
