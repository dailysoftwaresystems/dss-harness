using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;
using DssHarness.Core.Json;
using DssHarness.Core.Mutations;
using DssHarness.Core.Text;

namespace DssHarness.Core.Results;

/// <summary>
/// The reports of each test of the runners whose forms no earlier reader owns: doctest's XML report, Boost.Test's XML report
/// and Mocha's JSON (<see cref="ResultFiles"/>), each read for every test it names and, for the digest, for its failures:
/// these take the place of what their runner prints, so a run of them that failed is said by its report.
/// </summary>
public static partial class ResultFiles
{
    /// <summary>
    /// doctest's XML report: a <c>TestCase</c> a test case, once, under the <c>TestSuite</c> that groups the cases of a file
    /// and suite, its subcases inside it, and one <c>OverallResultsAsserts</c> a test that ran. A test case that ran is told
    /// as one, whatever it came to: a failure is the process's exit to say. The report names every test case of the program,
    /// those left out by the filters or marked to skip as <c>skipped="true"</c> with no results: those are told as loaded, not
    /// run, so a shard is held to the tests it was given and not to the rest. A listing, whose root is the same
    /// <c>doctest</c>, holds its <c>TestCase</c> elements directly under it and names no test that ran. Each case is read
    /// whole as its end is reached, so a report that breaks off gives every whole one before it. What a case took is its
    /// results' <c>duration</c>, in seconds, which doctest writes given <c>--duration=true</c>, as each shard is.
    /// </summary>
    /// <param name="reader">The report's reader, on its root.</param>
    /// <param name="each">Told each test.</param>
    private static string? DoctestTests(XmlReader reader, Action<ReportedTest> each)
    {
        var ran = false;

        JUnitReport.ElementsOf(reader, Take, test =>
        {
            // A listing's test cases stand directly under the root: none ran, whatever it says of them.
            if (!ran)
            {
                return;
            }

            var name = (string?)test.Attribute("name") ?? string.Empty;
            var results = test.Element("OverallResultsAsserts");

            each(results is null
                ? new ReportedTest(name, null, null, Ran: false) { Loaded = true }
                : new ReportedTest(name, null, DoctestSeconds(results)) { Red = DoctestRed(results) });
        });

        return ran ? null : "it is a listing of tests, and names none that ran";

        // A test case is taken. A suite is passed through, for its cases are read one at a time below it, and says that
        // what follows ran.
        bool Take()
        {
            ran |= reader.LocalName == "TestSuite";

            return reader.LocalName == "TestCase";
        }
    }

    /// <summary>
    /// Boost.Test's XML report (<c>--report_format=XML --report_level=detailed</c>): a <c>TestCase</c> a unit that ran, under
    /// the <c>TestSuite</c> elements that name its path from the master suite, told by its path. The units that did not run
    /// are in the suites' counts alone, and the master suite's name is no part of a path.
    /// </summary>
    /// <param name="reader">The report's reader, on its root.</param>
    /// <param name="each">Told each test.</param>
    private static void BoostTests(XmlReader reader, Action<ReportedTest> each)
    {
        var suites = new List<string>();

        while (reader.Read())
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Element when reader.LocalName == "TestSuite":
                    suites.Add(reader["name"] ?? string.Empty);
                    break;

                case XmlNodeType.Element when reader.LocalName == "TestCase":
                    each(new ReportedTest(string.Join('/', [.. suites.Skip(1), reader["name"] ?? string.Empty]), null, null, !string.Equals(reader["result"], "skipped", StringComparison.Ordinal))
                    {
                        Red = BoostRed(reader["result"]),
                    });
                    break;

                case XmlNodeType.EndElement when reader.LocalName == "TestSuite" && suites.Count > 0:
                    suites.RemoveAt(suites.Count - 1);
                    break;
            }
        }
    }

    /// <summary>
    /// doctest's XML report read for its failures: each test case that ran and did not pass - its results say
    /// <c>test_case_success="false"</c>, so an expected failure is none - a failure by its name, of its suite where the
    /// <c>TestSuite</c> around it names one, with what it took. What failed is the first of what doctest wrote of it, at any
    /// depth of its subcases: an assertion that failed, said as doctest's console says it (<c>CHECK( 1 == 2 ) is NOT
    /// correct!</c>, then its values), or that threw; a message of an error; or what the case itself threw, which has
    /// <c>errored</c> it - or <c>crashed</c> it, where doctest says a crash. Its place is that one's, else the case's.
    /// </summary>
    /// <param name="reader">The report's reader, on its root.</param>
    /// <param name="into">Gathers each failure.</param>
    /// <returns>Why it names no test that ran - it is a listing; <see langword="null"/> where it was read.</returns>
    private static string? DoctestFailures(XmlReader reader, ResultDigest.Gathering into)
    {
        var ran = false;
        string? suite = null;

        JUnitReport.ElementsOf(reader, Take, test =>
        {
            if (ran && test.Element("OverallResultsAsserts") is { } results && DoctestRed(results))
            {
                into.Add(DoctestFailure(test, suite, results));
            }
        });

        return ran ? null : "it is a listing of tests, and names none that ran";

        // A test case is taken; a suite is passed through, says what follows ran, and names the cases below it.
        bool Take()
        {
            if (reader.LocalName == "TestSuite")
            {
                (ran, suite) = (true, reader["name"]);
            }

            return reader.LocalName == "TestCase";
        }
    }

    /// <summary>
    /// Whether a test case of doctest's report that ran did not pass: its results say <c>test_case_success="false"</c>, so an
    /// expected failure is none. The one rule its failures and its tests are both read by.
    /// </summary>
    private static bool DoctestRed(XElement results) => (string?)results.Attribute("test_case_success") == "false";

    /// <summary>
    /// Whether a test case of Boost.Test's report whose <c>result</c> is <paramref name="result"/> did not pass: it says a
    /// result, and neither <c>passed</c> nor <c>skipped</c>. The one rule its failures and its tests are both read by.
    /// </summary>
    private static bool BoostRed(string? result) => result is { } said && said is not ("passed" or "skipped");

    /// <summary>What a test case of doctest's report took, in seconds, as its results say given <c>--duration=true</c>; null where they do not.</summary>
    private static double? DoctestSeconds(XElement results)
        => double.TryParse((string?)results.Attribute("duration"), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) ? seconds : null;

    /// <summary>One test case of doctest's report that did not pass, as <see cref="DoctestFailures"/> reads it.</summary>
    private static TestFailure DoctestFailure(XElement test, string? suite, XElement results)
    {
        var name = (string?)test.Attribute("name") ?? string.Empty;
        var failed = test.Descendants().FirstOrDefault(element => element.Name.LocalName switch
        {
            "Expression" => (string?)element.Attribute("success") == "false",
            "Message" => (string?)element.Attribute("type") is "ERROR" or "FATAL ERROR",
            "Exception" => element.Parent?.Name.LocalName != "Expression",
            _ => false,
        });
        var place = failed?.Attribute("filename") is null ? test : failed;
        var owner = suite is { Length: > 0 } ? suite : null;

        return new TestFailure(
            "doctest",
            name,
            Name: owner is null ? null : name,
            Class: owner,
            Message: ParsedText.Message(failed is null ? null : Said(failed)),
            File: ParsedText.FileOf((string?)place.Attribute("filename")),
            Line: int.TryParse((string?)place.Attribute("line"), NumberStyles.None, CultureInfo.InvariantCulture, out var line) && line > 0 ? line : null,
            Duration: DoctestSeconds(results),
            Outcome: failed is { Name.LocalName: "Exception" } thrown ? ((string?)thrown.Attribute("crash") == "true" ? "crashed" : "errored") : "failed");

        // What doctest's console says of what failed.
        static string Said(XElement failed)
        {
            string Of(string child) => failed.Element(child)?.Value.Trim() ?? string.Empty;

            var type = (string?)failed.Attribute("type") ?? string.Empty;

            return failed.Name.LocalName switch
            {
                "Expression" when failed.Element("Exception") is { } threw => $"{type}( {Of("Original")} ) THREW exception: \"{threw.Value.Trim()}\"",
                "Expression" when failed.Element("Expanded") is not null => $"{type}( {Of("Original")} ) is NOT correct!\n  values: {type}( {Of("Expanded")} )",
                "Expression" => $"{type}( {Of("Original")} ) is NOT correct!",
                "Message" => Of("Text"),
                _ => $"test case THREW exception: {failed.Value.Trim()}",
            };
        }
    }

    /// <summary>
    /// Boost.Test's XML report read for its failures: each test case whose <c>result</c> is not <c>passed</c> nor
    /// <c>skipped</c> a failure by its path from the master suite - <c>aborted</c>, by what it threw or a fatal error,
    /// <c>errored</c>; <c>timed-out</c> <c>timedOut</c>; any other <c>failed</c>. The report says no message: what each
    /// assertion said is its log's, which the console holds.
    /// </summary>
    /// <param name="reader">The report's reader, on its root.</param>
    /// <param name="into">Gathers each failure.</param>
    private static void BoostFailures(XmlReader reader, ResultDigest.Gathering into)
    {
        var suites = new List<string>();

        while (reader.Read())
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Element when reader.LocalName == "TestSuite":
                    suites.Add(reader["name"] ?? string.Empty);
                    break;

                case XmlNodeType.Element when reader.LocalName == "TestCase" && BoostRed(reader["result"]):
                    var result = reader["result"];

                    into.Add(new TestFailure(
                        "boost",
                        string.Join('/', [.. suites.Skip(1), reader["name"] ?? string.Empty]),
                        Outcome: result switch
                        {
                            "aborted" => "errored",
                            "timed-out" => "timedOut",
                            _ => "failed",
                        }));
                    break;

                case XmlNodeType.EndElement when reader.LocalName == "TestSuite" && suites.Count > 0:
                    suites.RemoveAt(suites.Count - 1);
                    break;
            }
        }
    }

    /// <summary>
    /// Mocha's JSON report read for its failures: each that <c>failures</c> names - a test, or a hook - a failure by its full
    /// title, with its file and what it took, its message the error's, and its stack read by the one reading of V8's frames
    /// (<see cref="V8StackParser.FrameOf"/>). Read a token at a time, every other member passed by; a report that breaks off
    /// gives every failure before the break, and the break is said.
    /// </summary>
    /// <param name="open">Opens the report.</param>
    /// <param name="into">Gathers each failure.</param>
    private static string? MochaFailures(Func<Stream> open, ResultDigest.Gathering into)
    {
        using var stream = open();
        var tokens = new JsonTokens(stream);

        try
        {
            tokens.Read();

            while (tokens.Read() && tokens.TokenType == JsonTokenType.PropertyName)
            {
                var name = tokens.GetString();

                tokens.Read();

                if (name == "failures" && tokens.TokenType == JsonTokenType.StartArray)
                {
                    while (tokens.Read() && tokens.TokenType != JsonTokenType.EndArray)
                    {
                        if (tokens.TakeNode() is JsonObject failed)
                        {
                            into.Add(MochaFailure(failed));
                        }
                    }

                    continue;
                }

                tokens.Skip();
            }

            return null;
        }
        catch (JsonException ex)
        {
            return $"it is no whole JSON document: {ex.Message}";
        }
    }

    /// <summary>One failure of Mocha's report, as <see cref="MochaFailures"/> reads it.</summary>
    private static TestFailure MochaFailure(JsonObject failed)
    {
        var error = Member(failed, "err");
        var file = TextOf(Member(failed, "file"));
        var stack = TextOf(Member(error, "stack"));

        return new TestFailure(
            "mocha",
            TextOf(Member(failed, "fullTitle")) is { Length: > 0 } full ? full : TextOf(Member(failed, "title")) is { Length: > 0 } title ? title : file ?? "mocha",
            Name: TextOf(Member(failed, "title")),
            Message: ParsedText.Message(TextOf(Member(error, "message"))),
            File: ParsedText.FileOf(file),
            Stack: stack is null ? Array.Empty<StackFrame>() : [.. LineEnds.Lines(stack).Select(V8StackParser.FrameOf).OfType<StackFrame>()],
            Duration: NumberOf(Member(failed, "duration")) / 1000);
    }

    /// <summary>
    /// Mocha's JSON report: each test once by its full title, with its file; <c>tests</c> names them all, and <c>pending</c> and
    /// <c>failures</c> name again those that did not run and those that failed. A test did not run where the pending list names
    /// one of its file and full title, as many of them as it names so; it is red where the failures list - what its failures
    /// are read from (<see cref="MochaFailures"/>) - names one of its file and full title, as many as it names so. A failure
    /// it names no test by - a hook's, whose full title is the hook's - is told after the tests as a red failure of its file
    /// that is no test (<see cref="ReportedTest.Loaded"/>), as jest's file that failed of itself is: the tests the hook stood
    /// before ran not, and are not red, so nothing else says it. A report that breaks off after its tests names those, as far
    /// as its pending and failed ones were read, and the break is said.
    /// </summary>
    /// <param name="tests">The tests, as <c>tests</c> lists them.</param>
    /// <param name="pending">The pending ones, as <c>pending</c> lists them.</param>
    /// <param name="failures">The failed ones, as <c>failures</c> lists them.</param>
    /// <param name="each">Told each test.</param>
    private static void MochaTests(IReadOnlyList<JsonNode> tests, IReadOnlyList<JsonNode> pending, IReadOnlyList<JsonNode> failures, Action<ReportedTest> each)
    {
        var told = tests.OfType<JsonObject>().ToList();
        var notRun = MochaNotRun(told, pending);

        // Red where the failures list names it as the pending list names one that did not run - two alike, one failed, are
        // one red and one not - counted among the tests that ran alone: one that did not run never failed.
        var hooks = new List<JsonObject>();
        var red = MochaNamed(told, failures, at => !notRun[at], hooks);

        for (var at = 0; at < told.Count; at++)
        {
            var seconds = NumberOf(Member(told[at], "duration")) / 1000 ?? (notRun[at] ? 0 : (double?)null);

            each(new ReportedTest(TextOf(Member(told[at], "fullTitle")) ?? string.Empty, null, seconds, !notRun[at]) { Source = TextOf(Member(told[at], "file")), Red = red[at] });
        }

        foreach (var hook in hooks)
        {
            var file = TextOf(Member(hook, "file"));

            each(new ReportedTest(TextOf(Member(hook, "fullTitle")) ?? TextOf(Member(hook, "title")) ?? file ?? string.Empty, null, null, Ran: false)
            {
                Source = file,
                Loaded = true,
                Red = true,
            });
        }
    }

    /// <summary>
    /// Which of Mocha's tests did not run, as its JSON says by its lists - a dry run's listing and a run's report alike: the
    /// one owner of that rule. A test did not run where the pending list names one of its file and full title, as many of
    /// them as it names so: two alike, one pending, are one run and one not, the first of them in the list's order the one
    /// that did not (<see cref="MochaNamed"/>).
    /// </summary>
    /// <param name="tests">The tests, as <c>tests</c> lists them.</param>
    /// <param name="pending">The pending ones, as <c>pending</c> lists them; an entry that is no object names none.</param>
    /// <returns>For each of <paramref name="tests"/>, in its order, whether it did not run.</returns>
    internal static IReadOnlyList<bool> MochaNotRun(IReadOnlyList<JsonNode?> tests, IEnumerable<JsonNode?> pending)
        => MochaNamed(tests, pending, among: null);

    /// <summary>
    /// Which of Mocha's tests one of its lists names again - <c>pending</c>, <c>failures</c> - by its file and full title: as
    /// many of them as the list names so, the first of them in the tests' order that may be named the ones that are. The
    /// one reading of a list against the tests, which what did not run (<see cref="MochaNotRun"/>) and what is red
    /// (<see cref="MochaTests"/>) both make.
    /// </summary>
    /// <param name="tests">The tests, as <c>tests</c> lists them.</param>
    /// <param name="listed">The list that names some of them again; an entry that is no object names none.</param>
    /// <param name="among">Which of the tests, by their place, the list may name; null for every one.</param>
    /// <param name="unnamed">Gathers each entry of the list that names none of the tests, in the list's order, where given.</param>
    /// <returns>For each of <paramref name="tests"/>, in its order, whether the list names it.</returns>
    private static bool[] MochaNamed(IReadOnlyList<JsonNode?> tests, IEnumerable<JsonNode?> listed, Func<int, bool>? among, List<JsonObject>? unnamed = null)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(listed);

        // How many tests of each file and full title the list names.
        var named = new Dictionary<(string File, string Full), int>();

        foreach (var test in listed.OfType<JsonObject>())
        {
            var key = KeyOf(test);

            named[key] = named.GetValueOrDefault(key) + 1;
        }

        var said = new bool[tests.Count];

        for (var at = 0; at < tests.Count; at++)
        {
            var key = KeyOf(tests[at]);

            if ((among is null || among(at)) && named.TryGetValue(key, out var left) && left > 0)
            {
                named[key] = left - 1;
                said[at] = true;
            }
        }

        // What is left of the list names no test: each entry of it, as many of one file and full title as are left.
        if (unnamed is not null)
        {
            foreach (var entry in listed.OfType<JsonObject>())
            {
                var key = KeyOf(entry);

                if (named.TryGetValue(key, out var left) && left > 0)
                {
                    named[key] = left - 1;
                    unnamed.Add(entry);
                }
            }
        }

        return said;

        static (string File, string Full) KeyOf(JsonNode? test) => (TextOf(Member(test, "file")) ?? string.Empty, TextOf(Member(test, "fullTitle")) ?? string.Empty);
    }
}
