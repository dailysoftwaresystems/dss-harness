using System.Globalization;
using System.Text.Json.Serialization;
using DssHarness.Core.Execution;
using DssHarness.Core.Output;

namespace DssHarness.Core.Testing.Shards;

/// <summary>What a leg's tests ran as where they were split into shards, as its line in the ledger keeps it.</summary>
/// <param name="Asked">How many shards were asked for.</param>
/// <param name="Shard">The one shard that was run, where only one was; <see langword="null"/> where every one was.</param>
/// <param name="Units">How many units the leg's command chose, over every shard.</param>
/// <param name="Ran">Each shard that was run here, in order: no more than were asked for, and fewer where the units fill no more.</param>
/// <param name="Listing">
/// What its units were dealt from (<see cref="ShardDealer.FingerprintOf"/>): machines that each ran one of its shards ran
/// them all between them only where each says the same.
/// </param>
/// <param name="OneAtATime">
/// Why they ran one at a time (<see cref="ITestShardStrategy.OneAtATime"/>); <see langword="null"/> where they ran beside
/// each other, or only one was run here.
/// </param>
/// <param name="Whole">
/// The leg's whole command, run once they had each passed, for them to be held to what it ran
/// (<see cref="ShardSplit.Proves"/>); <see langword="null"/> where that was not asked, or one of them did not pass.
/// </param>
/// <param name="Chosen">
/// How many of the <paramref name="Units"/> a work item's changes chose, which alone were dealt
/// (<see cref="Affected.AffectedTests.Units"/>); <see langword="null"/> where every unit was.
/// </param>
/// <remarks>Wherever it is read back - a ledger's line among them (<see cref="Execution.LedgerDocument"/>) - <paramref name="Asked"/>, <paramref name="Units"/>, <paramref name="Ran"/> and <paramref name="Listing"/> must be there, as every writer of one writes each; each other member is left out where it is null, and read so.</remarks>
public sealed record LegShards([property: JsonRequired] int Asked, int? Shard, [property: JsonRequired] int Units, [property: JsonRequired] IReadOnlyList<LegShard> Ran, [property: JsonRequired] string Listing, string? OneAtATime = null, LegWhole? Whole = null, int? Chosen = null)
{
    /// <summary>
    /// The split as the leg's line says it: how many shards of how many units - of how many a work item's changes chose,
    /// where they chose - that fewer ran than were asked for, why
    /// they ran one at a time where they did, and that they ran what the whole command does where that was shown; of one
    /// shard run alone, what its units were dealt from, which each machine that runs another of them says as well.
    /// </summary>
    public string Describe()
    {
        if (Shard is { } only)
        {
            return $"shard {Number(only)} of {Number(Asked)}, {ReportText.Counted(Ran.Sum(shard => shard.Units), "unit")} of its {(Chosen is { } chosen ? $"{Number(chosen)} chosen of {Number(Units)}" : Number(Units))} (listing {Listing})";
        }

        var ran = ReportText.Counted(Ran.Count, "shard");
        var units = Chosen is { } some ? $"{ReportText.Counted(some, "unit")} chosen of {Number(Units)}" : ReportText.Counted(Units, "unit");

        return (Ran.Count < Asked
                ? $"{ran} of the {Number(Asked)} asked for: its {units} can be dealt to no more"
                : $"{ran} of {units}")
            + (OneAtATime is null ? string.Empty : $", one at a time: {OneAtATime}")
            + (Whole is { Holds: true } whole ? $", shown to run the {ReportText.Counted(whole.Tests, "test")} the whole command does" : string.Empty);
    }

    /// <inheritdoc/>
    public bool Equals(LegShards? other)
        => other is not null
            && Asked == other.Asked
            && Shard == other.Shard
            && Units == other.Units
            && Chosen == other.Chosen
            && string.Equals(Listing, other.Listing, StringComparison.Ordinal)
            && string.Equals(OneAtATime, other.OneAtATime, StringComparison.Ordinal)
            && Equals(Whole, other.Whole)
            && Ran.SequenceEqual(other.Ran);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Asked, Shard, Units, Ran.Count);

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A leg's whole command, run once its shards had each passed, for them to be held to what it ran.</summary>
/// <param name="Tests">How many tests it reported.</param>
/// <param name="Seconds">How long its runner worked, its wait left out.</param>
/// <param name="Verdict">What it came to, the shards held to it, as a verdict is shown (<see cref="Verdicts.Display"/>).</param>
/// <param name="Detail">Why, where they were not shown to run what it does.</param>
/// <param name="Missed">Every test it reported that the shards did not, not as often, or not as one that ran, by name, in order.</param>
/// <param name="Added">Every test the shards reported that it did not, so too.</param>
/// <param name="Phase">Its phase, where it did not pass; <see langword="null"/> where it did, or was not started.</param>
/// <param name="LogBroughtBack">That phase's log, brought back to this machine from the one that ran the leg, where another did.</param>
/// <remarks>Wherever it is read back - a ledger's line among them (<see cref="Execution.LedgerDocument"/>) - <paramref name="Tests"/>, <paramref name="Seconds"/> and <paramref name="Verdict"/> must be there, as every writer of one writes each; each other member is left out where it is null, and read so.</remarks>
public sealed record LegWhole(
    [property: JsonRequired] int Tests,
    [property: JsonRequired] double Seconds,
    [property: JsonRequired] string Verdict,
    string? Detail = null,
    IReadOnlyList<string>? Missed = null,
    IReadOnlyList<string>? Added = null,
    string? Phase = null,
    string? LogBroughtBack = null)
{
    /// <summary>What its process's log, after the tests' phase, and its results directory are called.</summary>
    public const string Name = "whole";

    /// <summary>Whether the shards were shown to run what it does.</summary>
    public bool Holds => Verdicts.Parse(Verdict) == LegVerdict.Passed;

    /// <summary>It as a line below the ledger's table says it: what it came to and in how long, how many tests it reported, and why it did not pass.</summary>
    public string Describe()
        => string.Create(
            CultureInfo.InvariantCulture,
            $"{Name}  {Verdict} in {LedgerReport.SaidDuration(TimeSpan.FromSeconds(Seconds))}, {ReportText.Counted(Tests, "test")}{(Detail is null ? string.Empty : $": {Detail}")}");

    /// <inheritdoc/>
    public bool Equals(LegWhole? other)
        => other is not null
            && Tests == other.Tests
            && Seconds.Equals(other.Seconds)
            && string.Equals(Verdict, other.Verdict, StringComparison.Ordinal)
            && string.Equals(Detail, other.Detail, StringComparison.Ordinal)
            && string.Equals(Phase, other.Phase, StringComparison.Ordinal)
            && string.Equals(LogBroughtBack, other.LogBroughtBack, StringComparison.Ordinal)
            && (Missed ?? []).SequenceEqual(other.Missed ?? [], StringComparer.Ordinal)
            && (Added ?? []).SequenceEqual(other.Added ?? [], StringComparer.Ordinal);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Tests, Seconds, Verdict, Detail);
}

/// <summary>A test a shard reported that it was not dealt.</summary>
/// <param name="Name">The test, as its report or, where it was listed, its listing names it.</param>
/// <param name="Shard">The shard it was dealt to; <see langword="null"/> where it was dealt to none - never listed, or not chosen.</param>
/// <remarks>Wherever it is read back - a ledger's line among them (<see cref="Execution.LedgerDocument"/>) - <paramref name="Name"/> must be there, as every writer of one writes it; <paramref name="Shard"/> is left out where it is null, and read so.</remarks>
public sealed record UndealtTest([property: JsonRequired] string Name, string? Shard = null)
{
    /// <summary>
    /// Whether it is of a unit the leg's runner listed and a work item's changes did not choose (<see cref="ShardedLeg.Chosen"/>),
    /// which no shard was dealt: listed, not chosen - never written where it is not.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Unchosen { get; init; }

    /// <summary>The test as a sentence names it: with the shard it was dealt to, or as listed and not chosen, or never listed.</summary>
    public string Describe() => $"{Name} ({(Shard is not null ? $"dealt to {Shard}" : Unchosen ? "listed, not chosen" : "never listed")})";
}

/// <summary>One shard of a leg's tests, as it ran.</summary>
/// <param name="Index">Which it is, from one.</param>
/// <param name="Count">How many shards the leg's units were dealt to.</param>
/// <param name="Units">How many units it was dealt.</param>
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
/// <param name="Undealt">Every test it reported and was not dealt, by name, in order: it ran more than it was given.</param>
/// <remarks>Wherever it is read back - a ledger's line among them (<see cref="Execution.LedgerDocument"/>) - <paramref name="Index"/>, <paramref name="Count"/>, <paramref name="Units"/>, <paramref name="Seconds"/> and <paramref name="Verdict"/> must be there, as every writer of one writes each; each other member is left out where it is null, and read so.</remarks>
public sealed record LegShard(
    [property: JsonRequired] int Index,
    [property: JsonRequired] int Count,
    [property: JsonRequired] int Units,
    int? Tests,
    [property: JsonRequired] double Seconds,
    [property: JsonRequired] string Verdict,
    string? Detail = null,
    IReadOnlyList<string>? Unreported = null,
    string? Phase = null,
    string? LogBroughtBack = null,
    IReadOnlyList<UndealtTest>? Undealt = null)
{
    /// <summary>The shard as its records are named for it: <c>s2of4</c>.</summary>
    /// <param name="index">Which it is, from one.</param>
    /// <param name="count">How many there are.</param>
    public static string NameOf(int index, int count) => string.Create(CultureInfo.InvariantCulture, $"s{index}of{count}");

    /// <summary>The shard as a line below the ledger's table says it: which it is, what it came to and in how long, and what it was dealt.</summary>
    public string Describe()
    {
        var dealt = $", {ReportText.Counted(Units, "unit")}" + (Tests is { } tests ? $" holding {ReportText.Counted(tests, "test")}" : string.Empty);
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
            && (Unreported ?? []).SequenceEqual(other.Unreported ?? [], StringComparer.Ordinal)
            && (Undealt ?? []).SequenceEqual(other.Undealt ?? []);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Index, Count, Units, Tests, Seconds, Verdict, Detail);
}
