using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Runs;

/// <summary>
/// Reads what a run of legs is doing, or what it came to, from what it keeps as it goes: who holds its directory
/// (<see cref="LogOwnership"/>), its own record (<see cref="RunLog"/>), and the logs that record names
/// (<see cref="PhaseStates"/>). The one reader of a run's state, whoever asks - a person, an agent, an orchestrator run of a
/// step's legs, another machine of a host's run. It writes nothing, and releases nothing an ended dispatcher left.
/// </summary>
/// <param name="fileSystem">Reads the records.</param>
/// <param name="ownership">Who holds the run's directory.</param>
/// <param name="identity">Whether that process stands, where this machine can tell.</param>
/// <param name="clock">This machine's clock, by which a run of its own is measured to now.</param>
public sealed class RunStates(IFileSystem fileSystem, LogOwnership ownership, IProcessIdentity identity, TimeProvider clock)
{
    /// <summary>Why a run that kept no record tells of no leg.</summary>
    public const string NoRecord = "the run kept no record of its legs, 'run.jsonl': an earlier release ran it, or it could not be written";

    /// <summary>Why how a run ended is not told where neither its record nor its owner file is left: whoever starts a run beside a killed one, or stops it, takes its owner file away, as a run that ends does its own.</summary>
    public const string NothingLeft = "it left neither a record nor an owner file, as a run that ended does and as a killed one does once another run takes its owner file away";

    /// <summary>Reads the run whose directory is <paramref name="runDirectory"/>.</summary>
    /// <param name="runDirectory">The run's directory of records.</param>
    /// <param name="legs">The legs told of; <see langword="null"/> for every one.</param>
    /// <exception cref="HarnessException">
    /// There is no such run, or its record does not read (<see cref="HarnessExit.Refused"/>); it has none of the legs asked for
    /// (<see cref="HarnessExit.UsageError"/>); or a file it is told by could not be read, in the code of that failure.
    /// </exception>
    public RunState Read(string runDirectory, IReadOnlyList<string>? legs = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runDirectory);

        try
        {
            return ReadRun(Path.GetFullPath(runDirectory), legs);
        }
        catch (Exception unread) when (KnownCauses.FileFailure(unread))
        {
            throw KnownCauses.UnplacedInOtherWords(unread, why => $"The records of the run in '{runDirectory}' could not be read: {why}");
        }
    }

    /// <summary>The log of one phase of a run, for reading it raw.</summary>
    /// <param name="runDirectory">The run's directory of records.</param>
    /// <param name="phase">The phase: <c>&lt;leg&gt;/&lt;phase&gt;</c>, or, of a part kept apart, all of that part's name and the phase.</param>
    /// <exception cref="HarnessException">
    /// The run's record tells of no such phase (<see cref="HarnessExit.UsageError"/>); or its log could not be written, or the
    /// record does not read (<see cref="HarnessExit.Refused"/>).
    /// </exception>
    public string PhaseLog(string runDirectory, string phase)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runDirectory);
        ArgumentNullException.ThrowIfNull(phase);

        IReadOnlyList<RunLogLine> began;

        try
        {
            began = [.. RunLog.Read(fileSystem, runDirectory).Lines.Where(line => line.Kind == RunLogKind.Phase)];
        }
        catch (Exception unread) when (KnownCauses.FileFailure(unread))
        {
            throw KnownCauses.UnplacedInOtherWords(unread, why => $"The record of the run in '{runDirectory}' could not be read: {why}");
        }

        if (began.LastOrDefault(line => NameOf(line) == phase) is not { } last)
        {
            // Those of the leg it names, where there are any: a sweep's arms are as many as its rows.
            var named = began.Where(line => phase.StartsWith(line.Leg! + "/", StringComparison.Ordinal)).ToList();
            var those = (named.Count > 0 ? named : began).Select(NameOf).Distinct(StringComparer.Ordinal).ToList();

            throw new HarnessException(
                HarnessExit.UsageError,
                $"Run '{Path.GetFileName(runDirectory)}' tells of no phase '{phase}': {(those.Count == 0 ? "none has begun here" : $"it tells of {ReportText.Listed(those, "and")}")}.");
        }

        return last.Log is { } log
            ? RunLog.LogIn(runDirectory, log)
            : throw new HarnessException(HarnessExit.Refused, $"The log of '{phase}' could not be written as it ran, so there is none to read.");

        static string NameOf(RunLogLine line) => $"{line.Of ?? line.Leg}/{line.Phase}";
    }

    /// <summary>
    /// The run as whoever stopped it is told it, or why it cannot be: what a stop left is said beside the stop, which stands
    /// whatever became of the run's records.
    /// </summary>
    /// <param name="runDirectory">The run's directory of records.</param>
    internal (RunState? Run, string? Unread) AsLeft(string runDirectory)
    {
        try
        {
            return (Read(runDirectory), null);
        }
        catch (HarnessException unread) when (KnownCauses.Answerable(unread))
        {
            return (null, $"how far its legs had come could not be read: {unread.Message.TrimEnd('.')}");
        }
    }

    /// <summary>What each leg of a run chose of its tests, for the list of them (<see cref="AffectedChoices"/>).</summary>
    /// <param name="runDirectory">The run's directory of records.</param>
    /// <param name="legs">The legs told of; <see langword="null"/> for every one.</param>
    /// <returns>
    /// Each leg in the order the run tells of them: by its line once it ended, wherever it ran, and before that by what it
    /// keeps here as it chooses; one of which that cannot be read, or is not there yet, says why, and leaves the rest told.
    /// </returns>
    /// <exception cref="HarnessException">As <see cref="Read"/> throws.</exception>
    public IReadOnlyList<AffectedChoice> Choices(string runDirectory, IReadOnlyList<string>? legs = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runDirectory);

        try
        {
            var kept = Path.GetFullPath(runDirectory);

            Standing(kept, ownership.Owner(kept));

            var lines = RunLog.Read(fileSystem, kept).Lines;
            var told = Legs(lines);

            Known(kept, told, legs);

            if (lines.Count == 0)
            {
                throw new HarnessException(HarnessExit.Refused, $"What the legs of run '{Path.GetFileName(kept)}' chose is not told: {NoRecord}.");
            }

            var wanted = legs?.ToHashSet(StringComparer.Ordinal);

            return [.. told.Values.Where(leg => wanted?.Contains(leg.Name) != false).Select(leg => Choice(leg, kept))];
        }
        catch (Exception unread) when (KnownCauses.FileFailure(unread))
        {
            throw KnownCauses.UnplacedInOtherWords(unread, why => $"The records of the run in '{runDirectory}' could not be read: {why}");
        }
    }

    private AffectedChoice Choice(Told leg, string runDirectory)
    {
        var records = new LegRecords(runDirectory, leg.Name);
        var (choice, untold) = leg.Ended is { } ended
            ? (Line(ended, runDirectory).Affected, "it chose none of its tests: it was given no changes to choose by, or ended before it did")
            : Chosen(records.Affected, leg.Host is { } host ? $"{host} runs it, and its choice is told with its line as it ends" : "nothing has been chosen of its tests yet");

        if (choice is null)
        {
            return new AffectedChoice(leg.Name, null, null, untold);
        }

        var (ask, unread) = AffectedChoices.AskIn(fileSystem, records.Ask, records.RunAsk);

        return new AffectedChoice(leg.Name, choice, ask) { AskUnread = unread };
    }

    /// <summary>What a leg that still runs keeps of its choice; none of it, saying why.</summary>
    private (AffectedLeg? Choice, string Untold) Chosen(string file, string none)
    {
        try
        {
            return JsonStateFile.Read<AffectedLeg>(fileSystem, file) is not { } choice ? (null, $"its choice, '{file}', holds nothing")
                : choice.Problem() is { } problem ? (null, $"its choice, '{file}', does not read: {problem}")
                : (choice, string.Empty);
        }
        catch (Exception gone) when (gone is FileNotFoundException or DirectoryNotFoundException)
        {
            return (null, none);
        }
        catch (Exception unread) when (unread is JsonException || KnownCauses.FileFailure(unread))
        {
            return (null, $"its choice, '{file}', could not be read: {unread.Message.TrimEnd('.')}");
        }
    }

    /// <summary>Refuses a run that is not there: no process holds its directory, and there is none.</summary>
    private void Standing(string runDirectory, LogOwner? owner)
    {
        if (owner is null && !fileSystem.IsDirectoryOrUnlooked(runDirectory))
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"There is no run '{Path.GetFileName(runDirectory)}' here: a run's records are kept in the tree it ran in, and '{runDirectory}' is not there.");
        }
    }

    /// <summary>Refuses a leg asked for that the run tells nothing of.</summary>
    private static void Known(string runDirectory, OrderedDictionary<string, Told> told, IReadOnlyList<string>? asked)
    {
        if (asked?.FirstOrDefault(name => !told.ContainsKey(name)) is { } unknown)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"Run '{Path.GetFileName(runDirectory)}' tells of no leg '{unknown}': {(told.Count == 0 ? "it tells of none" : $"its legs are {ReportText.Listed(told.Keys, "and")}")}.");
        }
    }

    private RunState ReadRun(string runDirectory, IReadOnlyList<string>? asked)
    {
        // The owner first: one gone by then gave up a record that holds its end, or left one that never will.
        var owner = ownership.Owner(runDirectory);

        Standing(runDirectory, owner);

        var dispatcher = owner is null ? null : new RunDispatcher(identity.Name(owner), owner.ProcessId, identity.Find(owner).Known, identity.Stands(owner));
        var lines = RunLog.Read(fileSystem, runDirectory).Lines;
        var began = lines.Count > 0 ? lines[0] : null;
        var end = lines.Count > 0 && lines[^1].Kind == RunLogKind.End ? lines[^1] : null;
        var standing = end is not null ? RunStanding.Ended
            : dispatcher is { Stands: true } ? RunStanding.Running
            : dispatcher is null && began is null ? RunStanding.Ended
            : RunStanding.Abandoned;
        var notHere = standing != RunStanding.Running ? "what wrote it has ended"
            : dispatcher!.Here ? null
            : $"its dispatcher is{identity.Elsewhere(owner!.Machine, owner.System)}";
        var ran = end is not null ? new PhaseSpan(end.Seconds, null)
            : began is null ? new PhaseSpan(null, NoRecord)
            : notHere is null ? new PhaseSpan(LedgerReport.Seconds(clock.GetElapsedTime(began.Stamp!.Value)), null)
            : new PhaseSpan(null, standing == RunStanding.Abandoned ? "its dispatcher ended without writing how the run ended" : notHere);
        var told = Legs(lines);

        Known(runDirectory, told, asked);

        var phases = new PhaseStates(fileSystem, clock, runDirectory);
        var waited = LegWaits.Summed(LegWaits.Of(lines)).ToLookup(wait => wait.Leg, StringComparer.Ordinal);
        var wanted = asked?.ToHashSet(StringComparer.Ordinal);
        var untold = new List<string>();

        if (began is null)
        {
            untold.Add(standing == RunStanding.Running ? "the run has written nothing of its legs yet, or its record could not be written" : NoRecord);
        }

        return new RunState
        {
            Run = Path.GetFileName(runDirectory),
            RunDirectory = runDirectory,
            Command = began?.Command,
            State = standing,
            Dispatcher = dispatcher,
            For = ran,
            ExitCode = end?.ExitCode,
            EndUntold = standing == RunStanding.Ended && end is null ? NothingLeft : null,
            Verdict = end?.Verdict,
            Summary = end?.Summary,
            Legs = [.. told.Values.Where(leg => wanted?.Contains(leg.Name) != false).Select(leg => State(leg, runDirectory, phases, standing == RunStanding.Running, notHere, ran) with { Waited = [.. waited[leg.Name]] }).Select(leg => WithLeft(leg, runDirectory))],
            Untold = untold,
        };
    }

    /// <summary><paramref name="leg"/> with what a stop's end brought back of it from its host, where it was left on one.</summary>
    private LegState WithLeft(LegState leg, string runDirectory)
    {
        if (!LeftOnHosts.Left(leg) || LeftOnHosts.Kept(fileSystem, runDirectory, leg.Leg) is not { } left)
        {
            return leg;
        }

        var records = new LegRecords(runDirectory, leg.Leg);

        return leg with
        {
            Left = left,
            Brought = left.Document is { } told
                ? [.. RunStateReports.LeftOpenThere(told).Select(phase => records.PhaseLog(PhaseLogs.NameFor(phase))).Where(log => fileSystem.KindOf(log) != PathKind.None)]
                : [],
            Untold = left.Why is { } why ? [why] : [],
        };
    }

    /// <summary>What the record tells of each leg, in the order the run placed them, then each it turned away before, as it was told.</summary>
    private static OrderedDictionary<string, Told> Legs(IReadOnlyList<RunLogLine> lines)
    {
        var legs = new OrderedDictionary<string, Told>(StringComparer.Ordinal);

        Told Of(string name)
        {
            if (!legs.TryGetValue(name, out var leg))
            {
                legs.Add(name, leg = new Told(name));
            }

            return leg;
        }

        // Placed first, so a leg turned away before the others were placed is told after them.
        foreach (var place in lines.Where(line => line.Kind == RunLogKind.Placed).SelectMany(line => line.Legs!))
        {
            Of(place.Leg).Host = place.Host;
        }

        foreach (var (line, number) in lines.Select((line, at) => (line, at + 1)))
        {
            if (line.Leg is not { } name)
            {
                continue;
            }

            var leg = Of(name);

            switch (line.Kind)
            {
                case RunLogKind.HostRun:
                    (leg.Host, leg.HostRun) = (line.Host, line);
                    break;

                case RunLogKind.Admitting when line.Told!.Stage is AdmissionStage.Taken or AdmissionStage.Ended:
                    leg.Waiting.Remove(line.Asking!);
                    break;

                case RunLogKind.Admitting:
                    leg.Waiting.InPlace(line.Asking!, line.Told!);
                    break;

                case RunLogKind.Phase:
                    // One begun again writes its log over the one before it.
                    leg.Phases.Last((line.Of, line.Phase!), (line, null));
                    break;

                case RunLogKind.PhaseEnded when leg.Phases.TryGetValue((line.Of, line.Phase!), out var phase):
                    leg.Phases.InPlace((line.Of, line.Phase!), (phase.Began, line));
                    break;

                case RunLogKind.Ended:
                    leg.Ended = (line, number);
                    break;
            }
        }

        return legs;
    }

    private static LegState State(Told leg, string runDirectory, PhaseStates phases, bool running, string? notHere, PhaseSpan ran)
    {
        var over = !running || leg.Ended is not null;
        var line = leg.Ended is { } ended ? Line(ended, runDirectory) : null;

        // Of a leg that runs, what is open and every phase that runs its tests, whose counts are the leg's; of one that runs no
        // more, each phase of its own.
        var read = leg.Phases.Values()
            .Where(phase => over ? phase.Began.Of is null : phase.Ended is null || phase.Began.Tests is LegTestsRun.Whole or LegTestsRun.Shard)
            .Select(phase => phases.Read(phase.Began, phase.Ended, notHere, over, ran))
            .ToList();
        var counted = read.Where(phase => phase.State.Runs is LegTestsRun.Whole or LegTestsRun.Shard).ToList();
        var shown = over ? read : [.. read.Where(phase => phase.State.State == PhaseStanding.Running)];
        var untold = new List<string>();

        if (leg.Host is not null && leg.HostRun is null && over)
        {
            untold.Add($"{leg.Host} named no run of it before it ended, so no phase of it is known to have begun there");
        }
        else if (leg.HostRun is not null)
        {
            untold.Add($"its phases are kept by {leg.Host}, which ran them: '{Hosts.ToolPackage.Command} {RunStateService.CommandName} {Path.GetFileName(runDirectory)} --hosts' reads them there");
        }

        return new LegState
        {
            Leg = leg.Name,
            State = line is not null ? LegStanding.Ended
                : !running ? LegStanding.Unfinished
                : leg.HostRun is not null ? LegStanding.OnAHost
                : shown.Count > 0 ? LegStanding.Running
                : leg.Waiting.Count > 0 ? LegStanding.Admitting
                : leg.Phases.Count > 0 ? LegStanding.Running
                : LegStanding.Placed,
            Host = leg.Host,
            HostRun = leg.HostRun?.Run,
            HostTree = leg.HostRun?.Tree,
            Waiting = over ? [] : [.. leg.Waiting.Each()],
            Verdict = line is null ? null : Verdicts.Display(line.Verdict),
            Detail = line?.Detail,
            Seconds = line is null ? null : LedgerReport.Seconds(line.Duration),
            Phases = [.. shown.Select(phase => phase.State)],
            Tests = counted.Count > 0 ? Sum(counted, leg.Phases.Values().Max(phase => phase.Began.Dealt ?? 1))
                : line?.TestCount is { } total ? new TestCounts(null, null, null, total, null, [], Untold(leg.Host is { } host ? $"its results are kept by {host}, which ran them" : "the run's record holds no phase that ran them"))
                : null,
            Untold = untold,
        };

        static IReadOnlyDictionary<string, string> Untold(string why)
            => TalliedTests.Reasons([(TalliedTests.Names.Passed, why), (TalliedTests.Names.Failed, why), (TalliedTests.Names.Skipped, why)]);
    }

    /// <summary>The tests of a leg, the sum of the phases that run them; the total told only where every one the leg was dealt began.</summary>
    private static TestCounts Sum(IReadOnlyList<(PhaseState State, TalliedTests? Tests)> phases, int dealt)
    {
        if (phases is [var one] && one.State.Runs == LegTestsRun.Whole)
        {
            return one.State.Tests!;
        }

        var joined = TalliedTests.Joined([.. phases.Select(phase => phase.Tests!)]);
        var (total, untold) = (joined.Total, joined.Untold);

        if (phases.Count < dealt && total is { } begun)
        {
            total = null;
            untold = TalliedTests.Reasons([.. untold.Select(why => (why.Key, why.Value)), (TalliedTests.Names.Total, $"{phases.Count} of the {ReportText.Counted(dealt, "process")} its shards run in began, with {ReportText.Counted(begun, "test")}")]);
        }

        return new TestCounts(
            joined.Passed,
            joined.Failed,
            joined.Skipped,
            total,
            null,
            joined.Started is null ? null : [.. phases.SelectMany(phase => phase.State.Tests!.Current!)],
            untold)
        {
            EndedSoFar = joined.EndedSoFar,
        };
    }

    /// <summary>A leg's line as the ledger's one reader reads it back.</summary>
    private static LegEntry Line((RunLogLine Line, int Number) ended, string runDirectory)
    {
        try
        {
            return LedgerDocument.ReadLeg(ended.Line.Line!).Entry(text => text);
        }
        catch (JsonException ex)
        {
            throw RunLog.Unread(ended.Number, RunLog.FileOf(runDirectory), ex.Message);
        }
    }

    /// <summary>What the record tells of one leg, gathered as its lines are read.</summary>
    private sealed class Told(string name)
    {
        public string Name { get; } = name;

        public string? Host { get; set; }

        public RunLogLine? HostRun { get; set; }

        public Kept<string, AdmissionTold> Waiting { get; } = new();

        public Kept<(string? Of, string Phase), (RunLogLine Began, RunLogLine? Ended)> Phases { get; } = new();

        public (RunLogLine Line, int Number)? Ended { get; set; }
    }

    /// <summary>Values by their keys, in the order they came, each kept, moved to the end or let go in constant time.</summary>
    private sealed class Kept<TKey, TValue>
        where TKey : notnull
    {
        private readonly LinkedList<(TKey Key, TValue Value)> _order = new();
        private readonly Dictionary<TKey, LinkedListNode<(TKey Key, TValue Value)>> _at = [];

        public int Count => _order.Count;

        public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value)
        {
            var found = _at.TryGetValue(key, out var node);

            value = found ? node!.Value.Value : default;

            return found;
        }

        /// <summary>Keeps <paramref name="value"/> where the key's one stands, or last where it has none.</summary>
        public void InPlace(TKey key, TValue value)
        {
            if (_at.TryGetValue(key, out var node))
            {
                node.Value = (key, value);
            }
            else
            {
                _at[key] = _order.AddLast((key, value));
            }
        }

        /// <summary>Keeps <paramref name="value"/> last, the key's one gone.</summary>
        public void Last(TKey key, TValue value)
        {
            Remove(key);
            InPlace(key, value);
        }

        public void Remove(TKey key)
        {
            if (_at.Remove(key, out var node))
            {
                _order.Remove(node);
            }
        }

        public IEnumerable<(TKey Key, TValue Value)> Each() => _order;

        public IEnumerable<TValue> Values() => _order.Select(entry => entry.Value);
    }
}
