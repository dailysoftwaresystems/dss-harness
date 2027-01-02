using System.Text.Json;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Runs;

/// <summary>
/// What a stopped run's legs left on the hosts that ran them, brought back into the run's own records before it gives them up:
/// how far each had come, as its host tells its own run of it (<see cref="HostRunStates"/>), and the log of what it was in. A
/// leg that was stopped there answers with no line, which is what a log is otherwise brought back by.
/// </summary>
/// <remarks>
/// <para>
/// Asked once each, with no try made again: whoever stopped the run waits for it. A host that was lost as the run was stopped
/// is not asked at all, and one that does not answer ends the asking as it ends any request - what is not brought back is said,
/// with where it stays. What this waits for is the run there ending, which its keeper sees to however its programs take the
/// stop; a second interrupt, or the end of this process, ends it here.
/// </para>
/// <para>Nothing it brings is a verdict: it is kept beside the run's record, in files of its own, and in no leg's line.</para>
/// </remarks>
/// <param name="hosts">Asks a host of its run.</param>
/// <param name="transports">Reaches a host's copy.</param>
/// <param name="sync">Brings a file of a copy back.</param>
/// <param name="fileSystem">Keeps what came.</param>
/// <param name="output">Where a wait that lasts is said.</param>
/// <param name="clock">Times the wait.</param>
public sealed class LeftOnHosts(
    HostRunStates hosts,
    ISyncTransportFactory transports,
    ISyncService sync,
    IFileSystem fileSystem,
    IHarnessOutput output,
    TimeProvider clock)
{
    /// <summary>What a host told of a leg a stop left there, kept in the leg's records here.</summary>
    private const string FileName = "left.json";

    /// <summary>Whether <paramref name="leg"/> was left on a host with a run of its own there to ask of.</summary>
    /// <param name="leg">The leg.</param>
    public static bool Left(LegState leg) => leg is { State: LegStanding.Unfinished, HostRun: not null, HostTree: not null };

    /// <summary>Brings back what each leg of <paramref name="left"/> left on its host, the hosts asked at once and the legs of one in turn.</summary>
    /// <param name="context">The tree the run ran in.</param>
    /// <param name="commandName">The command the run reports under.</param>
    /// <param name="left">The run, as its record tells it once its legs have ended.</param>
    /// <param name="placed">Each leg and its host, as the run placed them.</param>
    /// <param name="lost">Whether a leg's host was lost under it and not reached again.</param>
    /// <param name="cancellationToken">Ends the asking.</param>
    public Task BringAsync(
        HarnessContext context,
        string commandName,
        RunState left,
        IReadOnlyList<PlacedLeg> placed,
        Func<string, bool> lost,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(placed);
        ArgumentNullException.ThrowIfNull(lost);

        return Task.WhenAll(left.Legs.Where(Left).GroupBy(leg => leg.Host!, StringComparer.Ordinal).Select(async host =>
        {
            foreach (var leg in host)
            {
                await BringAsync(context, commandName, left.RunDirectory, leg, placed.First(one => one.Name == leg.Leg), lost(leg.Leg), cancellationToken).ConfigureAwait(false);
            }
        }));
    }

    private async Task BringAsync(HarnessContext context, string commandName, string runDirectory, LegState leg, PlacedLeg placed, bool lost, CancellationToken cancellationToken)
    {
        var records = new LegRecords(runDirectory, leg.Leg);
        var stays = $"what it had come to stays there, in '{leg.HostTree}/{HarnessLayout.RunsDirectoryRelative}/{leg.HostRun}'";

        if (lost)
        {
            Keep(commandName, records, new HostRunAnswer(null, null, $"{leg.Host} was lost as the run was stopped, so it was not asked: {stays}"));
            return;
        }

        output.Info(commandName, $"{leg.Leg}: asks {leg.Host} how far it had come");

        var answer = await EndedThereAsync(context, commandName, leg, cancellationToken).ConfigureAwait(false);

        if (answer.Document is null)
        {
            Keep(commandName, records, answer with { Why = $"{answer.Why}: {stays}" });
            return;
        }

        var untold = new List<string>();
        var run = RunId.Parse(leg.HostRun!);

        foreach (var phase in RunStateReports.LeftOpenThere(answer.Document))
        {
            var name = PhaseLogs.NameFor(phase);

            try
            {
                await BringLogAsync(sync, fileSystem, transports.For(placed.Host), placed.HostTreeRoot, LegRecords.PhaseLogInTree(run, leg.Leg, name), records.PhaseLog(name), cancellationToken).ConfigureAwait(false);
            }
            catch (HarnessException unread) when (KnownCauses.Answerable(unread))
            {
                untold.Add($"its log of {phase} could not be brought back from {leg.Host}: {unread.Message.TrimEnd('.')}");
            }
        }

        Keep(commandName, records, untold.Count == 0 ? answer : answer with { Why = $"{ReportText.Apart(untold)}: {stays}" });
    }

    /// <summary>What the host tells of its run of <paramref name="leg"/> once that has ended there: the stop reaches it as its connection ends, and its programs end after.</summary>
    private async Task<HostRunAnswer> EndedThereAsync(HarnessContext context, string commandName, LegState leg, CancellationToken cancellationToken)
    {
        var waited = await Waits.ForAsync(
                async token =>
                {
                    while (true)
                    {
                        var answer = (await hosts.AskAsync(context, leg.Host!, [(leg.HostTree!, [leg.HostRun!, "--legs", leg.Leg])], token).ConfigureAwait(false))[0];

                        if (answer.Document is not { } told || !RunStateReports.RunsStill(told))
                        {
                            return answer;
                        }

                        await Task.Delay(StopCadence.PollEvery, clock, token).ConfigureAwait(false);
                    }
                },
                new WaitWatch($"{leg.Host} to end its run {leg.HostRun} of {leg.Leg}", told => output.Info(commandName, told.Line()), Bound: null, clock),
                cancellationToken)
            .ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        return waited.Value!;
    }

    /// <summary>
    /// Brings a log of a host's copy back, whole, and then its stamps (<see cref="PhaseClock"/>), beside it as they were there.
    /// A host that kept none, or that could not give them, leaves the log with none, never one of an earlier log, and what reads
    /// the log's times then says so: the log stands without them. The one way any log of a host's is brought back.
    /// </summary>
    /// <param name="sync">Brings a file back.</param>
    /// <param name="fileSystem">Takes an earlier log's stamps away.</param>
    /// <param name="transport">Reaches the copy.</param>
    /// <param name="tree">The copy.</param>
    /// <param name="there">The log, from the copy's root.</param>
    /// <param name="here">Where it is kept.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    internal static async Task BringLogAsync(ISyncService sync, IFileSystem fileSystem, ISyncTransport transport, string tree, string there, string here, CancellationToken cancellationToken)
    {
        await sync.BringBackAsync(transport, tree, there, here, cancellationToken).ConfigureAwait(false);

        var stamps = PhaseLogs.ClockOf(here);

        try
        {
            fileSystem.DeleteFile(stamps);
            await sync.BringBackAsync(transport, tree, PhaseLogs.ClockOf(there), stamps, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when ((ex is HarnessException && KnownCauses.Answerable(ex)) || KnownCauses.FileFailure(ex) || (ex is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
        }
    }

    private void Keep(string commandName, LegRecords records, HostRunAnswer answer)
    {
        try
        {
            fileSystem.CreateDirectory(records.Directory);
            JsonStateFile.Write(fileSystem, FileOf(records), answer, CancellationToken.None);
        }
        catch (Exception unkept) when (KnownCauses.FileFailure(unkept))
        {
            output.Warn(commandName, $"what {records.Leg} had come to could not be kept in '{FileOf(records)}': {ReportText.Sentence(unkept.Message)}");
        }
    }

    /// <summary>What a stop's end kept of <paramref name="leg"/> in <paramref name="runDirectory"/>; <see langword="null"/> where nothing was, or it does not read.</summary>
    /// <param name="fileSystem">Reads it.</param>
    /// <param name="runDirectory">The run's directory of records.</param>
    /// <param name="leg">The leg.</param>
    internal static HostRunAnswer? Kept(IFileSystem fileSystem, string runDirectory, string leg)
    {
        try
        {
            return JsonStateFile.Read<HostRunAnswer>(fileSystem, FileOf(new LegRecords(runDirectory, leg)));
        }
        catch (Exception none) when (none is JsonException || KnownCauses.FileFailure(none))
        {
            return null;
        }
    }

    private static string FileOf(LegRecords records) => Path.Combine(records.Directory, FileName);
}
