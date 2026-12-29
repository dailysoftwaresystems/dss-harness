using System.Text.Json;
using DssHarness.Core.Build;
using DssHarness.Core.Codebase;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;
using DssHarness.Core.Walks;

namespace DssHarness.Tests;

/// <summary>
/// Which of ctest's entries runs a program what changed comes to, where the program is the test itself: from what the
/// codebase graph says a change comes to, by the files CMake says each program is compiled from, to the entry whose command
/// names that program by its path - never by a name alike.
/// </summary>
public sealed class CtestProgramsTests : IDisposable
{
    private const string Clamp = "c:clamp";
    private const string Divide = "c:divide";

    private readonly TempDirectory _temp = new();
    private readonly CtestShards _strategy = new();

    /// <summary>A library of two functions, its program, a test program of each function, and one that calls neither.</summary>
    private static readonly (string Path, string Text)[] Calc =
    [
        ("src/calc.h", "int clamp(int value);\nint divide(int a, int b);\n"),
        ("src/calc.c", "#include \"calc.h\"\nint clamp(int value) { return value > 9 ? 9 : value; }\nint divide(int a, int b) { return a / b; }\n"),
        ("src/main.c", "#include \"calc.h\"\nint main(void) { return divide(clamp(4), 2); }\n"),
        ("tests/test_clamp.c", "#include \"../src/calc.h\"\nint main(void) { return clamp(12) == 9 ? 0 : 1; }\n"),
        ("tests/test_divide.c", "#include \"../src/calc.h\"\nint main(void) { return divide(4, 2) == 2 ? 0 : 1; }\n"),
        ("tests/test_links.c", "#include \"../src/calc.h\"\nint main(void) { return 0; }\n"),
        ("README.md", "# Calc\n\nIt clamps.\n"),
    ];

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    // ---- What a change comes to ----

    /// <summary>
    /// A change of a function comes to each file whose <c>main</c> runs it, with the way there, and to no file that only
    /// links what it is in; the graph is asked for them only where a leg starts programs.
    /// </summary>
    [Fact]
    public void AChange_ComesToEachFileWhoseMainRunsIt_AndToNoneThatOnlyLinksIt()
    {
        var affected = Changed(Calc, ("src/calc.c", Clamp));
        var answer = AffectedTests.Of(affected, programs: true);

        Assert.Empty(answer.Tests);
        Assert.Equal([("src/main.c", true), ("tests/test_clamp.c", true)], answer.Files.Select(file => (file.Path, file.Begins)).Order());
        Assert.Equal(["clamp changed", "main calls clamp"], answer.Files.Single(file => file.Path == "tests/test_clamp.c").Way.Select(step => $"{step.Name} {step.Said}"));
        Assert.Equal([Clamp], answer.Files[0].Changes.Select(change => change.Id));
        Assert.Equal(["src/main.c", "tests/test_clamp.c", "tests/test_divide.c", "tests/test_links.c"], answer.Programs);
        Assert.Null(answer.Problem());

        var unasked = AffectedTests.Of(affected);

        Assert.Empty(unasked.Files);
        Assert.Empty(unasked.Programs);
    }

    /// <summary>A document comes to no file a program is made of.</summary>
    [Fact]
    public void ADocument_ComesToNoFileAProgramIsMadeOf()
        => Assert.Empty(AffectedTests.Of(Changed(Calc, ("README.md", null)), programs: true).Files);

    // ---- Which entry runs it ----

    /// <summary>
    /// However its entry is made - its program alone, the command a loop writes, or one a function starts through a launcher -
    /// each entry whose program runs what changed is chosen, and one that only links it is not; and each says why, a short
    /// line a step.
    /// </summary>
    [Fact]
    public async Task EachEntryWhoseProgramRunsWhatChanged_IsChosen_HoweverItIsMade()
    {
        var listing = await ListedAsync(
            [
                ("clamp", [Program("test_clamp")]),
                ("divide", ["/opt/cmake/bin/cmake", "-E", "env", "MODE=fast", Program("test_divide")]),
                ("app", [Program("app"), "--selftest"]),
                ("links", [Program("test_links")]),
            ],
            CalcPrograms);

        Assert.Equal(["clamp", "divide", "app"], Chosen(listing, (Clamp, "src/calc.c"), (Divide, "src/calc.c")).Names);

        var clamp = Chosen(listing, (Clamp, "src/calc.c"));

        Assert.Equal(["clamp", "app"], clamp.Names);
        Assert.False(clamp.Whole);
        Assert.Equal(
            ["clamp changed", "main calls clamp", "tests/test_clamp.c is a source of 'test_clamp'", "'test_clamp' makes test_clamp.exe", "ctest's 'clamp' runs test_clamp.exe"],
            clamp.Units[0].Path.Select(step => $"{step.Name} {step.Said}"));
        Assert.Equal([Clamp], clamp.Units[0].Changes.Select(change => change.Id));
        Assert.DoesNotContain(clamp.Doubts, doubt => doubt.Kind == AffectedDoubtKinds.Match);
    }

    /// <summary>
    /// A name that is another program's is no reference: an entry's argument that is spelled as a program or a file beside
    /// where it starts chooses nothing, and a program is found by its path alone.
    /// </summary>
    [Fact]
    public async Task ANameAlike_ChoosesNothing()
    {
        var listing = await ListedAsync([("test_clamp", [Program("test_links"), "test_clamp", "test_clamp.exe", "clamp"])], CalcPrograms);

        Assert.Empty(Chosen(listing, (Clamp, "src/calc.c")).Names);
    }

    /// <summary>
    /// A file of the tree an entry's command names by its path, as an interpreter is given its script, is what it runs, from
    /// where the entry starts; a change the script's own code does not come to chooses nothing.
    /// </summary>
    [Fact]
    public async Task AScriptAnEntryNamesByItsPath_IsWhatItRuns()
    {
        (string, string)[] files =
        [
            ("tools/rate.py", "def rate():\n    return 3\n\n\ndef unused():\n    return rate()\n"),
            ("tests/run.py", "from tools.rate import rate\n\nraise SystemExit(0 if rate() == 3 else 1)\n"),
            ("tests/idle.py", "def helper():\n    return 1\n"),
        ];

        foreach (var (path, text) in files)
        {
            _temp.WriteFile(path, text);
        }

        var listing = await ListedAsync([("rates", ["/usr/bin/python3", "tests/run.py"]), ("idles", ["/usr/bin/python3", Path.Combine(_temp.Path, "tests", "idle.py")])], []);
        var answer = AffectedTests.Of(Changed(files, ("tools/rate.py", "python:tools.rate.rate")), programs: true);
        var reached = _strategy.Reached(listing, answer);

        var unit = Assert.Single(reached.Units);
        Assert.Equal("rates", unit.Unit.Name);
        Assert.Equal("ctest's 'rates' runs tests/run.py", $"{unit.Path[^1].Name} {unit.Path[^1].Said}");
        Assert.Empty(reached.Said);
    }

    /// <summary>
    /// A program whose beginning no file of the tree holds - the main a build generates, as <c>create_test_sourcelist</c>'s -
    /// runs a function of its own files that nothing read calls; one whose <c>main</c> is in the tree runs only what that
    /// does, so a function two programs are compiled with chooses the one that calls it.
    /// </summary>
    [Fact]
    public async Task AFunctionNothingCalls_IsRunByAProgramTheBuildBegins_AndNeverByOneThatBeginsInTheTree()
    {
        (string, string)[] files =
        [
            ("src/shared.c", "int limit(void) { return 3; }\n"),
            ("tests/util.c", "int limit(void);\nint near(void) { return limit(); }\nint spare(void) { return limit(); }\n"),
            ("tests/one.c", "int near(void);\nint main(void) { return near(); }\n"),
            ("tests/two.c", "int main(void) { return 0; }\n"),
            ("tests/part.c", "int limit(void);\nint part(int argc, char **argv) { return limit(); }\n"),
        ];
        var listing = await ListedAsync(
            [("one", [Program("one")]), ("two", [Program("two")]), ("part", [Program("driver"), "part"])],
            [Made("one", "tests/one.c", "tests/util.c"), Made("two", "tests/two.c", "tests/util.c"), Made("driver", "build/driver.c", "tests/part.c")]);
        var answer = AffectedTests.Of(Changed(files, ("src/shared.c", "c:limit")), programs: true);

        Assert.Equal(["one", "part"], _strategy.Reached(listing, answer).Units.Select(unit => unit.Unit.Name).Order(StringComparer.Ordinal));
        Assert.Equal([("tests/one.c", true), ("tests/part.c", false), ("tests/util.c", false)], answer.Files.Select(file => (file.Path, file.Begins)).Order());
    }

    /// <summary>
    /// A test the graph knows is held by an entry that starts its program bare, which no strategy lists: the program is made
    /// of the test's file. Beside it, entries whose strategy lists the program hold the test by their own filter, and one
    /// that is not known hides nothing of them.
    /// </summary>
    [Fact]
    public async Task ATestTheGraphKnows_IsHeldByABareEntryOfItsProgram_AndAnUnknownEntryHidesNothing()
    {
        var listing = await ListedAsync(
            [
                ("bare", [Program("units")]),
                ("Cart.Adds", [Program("units"), "--gtest_filter=Cart.Adds"]),
                ("Cart.Empties", [Program("units"), "--gtest_filter=Cart.Empties"]),
                ("unknown", ["/usr/bin/true"]),
            ],
            [Made("units", "tests/units.cpp")]);
        var adds = new AffectedTest("cpp:tests/units.cpp:Cart.Adds", "Cart.Adds", "tests/units.cpp", 1, 2, ["googletest"]) { Groups = ["Cart"], Name = "Adds" };

        Assert.Equal(["bare", "Cart.Adds"], _strategy.Holding(listing, adds).Select(unit => unit.Name));
        Assert.Empty(_strategy.Holding(listing, adds with { Path = "tests/other.cpp", Qualified = "Cart.Sells", Name = "Sells" }));
    }

    // ---- A main that is none of a program's own files ----

    /// <summary>
    /// A program with no <c>main</c> of its own begins in the first library it links that holds one, as a small runner of
    /// one's own is shared: what changed reaches it by that, and the entry that starts it runs - never a program that links
    /// the library and begins by its own <c>main</c>, nor one that only links what changed.
    /// </summary>
    [Fact]
    public async Task AMainInALinkedLibrary_BeginsEachProgramThatLinksItAndHasNoneOfItsOwn()
    {
        (string, string)[] files =
        [
            ("src/calc.c", "int clamp(int value) { return value > 9 ? 9 : value; }\nint divide(int a, int b) { return a / b; }\n"),
            ("tests/support/main.c", "int run_suite(void);\nint main(void) { return run_suite(); }\n"),
            ("tests/suite.c", "int clamp(int value);\nint run_suite(void) { return clamp(12) == 9 ? 0 : 1; }\n"),
            ("tests/own.c", "int divide(int a, int b);\nint main(void) { return divide(4, 2) == 2 ? 0 : 1; }\n"),
        ];
        var calc = Library("calc", "src/calc.c");
        var runner = Library("testmain", "tests/support/main.c");
        var listing = await ListedAsync(
            [("suite", [Program("suite")]), ("own", [Program("own")])],
            new CMakePrograms([Made("suite", "tests/suite.c") with { Links = [calc, runner] }, Made("own", "tests/own.c") with { Links = [calc, runner] }], null) { Libraries = [calc, runner] });

        var suite = Assert.Single(Reached(listing, files, ("src/calc.c", "c:clamp")).Units);

        Assert.Equal("suite", suite.Unit.Name);
        Assert.Equal(
            [
                "clamp changed", "run_suite calls clamp", "main calls run_suite", "tests/support/main.c is a source of 'testmain'",
                "'testmain' is linked by 'suite'", "'suite' makes suite.exe", "ctest's 'suite' runs suite.exe",
            ],
            suite.Path.Select(step => $"{step.Name} {step.Said}"));
        Assert.Equal(["own"], Reached(listing, files, ("src/calc.c", "c:divide")).Units.Select(unit => unit.Unit.Name));
        Assert.Equal(["suite"], Reached(listing, files, ("tests/support/main.c", "c:tests/support/main.c:main")).Units.Select(unit => unit.Unit.Name));
        Assert.Empty(Reached(listing, files, ("src/calc.c", "c:clamp")).Said);
    }

    /// <summary>
    /// A program runs what changed by a way through its own files and those of the libraries it links alone: of two programs
    /// that each give the library's <c>main</c> a function of one name, each runs what its own does, said by its own way.
    /// </summary>
    [Fact]
    public async Task AFunctionOfOneNameInTwoPrograms_LeadsToEachProgramByItsOwnAlone()
    {
        var runner = Library("testmain", "tests/support/main.c");
        var listing = await ListedAsync(
            [("one", [Program("one")]), ("two", [Program("two")])],
            new CMakePrograms([Made("one", "tests/one.c") with { Links = [runner] }, Made("two", "tests/two.c") with { Links = [runner] }], null) { Libraries = [runner] });
        var clamp = new DssHarness.Core.Testing.Affected.AffectedChange("src/calc.h") { Id = "clamp" };
        var divide = new DssHarness.Core.Testing.Affected.AffectedChange("src/calc.h") { Id = "divide" };
        static AffectedLink From(int place, params AffectedStep[] said) => new(place, null, said);
        static AffectedLink Began(int change, string name) => new(null, change, [new AffectedStep(name, name, "changed")]);
        static AffectedStep Step(string id, string name, string said) => new(id, name, said);
        var main = Step("main", "main", $"calls {GraphAffectedLink.Before}");

        AffectedAnswer Answer(params AffectedLink[] first) => AffectedAnswer.None with
        {
            ProgramsAsked = true,
            Changes = [clamp, divide],
            Programs = ["tests/support/main.c"],
            Files = [new AffectedFile("tests/support/main.c", true, [clamp, divide], [Step("clamp", "clamp", "changed")]) { Ends = [new AffectedEnd(0, true)] }],

            // The two functions lead on by one place of no file, as a call that names either does.
            Places =
            [
                new AffectedPlace(["tests/support/main.c"], [From(1, main)]),
                new AffectedPlace([], [From(2), From(3)]),
                new AffectedPlace(["tests/one.c"], [.. first.Take(1)]),
                new AffectedPlace(["tests/two.c"], [.. first.Skip(1)]),
            ],
        };

        var answer = Answer(
            Began(0, "clamp") with { Said = [Step("clamp", "clamp", "changed"), Step("run", "run in tests/one.c", "calls clamp")] },
            Began(1, "divide") with { Said = [Step("divide", "divide", "changed"), Step("run", "run in tests/two.c", "calls divide")] });

        Assert.Null(answer.Problem());

        var units = _strategy.Reached(listing, answer).Units;

        Assert.Equal([("one", "clamp"), ("two", "divide")], units.Select(unit => (unit.Unit.Name, Assert.Single(unit.Changes).Id!)));
        Assert.Equal(["clamp changed", "run in tests/one.c calls clamp", "main calls run in tests/one.c"], units[0].Path.Take(3).Select(step => $"{step.Name} {step.Said}"));
        Assert.Equal(["divide changed", "run in tests/two.c calls divide", "main calls run in tests/two.c"], units[1].Path.Take(3).Select(step => $"{step.Name} {step.Said}"));
    }

    /// <summary>As the graph tells it: a change that one program's function of a shared name comes to runs that program, and not the other that links the same <c>main</c>.</summary>
    [Fact]
    public async Task TwoProgramsThatEachGiveTheLibrarysMainItsFunction_AreToldApartByTheGraphsOwnWays()
    {
        (string, string)[] files =
        [
            ("src/calc.c", "int clamp(int value) { return value > 9 ? 9 : value; }\nint divide(int a, int b) { return a / b; }\n"),
            ("tests/support/main.c", "int run_suite(void);\nint main(void) { return run_suite(); }\n"),
            ("tests/one.c", "int clamp(int value);\nint run_suite(void) { return clamp(12) == 9 ? 0 : 1; }\n"),
            ("tests/two.c", "int divide(int a, int b);\nint run_suite(void) { return divide(4, 2) == 2 ? 0 : 1; }\n"),
        ];
        var calc = Library("calc", "src/calc.c");
        var runner = Library("testmain", "tests/support/main.c");
        var listing = await ListedAsync(
            [("one", [Program("one")]), ("two", [Program("two")])],
            new CMakePrograms([Made("one", "tests/one.c") with { Links = [calc, runner] }, Made("two", "tests/two.c") with { Links = [calc, runner] }], null) { Libraries = [calc, runner] });

        Assert.Equal(["one"], Reached(listing, files, ("src/calc.c", "c:clamp")).Units.Select(unit => unit.Unit.Name));
        Assert.Equal(["two"], Reached(listing, files, ("src/calc.c", "c:divide")).Units.Select(unit => unit.Unit.Name));
        Assert.Equal(["one", "two"], Reached(listing, files, ("tests/support/main.c", "c:tests/support/main.c:main")).Units.Select(unit => unit.Unit.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A program that takes a function from elsewhere, though the tree defines it, runs no change of the tree's: a library calls
    /// what one program links the tree's own of and another takes from its system, and no name has two definitions to say so.
    /// </summary>
    [Fact]
    public async Task AFunctionAProgramTakesFromElsewhere_LeadsToNoneThatIsNotMadeOfTheTreesOwn()
    {
        (string, string)[] files =
        [
            ("compat/cut.c", "int cut(int value) { return value > 9 ? 9 : value; }\n"),
            ("src/copy.c", "int cut(int value);\nint copy(int value) { return cut(value); }\n"),
            ("tests/one.c", "int copy(int value);\nint main(void) { return copy(3) == 3 ? 0 : 1; }\n"),
            ("tests/two.c", "int copy(int value);\nint main(void) { return copy(3) == 3 ? 0 : 1; }\n"),
        ];
        var compat = Library("compat", "compat/cut.c");
        var copy = Library("copy", "src/copy.c");
        var listing = await ListedAsync(
            [("one", [Program("one")]), ("two", [Program("two")])],
            new CMakePrograms([Made("one", "tests/one.c") with { Links = [copy, compat] }, Made("two", "tests/two.c") with { Links = [copy] }], null) { Libraries = [compat, copy] });

        var one = Assert.Single(Reached(listing, files, ("compat/cut.c", "c:cut")).Units);

        Assert.Equal("one", one.Unit.Name);
        Assert.Equal(["cut changed", "copy calls cut", "main calls copy"], one.Path.Take(3).Select(step => $"{step.Name} {step.Said}"));
        Assert.Equal(["one", "two"], Reached(listing, files, ("src/copy.c", "c:copy")).Units.Select(unit => unit.Unit.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A program that defines a function of its own takes that one, and never a linked library's of the name; one that defines none takes
    /// the first library's of its link that holds one. So a change of either chooses the program whose linker takes it. Where the call is
    /// in a static library the link names after that one, the linker may take the caller's own, as one that reads archives in order
    /// does: that chooses none and is said.
    /// </summary>
    [Fact]
    public async Task AFunctionAProgramAndItsLibrariesDefine_IsTheOneItsLinkerTakes()
    {
        (string, string)[] files =
        [
            ("src/api.c", "int log_write(int value);\nint api(int value) { return log_write(value); }\n"),
            ("src/log.c", "int log_write(int value) { return value; }\n"),
            ("other/log.c", "int log_write(int value) { return value + 1; }\n"),
            ("tests/t.c", "int api(int value);\nint main(void) { return api(0); }\n"),
            ("tests/stub_log.c", "int log_write(int value) { return 0; }\n"),
        ];
        var core = Library("core", "src/api.c", "src/log.c");
        var other = Library("other", "other/log.c");
        var listing = await ListedAsync(
            [("stubbed", [Program("stubbed")]), ("core", [Program("core")]), ("other", [Program("other")])],
            new CMakePrograms(
                [
                    Made("stubbed", "tests/t.c", "tests/stub_log.c") with { Links = [core, other] },
                    Made("core", "tests/t.c") with { Links = [core, other] },
                    Made("other", "tests/t.c") with { Links = [other, core] },
                ],
                null)
            {
                Libraries = [core, other],
            });

        const string Untold = "whether 'other.exe' runs what changed is not told, so none is chosen for it: 'src/api.c', of a library, calls a function that more than one file of what it is made of defines, and which of those runs is the linker's or the system's loader's to say";

        foreach (var (path, chosen, said) in new (string, string[], string[])[] { ("src/log.c", ["core"], [Untold]), ("other/log.c", [], [Untold]), ("tests/stub_log.c", ["stubbed"], []) })
        {
            var reached = Reached(listing, files, (path, "c:log_write"));

            Assert.Equal(chosen, reached.Units.Select(unit => unit.Unit.Name));
            Assert.Equal(said, reached.Said.Select(doubt => doubt.Why));
        }

        Assert.Equal(["core", "other", "stubbed"], Reached(listing, files, ("src/api.c", "c:api")).Units.Select(unit => unit.Unit.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>In C++ a program holds each overload of a name, so a program with one of its own still runs its library's of other parameters.</summary>
    [Fact]
    public async Task AnOverloadOfAFunctionAProgramDefines_IsItsLibrarysStill()
    {
        (string, string)[] files =
        [
            ("src/log.cpp", "int log_write(double value, int level) { return value > level ? 1 : 0; }\n"),
            ("tests/own.cpp", "int log_write(int value) { return value; }\n"),
            ("tests/t.cpp", "int log_write(int value);\nint log_write(double value, int level);\nint main() { return log_write(1.5, 1) + log_write(0); }\n"),
        ];
        var core = Library("core", "src/log.cpp");
        var listing = await ListedAsync([("t", [Program("t")])], new CMakePrograms([Made("t", "tests/t.cpp", "tests/own.cpp") with { Links = [core] }], null) { Libraries = [core] });

        Assert.Equal(["t"], Reached(listing, files, ("src/log.cpp", "cpp:log_write(double,int)")).Units.Select(unit => unit.Unit.Name));
    }

    /// <summary>
    /// A shared library that calls a function its binary holds - by its own file, by one of a static library its link names, or by
    /// another shared one's behind it - runs that one or the program's, as its system's loader binds it: a program that takes another
    /// definition is chosen by a change of neither, and that is said by name.
    /// </summary>
    [Theory]
    [InlineData("itself")]
    [InlineData("static")]
    [InlineData("shared")]
    public async Task AFunctionASharedLibraryHoldsAndCalls_IsSaidOfAProgramThatTakesAnother(string held)
    {
        (string, string)[] files =
        [
            ("src/api.c", "int log_write(int value);\nint api(int value) { return log_write(value); }\n"),
            ("src/log.c", "int log_write(int value) { return value; }\n"),
            ("tests/t.c", "int api(int value);\nint main(void) { return api(0); }\n"),
            ("tests/stub_log.c", "int log_write(int value) { return 0; }\n"),
        ];
        var core = Library("core", "src/log.c") with { Kind = held == "shared" ? CMakeLibraryKind.Shared : CMakeLibraryKind.Static };
        var api = (held == "itself" ? Library("api", "src/api.c", "src/log.c") : Library("api", "src/api.c") with { Links = [core] }) with { Kind = CMakeLibraryKind.Shared };
        var listing = await ListedAsync(
            [("t", [Program("t")]), ("plain", [Program("plain")])],
            new CMakePrograms([Made("t", "tests/t.c", "tests/stub_log.c") with { Links = [api] }, Made("plain", "tests/t.c") with { Links = [api] }], null) { Libraries = held == "itself" ? [api] : [api, core] });

        foreach (var (path, chosen) in new (string, string[])[] { ("src/log.c", ["plain"]), ("tests/stub_log.c", []) })
        {
            var reached = Reached(listing, files, (path, "c:log_write"));

            Assert.Equal(chosen, reached.Units.Select(unit => unit.Unit.Name));
            Assert.Equal(
                "whether 't.exe' runs what changed is not told, so none is chosen for it: 'src/api.c', of a library, calls a function that more than one file of what it is made of defines, and which of those runs is the linker's or the system's loader's to say",
                Assert.Single(reached.Said).Why);
        }
    }

    /// <summary>A shared library no program links, which one may open as it runs, is said by name where what changed ends in what it holds, a static library's file among it.</summary>
    [Fact]
    public async Task ASharedLibraryNoProgramLinks_IsSaid()
    {
        (string, string)[] files = [("src/plug.c", "int plug_run(void) { return 1; }\n"), ("src/part.c", "int part_run(void) { return 1; }\n"), ("tests/t.c", "int main(void) { return 0; }\n")];
        var part = Library("part", "src/part.c");
        var plug = Library("plug", "src/plug.c") with { Kind = CMakeLibraryKind.Shared, Links = [part] };
        var listing = await ListedAsync([("t", [Program("t")])], new CMakePrograms([Made("t", "tests/t.c")], null) { Libraries = [plug, part] });

        foreach (var (path, id) in new[] { ("src/plug.c", "c:plug_run"), ("src/part.c", "c:part_run") })
        {
            var reached = Reached(listing, files, (path, id));

            Assert.Empty(reached.Units);
            Assert.Equal("which program opens the library 'plug', which no program of the build links and in which what changed ends, no build says, so none is chosen for it", Assert.Single(reached.Said).Why);
        }
    }

    // ---- What a library runs as it loads ----

    /// <summary>
    /// What a shared library runs as it loads, each program that links it runs - by its link or by another shared library's - whatever
    /// begins the program; of a static one a program holds only the objects it refers to, so that is said by name, and so is a
    /// module library, which no program links.
    /// </summary>
    [Fact]
    public async Task WhatASharedLibraryRunsAsItLoads_IsRunByEachProgramThatLinksIt_AndIsSaidOfAnyOther()
    {
        (string, string)[] files =
        [
            ("src/calc.c", "int clamp(int value) { return value > 9 ? 9 : value; }\n"),
            ("src/hooks.c", "int clamp(int value);\n__attribute__((constructor)) static void start(void) { clamp(3); }\n"),
            ("src/front.c", "int front(void) { return 0; }\n"),
            ("tests/t.c", "int main(void) { return 0; }\n"),
            ("tests/u.c", "int front(void);\nint main(void) { return front(); }\n"),
            ("tests/v.c", "int main(void) { return 0; }\n"),
        ];

        foreach (var kind in Enum.GetValues<CMakeLibraryKind>())
        {
            var hooks = Library("hooks", "src/hooks.c", "src/calc.c") with { Kind = kind };
            var front = Library("front", "src/front.c") with { Kind = CMakeLibraryKind.Shared, Links = kind == CMakeLibraryKind.Module ? [] : [hooks] };
            var listing = await ListedAsync(
                [("t", [Program("t")]), ("u", [Program("u")]), ("v", [Program("v")])],
                new CMakePrograms([Made("t", "tests/t.c") with { Links = kind == CMakeLibraryKind.Module ? [] : [hooks] }, Made("u", "tests/u.c") with { Links = [front] }, Made("v", "tests/v.c")], null) { Libraries = [hooks, front] });
            var reached = Reached(listing, files, ("src/calc.c", "c:clamp"));

            if (kind == CMakeLibraryKind.Shared)
            {
                Assert.Equal(["t", "u"], reached.Units.Select(unit => unit.Unit.Name).Order(StringComparer.Ordinal));
                Assert.Equal(
                    ["clamp changed", "start calls clamp", "src/hooks.c is a source of 'hooks'", "'hooks' is linked by 'front'", "'front' is linked by 'u'", "'u' makes u.exe", "ctest's 'u' runs u.exe"],
                    reached.Units.Single(unit => unit.Unit.Name == "u").Path.Select(step => $"{step.Name} {step.Said}"));
                Assert.Empty(reached.Said);
            }
            else
            {
                Assert.Empty(reached.Units);
                Assert.Equal(
                    kind == CMakeLibraryKind.Static
                        ? "the static library 'hooks' runs what changed as an object of it is loaded, and a program holds only those it refers to, which no build says, so none is chosen for it"
                        : "which program opens the library 'hooks', which no program of the build links and in which what changed ends, no build says, so none is chosen for it",
                    Assert.Single(reached.Said).Why);
            }
        }
    }

    /// <summary>A library a program depends on and that no word of its link names is said by name, where what changed is in it; where it is not, nothing is.</summary>
    [Fact]
    public async Task ALibraryAProgramDependsOn_ThatItsLinkDoesNotName_IsSaid()
    {
        (string, string)[] files =
        [
            ("src/calc.c", "int clamp(int value) { return value > 9 ? 9 : value; }\n"),
            ("tests/t.c", "int clamp(int value);\nint main(void) { return clamp(3); }\n"),
            ("tests/v.c", "int main(void) { return 0; }\n"),
        ];
        var calc = Library("calc", "src/calc.c") with { Kind = CMakeLibraryKind.Shared };
        var listing = await ListedAsync(
            [("t", [Program("t")]), ("v", [Program("v")])],
            new CMakePrograms([Made("t", "tests/t.c") with { Unnamed = [calc] }, Made("v", "tests/v.c")], null) { Libraries = [calc] });
        var reached = Reached(listing, files, ("src/calc.c", "c:clamp"));

        Assert.Empty(reached.Units);
        Assert.Equal(
            "whether 't' links the library 'calc', which holds what changed, is not told, so none is chosen for it: CMake says it depends on it, and names no file of it in its link",
            Assert.Single(reached.Said).Why);
        Assert.Empty(Reached(listing, files, ("tests/v.c", "c:tests/v.c:main")).Said);
    }

    // ---- A file no target is compiled from ----

    /// <summary>
    /// A file no target is compiled from is of the programs whose compiles read it: another system's source is of none, so a change of
    /// its function chooses no program that calls the one that is built; and of two headers that each define an inline function of
    /// one name, each is of the program that includes it - by a file of the build's own that joins its sources, or by a precompiled
    /// header, too.
    /// </summary>
    [Fact]
    public async Task AFileNoTargetIsCompiledFrom_IsOfTheProgramsWhoseCompilesReadIt()
    {
        (string, string)[] files =
        [
            ("src/port_win.c", "int port_open(void) { return 1; }\n"),
            ("src/port_posix.c", "int port_open(void) { return 2; }\n"),
            ("tests/t.c", "int port_open(void);\nint main(void) { return port_open(); }\n"),
            ("a/helper.hpp", "inline int check() { return 1; }\n"),
            ("b/helper.hpp", "inline int check() { return 2; }\n"),
            ("tests/a.cpp", "#include \"../a/helper.hpp\"\nint main() { return check(); }\n"),
            ("tests/b.cpp", "#include \"../b/helper.hpp\"\nint main() { return check(); }\n"),
        ];
        string At(string path) => _temp.Combine(path.Split('/'));
        var made = _temp.Combine("build", "pch.gch");
        var programs = new CMakePrograms(
            [Made("t", "tests/t.c", "src/port_posix.c"), Made("a", "tests/a.cpp", "build/unity_0.cpp"), Made("b", "tests/b.cpp", "build/pch.cxx")],
            null);
        IReadOnlyList<CompiledSource> compiled =
        [
            new(At("tests/t.c"), []),
            new(At("src/port_posix.c"), []),
            new(At("build/unity_0.cpp"), [At("tests/a.cpp"), At("a/helper.hpp")]),
            new(At("build/pch.cxx"), [At("b/helper.hpp")]) { Made = made },
            new(At("tests/b.cpp"), []) { Through = [made] },
        ];

        foreach (var (path, id, chosen) in new[] { ("src/port_win.c", "c:port_open", ""), ("src/port_posix.c", "c:port_open", "t"), ("a/helper.hpp", "cpp:check()", "a"), ("b/helper.hpp", "cpp:check()", "b") })
        {
            var answer = AffectedTests.Of(Changed(files, (path, id)), programs: true);
            var reached = _strategy.Reached(await ListedAsync([("t", [Program("t")]), ("a", [Program("a")]), ("b", [Program("b")])], programs, reached: answer, compiled: compiled), answer);

            Assert.Equal(chosen, string.Join(' ', reached.Units.Select(unit => unit.Unit.Name)));
            Assert.Empty(reached.Said);
        }
    }

    /// <summary>
    /// A compile that does not say what it read leaves that untold of its own target alone: a file no target is compiled from, and
    /// that no compile says it read, may be that target's, and is of no other - so beside a target that is not built,
    /// another system's source still chooses none.
    /// </summary>
    [Fact]
    public async Task ACompileThatDoesNotSayWhatItRead_LeavesThatUntoldOfItsOwnTargetAlone()
    {
        (string, string)[] files =
        [
            ("src/port_win.c", "int port_open(void) { return 1; }\n"),
            ("src/port_posix.c", "int port_open(void) { return 2; }\n"),
            ("src/lib.c", "int nothing(void) { return 0; }\n"),
            ("tests/t.c", "int port_open(void);\nint main(void) { return port_open(); }\n"),
            ("tests/u.c", "int port_open(void);\nint main(void) { return port_open(); }\n"),
        ];
        string At(string path) => _temp.Combine(path.Split('/'));
        var unbuilt = Library("unbuilt", "src/lib.c");
        var programs = new CMakePrograms([Made("t", "tests/t.c", "src/port_posix.c"), Made("u", "tests/u.c")], null) { Libraries = [unbuilt] };
        var answer = AffectedTests.Of(Changed(files, ("src/port_win.c", "c:port_open")), programs: true);

        foreach (var (untold, chosen) in new[] { ("src/lib.c", ""), ("tests/u.c", "u") })
        {
            IReadOnlyList<CompiledSource> compiled = [.. new[] { "tests/t.c", "src/port_posix.c", "tests/u.c", "src/lib.c" }.Select(path => new CompiledSource(At(path), []) { Told = path != untold })];
            var reached = _strategy.Reached(await ListedAsync([("t", [Program("t")]), ("u", [Program("u")])], programs, reached: answer, compiled: compiled), answer);

            Assert.Equal(chosen, string.Join(' ', reached.Units.Select(unit => unit.Unit.Name)));
        }
    }

    /// <summary>
    /// A precompiled header is told by the build line of what is made with it, where the compile's record names none, as cl's: by ninja's,
    /// whose line makes the header beside its object, and by a makefile's rules, which say the header is made from it. Where the
    /// command uses one and neither says which, the compile does not say what it read; one that makes a header, or uses none, does.
    /// </summary>
    [Fact]
    public void APrecompiledHeader_IsToldByTheBuildLineOfWhatIsMadeWithIt()
    {
        const string Use = "cl /Yupch.hxx /Fppch.pch /c b.cpp";
        CompileRead Compile(string name, string command) => new($"{name}.obj", $"{name}.cpp", [], command, "build", AsCl: true);
        IReadOnlyList<CompileRead> compiles = [Compile("pch", "cl /Ycpch.hxx /Fppch.pch"), Compile("b", Use), Compile("c", "cl /c c.cpp")];

        var ninja = CompiledSource.Of([compiles[0] with { Makes = ["pch.obj", "pch.pch"] }, compiles[1] with { From = ["b.cpp", "pch.pch"] }, compiles[2]], [], StringComparer.Ordinal);
        var make = CompiledSource.Of(compiles, [new BuildStep(["pch.pch"], ["pch.obj"], false), new BuildStep(["b.obj"], ["b.cpp", "pch.pch"], false)], StringComparer.Ordinal);
        var neither = CompiledSource.Of(compiles, [], StringComparer.Ordinal);

        Assert.All([ninja, make], told => Assert.Equal([("", true), ("pch.obj", true), ("", true)], told.Select(compile => (string.Join(' ', compile.Through), compile.Told))));
        Assert.Equal([true, false, true], [ninja[0].Told, neither[1].Told, neither[2].Told]);
    }

    // ---- One walk ----

    /// <summary>
    /// One walk answers each program as a walk of its own would, that goes through no place but its own files' and those of
    /// what it links, and past several definitions only by the one its linker takes: the changes it runs, and a way that is one - over
    /// small trees made at random, whose calls go round, cross between libraries, some of them behind others, and lead into programs and
    /// out again, and whose shared libraries run some of it as they load.
    /// </summary>
    [Fact]
    public void OneWalk_AnswersEachProgram_AsAWalkOfItsOwnWould()
    {
        var (run, apart, taken) = (0, 0, 0);

        for (var seed = 0; seed < 6000; seed++)
        {
            var random = new Random(seed);
            var part = new StartedReads(["part.c"], ["any.h"]);

            IReadOnlyList<string> ReadBy() => random.Next(4) == 0 ? ["any.h"] : [];
            IReadOnlyList<StartedReads> ThroughBy() => random.Next(4) == 0 ? [part] : [];

            // Static libraries, one of them the main's, and two shared, one of which the other may link, with a static one of its own.
            var l0 = new StartedLibrary("l0", ["l0.c"]);
            var l2 = new StartedLibrary("l2", ["l2.c"]) { Through = ThroughBy() };
            var l3 = new StartedLibrary("l3", random.Next(3) == 0 ? ["l3.c", "l0.c"] : ["l3.c"]) { Kind = CMakeLibraryKind.Shared, Links = random.Next(3) == 0 ? [l2] : [], Untold = random.Next(6) == 0 };
            var l1 = new StartedLibrary("l1", ["l1.c"]) { Kind = CMakeLibraryKind.Shared, Links = [.. new[] { l3, l0 }.Where(_ => random.Next(2) == 0)], Read = ReadBy() };
            IReadOnlyList<StartedLibrary> libraries = [l0, l1, l2, l3, new StartedLibrary("main", ["main.c"])];
            var made = Enumerable.Range(0, random.Next(1, 5))
                .Select(at => new StartedProgram($"p{at}", $"p{at}", $"p{at}", random.Next(3) == 0 ? [$"p{at}.c", "util.c"] : [$"p{at}.c"])
                {
                    Links = [.. libraries.Where(_ => random.Next(3) > 0).OrderBy(_ => random.Next())],
                    Read = ReadBy(),
                    Through = ThroughBy(),
                    Untold = random.Next(6) == 0,
                })
                .ToList();
            string[] files = [.. made.Select(program => $"{program.Name}.c"), "util.c", "any.h", "part.c", "l0.c", "l1.c", "l2.c", "l3.c", "main.c"];
            IReadOnlyList<DssHarness.Core.Testing.Affected.AffectedChange> changes = [.. Enumerable.Range(0, random.Next(1, 4)).Select(at => new DssHarness.Core.Testing.Affected.AffectedChange($"c{at}"))];
            var count = random.Next(2, 14);
            var places = Enumerable.Range(0, count).Select(at => new AffectedPlace(
                random.Next(5) == 0 ? [] : [files[random.Next(files.Length)]],
                [
                    .. Enumerable.Range(0, count).Where(_ => random.Next(count) < 2).Select(from => new AffectedLink(from, null, [new AffectedStep($"p{at}", $"p{at}", "is called")])),
                    .. Enumerable.Range(0, changes.Count).Where(_ => random.Next(count) == 0).Select(change => new AffectedLink(null, change, [new AffectedStep($"c{change}", $"c{change}", "changed"), new AffectedStep($"p{at}", $"p{at}", "is called")])),
                ])).ToList();

            // Some of the places of no one file name what several files define, those a change does not come to among them.
            for (var at = 0; at < count; at++)
            {
                if (places[at].Files.Count == 0 && random.Next(3) > 0)
                {
                    places[at] = places[at] with { Defined = [.. places[at].From.Select(link => link.Place).OfType<int>().SelectMany(from => places[from].Files).Concat(files.Where(_ => random.Next(4) == 0)).Distinct()] };
                }
            }

            var answer = AffectedAnswer.None with
            {
                ProgramsAsked = true,
                Changes = changes,
                Places = places,
                Programs = [.. made.Where(_ => random.Next(2) == 0).Select(program => $"{program.Name}.c"), "main.c"],
                Files =
                [
                    .. places.Select((place, at) => (place, at)).Where(one => one.place.Files.Count > 0).GroupBy(one => one.place.Files[0])
                        .Select(file => new AffectedFile(file.Key, true, changes, [new AffectedStep("c0", "c0", "changed")])
                        {
                            Ends = [.. file.Select(one => random.Next(4) switch { 0 => new AffectedEnd(one.at, false), 1 => new AffectedEnd(one.at, true) { Loads = true }, _ => new AffectedEnd(one.at, true) })],
                        }),
                ],
            };

            Assert.Null(answer.Problem());

            var ways = new ProgramWays(new StartedPrograms(new Dictionary<string, IReadOnlyList<StartedProgram>>(), made, new Dictionary<string, string>(), StringComparer.Ordinal) { Libraries = libraries }, answer);

            foreach (var program in made)
            {
                // The walk of its own: back from where it begins, through what stands in its files alone. Its libraries are those its link
                // names, in its order, then those behind them; those it loads are the shared ones of them.
                var links = Reach(program.Links);
                var loads = links.Where(library => library.Kind == CMakeLibraryKind.Shared).ToList();
                var begins = program.Sources.Any(answer.Programs.Contains);
                var main = !begins && links.Exists(library => library.Target == "main");

                static List<StartedLibrary> Reach(IReadOnlyList<StartedLibrary> from) => [.. Walk.Visit(from, one => (object)one, one => one.Links, WalkOrder.Breadth, ReferenceEqualityComparer.Instance)];
                static bool Parts(string file, IReadOnlyList<StartedReads> through) => through.Any(one => one.Included.Concat(one.Read).Contains(file));
                static bool Of(string file, StartedLibrary library) => library.Sources.Contains(file) || library.Read.Contains(file) || Parts(file, library.Through);
                static bool OwnOf(string file, StartedProgram one) => one.Sources.Contains(file) || one.Read.Contains(file) || Parts(file, one.Through);
                bool Own(string file) => OwnOf(file, program);
                bool Any(string file) => !made.Exists(other => OwnOf(file, other)) && !libraries.Any(library => Of(file, library)) && (program.Untold || links.Exists(library => library.Untold));
                bool Stands(int at) => places[at].Files.Count == 0 || Own(places[at].Files[0]) || Any(places[at].Files[0]) || links.Exists(library => Of(places[at].Files[0], library));

                bool Takes(int at, AffectedLink link)
                {
                    var from = link.Place!.Value;

                    if (places[at].Defined is { Count: > 1 } defined && places[from].Files is [var file])
                    {
                        return defined.Any(Own) ? Own(file)
                            : links.Find(library => defined.Any(one => Of(one, library))) is { } first ? Of(file, first)
                            : Any(file);
                    }

                    // A call in a library of what several files define: told where whatever reads the link comes to one of them.
                    return places[from].Defined is not { Count: > 1 } called || places[at].Files is not [var caller] || Own(caller) || !Unsure(caller, file => called.Any(one => Of(one, file)), called.Any(Own));
                }

                bool Unsure(string caller, Func<StartedLibrary, bool> defines, bool own)
                {
                    var picked = own ? null : links.Find(library => defines(library));
                    var direct = program.Links.ToList();

                    if (picked is not null && links.Count(defines) > 1 && direct.IndexOf(picked) is >= 0 and var first
                        && direct.FindLastIndex(library => library.Kind == CMakeLibraryKind.Static && Of(caller, library)) > first)
                    {
                        return true;
                    }

                    foreach (var library in loads)
                    {
                        var (reach, linked) = (Reach([library]), library.Links.ToList());
                        var call = Of(caller, library) ? -1 : linked.FindLastIndex(one => one.Kind == CMakeLibraryKind.Static && Of(caller, one));

                        if ((call >= 0 || Of(caller, library)) && reach.Find(one => defines(one)) is { } nearest
                            && (own || !ReferenceEquals(nearest, picked) || (reach.Count(defines) > 1 && linked.IndexOf(nearest) is >= 0 and var at && call > at)))
                        {
                            return true;
                        }
                    }

                    return false;
                }

                var ends = answer.Files.SelectMany(file => file.Ends.Where(end =>
                        (program.Sources.Contains(file.Path) && (end.Begins || (!begins && !main)))
                        || ((program.Read.Contains(file.Path) || Parts(file.Path, program.Through)) && end.Begins)
                        || (main && file.Path == "main.c" && end.Begins)
                        || (end.Loads && loads.Exists(library => Of(file.Path, library)))))
                    .Select(end => end.At).ToHashSet();
                var met = new HashSet<int>(ends);
                var open = new Queue<int>(ends);
                var runs = new SortedSet<int>();

                while (open.TryDequeue(out var at))
                {
                    runs.UnionWith(places[at].From.Select(link => link.Change).OfType<int>());

                    foreach (var link in places[at].From.Where(link => link.Place is { } from && Stands(from)))
                    {
                        if (!Takes(at, link))
                        {
                            taken++;
                        }
                        else if (met.Add(link.Place!.Value))
                        {
                            open.Enqueue(link.Place.Value);
                        }
                    }
                }

                var answered = ways.To(program);

                Assert.True(
                    runs.Select(change => changes[change]).SequenceEqual(answered?.Changes ?? []),
                    $"seed {seed}, {program.Name}: a walk of its own runs {string.Join(", ", runs)}, and it is told {string.Join(", ", answered?.Changes.Select(change => change.Path) ?? [])}");

                if (answered is not { } way)
                {
                    apart += ends.Count > 0 ? 1 : 0;
                    continue;
                }

                // Its way, but for the steps that name its file, its target and what that makes: each place its own, each step one there is.
                run++;
                var steps = way.Steps.TakeWhile(step => step.Id[0] is 'c' or 'p' && char.IsDigit(step.Id[1])).Select(step => step.Id).ToList();
                var at0 = steps.Skip(1).Select(id => int.Parse(id[1..], System.Globalization.CultureInfo.InvariantCulture)).ToList();

                Assert.Equal($"c{runs.First(change => $"c{change}" == steps[0])}", steps[0]);
                Assert.Contains(places[at0[0]].From, link => $"c{link.Change}" == steps[0]);
                Assert.All(at0, at => Assert.True(Stands(at), $"seed {seed}, {program.Name}: its way goes through place {at}, which is none of its own"));
                Assert.All(at0.Zip(at0.Skip(1)), step => Assert.Contains(places[step.Second].From, link => link.Place == step.First && Takes(step.Second, link)));
                Assert.Contains(at0[^1], ends);
            }
        }

        // The trees say something: programs that run a change, programs a change comes to by no way of their own, and definitions a program does not take.
        Assert.True(run > 2000 && apart > 600 && taken > 300, $"{run} programs run a change, {apart} are met by none of their own way, and {taken} definitions are another's");
    }

    /// <summary>
    /// A file a program's source includes is the program's, as its compile says what it read: a <c>main</c> no target lists,
    /// and a source of a library's the program does not link. Where the build says nothing of what it read, the file is said
    /// by name.
    /// </summary>
    [Fact]
    public async Task AFileASourceIncludes_IsTheProgramsWhoseCompileReadIt_AndIsSaidWhereNothingSaysThat()
    {
        (string, string)[] files =
        [
            ("src/calc.c", "int clamp(int value) { return value > 9 ? 9 : value; }\n"),
            ("tests/entry.h", "int clamp(int value);\nint main(void) { return clamp(12) == 9 ? 0 : 1; }\n"),
            ("tests/entry.c", "#include \"entry.h\"\n"),
            ("tests/whole.c", "#include \"../src/calc.c\"\nint main(void) { return clamp(3) == 3 ? 0 : 1; }\n"),
        ];
        var calc = Library("calc", "src/calc.c");
        var programs = new CMakePrograms([Made("entry", "tests/entry.c") with { Links = [calc] }, Made("whole", "tests/whole.c")], null) { Libraries = [calc] };
        (string, string[]?)[] entries = [("entry", [Program("entry")]), ("whole", [Program("whole")])];
        var answer = AffectedTests.Of(Changed(files, ("src/calc.c", "c:clamp")), programs: true);
        string At(string path) => _temp.Combine(path.Split('/'));

        var told = _strategy.Reached(
            await ListedAsync(entries, programs, reached: answer, compiled: [new CompiledSource(At("tests/entry.c"), [At("tests/entry.h")]), new CompiledSource(At("tests/whole.c"), [At("src/calc.c")])]),
            answer);

        Assert.Equal(["entry", "whole"], told.Units.Select(unit => unit.Unit.Name).Order(StringComparer.Ordinal));
        Assert.Contains("tests/entry.h is included by a source of 'entry'", told.Units.Single(unit => unit.Unit.Name == "entry").Path.Select(step => $"{step.Name} {step.Said}"));
        Assert.Empty(told.Said);

        var untold = _strategy.Reached(await ListedAsync(entries, programs, reached: answer), answer);

        Assert.Empty(untold.Units);
        Assert.Equal(
            [
                "a program that runs what changed begins in 'tests/entry.h', and CMake makes none that does, so none is chosen for it; what the build's sources include is told by ninja and by make alone, and neither says it of this build",
                "whether the program 'whole.exe' runs what changed is not told, so none is chosen for it: what the build's sources include is told by ninja and by make alone, and neither says it of this build",
            ],
            untold.Said.Select(doubt => doubt.Why));
    }

    // ---- A changed file an entry names ----

    /// <summary>
    /// A changed file whose path an entry's command names whole is an exact reference, whatever reads the file: a shell script,
    /// CMake's own, and data given to a program choose their entry. One no entry names - a document - chooses none, and
    /// nothing is said of an entry that tells nothing.
    /// </summary>
    [Fact]
    public async Task AChangedFileAnEntryNamesByItsPath_ChoosesThatEntry_WhateverReadsIt()
    {
        (string, string)[] files = [("tests/smoke.sh", "exit 0\n"), ("tests/check.cmake", "message(STATUS ok)\n"), ("tests/data.txt", "4 2\n"), .. Calc];

        foreach (var (path, text) in files)
        {
            _temp.WriteFile(path, text);
        }

        var listing = await ListedAsync(
            [
                ("smoke", ["/bin/sh", "tests/smoke.sh"]),
                ("check", ["/opt/cmake/bin/cmake", "-P", "tests/check.cmake"]),
                ("reads", [Program("test_links"), "tests/data.txt"]),
                ("unbuilt", null),
            ],
            CalcPrograms);

        foreach (var (path, entry) in (IReadOnlyList<(string, string?)>)[("tests/smoke.sh", "smoke"), ("tests/check.cmake", "check"), ("tests/data.txt", "reads"), ("README.md", null)])
        {
            var reached = Reached(listing, files, (path, null));

            Assert.Equal(entry is null ? [] : [entry], reached.Units.Select(unit => unit.Unit.Name));
            Assert.Empty(reached.Said);

            if (entry is not null)
            {
                Assert.Equal([$"{path} changed", $"ctest's '{entry}' names {path} in its command"], reached.Units[0].Path.Select(step => $"{step.Name} {step.Said}"));
                Assert.Equal([path], reached.Units[0].Changes.Select(change => change.Path));
            }
        }
    }

    // ---- What is not told ----

    /// <summary>A file where a program begins that runs what changed, and that no program CMake makes begins in, is said by name; so is an ask that never asked for programs.</summary>
    [Fact]
    public async Task AProgramCMakeDoesNotMake_IsSaidByTheFileItBeginsIn_AndSoIsAnAskThatNeverAsked()
    {
        var listing = await ListedAsync([("clamp", [Program("test_clamp")])], [Made("test_clamp", "tests/test_clamp.c")]);
        var reached = Reached(listing, Calc, ("src/calc.c", Clamp));

        Assert.Equal(["clamp"], reached.Units.Select(unit => unit.Unit.Name));
        Assert.Equal("a program that runs what changed begins in 'src/main.c', and CMake makes none that does, so none is chosen for it", Assert.Single(reached.Said).Why);

        var never = _strategy.Reached(listing, AffectedTests.Of(Changed(Calc, ("src/calc.c", Clamp))));

        Assert.Empty(never.Units);
        Assert.Equal(CtestShards.NotAsked, Assert.Single(never.Said).Why);
    }

    /// <summary>The listing under a filter as a person wrote it tells the programs again: one of them is the one of the leg's own listing, so an entry only the filter lists is what starts it.</summary>
    [Fact]
    public async Task AProgramOnlyAnEntryOfAnotherListingStarts_IsStartedByIt()
    {
        var own = await ListedAsync([("clamp", [Program("test_clamp")])], CalcPrograms);
        var filtered = await ListedAsync([("app", [Program("app")])], CalcPrograms);
        var chosen = Chosen(own.Joined(filtered), (Clamp, "src/calc.c"));

        Assert.Equal(["clamp", "app"], chosen.Names);
        Assert.Null(AffectedTests.UntoldOf(chosen));
    }

    /// <summary>The ask carried to a host holds what a leg there chooses by: read back, it chooses as it did.</summary>
    [Fact]
    public async Task TheAskCarriedToAHost_ChoosesAsItDid()
    {
        var ask = new AffectedAsk("item", "calc", [], AffectedTests.Of(Changed(Calc, ("src/calc.c", Clamp)), programs: true));
        var listing = await ListedAsync([("clamp", [Program("test_clamp")]), ("app", [Program("app")])], CalcPrograms);
        var carried = AffectedAsk.OfCarried(Convert.ToBase64String(ask.Carried()));

        Assert.Equal(["clamp", "app"], AffectedTests.Units("leg", carried, _strategy, listing).Names);
        Assert.Equal(ask.Answer.Places.Count, carried.Answer.Places.Count);
        Assert.Equal("it says not by which places its changes come to the files they end in", (ask.Answer with { Places = [] }).Problem());
    }

    /// <summary>
    /// An entry with no command after the build, and one whose command names nothing known, are each said by name with what
    /// would tell, choosing nothing; so is a program that runs what changed and no entry starts, once.
    /// </summary>
    [Fact]
    public async Task WhatNoEntrySaysItRuns_IsSaidByName_WithWhatWouldTell()
    {
        var listing = await ListedAsync([("unbuilt", null), ("odd", ["/usr/bin/true"]), ("clamp", [Program("test_clamp")])], CalcPrograms);
        var chosen = Chosen(listing, (Clamp, "src/calc.c"));

        Assert.Equal(["clamp"], chosen.Names);
        Assert.Equal(
            [
                $"whether ctest's 'unbuilt' runs what changed is not told, so none is chosen for it: {CtestShards.NoCommand}",
                $"whether ctest's 'odd' runs what changed is not told, so none is chosen for it: {CtestShards.NamesNothing}",
                "the program 'app.exe' runs what changed, and no test of ctest's is said to start it, so none is chosen for it",
            ],
            chosen.Doubts.Where(doubt => doubt.Kind == AffectedDoubtKinds.Match).Select(doubt => doubt.Why));
        Assert.Equal(string.Join("; ", chosen.Doubts.Where(doubt => doubt.Kind == AffectedDoubtKinds.Match).Select(doubt => doubt.Why)), AffectedTests.UntoldOf(chosen));
    }

    /// <summary>Where CMake said nothing of its programs, each entry is said not to be told, with the build that would tell: never that the changes reach no test.</summary>
    [Fact]
    public async Task WhereCMakeSaidNothing_EachEntryIsSaid_WithWhatWouldTell()
    {
        var listing = await ListedAsync([("clamp", [Program("test_clamp")])], CMakePrograms.Untold("CMake said nothing of them"));
        var chosen = Chosen(listing, (Clamp, "src/calc.c"));

        Assert.Empty(chosen.Names);
        Assert.Equal(
            "whether ctest's 'clamp' runs what changed is not told, so none is chosen for it: no shard way of this build lists what its command runs, and CMake said nothing of them",
            AffectedTests.UntoldOf(chosen));
        Assert.False(chosen.ReachedNothing);
    }

    /// <summary>The programs asked for are those of the configuration ctest's command names, however it spells the option.</summary>
    [Theory]
    [InlineData("Debug", "-C", "Debug")]
    [InlineData("Release", "--build-config", "Release")]
    [InlineData(null)]
    public async Task TheConfigurationCtestIsGiven_IsTheOneAskedFor(string? asked, params string[] options)
    {
        var given = new List<string?>();

        await ListedAsync([("clamp", [Program("test_clamp")])], new CMakePrograms(CalcPrograms, null), options, given);

        Assert.Equal([asked], given);
    }

    // ---- Whether a leg is asked at all ----

    /// <summary>
    /// A leg is left unbuilt only where its runner says that is right: one that starts programs is always asked, for only its
    /// own build tells what it starts and which files its entries name; one whose own tests the graph knows is not; and one no
    /// strategy serves - cargo's, go's, a program that is the test command - is always asked, to run whole; one that is a program
    /// of its own tests is asked of its build where CMake makes one, and only where what each file was is carried; nothing changed
    /// leaves each unbuilt.
    /// </summary>
    [Theory]
    [InlineData("ctest", true, false)]
    [InlineData("ctest", false, false)]
    [InlineData("pytest", true, true)]
    [InlineData("cargo", true, false)]
    [InlineData("cargo", false, false)]
    [InlineData("go", false, false)]
    [InlineData("build/unit", true, false, "--gtest_shuffle")]
    [InlineData("build/unit", false, false, "--gtest_shuffle")]
    [InlineData("build/unit", false, true, "--gtest_shuffle", "dotnet")]
    public void ALegIsLeftUnbuilt_OnlyWhereItsRunnerCannotRunWhatChanged(string runner, bool code, bool nothing, string? own = null, string type = "cmake")
    {
        var config = Config(runner, own, type);
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var answer = AffectedTests.Of(code ? Changed(Calc, ("src/calc.c", Clamp)) : Changed(Calc, ("README.md", null)), programs: true);
        var ask = new AffectedAsk("item", "calc", [], answer) { Before = [new FileBefore("README.md", false, null)] };

        Assert.True(ask.SelectsNothing);
        Assert.Equal(nothing, AffectedRunners.SelectsNothing(ask, config, _temp.Path, files, config.Legs["leg"]));
        Assert.True(AffectedRunners.SelectsNothing(new AffectedAsk("item", "calc", [], AffectedAnswer.None), config, _temp.Path, files, config.Legs["leg"]));
        Assert.Equal(runner == "ctest" || (own is not null && !nothing), AffectedRunners.StartPrograms(config, _temp.Path, files));

        // One that is a program its build makes is asked of that build, and of no other leg is one asked so.
        Assert.Equal(own is not null && !nothing, AffectedRunners.AsksItsBuild(ask, config, _temp.Path, files, config.Legs["leg"]));
        Assert.False(AffectedRunners.AsksItsBuild(ask with { Before = [] }, config, _temp.Path, files, config.Legs["leg"]));
    }

    // ---- The work ----

    /// <summary>Which entries run what changed is found in work linear in the programs, their files and the entries: a file every program is made of, and an entry of each, among them.</summary>
    [Fact]
    public void WhichEntriesRunWhatChanged_IsFoundInWorkLinearInThem()
        => LinearWork.Holds(
            size =>
            {
                var names = Enumerable.Range(0, size).Select(at => $"t{at}").ToList();
                var made = names.Select(name => new StartedProgram(name, name, name, [$"tests/{name}.c", "tests/util.c"])).ToList();
                var listing = new TestListing([.. names.Select(name => new TestUnit(name, []))], "4.3.2")
                {
                    Started = new StartedPrograms(names.Zip(made).ToDictionary(one => one.First, one => (IReadOnlyList<StartedProgram>)[one.Second], StringComparer.Ordinal), made, new Dictionary<string, string>(), StringComparer.Ordinal),
                };
                var change = new DssHarness.Core.Testing.Affected.AffectedChange("src/calc.c");
                var way = new[] { new AffectedStep("c:clamp", "clamp", "changed") };
                var answer = AffectedAnswer.None with
                {
                    ProgramsAsked = true,
                    Changes = [change],

                    // What changed is met in each program's own main, and in a file every one is made of.
                    Places =
                    [
                        new AffectedPlace(["tests/util.c"], [new AffectedLink(null, 0, way)]),
                        .. names.Select(name => new AffectedPlace([$"tests/{name}.c"], [new AffectedLink(0, null, [new AffectedStep($"{name}:main", "main", "calls clamp")])])),
                    ],
                    Files =
                    [
                        new AffectedFile("tests/util.c", false, [change], way) { Ends = [new AffectedEnd(0, false)] },
                        .. names.Select((name, at) => new AffectedFile($"tests/{name}.c", true, [change], way) { Ends = [new AffectedEnd(at + 1, true)] }),
                    ],
                    Programs = [.. names.Select(name => $"tests/{name}.c")],
                };

                return () => Assert.Equal(size, _strategy.Reached(listing, answer).Units.Count);
            },
            100,
            "which ctest entries run what changed");

    /// <summary>
    /// What many programs run of one big library is found in work linear in both: a change that every function of the library
    /// meets comes to each program's own <c>main</c>; and one of a function each program defines its own of, which every
    /// function of the library calls, comes to each by its own, what tells them apart carried through the library once for all.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatManyProgramsRunOfOneBigLibrary_IsFoundInWorkLinearInBoth(bool hooked)
        => LinearWork.Holds(
            size =>
            {
                var big = new StartedLibrary("big", [.. Enumerable.Range(0, size).Select(at => $"src/f{at}.c"), "src/main.c"]);
                var made = Enumerable.Range(0, size).Select(at => new StartedProgram($"t{at}", $"t{at}", $"t{at}", [$"tests/t{at}.c"]) { Links = [big] }).ToList();
                var change = new DssHarness.Core.Testing.Affected.AffectedChange("src/calc.h");
                static AffectedStep[] Called(string name) => [new AffectedStep(name, name, "calls it")];
                var began = new AffectedLink(null, 0, [new AffectedStep("clamp", "clamp", "changed")]);

                // The library's functions, each called by its last, api; then a place a program: its main, which calls api, or its
                // own hook, which each of those calls by one place of no file, below the library's main.
                AffectedPlace Function(int at, AffectedLink first) => new([$"src/f{at}.c"], at < size - 1 ? [first] : [.. Enumerable.Range(0, at).Select(from => new AffectedLink(from, null, Called("api")))]);
                IReadOnlyList<AffectedPlace> places = hooked
                    ?
                    [
                        .. Enumerable.Range(0, size).Select(at => Function(at, new AffectedLink(size * 2, null, Called($"f{at}")))),
                        .. Enumerable.Range(0, size).Select(at => new AffectedPlace([$"tests/t{at}.c"], [began])),
                        new AffectedPlace([], [.. Enumerable.Range(size, size).Select(at => new AffectedLink(at, null, []))]),
                        new AffectedPlace(["src/main.c"], [new AffectedLink(size - 1, null, Called("main"))]),
                    ]
                    : [.. Enumerable.Range(0, size).Select(at => Function(at, began)), .. Enumerable.Range(0, size).Select(at => new AffectedPlace([$"tests/t{at}.c"], [new AffectedLink(size - 1, null, Called("main"))]))];
                AffectedFile Begun(string path, int at) => new(path, true, [change], [new AffectedStep("clamp", "clamp", "changed")]) { Ends = [new AffectedEnd(at, true)] };
                var answer = AffectedAnswer.None with
                {
                    ProgramsAsked = true,
                    Changes = [change],
                    Places = places,
                    Programs = hooked ? ["src/main.c"] : [.. Enumerable.Range(0, size).Select(at => $"tests/t{at}.c")],
                    Files = hooked ? [Begun("src/main.c", (size * 2) + 1)] : [.. Enumerable.Range(0, size).Select(at => Begun($"tests/t{at}.c", size + at))],
                };
                var started = new StartedPrograms(new Dictionary<string, IReadOnlyList<StartedProgram>>(), made, new Dictionary<string, string>(), StringComparer.Ordinal) { Libraries = [big] };

                Assert.Null(answer.Problem());

                return () =>
                {
                    var ways = new ProgramWays(started, answer);

                    Assert.All(made, program => Assert.Equal(hooked ? 7 : 5, ways.To(program)!.Value.Steps.Count));
                };
            },
            200,
            "what many programs run of one big library");

    /// <summary>
    /// Inputs whose every side grows, each found in work linear in it: a data file for every entry, each changed; programs that each
    /// define a function and link a library of their own that calls it; sources each compiled into a program that links the library of
    /// them all, and into one that does not; a library whose functions call each other both ways, each calling a function one
    /// program defines; a chain of shared libraries, each linked by one program, whose last changed; one shared library that links
    /// many that each define one name, one of them changed, linked by many programs; a header of many functions, read by many shared libraries, each
    /// calling one that two files define; and a precompiled header of many headers, used by many programs. What programs that link the head of a chain of libraries link is <c>CMakeToolchainReaderTests</c>'.
    /// </summary>
    [Theory]
    [InlineData("files")]
    [InlineData("own")]
    [InlineData("shared")]
    [InlineData("beside")]
    [InlineData("round")]
    [InlineData("chain")]
    [InlineData("plugins")]
    [InlineData("header")]
    [InlineData("precompiled")]
    public void WhatGrowsOnEverySide_IsFoundInWorkLinearInIt(string input)
        => LinearWork.Holds(
            size =>
            {
                IReadOnlyList<int> all = [.. Enumerable.Range(0, size)];
                IReadOnlyList<DssHarness.Core.Testing.Affected.AffectedChange> changes = [.. (input == "files" ? all.Select(at => $"data/{at}") : ["src/calc.h"]).Select(path => new DssHarness.Core.Testing.Affected.AffectedChange(path))];
                var began = new AffectedLink(null, 0, [new AffectedStep("clamp", "clamp", "changed")]);
                static AffectedLink From(int place, string name) => new(place, null, [new AffectedStep(name, name, "calls it")]);
                static AffectedPlace Main(int at, int from) => new([$"tests/t{at}.c"], [From(from, "main")]);
                static StartedProgram Test(int at, IReadOnlyList<StartedLibrary> links, params string[] more) => new($"t{at}", $"t{at}", $"t{at}", [$"tests/t{at}.c", .. more]) { Links = links };
                var functions = new StartedLibrary("all", [.. all.Select(at => $"src/f{at}.c")]);

                // The last places are the programs' mains, one for each.
                var (libraries, made, places) = input switch
                {
                    "files" => ([], [.. all.Select(at => new StartedProgram($"data/{at}", $"data/{at}", null, [$"data/{at}"]))], []),
                    "own" => ([.. all.Select(at => new StartedLibrary($"l{at}", [$"src/f{at}.c"]))], [.. all.Select(at => Test(at, [], $"tests/log{at}.c"))],
                        [
                            .. all.Select(at => new AffectedPlace([$"tests/log{at}.c"], [began])),
                            new AffectedPlace([], [.. all.Select(at => new AffectedLink(at, null, []))]) { Defined = [.. all.Select(at => $"tests/log{at}.c")] },
                            .. all.Select(at => new AffectedPlace([$"src/f{at}.c"], [From(size, $"f{at}")])),
                            .. all.Select(at => Main(at, size + 1 + at)),
                        ]),
                    "round" => ([functions], [.. all.Select(at => Test(at, [functions]))],
                        [
                            .. all.Select(at => new AffectedPlace([$"src/f{at}.c"], [From(size + at, $"f{at}"), From((at + 1) % size, $"f{at}"), From((at + size - 1) % size, $"f{at}")])),
                            .. all.Select(at => new AffectedPlace([$"tests/t{at}.c"], [began])),
                            .. all.Select(at => Main(at, at)),
                        ]),

                    // Each function called by the next, four at a time, so no way is longer for more of them.
                    _ => ((IReadOnlyList<StartedLibrary>)[functions],
                        (IReadOnlyList<StartedProgram>)[.. all.Select(at => Test(at, [functions], input == "shared" ? [$"src/f{at}.c"] : [])), .. input == "shared" ? [] : all.Select(at => Test(size + at, [], $"src/f{at}.c"))],
                        (IReadOnlyList<AffectedPlace>)[.. all.Select(at => new AffectedPlace([$"src/f{at}.c"], [at % 4 == 0 ? began : From(at - 1, $"f{at}")])), .. all.Select(at => Main(at, at))]),
                };

                if (input is "chain" or "plugins" or "header" or "precompiled")
                {
                    (libraries, made, places) = Behind(input, size, all);
                }

                if (input == "own")
                {
                    made = [.. made.Zip(libraries).Select(one => one.First with { Links = [one.Second] })];
                }

                var mains = places.Count - size;
                var names = made.Select(program => program.Name).ToList();
                var answer = AffectedAnswer.None with
                {
                    ProgramsAsked = true,
                    Changes = changes,
                    Edited = input == "files" ? [.. changes.Select(one => one.Path)] : [],
                    Places = places,
                    Programs = [.. all.Select(at => $"tests/t{at}.c")],
                    Files = input == "files" ? [] : [.. all.Select(at => new AffectedFile($"tests/t{at}.c", true, changes, [new AffectedStep("clamp", "clamp", "changed")]) { Ends = [new AffectedEnd(mains + at, true)] })],
                };
                var listing = new TestListing([.. names.Select(name => new TestUnit(name, []))], "4.3.2")
                {
                    Started = new StartedPrograms(names.Zip(made).ToDictionary(one => one.First, one => (IReadOnlyList<StartedProgram>)[one.Second], StringComparer.Ordinal), input == "files" ? [] : made, new Dictionary<string, string>(), StringComparer.Ordinal) { Libraries = libraries },
                };

                Assert.Null(answer.Problem());

                return () => Assert.Equal(size, _strategy.Reached(listing, answer).Units.Count);

                (IReadOnlyList<StartedLibrary>, IReadOnlyList<StartedProgram>, IReadOnlyList<AffectedPlace>) Behind(string input, int size, IReadOnlyList<int> all)
                {
                    static StartedLibrary Shared(string name, IReadOnlyList<StartedLibrary> links, params string[] files) => new(name, files) { Kind = CMakeLibraryKind.Shared, Links = links };

                    switch (input)
                    {
                        case "chain":
                            var chain = new List<StartedLibrary>();

                            foreach (var at in all)
                            {
                                chain.Add(Shared($"l{at}", at == 0 ? [] : [chain[at - 1]], $"src/f{at}.c"));
                            }

                            return (chain, [.. all.Select(at => Test(at, [chain[at]]))], [new AffectedPlace(["src/f0.c"], [began]), .. all.Select(at => Main(at, 0))]);
                        case "plugins":
                            IReadOnlyList<StartedLibrary> plugins = [.. all.Select(at => Shared($"l{at}", [], $"src/f{at}.c"))];
                            var host = Shared("host", plugins, "src/host.c");

                            // A change of the first, which each program takes: of each other, only that it defines the name is weighed.
                            return ([host, .. plugins], [.. all.Select(at => Test(at, [host]))],
                                [
                                    new AffectedPlace(["src/f0.c"], [began]),
                                    new AffectedPlace([], [new AffectedLink(0, null, [])]) { Defined = [.. all.Select(at => $"src/f{at}.c")] },
                                    new AffectedPlace(["src/host.c"], [From(1, "host")]),
                                    .. all.Select(at => Main(at, 2)),
                                ]);
                        case "header":
                            var two = new[] { "x", "y" }.Select(name => new StartedLibrary(name, [.. all.Select(at => $"{name}/log{at}.c")])).ToList();
                            IReadOnlyList<StartedLibrary> reading = [.. all.Select(at => Shared($"l{at}", [], $"src/l{at}.c") with { Read = ["src/h.hpp"] })];

                            // Each program calls one function of the header by its own library, and takes the first of the two it links.
                            return ([.. reading, .. two], [.. all.Select(at => Test(at, [reading[at], .. two]) with { Read = ["src/h.hpp"] })],
                                [
                                    .. all.Select(at => new AffectedPlace([$"x/log{at}.c"], [began])),
                                    .. all.Select(at => new AffectedPlace([], [new AffectedLink(at, null, [])]) { Defined = [$"x/log{at}.c", $"y/log{at}.c"] }),
                                    .. all.Select(at => new AffectedPlace(["src/h.hpp"], [From(size + at, $"h{at}")])),
                                    .. all.Select(at => Main(at, (size * 2) + at)),
                                ]);
                        default:
                            var part = new StartedReads([], [.. all.Select(at => $"src/h{at}.hpp")]);

                            return ([], [.. all.Select(at => Test(at, []) with { Through = [part] })],
                                [.. all.Select(at => new AffectedPlace([$"src/h{at}.hpp"], [began])), .. all.Select(at => Main(at, at))]);
                    }
                }
            },
            40,
            $"what runs what changed, by the input '{input}'");

    /// <summary>What of a build is not read that may take in a changed source is said once, of no file, and chooses no entry more than the graph does.</summary>
    [Fact]
    public async Task WhatOfTheBuildIsNotRead_IsSaid_AndChoosesNothing()
    {
        var listing = await ListedAsync([("clamp", [Program("test_clamp")]), ("divide", [Program("test_divide")])], new CMakePrograms(CalcPrograms, null), changed: new BuildChanges(null) { NotRead = "it is not read" });
        var reached = Reached(listing, Calc, ("src/calc.c", "c:clamp"));

        Assert.Equal(["clamp"], reached.Units.Select(unit => unit.Unit.Name));
        Assert.Equal([(AffectedDoubtKinds.Match, string.Empty, "it is not read", false)], reached.Said.Where(doubt => doubt.Path.Length == 0).Select(doubt => (doubt.Kind, doubt.Path, doubt.Why, doubt.Unbounded)));
    }

    // ---- The parts ----

    private static HarnessConfig Config(string runner, string? own = null, string type = "cmake") => new()
    {
        BuildConfigs = { ["debug"] = new BuildConfiguration() },
        Projects = { new ProjectConfig { Name = "calc", Type = type, Path = ".", Test = new TestConfig { All = new TestInvocation { Runner = runner, Args = own is null ? [] : [own] } } } },
        Legs = { ["leg"] = new LegConfig { Os = PlatformNames.Linux, Processor = "x64", Config = "debug", Project = "calc" } },
    };

    private static CodebaseAffected Changed((string Path, string Text)[] files, params (string Path, string? Id)[] changes)
        => AffectedTree.Of(files).Affected([.. changes.Select(change => new GraphAffecting(change.Path) { Id = change.Id })]);

    private AffectedLeg Chosen(TestListing listing, params (string Id, string Path)[] changes)
        => AffectedTests.Units("leg", new AffectedAsk("item", "calc", [], AffectedTests.Of(Changed(Calc, [.. changes.Select(change => (change.Path, (string?)change.Id))]), programs: true)), _strategy, listing);

    private IReadOnlyList<CMakeProgram> CalcPrograms =>
    [
        Made("app", "src/main.c"), Made("test_clamp", "tests/test_clamp.c"), Made("test_divide", "tests/test_divide.c"), Made("test_links", "tests/test_links.c"),
    ];

    /// <summary>A program of the build, as CMake names it: with forward separators on every system.</summary>
    private string Program(string name) => $"{_temp.Path.Replace('\\', '/')}/build/{name}.exe";

    private CMakeProgram Made(string target, params string[] sources) => new(target, Path.GetFullPath(Program(target)), [.. sources.Select(source => _temp.Combine(source.Split('/')))]);

    private CMakeLibrary Library(string target, params string[] sources) => new(target, [.. sources.Select(source => _temp.Combine(source.Split('/')))]);

    private ProgramsReached Reached(TestListing listing, (string Path, string Text)[] files, params (string Path, string? Id)[] changes)
        => _strategy.Reached(listing, AffectedTests.Of(Changed(files, changes), programs: true));

    private Task<TestListing> ListedAsync((string Name, string[]? Command)[] entries, IReadOnlyList<CMakeProgram> made) => ListedAsync(entries, new CMakePrograms(made, null));

    /// <summary>What the strategy lists of ctest's leg whose description holds <paramref name="entries"/>, its build making <paramref name="programs"/>; its GoogleTest program lists itself.</summary>
    private Task<TestListing> ListedAsync((string Name, string[]? Command)[] entries, CMakePrograms programs, string[]? options = null, List<string?>? asked = null, AffectedAnswer? reached = null, IReadOnlyList<CompiledSource>? compiled = null, BuildChanges? changed = null)
    {
        var described = JsonSerializer.Serialize(new
        {
            kind = "ctestInfo",
            version = new { major = 1, minor = 0 },
            tests = entries.Select(entry =>
            {
                var test = new Dictionary<string, object> { ["name"] = entry.Name, ["properties"] = new[] { new { name = "WORKING_DIRECTORY", value = _temp.Path } } };

                if (entry.Command is { } command)
                {
                    test["command"] = command;
                }

                return test;
            }),
        });
        var tests = Shards.Tests(
            _temp.Path,
            Ctest.Program,
            _ => ["--test-dir", "build", .. options ?? []],
            new Answers((command, _) => command.Program != Ctest.Program
                ? new ShardAnswer(0, "Cart.\n  Adds\n  Empties\n", string.Empty)
                : new ShardAnswer(0, command.Arguments is ["--version"] ? "ctest version 4.3.2\n" : described, string.Empty)));

        return _strategy.ListAsync(
            tests with
            {
                ForSelection = true,
                BuildDirectory = _temp.Combine("build"),
                Reached = reached,
                Compiled = _ => Task.FromResult(compiled),
                Changed = changed is null ? null : (_, _) => Task.FromResult(changed),
                Programs = configuration =>
                {
                    asked?.Add(configuration);
                    return programs;
                },
            },
            TestContext.Current.CancellationToken);
    }
}
