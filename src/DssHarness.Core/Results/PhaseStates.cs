using System.Globalization;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Text;

namespace DssHarness.Core.Results;

/// <summary>
/// Reads what a phase is doing, or what it came to, from its log and the stamps beside it (<see cref="PhaseClock"/>), as the
/// run's own record names them (<see cref="RunLog"/>): the last line its program printed, and its tests counted by the
/// parsers the record says its log is read by - never by a configuration changed since - or, once it ended, from the
/// result files it left. The log is read once, from its start to where it goes.
/// </summary>
/// <remarks>
/// A file of the phase's that is not there, or that could not be read, leaves what it held untold, with why: the run's other
/// phases are told all the same.
/// </remarks>
/// <param name="fileSystem">Reads the files.</param>
/// <param name="clock">This machine's clock.</param>
/// <param name="runDirectory">The run's directory of records.</param>
internal sealed class PhaseStates(IFileSystem fileSystem, TimeProvider clock, string runDirectory)
{
    /// <summary>Reads one phase.</summary>
    /// <param name="began">The record's line of its beginning.</param>
    /// <param name="ended">The line of its end; <see langword="null"/> where there is none.</param>
    /// <param name="notHere">Why no time is measured to now - its writer has ended, or is on another machine; <see langword="null"/> where it stands here.</param>
    /// <param name="over">Whether what wrote its log has gone, so a phase with no end never has one.</param>
    /// <param name="runs">How long the run has run, or ran, as the phase's own time is told by.</param>
    /// <returns>The phase, and its tests as they are joined with those of others (<see cref="TalliedTests.Joined"/>).</returns>
    public (PhaseState State, TalliedTests? Tests) Read(RunLogLine began, RunLogLine? ended, string? notHere, bool over, PhaseSpan runs)
    {
        var untold = new List<string>();
        var state = ended is not null ? PhaseStanding.Ended : over ? PhaseStanding.Unfinished : PhaseStanding.Running;
        var gone = state != PhaseStanding.Running;
        var cut = ended?.Stop is not null ? "the phase was stopped as it ran"
            : state == PhaseStanding.Unfinished ? "what ran the phase ended before it did"
            : null;
        var log = began.Log is { } named ? RunLog.LogIn(runDirectory, named) : null;

        // Ended from outside: the tests stand as they did by then, as those of a phase that runs do, and one that was running
        // is no failure of its. A phase its own bound stopped ended by what it did itself.
        var outside = ended?.Stop == RunLogStop.Cut || state == PhaseStanding.Unfinished;
        LastLine? last = null;
        TalliedTests? tests = null;
        IReadOnlyList<string> red = [];

        if (log is null)
        {
            untold.Add("its log could not be written");
            tests = began.Tests is null ? null : TalliedTests.None("its log could not be written");
        }
        else if (began.Tests is not null || ended is not { Stop: null, ExitCode: 0 })
        {
            try
            {
                (last, tests) = OfLog(log, began, gone, outside, cut, gone ? "the phase has ended" : notHere);
                red = outside && began is { Tests: not null, Reads: { } reads } ? RedOf(log, began, PhaseParsers.Named(reads), tests) : [];
            }
            catch (Exception unread) when (KnownCauses.FileFailure(unread))
            {
                var why = unread is FileNotFoundException or DirectoryNotFoundException ? "its log is not there" : $"its log could not be read: {unread.Message.TrimEnd('.')}";

                untold.Add(why);
                tests = began.Tests is null ? null : TalliedTests.None(why);
            }

            if (tests is not null && ended?.Reports is { Count: > 0 } reports)
            {
                tests = OfReports(reports, tests, cut, ended.ExitCode);
            }
        }

        return (
            new PhaseState
            {
                Phase = began.Phase!,
                Of = began.Of,
                Log = log,
                State = state,
                ExitCode = ended?.ExitCode,
                Stop = ended?.Stop,
                For = ended?.Took is { } took ? new PhaseSpan(took, null)
                    : ended is not null ? new PhaseSpan(LedgerReport.Seconds(TimeSpan.FromSeconds(ended.Seconds - began.Seconds)), null)
                    : gone ? new PhaseSpan(null, "what wrote its log ended before it wrote how the phase ended")
                    : runs.Seconds is { } now ? new PhaseSpan(LedgerReport.Seconds(TimeSpan.FromSeconds(Math.Max(0, now - began.Seconds))), null)
                    : runs,
                Last = last,
                Tests = tests is null ? null : Counts(tests, began.Phase!, log, began.Stamped == true, notHere),
                Runs = began.Tests,
                Red = red,
                Untold = untold,
            },
            tests);
    }

    /// <summary>The counts <paramref name="tests"/> tell, with how long each test running now has run, of the log <paramref name="log"/>.</summary>
    /// <param name="tests">The counts.</param>
    /// <param name="phase">The phase.</param>
    /// <param name="log">Its log.</param>
    /// <param name="stamped">Whether the stamps beside it are its own.</param>
    /// <param name="notHere">Why no time is measured to now.</param>
    private TestCounts Counts(TalliedTests tests, string phase, string? log, bool stamped, string? notHere)
    {
        IReadOnlyList<CurrentTest>? current = null;

        if (tests.Started is { Count: 0 })
        {
            current = [];
        }
        else if (tests.Started is { } started)
        {
            using var stamps = Stamps(log!, stamped, out var unstamped);

            current = [.. started.Select(test => new CurrentTest(test.Name, test.Line, Since(stamps, test.At!.Value, notHere ?? unstamped), phase))];
        }

        return new TestCounts(tests.Passed, tests.Failed, tests.Skipped, tests.Total, tests.TotalSaid, current, tests.Untold) { EndedSoFar = tests.EndedSoFar };
    }

    /// <summary>
    /// The last line of the program's, and the tests its lines tell, from one reading of the log: a run's own of a phase with
    /// no parsers, told as untold, and none of a phase that runs no tests as its leg's and whose log tells of none.
    /// </summary>
    /// <param name="log">The log.</param>
    /// <param name="began">The record's line of the phase's beginning.</param>
    /// <param name="gone">Whether the phase runs no more.</param>
    /// <param name="outside">Whether it was ended from outside, so its tests are as they stood by then.</param>
    /// <param name="cut">Why it ended before its program did by itself; <see langword="null"/> where it did not.</param>
    /// <param name="notHere">Why no time is measured to now.</param>
    private (LastLine? Last, TalliedTests? Tests) OfLog(string log, RunLogLine began, bool gone, bool outside, string? cut, string? notHere)
    {
        NumberedLine? last = null;
        NumberedLine? before = null;

        IEnumerable<NumberedLine> Lines()
        {
            foreach (var line in Printed(log, began))
            {
                if (!string.IsNullOrWhiteSpace(line.Text))
                {
                    (before, last) = (last, line);
                }

                yield return line;
            }
        }

        TalliedTests? tests = null;

        if (began.Reads is { } reads)
        {
            tests = PhaseParsers.CountsOf(Lines(), PhaseParsers.Named(reads), gone && !outside, cut);
            tests = tests.Runner is null && began.Tests is null ? null : tests;
        }
        else
        {
            foreach (var _ in Lines())
            {
            }

            tests = began.Tests is null ? null : TalliedTests.None("the run's record does not say how its log is read");
        }

        // What closes the log of a phase that is over is its runner's own line; while it runs, a line of that form is the program's.
        if (gone && last is { } closing && PhaseExitLine.Is(closing.Text))
        {
            last = before;
        }

        if (last is not { } printed)
        {
            return (null, tests);
        }

        using var stamps = Stamps(log, began.Stamped == true, out var unstamped);

        return (new LastLine(TerminalText.Plain(printed.Text), printed.Number, Since(stamps, printed.At!.Value, notHere ?? unstamped)), tests);
    }

    /// <summary>Every whole line the program of the phase <paramref name="began"/> began printed into <paramref name="log"/>, as the file numbers it.</summary>
    private IEnumerable<NumberedLine> Printed(string log, RunLogLine began)
    {
        using var stream = fileSystem.OpenRead(log);

        var place = default(LogPlace);
        var number = 1;

        foreach (var (text, whole, ends) in LogLines.Split((_, buffer) => stream.Read(buffer)))
        {
            if (!whole)
            {
                break;
            }

            var line = new NumberedLine(number, number + LineEnds.Count(string.Concat(text, "\n")) - 1, PhaseOutput.WithoutEnding(text)) { At = place.Bytes };

            number = line.Last + 1;
            place = ends;

            // The runner's own lines above the program's.
            if (line.At >= began.From)
            {
                yield return line;
            }
        }
    }

    /// <summary>
    /// The tests <paramref name="log"/> names as failed, each once: what the parsers find in it, but for a test that was still
    /// running as the phase was stopped, which a reading told that the log is over takes for one that died.
    /// </summary>
    private IReadOnlyList<string> RedOf(string log, RunLogLine began, IReadOnlyList<IResultParser> parsers, TalliedTests? tests)
    {
        var running = (tests?.Started ?? []).Select(test => test.Name).ToHashSet(StringComparer.Ordinal);

        return
        [
            .. (PhaseParsers.FindingsOf(Printed(log, began), parsers, _ => { }, () => null)?.Failures ?? [])
                .Select(failure => failure.Id)
                .Where(id => !running.Contains(id))
                .Distinct(StringComparer.Ordinal),
        ];
    }

    /// <summary>
    /// The counts of a phase that ended as its result files say them, or <paramref name="log"/>'s where they tell none whole:
    /// one of them could not be read, or they are of several forms, which may each name every test. A phase cut short left
    /// no report of the test it was in, and may have left one of the tests before it: the log's counts stand where it names
    /// every test that ran, and else how many failed, and how many there are, is untold.
    /// </summary>
    /// <param name="reports">The files.</param>
    /// <param name="log">What its log tells.</param>
    /// <param name="stopped">Why the phase ended before its program did by itself; <see langword="null"/> where it did not.</param>
    /// <param name="exit">What its program exited with; <see langword="null"/> where it was stopped.</param>
    private TalliedTests OfReports(IReadOnlyList<string> reports, TalliedTests log, string? stopped, int? exit)
    {
        var tests = new List<ReportedTest>();
        var forms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? problem = null;

        foreach (var report in reports)
        {
            var before = tests.Count;
            string? unread;

            try
            {
                unread = ResultFiles.ReadTests(() => UnfollowedFiles.OpenRead(fileSystem, runDirectory, RunLog.LogIn(runDirectory, report)), tests.Add);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is NotSupportedException)
            {
                unread = ex.Message.TrimEnd('.');
                forms.Add(Path.GetExtension(report));
            }

            // A file that names no test - a compiler's log beside the tests' report - is none of them.
            if (tests.Count > before)
            {
                forms.Add(Path.GetExtension(report));
            }

            if (unread is not null && (tests.Count > before || forms.Contains(Path.GetExtension(report))))
            {
                problem ??= $"its report '{report}' could not be read whole: {unread}";
            }
        }

        problem ??= forms.Count > 1 ? "its reports are of several forms, each of which may name every test" : null;

        if (problem is not null)
        {
            return log.Runner is null ? TalliedTests.None(problem) : log;
        }

        var told = TalliedTests.Ended("report", tests, () => log);

        if (ReferenceEquals(told, log))
        {
            return log;
        }

        // A runner whose console nothing here reads, or whose tests printed runs of their own, says by its exit alone that
        // something failed.
        var cut = log.Cut ?? stopped
            ?? ((log.Runner is null || log.Untold.GetValueOrDefault(TalliedTests.Names.Failed) == TestTally.OwnRun) && exit is { } code && code != 0 && told.Failed == 0
                ? string.Create(CultureInfo.InvariantCulture, $"its program ended {code}, and its report names no test that failed")
                : null);

        return cut is null ? told : log.Failed is not null ? log : told.CutShort(cut);
    }

    /// <summary>The stamps beside <paramref name="log"/>; <see langword="null"/>, and why, where none are the phase's or they could not be read.</summary>
    private PhaseClock? Stamps(string log, bool stamped, out string? why)
    {
        why = null;

        if (!stamped)
        {
            why = "its stamp record could not be made";
            return null;
        }

        try
        {
            return PhaseClock.Open(fileSystem, PhaseLogs.ClockOf(log), clock);
        }
        catch (Exception unread) when (KnownCauses.FileFailure(unread))
        {
            why = Unread(unread);
            return null;
        }
    }

    private static PhaseSpan Since(PhaseClock? stamps, long at, string? notHere)
    {
        if (stamps is null || notHere is not null)
        {
            return new PhaseSpan(null, notHere);
        }

        try
        {
            var span = stamps.Since(at, null);

            return span.Seconds is { } seconds ? new PhaseSpan(LedgerReport.Seconds(TimeSpan.FromSeconds(seconds)), null) : span;
        }
        catch (Exception unread) when (KnownCauses.FileFailure(unread))
        {
            return new PhaseSpan(null, Unread(unread));
        }
    }

    private static string Unread(Exception unread) => $"its stamp record could not be read: {unread.Message.TrimEnd('.')}";
}
