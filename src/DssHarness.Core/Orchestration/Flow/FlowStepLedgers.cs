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
    /// <summary>Whether the ledger is <paramref name="attempt"/>'s: the attempt it names.</summary>
    /// <param name="named">The attempt the ledger names (<see cref="LedgerDocument.Attempt"/>); null where it names none, which is no attempt's.</param>
    /// <param name="attempt">The attempt asked about.</param>
    public static bool IsOf(int? named, int attempt) => named == attempt;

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

        return IsOf(document.Attempt, step.Attempt)
            ? document
            : throw new HarnessException(HarnessExit.Refused, $"no legs' run of attempt {step.Attempt.ToString(CultureInfo.InvariantCulture)} has begun: the ledger kept is an earlier attempt's");
}
}
