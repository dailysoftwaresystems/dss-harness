using System.Globalization;
using System.Text.Json;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// Whose attempt the ledger in a step's directory is: a step's every attempt keeps its ledger in the one place, so what an
/// attempt before left stands there until the next one's legs' run begins. The one rule of it, for the engine's account of
/// an attempt a crash cut off and for whoever reads what a step is doing (<see cref="FlowStepStates"/>).
/// </summary>
internal static class FlowStepLedgers
{
    /// <summary>
    /// Whether the ledger is <paramref name="attempt"/>'s: the attempt it names, where it names one; and one that names none,
    /// as a release up to 0.7.2 wrote it, unless it was written before the attempt's run began.
    /// </summary>
    /// <param name="named">The attempt the ledger names (<see cref="LedgerDocument.Attempt"/>); null where it names none.</param>
    /// <param name="written">When it, or what it is the account of, was last written; null where that is not known.</param>
    /// <param name="attempt">The attempt asked about.</param>
    /// <param name="began">When the last run of that attempt began, as the step's record says; null where it says none, or the asker has none to hold it to.</param>
    public static bool IsOf(int? named, DateTimeOffset? written, int attempt, DateTimeOffset? began)
        => named is { } its ? its == attempt : written is not { } at || began is not { } from || at >= from;

    /// <summary>
    /// The ledger kept in <paramref name="records"/>, for a reader of the step's record; <see langword="null"/> where none is
    /// there. The failure of a file that could not be read is raised as it came.
    /// </summary>
    /// <param name="fileSystem">Reads the ledger.</param>
    /// <param name="records">Where it is kept: the step's own directory, or a leg tool's call's own folder in it.</param>
    /// <param name="step">The step whose every attempt keeps its ledger there; null for a call's own folder, which holds the call's alone.</param>
    /// <exception cref="HarnessException">
    /// It does not read as a ledger, or it is an attempt's before the one the record is of, whose own legs' run has begun
    /// none (<see cref="HarnessExit.Refused"/>).
    /// </exception>
    public static LedgerDocument? Read(IFileSystem fileSystem, string records, FlowStepRecord? step)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var ledger = Path.Combine(records, OrchestratorLayout.StepLedgerFileName);

        if (!fileSystem.IsFileOrUnlooked(ledger))
        {
            return null;
        }

        LedgerDocument? document;

        try
        {
            document = LedgerDocument.Read(fileSystem.ReadAllText(ledger));
        }
        catch (Exception unread) when (unread is JsonException or InvalidOperationException)
        {
            throw new HarnessException(HarnessExit.Refused, $"'{ledger}' does not read as a ledger: {unread.Message}", unread);
        }

        if (document is null || step is null)
        {
            return document;
        }

        var began = BeganOf(step.Measure?.EntryOf(step.Attempt));

        // One that names no attempt is an attempt's before, where there was one and the record holds no run of this one yet.
        return (document.Attempt is not null || began is not null || step.Attempt == 1)
            && IsOf(document.Attempt, new DateTimeOffset(fileSystem.LastWriteTimeUtc(ledger), TimeSpan.Zero), step.Attempt, began)
            ? document
            : throw new HarnessException(HarnessExit.Refused, $"no legs' run of attempt {step.Attempt.ToString(CultureInfo.InvariantCulture)} has begun: the ledger kept is an earlier attempt's");
    }

    /// <summary>When the last run of the attempt <paramref name="entry"/> is of began, which a ledger that names none is held to.</summary>
    /// <param name="entry">The attempt's entry in the step's measure; null where the record holds none.</param>
    public static DateTimeOffset? BeganOf(FlowStepAttempt? entry) => entry?.Runs?.LastOrDefault()?.StartedAt;
}
