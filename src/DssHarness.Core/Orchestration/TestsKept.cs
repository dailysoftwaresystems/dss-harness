using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DssHarness.Core.Output;
using DssHarness.Core.Text;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Orchestration;

/// <summary>What a change did to one test that was there before it.</summary>
/// <param name="Path">The file that holds the test, or held it.</param>
/// <param name="Test">The test, by the name its source gives it.</param>
/// <param name="What">What became of it (<see cref="TestsKept.Gone"/>, <see cref="TestsKept.Skipped"/>, <see cref="TestsKept.Loosened"/>).</param>
/// <param name="Line">The line that shows it: the skip added, or an assertion that stands no more; empty for a test that is gone.</param>
public sealed record TestChanged(string Path, string Test, string What, string Line);

/// <summary>
/// The tests a change took out, had skipped, or took an assertion of, told of the files' texts before and after it with no model: a red test is
/// mended, never passed over, so each is named to who made the change, to its reviewers and in the run's report. It is read of the text, by
/// how each test framework writes a test, a skip and an assertion, for a test that is skipped or gone is in no result to be read of; a form no
/// line here knows is not told, and a line it wrongly takes for one costs its builder a word.
/// </summary>
public static class TestsKept
{
    /// <summary>The test stands no more, in any file the change holds.</summary>
    public const string Gone = "gone";

    /// <summary>The test is skipped, always or where it says, and was not before.</summary>
    public const string Skipped = "skipped";

    /// <summary>An assertion of the test stands no more as it was.</summary>
    public const string Loosened = "loosened";

    /// <summary>One file a change touched, before and after it; null where there was none, or is none.</summary>
    /// <param name="Path">The file, relative to the tree.</param>
    /// <param name="Before">Its text before the change.</param>
    /// <param name="After">Its text after it.</param>
    public sealed record Changed(string Path, string? Before, string? After);

    /// <summary>What <paramref name="files"/>, everything one change touched, did to the tests that were there, in the order of the files and their tests; one that moved to another of them, or kept its lines under it, is told of there.</summary>
    /// <param name="files">The files the change touched.</param>
    public static IReadOnlyList<TestChanged> Of(IReadOnlyList<Changed> files)
    {
        ArgumentNullException.ThrowIfNull(files);

        var after = new Dictionary<string, List<Test>>(StringComparer.Ordinal);

        foreach (var file in files)
        {
            foreach (var test in In(file.After))
            {
                (after.TryGetValue(test.Name, out var same) ? same : after[test.Name] = []).Add(test);
            }
        }

        var told = new List<TestChanged>();

        foreach (var file in files)
        {
            foreach (var test in In(file.Before))
            {
                if (!after.TryGetValue(test.Name, out var now))
                {
                    told.Add(new(file.Path, test.Name, Gone, string.Empty));
                    continue;
                }

                // Of overloads of one name each counts what any of them holds, so one that moved among them is no change.
                var skips = now.SelectMany(each => each.Skips).FirstOrDefault(line => !test.Skips.Contains(line));
                var asserted = now.SelectMany(each => each.Asserts).ToHashSet(StringComparer.Ordinal);

                if (skips is not null && test.Skips.Count < now.Max(each => each.Skips.Count))
                {
                    told.Add(new(file.Path, test.Name, Skipped, skips));
                }
                else if (test.Asserts.FirstOrDefault(line => !asserted.Contains(line)) is { } lost)
                {
                    told.Add(new(file.Path, test.Name, Loosened, lost));
                }
            }
        }

        return told;
    }

    /// <summary>
    /// What a builder is sent back for: each of <paramref name="changed"/> its answer does not name, and each it names as not asked for by its work.
    /// </summary>
    /// <param name="changed">What the change did to the tests.</param>
    /// <param name="named">What the builder answered of them, as its answer's schema holds it; null where it answered nothing of them.</param>
    public static IReadOnlyList<string> Problems(IReadOnlyList<TestChanged> changed, JsonArray? named)
    {
        ArgumentNullException.ThrowIfNull(changed);

        var said = Said(named);

        return
        [
            .. changed.Where(test => !said.TryGetValue(test.Test, out var entry) || !entry.Asked).Select(test => said.ContainsKey(test.Test)
                ? $"{Told(test)}, and your answer says the work item did not ask for it: put the test back as it was and mend what makes it red, or, where the item cannot be built without it, say so in what you could not do"
                : $"{Told(test)}, and your answer does not say it: put the test back as it was and mend what makes it red, or name it in testsChanged, with why and whether the work item asks for it"),
        ];
    }

    /// <summary>Each of <paramref name="changed"/> as a reviewer and the run's report read it: what became of the test, with the builder's reason where it gave one.</summary>
    /// <param name="changed">What the change did to the tests.</param>
    /// <param name="named">What the builder answered of them.</param>
    public static IReadOnlyList<string> Shown(IReadOnlyList<TestChanged> changed, JsonArray? named)
    {
        ArgumentNullException.ThrowIfNull(changed);

        var said = Said(named);

        return [.. changed.Select(test => said.TryGetValue(test.Test, out var entry) ? $"{Told(test)}; its builder says {(entry.Asked ? "the item asks for it" : "the item does not ask for it")}: {ReportText.Sentence(entry.Why)}" : $"{Told(test)}; its builder does not say why.")];
    }

    private static string Told(TestChanged test) => test.What switch
    {
        Gone => $"the test '{test.Test}' of '{test.Path}' stands no more",
        Skipped => $"the test '{test.Test}' of '{test.Path}' is skipped now, by '{test.Line}'",
        _ => $"the test '{test.Test}' of '{test.Path}' asserts '{test.Line}' no more",
    };

    private static Dictionary<string, (bool Asked, string Why)> Said(JsonArray? named)
    {
        var said = new Dictionary<string, (bool Asked, string Why)>(StringComparer.Ordinal);

        foreach (var entry in named?.OfType<JsonObject>() ?? [])
        {
            if (Flow.FlowCoordinator.TextOf(entry["test"]) is { } test)
            {
                // A test is named by its own name, or by the whole one a leg's runner lists it under.
                said[test[(test.LastIndexOf('.') + 1)..]] = said[test] = (entry["asked"] is JsonValue asked && asked.TryGetValue<bool>(out var yes) && yes, Flow.FlowCoordinator.TextOf(entry["why"]) ?? string.Empty);
            }
        }

        return said;
    }

    /// <summary>One test as its source writes it: its name, and the lines within it that skip it and that assert.</summary>
    private sealed record Test(string Name)
    {
        public List<string> Skips { get; } = [];

        public List<string> Asserts { get; } = [];
    }

    /// <summary>The tests <paramref name="text"/> writes, in its order, each from its first mark to the next one's; none of a file there is none of.</summary>
    private static List<Test> In(string? text)
    {
        var tests = new List<Test>();

        if (text is null)
        {
            return tests;
        }

        var marks = new List<string>();
        var marked = false;

        foreach (var raw in text.EnumerateLines())
        {
            // One step of the work: each line is read once.
            Work.Step();

            var line = raw.Trim().ToString();

            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            if (Mark.IsMatch(line))
            {
                marked = true;
            }

            // A mark, and whatever stands between it and the name, is the test's that follows.
            if (marked && (line[0] is '[' or '@' or '#') && !Inline.IsMatch(line))
            {
                marks.Add(line);
                continue;
            }

            var name = marked && Declared.Match(line) is { Success: true } declared ? declared.Groups["name"].Value
                : Direct.Match(line) is { Success: true } direct ? direct.Groups["name"].Value
                : null;

            if (name is not null)
            {
                tests.Add(new(name));

                foreach (var mark in marks)
                {
                    Take(tests[^1], mark);
                }

                marked = false;
                marks.Clear();
            }

            if (tests.Count > 0)
            {
                Take(tests[^1], line);
            }
        }

        return tests;

        static void Take(Test test, string line)
        {
            if (Skip.IsMatch(line))
            {
                test.Skips.Add(line);
            }
            else if (Assertion.IsMatch(line))
            {
                test.Asserts.Add(line);
            }
        }
    }

    /// <summary>A mark that says the declaration after it is a test: an attribute or an annotation of its own.</summary>
    private static readonly Regex Mark = LinearRegex.Compile(@"^(\[|@|#\[)\s*(Fact|Theory|Test|TestCase|TestCaseSource|TestMethod|DataTestMethod|ParameterizedTest|test|tokio::test)\b");

    /// <summary>A mark and the declaration it is of on one line.</summary>
    private static readonly Regex Inline = LinearRegex.Compile(@"\]\s*(public|internal|private|async|void|fn)\b");

    /// <summary>The name a marked declaration gives.</summary>
    private static readonly Regex Declared = LinearRegex.Compile(@"\b(?<name>\w+)\s*(<[^<>()]*>)?\(");

    /// <summary>A test whose own form says it is one: pytest's and PHPUnit's names, Go's, GoogleTest's macros, and the calls that take a test's title.</summary>
    private static readonly Regex Direct = LinearRegex.Compile(@"^(async\s+)?def\s+(?<name>test\w*)\s*\(|^func\s+(?<name>Test\w+)\s*\(|\bfunction\s+(?<name>test\w+)\s*\(|^TEST(_F|_P)?\s*\(\s*(?<name>\w+\s*,\s*\w+)|^(it|test|xit|xtest|fit)(\.\w+)*\s*\(\s*(['""`])(?<name>[^'""`]+)|^It\s+(['""])(?<name>[^'""]+)");

    /// <summary>What has a test passed over: an attribute, a call or a name's prefix of each framework.</summary>
    private static readonly Regex Skip = LinearRegex.Compile(@"\bSkip(When|Unless|Exceptions|Type)?\s*=|\bAssert\.(Skip\w*|Ignore|Inconclusive|Inconclusive\w*)\b|\[\s*(Ignore|Explicit)\b|\bGTEST_SKIP\b|\bDISABLED_|\bpytest\.(mark\.)?(skip|skipif|xfail|importorskip)\b|\bunittest\.skip|\bskipTest\b|\.(skip|todo|failing)\s*\(|^x(it|test|describe)\s*\(|\bmarkTest(Skipped|Incomplete)\b|\bt\.Skip|\bskip\s*:\s*[^,)]|@Disabled\b|#\[ignore\b|\s-Skip\b");

    /// <summary>What asserts: each framework's own word for it.</summary>
    private static readonly Regex Assertion = LinearRegex.Compile(@"\bAssert\.\w|\b(EXPECT|ASSERT|CHECK|REQUIRE)_\w+\s*\(|\bexpect\w*\s*\(|^assert\b|\bassert\w*!?\s*\(|\.Should\w*\s*\(|\bself\.assert\w+|\$this->assert\w+|\bShould\s+-");
}
