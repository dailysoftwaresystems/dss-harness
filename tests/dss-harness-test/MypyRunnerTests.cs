using System.Text;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>A run of mypy, made again where it stopped at a file it can go on without (<see cref="MypyRunner"/>).</summary>
public sealed class MypyRunnerTests : IDisposable
{
    private readonly TempDirectory _directory = new();

    /// <summary>The project's folder, in a folder of its own beside what the graph keeps.</summary>
    private string Project => _directory.Combine("project");

    private string Place => _directory.Combine("place");

    private Core.Codebase.ToolFolder Made => new(PythonTools.Files, _directory.Path, _directory.Combine("made"));

    public void Dispose() => _directory.Dispose();

    /// <summary>mypy is run once by the project's interpreter, from the project's folder, handed its words in a file; what the shell says of Python's path is not handed on.</summary>
    [Fact]
    public async Task Mypy_IsRunOnceByTheProjectsPython_HandedItsWordsInAFile()
    {
        Write("src/shop/__init__.py", "tests/test_x.py");
        var runner = new Scripted(this, _ => (0, "", ""));

        var answer = await AskAsync(runner, ["src"], "src/shop/__init__.py", "tests/test_x.py");

        Assert.Null(answer.Failed);
        Assert.True(answer.Bytes);
        var request = Assert.Single(runner.Requests);
        Assert.Equal(("python", Project), (request.FileName, request.WorkingDirectory));
        Assert.Equal<IEnumerable<string>>(["-m", "mypy", $"@{Path.Combine(Place, "arguments")}"], request.Arguments);
        Assert.Equal($"{Path.Combine(Project, "src")}{Path.PathSeparator}{Path.Combine(Place, "copies")}", request.Environment["MYPYPATH"]);
        Assert.Equal(["1", null, null], new[] { "PYTHONSAFEPATH", "PYTHONPATH", "MYPY_CACHE_DIR" }.Select(name => request.Environment[name]));
        Assert.Equal<IEnumerable<string>>(["src/shop/__init__.py", "tests/test_x.py"], Words(runner, 0)[^2..]);
    }

    /// <summary>
    /// Files mypy cannot parse cost two runs of it and one pass of Python's, however many they are: the first it names has every
    /// other looked for at once, and an empty file stands in for each from then on.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(40)]
    public async Task FilesThatDoNotParse_CostOneRunMore_HoweverMany(int broken)
    {
        string[] files = [.. Enumerable.Range(0, broken).Select(at => $"broken{at}.py"), "fine.py"];
        Write(files);
        var runner = new Scripted(this, words => Shadowed(words).Count == 0 ? (2, Error("broken0.py", 3, "syntax", "Expected an expression"), "") : (1, "", ""))
        {
            Compiles = _ => string.Concat(Enumerable.Range(0, broken).Select(at => $"*** Error compiling 'broken{at}.py'...\n  File \"broken{at}.py\", line 1\nSyntaxError: invalid syntax\n\n")),
        };

        var answer = await AskAsync(runner, [], files);

        Assert.Null(answer.Failed);
        Assert.Equal(["mypy", "compileall", "mypy"], runner.Modules);
        Assert.Equal(files[..broken].Order(StringComparer.Ordinal), Shadowed(Words(runner, 2)).Order(StringComparer.Ordinal));
        Assert.Equal("line 3: Expected an expression", answer.Unparsed["broken0.py"]);
        Assert.Equal(broken, answer.Unparsed.Count);
        Assert.All(answer.Unparsed.Where(file => file.Key != "broken0.py"), file => Assert.Equal("Python cannot compile it", file.Value));
        Assert.Equal(["-I", "-X", $"pycache_prefix={Path.Combine(Made.Path, "compiled")}", "-m", "compileall", "-q", "-f", "-i", Path.Combine(Place, "files")], runner.Requests[1].Arguments);
    }

    /// <summary>A file the same mypy could not parse, whose text stands, is an empty one from the first run on: no run finds it again, and none of Python's; one more that does not parse has the pass of Python's made as the first found.</summary>
    [Fact]
    public async Task AFileKnownNotToParse_CostsNoRun_AndOneFoundBesideItIsLookedForAsTheFirst()
    {
        Write("a.py", "b.py", "c.py");
        var moved = new MypyMoved(new HashSet<string>(), [], Packages: false) { Unparsed = new Dictionary<string, string> { ["a.py"] = "line 1: no", ["gone.py"] = "line 1: no" } };
        var known = new Scripted(this, _ => (0, "", ""));
        var again = await new MypyRunner(known, PythonTools.Files, Tool).AskAsync(Project, null, Place, Made, new PythonRun([], ["a.py", "b.py", "c.py"]), None, null, moved, _ => null, TestContext.Current.CancellationToken);

        Assert.Equal(["mypy"], known.Modules);
        Assert.Equal(["a.py"], Shadowed(Words(known, 0)));
        Assert.Equal(new Dictionary<string, string> { ["a.py"] = "line 1: no" }, again.Unparsed);

        var more = new Scripted(this, words => Shadowed(words).Count == 1 ? (2, Error("b.py", 1, "syntax", "nor this"), "") : (0, "", ""));
        Assert.Equal(["a.py", "b.py"], (await new MypyRunner(more, PythonTools.Files, Tool).AskAsync(Project, null, Place, Made, new PythonRun([], ["a.py", "b.py", "c.py"]), None, null, moved, _ => null, TestContext.Current.CancellationToken)).Unparsed.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["mypy", "compileall", "mypy"], more.Modules);
    }

    /// <summary>One mypy's own parser alone refuses is added as it names it, with no second pass of Python's; one it names again ends the runs.</summary>
    [Fact]
    public async Task AFileMypyAloneCannotParse_IsAdded_AndOneItNamesTwiceEndsTheRuns()
    {
        Write("a.py", "b.py", "c.py");
        var added = new Scripted(this, words => Shadowed(words).Count switch { 0 => (2, Error("a.py", 1, "syntax", "no"), ""), 1 => (2, Error("b.py", 1, "syntax", "nor this"), ""), _ => (0, "", "") });

        Assert.Equal(["a.py", "b.py"], (await AskAsync(added, [], "a.py", "b.py", "c.py")).Unparsed.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["mypy", "compileall", "mypy", "mypy"], added.Modules);

        var stuck = new Scripted(this, _ => (2, Error("a.py", 1, "syntax", "no"), ""));
        var answer = await AskAsync(stuck, [], "a.py", "b.py");

        Assert.Equal("mypy stopped at 'a.py', which it cannot go on without: no", answer.Failed);
        Assert.Null(answer.Answers);
        Assert.Equal(["mypy", "compileall", "mypy"], stuck.Modules);
    }

    /// <summary>A file whose name mypy says another has is read from a copy, its text the same; where the copy is refused too, the runs end.</summary>
    [Fact]
    public async Task AFileWhoseNameAnotherHas_IsReadFromACopy()
    {
        Write("types.py", "a.py");
        var runner = new Scripted(this, words => words.Contains("types.py", StringComparer.Ordinal) ? (2, Error("types.py", -1, "misc", "Duplicate module named 'types'"), "") : (0, "", ""));

        var answer = await AskAsync(runner, [], "a.py", "types.py");

        Assert.Null(answer.Failed);
        Assert.Equal([new("a.py", "a", false), new("types.py", $"{PythonModules.Copy}1", true)], answer.Modules);
        var copy = Path.Combine(Place, "copies", $"{PythonModules.Copy}1.py");
        Assert.Equal<IEnumerable<string>>(["a.py", copy], Words(runner, 1)[^2..]);
        Assert.Equal("# types.py\n", File.ReadAllText(copy));

        var stuck = new Scripted(this, _ => (2, Error("types.py", -1, "misc", "Duplicate module named 'types'"), ""));
        Assert.Equal("mypy stopped at 'types.py': Duplicate module named 'types'", (await AskAsync(stuck, [], "types.py")).Failed);
        Assert.Equal(["mypy", "mypy"], stuck.Modules);
    }

    /// <summary>What a column counts is seen by a file of the graph's own, of a mypy that takes every option and of one that lacks some; one that answers nothing of it is not read.</summary>
    [Theory]
    [InlineData(10, true)]
    [InlineData(6, false)]
    [InlineData(2, false)]
    public async Task WhatAColumnCounts_IsSeen_NotToldByTheOptionsItTakes(int column, bool bytes)
    {
        Write("a.py");
        Assert.Equal((bytes, "linux"), await SeenAsync(new Scripted(this, _ => (0, "", "")) { Probe = MypyDouble.Probe("linux", column) }));
        Assert.Equal((bytes, "darwin"), await SeenAsync(new Scripted(this, words => words.Contains("--no-native-parser", StringComparer.Ordinal) ? (2, "", "mypy: error: unrecognized arguments: --no-native-parser\n") : (0, "", "")) { Probe = MypyDouble.Probe("darwin", column) }));
        await Assert.ThrowsAsync<MypyAnswerException>(() => AskAsync(new Scripted(this, _ => (0, "", "")) { Probe = new MypyModule(MypyProbe.Module, "x.py") }, [], "a.py"));

        async Task<(bool, string?)> SeenAsync(Scripted runner) => await AskAsync(runner, [], "a.py") is var answer ? (answer.Bytes, answer.Platform) : default;
    }

    /// <summary>
    /// A cache that holds the answers of two versions of Python, as one whose environment moved to another does, is made anew by one run
    /// more; and what mypy keeps of a file that moved is taken out before it is asked, and of no other.
    /// </summary>
    [Fact]
    public async Task WhatIsKept_IsOfOneVersion_AndOfNoFileThatMoved()
    {
        Write("a.py", "b/__init__.py", "c.py");
        string Kept(string record) => Path.Combine(Made.Path, "cache", "3.14", record);
        _directory.WriteFile("made/cache/3.13/a.meta.json", "{}");
        var runner = new Scripted(this, _ => (0, "", ""));

        Assert.Null((await AskAsync(runner, [], "a.py")).Failed);
        Assert.Equal(["mypy", "mypy"], runner.Modules);
        Assert.False(Directory.Exists(Path.Combine(Made.Path, "cache", "3.13")));

        foreach (var record in new[] { "a.meta.json", "b/__init__.meta.json", "c.meta.json", "far.meta.json" })
        {
            _directory.WriteFile($"made/cache/3.14/{record}", "{}");
        }

        _ = await new MypyRunner(runner, PythonTools.Files, Tool).AskAsync(Project, null, Place, Made, new PythonRun([], ["a.py", "b/__init__.py", "c.py"]), None, null, new MypyMoved(new HashSet<string> { "a.py", "b/__init__.py" }, ["far"], false), _ => null, TestContext.Current.CancellationToken);
        Assert.Equal([false, false, true, false], new[] { "a.meta.json", "b/__init__.meta.json", "c.meta.json", "far.meta.json" }.Select(record => File.Exists(Kept(record))));
    }

    /// <summary>
    /// Where the packages beside mypy may be others, what it keeps of each is taken out - of one that is a module, of one with an
    /// <c>__init__</c> and of one without -, and nothing of the project's own nor of its library.
    /// </summary>
    [Fact]
    public async Task WhereThePackagesMayBeOthers_WhatIsKeptOfEachGoes_AndOfNothingElse()
    {
        Write("a.py");
        string Of(string path) => $"{{\"path\": {System.Text.Json.JsonSerializer.Serialize(_directory.Combine(path))}}}";
        var records = new (string Record, string Text, bool Stays)[]
        {
            ("mine.meta.json", "{\"path\": \"mine.py\"}", true), ("own/__init__.meta.json", "{\"path\": \"own/__init__.py\"}", true),
            ("sys/__init__.meta.json", Of("site/mypy/typeshed/stdlib/sys/__init__.pyi"), true), ("yaml/__init__.meta.json", Of("site/mypy/typeshed/stubs/yaml/__init__.pyi"), true),
            ("six.meta.json", Of("site/six.py"), false), ("attr/__init__.meta.json", Of("site/attr/__init__.py"), false), ("attr/deep/x.meta.json", "{}", false),
            ("google.meta.json", Of("site/google"), false), ("google/cloud.meta.json", "{}", false), ("odd.meta.json", "no JSON", false),
        };

        foreach (var (record, text, _) in records)
        {
            _directory.WriteFile($"made/cache/3.14/{record}", text);
        }

        var answer = await new MypyRunner(new Scripted(this, _ => (0, "", "")), PythonTools.Files, Tool).AskAsync(Project, null, Place, Made, new PythonRun([], ["a.py"]), None, null, new MypyMoved(new HashSet<string>(), [], true), _ => null, TestContext.Current.CancellationToken);

        Assert.Null(answer.Anew);
        Assert.Equal(records.Select(record => (record.Record, record.Stays)), records.Select(record => (record.Record, File.Exists(Path.Combine(Made.Path, "cache", "3.14", record.Record)))));
    }

    /// <summary>
    /// What an earlier run's record said of a module is taken while the record stands, of the same length and written when it was, with nothing of it read; one written since is read.
    /// Red where every record of a cache is read at each run, or a moved one is not.
    /// </summary>
    [Fact]
    public async Task ARecordThatStandsAsItDid_IsTakenAsItWasRead()
    {
        Write("a.py");
        var kept = (await RunAsync(_ => null)).Modules.ToDictionary(StringComparer.Ordinal);
        var record = Path.Combine(Made.Path, "cache", "3.14", $"{MypyProbe.Module}.meta.json");
        var (text, written) = (File.ReadAllText(record), File.GetLastWriteTimeUtc(record));

        // Told by nothing but how it stands: what it holds now no reader could read.
        File.WriteAllText(record, new string('x', text.Length));
        File.SetLastWriteTimeUtc(record, written);
        Assert.Equal(kept[MypyProbe.Module].Path, (await RunAsync(kept.GetValueOrDefault, writes: false)).PathOf(MypyProbe.Module));
        File.SetLastWriteTimeUtc(record, written.AddSeconds(1));
        await Assert.ThrowsAsync<MypyAnswerException>(() => RunAsync(kept.GetValueOrDefault, writes: false));

        async Task<MypyAnswers> RunAsync(Func<string, MypyCheckedModule?> of, bool writes = true)
            => (await new MypyRunner(new Scripted(this, _ => (0, "", "")) { Writes = writes }, PythonTools.Files, Tool).AskAsync(Project, null, Place, Made, new PythonRun([], ["a.py"]), None, null, new MypyMoved(new HashSet<string>(), [], false), of, TestContext.Current.CancellationToken)).Answers!;
    }

    /// <summary>The real mypy takes a file of the same length written in the same second for the one it read; one said to have moved it reads.</summary>
    [Fact]
    public async Task TheRealMypy_ReadsAFileThatMovedInTheSameSecond()
    {
        var python = await PythonTools.WithAsync("mypy");
        var runner = new MypyRunner(PythonTools.Runner, PythonTools.Files, new MypyTool(python, ["-m", "mypy"], python, null, "key"));
        var second = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        Assert.Equal(["a", "a", "b"], [await ReachedAsync("a", null), await ReachedAsync("b", []), await ReachedAsync("b", ["use.py"])]);

        async Task<string> ReachedAsync(string called, string[]? moved)
        {
            File.SetLastWriteTimeUtc(_directory.WriteFile("project/use.py", $"def a(): ...\ndef b(): ...\n{called}()\n"), second);
            var answer = await runner.AskAsync(Project, null, Place, Made, new PythonRun([], ["use.py"]), None, null, moved is null ? null : new MypyMoved(moved.ToHashSet(), [], false), _ => null, TestContext.Current.CancellationToken);
            return Assert.Single(answer.Answers!.ReferencesOf("use")!).Name;
        }
    }

    /// <summary>An option of the cache's form a version lacks is left out; one that lacks the references' own cannot be asked.</summary>
    [Fact]
    public async Task AnOptionThisMypyLacks_IsLeftOut_ButNotTheOneThatGivesTheReferences()
    {
        Write("a.py");
        var older = new Scripted(this, words => words.Contains("--no-native-parser", StringComparer.Ordinal) ? (2, "", "mypy: error: unrecognized arguments: --no-native-parser --no-fixed-format-cache\n") : (0, "", ""));

        var answer = await AskAsync(older, [], "a.py");
        Assert.Null(answer.Failed);
        Assert.Contains("--no-sqlite-cache", Words(older, 1));

        var oldest = new Scripted(this, _ => (2, "", "mypy: error: unrecognized arguments: --export-ref-info\n"));
        Assert.Equal("this mypy does not take '--export-ref-info', by which it says what each reference is bound to", (await AskAsync(oldest, [], "a.py")).Failed);
        Assert.Single(oldest.Requests);

        var other = new Scripted(this, _ => (2, "", "mypy: error: unrecognized arguments: --output=json\n"));
        Assert.Equal("this mypy does not take '--output=json'", (await AskAsync(other, [], "a.py")).Failed);
    }

    /// <summary>A Python that is not there is the project's why, never the end of the sync.</summary>
    [Fact]
    public async Task APythonThatCannotBeStarted_IsWhy()
    {
        Write("a.py");
        Assert.Equal("'python' could not be started: none there", (await AskAsync(new Scripted(this, _ => throw new ProgramStartException("python", "none there.")), [], "a.py")).Failed);
    }

    /// <summary>
    /// The real mypy binds a direct call, an override, a Protocol's method and an attribute of an unannotated test, and gives an
    /// untyped receiver, a name no one declares and a name alike elsewhere nothing; a file that does not parse leaves every other
    /// bound; and it writes nothing in the project.
    /// </summary>
    [Fact]
    public async Task TheRealMypy_BindsWhatItKnowsAndNothingElse()
    {
        var python = await PythonTools.WithAsync("mypy");
        Write("src/shop/__init__.py", "alike.py", "a/conftest.py", "b/conftest.py");
        _directory.WriteFile("project/src/shop/cart.py", """
            from typing import Protocol


            class Pays(Protocol):
                def pay(self) -> bool: ...


            class Card:
                def pay(self) -> bool:
                    return True

                def lonely(self) -> int:
                    return 1


            class Gold(Card):
                def pay(self) -> bool:
                    return False
            """);
        _directory.WriteFile("project/alike.py", "class Alone:\n    def lonely(self): ...\n");
        _directory.WriteFile("project/broken.py", "def (:\n");
        _directory.WriteFile("project/a/conftest.py", "from shop.cart import Card\nCard().lonely()\n");
        _directory.WriteFile("project/tests/test_x.py", """
            import broken
            from shop.cart import Card, Gold, Pays


            def test_known(value, pays: Pays):
                Gold().pay()
                Gold().lonely()
                pays.pay()
                value.lonely()
                "é"; Card().lonely()
                Card().nothing()
                broken.lonely()
            """);
        string[] files = ["src/shop/__init__.py", "src/shop/cart.py", "alike.py", "broken.py", "a/conftest.py", "b/conftest.py", "tests/test_x.py"];

        var runner = new MypyRunner(PythonTools.Runner, PythonTools.Files, new MypyTool(python, ["-m", "mypy"], python, null, "key"));
        var answer = await runner.AskAsync(Project, null, Place, Made, new PythonRun(["a", "b", "src"], files), None, null, null, _ => null, TestContext.Current.CancellationToken);

        Assert.Null(answer.Failed);
        Assert.Equal(["broken.py"], answer.Unparsed.Keys);
        var answers = answer.Answers!;
        var bound = answers.ReferencesOf("tests.test_x")!.Select(reference => (reference.Line, reference.Column, answers.DeclarationOf(reference.Target)?.Name)).ToList();

        Assert.Equal(
            [
                (6, 4, "Gold"), (6, 4, "Gold.pay"), (7, 4, "Gold"), (7, 4, "Card.lonely"), (8, 4, "Pays.pay"), (9, 4, null), (10, 10, "Card"), (10, 10, "Card.lonely"),
                (11, 4, "Card"), (11, 4, null), (12, 4, null),
            ],
            bound);

        // Both conftest.py, one of them from a copy.
        Assert.Equal(["conftest", $"{PythonModules.Copy}1"], answer.Modules.Where(module => module.Path.EndsWith("conftest.py", StringComparison.Ordinal)).Select(module => module.Module));
        Assert.Equal("shop.cart.Card", answers.ReferencesOf("conftest")![0].Target);
        Assert.Equal(files.Order(StringComparer.Ordinal), Directory.EnumerateFiles(Project, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(Project, file).Replace('\\', '/')).Order(StringComparer.Ordinal));
    }

    private void Write(params string[] files)
    {
        foreach (var file in files)
        {
            _directory.WriteFile($"project/{file}", $"# {file}\n");
        }
    }

    private static readonly Dictionary<string, string> None = [];

    private Task<MypyRunAnswer> AskAsync(IProcessRunner runner, string[] folders, params string[] files)
        => new MypyRunner(runner, PythonTools.Files, Tool).AskAsync(Project, null, Place, Made, new PythonRun(folders, files), None, null, new MypyMoved(new HashSet<string>(), [], false), _ => null, TestContext.Current.CancellationToken);

    private static MypyTool Tool { get; } = new("python", ["-m", "mypy"], "python", null, "key");

    private static string[] Words(Scripted runner, int request) => runner.Words[request];

    /// <summary>The files the words of a run have an empty one stand in for.</summary>
    private static List<string> Shadowed(string[] words) => [.. words.Index().Where(word => word.Item == "--shadow-file").Select(word => words[word.Index + 1])];

    private static string Error(string file, int line, string code, string message) => $$"""{"file": "{{file}}", "line": {{line}}, "message": "{{message}}", "code": "{{code}}", "severity": "error"}""" + "\n";

    /// <summary>A mypy that ends as it is told by the words it was handed, and a compile pass that writes what it is told; a run that checked leaves a cache.</summary>
    private sealed class Scripted(MypyRunnerTests test, Func<string[], (int Exit, string Output, string Error)> mypy) : IProcessRunner
    {
        public List<ProcessRequest> Requests { get; } = [];

        public List<string[]> Words { get; } = [];

        /// <summary>What a run that checks answers of the graph's own file.</summary>
        public MypyModule Probe { get; init; } = MypyDouble.Probe();

        /// <summary>Whether a run that checks leaves that answer; else what stands in the cache stays.</summary>
        public bool Writes { get; init; } = true;

        public Func<string[], string> Compiles { get; init; } = _ => string.Empty;

        /// <summary>The module each request ran.</summary>
        public IEnumerable<string> Modules => Requests.Select(request => request.Arguments[request.Arguments.ToList().IndexOf("-m") + 1]);

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);

            if (request.Arguments.Contains("compileall"))
            {
                Words.Add([]);
                return Task.FromResult(new ProcessResult(1, Compiles([]), string.Empty, TimeSpan.Zero, TimedOut: false));
            }

            var words = File.ReadAllText(request.Arguments[^1][1..], Encoding.UTF8).Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Words.Add(words);
            var (exit, output, error) = mypy(words);

            if (exit < 2 && Writes)
            {
                Probe.Write(Path.Combine(test.Made.Path, "cache", "3.14"), test.Project, new Dictionary<string, MypyModule>());
            }

            return Task.FromResult(new ProcessResult(exit, output, error, TimeSpan.Zero, TimedOut: false));
        }

        public ProgramLocation Locate(string command) => new(command, ProgramFound.OnPath, command);

        public ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }
}
