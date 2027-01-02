using System.Globalization;
using System.Text.RegularExpressions;
using DssHarness.Core.Testing;
using DssHarness.Core.Text;

namespace DssHarness.Core.Results;

/// <summary>What the test consoles share in reading a failure: its name's parts, its expected and actual values, its duration.</summary>
internal static class ConsoleText
{
    private static readonly Regex Expected = LinearRegex.Compile(@"^\s*Expected: ?(?<value>.*)$");

    private static readonly Regex Actual = LinearRegex.Compile(@"^\s*(?:Actual|But was|Received): +(?<value>.*)$");

    private static readonly Regex Pair = LinearRegex.Compile(@"Expected:<(?<expected>.*)>\. Actual:<(?<actual>.*)>\.");

    private static readonly Regex Span = LinearRegex.Compile(@"(?<amount>\d+(?:\.\d+)?) ?(?<unit>ms|s|m|h)\b");

    /// <summary>
    /// What a failure's message says was expected and what there was: xUnit's and NUnit's <c>Expected:</c> line with its
    /// <c>Actual:</c> or <c>But was:</c> one, jest's and dart test's <c>Expected:</c> with <c>Received:</c> or <c>Actual:</c>,
    /// MSTest's <c>Expected:&lt;x&gt;. Actual:&lt;y&gt;.</c>; each the first the message says, null where it says none.
    /// </summary>
    /// <param name="message">The message's lines.</param>
    public static (string? Expected, string? Actual) ValuesOf(IEnumerable<string> message)
    {
        string? expected = null;
        string? actual = null;

        foreach (var line in message)
        {
            if (expected is null && actual is null && Pair.Match(line) is { Success: true } pair)
            {
                return (pair.Groups["expected"].Value, pair.Groups["actual"].Value);
            }

            if (expected is null && Expected.Match(line) is { Success: true } said)
            {
                expected = said.Groups["value"].Value.Trim();
            }
            else if (actual is null && Actual.Match(line) is { Success: true } was)
            {
                actual = was.Groups["value"].Value.Trim();
            }
        }

        return (expected, actual);
    }

    /// <summary>
    /// A duration as a console says it, in seconds: <c>12 ms</c>, <c>2 s</c>, <c>1 m 3 s</c>, <c>7ms</c>, <c>1s 024ms</c>.
    /// Null where it says none, or only a bound (<c>&lt; 1 ms</c>).
    /// </summary>
    /// <param name="said">The duration as printed.</param>
    public static double? SecondsOf(string said)
    {
        if (said.Contains('<', StringComparison.Ordinal))
        {
            return null;
        }

        double? seconds = null;

        foreach (Match part in Span.Matches(said))
        {
            var amount = double.Parse(part.Groups["amount"].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);

            seconds = (seconds ?? 0) + part.Groups["unit"].Value switch
            {
                "ms" => amount / 1000,
                "s" => amount,
                "m" => amount * 60,
                _ => amount * 3600,
            };
        }

        return seconds;
    }

    private static readonly Regex Counted = LinearRegex.Compile(@"(?<count>\d+) (?<what>passed|failed|skipped|todo|expected fail)\b|(?<total>\d+) total\b|\((?<whole>\d+)\)");

    /// <summary>
    /// Tells <paramref name="tally"/> what a summary's line of tests counts, as jest and vitest write one: <c>Tests:  1
    /// failed, 2 passed, 3 total</c>, <c>Tests  2 failed | 1 passed (3)</c>, <c>Tests  no tests</c>, a test still to be
    /// written skipped, and one that failed as it was expected to passed. Nothing
    /// where <paramref name="line"/> does not begin with <paramref name="head"/>.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <param name="head">What the runner begins its line of tests with.</param>
    /// <param name="tally">Told each count.</param>
    public static void SumsOf(string line, string head, TestTally tally)
    {
        if (!line.AsSpan().TrimStart().StartsWith(head, StringComparison.Ordinal))
        {
            return;
        }

        if (line.EndsWith(" no tests", StringComparison.Ordinal))
        {
            tally.SumsTotal(0);
        }

        foreach (var said in Counted.Matches(line).Cast<Match>())
        {
            if (said.Groups["what"] is { Success: true } what)
            {
                tally.Sums(
                    what.Value switch { "passed" or "expected fail" => TestOutcome.Passed, "failed" => TestOutcome.Failed, _ => TestOutcome.Skipped },
                    CountOf(said.Groups["count"]));
            }
            else
            {
                tally.SumsTotal(CountOf(said.Groups["total"] is { Success: true } total ? total : said.Groups["whole"]));
            }
        }
    }

    /// <summary>
    /// Whether a summary's line of test files, written as its line of tests is (<see cref="SumsOf"/>), counts more files than
    /// it says came to anything: one never ended, its worker having died or the run having stopped before it.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <param name="head">What the runner begins its line of files with.</param>
    public static bool LeavesAFileOut(string line, string head)
    {
        if (!line.AsSpan().TrimStart().StartsWith(head, StringComparison.Ordinal))
        {
            return false;
        }

        var (came, total) = (0L, 0L);

        foreach (var said in Counted.Matches(line).Cast<Match>())
        {
            if (said.Groups["what"].Success)
            {
                came += CountOf(said.Groups["count"]);
            }
            else
            {
                total = CountOf(said.Groups["total"] is { Success: true } whole ? whole : said.Groups["whole"]);
            }
        }

        return came < total;
    }

    /// <summary>The count <paramref name="group"/> captured, digits alone; the most an int holds where it captured more, so no sum of counts passes what a count holds.</summary>
    /// <param name="group">The group.</param>
    public static long CountOf(Group group)
        => int.TryParse(group.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var count) ? count : int.MaxValue;

    /// <summary>
    /// A test's class and method from its fully-qualified name - <c>Ns.Class.Method(args)</c>, <c>Suite.Name/0</c> - and its
    /// own name, the method with its arguments; all null where the name holds no <c>.</c> before its arguments.
    /// </summary>
    /// <param name="id">The test's name as the runner gives it.</param>
    public static (string? Class, string? Method, string? Name) PartsOf(string id)
    {
        var arguments = id.IndexOf('(', StringComparison.Ordinal);
        var head = arguments > 0 ? id[..arguments] : id;
        var dot = head.LastIndexOf('.');

        return dot <= 0 || dot == head.Length - 1 ? (null, null, null) : (head[..dot], head[(dot + 1)..], id[(dot + 1)..]);
    }
}

/// <summary>
/// The console <c>dotnet test</c> prints, for every framework it runs (xUnit, MSTest, NUnit), in both of its platforms'
/// forms. VSTest's: each <c>  Failed Name [1 ms]</c> with its <c>  Error Message:</c> and <c>  Stack Trace:</c> blocks
/// under it (and a test's <c>Standard Output Messages:</c>), the passed and skipped tests, the run's summary, and
/// <c>The active test run was aborted</c> where the test host crashed. Microsoft.Testing.Platform's: each <c>failed Name
/// (7ms)</c> with its message indented by two and its frames by four, xUnit's <c>XunitException:</c> wrapper taken off
/// the message, and its <c>Test run summary</c>. A message that is a thrown error's is that error's record - xUnit's and
/// NUnit's <c>Type : message</c> with its inner ones under it, MSTest's <c>Test method X threw exception:</c> head with
/// the error's line under it and each inner one folded onto it after <c> ---&gt; </c>
/// (<see cref="StackForms.DotNetThrownOf"/>) - its stack read through the .NET frame owner; the
/// <c>[xUnit.net ...]</c> lines the adapter prints say again what the blocks say, and are part of the run.
/// </summary>
internal sealed class DotNetTestParser : IBuiltInParser
{
    private static readonly Regex VsFailed = LinearRegex.Compile(@"^  Failed (?<id>.+) \[(?<duration>[^\[\]]+)\]$");

    private static readonly Regex VsOther = LinearRegex.Compile(@"^  (?:(?<passed>Passed)|Skipped) (?<id>.+) \[[^\[\]]+\]$");

    private static readonly Regex VsPart = LinearRegex.Compile(@"^  (?<part>Error Message|Stack Trace|Standard Output Messages|Standard Error Messages|Debug Trace|Additional Information):$");

    /// <summary>What says that an assembly's tests are to run, once for each run of it, before any of its tests is said.</summary>
    private static readonly Regex Announced = LinearRegex.Compile(@"^Test run for (?:.*[/\\])?(?<assembly>[^/\\]+?\.(?:dll|exe)) ?\(.+\)$");

    /// <summary>The assembly whose tests a summary of one line is of.</summary>
    private static readonly Regex OfAssembly = LinearRegex.Compile(@", Duration: .+ - (?<assembly>[^/\\]+?\.(?:dll|exe))(?: \([^()]*\))?$");

    /// <summary>The part of a failure VSTest prints after its message.</summary>
    private const string StackPart = "  Stack Trace:";

    private static readonly Regex MtpFailed = LinearRegex.Compile(@"^failed (?<id>.+) \((?<duration>[^()]+)\)$");

    private static readonly Regex MtpOther = LinearRegex.Compile(@"^(?:(?<passed>passed)|skipped) (?<id>.+) \([^()]+\)$");

    /// <summary>What tells that a test still runs, as it runs long: Microsoft's testing platform's own, and xUnit's.</summary>
    private static readonly Regex Slow = LinearRegex.Compile(@"^(?:\[slow\] still running after (?<for>[^:]+): (?<id>.+) \([^()]*\)|\s*\[Long Running Test\] '(?<id>.+)', Elapsed: (?<for>[\d:.]+))$");

    /// <summary>What Microsoft's testing platform says from time to time of a run whose output is no terminal: how many tests ended, and how many of those failed.</summary>
    private static readonly Regex SoFar = LinearRegex.Compile(@"^running\.\.\. (?<ended>\d+) completed, (?<failed>\d+) failed \| active: .+$");

    /// <summary>The code of the note that names a test last said to be running, of a run that ended with no word of its own end.</summary>
    internal const string RunningCode = "still-running";

    /// <summary>Whether <paramref name="line"/> is the row of a test that passed or was skipped, and which of the two.</summary>
    /// <param name="line">The line.</param>
    /// <param name="skipped">Whether the test was skipped, whose reason stands set in under the row.</param>
    internal static bool IsRowOf(string line, out bool skipped)
    {
        var row = VsOther.Match(line) is { Success: true } vs ? vs : MtpOther.Match(line);

        skipped = row.Success && !row.Groups["passed"].Success;

        return row.Success;
    }

    private static readonly Regex MtpWrapper = LinearRegex.Compile(@"^(?:[\w.]+\.)?XunitException: (?<message>.*)$");

    private static readonly Regex StackMarker = LinearRegex.Compile(@"^\s*(?:----- Inner Stack Trace(?: #\d+ \([^)]*\))? -----|--- End of inner exception stack trace ---)\s*$");

    private static readonly Regex Adapter = LinearRegex.Compile(@"^\[xUnit\.net \d+:\d+:\d+\.\d+\]");

    private static readonly Regex Aborted = LinearRegex.Compile(@"^The active test run was aborted\. Reason: (?<reason>.+)$");

    private static readonly Regex Summary = LinearRegex.Compile(@"^(?:(?:Failed|Passed|Skipped)! +- Failed: +(?<failed>\d+), Passed: +(?<passed>\d+), Skipped: +(?<skipped>\d+), Total: +(?<total>\d+), Duration: .+|Test Run (?:Failed|Successful)\.|(?<cut>Test Run (?:Aborted(?: with error .+)?|Canceled)\.|Test run summary: Aborted.*)|Test run summary: .+)$");

    /// <summary>What Microsoft's testing platform's summary says of the applications that failed with no test of theirs failing, or that never answered.</summary>
    private static readonly Regex Errored = LinearRegex.Compile(@"^\s*error: +(?<count>[1-9]\d*)$");

    /// <summary>How an application of Microsoft's testing platform exited, said where it was not well, and where it never answered.</summary>
    private static readonly Regex Exited = LinearRegex.Compile(@"^Exit code: (?<code>-?\d+|<null>)$");

    /// <summary>What Microsoft's testing platform heads the exits it says again under a run's summary with.</summary>
    private static readonly Regex Again = LinearRegex.Compile(@"^(?:Handshake failures|Errored assemblies):$");

    /// <summary>What Microsoft's testing platform says as an application starts.</summary>
    private const string Starts = "Running tests from ";

    /// <summary>What the head of its platform's summary begins with, which is of every application of the run.</summary>
    private const string OfAll = "Test run summary: ";

    /// <summary>What VSTest says of an assembly none of whose tests it ran, in place of a summary.</summary>
    private static readonly Regex NoneRan = LinearRegex.Compile(@"^No test (?:matches the given testcase filter|is available in) .+$");

    /// <summary>What an application's end, said to be no end of its tests, is told as.</summary>
    private const string CutShort = "dotnet test says a run of its was cut short";

    private static readonly Regex SummaryCount = LinearRegex.Compile(@"^\s*(?:Total tests|Passed|Failed|Skipped|Not Executed|total|failed|succeeded|skipped|flaky|retried|error|duration): .+$|^ Total time: .+$");

    /// <summary>One count of a run's summary printed over several lines, in either platform's words; the runs of tests that were run again stand beside its total.</summary>
    private static readonly Regex Summed = LinearRegex.Compile(@"^\s*(?:(?<total>Total tests|total)|(?<passed>Passed|succeeded)|(?<failed>Failed|failed)|(?<skipped>Skipped|skipped)): +(?<count>\d+)(?: \(\+\d+ retried\))?$");

    public string Name => "dotnet-test";

    TestTells IBuiltInParser.Tells { get; } = new(
        "dotnet test",
        "dotnet test has printed none so far, and prints each only at a verbosity that says so",
        "dotnet test says how many tests an application ran only as it ends",
        "dotnet test prints no line as a test starts");

    public IResultReading Begin() => new Reading();

    private sealed class Reading : IResultReading
    {
        private string? _id;
        private string? _duration;
        private bool _mtp;
        private string? _part;
        private readonly List<string> _message = [];
        private readonly List<string> _stack = [];
        private bool _skipped;
        private bool _summary;
        private int _from;
        private int _to;

        /// <summary>Whether the last summary's head was Microsoft's testing platform's, of every application of its run.</summary>
        private bool _ofAll;

        /// <summary>How many applications said, since the last such summary, an exit that is no test's failing and no cut: that none ran, that fewer did than were asked for, that the tests covered too little; and whether one that never answered exited well.</summary>
        private long _excused;
        private bool _unanswered;

        /// <summary>Whether the exits that follow are those the summary says again.</summary>
        private bool _again;

        /// <summary>
        /// Whether a summary that may be of a run the last test VSTest printed ran came since that test: a stack that comes
        /// then is that test's, whose message, printed as it is, held the summary.
        /// </summary>
        private bool _summaryAfter;

        /// <summary>The lines that announced each assembly whose summary has not come, by its name; and the line of the last test that failed.</summary>
        private readonly Dictionary<string, Queue<int>> _announced = new(StringComparer.Ordinal);
        private int _failedAt;

        /// <summary>What VSTest printed of each outcome, a test at a time, and what its applications, which run at once, summed.</summary>
        private readonly long[] _printed = new long[3];
        private readonly long[] _said = new long[3];

        /// <summary>Each test said to run long and not said to have ended since, with how long it had run and the line that last said so; and whether a run said how it ended.</summary>
        private readonly Dictionary<string, (string For, NumberedLine Line)> _running = new(StringComparer.Ordinal);
        private bool _summed;

        public LineTaken Offer(NumberedLine line, ResultSink sink)
        {
            var text = line.Text;

            if (_id is not null || _skipped)
            {
                if (ReadBlock(line) is { } taken)
                {
                    return taken;
                }

                Close(sink);
            }

            if (text == StackPart)
            {
                // Its test's message ended at a line of nothing, or at the summary of a run that message holds.
                if (_summaryAfter)
                {
                    sink.Mixes("dotnet", line);
                }

                _summary = false;
                return LineTaken.Left;
            }

            if (_summary && text.Length == 0)
            {
                // The testing platform sets its count of errors apart from the others by one.
                return LineTaken.Left;
            }

            if (_summary && SummaryCount.IsMatch(text))
            {
                // The count holds the applications that ran every test they were to, and said so by their exits.
                if (Errored.Match(text) is { Success: true } errored && (_unanswered || ConsoleText.CountOf(errored.Groups["count"]) > _excused))
                {
                    sink.Tally.CutShort(CutShort);
                }

                if (Summed.Match(text) is { Success: true } summed)
                {
                    Sum(sink, summed, group => group.Success ? summed.Groups["count"] : null);
                }

                return LineTaken.Took;
            }

            if (_summary && _ofAll && text.StartsWith("  ", StringComparison.Ordinal))
            {
                // Each application, where there are several, between the head and the counts.
                return LineTaken.Left;
            }

            _summary = false;

            if (VsFailed.Match(text) is { Success: true } vs)
            {
                Open(line, vs, mtp: false);
                (_summaryAfter, _failedAt) = (false, line.Number);
                sink.Tally.Ended(vs.Groups["id"].Value, TestOutcome.Failed);
                _running.Remove(vs.Groups["id"].Value);
                _printed[(int)TestOutcome.Failed]++;
                return LineTaken.Took;
            }

            if (MtpFailed.Match(text) is { Success: true } mtp)
            {
                Open(line, mtp, mtp: true);
                sink.Tally.Ended(mtp.Groups["id"].Value, TestOutcome.Failed);
                _running.Remove(mtp.Groups["id"].Value);
                return LineTaken.Took;
            }

            var vsOther = VsOther.Match(text);

            if ((vsOther.Success ? vsOther : MtpOther.Match(text)) is { Success: true } other)
            {
                var passed = other.Groups["passed"].Success;

                _skipped = !vsOther.Success;

                if (passed)
                {
                    // Only a run that prints each test prints one that passed.
                    sink.Tally.PrintsEach();
                }

                var came = passed ? TestOutcome.Passed : TestOutcome.Skipped;

                sink.Tally.Ended(text, came);
                _running.Remove(other.Groups["id"].Value);

                if (vsOther.Success)
                {
                    _printed[(int)came]++;
                    _summaryAfter = false;
                }

                return LineTaken.Took;
            }

            if (Adapter.IsMatch(text))
            {
                return LineTaken.Took;
            }

            if (Slow.Match(text) is { Success: true } slow)
            {
                _running[slow.Groups["id"].Value] = (slow.Groups["for"].Value, line);
                return LineTaken.Took;
            }

            if (SoFar.Match(text) is { Success: true } far)
            {
                sink.Tally.HeardSoFar(ConsoleText.CountOf(far.Groups["ended"]), ConsoleText.CountOf(far.Groups["failed"]));
                return LineTaken.Took;
            }

            if (Exited.Match(text) is { Success: true } exited)
            {
                TellExit(exited.Groups["code"].Value, sink.Tally);
                return LineTaken.Left;
            }

            if (Announced.Match(text) is { Success: true } announced)
            {
                var assembly = announced.Groups["assembly"].Value;

                if (!_announced.TryGetValue(assembly, out var lines))
                {
                    _announced[assembly] = lines = new Queue<int>();
                }

                lines.Enqueue(line.Number);
                return LineTaken.Left;
            }

            if (NoneRan.IsMatch(text))
            {
                sink.Tally.SumsTotal(0);
                return LineTaken.Left;
            }

            if (Again.IsMatch(text) || text.StartsWith(Starts, StringComparison.Ordinal))
            {
                _again = Again.IsMatch(text);
                return LineTaken.Left;
            }

            if (Aborted.Match(text) is { Success: true } aborted)
            {
                sink.Tally.CutShort(CutShort);
                sink.Add(new TestFailure("dotnet", "test run", Message: aborted.Groups["reason"].Value, Outcome: "crashed", Log: (line.Number, line.Last)));
                return LineTaken.Took;
            }

            if (Summary.Match(text) is { Success: true } summary)
            {
                (_summary, _summed) = (true, true);
                _ofAll = text.StartsWith(OfAll, StringComparison.Ordinal);

                if (summary.Groups["cut"].Success)
                {
                    sink.Tally.CutShort(CutShort);
                }
                else
                {
                    TellSummary(sink, line);
                }

                Sum(sink, summary, group => group.Success ? group : null);
                return LineTaken.Took;
            }

            return LineTaken.Left;
        }

        public LineTaken End(ResultSink sink)
        {
            Close(sink);
            _summary = false;

            // A run that ended with no word of its end was ended itself: what it last said was running may be what ended it.
            if (!_summed && sink.Exit is not 0)
            {
                foreach (var (id, (ran, at)) in _running.OrderBy(test => test.Value.Line.Number))
                {
                    sink.Add(new Diagnostic("dotnet", "note", RunningCode, $"still running after {ran}, when last said: {id}", Log: (at.Number, at.Last)));
                }
            }

            _running.Clear();
            _summed = false;

            // VSTest's applications run at once, and one that printed more than all of them summed is in no sum.
            if (_printed.Zip(_said).Any(each => each.First > each.Second))
            {
                sink.Tally.Unsummed();
            }

            return LineTaken.Took;
        }

        /// <summary>
        /// Tells whose the summary at <paramref name="line"/> is. One of an assembly that was announced, and not summed
        /// since, is the run's own; where assemblies are announced and that one is not, a test printed it. One that names no
        /// assembly, in a log that announces none, or announced only after the last test failed is the run's own unless that
        /// test's stack comes after it (<see cref="StackPart"/>).
        /// </summary>
        private void TellSummary(ResultSink sink, NumberedLine line)
        {
            _summaryAfter = true;

            if (_announced.Count == 0 || OfAssembly.Match(line.Text) is not { Success: true } of)
            {
                return;
            }

            if (_announced.TryGetValue(of.Groups["assembly"].Value, out var lines) && lines.TryDequeue(out var at))
            {
                _summaryAfter = at > _failedAt;
            }
            else
            {
                sink.Mixes("dotnet", line);
            }
        }

        /// <summary>
        /// Tells what an application's exit says of its tests: 2 that one failed; 8, 9 and 14 that all it was to run ran, and
        /// none did, or fewer than were asked for, or that they covered too little; 0, said only of one that never answered,
        /// nothing by itself, for the summary counts it; any other that it did not run them to their end.
        /// </summary>
        private void TellExit(string code, TestTally tally)
        {
            switch (code)
            {
                case "2":
                    break;
                case "8" or "9" or "14":
                    _excused += _again ? 0 : 1;
                    break;
                case "0":
                    _unanswered |= !_again;
                    break;
                default:
                    tally.CutShort(CutShort);
                    break;
            }
        }

        /// <summary>Tells what <paramref name="said"/>, a line of an application's summary, counts: each group's number, as <paramref name="count"/> finds it.</summary>
        private void Sum(ResultSink sink, Match said, Func<Group, Group?> count)
        {
            if (count(said.Groups["total"]) is { } total)
            {
                sink.Tally.SumsTotal(ConsoleText.CountOf(total));

                if (_ofAll)
                {
                    // The next run's exits are its own: these were said before their summary.
                    (_excused, _unanswered) = (0, false);
                }
            }

            foreach (var (name, outcome) in new[] { ("passed", TestOutcome.Passed), ("failed", TestOutcome.Failed), ("skipped", TestOutcome.Skipped) })
            {
                if (count(said.Groups[name]) is { } counted)
                {
                    sink.Tally.Sums(outcome, ConsoleText.CountOf(counted));
                    _said[(int)outcome] += _ofAll ? 0 : ConsoleText.CountOf(counted);
                }
            }
        }

        /// <summary>What the open failure made of the next line; null where the failure ended before it.</summary>
        private LineTaken? ReadBlock(NumberedLine line)
        {
            var text = line.Text;

            if (_skipped)
            {
                // A skipped test's reason, indented under it.
                return text.StartsWith("  ", StringComparison.Ordinal) && text.Trim().Length > 0 ? LineTaken.Took : null;
            }

            if (_mtp)
            {
                if (StackForms.DotNetFrameOf(text) is not null || StackMarker.IsMatch(text))
                {
                    _part = "Stack Trace";
                    _stack.Add(text);
                    return Took(line);
                }

                if (_part is null && text.StartsWith("  ", StringComparison.Ordinal) && text.Trim().Length > 0)
                {
                    _message.Add(text[2..]);
                    return Took(line);
                }

                return null;
            }

            if (VsPart.Match(text) is { Success: true } part)
            {
                _part = part.Groups["part"].Value;
                return Took(line);
            }

            switch (_part)
            {
                case "Error Message" when text.Trim().Length > 0 && !VsFailed.IsMatch(text) && !VsOther.IsMatch(text) && !Summary.IsMatch(text):
                    _message.Add(text.StartsWith("   ", StringComparison.Ordinal) ? text[3..] : text);
                    return Took(line);
                case "Stack Trace" when StackForms.DotNetFrameOf(text) is not null || StackMarker.IsMatch(text):
                    _stack.Add(text);
                    return Took(line);
                case "Standard Output Messages" or "Standard Error Messages" or "Debug Trace" or "Additional Information" when text.Trim().Length > 0 && !VsFailed.IsMatch(text) && !VsOther.IsMatch(text):
                    return Took(line);
                default:
                    return null;
            }
        }

        private LineTaken Took(NumberedLine line)
        {
            _to = line.Last;
            return LineTaken.Took;
        }

        private void Open(NumberedLine line, Match head, bool mtp)
        {
            _id = head.Groups["id"].Value;
            _duration = head.Groups["duration"].Value;
            _mtp = mtp;
            _part = null;
            _from = line.Number;
            _to = line.Last;
        }

        private void Close(ResultSink sink)
        {
            if (_id is { } id)
            {
                if (_mtp && _message.Count > 0 && MtpWrapper.Match(_message[0]) is { Success: true } wrapped)
                {
                    _message[0] = wrapped.Groups["message"].Value;
                }

                var (type, method, name) = ConsoleText.PartsOf(id);
                var (expected, actual) = ConsoleText.ValuesOf(_message);

                // A thrown error holds the stack, each inner one's frames under it; an assertion's stack is its own - one
                // place for a failure's stack, never two.
                var thrown = StackForms.DotNetThrownOf(_message, _stack);

                sink.Add(new TestFailure(
                    "dotnet",
                    id,
                    name,
                    type,
                    method,
                    ParsedText.Joined(_message),
                    expected,
                    actual,
                    Exception: thrown,
                    Stack: thrown is null ? StackForms.DotNetFramesOf(_stack) : [],
                    Duration: _duration is { } duration ? ConsoleText.SecondsOf(duration) : null,
                    Log: (_from, _to)));
            }

            _id = null;
            _duration = null;
            _part = null;
            _skipped = false;
            _message.Clear();
            _stack.Clear();
        }
    }
}

/// <summary>
/// GoogleTest's console: each <c>[ RUN      ] Suite.Name</c> to its <c>[  FAILED  ] Suite.Name (N ms)</c>, the place of
/// each failure inside it - <c>path:line: Failure</c>, or <c>path(line): error: message</c> where MSVC built it - with the
/// lines of its message under it; a parameterized test's <c>Instance/Suite.Name/0</c> and its <c>, where GetParam() =
/// ...</c>. The log is in the test from its <c>[ RUN ]</c> to its end (<see cref="ResultSink.Test"/>), so a crash a report
/// says ended the program inside it - a sanitizer's, the C runtime's failed assertion - is its failure, and a report the
/// program ran on from names it and leaves the test to its own end; a test that a <c>[ RUN ]</c> opened
/// and nothing closed has crashed - its program died in it - and is one failure: the last report said while it ran,
/// whichever sanitizer and whether or not it printed a line to halt with, becomes its crash in place of the report's own
/// record, and where none was said, the test is said crashed. The summary repeats the failed tests, and says one only
/// where its own block did not. A test's end is read at the end of the line its own output left unended, <c>x[       OK ]
/// Suite.Name (0 ms)</c>, where it names the test that is open.
/// </summary>
internal sealed class GTestParser : IBuiltInParser
{
    private static readonly Regex Run = LinearRegex.Compile(@"^\[ RUN      \] (?<id>\S+)$");

    private const string PassedForm = @"\[ +(?:OK|(?<skipped>SKIPPED)) +\] (?<id>\S+)(?: \((?<ms>\d+) ms\))?$";

    private const string FailedForm = @"\[  FAILED  \] (?<id>[^\s,]+)(?:, where (?<where>.+?))?(?: \((?<ms>\d+) ms\))?$";

    private static readonly Regex Passed = LinearRegex.Compile("^" + PassedForm);

    private static readonly Regex Failed = LinearRegex.Compile("^" + FailedForm);

    /// <summary>Whether <paramref name="line"/> is the row of a test that passed or was skipped; one that began is not, for the last of them may be where its program died.</summary>
    /// <param name="line">The line.</param>
    internal static bool IsRowOf(string line) => Passed.IsMatch(line);

    /// <summary>An end GoogleTest printed on the line the test's own output left unended.</summary>
    private static readonly Regex PassedAfter = LinearRegex.Compile("^.+" + PassedForm);

    private static readonly Regex FailedAfter = LinearRegex.Compile("^.+" + FailedForm);

    private static readonly Regex Bar = LinearRegex.Compile(@"^\[(?:==========|----------|  PASSED  |  SKIPPED |  FAILED  )\] .*$|^ ?\d+ FAILED TESTS?$");

    private static readonly Regex Place = LinearRegex.Compile(@"^(?:(?<file>.+?):(?<line>\d+): Failure|(?<msvcfile>.+?)\((?<msvcline>\d+)\): error: (?<message>.*))$");

    /// <summary>How many tests a program says it runs, as it starts.</summary>
    private static readonly Regex Running = LinearRegex.Compile(@"^\[==========\] (?<said>Running (?<count>\d+) tests?) from .+$");

    /// <summary>What a program says as it ends: how many tests ran, and, under it, how many of them passed and were skipped, in every mode; how many failed in none that both have.</summary>
    private static readonly Regex Ran = LinearRegex.Compile(@"^\[==========\] (?<count>\d+) tests? from .+ ran\..*$");

    private static readonly Regex RanAs = LinearRegex.Compile(@"^\[  (?:PASSED |(?<skipped>SKIPPED)) \] (?<count>\d+) tests?(?:\.|, listed below:)$");

    private const string CutShort = "a GoogleTest program died in a test, with no word of its end";

    public string Name => "gtest";

    TestTells IBuiltInParser.Tells { get; } = new(
        "GoogleTest",
        "GoogleTest has printed none so far, and in its brief mode prints only the tests that fail",
        "GoogleTest says how many tests a program runs as that program starts",
        Current: null,
        OneProgram: true,
        Quiet: "GoogleTest in its brief mode prints no line as a test starts");

    public IResultReading Begin() => new Reading();

    private sealed class Reading : IResultReading
    {
        private string? _id;
        private OpenTest? _test;
        private string? _file;
        private int? _line;
        private bool _placed;
        private readonly List<string> _message = [];
        private readonly HashSet<string> _said = new(StringComparer.Ordinal);
        private int _from;
        private int _to;

        /// <summary>Whether the last line that says it was of a program that ended: a failed test named after it is its summary's.</summary>
        private bool _ran;

        /// <summary>The tests that were open as a line of a run came, whose end has not come since: each ran that run, or its program died in it.</summary>
        private readonly HashSet<string> _left = new(StringComparer.Ordinal);

        /// <summary>Whether the open test is of the name of one of those, begun anew: its end is its own, and says nothing of the other's.</summary>
        private bool _anew;

        public LineTaken Offer(NumberedLine line, ResultSink sink)
        {
            var text = line.Text;

            if (_left.Count > 0 && EndOf(text) is { } end && !(_anew && end == _id))
            {
                _left.Remove(end);
            }

            // CTest's own line after a test GoogleTest never said the end of: the binary's output ended there, so the test
            // crashed, its output the lines before - none of CTest's a line of its message.
            if (_id is not null && CTestParser.Says(text))
            {
                sink.Tally.Died();
                Close(sink, "crashed", null);
                return LineTaken.Left;
            }

            if (Run.Match(text) is { Success: true } run)
            {
                if (_id is not null)
                {
                    Mixes(sink, line);
                    Close(sink, "crashed", null);
                }

                _ran = false;
                _id = run.Groups["id"].Value;
                _anew = _left.Contains(_id);
                _test = new OpenTest("gtest", _id, ConsoleText.PartsOf(_id).Class, ConsoleText.PartsOf(_id).Method);
                sink.Test = _test;
                sink.Tally.PrintsEach();
                sink.Tally.Began(_id, _id, line);
                _from = line.Number;
                _to = line.Last;
                return LineTaken.Took;
            }

            if (EndIn(text, Failed, FailedAfter) is { Success: true } failed)
            {
                var id = failed.Groups["id"].Value;

                if (_id == id)
                {
                    _to = line.Last;
                    sink.Tally.Ended(id, TestOutcome.Failed);
                    Close(sink, "failed", !failed.Groups["ms"].Success ? null : ParsedText.Whole(failed.Groups["ms"]) is { } ms ? ms / 1000.0 : 0);
                }
                else if (_id is null && !_said.Contains(id))
                {
                    sink.Add(new TestFailure("gtest", id, Class: ConsoleText.PartsOf(id).Class, Method: ConsoleText.PartsOf(id).Method, Log: (line.Number, line.Last)));
                    _said.Add(id);

                    // Its own end, where nothing said it began, says how long it took, unless told to say no time; the
                    // summary's line of it never does.
                    if (failed.Groups["ms"].Success || !_ran)
                    {
                        sink.Tally.Ended(id, TestOutcome.Failed);
                    }
                }

                return LineTaken.Took;
            }

            if (EndIn(text, Passed, PassedAfter) is { Success: true } passed)
            {
                var came = passed.Groups["skipped"].Success ? TestOutcome.Skipped : TestOutcome.Passed;

                if (_id is null && passed.Groups["ms"].Success)
                {
                    // Its start was on a line other output left unended: its own end, which says how long it took, as the
                    // summary's line of a skipped test does not, is all that says it ran.
                    sink.Tally.PrintsEach();
                    sink.Tally.Ended(passed.Groups["id"].Value, came);
                }
                else if (_id is not null && _id == passed.Groups["id"].Value)
                {
                    sink.Tally.Ended(_id, came);
                    _id = null;
                    _placed = false;
                    _message.Clear();
                    Ended(sink);
                }

                return LineTaken.Took;
            }

            if (Bar.IsMatch(text))
            {
                if (_id is not null && (Running.IsMatch(text) || Ran.IsMatch(text)))
                {
                    Mixes(sink, line);
                }

                if (Running.Match(text) is { Success: true } running)
                {
                    _ran = false;
                    sink.Tally.NamesEach();
                    sink.Tally.Announces(ConsoleText.CountOf(running.Groups["count"]), running.Groups["said"].Value);
                }
                else if (Ran.Match(text) is { Success: true } ran)
                {
                    // All of them failed until the lines under it take those that passed, and those skipped, off.
                    _ran = true;
                    sink.Tally.SumsTotal(ConsoleText.CountOf(ran.Groups["count"]));
                    sink.Tally.Sums(TestOutcome.Failed, ConsoleText.CountOf(ran.Groups["count"]));
                }
                else if (_ran && RanAs.Match(text) is { Success: true } came)
                {
                    sink.Tally.Sums(came.Groups["skipped"].Success ? TestOutcome.Skipped : TestOutcome.Passed, ConsoleText.CountOf(came.Groups["count"]));
                    sink.Tally.Sums(TestOutcome.Failed, -ConsoleText.CountOf(came.Groups["count"]));
                }

                return LineTaken.Took;
            }

            if (_id is not null && Place.Match(text) is { Success: true } place)
            {
                if (_file is null)
                {
                    _file = ParsedText.Text(place.Groups["file"]) ?? place.Groups["msvcfile"].Value;
                    _line = ParsedText.Whole(place.Groups["line"]) ?? ParsedText.Whole(place.Groups["msvcline"]);
                }

                if (ParsedText.Text(place.Groups["message"]) is { } said)
                {
                    _message.Add(said);
                }

                _placed = true;
                _to = line.Last;
                return LineTaken.Took;
            }

            if (_id is not null && _placed)
            {
                _message.Add(text);
                _to = line.Last;
                return LineTaken.Took;
            }

            return LineTaken.Left;
        }

        public LineTaken End(ResultSink sink)
        {
            Close(sink, "crashed", null);

            if (_left.Count > 0)
            {
                sink.Tally.CutShort(CutShort);
                _left.Clear();
            }

            return LineTaken.Took;
        }

        /// <summary>A line of a run came while a test is open, which is remembered until its end comes: one that never does died.</summary>
        private void Mixes(ResultSink sink, NumberedLine line)
        {
            _left.Add(_id!);
            sink.Mixes("gtest", line);
        }

        /// <summary>The test whose end <paramref name="text"/> says, with how long it took, as no summary does: alone, or after what the test left on its line; null where it says none.</summary>
        private static string? EndOf(string text)
            => !text.EndsWith(" ms)", StringComparison.Ordinal) ? null
                : ((Regex[])[Passed, Failed, PassedAfter, FailedAfter]).Select(form => form.Match(text)).FirstOrDefault(end => end.Success)?.Groups["id"].Value;

        /// <summary>The end of a test <paramref name="text"/> says: the line's own, or - on the line the open test's output left unended - the open test's at its end.</summary>
        private Match EndIn(string text, Regex alone, Regex after)
        {
            var said = alone.Match(text);

            return !said.Success && _id is { } id && after.Match(text) is { Success: true } glued && glued.Groups["id"].Value == id ? glued : said;
        }

        /// <summary>
        /// Says the open test, ended as <paramref name="outcome"/> - one that crashed, no end of it said, its program having
        /// died in it, only where no report said inside it is its failure (<see cref="ResultSink.Died"/>).
        /// </summary>
        private void Close(ResultSink sink, string outcome, double? seconds)
        {
            if (_id is { } id && !(outcome == "crashed" && _test is { } test && sink.Died(test)))
            {
                var (type, method, _) = ConsoleText.PartsOf(id);
                var (expected, actual) = ConsoleText.ValuesOf(_message);

                sink.Add(new TestFailure(
                    "gtest",
                    id,
                    Class: type,
                    Method: method,
                    Message: ParsedText.Joined(_message),
                    Expected: expected,
                    Actual: actual,
                    File: _file,
                    Line: _line,
                    Duration: seconds,
                    Outcome: outcome,
                    Log: (_from, _to)));
            }

            if (_id is not null)
            {
                _said.Add(_id);
            }

            _id = null;
            _file = null;
            _line = null;
            _placed = false;
            _message.Clear();
            Ended(sink);
        }

        /// <summary>The open test has ended: the log is no longer in it, where nothing ended it before.</summary>
        private void Ended(ResultSink sink)
        {
            if (_test is not null && ReferenceEquals(sink.Test, _test))
            {
                sink.Test = null;
            }

            _test = null;
        }
    }
}

/// <summary>
/// CTest's console: each test's status line, <c>3/5 Test #3: name ....***Failed  0.01 sec</c> - <c>Failed</c> a failure,
/// <c>Timeout</c> one timed out, <c>Not Run</c> one errored, a signal or an abort (<c>***Exception: SegFault</c>,
/// <c>***SIGABRT***Exception:</c>, <c>Subprocess aborted***Exception:</c> as the CTest of a subprocess's death arranges
/// it, <c>SEGFAULT</c>, <c>Child aborted</c>) one crashed; <c>Not Run (Disabled)</c> and <c>Skipped</c> are no failures -
/// and its failed list, <c>3 - name (SEGFAULT)</c>, whose form the list of those that did not run has too. A failed test
/// is said by its own output where that output said why (a gtest's failures, a sanitizer's
/// report, printed under it by <c>--output-on-failure</c>), and by its status line where nothing did - its log range
/// running from the status line through that output, so the output is one read away; the failed list and
/// <c>Errors while running CTest</c> say only what was said, and a test only they name is said from them. The lines
/// under a failed test's status line are said as that test's own output (<see cref="ResultSink.Printed"/>).
/// </summary>
/// <remarks>
/// <para>
/// Under <c>--repeat</c> CTest runs one test several times, each run its own <c>Start</c> and status line, and prints
/// <c>k/M</c> on one of them alone: each test is told by its number, once, by the last status said of it.
/// </para>
/// <para>
/// A failed test that ran a CTest of its own has that one's lines in its output, printed as this one's are. They are told
/// apart by what CTest says of itself: from the inner one's <c>Test project</c> line to its <c>Total Test time</c> the lines
/// are its own, and a status line in a failed test's output is this CTest's only where it holds this one's total and the
/// place after the last.
/// </para>
/// </remarks>
internal sealed class CTestParser : IBuiltInParser
{
    private static readonly Regex Status = LinearRegex.Compile(@"^\s*(?:(?<place>(?<ended>\d+)/(?<total>\d+)) +)?Test +#(?<number>\d+): (?<name>.+?) \.*(?:\*\*\*| +)?(?<status>[A-Za-z][^*]*?)(?:\*\*\*)?(?:[^\s*]*:)? +(?<seconds>\d+(?:\.\d+)?) sec$");

    /// <summary>Whether <paramref name="line"/> is the row of a test that passed or was skipped.</summary>
    /// <param name="line">The line.</param>
    internal static bool IsRowOf(string line) => Status.Match(line) is { Success: true } row && row.Groups["status"].Value.Trim() is "Passed" or "Skipped";

    private static readonly Regex Start = LinearRegex.Compile(@"^\s*Start +(?<number>\d+): (?<name>.+)$");

    private static readonly Regex Listed = LinearRegex.Compile(@"^\s+\d+ - (?<name>.+) \((?<status>[^()]+)\)$");

    private static readonly Regex Summary = LinearRegex.Compile($@"^(?:(?<passed>{Ctest.SummaryPattern})|(?<time>Total Test time \(real\) = .+)|The following tests FAILED:|Output from these tests are in: .+|Use ""--rerun-failed --output-on-failure"" to re-run the failed cases verbosely\.|(?<project>Test project .+))$");

    /// <summary>What CTest says where a directory holds no test.</summary>
    private const string NoTests = "No tests were found!!!";

    private static readonly Regex Errors = LinearRegex.Compile(@"^Errors while running CTest$");

    public string Name => "ctest";

    TestTells IBuiltInParser.Tells { get; } = new(
        "ctest",
        "ctest has printed no test yet",
        "ctest says how many tests it runs with the first that ends",
        Current: null,
        OneProgram: true);

    public IResultReading Begin() => new Reading();

    /// <summary>
    /// Whether <paramref name="line"/> is one CTest itself prints - a test's start, its status, the summary, the line
    /// saying CTest met errors - and never a line of a test's own output.
    /// </summary>
    /// <param name="line">The line.</param>
    internal static bool Says(string line)
        => Status.IsMatch(line) || Start.IsMatch(line) || Summary.IsMatch(line) || Errors.IsMatch(line);

    /// <summary>How a failed test ended, from the status CTest says of it; null where it did not fail.</summary>
    internal static string? OutcomeOf(string status)
    {
        var said = status.Trim();

        // A disabled test's status line says it was not run, as one's whose program is missing does, and why in brackets.
        return said.StartsWith("Passed", StringComparison.OrdinalIgnoreCase) || said.StartsWith("Disabled", StringComparison.OrdinalIgnoreCase) || said.StartsWith("Skipped", StringComparison.OrdinalIgnoreCase)
            || said.StartsWith("Not Run (Disabled)", StringComparison.OrdinalIgnoreCase) ? null
            : said.StartsWith("Timeout", StringComparison.OrdinalIgnoreCase) ? "timedOut"
            : said.StartsWith("Not Run", StringComparison.OrdinalIgnoreCase) ? "errored"
            : said.StartsWith("Failed", StringComparison.OrdinalIgnoreCase) ? "failed"
            : "crashed";
    }

    private sealed class Reading : IResultReading
    {
        /// <summary>What another CTest's lines, printed in a failed test's output with no end said of them, leave untold.</summary>
        private const string Unended = "a failed test's output holds the lines of a ctest it ran, and not their end";

        private readonly List<FailedTest> _failed = [];
        private FailedTest? _open;
        private readonly HashSet<string> _known = new(StringComparer.Ordinal);
        private int? _errors;

        /// <summary>What each test that ended came to, by its number - none while it runs again - with the failure its last run was.</summary>
        private readonly Dictionary<string, (TestOutcome? Outcome, FailedTest? Failed)> _came = new(StringComparer.Ordinal);

        /// <summary>How many tests this CTest runs, once it has said, and how many have ended as it counts them.</summary>
        private long? _total;
        private long _ended;

        /// <summary>The CTest whose lines the open failed test's output is in, and whether that output held one's.</summary>
        private Inner? _inner;
        private bool _held;

        public LineTaken Offer(NumberedLine line, ResultSink sink)
        {
            var text = line.Text;
            var status = Status.Match(text);

            if (IsAnothers(text, status, sink.Tally))
            {
                return LineTaken.Took;
            }

            if (Says(text))
            {
                // A line of CTest's own: the output of the test binary before it ended there, and with it any test that
                // binary said began.
                sink.Test = null;
            }

            if (status.Success)
            {
                Shut(line.Number - 1);
                Tell(status, line, sink.Tally);
                return LineTaken.Took;
            }

            if (Start.Match(text) is { Success: true } start)
            {
                var number = start.Groups["number"].Value;

                Shut(line.Number - 1);
                sink.Tally.PrintsEach();
                RunsAgain(number, sink.Tally);
                sink.Tally.Began(number, start.Groups["name"].Value, line);
                return LineTaken.Took;
            }

            if (Summary.Match(text) is { Success: true } summary)
            {
                Shut(line.Number - 1);

                if (summary.Groups["project"].Success && sink.Tally.Any)
                {
                    Next(sink.Tally);
                }

                return LineTaken.Took;
            }

            if (Listed.Match(text) is { Success: true } listed)
            {
                Shut(line.Number - 1);

                var name = listed.Groups["name"].Value;

                if (_known.Add(name) && OutcomeOf(listed.Groups["status"].Value) is { } outcome)
                {
                    _failed.Add(new FailedTest(name, outcome, listed.Groups["status"].Value, null, line.Number) { Through = line.Last });
                }

                return LineTaken.Took;
            }

            if (Errors.IsMatch(text))
            {
                Shut(line.Number - 1);
                _errors ??= line.Number;
                return LineTaken.Took;
            }

            if (text == NoTests)
            {
                sink.Add(new Diagnostic("ctest", "error", null, text, Log: (line.Number, line.Last)));

                if (_total is null && _ended == 0 && !sink.Tally.AnyOpen)
                {
                    // Every test of its directory ended, for it has none.
                    sink.Tally.PrintsEach();
                    sink.Tally.AllEnded();
                }

                return LineTaken.Took;
            }

            return LineTaken.Left;
        }

        public LineTaken End(ResultSink sink)
        {
            Shut(int.MaxValue);

            // A failed test is said by its status line only where nothing printed under it - its own output, up to the next
            // line CTest printed - said why it failed: its log range runs from its status line through that output, so
            // the output is one read away.
            foreach (var failed in _failed)
            {
                // Whose output the lines under its status line are, whatever order the tests ended in.
                sink.Printed(failed.Name, failed.At + 1, failed.Through);

                if (!failed.Superseded && !sink.SaidWithin(failed.At + 1, failed.Through))
                {
                    sink.Add(new TestFailure(
                        "ctest",
                        failed.Name,
                        Message: failed.Outcome == "failed" && failed.Status == "Failed" ? null : failed.Status,
                        Duration: failed.Seconds,
                        Outcome: failed.Outcome,
                        Log: (failed.At, failed.Through)));
                }
            }

            if (_errors is { } errors && sink.Said == 0)
            {
                sink.Add(new Diagnostic("ctest", "error", null, "Errors while running CTest", Log: (errors, errors)));
            }

            _failed.Clear();
            _known.Clear();
            _came.Clear();
            _open = null;
            _errors = null;
            return LineTaken.Took;
        }

        /// <summary>
        /// Whether <paramref name="text"/> is a line of another CTest, which a failed test whose output is open ran - never
        /// one of this CTest's, though it is printed as this one's are - or a status line that says another total than
        /// this one said.
        /// </summary>
        /// <param name="text">The line.</param>
        /// <param name="status">What <see cref="Status"/> made of it.</param>
        /// <param name="tally">Told what such lines leave in doubt while their end is not read.</param>
        private bool IsAnothers(string text, Match status, TestTally tally)
        {
            if (_open is null)
            {
                return status.Success && status.Groups["place"].Success && !IsOfTotal(status);
            }

            if (status.Success)
            {
                if (_inner is null)
                {
                    return !IsNext(status, tally);
                }

                if (_inner.Takes(status) || !IsNext(status, tally))
                {
                    return true;
                }

                // The other was cut short: this one's place says how many ended, and never which began meanwhile.
                _inner = null;
                tally.Doubts(null, Unended);
                return false;
            }

            if (Start.IsMatch(text))
            {
                return _inner is not null;
            }

            if (Summary.Match(text) is { Success: true } summary)
            {
                if (summary.Groups["project"].Success)
                {
                    _inner = new Inner();
                    _held = true;
                    tally.Doubts(Unended, Unended);
                    return true;
                }

                if (summary.Groups["passed"].Success)
                {
                    // One said where the other's tests have not all ended is this one's: the other was cut short.
                    return _inner is { Whole: true };
                }

                if (summary.Groups["time"].Success && _inner is not null)
                {
                    _inner = null;
                    tally.Doubts(null, null);
                    return true;
                }

                return _held;
            }

            if (text == NoTests && _inner is not null)
            {
                _inner = null;
                tally.Doubts(null, null);
                return true;
            }

            return _held && (Listed.IsMatch(text) || Errors.IsMatch(text));
        }

        /// <summary>
        /// Whether the status line <paramref name="status"/>, in a failed test's output, is the one this CTest prints next:
        /// its total, once it has said it, at the place after the last - or, printed with no place as a repeated run's is,
        /// of a test that is running.
        /// </summary>
        private bool IsNext(Match status, TestTally tally)
            => status.Groups["place"].Success
                ? IsOfTotal(status) && ConsoleText.CountOf(status.Groups["ended"]) == _ended + 1
                : tally.Holds(status.Groups["number"].Value);

        /// <summary>Whether <paramref name="status"/> says the total this CTest did, where it has said one: it never changes.</summary>
        private bool IsOfTotal(Match status) => _total is not { } total || ConsoleText.CountOf(status.Groups["total"]) == total;

        /// <summary>Tells the status line <paramref name="status"/>: the test it ends, and how many there are.</summary>
        private void Tell(Match status, NumberedLine line, TestTally tally)
        {
            var (number, name, said) = (status.Groups["number"].Value, status.Groups["name"].Value, status.Groups["status"].Value);
            var outcome = OutcomeOf(said);

            _known.Add(name);
            tally.PrintsEach();
            RunsAgain(number, tally);

            // Its last run says what the test came to.
            if (_came.TryGetValue(number, out var before) && before.Failed is { } earlier)
            {
                earlier.Superseded = true;
            }

            if (status.Groups["place"].Success)
            {
                var place = status.Groups["place"].Value;

                if (_total is null)
                {
                    _total = ConsoleText.CountOf(status.Groups["total"]);
                    tally.Announces(_total.Value, place);
                }
                else
                {
                    tally.Says(place);
                }

                _ended = ConsoleText.CountOf(status.Groups["ended"]);
            }
            else
            {
                _ended++;
            }

            if (outcome is not null)
            {
                _open = new FailedTest(name, outcome, said.Trim(), double.TryParse(status.Groups["seconds"].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds) ? seconds : null, line.Number);
            }

            var came = outcome is not null ? TestOutcome.Failed
                : said.StartsWith("Passed", StringComparison.OrdinalIgnoreCase) ? TestOutcome.Passed
                : TestOutcome.Skipped;

            _came[number] = (came, _open);
            tally.Ended(number, came);
        }

        /// <summary>The test <paramref name="number"/> tells runs again, where it had ended: it is among those that ended no longer.</summary>
        private void RunsAgain(string number, TestTally tally)
        {
            if (_came.TryGetValue(number, out var before) && before.Outcome is { } outcome)
            {
                tally.TakesBack(outcome);
                _came[number] = (null, before.Failed);
                _ended--;
            }
        }

        /// <summary>Another CTest begins where this one's lines are over: its tests are numbered from 1 again, and its total is one more.</summary>
        private void Next(TestTally tally)
        {
            // One that found no test says no total, and ended whole.
            if (tally.AnyOpen || _ended != (_total ?? 0))
            {
                tally.Died();
            }
            else
            {
                tally.AllEnded();
            }

            tally.Awaits();
            _came.Clear();
            _total = null;
            _ended = 0;
        }

        /// <summary>The open failed test's output ends at <paramref name="through"/>: it waits, with that range, for the end.</summary>
        private void Shut(int through)
        {
            if (_open is { } open)
            {
                open.Through = Math.Max(through, open.At);
                _failed.Add(open);
            }

            _open = null;
            _inner = null;
            _held = false;
        }

        /// <summary>A failed run of a test: how it ended, and the lines from its status line through the output under it.</summary>
        private sealed class FailedTest(string name, string outcome, string status, double? seconds, int at)
        {
            public string Name { get; } = name;

            public string Outcome { get; } = outcome;

            public string Status { get; } = status;

            public double? Seconds { get; } = seconds;

            public int At { get; } = at;

            public int Through { get; set; } = at;

            /// <summary>Whether a later run of its test ended, which says what the test came to.</summary>
            public bool Superseded { get; set; }
        }

        /// <summary>Another CTest whose lines a failed test printed: how many tests it said it runs, and how many of them ended.</summary>
        private sealed class Inner
        {
            private long? _total;
            private long _ended;

            /// <summary>Whether every test it said it runs ended.</summary>
            public bool Whole => _total is not null && _ended == _total;

            /// <summary>Whether <paramref name="status"/> is the line it prints next, which it then has printed.</summary>
            public bool Takes(Match status)
            {
                if (!status.Groups["place"].Success)
                {
                    return true;
                }

                var (total, ended) = (ConsoleText.CountOf(status.Groups["total"]), ConsoleText.CountOf(status.Groups["ended"]));

                if ((_total is { } known && known != total) || ended < _ended || ended > _ended + 1)
                {
                    return false;
                }

                (_total, _ended) = (total, ended);
                return true;
            }
        }
    }
}

/// <summary>
/// <c>dart test</c>'s console: each progress line <c>00:00 +0 -1: file: name [E]</c> opening a failure, the lines under
/// it - the matcher's <c>Expected:</c> and <c>Actual:</c>, or the thrown error's own words - and its stack in the terse
/// form (<see cref="StackForms.DartFrameOf"/>). A failure whose top frame is the test framework's own
/// (<see cref="StackForms.IsDartExpectation"/>) failed an expectation; one whose top frame is any other is a thrown error,
/// read by the one reading of a Dart error (<see cref="StackForms.DartThrownOf"/>), and has errored the test, as the JSON
/// reporter says of the same test; a suite that failed to load (<c>loading file [E]</c>) has errored. The progress lines,
/// <c>Some tests failed.</c> and the <c>Failing tests:</c> list say only what was said.
/// </summary>
internal sealed class DartTestParser : IBuiltInParser
{
    /// <summary>A progress line; its clock, which its <c>failures-only</c> form leaves out.</summary>
    private static readonly Regex Progress = LinearRegex.Compile(@"^(?<clock>\d+:\d+ )?\+(?<passed>\d+)(?: ~(?<skipped>\d+))?(?: -(?<failed>\d+))?: (?<rest>.*)$");

    /// <summary>What a progress line says in place of a test once no test runs any longer, with how many of them passed only as they were run again.</summary>
    private static readonly Regex Over = LinearRegex.Compile(@"^(?:All (?:other )?tests passed!|Some tests failed\.|All tests skipped\.|No tests ran\.)(?: \(\d+ flaky\))?$");

    /// <summary>What dart says, with no count before it, where it found no test to run.</summary>
    private const string NoTests = "No tests ran.";

    /// <summary>What the compact form says in place of a test, before its last line, of the tests it skipped.</summary>
    private static readonly Regex Skipped = LinearRegex.Compile(@"^\d+ skipped tests?\.$");

    /// <summary>What a progress line says in place of a test while a test file loads; the compact form cuts the name of a long one.</summary>
    private static readonly Regex Loading = LinearRegex.Compile(@"^(?:\[[^\]]+\] )?(?:loading |\.\.\.).+\.dart$");

    /// <summary>A test's failure, which is one of several runs of it where dart runs it again as it fails.</summary>
    private static readonly Regex Failure = LinearRegex.Compile(@"^(?<name>.+) \[E\](?: \(attempt (?<run>\d+) of (?<of>\d+)\))?$");

    /// <summary>What opens a failure in its <c>github</c> form: a group named by the test, closed by <see cref="GroupEnd"/>, holding what the test printed, its error and its stack.</summary>
    private static readonly Regex Group = LinearRegex.Compile(@"^::group::❌ (?<name>.+) \(failed(?: after (?:\d+ attempts|test completion))?\)$");

    /// <summary>What closes a group of its <c>github</c> form.</summary>
    private const string GroupEnd = "::endgroup::";

    /// <summary>What its <c>github</c> form ends a run with, which alone says its counts.</summary>
    private static readonly Regex Ended = LinearRegex.Compile($"^{DartTest.GithubSummaryPattern}$");

    /// <summary>What the name of a test ends with that was still running as its <c>dart test</c> ended: it is in no count.</summary>
    private const string Incomplete = " - did not complete";

    /// <summary>What a <c>dart test</c>'s first progress line begins with.</summary>
    private const string First = "00:00 +0: ";

    private static readonly Regex Listed = LinearRegex.Compile(@"^  (?<name>\S.*)$");

    public string Name => "dart-test";

    TestTells IBuiltInParser.Tells { get; } = new(
        "dart test",
        "dart test has printed no progress yet",
        "dart test says no total as it runs",
        Current: null,
        Beside: "dart test names one test at a time of those it runs");

    public IResultReading Begin() => new Reading();

    private sealed class Reading : IResultReading
    {
        private string? _name;
        private readonly List<string> _message = [];
        private readonly List<StackFrame> _frames = [];
        private readonly HashSet<string> _said = new(StringComparer.Ordinal);
        private bool _listing;
        private int _from;
        private int _to;

        /// <summary>Whether the failure being read is a group of the <c>github</c> form, whose lines end where it is closed.</summary>
        private bool _grouped;

        /// <summary>Whether a progress line said its clock: a line without one is then a test's own.</summary>
        private bool _clocked;

        /// <summary>What the <c>dart test</c>s before this one came to, and what this one's last count line says; and whether it said that its tests are over.</summary>
        private (long Passed, long Failed, long Skipped) _before;
        private (long Passed, long Failed, long Skipped) _last;
        private bool _over;

        public LineTaken Offer(NumberedLine line, ResultSink sink)
        {
            // Its compact form writes each line over the last, with spaces over what is left of a longer one: the one a
            // person sees is the last, and each counts.
            var over = line.Text.LastIndexOf('\r');
            var text = over < 0 ? line.Text : line.Text[(over + 1)..].TrimEnd(' ');

            for (var from = 0; from <= line.Text.Length;)
            {
                var to = line.Text.IndexOf('\r', from) is >= 0 and var at ? at : line.Text.Length;

                Tell(sink, over < 0 ? line.Text : line.Text[from..to].TrimEnd(' '), line);
                from = to + 1;
            }

            if (_grouped)
            {
                _to = line.Last;

                if (text == GroupEnd)
                {
                    Close(sink);
                }
                else if (StackForms.DartFrameOf(text) is { } frame)
                {
                    _frames.Add(frame);
                }
                else if (text.Trim().Length > 0 && _frames.Count == 0)
                {
                    _message.Add(text);
                }

                return LineTaken.Took;
            }

            if (_name is not null)
            {
                if (text.StartsWith("  ", StringComparison.Ordinal) || text.Length == 0)
                {
                    if (StackForms.DartFrameOf(text) is { } frame)
                    {
                        _frames.Add(frame);
                    }
                    else if (text.Trim().Length > 0 && _frames.Count == 0)
                    {
                        _message.Add(text[2..]);
                    }

                    _to = text.Trim().Length > 0 ? line.Last : _to;
                    return LineTaken.Took;
                }

                Close(sink);
            }

            if (Group.Match(text) is { Success: true } group)
            {
                (_name, _from, _to, _grouped, _listing) = (group.Groups["name"].Value, line.Number, line.Last, true, false);
                return LineTaken.Took;
            }

            if (Ended.IsMatch(text))
            {
                return LineTaken.Took;
            }

            if (ProgressOf(text) is { } progress)
            {
                var rest = progress.Groups["rest"].Value;

                if (Failure.Match(rest) is { Success: true } failed && !IsRunAgain(failed))
                {
                    _name = failed.Groups["name"].Value;
                    _from = line.Number;
                    _to = line.Last;
                }

                _listing = false;
                return LineTaken.Took;
            }

            if (text == "Failing tests:")
            {
                _listing = true;
                return LineTaken.Took;
            }

            if (_listing && Listed.Match(text) is { Success: true } listed && _said.Contains(listed.Groups["name"].Value))
            {
                return LineTaken.Took;
            }

            _listing &= text.Length == 0;
            return LineTaken.Left;
        }

        /// <summary>The progress line <paramref name="text"/> is, where it is one of this <c>dart test</c>'s form: with its clock, or, where none said one, without.</summary>
        private Match? ProgressOf(string text)
        {
            if (Progress.Match(text) is not { Success: true } progress || (_clocked && !progress.Groups["clock"].Success))
            {
                return null;
            }

            _clocked |= progress.Groups["clock"].Success;
            return progress;
        }

        /// <summary>Whether the failure <paramref name="failed"/> says is of a run of its test that dart runs again.</summary>
        private static bool IsRunAgain(Match failed)
            => failed.Groups["run"].Success && ConsoleText.CountOf(failed.Groups["run"]) < ConsoleText.CountOf(failed.Groups["of"]);

        /// <summary>
        /// Tells a progress line's counts, and the one test it names as running. A <c>dart test</c>'s counts only grow, and
        /// nothing of it comes after it says that its tests are over but the first line of another: any other line is of a
        /// run that a test of it printed.
        /// </summary>
        private void Tell(ResultSink sink, string text, NumberedLine line)
        {
            var tally = sink.Tally;
            var none = text == NoTests;

            if (Ended.Match(text) is { Success: true } ended)
            {
                long Of(string name) => ended.Groups[name] is { Success: true } group ? ConsoleText.CountOf(group) : 0;

                if (_over)
                {
                    _before = (_before.Passed + _last.Passed, _before.Failed + _last.Failed, _before.Skipped + _last.Skipped);
                }

                // It says apart those that passed only as they were run again, which passed.
                (_last, _over) = ((Of("passed") + Of("flaky"), Of("failed"), Of("skipped")), true);
                tally.SoFar(_before.Passed + _last.Passed, _before.Failed + _last.Failed, _before.Skipped + _last.Skipped);
                tally.AllEnded();
                return;
            }

            var progress = ProgressOf(text) ?? Match.Empty;

            if (!progress.Success && !none)
            {
                return;
            }

            long Count(string name) => progress.Groups[name] is { Success: true } group ? ConsoleText.CountOf(group) : 0;

            var rest = progress.Groups["rest"].Value;
            var counts = (Passed: Count("passed"), Failed: Count("failed"), Skipped: Count("skipped"));

            if (_over && (none || text.StartsWith(First, StringComparison.Ordinal)))
            {
                // Another dart test begins where the tests of the one before are over, and counts its own from none.
                _before = (_before.Passed + _last.Passed, _before.Failed + _last.Failed, _before.Skipped + _last.Skipped);
            }
            else if (_over || counts.Passed + counts.Failed + counts.Skipped < _last.Passed + _last.Failed + _last.Skipped)
            {
                sink.Mixes("dart", line);
            }

            _over = none || Over.IsMatch(rest);
            _last = counts;
            tally.SoFar(_before.Passed + _last.Passed, _before.Failed + _last.Failed, _before.Skipped + _last.Skipped);

            if (_over)
            {
                tally.AllEnded();
            }
            else if (Loading.IsMatch(rest) || Skipped.IsMatch(rest))
            {
                tally.NoneRuns();
            }
            else if (Failure.Match(rest) is { Success: true } failed)
            {
                if (IsRunAgain(failed))
                {
                    tally.Runs(failed.Groups["name"].Value, line);
                }
                else if (failed.Groups["name"].Value is var name && name.EndsWith(Incomplete, StringComparison.Ordinal))
                {
                    tally.CutShort($"dart test says '{name[..^Incomplete.Length]}' did not complete");
                }
                else
                {
                    tally.Closes(name);
                }
            }
            else
            {
                tally.Runs(rest, line);
            }
        }

        public LineTaken End(ResultSink sink)
        {
            Close(sink);
            _listing = false;
            return LineTaken.Took;
        }

        private void Close(ResultSink sink)
        {
            if (_name is { } name)
            {
                var colon = name.IndexOf(": ", StringComparison.Ordinal);
                var loading = name.StartsWith("loading ", StringComparison.Ordinal);
                var thrown = !loading && _frames.Count > 0 && !StackForms.IsDartExpectation(_frames[0]) ? StackForms.DartThrownOf(_message, [.. _frames]) : null;
                var (expected, actual) = thrown is null ? ConsoleText.ValuesOf(_message) : (null, null);

                sink.Add(new TestFailure(
                    "dart",
                    name,
                    Name: colon > 0 && !loading ? name[(colon + 2)..] : null,
                    Class: colon > 0 && !loading ? name[..colon] : null,
                    Message: ParsedText.Joined(_message),
                    Expected: expected,
                    Actual: actual,
                    Exception: thrown,
                    Stack: thrown is null ? [.. _frames] : [],
                    Outcome: loading || thrown is not null ? "errored" : "failed",
                    Log: (_from, _to)));
                _said.Add(name);
            }

            _grouped = false;
            _name = null;
            _message.Clear();
            _frames.Clear();
        }
    }
}

/// <summary>
/// Jest's console: <c>FAIL path</c> naming the file, each <c>  ● Suite › name</c> block under it - the matcher's words with
/// its <c>Expected:</c> and <c>Received:</c>, or a thrown error's line, the code excerpt, and the V8 frames - and the
/// summary. <c>  ● Console</c> blocks are a test's own output. A failure said again under <c>Summary of all failing
/// tests</c> is said once.
/// </summary>
internal sealed class JestParser : IBuiltInParser
{
    private static readonly Regex File = LinearRegex.Compile(@"^ ?(?:FAIL|PASS) +(?<file>\S+)(?: \(\d+(?:\.\d+)? m?s\))?$");

    private static readonly Regex Bullet = LinearRegex.Compile(@"^  ● (?<name>.+)$");

    private static readonly Regex Excerpt = LinearRegex.Compile(@"^\s+(?:>\s*)?\d+ \|.*$|^\s+\|.*$");

    private static readonly Regex Thrown = LinearRegex.Compile(@"^(?<type>[A-Z][\w$]*(?:Error|Exception))(?: \[[A-Z0-9_]+\])?: (?<message>.*)$");

    private static readonly Regex Summary = LinearRegex.Compile(@"^(?:(?:Test Suites|Tests|Snapshots|Time): .+|Ran all test suites.*|Summary of all failing tests)$");

    /// <summary>What jest says of a worker that died: which test it was in is on no line, and its file's tests are in no count.</summary>
    private static readonly Regex Died = LinearRegex.Compile(@"^\s*(?:Error: )?(?:A jest worker process \(pid=|Jest worker ran out of memory and crashed|Jest worker encountered \d+ child process exceptions|Call retries were exceeded)");

    private const string CutShort = "jest says a worker of its died, or a test file never ran to its end";

    /// <summary>What jest says in place of a summary where it found no test file.</summary>
    private const string NoTests = "No tests found, exiting with code ";

    public string Name => "jest";

    TestTells IBuiltInParser.Tells { get; } = new(
        "jest",
        "jest counts its tests only once every file has run",
        "jest counts its tests only once every file has run",
        "jest prints a test file only as it ends");

    public IResultReading Begin() => new Reading();

    private sealed class Reading : IResultReading
    {
        private string? _file;
        private string? _name;
        private bool _console;
        private readonly List<string> _message = [];
        private readonly List<StackFrame> _frames = [];
        private readonly HashSet<string> _said = new(StringComparer.Ordinal);
        private int _from;
        private int _to;

        public LineTaken Offer(NumberedLine line, ResultSink sink)
        {
            var text = line.Text;

            // Whichever reading the line is: it is the message of a file's failure.
            if (Died.IsMatch(text) || (Summary.IsMatch(text) && ConsoleText.LeavesAFileOut(text, "Test Suites:")))
            {
                sink.Tally.CutShort(CutShort);
            }

            if (text.StartsWith(NoTests, StringComparison.Ordinal))
            {
                sink.Tally.SumsTotal(0);
            }

            if (_name is not null || _console)
            {
                if (Bullet.IsMatch(text) || (text.Length > 0 && !text.StartsWith("    ", StringComparison.Ordinal)))
                {
                    Close(sink);
                }
                else
                {
                    if (!_console)
                    {
                        Read(text);
                    }

                    _to = text.Length > 0 ? line.Last : _to;
                    return LineTaken.Took;
                }
            }

            if (File.Match(text) is { Success: true } file)
            {
                _file = file.Groups["file"].Value;
                return LineTaken.Took;
            }

            if (Bullet.Match(text) is { Success: true } bullet)
            {
                _console = bullet.Groups["name"].Value == "Console";
                _name = _console ? null : bullet.Groups["name"].Value;
                _from = line.Number;
                _to = line.Last;
                return LineTaken.Took;
            }

            if (!Summary.IsMatch(text))
            {
                return LineTaken.Left;
            }

            ConsoleText.SumsOf(text, "Tests:", sink.Tally);
            return LineTaken.Took;
        }

        public LineTaken End(ResultSink sink)
        {
            Close(sink);
            return LineTaken.Took;
        }

        private void Read(string text)
        {
            if (V8StackParser.FrameOf(text) is { } frame)
            {
                _frames.Add(frame);
            }
            else if (_frames.Count == 0 && !Excerpt.IsMatch(text))
            {
                _message.Add(text.Length >= 4 ? text[4..] : text);
            }
        }

        private void Close(ResultSink sink)
        {
            if (_name is { } again && !_said.Add($"{_file}\n{again}"))
            {
                sink.Again(_to, again);
            }
            else if (_name is { } name)
            {
                var message = ParsedText.Joined(_message);
                var (expected, actual) = ConsoleText.ValuesOf(_message);
                var thrown = message is not null && Thrown.Match(message.Split('\n')[0]) is { Success: true } error ? error : null;
                var separator = name.LastIndexOf(" › ", StringComparison.Ordinal);

                sink.Add(new TestFailure(
                    "jest",
                    name,
                    Name: separator > 0 ? name[(separator + 3)..] : name,
                    Class: _file,
                    Message: message,
                    Expected: expected,
                    Actual: actual,
                    Exception: thrown is null || message is null ? null : new ExceptionRecord(thrown.Groups["type"].Value, message[(message.IndexOf(": ", StringComparison.Ordinal) + 2)..], [.. _frames], []),
                    Stack: thrown is null || message is null ? [.. _frames] : [],
                    Log: (_from, _to)));
            }

            _name = null;
            _console = false;
            _message.Clear();
            _frames.Clear();
        }
    }
}

/// <summary>
/// Vitest's console: the run's <c> ❯ file (3 tests | 2 failed)</c> with a <c>× name</c> line for each failed test, then
/// under <c>Failed Tests</c> each <c> FAIL  file &gt; Suite &gt; name</c> block - its error's line, the <c>- Expected</c>
/// and <c>+ Received</c> diff, its frames <c> ❯ file:line:col</c> and the code excerpt - closed by its <c>⎯⎯⎯[1/2]⎯</c>
/// separator, and the summary. A file that failed to load, <c> FAIL  file [ file ]</c>, has errored. A test only a
/// <c>×</c> line names is said from it.
/// </summary>
internal sealed class VitestParser : IBuiltInParser
{
    private static readonly Regex Run = LinearRegex.Compile(@"^ (?:❯|✓|×) (?<file>\S+) \(\d+ tests?.*\).*$");

    private static readonly Regex Crossed = LinearRegex.Compile(@"^\s+× (?<name>.+?)(?: \d+(?:\.\d+)?m?s)?$");

    private static readonly Regex Said = LinearRegex.Compile(@"^\s+→ .+$");

    private static readonly Regex Failed = LinearRegex.Compile(@"^ FAIL  (?<file>\S+) (?:> (?<name>.+)|\[ .+ \])$");

    private static readonly Regex Frame = LinearRegex.Compile(@"^\s*❯ (?:(?<symbol>\S.*?) )?(?<file>\S+):(?<line>\d+):(?<col>\d+)$");

    private static readonly Regex Excerpt = LinearRegex.Compile(@"^\s+\d+\|.*$|^\s+\|.*$");

    private static readonly Regex Separator = LinearRegex.Compile(@"^⎯+(?:\[\d+/\d+\]⎯*| Failed (?:Tests?|Suites?) \d+ ⎯+)?$");

    private static readonly Regex Diff = LinearRegex.Compile(@"^(?<sign>[-+]) (?<value>.*)$");

    private static readonly Regex Thrown = LinearRegex.Compile(@"^(?<type>[A-Z][\w$]*(?:Error|Exception)): (?<message>.*)$");

    private static readonly Regex Summary = LinearRegex.Compile(@"^\s+(?:Test Files|Tests|Start at|Duration)  .+$");

    /// <summary>What vitest says of a worker that died: which test it was in is on no line.</summary>
    private static readonly Regex Died = LinearRegex.Compile(@"^\s*(?:Error: )?(?:\[vitest-pool[^\]]*\]: |Worker exited unexpectedly)");

    /// <summary>What vitest says of a worker that would not end, or whose calls it dropped as it ended it: only once the tests of its files had ended, or beside what it says of the worker's death.</summary>
    private static readonly Regex Outlived = LinearRegex.Compile(@"^\s*(?:Error: )?\[vitest-pool[^\]]*\]: (?:Timeout terminating |Failed to terminate |Pending methods while closing )");

    private const string CutShort = "vitest says a worker of its died, or a test file never ran to its end";

    /// <summary>What vitest says in place of a summary where it found no test file.</summary>
    private const string NoTests = "No test files found, exiting with code ";

    public string Name => "vitest";

    TestTells IBuiltInParser.Tells { get; } = new(
        "vitest",
        "vitest counts its tests only once every file has run",
        "vitest counts its tests only once every file has run",
        "vitest prints a test file only as it ends");

    public IResultReading Begin() => new Reading();

    private sealed class Reading : IResultReading
    {
        private string? _runFile;
        private readonly List<(string File, string Name, int At)> _crossed = [];
        private (string File, string? Name)? _open;
        private readonly List<string> _message = [];
        private readonly List<StackFrame> _frames = [];
        private readonly HashSet<string> _said = new(StringComparer.Ordinal);
        private int _from;
        private int _to;

        public LineTaken Offer(NumberedLine line, ResultSink sink)
        {
            var text = line.Text;

            // Whichever reading the line is: it is the message of an error no test caught.
            if ((Died.IsMatch(text) && !Outlived.IsMatch(text)) || (Summary.IsMatch(text) && ConsoleText.LeavesAFileOut(text, "Test Files ")))
            {
                sink.Tally.CutShort(CutShort);
            }

            if (text.StartsWith(NoTests, StringComparison.Ordinal))
            {
                sink.Tally.SumsTotal(0);
            }

            if (_open is not null)
            {
                if (!Separator.IsMatch(text) && !Failed.IsMatch(text) && !Summary.IsMatch(text))
                {
                    if (Frame.Match(text) is { Success: true } frame)
                    {
                        _frames.Add(new StackFrame(text.Trim(), ParsedText.FileOf(frame.Groups["file"].Value), ParsedText.Whole(frame.Groups["line"]), ParsedText.Whole(frame.Groups["col"]), Symbol: ParsedText.Text(frame.Groups["symbol"])));
                    }
                    else if (_frames.Count == 0 && !Excerpt.IsMatch(text))
                    {
                        _message.Add(text);
                    }

                    _to = text.Trim().Length > 0 ? line.Last : _to;
                    return LineTaken.Took;
                }

                Close(sink);
            }

            if (Failed.Match(text) is { Success: true } failed)
            {
                _open = (failed.Groups["file"].Value, ParsedText.Text(failed.Groups["name"]));
                _from = line.Number;
                _to = line.Last;
                return LineTaken.Took;
            }

            if (Run.Match(text) is { Success: true } run)
            {
                _runFile = run.Groups["file"].Value;
                return LineTaken.Took;
            }

            if (_runFile is not null && Crossed.Match(text) is { Success: true } crossed)
            {
                _crossed.Add((_runFile, crossed.Groups["name"].Value, line.Number));
                return LineTaken.Took;
            }

            if (_crossed.Count > 0 && Said.IsMatch(text))
            {
                return LineTaken.Took;
            }

            if (Separator.IsMatch(text) || Summary.IsMatch(text))
            {
                ConsoleText.SumsOf(text, "Tests ", sink.Tally);
                return LineTaken.Took;
            }

            return LineTaken.Left;
        }

        public LineTaken End(ResultSink sink)
        {
            Close(sink);

            foreach (var (file, name, at) in _crossed.Where(crossed => !_said.Contains($"{crossed.File}\n{crossed.Name}")))
            {
                sink.Add(new TestFailure("vitest", name, Class: file, Log: (at, at)));
            }

            _crossed.Clear();
            _said.Clear();
            _runFile = null;
            return LineTaken.Took;
        }

        private void Close(ResultSink sink)
        {
            if (_open is { } open)
            {
                var message = ParsedText.Joined(_message);
                var thrown = message is not null && Thrown.Match(message.Split('\n')[0]) is { Success: true } error ? error : null;
                var (expected, actual) = DiffOf(_message);
                var separator = open.Name?.LastIndexOf(" > ", StringComparison.Ordinal) ?? -1;

                sink.Add(new TestFailure(
                    "vitest",
                    open.Name ?? open.File,
                    Name: open.Name is { } name ? (separator > 0 ? name[(separator + 3)..] : name) : null,
                    Class: open.File,
                    Message: message,
                    Expected: expected,
                    Actual: actual,
                    Exception: thrown is null || thrown.Groups["type"].Value == "AssertionError" ? null : new ExceptionRecord(thrown.Groups["type"].Value, thrown.Groups["message"].Value, [.. _frames], []),
                    Stack: thrown is null || thrown.Groups["type"].Value == "AssertionError" ? [.. _frames] : [],
                    Outcome: open.Name is null ? "errored" : "failed",
                    Log: (_from, _to)));
                _said.Add($"{open.File}\n{open.Name}");
            }

            _open = null;
            _message.Clear();
            _frames.Clear();
        }

        /// <summary>The first value under the diff's <c>- Expected</c> and <c>+ Received</c> headings; null where it shows none.</summary>
        private static (string? Expected, string? Actual) DiffOf(List<string> message)
        {
            var headed = message.FindIndex(line => line.Trim() == "+ Received");

            if (headed < 0)
            {
                return (null, null);
            }

            var values = message.Skip(headed + 1).Select(line => Diff.Match(line)).Where(diff => diff.Success).ToList();

            return (
                values.FirstOrDefault(diff => diff.Groups["sign"].Value == "-")?.Groups["value"].Value,
                values.FirstOrDefault(diff => diff.Groups["sign"].Value == "+")?.Groups["value"].Value);
        }
    }
}
