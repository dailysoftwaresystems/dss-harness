using System.Globalization;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Codebase.Languages.Scanning;
using DssHarness.Core.Codebase.Lexing;

namespace DssHarness.Tests;

/// <summary>
/// The rules every scanned language's paths are worked out by (<see cref="ScanPaths"/>), each through the readers of the
/// languages that write what it is of: what a number is, what is an expression of its own, what a listing is of, where a
/// statement ends, how a path is begun anew and gone up from, and what all of it costs.
/// </summary>
public sealed class ScanPathsTests
{
    /// <summary>
    /// A number is its own text as a whole argument, and beside text as JavaScript's <c>+</c> and PHP's <c>.</c> join one
    /// to it, where it is written as every language writes it. Beside another value that may be a number, or an operator
    /// that reckons with it, what they come to is not seen - nor is it in what Python, Dart and C++, which join no number
    /// to text, make text of it by.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="code">What its function does.</param>
    /// <param name="made">What that makes.</param>
    [Theory]
    [InlineData("src/a.mjs", "return 'data/' + (i + 1) + '.json';", "data **/*.json")]
    [InlineData("src/a.mjs", "return 'data/' + 1 + '.json';", "data/1.json")]
    [InlineData("src/a.mjs", "return 1 + '/a.json';", "1/a.json")]
    [InlineData("src/a.mjs", "return 'data/' + 1 + 2 + '.json';", "data/12.json")]
    [InlineData("src/a.mjs", "return 1 + 2 + '/a.json';", "a.json")]
    [InlineData("src/a.mjs", "return i + 1 + '/a.json';", "a.json")]
    [InlineData("src/a.mjs", "return n * 2 + '/a.json';", "a.json")]
    [InlineData("src/a.mjs", "return 'data/' + 2 * n;", "data **")]
    [InlineData("src/a.mjs", "return 2 * (3) + '/a.json';", "a.json")]
    [InlineData("src/a.mjs", "return 'data/' + 1.5 + '.json';", "data/1.5.json")]
    [InlineData("src/a.mjs", "return 'data/' + 1.50 + '.json';", "data **/*.json")]
    [InlineData("src/a.mjs", "return 'data/' + 0x10 + '.json';", "data **/*.json")]
    [InlineData("src/a.py", "return 'data/' + str(i + 1) + '.json'", "data **/*.json")]
    [InlineData("src/a.py", "return 'data/' + str(1) + '.json'", "data/1.json")]
    [InlineData("src/a.py", "return Path('data') / str(4 / 2)", "data **")]
    [InlineData("src/a.py", "return '%d' % 2 + '/a.json'", "a.json")]
    [InlineData("src/a.php", "return 'data/' . ($i + 1) . '.json';", "data **/*.json")]
    [InlineData("src/a.php", "return 'data/' . 1 . '.json';", "data/1.json")]
    [InlineData("src/a.php", "return 'data/' . 2 * $n;", "data **")]
    [InlineData("src/a.php", "return $n - 1 . '/a.json';", "a.json")]
    [InlineData("src/a.php", "return dirname('a/b/c.json', 2) . '/d.json';", "a/d.json")]
    [InlineData("src/a.php", "return dirname('a/b/c.json', 1 + 1) . '/d.json';", "d.json")]
    [InlineData("src/a.dart", "print('data/' + (i + 1).toString() + '.json');", "data **/*.json")]
    [InlineData("src/a.cpp", "use(std::string(\"data/\") + std::to_string(i + 1) + \".json\");", "data **/*.json")]
    public void ANumber_IsItsOwnText_OnlyWhereItCanBeNothingElse(string path, string code, string made) => Assert.Equal(made, Made(Read(path, code)));

    /// <summary>
    /// What an argument holds besides what makes it a value not seen - a conditional, a list in parentheses - is an
    /// expression of its own, and so is what a member that makes no path is read of: its paths are its own, each made
    /// once, whichever of the two is read first, and its strings part of those alone.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="code">What its function does.</param>
    /// <param name="made">What that makes.</param>
    /// <param name="joined">The strings that are part of a path.</param>
    [Theory]
    [InlineData("src/a.mjs", "return 'README.md' + (fs.readdirSync('data').length ? 'y' : 'x');", "data **", "data")]
    [InlineData("src/a.mjs", "return path.join('a/' + n, 'b.json'.toUpperCase());", "a **", "a/")]
    [InlineData("src/a.mjs", "return path.join('s', path.join('q', 'r') ? 1 : 2);", "q/r; s **", "s q r")]
    [InlineData("src/a.mjs", "return path.join(path.join('q', 'r') ? 1 : 2, 't');", "q/r; t", "q r t")]
    [InlineData("src/a.py", "return os.path.join('z', (Path('q') / 'r', 't'))", "q/r; z **", "z q r")]
    [InlineData("src/a.py", "return Path('a').open().joinpath('b')", "a; b", "a b")]
    [InlineData("src/a.php", "return dirname($n ? realpath('q/' . 'r') : 's', 2) . '/t';", "q/r; t", "q/ r /t")]
    public void WhatIsGivenUp_IsAnExpressionOfItsOwn_ReadOnce(string path, string code, string made, string joined)
    {
        var extract = Read(path, code);

        Assert.Equal((made, joined), (Made(extract), Joined(extract)));
    }

    /// <summary>What a listing called on a value lists is that value, though it is not seen, and never what the call is given.</summary>
    /// <param name="path">The file.</param>
    /// <param name="code">What its function does.</param>
    /// <param name="made">What that makes.</param>
    [Theory]
    [InlineData("src/a.py", "return n.walk('src')", "")]
    [InlineData("src/a.py", "return os.walk('src')", "src **")]
    [InlineData("src/a.py", "return Path('src').walk(False)", "src **")]
    [InlineData("src/a.dart", "n.list('src');", "")]
    [InlineData("src/a.dart", "Directory('src').list();", "src **")]
    public void AListing_IsOfWhatItIsCalledOn(string path, string code, string made)
    {
        var extract = Read(path, code);

        Assert.Equal((made, made.Length > 0 ? "src" : ""), (Made(extract), Joined(extract)));
    }

    /// <summary>
    /// Where a line ends a statement, what the next line begins with is written on nothing of it: no member's arguments
    /// and no index, nor a function's arguments, whichever side is read from.
    /// </summary>
    [Fact]
    public void ALineThatEndsAStatement_EndsItsExpression()
    {
        var extract = Read("src/a.py", """
            p = Path('a/b.json').parent
                (x, y) = n
                r = Path('c/d.json').parents
                [0]
                s = os.path.join
                ('e', 'f')
                t = 'g' + os.path.join
                ('h', 'i')
                u = n / 'j.json'
                [0]
                v = os.path.join
                ('x' + '/y')
            """);

        Assert.Equal(("a; j.json; x/y", "a/b.json j.json x /y"), (Made(extract), Joined(extract)));
    }

    /// <summary>A path's line is that of the first string or name of the file its own expression is made of, though another read it.</summary>
    [Fact]
    public void APathsLine_IsThatItsOwnExpressionBeginsOn()
        => Assert.Equal(
            [("q/r", 5), ("s", 4)],
            Read("src/a.mjs", "return path.join('s',\npath.join('q', 'r') ? 1 : 2);").Paths!.Select(path => (path.Names, path.Line)));

    /// <summary>
    /// What begins at the file's own directory is the whole of the path it is joined to as a name, however deep it is
    /// made there, and no text's end; where its argument is given up, what stands before that is kept.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="code">What its function does.</param>
    /// <param name="made">What that makes.</param>
    [Theory]
    [InlineData("src/a.mjs", "return path.join('a', path.join('b', __dirname, 'c.json'));", "@/c.json")]
    [InlineData("src/a.mjs", "return path.join('a', __dirname ? 'b' : 'c', 'd.json');", "a **/d.json")]
    [InlineData("src/a.mjs", "return 'a/' + __dirname + '/e.json';", "")]
    [InlineData("src/a.py", "return Path('a') / Path(__file__).parent / 'f.json'", "@/f.json")]
    [InlineData("src/a.php", "return 'a/' . dirname(__FILE__) . '/g.json';", "")]
    public void WhatBeginsAtTheFilesOwnDirectory_IsTheWholeOfWhatItIsJoinedTo(string path, string code, string made) => Assert.Equal(made, Made(Read(path, code)));

    /// <summary>
    /// A path is gone up from as <see cref="PathText.Up"/> goes up from its text, whatever names it ends with, and no
    /// further than one that is not seen whole. A number of directories too large for any tree climbs out of its file's,
    /// and adds no more climbs than that takes.
    /// </summary>
    [Fact]
    public void GoingUp_IsAsItIsFromThePathsText()
    {
        string[] texts = ["a", "a/b", "a/b/", "a//b", "a/b/c/d", "/a", "", ".", "..", "./a", "a/.", "a/.."];

        foreach (var text in texts)
        {
            for (var levels = 1; levels <= 3; levels++)
            {
                Assert.Equal(
                    (text, levels, Said(PathText.Of(PathText.Up(text, levels) + "/z.json", 1, node: null)!)),
                    (text, levels, Made(Read("src/a.php", string.Create(CultureInfo.InvariantCulture, $"return dirname('{text}', {levels}) . '/z.json';")))));
            }
        }

        Assert.Equal("a **/z.json", Made(Read("src/a.php", "return dirname('a/' . $n . 'b', 2) . '/z.json';")));
        Assert.Equal("a **/z.json", Made(Read("src/a.php", "return dirname('a/' . $n . 'b/c', 2) . '/z.json';")));
        Assert.Equal("@/../../../z.json", Made(Read("src/a.php", "return dirname(__DIR__, 999999999) . '/z.json';")));
        Assert.Equal("../../../../../z.json", Made(Read("src/a.php", "return dirname(dirname('a/b', 999999999), 999999999) . '/z.json';")));
    }

    /// <summary>
    /// A value is told by a chain of names of any length: C++'s separator by any spelling of where its library keeps it -
    /// the standard's, its older library's, libstdc++'s versioned namespace and libc++'s - and behind as many namespaces as
    /// code writes.
    /// </summary>
    /// <param name="separator">How the code names the separator.</param>
    [Theory]
    [InlineData("std::filesystem::path::preferred_separator")]
    [InlineData("std::experimental::filesystem::path::preferred_separator")]
    [InlineData("std::experimental::filesystem::v1::path::preferred_separator")]
    [InlineData("std::__1::__fs::filesystem::path::preferred_separator")]
    [InlineData("a::b::c::d::e::f::g::h::i::j::path::preferred_separator")]
    public void AValue_IsToldByAChainOfNamesOfAnyLength(string separator)
        => Assert.Equal("a/b.json", Made(Read("src/a.cpp", $"use(std::string(\"a\") + {separator} + \"b.json\");")));

    /// <summary>
    /// A chain of names is read in steps linear in its length, in each language whose rule of a value looks past a chain's
    /// newest name: however many of its names could end a value, and however long the runs of names before them that a
    /// value may stand behind - a C++ separator behind a namespace written again and again, a JavaScript chain that goes on
    /// past a name of <c>path</c> through its <c>posix</c> again and again, a Dart one past <c>package:path</c>'s through
    /// its <c>context</c>, and a Python one whose every name ends the dotted name of a value. Each chain is joined to a text,
    /// as a path is read only from one, so its every name that could end a value is asked - and each name a rule looks at is
    /// a step, however the rule is written. The whole file is read so, its calls and references too, but for C++'s,
    /// which its reader leaves to clang: a Dart chain's members are never asked for a declaration's type. And what the
    /// file's extract writes grows as the chain does: no reference writes again the names of the chain before it, each a
    /// link to the one made before it where it is qualified by two names or more.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="head">What the code begins with.</param>
    /// <param name="before">What is written again and again before its middle.</param>
    /// <param name="middle">Its middle.</param>
    /// <param name="after">What is written again and again after it.</param>
    /// <param name="tail">What it ends with.</param>
    [Theory]
    [InlineData("src/a.cpp", "use(std::string(\"a\") + std::experimental::filesystem", "::v1", "::path", "", "::preferred_separator + \"b.json\");")]
    [InlineData("src/a.mjs", "return 'a' + path", ".posix", ".join", ".posix.sep", " + 'b.json';")]
    [InlineData("src/a.dart", "final made = 'a' + p", ".context", ".join", ".context.separator", " + 'b.json';")]
    [InlineData("src/a.py", "return 'a' + os", "", "", ".path", "")]
    public void AChainOfNames_IsReadInStepsLinearInItsLength(string path, string head, string before, string middle, string after, string tail)
    {
        LinearWork.Holds(count => () => Read(path, Code(count)), 200, path);

        // What C++ names is clang's to bind, and its reader writes no reference of its own.
        if (path.EndsWith(".cpp", StringComparison.Ordinal))
        {
            Assert.Empty(Read(path, Code(200)).References);
        }
        else
        {
            LinearWork.Grows(count => Writes(Read(path, Code(count))), 200, $"what {path}'s extract writes");
        }

        string Code(int count) => head + Times(before, count) + middle + Times(after, count) + tail;
    }

    /// <summary>
    /// Each name a rule looks at is a step the chain it is given counts - by its index or as the chain is gone through,
    /// however the rule is written - wherever the chain is asked: one a text is joined to, one a call ends, and one a
    /// template's hole holds. So a count of the reading holds what its rules look at, and a rule that came to look at more
    /// would show in it.
    /// </summary>
    /// <param name="code">The code, whose every chain is <c>one.two.three</c>.</param>
    [Theory]
    [InlineData("x = 'a' + one.two.three;")]
    [InlineData("x = 'a' + one.two.three('b');")]
    [InlineData("x = `a${one.two.three}b`;")]
    public void EachNameARuleLooksAt_IsAStep_WhereverItsChainIsAsked(string code)
    {
        var scanned = JsLexer.Scan(new CodeFileInput("src/a.js", code).Text, markup: false);
        var looked = 0;
        var looking = Rules(names =>
        {
            for (var at = 0; at < names.Count; at++)
            {
                looked += names[at].Length > 0 ? 1 : 0;
            }
        }, names =>
        {
            foreach (var name in names)
            {
                looked += name.Length > 0 ? 1 : 0;
            }
        });
        var steps = DssHarness.Core.Work.Counted(() => Read(looking)) - DssHarness.Core.Work.Counted(() => Read(Rules(_ => { }, _ => { })));

        Assert.NotEqual(0, looked);
        Assert.Equal(looked, steps);

        void Read(ScanPathRules rules)
        {
            var paths = new ScanPaths(new ScanExtract(), "src/a.js", rules);

            for (var at = 0; at < scanned.Scan.Count; at++)
            {
                if (scanned.Scan.IsString(scanned.Scan[at]))
                {
                    _ = paths.Joins(scanned.Scan, at, null, scanned.Interpolations);
                }
            }
        }

        // Rules that make no path of anything, and look at the names of each chain they are asked of as given.
        static ScanPathRules Rules(Action<IReadOnlyList<string>> value, Action<IReadOnlyList<string>> call)
            => new(names => { value(names); return null; }, names => { call(names); return null; }, (_, _) => null)
            {
                Parts = new HashSet<string>(StringComparer.Ordinal) { "." },
                Concatenates = new HashSet<string>(StringComparer.Ordinal) { "+" },
            };
    }

    /// <summary>A word an expression may begin with is no function's name, so a parenthesis after it is a group of the expression around it.</summary>
    [Fact]
    public void AWordAnExpressionBeginsWith_CallsNothing()
        => Assert.Equal("a/b/c.json", Made(Read("src/a.dart", "final path = await ('a' + '/b') + '/c.json';")));

    /// <summary>
    /// What is read costs what it writes, however long it is and however it nests: arguments joined in one call and calls
    /// joined in a chain, a long text in parentheses, a path gone up from again and again, one put before another, what is
    /// given up at every level and on either side, a chain of members that make no path between those that do, a long
    /// chain of names, and a long name that is not seen whole. Twice as much of any allocates less than three times the
    /// bytes, where what cost its length for each of its levels would allocate four times as many.
    /// </summary>
    /// <param name="python">Whether it is Python's, and else JavaScript's.</param>
    /// <param name="first">What it begins with.</param>
    /// <param name="opens">What is written again and again before its middle.</param>
    /// <param name="middle">Its middle, each <c>~</c> in it as many characters as what is around it is written times.</param>
    /// <param name="closes">What is written as often after that.</param>
    [Theory]
    [InlineData(false, "path.join(", "'a', ", "'b')", "")]
    [InlineData(true, "Path('a')", "", "", ".joinpath('a')")]
    [InlineData(false, "", "(", "'~' + 'b'", ")")]
    [InlineData(true, "Path(__file__)", "", "", ".parent")]
    [InlineData(false, "", "path.dirname(", "__filename", ")")]
    [InlineData(false, "", "new URL(", "'a'", ", 'b/c')")]
    [InlineData(false, "", "path.join('z', ", "'z'", " ? 1 : 2)")]
    [InlineData(false, "", "path.join(", "'z'", " ? 1 : 2, 'z')")]
    [InlineData(true, "Path('a')", "", "", ".open().joinpath('a')")]
    [InlineData(true, "'a' + os", "", "", ".path")]
    [InlineData(true, "", "Path(", "n + '~~~~/b'", ", 'a').parents[1]")]
    public void WhatIsRead_CostsWhatItWrites(bool python, string first, string opens, string middle, string closes)
    {
        const int Count = 4_000;

        var (once, twice) = (Allocated(Count), Allocated(2 * Count));

        Assert.True(twice < 3 * once, $"{once:N0} bytes, and {twice:N0} for twice as much");

        long Allocated(int count)
        {
            var code = first + Times(opens, count) + middle.Replace("~", new string('a', count), StringComparison.Ordinal) + Times(closes, count);
            var text = new CodeFileInput("src/a", code).Text;
            var scanned = python ? PythonLexer.Scan(text) : JsLexer.Scan(text, markup: false);
            var (scan, holes) = (scanned.Scan, scanned.Interpolations);
            var scripts = new ScanPaths(
                new ScanExtract(), "src/a.js", new JsPaths("src/a.js", name => name == "path" ? JsBound.Of("path", null) : null, new HashSet<string>(StringComparer.Ordinal)).Rules);
            var modules = new PythonPaths(
                new ScanExtract(), "src/a.py", tests: false, new HashSet<string>(StringComparer.Ordinal), names => names[0] == "os" ? string.Join('.', names) : null, _ => false);
            var before = GC.GetAllocatedBytesForCurrentThread();

            for (var at = 0; at < scan.Count; at++)
            {
                if (scan.IsName(at) && python)
                {
                    modules.Begins(scan, at, null, holes);
                }
                else if (scan.IsName(at))
                {
                    scripts.Begins(scan, at, null, holes);
                }
                else if (scan.IsString(scan[at]))
                {
                    _ = python ? modules.Joins(scan, at, null, holes) : scripts.Joins(scan, at, null, holes);
                }
            }

            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
    }

    /// <summary>
    /// An expression of any length and any depth makes its path whole - twenty thousand arguments, as many members and as
    /// many names, and two thousand calls, parentheses and conditionals in one another, each on its first side and its
    /// last - in a child given a small stack: read by recursion it would overflow it, and end the child.
    /// </summary>
    [Fact]
    public async Task AnExpressionOfAnyLengthAndDepth_MakesItsPathWhole()
        => Assert.Equal(
            new ChildRunAnswer(0, "40001x1 5998x1 3x1 4001x1 1x2000 1x2000 | 59998x1 40001x1 1x2001 1x1 3x1 | 4001x1", ""),
            await ChildRun.MethodAsync(typeof(ScanPathsTests), nameof(LongAndDeep), TestContext.Current.CancellationToken));

    /// <summary>
    /// The child of <see cref="AnExpressionOfAnyLengthAndDepth_MakesItsPathWhole"/>: of what JavaScript's, Python's and
    /// PHP's code make in turn, how long each path's names are and how many times it is made.
    /// </summary>
    internal static string LongAndDeep() => SmallStack.Run(() =>
    {
        const int Length = 20_000;
        const int Depth = 2_000;

        string[] scripts =
        [
            $"path.join({Times("'a', ", Length)}'b')",
            $"path.join({Times("path.dirname(", Depth)}__filename{Times(")", Depth)}, 'b')",
            $"{Times("(", Depth)}'a/' + 'b'{Times(")", Depth)}",
            $"{Times("new URL(", Depth)}'a'{Times(", 'b/c')", Depth)}",
            $"{Times("path.join('z', ", Depth)}'z'{Times(" ? 1 : 2)", Depth)}",
            $"{Times("path.join(", Depth)}'z'{Times(" ? 1 : 2, 'z')", Depth)}",
        ];
        string[] modules =
        [
            $"Path(__file__){Times(".parent", Length)} / 'b'",
            $"Path('a'){Times(".joinpath('a')", Length)}",
            $"Path('c'){Times(".open().joinpath('c')", Depth)}",
            $"'d/' + os{Times(".path", Length)}",
            $"{Times("os.path.dirname(", Depth)}'{Times("e/", Depth)}f'{Times(")", Depth)} + '/g'",
        ];

        return string.Join(
            " | ",
            Counted(Read("src/a.mjs", $"return [{string.Join(", ", scripts)}];")),
            Counted(Read("src/a.py", $"return [{string.Join(", ", modules)}]")),
            Counted(Read("src/a.php", $"return [{Times("'a/' . (", Depth)}'b'{Times(")", Depth)}];")));

        static string Counted(FileExtract extract)
            => string.Join(' ', extract.Paths!.GroupBy(path => (path.Names, path.Within)).Select(made => string.Create(CultureInfo.InvariantCulture, $"{made.Key.Names.Length}x{made.Count()}")));
    });

    /// <summary>What the implementation of the language of <paramref name="path"/> reads of a file whose one function, given <c>i</c> and <c>n</c>, does <paramref name="code"/>; a Dart file has <c>package:path</c> as <c>p</c>.</summary>
    private static FileExtract Read(string path, string code) => path[(path.LastIndexOf('.') + 1)..] switch
    {
        "mjs" => new JavaScriptExtractor().Extract(new CodeFileInput(path, $"import fs from 'fs';\nimport path from 'path';\nexport function made(i, n) {{\n{code}\n}}\n")),
        "py" => new PythonExtractor().Extract(new CodeFileInput(path, $"import os\nfrom pathlib import Path\ndef made(i, n):\n    {code}\n")),
        "php" => new PhpExtractor().Extract(new CodeFileInput(path, $"<?php\nfunction made($i, $n) {{\n{code}\n}}\n")),
        "dart" => new DartExtractor().Extract(new CodeFileInput(path, $"import 'package:path/path.dart' as p;\nvoid made(int i, Directory n) async {{\n{code}\n}}\n")),
        _ => new CppExtractor().Extract(new CodeFileInput(path, $"void made(int i, int n) {{\n{code}\n}}\n")),
    };

    /// <summary>What the code of <paramref name="extract"/> makes, in order.</summary>
    private static string Made(FileExtract extract) => string.Join("; ", (extract.Paths ?? []).Select(Said));

    /// <summary>What <paramref name="path"/> names, after <c>@/</c> where it begins at the file's own directory, and what is read below it.</summary>
    private static string Said(ExtractPath path) => $"{(path.Beside ? "@/" : "")}{path.Names}{(path.Within is { } within ? $" {within}" : "")}";

    /// <summary>The strings of <paramref name="extract"/> that are part of a path, in order.</summary>
    private static string Joined(FileExtract extract)
        => string.Join(' ', (extract.Literals ?? []).Where(literal => literal.Places.Any(place => place.Joined)).Select(literal => literal.Value));

    private static string Times(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

    /// <summary>The characters the references of <paramref name="extract"/> write: each one's name, and its qualifier's where it writes one itself.</summary>
    private static long Writes(FileExtract extract)
        => (extract.References ?? []).Sum(reference => (long)reference.Name.Length + (reference.Qualifier?.Name?.ToString().Length ?? 0));
}
