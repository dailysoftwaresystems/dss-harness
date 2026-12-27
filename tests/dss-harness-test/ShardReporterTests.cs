using System.Xml.Linq;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;
using DssHarness.Core.Text;

namespace DssHarness.Tests;

/// <summary>
/// The reporters the harness gives the runners that write no report of each test themselves - jasmine's, node:test's and
/// unittest's, through each runner's own hook (<see cref="ShardReporters"/>): embedded as their source files are in the
/// repository, written beside a shard's results directory and never inside it, and told where their one file goes by the
/// one variable they name. The events they are told were measured (<c>fixtures/shards/jasmine</c>, <c>node</c>); their
/// text is held here to what a shard's report stands on.
/// </summary>
public sealed class ShardReporterTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// Each reporter is embedded under its logical name exactly as its source file is in the repository, with line feeds
    /// alone: what a shard is given is what is read here, and a source changed without its embedding is not possible.
    /// </summary>
    /// <param name="name">Its logical name.</param>
    /// <param name="file">Its source file under the shards.</param>
    [Theory]
    [InlineData(ShardReporters.Jasmine, "jasmine-reporter.cjs")]
    [InlineData(ShardReporters.Node, "node-reporter.mjs")]
    [InlineData(ShardReporters.Unittest, "unittest-runner.py")]
    public void Each_reporter_is_embedded_as_its_source_file(string name, string file)
    {
        var text = ShardReporters.TextOf(name);

        Assert.Equal(File.ReadAllText(Path.Combine(Prose.RepositoryRoot(), "src", "DssHarness.Core", "Testing", "Shards", "Reporters", file)), text);
        Assert.DoesNotContain("\r", text, StringComparison.Ordinal);
        Assert.EndsWith("\n", text, StringComparison.Ordinal);
    }

    /// <summary>Each writes exactly one file, where it is told or where its runner's destination names.</summary>
    [Fact]
    public void Each_reporter_writes_one_file()
    {
        Assert.Single(LinearRegex.Compile(@"\bwriteFileSync\(").Matches(ShardReporters.TextOf(ShardReporters.Jasmine)));
        Assert.Single(LinearRegex.Compile(@"\bopen\(").Matches(ShardReporters.TextOf(ShardReporters.Unittest)));
        Assert.Single(LinearRegex.Compile(@"\byield ").Matches(ShardReporters.TextOf(ShardReporters.Node)));
    }

    /// <summary>
    /// jasmine's and unittest's are told where their file goes by the one variable; node:test's, which writes to the
    /// destination its runner names, writes the shape jest's reporter does, which the results reader reads by each test's file.
    /// </summary>
    [Fact]
    public void Where_a_reporter_writes_is_named_by_the_one_variable_or_by_its_runners_destination()
    {
        Assert.Contains(ShardReporters.ReportVariable, ShardReporters.TextOf(ShardReporters.Jasmine), StringComparison.Ordinal);
        Assert.Contains(ShardReporters.ReportVariable, ShardReporters.TextOf(ShardReporters.Unittest), StringComparison.Ordinal);
        Assert.DoesNotContain(ShardReporters.ReportVariable, ShardReporters.TextOf(ShardReporters.Node), StringComparison.Ordinal);
        Assert.Contains("testResults", ShardReporters.TextOf(ShardReporters.Node), StringComparison.Ordinal);
    }

    /// <summary>A reporter that is not embedded is said so, and so is a name given as none.</summary>
    [Fact]
    public void A_reporter_that_is_not_embedded_is_said_to_be()
    {
        var refused = Assert.Throws<InvalidOperationException>(() => ShardReporters.TextOf("DssHarness.Core.Testing.Shards.Reporters.Nothing"));

        Assert.Equal("The reporter 'DssHarness.Core.Testing.Shards.Reporters.Nothing' is not embedded in this build.", refused.Message);
        Assert.Throws<ArgumentNullException>(() => ShardReporters.TextOf(null!));
    }

    /// <summary>
    /// A reporter is written beside a run's results directory under its own ending, with the embedded text, and nothing of
    /// it is inside the directory, where every file is taken for a report of the run.
    /// </summary>
    /// <param name="name">Its logical name.</param>
    /// <param name="ending">Its file's ending, with its dot.</param>
    [Theory]
    [InlineData(ShardReporters.Jasmine, ".reporter.cjs")]
    [InlineData(ShardReporters.Node, ".reporter.mjs")]
    public void A_reporter_is_written_beside_the_results_directory_and_never_inside_it(string name, string ending)
    {
        var tests = Shards.Tests(_temp.Path, "jasmine", _ => [], new Answers((_, _) => new ShardAnswer(0, string.Empty, string.Empty)));
        var run = Shards.Next(tests)();

        var written = ShardReporters.Write(tests.Files, run, name, ending);

        Assert.Equal(run.Results + ending, written);
        Assert.Equal(ShardReporters.TextOf(name), File.ReadAllText(written));
        Assert.Empty(Directory.GetFiles(run.Results));
        Assert.Equal(Path.GetDirectoryName(run.Results), Path.GetDirectoryName(written));
    }

    /// <summary>
    /// A module Node.js loads is named by a <c>file:</c> URL that names the file again; a path that is none is refused.
    /// </summary>
    [Fact]
    public void A_module_is_given_to_node_by_a_file_url()
    {
        var path = Path.Combine(_temp.Path, "a b", "x.reporter.mjs");
        var url = ShardReporters.UrlOf(path);

        Assert.StartsWith("file:///", url, StringComparison.Ordinal);
        Assert.DoesNotContain(" ", url, StringComparison.Ordinal);
        Assert.Equal(path, new Uri(url).LocalPath);
        Assert.Throws<ArgumentNullException>(() => ShardReporters.UrlOf(null!));
    }

    /// <summary>
    /// Every byte of a path's UTF-8 a URL would read as more than itself is escaped - a blank, a <c>%</c>, a <c>#</c>, a
    /// <c>?</c>, a letter beyond ASCII, a backslash in a POSIX name - by the path's own form, whatever machine writes it: a
    /// drive's and a share's parted by either slash, a POSIX one by <c>/</c> alone.
    /// </summary>
    [Theory]
    [InlineData(@"C:\runs\a b\50%#1?\é.mjs", "file:///C:/runs/a%20b/50%25%231%3F/%C3%A9.mjs")]
    [InlineData(@"\\host\share\r\x.mjs", "file://host/share/r/x.mjs")]
    [InlineData(@"/home/u/a b/x#1.mjs", "file:///home/u/a%20b/x%231.mjs")]
    [InlineData(@"/tmp/a\b/x.mjs", "file:///tmp/a%5Cb/x.mjs")]
    public void A_modules_url_escapes_what_a_url_reads_otherwise(string path, string url)
        => Assert.Equal(url, ShardReporters.UrlOf(path));

    /// <summary>
    /// node:test's reporter, run by Node over the events Node 22.12.0 was measured to tell it (<c>events.jsonl</c>), tells a
    /// test skipped by its option or by itself as one that did not run, and a todo so too, though Node ends each with
    /// <c>test:pass</c>; one that passed or failed as one that ran; each with its file; and no suite, nor a file, as a test.
    /// </summary>
    [Fact]
    public async Task Nodes_reporter_tells_each_test_as_its_events_say()
    {
        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a run of the reporter the harness gives Node", "node");

        _temp.WriteFile("reporter.mjs", ShardReporters.TextOf(ShardReporters.Node));
        _temp.WriteFile("events.jsonl", ShardFixtures.Text("node", "events.jsonl"));
        _temp.WriteFile(
            "driver.mjs",
            """
            import reporter from './reporter.mjs';
            import { readFileSync, writeFileSync } from 'node:fs';

            const events = readFileSync(process.argv[2], 'utf8').split('\n').filter(line => line.trim()).map(line => JSON.parse(line));
            let written = '';

            for await (const chunk of reporter((async function* () { yield* events; })())) {
              written += chunk;
            }

            writeFileSync(process.argv[3], written);

            """);

        var ran = await harness.ProcessRunner.RunAsync(
            new ProcessRequest { FileName = harness.ProcessRunner.Locate("node").Path!, Arguments = ["driver.mjs", "events.jsonl", "report.json"], WorkingDirectory = _temp.Path },
            TestContext.Current.CancellationToken);

        Assert.Equal(0, ran.ExitCode);

        var tests = new List<ReportedTest>();

        Assert.Null(ResultFiles.ReadTests(() => File.OpenRead(_temp.Combine("report.json")), tests.Add));
        Assert.Equal(
            [("cart > adds", true), ("cart > fails", true), ("cart > skips itself", false), ("cart > when empty > is a todo", false), ("cart > when empty > is pending by option", false)],
            tests.Where(test => test.Name.StartsWith("cart > ", StringComparison.Ordinal) && test.Name.Split(" > ")[^1] is ("adds" or "fails" or "is a todo" or "is pending by option" or "skips itself"))
                .Select(test => (test.Name, test.Ran)).OrderBy(test => test.Name, StringComparer.Ordinal));

        // The same run's own JUnit report of Node's names each of its tests alike.
        var own = new List<ReportedTest>();

        Assert.Null(ResultFiles.ReadTests(() => new MemoryStream(System.Text.Encoding.UTF8.GetBytes(ShardFixtures.Text("node", "junit.xml"))), own.Add));
        Assert.Equal(own.Select(test => test.Name).Where(name => name.StartsWith("cart > ", StringComparison.Ordinal)), tests.Select(test => test.Name).Where(name => name.StartsWith("cart > ", StringComparison.Ordinal)));
        Assert.DoesNotContain(tests, test => !test.Loaded && (test.Name is "cart" or "when empty" or "cart > when empty" || test.Name.EndsWith(".mjs", StringComparison.Ordinal)));
        Assert.All(tests.Where(test => test.Loaded), test => Assert.Equal((test.Source, false), (test.Name, test.Ran)));
        Assert.All(tests, test => Assert.EndsWith(".mjs", test.Source, StringComparison.Ordinal));
    }

    /// <summary>
    /// A test that holds subtests is told by node:test's reporter as the test Node counts it, behind its own subtests, with a
    /// failure of its own though each of them passed; a <c>describe</c> is not. The events are those Node.js tells of the two:
    /// the type of a suite's end is <c>suite</c>, and of a test's it is another or none.
    /// </summary>
    [Fact]
    public async Task Nodes_reporter_tells_a_test_that_holds_subtests_and_no_suite()
    {
        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a run of the reporter the harness gives Node", "node");

        _temp.WriteFile("reporter.mjs", ShardReporters.TextOf(ShardReporters.Node));
        _temp.WriteFile(
            "driver.mjs",
            """
            import reporter from './reporter.mjs';
            import { writeFileSync } from 'node:fs';

            const file = '/w/test/a.mjs';
            const start = (name, nesting) => ({ type: 'test:start', data: { name, nesting, file } });
            const end = (type, name, nesting, details) => ({ type, data: { name, nesting, file, details: { duration_ms: 1, ...details } } });
            const events = [
              start('own', 0), start('fine', 1), end('test:pass', 'fine', 1, { type: 'test' }), end('test:fail', 'own', 0, { type: 'test', error: { message: 'of its own' } }),
              start('cart', 0), start('adds', 1), end('test:pass', 'adds', 1, {}), end('test:pass', 'cart', 0, {}),
              start('group', 0), start('in', 1), end('test:pass', 'in', 1, {}), end('test:pass', 'group', 0, { type: 'suite' }),
            ];
            let written = '';

            for await (const chunk of reporter((async function* () { yield* events; })())) {
              written += chunk;
            }

            writeFileSync(process.argv[2], written);

            """);

        var ran = await harness.ProcessRunner.RunAsync(
            new ProcessRequest { FileName = harness.ProcessRunner.Locate("node").Path!, Arguments = ["driver.mjs", "report.json"], WorkingDirectory = _temp.Path },
            TestContext.Current.CancellationToken);

        Assert.Equal(0, ran.ExitCode);

        var tests = new List<ReportedTest>();

        Assert.Null(ResultFiles.ReadTests(() => File.OpenRead(_temp.Combine("report.json")), tests.Add));
        Assert.Equal(
            [("own > fine", false), ("own", true), ("cart > adds", false), ("cart", false), ("group > in", false)],
            tests.Where(test => !test.Loaded).Select(test => (test.Name, test.Red)));
    }

    /// <summary>
    /// node:test's reporter writes each text as Unicode text: half of a surrogate pair in a test's name or its file's, which
    /// JSON would write as an escape no Unicode text holds, as U+FFFD, a whole pair as it is - so its report is read whole.
    /// </summary>
    [Fact]
    public async Task Nodes_reporter_writes_half_of_a_surrogate_pair_as_U_FFFD()
    {
        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a run of the reporter the harness gives Node", "node");

        _temp.WriteFile("reporter.mjs", ShardReporters.TextOf(ShardReporters.Node));
        _temp.WriteFile(
            "driver.mjs",
            """
            import reporter from './reporter.mjs';
            import { writeFileSync } from 'node:fs';

            const events = [
              { type: 'test:pass', data: { name: 'half \uD83D of a pair', file: '/w/test/a\uDE00.mjs', details: { duration_ms: 1 } } },
              { type: 'test:fail', data: { name: 'whole 😀', file: '/w/test/b.mjs', details: { duration_ms: 1, error: { message: 'cut \uDE00' } } } },
            ];
            let written = '';

            for await (const chunk of reporter((async function* () { yield* events; })())) {
              written += chunk;
            }

            writeFileSync(process.argv[2], written);

            """);

        var ran = await harness.ProcessRunner.RunAsync(
            new ProcessRequest { FileName = harness.ProcessRunner.Locate("node").Path!, Arguments = ["driver.mjs", "report.json"], WorkingDirectory = _temp.Path },
            TestContext.Current.CancellationToken);

        Assert.Equal(0, ran.ExitCode);

        var tests = new List<ReportedTest>();

        Assert.Null(ResultFiles.ReadTests(() => File.OpenRead(_temp.Combine("report.json")), tests.Add));
        Assert.Equal(
            [("half � of a pair", "/w/test/a�.mjs"), ("whole 😀", "/w/test/b.mjs")],
            tests.Where(test => !test.Loaded).Select(test => (test.Name, test.Source)));
    }

    /// <summary>
    /// jasmine's reporter, run by Node over the events jasmine 7.0.0 was measured to tell it of a filtered run
    /// (<c>events-filter.jsonl</c>), writes a test of each spec the run ran or held pending, with its file, and names apart
    /// each spec the filter left out, which is no test of the run: a shard's report holds what it was dealt and no more. What
    /// a suite or the whole run failed by outside a spec, which jasmine tells in their own events, is named apart too.
    /// </summary>
    [Fact]
    public async Task Jasmines_reporter_writes_what_ran_and_names_what_the_filter_left_out_apart()
    {
        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a run of the reporter the harness gives jasmine", "node");

        _temp.WriteFile("reporter.cjs", ShardReporters.TextOf(ShardReporters.Jasmine));
        var told = ShardFixtures.Text("jasmine", "events-filter.jsonl");
        var suite = told.LastIndexOf("\"failedExpectations\":[]", told.LastIndexOf("{\"event\":\"jasmineDone\"", StringComparison.Ordinal), StringComparison.Ordinal);

        told = told[..suite] + "\"failedExpectations\":[{\"message\":\"the <store> did not close\"}]" + told[(suite + "\"failedExpectations\":[]".Length)..];
        told = told[..told.LastIndexOf("\"failedExpectations\":[]", StringComparison.Ordinal)] + "\"failedExpectations\":[{\"message\":\"late\"}]"
            + told[(told.LastIndexOf("\"failedExpectations\":[]", StringComparison.Ordinal) + "\"failedExpectations\":[]".Length)..];
        _temp.WriteFile("events.jsonl", told);
        _temp.WriteFile(
            "driver.cjs",
            """
            const Reporter = require('./reporter.cjs');
            const { readFileSync } = require('node:fs');

            const reporter = new Reporter();

            for (const line of readFileSync(process.argv[2], 'utf8').split('\n').filter(text => text.trim())) {
              const { event, ...result } = JSON.parse(line);

              if (typeof reporter[event] === 'function') {
                reporter[event](result);
              }
            }

            """);

        var report = _temp.Combine("report.xml");
        var ran = await harness.ProcessRunner.RunAsync(
            new ProcessRequest
            {
                FileName = harness.ProcessRunner.Locate("node").Path!,
                Arguments = ["driver.cjs", "events.jsonl"],
                WorkingDirectory = _temp.Path,
                Environment = new Dictionary<string, string?> { [ShardReporters.ReportVariable] = report },
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(0, ran.ExitCode);

        var tests = new List<ReportedTest>();

        Assert.Null(ResultFiles.ReadTests(() => File.OpenRead(report), tests.Add));
        Assert.Equal(4, tests.Count);
        Assert.Equal(2, tests.Count(test => test.Ran));
        Assert.All(tests, test => Assert.EndsWith("Spec.js", test.Source, StringComparison.Ordinal));
        Assert.Equal(
            ["pending: the <store> did not close", "the whole run: late"],
            XDocument.Load(report).Descendants("property").Where(property => (string?)property.Attribute("name") == "outside").Select(property => (string?)property.Attribute("value")));
        Assert.Equal(13, LinearRegex.Compile("<property name=\"excluded\" value=\"").Matches(File.ReadAllText(report)).Count);
    }

    /// <summary>
    /// unittest's program, run by Python over a project whose module prints as it is imported: told to list, it writes each
    /// test's id to the file the variable names, and nothing of what was printed; told to run them after a lone <c>--</c>, as a
    /// shard is given them, it writes one report
    /// where a class whose <c>setUpClass</c> skips tells each of its tests skipped, and a test whose subtest skips is its own
    /// outcome, with no test of the subtest's own.
    /// </summary>
    [Fact]
    public async Task Unittests_program_lists_and_reports_each_test_as_unittest_ran_it()
    {
        var harness = new HarnessFactory();
        var python = await PythonTools.RunsAsync("a run of the program the harness gives unittest");

        _temp.WriteFile("tests/__init__.py", string.Empty);
        _temp.WriteFile(
            "tests/test_cart.py",
            """
            import unittest

            print("connecting to the database")


            class Cart(unittest.TestCase):
                def test_adds(self):
                    pass

                def test_sizes(self):
                    with self.subTest(size=1):
                        self.skipTest("not this size")


            class Store(unittest.TestCase):
                @classmethod
                def setUpClass(cls):
                    raise unittest.SkipTest("no database")

                def test_keeps(self):
                    pass

            """);

        var list = _temp.Combine("list.txt");
        var listed = await RunAsync(new Dictionary<string, string?> { [ShardReporters.ReportVariable] = list, [UnittestShards.ListVariable] = "1" }, "discover", "-s", "tests", "-t", ".");

        Assert.Equal(0, listed.ExitCode);
        Assert.Equal("tests.test_cart.Cart.test_adds\ntests.test_cart.Cart.test_sizes\ntests.test_cart.Store.test_keeps\n", File.ReadAllText(list));

        var report = _temp.Combine("report.xml");
        var run = await RunAsync(
            new Dictionary<string, string?> { [ShardReporters.ReportVariable] = report, [UnittestShards.TopLevelVariable] = _temp.Path },
            "-v",
            "--",
            "tests.test_cart.Cart.test_adds",
            "tests.test_cart.Cart.test_sizes",
            "tests.test_cart.Store.test_keeps");

        Assert.Equal(0, run.ExitCode);

        var tests = new List<ReportedTest>();

        Assert.Null(ResultFiles.ReadTests(() => File.OpenRead(report), tests.Add));
        Assert.Equal(
            [("tests.test_cart.Cart.test_adds", true), ("tests.test_cart.Cart.test_sizes", true), ("tests.test_cart.Store.test_keeps", false)],
            tests.Select(test => (test.Full, test.Ran)));

        Task<ProcessResult> RunAsync(IReadOnlyDictionary<string, string?> environment, params string[] arguments)
            => harness.ProcessRunner.RunAsync(
                new ProcessRequest
                {
                    FileName = python,
                    Arguments = ["-c", ShardReporters.TextOf(ShardReporters.Unittest), .. arguments],
                    WorkingDirectory = _temp.Path,
                    Environment = environment,
                },
                TestContext.Current.CancellationToken);
    }
}
