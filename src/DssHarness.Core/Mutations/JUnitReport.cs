using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

namespace DssHarness.Core.Mutations;

/// <summary>One case a test binary's report names.</summary>
/// <param name="Id">Its name as an arm declares it: <c>classname.name</c>, or the name alone where it has no class.</param>
/// <param name="Ran">
/// Whether it ran: anything but a case whose status is <c>notrun</c> or <c>disabled</c>, a skipped one included.
/// </param>
/// <param name="Red">Whether it failed: it holds a failure or an error.</param>
/// <param name="Time">How long it took, in seconds as the report writes it; null where the report says nothing.</param>
/// <param name="Message">
/// What its failure or error said: the <c>message</c> attribute the runner gave it, else the first line of its body;
/// null where it passed or said nothing.
/// </param>
/// <param name="File">
/// The file it names - the case's own <c>file</c> attribute (GoogleTest's, pytest's xunit1, PHPUnit's), whether it passed or
/// failed; else, where it failed, one its body places itself in (doctest's <c>path(line):</c>); null where neither does.
/// </param>
/// <param name="Line">The line its <paramref name="File"/> names; null where none was named.</param>
/// <param name="Outcome">
/// How it failed: <c>errored</c> where it holds an <c>error</c>; where a <c>failure</c>, how CTest says the test ended
/// where CTest wrote the case (<c>timedOut</c>, <c>crashed</c>, <c>errored</c> or <c>failed</c>), else <c>failed</c>;
/// null where it did not fail.
/// </param>
/// <param name="Output">
/// What its test printed, as the report holds it, where it failed: its failure's or error's body - a stack, an
/// assertion's words - then its <c>system-out</c>, then its <c>system-err</c>, a line at a time; empty where it passed
/// or the report holds none of it.
/// </param>
/// <param name="SaysOnlyHowItEnded">
/// Whether its failure says no more than how its test ended: no message, or - where CTest wrote the case - the word its
/// console says the end in (<c>Failed</c>, <c>Timeout</c>, <c>SEGFAULT</c>), which <paramref name="Outcome"/> holds.
/// </param>
/// <param name="Skipped">
/// Whether nothing of its test ran, though <paramref name="Ran"/> counts one that was skipped: it did not fail, and it
/// did not run or it holds a <c>skipped</c>.
/// </param>
public sealed record JUnitCase(
    string Id,
    bool Ran,
    bool Red,
    double? Time = null,
    string? Message = null,
    string? File = null,
    int? Line = null,
    string? Outcome = null,
    IReadOnlyList<string>? Output = null,
    bool SaysOnlyHowItEnded = false,
    bool Skipped = false)
{
    /// <summary>What its test printed, as the report holds it; empty where it holds none.</summary>
    public IReadOnlyList<string> Output { get; init; } = Output ?? [];

    /// <summary>
    /// Whether it ran and is red: the one rule a case of the form failed by, which the reader of a report's failures gathers
    /// a case by (<c>ResultFiles.Read</c>) and the reader of each test it names says it red by (<c>ResultFiles.ReadTests</c>).
    /// </summary>
    public bool RanRed => Ran && Red;

    /// <summary>
    /// Its <c>name</c> as the report writes it, a dot it holds of its own as much a part of it as any other; behind the names
    /// of the groups it stands in where Node.js wrote it, whose report holds each group as a suite and in the name only the
    /// test's own title.
    /// </summary>
    public string Name { get; init; } = Id;

    /// <summary>
    /// Its <c>classname</c> as the report writes it; <see langword="null"/> where it writes none, and where Node.js wrote the
    /// case, whose <c>classname</c> is the word <c>test</c>, or the names of the test's groups, which its <see cref="Name"/> holds.
    /// </summary>
    public string? Class { get; init; }

    /// <summary>The file its own <c>file</c> attribute names, never one its failure's body does (<see cref="File"/>); <see langword="null"/> where it has none.</summary>
    public string? Source { get; init; }

    /// <summary>
    /// Whether Catch2 wrote it, whose report holds a case for a test and one for each section of it that asserts, right after
    /// it, named by the test's name, a <c>/</c> and the section's: each says what stood in itself alone.
    /// </summary>
    public bool Sectioned { get; init; }

    /// <summary>
    /// Whether Catch2 or doctest wrote it, whose report names what stood inside a test - a section, a subcase - by the test's
    /// name, a <c>/</c> and its own: so what stands before a <c>/</c> of the name may be the test's.
    /// </summary>
    public bool Within { get; init; }
}

/// <summary>
/// A test binary's JUnit XML report, read the one way GoogleTest, Catch2, doctest, Boost.Test and CTest's
/// <c>--output-junit</c> all write it: every <c>testcase</c> under the <c>testsuites</c> or <c>testsuite</c> root, at
/// whatever depth its suites nest.
/// </summary>
/// <remarks>
/// <para>
/// A case is named <c>classname.name</c>, which for GoogleTest is <c>Suite.Case</c>, and <c>Prefix/Suite.Case/0</c> for a
/// parameterized one; a case with no class is named by its name. It ran unless its <c>status</c> is <c>notrun</c>, which
/// is how GoogleTest reports a disabled case, or <c>disabled</c>, which is how CTest reports a disabled test: a skipped case
/// ran, and was skipped, which a count of cases run includes, and passed no more than one that did not run.
/// It is red when it holds a <c>failure</c> or an <c>error</c>. CTest marks a case it ran that failed <c>status="fail"</c>
/// and says in its failure's <c>message</c> how the test ended, in the words its console says it in - <c>Failed</c>,
/// <c>Timeout</c>, <c>SEGFAULT</c> and the other ends of a process - so that case's outcome is read from those words
/// by the one owner of them (<see cref="CTestParser.OutcomeOf"/>); no other runner writes that status, and
/// another's message is what its assertion said, never how its test ended.
/// </para>
/// <para>
/// Node.js writes a test that holds subtests as it writes a <c>describe</c>: a suite, with no word of which it is nor of how
/// it came out itself. So neither is told as a test here, and its subtests are, by its name before theirs; the harness's own
/// Node reporter, which is told which each is, tells such a test too.
/// </para>
/// <para>
/// Read from the report, never from what the binary printed: a case name parsed out of a test's output is whatever the
/// output happened to say, and the report is the runner's own record of every case it reached.
/// </para>
/// </remarks>
public sealed class JUnitReport
{
    private JUnitReport(IReadOnlyList<JUnitCase> cases, TimeSpan? caseTime)
    {
        Cases = cases;
        CaseTime = caseTime;
    }

    /// <summary>Every case, in the order the report names them.</summary>
    public IReadOnlyList<JUnitCase> Cases { get; }

    /// <summary>
    /// How long the cases took by the runner's own clock: the sum of every case's <c>time</c>, in seconds as the report
    /// writes it, or <see langword="null"/> where no case says - what the run took beyond it is the program's start and
    /// exit.
    /// </summary>
    public TimeSpan? CaseTime { get; }

    /// <summary>How many cases ran, skipped ones included.</summary>
    public int Ran => Cases.Count(@case => @case.Ran);

    /// <summary>The cases that passed, by name: each ran, and neither failed nor was skipped.</summary>
    public IReadOnlySet<string> PassedCases
        => Cases.Where(@case => @case is { Ran: true, Red: false, Skipped: false }).Select(@case => @case.Id).ToHashSet(StringComparer.Ordinal);

    /// <summary>The cases that failed, by name, each once, in the order the report names them.</summary>
    public IReadOnlyList<string> Reds => [.. Cases.Where(@case => @case.Red).Select(@case => @case.Id).Distinct(StringComparer.Ordinal)];

    /// <summary>Reads <paramref name="xml"/>; <see langword="null"/> where it is no report.</summary>
    /// <param name="xml">The report's text.</param>
    public static JUnitReport? Read(string xml) => Read(xml, out _);

    /// <summary>
    /// Reads <paramref name="xml"/>; <see langword="null"/> where it is no XML, no JUnit report, or declares a document
    /// type, which a report never needs and an entity in one could make reading it reach for other files -
    /// <paramref name="problem"/> saying which, as a verdict's line can say it: a runner writing another format, and a
    /// report a crash cut short, are told apart by what the reader made of each.
    /// </summary>
    /// <param name="xml">The report's text.</param>
    /// <param name="problem">Why it is no report, or <see langword="null"/> where it is one.</param>
    public static JUnitReport? Read(string xml, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(xml);

        var cases = new List<JUnitCase>();

        problem = ReadCases(() => new StringReader(xml), cases.Add);

        if (problem is not null)
        {
            return null;
        }

        var timed = cases.Select(@case => @case.Time).OfType<double>().ToList();

        return new JUnitReport(cases, timed.Count == 0 ? null : TimeSpan.FromSeconds(Math.Min(timed.Sum(), TimeSpan.MaxValue.TotalSeconds)));
    }

    /// <summary>
    /// Reads the report <paramref name="open"/> opens a case at a time, giving each to <paramref name="each"/> as it is
    /// read - one case held at a time, whatever the report's size - and answers why it is no report, or
    /// <see langword="null"/> where it is one. A report that breaks off has given every case before the break.
    /// </summary>
    /// <param name="open">Opens the report's text; opened again only to say why it is no XML.</param>
    /// <param name="each">Takes each case, in the order the report names them.</param>
    internal static string? ReadCases(Func<TextReader> open, Action<JUnitCase> each)
    {
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(each);

        try
        {
            using var text = open();
            using var reader = ReaderOf(text);

            if (RootOf(reader) is not ("testsuites" or "testsuite") and var root)
            {
                return $"its root is '{root}', and a JUnit report's is 'testsuites' or 'testsuite'";
            }

            CasesOf(reader, each);
            return null;
        }
        catch (XmlException ex)
        {
            return Unread(ex, open);
        }
    }

    /// <summary>
    /// The one reader every XML report and results file is read through: no document type is taken - a report never
    /// needs one, and an entity in one could reach for other files or expand without end - and no other file is reached
    /// for.
    /// </summary>
    /// <param name="text">The document's text.</param>
    internal static XmlReader ReaderOf(TextReader text)
        => XmlReader.Create(text, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });

    /// <summary>The local name of the document's root, <paramref name="reader"/> left on it; empty where it holds none.</summary>
    /// <param name="reader">The reader, at the document's start.</param>
    /// <exception cref="XmlException">The text is no XML.</exception>
    internal static string RootOf(XmlReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        return reader.MoveToContent() == XmlNodeType.Element ? reader.LocalName : string.Empty;
    }

    /// <summary>
    /// Every <c>testcase</c> beneath where <paramref name="reader"/> stands, at whatever depth its suites nest, given to
    /// <paramref name="each"/> as it is read.
    /// </summary>
    /// <param name="reader">The reader, on the report's root.</param>
    /// <param name="each">Takes each case.</param>
    /// <exception cref="XmlException">The report breaks off, or is no XML from some point on.</exception>
    internal static void CasesOf(XmlReader reader, Action<JUnitCase> each)
    {
        ArgumentNullException.ThrowIfNull(each);

        var suites = new Stack<Suite>();

        ElementsOf(reader, Wanted, @case => each(Read(@case, suites.TryPeek(out var suite) ? suite : null)));

        // The suites the element stands in are those met above its depth.
        bool Wanted()
        {
            while (suites.TryPeek(out var ended) && ended.Depth >= reader.Depth)
            {
                suites.Pop();
            }

            if (reader.LocalName == "testsuite")
            {
                suites.Push(Suite.Of(reader, suites.TryPeek(out var around) ? around : null));
            }

            return reader.LocalName == "testcase" && reader.NamespaceURI.Length == 0;
        }
    }

    /// <summary>A suite of a report, as far as the cases in it are read by it.</summary>
    /// <param name="Depth">How deep in the document it stands.</param>
    /// <param name="Catch2">Whether Catch2 wrote it, which in every version writes the one word <c>tbd</c> for the machine it ran on.</param>
    /// <param name="Doctest">Whether doctest wrote it, which says its own version of its suite.</param>
    /// <param name="Groups">
    /// Its name behind those of the suites it stands in, parted as Node.js parts them in a test's full name; null where it, or
    /// one of those, is not as Node.js writes a group, which says of each both how many are disabled and the machine.
    /// </param>
    /// <param name="Dotted">The same names, a dot between, as Node.js writes them for a case's class in its later versions.</param>
    private sealed record Suite(int Depth, bool Catch2, bool Doctest, string? Groups, string? Dotted)
    {
        /// <summary>The suite <paramref name="reader"/> stands on, in <paramref name="around"/>.</summary>
        public static Suite Of(XmlReader reader, Suite? around)
        {
            var machine = reader.GetAttribute("hostname");
            var group = machine is not null && reader.GetAttribute("disabled") is not null && (around is null || around.Groups is not null) ? reader.GetAttribute("name") : null;

            return new Suite(
                reader.Depth,
                machine == "tbd",
                reader.GetAttribute("doctest_version") is not null,
                around is null || group is null ? group : around.Groups + GroupParts + group,
                around is null || group is null ? group : $"{around.Dotted}.{group}");
        }
    }

    /// <summary>What parts the names of a test's groups and its title in its full name, as Node.js itself parts them.</summary>
    private const string GroupParts = " > ";

    /// <summary>
    /// The one reading of a report's elements one at a time: each that <paramref name="wanted"/> takes, from where
    /// <paramref name="reader"/> stands on, given whole to <paramref name="each"/> as its end is reached, and what it holds
    /// asked for no more. Nothing past its end is read before, so a report that breaks off right behind an element has
    /// given it: to read an element in place reads what follows it too, and the break there would lose it.
    /// </summary>
    /// <param name="reader">The reader, on the report's root.</param>
    /// <param name="wanted">Whether the element the reader stands on is one to give.</param>
    /// <param name="each">Takes each.</param>
    /// <exception cref="XmlException">The report breaks off, or is no XML from some point on.</exception>
    internal static void ElementsOf(XmlReader reader, Func<bool> wanted, Action<XElement> each)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(wanted);
        ArgumentNullException.ThrowIfNull(each);

        do
        {
            if (reader.NodeType == XmlNodeType.Element && wanted())
            {
                XElement element;

                // Closed, it leaves the reader at the element's end.
                using (var whole = reader.ReadSubtree())
                {
                    whole.Read();
                    element = (XElement)XNode.ReadFrom(whole);
                }

                each(element);
            }
        }
        while (reader.Read());
    }

    /// <summary>
    /// Why a document that broke off as <paramref name="ex"/> says is no report, in this tool's words where it declares a
    /// document type: the reader's own message says how to make a reader take one, which is nothing a report's author can
    /// do. Whether it declares one is read from its prolog alone, <paramref name="open"/> opening it again.
    /// </summary>
    /// <param name="ex">What the reader made of it.</param>
    /// <param name="open">Opens the document's text again.</param>
    internal static string Unread(XmlException ex, Func<TextReader> open)
    {
        ArgumentNullException.ThrowIfNull(ex);
        ArgumentNullException.ThrowIfNull(open);

        using var text = open();

        return DeclaresDocumentType(text)
            ? "it declares a document type, which no report needs and this never reads"
            : $"it is no XML: {ex.Message}";
    }

    /// <summary>One case, whole: how it is named and where it is, and what <see cref="CameOf"/> reads of how it came out.</summary>
    /// <param name="case">The case.</param>
    /// <param name="suite">The suite it stands in; null where it stands in none.</param>
    private static JUnitCase Read(XElement @case, Suite? suite)
    {
        var owner = (string?)@case.Attribute("classname");
        var source = (string?)@case.Attribute("file");

        // Node.js writes a test of no group in no suite, as no other runner does, and for a class the one word, or the
        // groups, which it writes only beside the test's file: jasmine-reporters' cases name their suite whole too, and no
        // file. CTest, whose suites say as much as Node's, writes a status, PHPUnit a class of its own.
        var node = suite is null or { Groups: not null }
            && (owner == "test" || (suite is not null && source is not null && owner == suite.Dotted))
            && @case.Attribute("line") is null && @case.Attribute("status") is null && @case.Attribute("class") is null;
        var name = (string?)@case.Attribute("name") ?? string.Empty;

        return CameOf(@case) with
        {
            Name = node && suite is not null ? suite.Groups + GroupParts + name : name,
            Class = node || string.IsNullOrEmpty(owner) ? null : owner,
            Source = string.IsNullOrEmpty(source) ? null : source,
            Sectioned = suite is { Catch2: true } && (string?)@case.Attribute("status") == "run",
            Within = suite is { Catch2: true } or { Doctest: true },
        };
    }

    /// <summary>How a case came out: its identity as ever, and - where it failed - how long, what it said, where, and what its test printed.</summary>
    private static JUnitCase CameOf(XElement @case)
    {
        var failed = @case.Elements().FirstOrDefault(child => child.Name.LocalName is "failure" or "error");
        var ran = (string?)@case.Attribute("status") is not ("notrun" or "disabled");

        // Where it was: the case's own place where the runner wrote one, whatever it came to.
        var file = (string?)@case.Attribute("file");
        var line = int.TryParse((string?)@case.Attribute("line"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var placed) ? placed : (int?)null;

        if (failed is null)
        {
            return new(
                Id(@case),
                ran,
                Red: false,
                Time: SecondsIn(@case),
                File: file,
                Line: file is null ? null : line,
                Skipped: !ran || @case.Elements().Any(child => child.Name.LocalName == "skipped"));
        }

        // What the failure said: the runner's own summary of it where it gave one, else the first line of the detail
        // it wrote under it - which is a whole assertion's words, and more than a name to search a log for.
        var body = BodyOf(failed);
        var said = (string?)failed.Attribute("message") is { Length: > 0 } message ? message
            : body.FirstOrDefault(line => line.Trim().Length > 0)?.Trim();
        var ctest = string.Equals((string?)@case.Attribute("status"), "fail", StringComparison.Ordinal);

        // Where it failed: the case's own place, else the first place its body names (doctest writes its failures as
        // `path(line): what failed`). A place whose line is no whole number an int holds names no line, never a failure
        // of the reading.
        if (file is null && body.FirstOrDefault(Place.IsMatch) is { } named)
        {
            var found = Place.Match(named);
            file = found.Groups["file"].Value;
            line = int.TryParse(found.Groups["line"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
        }

        return new(
            Id(@case),
            ran,
            Red: true,
            Time: SecondsIn(@case),
            Message: said,
            File: file,
            Line: line,
            Outcome: failed.Name.LocalName == "error" ? "errored"
                : ctest && said is not null ? CTestParser.OutcomeOf(said) ?? "failed"
                : "failed",
            Output: [.. Printed(failed), .. Printed(@case, "system-out"), .. Printed(@case, "system-err")],
            SaysOnlyHowItEnded: said is null || (ctest && CTestParser.OutcomeOf(said) is not null));
    }

    /// <summary>What the case's own <paramref name="stream"/> elements hold, a line at a time; none where it has none.</summary>
    private static IEnumerable<string> Printed(XElement @case, string stream)
        => @case.Elements().Where(child => child.Name.LocalName == stream).SelectMany(Printed);

    /// <summary>What <paramref name="element"/> holds, a line at a time; none where it holds nothing.</summary>
    private static IEnumerable<string> Printed(XElement element)
        => element.Value.Length == 0 ? [] : LineEnds.Lines(element.Value);

    /// <summary>The case's own time, in seconds as the report writes it; null where it says none.</summary>
    private static double? SecondsIn(XElement @case)
        => double.TryParse((string?)@case.Attribute("time"), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            && double.IsFinite(seconds) && seconds >= 0 ? seconds : null;

    /// <summary>A failure element's body, its lines as the runner wrote them - a CDATA block's as much as a text's.</summary>
    private static IReadOnlyList<string> BodyOf(XElement failed)
        => LineEnds.Lines(failed.Value ?? string.Empty);

    /// <summary>The place doctest writes a failure at: <c>path(line): what failed</c>.</summary>
    private static readonly Regex Place = LinearRegex.Compile(@"^(?<file>.+?)\((?<line>\d+)\)\s*:");

    /// <summary>
    /// Whether <paramref name="text"/> declares a document type: one follows its prolog - white space, processing
    /// instructions and comments - which is where a reader that takes none stops. One named inside a comment, or below
    /// the root, declares nothing. Read a character at a time, the prolog alone, however long the document is.
    /// </summary>
    private static bool DeclaresDocumentType(TextReader text)
    {
        while (true)
        {
            while (text.Peek() is var next && next >= 0 && char.IsWhiteSpace((char)next))
            {
                text.Read();
            }

            if (text.Read() != '<')
            {
                return false;
            }

            string? closes;

            if (text.Peek() == '?')
            {
                closes = "?>";
            }
            else if (text.Peek() != '!')
            {
                return false;
            }
            else
            {
                text.Read();

                if (text.Peek() == 'D')
                {
                    return Opened(text, "DOCTYPE");
                }

                closes = Opened(text, "--") ? "-->" : null;
            }

            if (closes is null || !Through(text, closes))
            {
                return false;
            }
        }

        // Whether the text goes on with exactly what is asked, read past it where it does.
        static bool Opened(TextReader text, string asked)
        {
            foreach (var expected in asked)
            {
                if (text.Read() != expected)
                {
                    return false;
                }
            }

            return true;
        }

        // Read to the end of what closes - the last characters read being it - false where the text ends before it.
        static bool Through(TextReader text, string closes)
        {
            var last = new char[closes.Length];
            var read = 0;

            while (text.Read() is var next && next >= 0)
            {
                Array.Copy(last, 1, last, 0, last.Length - 1);
                last[^1] = (char)next;
                read++;

                if (read >= last.Length && last.AsSpan().SequenceEqual(closes))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary><c>classname.name</c>, or the name alone where the case has no class.</summary>
    private static string Id(XElement @case)
    {
        var name = (string?)@case.Attribute("name") ?? string.Empty;

        return (string?)@case.Attribute("classname") is { Length: > 0 } classname ? classname + "." + name : name;
    }
}
