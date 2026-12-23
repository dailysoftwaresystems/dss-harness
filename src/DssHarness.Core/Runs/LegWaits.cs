using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Runs;

/// <summary>How long a leg was held back on one stage of its admission, all its waits on it together.</summary>
/// <param name="Leg">The leg.</param>
/// <param name="Stage">What it waited on: its machine's queue, its memory or its room, or another run's lock.</param>
/// <param name="Seconds">How long, by its machine's monotonic clock.</param>
public sealed record LegWait(string Leg, AdmissionStage Stage, double Seconds);

/// <summary>How long the legs of one run waited to be let start on their machine.</summary>
/// <param name="Waits">Each leg's waits, by what it waited on; none where none waited, or the run kept no record.</param>
/// <param name="Untold">Why they are not told; null where they are.</param>
public sealed record LegsWaited(IReadOnlyList<LegWait> Waits, string? Untold)
{
    /// <summary>No wait.</summary>
    public static LegsWaited None { get; } = new([], null);

    /// <summary>
    /// Writes it in <paramref name="answer"/>: <c>waited</c>, each leg with what it waited for and its seconds, where any did,
    /// and <c>waitedUntold</c> with why, where it is not told - the one way every leg tool's answer says it.
    /// </summary>
    /// <param name="answer">The tool's answer.</param>
    internal void SaidIn(JsonObject answer)
    {
        if (Waits.Count > 0)
        {
            answer["waited"] = new JsonArray([.. Waits.Select(wait => (JsonNode)LegWaits.Node(wait.Stage, wait.Seconds, wait.Leg))]);
        }

        if (Untold is not null)
        {
            answer["waitedUntold"] = Untold;
        }
    }
}

/// <summary>One stretch in which a leg was held back, in seconds of its run.</summary>
/// <param name="Leg">The leg.</param>
/// <param name="Stage">What it waited on.</param>
/// <param name="From">When it began.</param>
/// <param name="To">When it ended.</param>
internal readonly record struct LegWaitSpan(string Leg, AdmissionStage Stage, double From, double To);

/// <summary>
/// How long the legs of a run waited to be let start on their machine, read from the run's own record
/// (<see cref="RunLogKind.Admitting"/>): the one digest of it, which a leg tool's answer, <c>read-run-state</c>, and a step's
/// state in <c>read-orchestrator-state</c> and the facts of a run all say. When a leg is held back is
/// <see cref="LegHold"/>'s to say, as it is for the engine's reading of a leg step's wait. Each moment counts once, on the first
/// stage anything of the leg waits on then, however many units wait. A wait still going on is not among them: how long it has
/// lasted only the machine that measures it can say. Linear in the lines.
/// </summary>
public static class LegWaits
{
    /// <summary>The waits of the run in <paramref name="runDirectory"/>, or why they are not told; none where the run kept no record.</summary>
    /// <param name="fileSystem">Reads the run's record.</param>
    /// <param name="runDirectory">The run's directory of records.</param>
    public static LegsWaited Read(IFileSystem fileSystem, string runDirectory)
    {
        try
        {
            return new LegsWaited(Summed(Of(RunLog.Read(fileSystem, runDirectory).Lines)), null);
        }
        catch (Exception unread) when (KnownCauses.Answerable(unread) || KnownCauses.FileFailure(unread))
        {
            return new LegsWaited([], unread.Message);
        }
    }

    /// <summary>Each stretch in which a leg was held back that ended, in the order they did.</summary>
    /// <param name="lines">The run's record.</param>
    internal static IReadOnlyList<LegWaitSpan> Of(IReadOnlyList<RunLogLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var spans = new List<LegWaitSpan>();
        var legs = new Dictionary<string, (LegHold Hold, AdmissionStage? On, double Since)>(StringComparer.Ordinal);

        foreach (var line in Work.Each(lines))
        {
            if (line.Leg is not { } name || line.Kind is not (RunLogKind.Admitting or RunLogKind.Ended))
            {
                continue;
            }

            var (hold, was, since) = legs.TryGetValue(name, out var leg) ? leg : (new LegHold(name), null, 0);

            if (line.Kind == RunLogKind.Ended)
            {
                hold.End();
            }
            else
            {
                hold.Tell(line.Asking!, line.Told!);
            }

            AdmissionStage? on = hold.Held ? hold.Stages.First() : null;

            // The stretch it was held back on one stage ends where it is held on it no more.
            if (on != was && was is { } stage && line.Seconds > since)
            {
                spans.Add(new LegWaitSpan(name, stage, since, line.Seconds));
            }

            legs[name] = (hold, on, on == was ? since : line.Seconds);
        }

        return spans;
    }

    /// <summary>What each leg waited, by what it waited on, in the order first met; what comes to nothing in the milliseconds a record keeps is left out.</summary>
    /// <param name="spans">The stretches each was held back in.</param>
    internal static IReadOnlyList<LegWait> Summed(IEnumerable<LegWaitSpan> spans)
        => [.. spans.GroupBy(span => (span.Leg, span.Stage))
            .Select(each => new LegWait(each.Key.Leg, each.Key.Stage, Math.Round(each.Sum(span => span.To - span.From), 3)))
            .Where(wait => wait.Seconds > 0)];

    /// <summary>How long the stretches cover, a moment several of them hold counted once: in the order they began, n log n in how many there are.</summary>
    /// <param name="stretches">Each from when to when.</param>
    internal static TimeSpan Covered(IEnumerable<(DateTimeOffset From, DateTimeOffset To)> stretches)
    {
        var covered = TimeSpan.Zero;
        var reached = DateTimeOffset.MinValue;

        foreach (var (from, to) in stretches.OrderBy(stretch => stretch.From))
        {
            if (to > reached)
            {
                covered += to - (from > reached ? from : reached);
                reached = to;
            }
        }

        return covered;
    }

    /// <summary>One wait as every document says it: its leg, where the document is not that leg's own, what it was for, and its seconds.</summary>
    /// <param name="stage">What was waited on.</param>
    /// <param name="seconds">How long.</param>
    /// <param name="leg">The leg; null where what holds the wait names it.</param>
    internal static JsonObject Node(AdmissionStage stage, double seconds, string? leg = null)
    {
        var node = new JsonObject();

        if (leg is not null)
        {
            node["leg"] = leg;
        }

        node["for"] = Named(stage);
        node["seconds"] = seconds;

        return node;
    }

    /// <summary>What was waited on, as every line says it: <c>49s for memory, 12s in the queue</c>.</summary>
    /// <param name="waited">Each stage, as a document names it (<see cref="Named"/>), with how long.</param>
    internal static string Said(IEnumerable<(string For, double Seconds)> waited)
        => string.Join(", ", waited.Select(wait => $"{LedgerReport.SaidDuration(TimeSpan.FromSeconds(wait.Seconds))} "
            + wait.For switch
            {
                "memory" => "for memory",
                "room" => "for room on the disk",
                "lock" => "for another run in its tree",
                _ => "in the queue",
            }));

    /// <summary>What was waited on, as a document names it: <c>queue</c>, <c>memory</c>, <c>room</c> or <c>lock</c>.</summary>
    /// <param name="stage">The stage.</param>
    internal static string Named(AdmissionStage stage) => JsonNamingPolicy.CamelCase.ConvertName(stage.ToString());
}

/// <summary>
/// What holds one leg back, from each stage its units reach: it is held while something of it - itself, or a unit of its
/// work - waits at its machine and nothing of it that runs holds a slot there. A leg whose units ask runs by them: the slot of
/// its own it holds meanwhile, for its whole work, runs nothing. Nothing said of it after it ended counts. The one owner of
/// when a leg is held back, which a leg step's wait (<c>LegStepRunner.StepHold</c>) and the
/// digest of a run's record (<see cref="LegWaits"/>) both ask.
/// </summary>
/// <param name="leg">The leg.</param>
internal sealed class LegHold(string leg)
{
    private readonly int[] _waiting = new int[(int)AdmissionStage.Taken];
    private Dictionary<string, AdmissionTold> _asking = new(StringComparer.Ordinal);
    private int _taken;

    /// <summary>Whether it ended.</summary>
    public bool Ended { get; private set; }

    /// <summary>Whether something of it waits and nothing of it runs.</summary>
    public bool Held => _taken <= (OwnRunsNothing ? 1 : 0) && _waiting.Any(count => count > 0);

    /// <summary>Each stage something of it waits on, in the order of <see cref="AdmissionStage"/>.</summary>
    public IEnumerable<AdmissionStage> Stages => Enumerable.Range(0, _waiting.Length).Where(stage => _waiting[stage] > 0).Select(stage => (AdmissionStage)stage);

    /// <summary>What each thing of it that asks was last told, in no order a caller may stand on.</summary>
    public IEnumerable<KeyValuePair<string, AdmissionTold>> Asking => _asking;

    /// <summary>The leg's own slot runs nothing while a unit of it asks.</summary>
    private bool OwnRunsNothing => _asking.Count > 1 && _asking.TryGetValue(leg, out var own) && own.Stage == AdmissionStage.Taken;

    /// <summary><paramref name="asking"/>, the leg or a unit of it, reached what <paramref name="told"/> says of its admission.</summary>
    public void Tell(string asking, AdmissionTold told)
    {
        if (_asking.Remove(asking, out var before))
        {
            Weigh(before.Stage, -1);
        }

        if (told.Stage != AdmissionStage.Ended && !Ended)
        {
            _asking[asking] = told;
            Weigh(told.Stage, 1);
        }
    }

    /// <summary>The leg ended: nothing of it waits or holds a slot any more.</summary>
    public void End()
    {
        // Begun anew, never emptied: emptying a table costs what it once held, each time.
        _asking = new(StringComparer.Ordinal);
        Array.Clear(_waiting);
        _taken = 0;
        Ended = true;
    }

    private void Weigh(AdmissionStage stage, int by)
    {
        if (stage == AdmissionStage.Taken)
        {
            _taken += by;
        }
        else
        {
            _waiting[(int)stage] += by;
        }
    }
}
