using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;
using DssHarness.Core.Json;
using DssHarness.Core.Mutations;
using DssHarness.Core.Text;

namespace DssHarness.Core.Results;

/// <summary>
/// The structured results a tool writes as data, read where they are: one owner of the forms the tools the tool runs
/// can be asked to leave behind - a TRX (<c>dotnet test --logger trx</c>, Microsoft's TRX extension's <c>--report-trx</c>, xUnit v3's <c>--report-xunit-trx</c>), the JUnit XML
/// family (ctest <c>--output-junit</c>, gtest <c>--gtest_output=xml</c>, Catch2, jest-junit, vitest), Dart's
/// <c>--reporter json</c> stream, a SARIF log (csc <c>-errorlog</c> in its 1.0 and 2.1 forms, gcc 13 and later
/// <c>-fdiagnostics-format=sarif-file</c>, clang <c>-fdiagnostics-format=sarif</c>), and the reports that take the place of
/// what their runner prints - doctest's own XML, Boost.Test's XML report and Mocha's JSON - each read for its failures
/// (<see cref="DoctestFailures"/>, <see cref="BoostFailures"/>, <see cref="MochaFailures"/>); and, of the tests a run reported
/// alone (<see cref="ReadTests"/>), Catch2's and doctest's own XML, Boost.Test's XML report, and the JSON of jest, vitest,
/// Playwright and Mocha. A file a tool wrote as data is
/// gathered ahead of the phase's log, for what a file holds is typed already, and the log is read beside it for what it
/// lacks (<see cref="PhaseDigest"/>); what a JUnit case's own test printed - its failure's body, its <c>system-out</c> and
/// <c>system-err</c> - is read by the phase's parsers, a stack by its runtime's own form (<see cref="JUnitFailures"/>).
/// Each is read as a stream - an XML form a test result at a time, the Dart stream a line at a time, a SARIF log a
/// result at a time - so no file is held whole for its size, and each is read to its end: a file a crash cut short gives
/// every finding before the break, and the break is said, never thrown. Its places are read as a log's are, by one owner
/// (<see cref="ParsedText.FileOf"/>): a <c>file:</c> URI as the path it names, any other text as the tool wrote it - and
/// read against the tree in one place (<see cref="ResultDigest.WithInTree(Func{string, string?}, Func{string, string, string?})"/>); its texts are
/// masked as they are gathered (<see cref="ResultDigest.Gathering.Through"/>).
/// </summary>
public static partial class ResultFiles
{
    /// <summary>What a .NET test program's file ends in, where it ends in anything.</summary>
    private static readonly string[] ProgramEndings = [".dll", ".exe"];

    /// <summary>
    /// Reads the results file <paramref name="open"/> opens, by its own shape - an XML root a form owns, or JSON of one
    /// form's shape, never by its name - gathering every diagnostic and failure it holds into <paramref name="into"/>, and
    /// answers what could not be read of it: why it is none of the forms, or where it broke off; <see langword="null"/>
    /// where it was read whole.
    /// </summary>
    /// <param name="open">Opens the file; opened again where a form is read from its start a second way.</param>
    /// <param name="into">Gathers what the file holds.</param>
    /// <param name="parsers">
    /// The parsers chosen for the phase that wrote it, which read what a JUnit case's own test printed
    /// (<see cref="JUnitFailures"/>); none where no phase is known, and a case's output is then read by none.
    /// </param>
    /// <exception cref="IOException">The file could not be read.</exception>
    public static string? Read(Func<Stream> open, ResultDigest.Gathering into, IReadOnlyList<IResultParser> parsers)
    {
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(parsers);

        using var text = Opened(open);

        return text.Peek() switch
        {
            '<' => Xml(text, () => TextOf(open), into, parsers),
            '{' => Json(text, open, into),
            _ => "it is no XML and no JSON",
        };
    }

    /// <summary>
    /// Reads every test the report <paramref name="open"/> opens names - passed, red, skipped or disabled alike - by the
    /// report's own shape: a TRX, whose definitions say the class and the method each of its results is of; a JUnit
    /// report; Catch2's own XML, doctest's own XML or Boost.Test's XML report; or JSON, jest's and vitest's, Playwright's,
    /// Mocha's, or Dart's stream. Each is told as it is read, so a file a crash cut short gives what stands before the
    /// break.
    /// </summary>
    /// <param name="open">Opens the file; opened again where it is JSON, or is no XML that reads.</param>
    /// <param name="each">Told each test, once for each result it has.</param>
    /// <returns>Why it names no tests, or where it broke off; <see langword="null"/> where it was read whole.</returns>
    /// <exception cref="IOException">The file could not be read.</exception>
    public static string? ReadTests(Func<Stream> open, Action<ReportedTest> each)
    {
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(each);

        using var text = Opened(open);

        return text.Peek() switch
        {
            '<' => XmlTests(text, () => TextOf(open), each),
            '{' => JsonTests(text, open, each),
            _ => "it is no XML and no JSON, one of which every report of each test is",
        };
    }

    /// <summary>The XML reports of each test, by their roots (<see cref="ReadTests"/>).</summary>
    private static string? XmlTests(TextReader text, Func<TextReader> open, Action<ReportedTest> each)
    {
        try
        {
            using var reader = JUnitReport.ReaderOf(text);

            switch (JUnitReport.RootOf(reader))
            {
                case "TestRun":
                    TrxTests(reader, each);
                    return null;

                case "testsuites" or "testsuite":
                    JUnitTests(reader, each);
                    return null;

                case "Catch2TestRun":
                    Catch2Tests(reader, each);
                    return null;

                case "doctest":
                    return DoctestTests(reader, each);

                case "TestResult":
                    BoostTests(reader, each);
                    return null;

                case var root:
                    return $"its root is '{root}', which names no test results";
            }
        }
        catch (XmlException ex)
        {
            return JUnitReport.Unread(ex, open);
        }
    }

    /// <summary>
    /// Every case of a JUnit report as a test. Catch2 writes a test's sections as cases of their own right after it, each
    /// saying what stood in itself alone (<see cref="JUnitCase.Sectioned"/>), so a test of it is told after them, as the
    /// worst of itself and them - red where one is, else not run where one skipped, as Catch2's own report has it. Each
    /// section is told by its own name too, for nothing in the report says it is no test a person named so.
    /// </summary>
    private static void JUnitTests(XmlReader reader, Action<ReportedTest> each)
    {
        ReportedTest? whole = null;

        try
        {
            JUnitReport.CasesOf(reader, @case =>
            {
                var (_, name, owner) = Named(@case);
                var test = new ReportedTest(name, owner, @case.Time, !@case.Skipped) { Source = @case.Source, Red = @case.RanRed, Within = @case.Within };

                if (@case.Sectioned && whole is { } held && held.Class == owner && name.Length > held.Name.Length && name[held.Name.Length] == '/' && name.StartsWith(held.Name, StringComparison.Ordinal))
                {
                    whole = held with { Ran = held.Ran && test.Ran, Red = held.Red || test.Red };
                    each(test);
                    return;
                }

                Tell();

                if (@case.Sectioned)
                {
                    whole = test;
                }
                else
                {
                    each(test);
                }
            });
        }
        finally
        {
            Tell();
        }

        void Tell()
        {
            if (whole is { } told)
            {
                whole = null;
                each(told);
            }
        }
    }

    /// <summary>The text of the file <paramref name="open"/> opens, its byte order mark read for what it says.</summary>
    private static StreamReader TextOf(Func<Stream> open) => new(open(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

    /// <summary>The same text, read past the blanks it begins with: what stands first there says which form it is.</summary>
    private static StreamReader Opened(Func<Stream> open)
    {
        var text = TextOf(open);

        while (text.Peek() is var next && next >= 0 && char.IsWhiteSpace((char)next))
        {
            text.Read();
        }

        return text;
    }

    /// <summary>The XML forms: a TRX by its root, a JUnit report by the mutation arm's reader, which owns that form - each through the one guarded reader.</summary>
    private static string? Xml(TextReader text, Func<TextReader> open, ResultDigest.Gathering into, IReadOnlyList<IResultParser> parsers)
    {
        try
        {
            using var reader = JUnitReport.ReaderOf(text);

            switch (JUnitReport.RootOf(reader))
            {
                case "TestRun":
                    Trx(reader, into);
                    return null;

                case "testsuites" or "testsuite":
                    JUnitReport.CasesOf(reader, @case =>
                    {
                        if (@case.RanRed)
                        {
                            JUnitFailures(@case, parsers, into);
                        }
                    });

                    return null;

                case "doctest":
                    return DoctestFailures(reader, into);

                case "TestResult":
                    BoostFailures(reader, into);
                    return null;

                case var root:
                    return $"its root is '{root}', and none of the results forms owns it";
            }
        }
        catch (XmlException ex)
        {
            return JUnitReport.Unread(ex, open);
        }
    }

    /// <summary>
    /// A JUnit case that failed, gathered (<see cref="JUnitFailure"/>) with what its own test printed
    /// (<see cref="JUnitCase.Output"/>: its failure's body, its <c>system-out</c>, its <c>system-err</c>) read by the
    /// phase's parsers, as the lines its test printed - none of them a log's, so nothing read there has a log range. The
    /// case is said through one failure they find (<see cref="ResultDigest.Gathering.SaidThroughOf"/>: the crash its
    /// program died of where it crashed or timed out, else the first) and takes from it what it lacks
    /// (<see cref="ResultDigest.Gathering.SaidThrough"/>): that failure's stack and its thrown error - a body's stack read by
    /// its runtime's own stack form - its place where the case names none, what was expected and what there was, its
    /// message where the case says only how its test ended, and its crash where the case says its test merely failed and
    /// the failure is the crash its program died of, for that test and the case are one failure; the case is gathered said
    /// through it, so the log's printing of it is no second failure. Where they find no failure, the case takes its place
    /// from the first error they find (<see cref="ResultDigest.Gathering.PlacedBy"/>); where they find neither and the case
    /// says only how its test ended, its message is what its test printed, whole. Every other failure and every diagnostic
    /// they find is gathered as its own: what the test printed is never set aside. Each failure read there is the case's
    /// test's printing, so the log's printing of it under that test's output is its own, whatever order the console printed
    /// the tests in. A case said through none - the file kept none of its test's output, or nothing typed in it - is said
    /// through what the console printed under that test's own output, by the same rule
    /// (<see cref="ResultDigest.Gathering.Beside"/>).
    /// </summary>
    private static void JUnitFailures(JUnitCase @case, IReadOnlyList<IResultParser> parsers, ResultDigest.Gathering into)
    {
        var failure = JUnitFailure(@case);

        // How the program that printed a case's own output ended is not known: no results file says it.
        var found = @case.Output.Count == 0 ? null : PhaseParsers.FindingsOf(PhaseParsers.Numbered(@case.Output), parsers, _ => { }, () => null);
        List<TestFailure> failures = [.. (found?.Failures ?? []).Select(printed => printed with { Log = null })];
        List<Diagnostic> diagnostics = [.. (found?.Diagnostics ?? []).Select(printed => printed with { Log = null })];
        var through = ResultDigest.Gathering.SaidThroughOf(failures, failure.Outcome);
        var untold = @case.SaysOnlyHowItEnded;

        if (through is not null)
        {
            failure = ResultDigest.Gathering.SaidThrough(failure, through, untold);
        }
        else if (diagnostics.FirstOrDefault(diagnostic => diagnostic.Severity == "error") is { } error)
        {
            failure = ResultDigest.Gathering.PlacedBy(failure, error);
        }
        else if (untold && string.Join("\n", @case.Output).Trim() is { Length: > 0 } printed)
        {
            failure = failure with { Message = printed };
            untold = false;
        }

        into.Add(failure, through, untold);

        foreach (var diagnostic in diagnostics)
        {
            into.Add(diagnostic);
        }

        foreach (var other in failures)
        {
            if (!ReferenceEquals(other, through))
            {
                into.AddPrintedBy(other, failure.Id);
            }
        }
    }

    /// <summary>
    /// How a JUnit case is named: whole, by its name and by its class, the two as the report writes them, so a name with a
    /// dot of its own keeps it. A case whose class is its own name - CTest names each test so - is named once, with no class:
    /// the report's reader keeps the case's id as an arm declares it (<c>classname.name</c>), and the test is named as the
    /// person who wrote it does. One that names its file beside them is another runner's, a test named as its class is, and
    /// keeps both.
    /// </summary>
    private static (string Named, string Name, string? Class) Named(JUnitCase @case)
        => @case.Class == @case.Name && @case.Source is null ? (@case.Name, @case.Name, null)
            : (@case.Class is null ? @case.Name : @case.Id, @case.Name, @case.Class);

    /// <summary>
    /// A JUnit case that failed, as a failure: how it is named (<see cref="Named"/>), what it said, where, and how long. One
    /// with neither a class nor a name written twice has its id alone.
    /// </summary>
    private static TestFailure JUnitFailure(JUnitCase @case)
    {
        var (named, name, owner) = Named(@case);

        return new TestFailure(
            "junit",
            named,
            Name: owner is not null || named != @case.Id ? name : null,
            Class: owner,
            Message: ParsedText.Message(@case.Message),
            File: @case.File,
            Line: @case.Line,
            Duration: @case.Time,
            Outcome: @case.Outcome ?? "failed");
    }

    /// <summary>
    /// A TRX's results, one <c>UnitTestResult</c> held at a time: each that failed - <c>Failed</c>, <c>Error</c>,
    /// <c>Timeout</c>, <c>Aborted</c> or <c>Disconnected</c> - with its message and its stack, read by the one owner of the
    /// .NET forms (<see cref="StackForms"/>): where the message is a thrown error's, as a test framework writes one with
    /// its inner exceptions under it, that error's record holds the stack, each inner one's frames under it; an
    /// assertion's stack is its own. One with inner results (a data-driven test's rows) is read by each row. A test not
    /// run - <c>NotExecuted</c>, a skip - is no failure.
    /// </summary>
    private static void Trx(XmlReader reader, ResultDigest.Gathering into)
        => JUnitReport.ElementsOf(reader, () => reader.LocalName == "UnitTestResult", result =>
        {
            foreach (var failure in TrxFailures(result))
            {
                into.Add(failure);
            }
        });

    /// <summary>
    /// Every result of a TRX, named by the class and the method its test's definition says. The definitions stand after the
    /// results, and a result's own name is only how the test is shown - a name of its own, a theory's row - so each is held
    /// by its test's id until its definition is met, which says the program that holds it too (<c>codeBase</c>), by whose name,
    /// its project's, it is told apart from another program's of one name; one whose definition never is, in a file cut short, is told by the
    /// name it is shown by. One not run is <c>NotExecuted</c> - skipped - or <c>NotRunnable</c>, as Microsoft.Testing.Platform
    /// writes one left for a run that asks for it.
    /// </summary>
    private static void TrxTests(XmlReader reader, Action<ReportedTest> each)
    {
        var waiting = new Dictionary<string, List<ReportedTest>>(StringComparer.Ordinal);

        try
        {
            JUnitReport.ElementsOf(reader, () => reader.LocalName is "UnitTestResult" or "UnitTest", element =>
            {
                if (element.Name.LocalName == "UnitTestResult")
                {
                    var id = (string?)element.Attribute("testId") ?? string.Empty;

                    if (!waiting.TryGetValue(id, out var results))
                    {
                        waiting[id] = results = [];
                    }

                    var outcome = (string?)element.Attribute("outcome");

                    results.Add(new ReportedTest(
                        (string?)element.Attribute("testName") ?? string.Empty,
                        null,
                        SecondsOf(element),
                        outcome is not ("NotExecuted" or "NotRunnable")) { Red = TrxFailedAs(outcome) is not null });
                }
                else if (element.Elements().FirstOrDefault(child => child.Name.LocalName == "TestMethod") is { } method
                    && (string?)method.Attribute("name") is { Length: > 0 } name
                    && waiting.Remove((string?)element.Attribute("id") ?? string.Empty, out var defined))
                {
                    // Its file's name without the ending, by the system the tests ran on, whichever reads it. One compiled ahead of its run has none off Windows: its name's own dots stay.
                    var program = ((string?)method.Attribute("codeBase"))?.Split('/', '\\')[^1];
                    var ending = program is null ? null : ProgramEndings.FirstOrDefault(end => program.EndsWith(end, StringComparison.OrdinalIgnoreCase));
                    var project = program is { Length: > 0 } ? program[..^(ending?.Length ?? 0)] : null;

                    foreach (var result in defined)
                    {
                        each(result with { Name = name, Class = (string?)method.Attribute("className"), Project = project });
                    }
                }
            });
        }
        finally
        {
            foreach (var result in waiting.Values.SelectMany(results => results))
            {
                each(result);
            }
        }
    }

    /// <summary>How long a TRX's result says it took; null where it says nothing that is a time.</summary>
    private static double? SecondsOf(XElement result)
        => TimeSpan.TryParse((string?)result.Attribute("duration"), CultureInfo.InvariantCulture, out var took) && took >= TimeSpan.Zero
            ? took.TotalSeconds
            : null;

    /// <summary>
    /// How a TRX result whose <c>outcome</c> is <paramref name="outcome"/> failed - <c>Failed</c>, <c>Error</c>,
    /// <c>Timeout</c>, <c>Aborted</c> or <c>Disconnected</c> - as a failure says it; <see langword="null"/> where it did not
    /// fail. The one rule a result of the form is red by, which its failures and its tests are both read by: a result with
    /// rows says the worst of them.
    /// </summary>
    /// <param name="outcome">The result's <c>outcome</c>, as the file writes it.</param>
    internal static string? TrxFailedAs(string? outcome)
        => outcome switch
        {
            "Failed" => "failed",
            "Error" => "errored",
            "Timeout" => "timedOut",
            "Aborted" or "Disconnected" => "crashed",
            _ => null,
        };

    /// <summary>One TRX result's failures: its own where it holds no rows, else each row's.</summary>
    private static IEnumerable<TestFailure> TrxFailures(XElement result)
    {
        var rows = result.Elements().Where(element => element.Name.LocalName == "InnerResults")
            .SelectMany(inner => inner.Elements().Where(element => element.Name.LocalName == "UnitTestResult"))
            .ToList();

        if (rows.Count > 0)
        {
            foreach (var failure in rows.SelectMany(TrxFailures))
            {
                yield return failure;
            }

            yield break;
        }

        if (TrxFailedAs((string?)result.Attribute("outcome")) is not { } outcome)
        {
            yield break;
        }

        var id = (string?)result.Attribute("testName") ?? string.Empty;
        var error = result.Descendants().FirstOrDefault(element => element.Name.LocalName == "ErrorInfo");
        var said = error?.Elements().FirstOrDefault(element => element.Name.LocalName == "Message")?.Value.Trim();
        var stack = error?.Elements().FirstOrDefault(element => element.Name.LocalName == "StackTrace")?.Value;
        var split = id.LastIndexOf('.');
        var thrown = said is null ? null : StackForms.DotNetThrownOf(LineEnds.Lines(said), stack is null ? [] : LineEnds.Lines(stack));

        yield return new TestFailure(
            "trx",
            id,
            Name: split > 0 ? id[(split + 1)..] : null,
            Class: split > 0 ? id[..split] : null,
            Message: ParsedText.Message(said),
            Exception: thrown,
            Stack: thrown is null && stack is not null ? StackForms.DotNetFramesOf(LineEnds.Lines(stack)) : [],
            Duration: SecondsOf(result),
            Outcome: outcome);
    }

    /// <summary>
    /// The JSON forms: Dart's reporter stream by its first line - an object with a <c>type</c> member - read on a line at
    /// a time; Mocha's report by its first member, <c>stats</c> (<see cref="MochaFailures"/>); anything else as a SARIF log,
    /// read from its stream a result at a time (<see cref="SarifLog"/>).
    /// </summary>
    private static string? Json(TextReader text, Func<Stream> open, ResultDigest.Gathering into)
    {
        var first = text.ReadLine() ?? string.Empty;

        if (Line(first) is JsonObject { } line && line.ContainsKey("type"))
        {
            return DartStream.Read(line, text, into);
        }

        return FirstMember(open) == "stats" ? MochaFailures(open, into) : SarifLog.Read(open, into);
    }

    /// <summary>The name of the first member of the JSON object <paramref name="open"/> opens; null where it begins with none, or is no JSON.</summary>
    private static string? FirstMember(Func<Stream> open)
    {
        using var stream = open();
        var tokens = new JsonTokens(stream);

        try
        {
            return tokens.Read() && tokens.TokenType == JsonTokenType.StartObject && tokens.Read() && tokens.TokenType == JsonTokenType.PropertyName
                ? tokens.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>One line read as a JSON document, or <see langword="null"/> where it is none - a line a stop cut short, or one of a document laid over several.</summary>
    private static JsonNode? Line(string line)
    {
        try
        {
            return line.Trim().Length == 0 ? null : JsonDepth.ParseNode(line, JsonDepth.LastStands);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// A SARIF log, read from its stream a result at a time and never held whole, however large: each run's tool and each
    /// of its results taken whole as it is met, every other member passed by (<see cref="JsonTokens"/>). Each result a
    /// diagnostic: its tool's name, its level - <c>warning</c> where it names none, as SARIF says - its rule, its message and
    /// its place, a <c>file:</c> URI the path it names, in the 2.1 form and the 1.0 form csc writes by default. A run whose
    /// results come before its tool is read once more for them, its tool then known, so every result names its tool and
    /// the log's order is kept. A member of another shape than the form's is read as absent, never thrown over; a log a
    /// stop cut short gives every result before the break, and says the break.
    /// </summary>
    private static class SarifLog
    {
        /// <summary>What a JSON document no results form owns is said as.</summary>
        private const string Unowned = "it is JSON, and none of the results forms owns it";

        /// <summary>The tool a result is said as where its run names none.</summary>
        private const string NoTool = "sarif";

        /// <summary>Reads the log <paramref name="open"/> opens into <paramref name="into"/>, and answers what could not be read of it.</summary>
        public static string? Read(Func<Stream> open, ResultDigest.Gathering into)
        {
            var tools = new List<string?>();

            try
            {
                int? deferred;

                using (var stream = open())
                {
                    if (Pass(new JsonTokens(stream), tools, into, from: null, out deferred) is { } problem)
                    {
                        return problem;
                    }
                }

                if (deferred is { } first)
                {
                    using var again = open();
                    Pass(new JsonTokens(again), tools, into, first, out _);
                }

                return null;
            }
            catch (JsonException ex)
            {
                return $"it is no whole JSON document: {ex.Message}";
            }
        }

        /// <summary>
        /// One pass over the log: in the first (<paramref name="from"/> null), every run's tool, and the results of each run
        /// up to the first whose results came before its tool - that run's index given back as <paramref name="deferred"/>;
        /// in the second, the results of every run from <paramref name="from"/> on, every tool known by then.
        /// </summary>
        private static string? Pass(JsonTokens tokens, List<string?> tools, ResultDigest.Gathering into, int? from, out int? deferred)
        {
            deferred = null;

            if (!tokens.Read() || tokens.TokenType != JsonTokenType.StartObject)
            {
                return Unowned;
            }

            var runs = false;

            while (tokens.Read() && tokens.TokenType == JsonTokenType.PropertyName)
            {
                var name = tokens.GetString();

                tokens.Read();

                if (!string.Equals(name, "runs", StringComparison.Ordinal))
                {
                    tokens.Skip();
                    continue;
                }

                if (tokens.TokenType != JsonTokenType.StartArray)
                {
                    return "it holds no list of runs";
                }

                runs = true;

                var index = -1;

                while (tokens.Read() && tokens.TokenType != JsonTokenType.EndArray)
                {
                    if (tokens.TokenType != JsonTokenType.StartObject)
                    {
                        tokens.Skip();
                        continue;
                    }

                    index++;

                    if (tools.Count <= index)
                    {
                        tools.Add(null);
                    }

                    Run(tokens, index, tools, into, from, ref deferred);
                }
            }

            return runs ? null : Unowned;
        }

        /// <summary>One run, its first token read: its tool in the first pass, its results where this pass reads them.</summary>
        private static void Run(JsonTokens tokens, int index, List<string?> tools, ResultDigest.Gathering into, int? from, ref int? deferred)
        {
            var toolMet = false;

            while (tokens.Read() && tokens.TokenType == JsonTokenType.PropertyName)
            {
                var name = tokens.GetString();

                tokens.Read();

                if (from is null && string.Equals(name, "tool", StringComparison.Ordinal))
                {
                    var tool = tokens.TakeNode();

                    tools[index] = TextOf(Member(Member(tool, "driver"), "name")) ?? TextOf(Member(tool, "name"));
                    toolMet = true;
                }
                else if (string.Equals(name, "results", StringComparison.Ordinal) && tokens.TokenType == JsonTokenType.StartArray
                    && (from is { } again ? index >= again : deferred is null && toolMet))
                {
                    Results(tokens, tools[index] ?? NoTool, into);
                }
                else
                {
                    if (from is null && deferred is null && !toolMet && string.Equals(name, "results", StringComparison.Ordinal))
                    {
                        deferred = index;
                    }

                    tokens.Skip();
                }
            }
        }

        /// <summary>A run's results, their array's first token read: each taken whole and said as a diagnostic of <paramref name="tool"/>.</summary>
        private static void Results(JsonTokens tokens, string tool, ResultDigest.Gathering into)
        {
            while (tokens.Read() && tokens.TokenType != JsonTokenType.EndArray)
            {
                if (tokens.TokenType != JsonTokenType.StartObject)
                {
                    tokens.Skip();
                    continue;
                }

                var found = tokens.TakeNode();
                var place = (Member(found, "locations") as JsonArray ?? []).OfType<JsonObject>()
                    .Select(location => Member(location, "physicalLocation") ?? Member(location, "resultFile"))
                    .OfType<JsonObject>()
                    .FirstOrDefault();
                var region = Member(place, "region");

                into.Add(new Diagnostic(
                    tool,
                    TextOf(Member(found, "level")) switch
                    {
                        "error" => "error",
                        "note" or "none" or "pass" or "notApplicable" or "informational" => "note",
                        _ => "warning",
                    },
                    TextOf(Member(found, "ruleId")),
                    TextOf(Member(found, "message")) ?? TextOf(Member(Member(found, "message"), "text")) ?? string.Empty,
                    ParsedText.FileOf(TextOf(Member(Member(place, "artifactLocation"), "uri")) ?? TextOf(Member(place, "uri"))),
                    WholeOf(Member(region, "startLine")),
                    WholeOf(Member(region, "startColumn")),
                    WholeOf(Member(region, "endLine")),
                    WholeOf(Member(region, "endColumn"))));
            }
        }
    }

    /// <summary><paramref name="node"/>'s member <paramref name="name"/>, where it is an object; <see langword="null"/> where it is anything else.</summary>
    internal static JsonNode? Member(JsonNode? node, string name) => node is JsonObject held ? held[name] : null;

    /// <summary><paramref name="node"/>'s text, where it is a JSON string; <see langword="null"/> where it is anything else.</summary>
    internal static string? TextOf(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary><paramref name="node"/>'s whole number, where it is one an int holds; <see langword="null"/> where it is anything else.</summary>
    internal static int? WholeOf(JsonNode? node) => node is JsonValue value && value.TryGetValue<int>(out var number) ? number : null;

    /// <summary><paramref name="node"/>'s flag, where it is a JSON true or false; <see langword="null"/> where it is anything else.</summary>
    internal static bool? FlagOf(JsonNode? node) => node is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : null;

    /// <summary>
    /// Dart's <c>--reporter json</c> stream: one JSON object a line, the events of a run, read a line at a time for its
    /// failures - a test that ended other than in success, and one that met an error after it ended, which the protocol
    /// says failed - and every line that is no event said by count and the first of them, never thrown over: a stream a stop
    /// cut short gives every failure before its torn line.
    /// </summary>
    private static partial class DartStream
    {
        /// <summary>
        /// Whether a test whose <c>testDone</c> says <paramref name="result"/> failed: any result but <c>success</c>, a
        /// missing one among them. With an error the stream names after a test ended in success, which fails it too, the one
        /// rule the stream's failures and its tests are both read by.
        /// </summary>
        /// <param name="result">The <c>result</c> of its <c>testDone</c>.</param>
        public static bool Failed(string? result) => (result ?? "error") != "success";

        /// <summary>
        /// Reads the stream from its <paramref name="first"/> event on through <paramref name="text"/>: every test that did
        /// not pass with the error event its own as its message and its stack, in the order each was found failed, and the
        /// errors no test owns - a compilation, a harness failure - as diagnostics. Answers what could not be read of it.
        /// </summary>
        public static string? Read(JsonObject first, TextReader text, ResultDigest.Gathering into)
        {
            // Every test started is kept to the stream's end, for an error may name it after it ended.
            var tests = new Dictionary<int, (string Name, string? Url, int? Line)>();
            var errors = new Dictionary<int, (string Error, string? Stack, bool Failure)>();
            var ended = new Dictionary<int, string>();
            var failed = new List<int>();
            var unread = EventsOf(first, text, Event);

            foreach (var id in failed)
            {
                into.Add(Failure(tests[id], ended[id], errors.GetValueOrDefault(id)));
            }

            return unread;

            bool Event(JsonObject held)
            {
                switch (TextOf(held["type"]))
                {
                    case "testStart":
                        if (WholeOf(Member(held["test"], "id")) is not { } id)
                        {
                            return false;
                        }

                        tests[id] = (TextOf(Member(held["test"], "name")) ?? string.Empty, TextOf(Member(held["test"], "url")), WholeOf(Member(held["test"], "line")));
                        return true;

                    case "error":
                        var error = TextOf(held["error"]) ?? string.Empty;
                        var stack = TextOf(held["stackTrace"]);

                        if (WholeOf(held["testID"]) is { } own && tests.ContainsKey(own))
                        {
                            // The first error a test met is its failure's; any after it are the same failure's echoes. One
                            // that came after the test ended in success fails it, as the protocol says.
                            errors.TryAdd(own, (error, stack, FlagOf(held["isFailure"]) ?? false));

                            if (ended.TryGetValue(own, out var result) && result == "success")
                            {
                                ended[own] = "error";
                                failed.Add(own);
                            }
                        }
                        else
                        {
                            into.Add(new Diagnostic("dart", "error", Code: null, error));
                        }

                        return true;

                    case "testDone":
                        if (WholeOf(held["testID"]) is not { } done || !tests.ContainsKey(done))
                        {
                            return false;
                        }

                        var outcome = TextOf(held["result"]) ?? "error";
                        ended[done] = outcome;

                        if (Failed(outcome))
                        {
                            failed.Add(done);
                        }

                        return true;

                    default:
                        return true;
                }
            }
        }

        /// <summary>
        /// Gives <paramref name="take"/> each event of the stream, from its <paramref name="first"/> on through
        /// <paramref name="text"/>, and answers what could not be read of it: a line that is no event, or an event it does
        /// not take, is counted and the first said.
        /// </summary>
        private static string? EventsOf(JsonObject first, TextReader text, Func<JsonObject, bool> take)
        {
            var unread = 0;
            var number = 1;
            int? firstUnread = null;

            Take(first);

            while (text.ReadLine() is { } line)
            {
                number++;

                if (line.Trim().Length > 0)
                {
                    Take(Line(line) as JsonObject);
                }
            }

            return unread == 0
                ? null
                : $"{unread.ToString(CultureInfo.InvariantCulture)} of its lines {(unread == 1 ? "is" : "are")} no event of the stream, the first line {firstUnread!.Value.ToString(CultureInfo.InvariantCulture)}";

            void Take(JsonObject? held)
            {
                if (held is null || !take(held))
                {
                    unread++;
                    firstUnread ??= number;
                }
            }
        }

        /// <summary>
        /// A test that did not pass: its name, its place, and the error its own, its lines cut by the one rule of where
        /// lines end - a failed expectation's message what it expected and what there was, its stack the failure's; an
        /// unexpected error's read by the one reading of a Dart error (<see cref="StackForms.DartThrownOf"/>), its stack
        /// its record's - so the same test reads the same from the console and from the reporter.
        /// </summary>
        private static TestFailure Failure((string Name, string? Url, int? Line) test, string result, (string Error, string? Stack, bool Failure) own)
        {
            IReadOnlyList<StackFrame> frames = own.Stack is { } stack ? StackForms.DartFramesOf(LineEnds.Lines(stack)) : [];
            List<string> lines = own.Error is { } error ? LineEnds.Lines(error) : [];
            var thrown = own.Failure ? null : StackForms.DartThrownOf(lines, frames);
            var (expected, actual) = thrown is null ? ConsoleText.ValuesOf(lines) : (null, null);

            return new TestFailure(
                "dart",
                test.Name,
                Message: ParsedText.Joined(lines),
                Expected: expected,
                Actual: actual,
                File: ParsedText.FileOf(test.Url),
                Line: test.Line,
                Exception: thrown,
                Stack: thrown is null ? frames : [],
                Outcome: result == "error" ? "errored" : "failed");
        }
    }
}
