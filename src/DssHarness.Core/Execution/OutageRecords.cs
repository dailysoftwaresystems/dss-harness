using DssHarness.Core.Agents;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Execution;

/// <summary>
/// Keeps each try a leg's work made of an ssh host lost under it in the leg's records as it is made: one line to a try in
/// <c>&lt;run&gt;/&lt;leg&gt;/outages.jsonl</c> (<see cref="LegRecords.Outages"/>), in the shape the ledger's data gives it
/// (<see cref="LedgerReport.OutageJson"/>), on the disk before the run goes on - so a run killed while it waits to try its
/// host again still has every try it made.
/// </summary>
/// <param name="fileSystem">The file system the run keeps its records on.</param>
/// <param name="runDirectory">The run's own directory.</param>
/// <param name="output">Where a try that could not be kept is said.</param>
/// <param name="commandName">The command such a line is said under.</param>
public sealed class OutageRecords(IFileSystem fileSystem, string runDirectory, IHarnessOutput output, string commandName)
{
    private readonly Lock _gate = new();

    /// <summary>
    /// Appends <paramref name="outage"/> to <paramref name="leg"/>'s file of tries, and answers where that is. A try that
    /// could not be written there is said as a warning naming the file and why, and the run goes on: the try is on the
    /// leg's line all the same, and no file is answered for it - a file is told only where it holds a try.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <param name="outage">The try.</param>
    /// <returns>The leg's file of tries, where the try was written to it; <see langword="null"/> where it could not be.</returns>
    public string? Keep(string leg, HostOutage outage)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);
        ArgumentNullException.ThrowIfNull(outage);

        var file = new LegRecords(runDirectory, leg).Outages;

        // One writer at a time: the legs of one copy are told of its sync's tries together.
        lock (_gate)
        {
            try
            {
                fileSystem.CreateDirectory(Path.GetDirectoryName(file)!);

                using var log = AppendLog.Open(fileSystem, file);

                log.Append(LedgerReport.OutageJson(outage));

                return file;
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                output.Warn(commandName, $"{leg}: try {outage.Try} of its {outage.Stage.Word()} on a lost host could not be kept in '{file}': {ReportText.Sentence(ex.Message)}");

                return null;
            }
        }
    }
}
