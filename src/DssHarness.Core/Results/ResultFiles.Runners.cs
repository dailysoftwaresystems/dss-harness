using System.Globalization;
using System.Text.Json.Nodes;
using System.Xml;
using DssHarness.Core.Mutations;

namespace DssHarness.Core.Results;

/// <summary>
/// The reports of each test of the runners whose forms no earlier reader owns: doctest's XML report, Boost.Test's XML report
/// and Mocha's JSON (<see cref="ResultFiles"/>).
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
                : new ReportedTest(name, null, double.TryParse((string?)results.Attribute("duration"), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) ? seconds : null));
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
                    each(new ReportedTest(string.Join('/', [.. suites.Skip(1), reader["name"] ?? string.Empty]), null, null, !string.Equals(reader["result"], "skipped", StringComparison.Ordinal)));
                    break;

                case XmlNodeType.EndElement when reader.LocalName == "TestSuite" && suites.Count > 0:
                    suites.RemoveAt(suites.Count - 1);
                    break;
            }
        }
    }

    /// <summary>
    /// Mocha's JSON report: each test once by its full title, with its file; <c>tests</c> names them all, and <c>pending</c> and
    /// <c>failures</c> name again those that did not run and those that failed. A test did not run where the pending list names
    /// one of its file and full title, as many of them as it names so; a failed one ran, and its failure is the run's to tell.
    /// A report that breaks off after its tests names those, as far as its pending ones were read, and the break is said.
    /// </summary>
    /// <param name="tests">The tests, as <c>tests</c> lists them.</param>
    /// <param name="pending">The pending ones, as <c>pending</c> lists them.</param>
    /// <param name="each">Told each test.</param>
    private static void MochaTests(IReadOnlyList<JsonNode> tests, IReadOnlyList<JsonNode> pending, Action<ReportedTest> each)
    {
        // How many tests of each file and full title did not run: two alike, one pending, are one run and one not.
        var notRun = new Dictionary<(string File, string Full), int>();

        foreach (var test in pending.OfType<JsonObject>())
        {
            var key = KeyOf(test);

            notRun[key] = notRun.GetValueOrDefault(key) + 1;
        }

        foreach (var test in tests.OfType<JsonObject>())
        {
            var key = KeyOf(test);
            var skipped = notRun.TryGetValue(key, out var left) && left > 0;

            if (skipped)
            {
                notRun[key] = left - 1;
            }

            var seconds = NumberOf(Member(test, "duration")) / 1000 ?? (skipped ? 0 : (double?)null);

            each(new ReportedTest(key.Full, null, seconds, !skipped) { Source = TextOf(Member(test, "file")) });
        }

        static (string File, string Full) KeyOf(JsonObject test) => (TextOf(Member(test, "file")) ?? string.Empty, TextOf(Member(test, "fullTitle")) ?? string.Empty);
    }
}
