using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;
using DssHarness.Core.Json;
using DssHarness.Core.Mutations;

namespace DssHarness.Core.Results;

public static partial class ResultFiles
{
    /// <summary>
    /// Every test case of Catch2's own XML report, which holds one for each that started, its sections and its generators'
    /// runs in it; a JUnit report of Catch2's holds one for each section that asserts, and none of a test that asserts
    /// nothing. One whose program crashed is not closed, and is where the file breaks off. It is red where its overall
    /// result says <c>success="false"</c>: the report holds no other word of a case that failed, and nothing reads it for
    /// failures, which Catch2's console and its JUnit report say.
    /// </summary>
    private static void Catch2Tests(XmlReader reader, Action<ReportedTest> each)
        => JUnitReport.ElementsOf(reader, () => reader.LocalName == "TestCase", test =>
        {
            var result = test.Element("OverallResult");
            var seconds = double.TryParse((string?)result?.Attribute("durationInSeconds"), NumberStyles.Float, CultureInfo.InvariantCulture, out var took) ? took : (double?)null;

            each(new ReportedTest((string?)test.Attribute("name") ?? string.Empty, null, seconds, (string?)result?.Attribute("skips") is null or "0")
            {
                Red = (string?)result?.Attribute("success") == "false",
            });
        });

    /// <summary>
    /// The JSON reports of each test, told apart by what they begin with or hold: Dart's stream, whose first event says
    /// its protocol; Playwright's, which begins with its configuration; Mocha's, whose tests and pending ones are lists of
    /// their own; and jest's, which vitest and the reporter given <c>node --test</c> write too, a source file held at a
    /// time.
    /// </summary>
    private static string? JsonTests(TextReader text, Func<Stream> open, Action<ReportedTest> each)
    {
        using var stream = open();
        var tokens = new JsonTokens(stream);
        var found = false;
        List<JsonNode> tests = [];
        List<JsonNode> pending = [];
        List<JsonNode> failures = [];

        try
        {
            tokens.Read();

            while (tokens.Read() && tokens.TokenType == JsonTokenType.PropertyName)
            {
                var name = tokens.GetString();

                if (name == "protocolVersion")
                {
                    return Line(text.ReadLine() ?? string.Empty) is JsonObject first ? DartStream.Tests(first, text, each) : "its first line is no event of the stream";
                }

                if (name == "config")
                {
                    return PlaywrightReport.Read(open, test => Told(test, each)).Problem;
                }

                tokens.Read();

                if (name == "testResults" && tokens.TokenType == JsonTokenType.StartArray)
                {
                    found = true;

                    while (tokens.Read() && tokens.TokenType != JsonTokenType.EndArray)
                    {
                        FileTests(tokens.TakeNode(), each);
                    }

                    continue;
                }

                // Mocha's reporter names its tests, and its pending and failed ones again, in lists: read here, told once below.
                if (name is ("tests" or "pending" or "failures") && tokens.TokenType == JsonTokenType.StartArray)
                {
                    var into = name switch { "tests" => tests, "pending" => pending, _ => failures };

                    found |= name == "tests";

                    while (tokens.Read() && tokens.TokenType != JsonTokenType.EndArray)
                    {
                        // A null in the list is no test.
                        if (tokens.TakeNode() is { } test)
                        {
                            into.Add(test);
                        }
                    }

                    continue;
                }

                tokens.Skip();
            }

            if (tests.Count > 0)
            {
                MochaTests(tests, pending, failures, each);
            }

            return found ? null : "it is JSON, and names no test results";
        }
        catch (JsonException ex)
        {
            // Mocha's tests are told once its lists are read: a break after it holds some names those, as far as its
            // pending ones were read, and the break is said, so no shard passes over a report that is not whole.
            if (tests.Count > 0)
            {
                MochaTests(tests, pending, failures, each);
            }

            return $"it is no whole JSON document: {ex.Message}";
        }
    }

    /// <summary>
    /// One source file of jest's report: each of its tests, and that the file was loaded, with what it took beside them.
    /// A test that did not run - skipped, left out by a name it does not have, or still to be written - says no time, and
    /// took none; one whose status is <c>failed</c> is red, the one word of the form for a test that ran and did not pass.
    /// The file is red where its own status is <c>failed</c> and none of its tests is: it failed of itself - it could not
    /// be loaded, or what it set up or tore down threw - as Dart's loading test of a file that cannot load is red.
    /// </summary>
    private static void FileTests(JsonNode? file, Action<ReportedTest> each)
    {
        var source = TextOf(Member(file, "name")) ?? string.Empty;
        var tested = 0.0;
        var anyRed = false;

        foreach (var test in (Member(file, "assertionResults") as JsonArray ?? []).OfType<JsonObject>())
        {
            var status = TextOf(Member(test, "status"));
            var ran = status is "passed" or "failed";
            var seconds = NumberOf(Member(test, "duration")) / 1000 ?? (ran ? (double?)null : 0);

            tested += seconds ?? 0;
            anyRed |= status == "failed";
            each(new ReportedTest(TextOf(Member(test, "fullName")) ?? TextOf(Member(test, "title")) ?? string.Empty, null, seconds, ran) { Source = source, Red = status == "failed" });
        }

        var whole = (NumberOf(Member(file, "endTime")) - NumberOf(Member(file, "startTime"))) / 1000;

        each(new ReportedTest(source, null, Math.Max(0, (whole ?? 0) - tested), Ran: false)
        {
            Source = source,
            Loaded = true,
            Red = !anyRed && TextOf(Member(file, "status")) == "failed",
        });
    }

    /// <summary>
    /// A test of Playwright's report as a run reports it: one with no result was never started - the run stopped before
    /// it, or what it depends on failed - and is not reported. It is red where its last try did not pass - failed, timed
    /// out or interrupted - for a try after one that failed is a retry, and a test that passed on one is flaky, not red.
    /// </summary>
    private static void Told(PlaywrightTest test, Action<ReportedTest> each)
    {
        if (test.Results.Count > 0)
        {
            each(new ReportedTest(
                test.Title,
                null,
                test.Results.Sum(result => result.Seconds ?? 0),
                test.Results.Any(result => result.Status != "skipped"))
            {
                Source = test.Source,
                Project = test.Project,
                Red = test.Results[^1].Status is "failed" or "timedOut" or "interrupted",
            });
        }
    }

    /// <summary><paramref name="node"/>'s number, where it is a JSON number; <see langword="null"/> where it is anything else.</summary>
    internal static double? NumberOf(JsonNode? node) => node is JsonValue value && value.TryGetValue<double>(out var number) ? number : null;

    private static partial class DartStream
    {
        /// <summary>
        /// Tells <paramref name="each"/> every test of the stream that ended, with its source file, from the
        /// <paramref name="first"/> event on; what the runner hides of a run that went well - that a file was loaded, what
        /// its tests set up and tore down - is told as the file's loading. A test is red by the rule its failures are read by
        /// (<see cref="Failed"/>), an error the stream names after it ended in success among it: so each is told once the
        /// stream is read, in the order they ended - a stream a stop cut short tells every test that ended before the break.
        /// Answers what could not be read of it, or that it ends before its run did, which its last event says.
        /// </summary>
        public static string? Tests(JsonObject first, TextReader text, Action<ReportedTest> each)
        {
            var sources = new Dictionary<int, string?>();
            var started = new Dictionary<int, (string Name, int? Suite, double? At)>();
            var ended = new List<ReportedTest>();
            var endedAt = new Dictionary<int, int>();
            var whole = false;
            var unread = EventsOf(first, text, Event);

            foreach (var test in ended)
            {
                each(test);
            }

            return unread ?? (whole ? null : "it ends before its run did");

            bool Event(JsonObject held)
            {
                switch (TextOf(held["type"]))
                {
                    case "suite":
                        if (WholeOf(Member(held["suite"], "id")) is not { } suite)
                        {
                            return false;
                        }

                        sources[suite] = TextOf(Member(held["suite"], "path"));
                        return true;

                    case "testStart":
                        if (WholeOf(Member(held["test"], "id")) is not { } id)
                        {
                            return false;
                        }

                        started[id] = (TextOf(Member(held["test"], "name")) ?? string.Empty, WholeOf(Member(held["test"], "suiteID")), NumberOf(held["time"]));
                        return true;

                    case "testDone":
                        if (WholeOf(held["testID"]) is not { } done || !started.Remove(done, out var test))
                        {
                            return false;
                        }

                        var source = test.Suite is { } own ? sources.GetValueOrDefault(own) : null;
                        var hidden = FlagOf(held["hidden"]) == true;

                        endedAt[done] = ended.Count;
                        ended.Add(new ReportedTest(
                            hidden ? source ?? test.Name : test.Name,
                            null,
                            (NumberOf(held["time"]) - test.At) / 1000,
                            !hidden && FlagOf(held["skipped"]) != true) { Source = source, Loaded = hidden, Red = Failed(TextOf(held["result"])) });
                        return true;

                    case "error":
                        // An error the stream names after a test ended in success fails that test, as the protocol says.
                        if (WholeOf(held["testID"]) is { } errored && endedAt.TryGetValue(errored, out var at))
                        {
                            ended[at] = ended[at] with { Red = true };
                        }

                        return true;

                    case "done":
                        // Null where the runner was closed before every test had run.
                        whole = FlagOf(held["success"]) is not null;
                        return true;

                    default:
                        return true;
                }
            }
        }
    }
}
