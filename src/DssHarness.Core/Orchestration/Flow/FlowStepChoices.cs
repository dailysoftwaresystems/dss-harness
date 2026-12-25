using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The tests one step of a run chose, leg by leg, for the list of them (<see cref="AffectedChoices"/>): by the step's own
/// legs' run, which the ledger of its current attempt names (<see cref="FlowStepLedgers"/>), while they run and after. The
/// run's record of affected tests is never read for it: that keeps a work item's choice, each step's joined to those before,
/// so it cannot say what one step chose; it says only whose choice a leg ran by, where a step ran what the run's work items kept.
/// </summary>
internal static class FlowStepChoices
{
    /// <summary>What <paramref name="step"/> chose.</summary>
    /// <param name="fileSystem">Reads the step's ledger, and what chose its tests.</param>
    /// <param name="runs">Reads its legs' run.</param>
    /// <param name="named">The step, as a sentence begins with it.</param>
    /// <param name="step">Its record.</param>
    /// <param name="directory">Its own directory.</param>
    /// <param name="entries">The run's record of affected tests, as it stands.</param>
    /// <exception cref="HarnessException">
    /// It chose none, or that is not told - its ledger does not read or is an earlier attempt's, its legs' run is not there any
    /// more - saying which (<see cref="HarnessExit.Refused"/>); or a record could not be read, in the code of that failure.
    /// </exception>
    public static IReadOnlyList<AffectedChoice> Of(IFileSystem fileSystem, RunStates runs, string named, FlowStepRecord step, string directory, IReadOnlyList<FlowAffectedTests> entries)
    {
        ArgumentNullException.ThrowIfNull(runs);
        ArgumentException.ThrowIfNullOrWhiteSpace(named);
        ArgumentNullException.ThrowIfNull(step);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(entries);

        var (ask, unread) = AffectedChoices.AskIn(fileSystem, Path.Combine(directory, OrchestratorLayout.AffectedAskFileName));

        try
        {
            // Asked before any leg runs: a step its ask left nothing to run is skipped, and its attempt keeps no ledger.
            if (step.State == nameof(FlowInstanceState.Skipped) && ask is { SelectsNothing: true })
            {
                throw None(AffectedAsk.SelectsNone);
            }

            var ledger = FlowStepLedgers.Read(fileSystem, directory, step) ?? throw None(FlowStatus.IsRunning(step) ? "no leg of it has begun" : "it ran no legs");
            var choices = runs.Choices(ledger.RunDirectory ?? throw None("its ledger names no run of its legs"));

            return ask is null && unread is null && choices.All(choice => choice.Choice is null) && !FlowStatus.IsRunning(step)
                ? throw None("its legs were given nothing to choose by")
                : [.. choices.Select(choice => choice with { Ask = ask, AskUnread = unread, KeptBy = KeptBy(choice, entries) })];
        }
        catch (HarnessException refused) when (refused.ExitCode == HarnessExit.Refused)
        {
            throw new HarnessException(refused.ExitCode, $"{named} tells of no tests it chose: {refused.Message.TrimEnd('.')}.", refused);
        }

        static HarnessException None(string why) => new(HarnessExit.Refused, why);
    }

    /// <summary>Whose choice each unit of a leg was, where the leg ran what the run's work items kept on it; null where it chose for itself.</summary>
    private static IReadOnlyDictionary<string, IReadOnlyList<string>>? KeptBy(AffectedChoice leg, IReadOnlyList<FlowAffectedTests> entries)
    {
        if (leg.Choice?.Units.Any(unit => unit.Source == AffectedSources.Kept) != true)
        {
            return null;
        }

        var keepers = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (var entry in entries.Where(entry => entry.Chosen))
        {
            foreach (var unit in entry.ChoiceOf(leg.Leg)?.Units ?? [])
            {
                Work.Step();

                if (!keepers.TryGetValue(unit.Name, out var by))
                {
                    keepers[unit.Name] = by = [];
                }

                by.Add(entry.Said);
            }
        }

        return keepers.ToDictionary(unit => unit.Key, unit => (IReadOnlyList<string>)unit.Value, StringComparer.Ordinal);
    }
}
