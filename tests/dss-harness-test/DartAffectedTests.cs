using System.Globalization;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>
/// What Dart's implementation says for a change to be followed to the tests it affects: the paths its code makes, what a
/// runner lists each test by, what runs around one, and where code is found by no name a reference writes.
/// </summary>
public sealed class DartAffectedTests
{
    /// <summary>
    /// A path is what the code joins - by <c>+</c>, side by side, the platform's separators, <c>package:path</c>'s calls,
    /// <c>dart:io</c>'s classes after any prefix, <c>Uri</c> and the members of each that keep a path or climb from it -
    /// in a pattern as in any code, and each text of it is part of it and no name of its own.
    /// </summary>
    [Fact]
    public void APath_IsWhatTheCodeJoins_AndItsTextsAreNoNamesOfTheirOwn()
    {
        var extract = Read("lib/src/loader.dart", """
            import 'dart:io' as io;
            import 'package:path/path.dart' as p;

            Future<String> joined(Directory dir) async {
              final a = p.join('data', 'a', 'a.json');
              final b = 'b/' 'b.json';
              final c = 'c' + io.Platform.pathSeparator + 'cc' + p.separator + 'c.json';
              final d = io.File('d/' + 'd.json').absolute.path;
              final e = new Directory('e/x').parent.path + '/e.json';
              final f = p.normalize('f/../g/g.json');
              final g = p.posix.join(p.dirname('h/h/x.txt'), 'h.json');
              final h = Uri.file('i/i').toFilePath() + '/i.json';
              final i = Platform.script.resolve('../j/j.json');
              final j = dir.uri.resolve('k/k.json');
              return await io.File.fromUri(Uri.directory('l')).resolveSymbolicLinks() + '/l.json';
            }

            bool matched(String name) => switch (name) { 'm/' 'm.json' => true, _ => false };
            String grouped() { return ('n' + '/n') + '/n.json'; }
            """);

        Assert.Equal(
            [
                Path("data/a/a.json", 5), Path("b/b.json", 6), Path("c/cc/c.json", 7), Path("d/d.json", 8), Path("e/e.json", 9), Path("g/g.json", 10),
                Path("h/h/h.json", 11), Path("i/i/i.json", 12), Path("../j/j.json", 13), Path("k/k.json", 14), Path("l/l.json", 15),
                Path("m/m.json", 18, "matched"), Path("n/n/n.json", 19, "grouped"),
            ],
            extract.Paths);
        Assert.Equal(
            [
                ("data", true), ("a", true), ("a.json", true), ("b/", true), ("b.json", true), ("c", true), ("cc", true), ("c.json", true), ("d/", true),
                ("d.json", true), ("e/x", true), ("/e.json", true), ("f/../g/g.json", true), ("h/h/x.txt", true), ("h.json", true), ("i/i", true), ("/i.json", true),
                ("../j/j.json", true), ("k/k.json", true), ("l", true), ("/l.json", true), ("m/", true), ("m.json", true), ("n", true), ("/n", true), ("/n.json", true),
            ],
            Joined(extract));

        static ExtractPath Path(string names, int line, string node = "joined") => new(names, line) { Node = $"dart:lib/src/loader.dart.{node}" };
    }

    /// <summary>
    /// A value the reader does not see - a variable, the program's own folder, the one it runs in - is any folder before
    /// the first name, any names between two, and the rest of a name or every file after the last, in a string's hole as
    /// between two texts; and a path none of whose names is seen is none.
    /// </summary>
    [Fact]
    public void AValueNotSeen_BeforeBetweenAndAfterAPathsNames_IsAnyOfThem()
    {
        var extract = Read("lib/computed.dart", """
            import 'dart:io';
            import 'package:path/path.dart';

            Future<String> computed(String name, Directory dir) async {
              final a = '${dir.path}/schemas/a.json';
              final b = join(Directory.current.path, 'b', 'b.json');
              final c = 'data/' + name + '/c.json';
              final d = 'd/$name.json';
              final e = 'logs/$name';
              final f = File(Platform.script.toFilePath()).parent.path + '/f.json';
              final g = '$name-${dir.path}';
              final h = 'h/' + await named(name) + '/h.json';
              return join(dir.path, name);
            }
            """);

        Assert.Equal(
            [
                Path("schemas/a.json", 5), Path("b/b.json", 6), Path("data", 7, "**/c.json"), Path("d", 8, "**/*.json"), Path("logs", 9, "**"), Path("f.json", 10),
                Path("h", 12, "**/h.json"),
            ],
            extract.Paths);
        Assert.Equal(
            [
                ("/schemas/a.json", true), ("b", true), ("b.json", true), ("data/", true), ("/c.json", true), ("d/", true), (".json", true), ("logs/", true),
                ("/f.json", true), ("-", false), ("h/", true), ("/h.json", true),
            ],
            Joined(extract));

        static ExtractPath Path(string names, int line, string? within = null) => new(names, line) { Node = "dart:lib/computed.dart.computed", Within = within };
    }

    /// <summary>
    /// A folder a <c>Directory</c> lists is everything in it, however it is told to list it, and a pattern a <c>Glob</c> of
    /// <c>package:glob</c>'s looks for is what it matches, wherever it is listed.
    /// </summary>
    [Fact]
    public void AFolderListed_AndAPatternLookedFor_AreWhatTheyHoldAndMatch()
    {
        var extract = Read("test/cases.dart", """
            import 'dart:io';
            import 'package:glob/glob.dart';
            import 'package:path/path.dart' as path;

            void listed(Directory dir) {
              Directory('a').listSync();
              Directory('b/b').list(recursive: true).where((file) => file.path.endsWith('.sql'));
              for (final file in new Directory(path.join('c', 'c')).absolute.listSync(followLinks: false)) {}
              Glob('d/**.yaml').listSync();
              final globs = [Glob('e/*.json'), const Glob('f/f.md')];
              Directory(dir.path + '/g').listSync();
            }
            """);

        Assert.Equal(
            [
                Path("a", 6, "**"), Path("b/b", 7, "**"), Path("c/c", 8, "**"), Path("d", 9, "**/*.yaml"), Path("e", 10, "*.json"), Path("f/f.md", 10, null), Path("g", 11, "**"),
            ],
            extract.Paths);
        Assert.Equal(
            [("a", true), ("b/b", true), (".sql", false), ("c", true), ("c", true), ("d/**.yaml", true), ("e/*.json", true), ("f/f.md", true), ("/g", true)],
            Joined(extract));

        static ExtractPath Path(string names, int line, string? within) => new(names, line) { Node = "dart:test/cases.dart.listed", Within = within };
    }

    /// <summary>
    /// What joins no path makes none, and leaves each text its own: a list's <c>join</c>, a function of another package or
    /// of the file's own, one of <c>package:path</c>'s that gives no path, a class its import hides, an address parsed or
    /// put together, a member of a value that is no path's, and text put together for a reader.
    /// </summary>
    [Fact]
    public void WhatMakesNoPath_LeavesEachTextItsOwn()
    {
        var extract = Read("lib/other.dart", """
            import 'package:glob/glob.dart' hide Glob;
            import 'package:path/path.dart' as p;
            import 'strings.dart' as q;

            void other(List<String> names, Api api) {
              names.join('/');
              join('a', 'b');
              q.join('c', 'd');
              p.basename('e/e.txt');
              Glob('f/*.json');
              Uri.parse('g/g.json');
              api.resolve('h');
              'i'.padLeft(3);
              print('Hello ' + names.first + '!');
              print('http://x/' 'y');
              api.file('j').path;
            }
            """);

        Assert.Null(extract.Paths);
        Assert.Equal(
            ["/", "a", "b", "c", "d", "e/e.txt", "f/*.json", "g/g.json", "h", "i", "Hello ", "!", "http://x/", "y", "j"],
            Joined(extract).Where(literal => !literal.Joined).Select(literal => literal.Value));
        Assert.DoesNotContain(Joined(extract), literal => literal.Joined);
    }

    /// <summary>
    /// A function is <c>package:path</c>'s as the file imports it: past the import's prefix, or alone where an import with
    /// none shows or does not hide it, one of a configuration among them; a part, which imports nothing of its own, may
    /// name it alone and by its usual prefixes; and an export or another package's import gives the file none.
    /// </summary>
    [Theory]
    [InlineData("import 'package:path/path.dart' as p;", "p.join")]
    [InlineData("import 'package:path/path.dart';", "join")]
    [InlineData("import 'package:path/path.dart' show dirname, join;", "join")]
    [InlineData("import 'package:path/path.dart' show dirname;", "")]
    [InlineData("import 'package:path/path.dart' hide dirname;", "join")]
    [InlineData("import 'package:path/path.dart' hide join;", "")]
    [InlineData("import 'package:path/path.dart' hide join; import 'package:path/path.dart' hide dirname;", "join")]
    [InlineData("import 'stub.dart' if (dart.library.io) 'package:path/path.dart' as q;", "q.join")]
    [InlineData("part of 'library.dart';", "join p.join path.join")]
    [InlineData("export 'package:path/path.dart';", "")]
    [InlineData("import 'package:paths/path.dart' as p;", "")]
    public void AFunctionIsPackagePaths_AsTheFileImportsIt(string directives, string known)
        => Assert.Equal(
            known,
            string.Join(' ', ((string[])["join", "p.join", "path.join", "q.join"]).Where(call => Read("lib/a.dart", $"{directives}\nfinal made = {call}('a', 'b');\n").Paths is [{ Names: "a/b" }])));

    /// <summary>
    /// A test <c>main</c> declares is listed by its title, texts side by side one, in the titles of the groups around it,
    /// outermost first - none for one code makes, or that is empty - with its library's tags, its groups' and its own, each
    /// once, and as having cases where a variant, a loop it stands in - past a loop in that too - or one a group of it does
    /// may make several. An argument given by name may stand before the title, and a test that is skipped is listed. A
    /// title's character cut from its pair is no part of what is listed.
    /// </summary>
    [Fact]
    public void ATest_IsListedByItsTitleInItsGroups_WithItsTags()
    {
        const string Text = """
            @Tags(['db', "slow"])
            library;

            import 'package:flutter_test/flutter_test.dart';

            void main() {
              test('adds', () {});
              test(tags: 'fast', 'is ' "joined", () {}, skip: true);
              group('Cart', () {
                test('adds $count rows', () {}, tags: const <String>['rows', 'slow']);
                group('of $kind', () {
                  testWidgets(r'costs $1', (tester) async {}, variant: sizes);
                }, tags: {'kinds'});
                for (final row in rows)
                  test('reads', () {});
                test('after', () {});
              });
              while (more()) {
                group('each', () {
                  test('holds', () {});
                });
              }
              do { for (;;) {} test('once', () {}); } while (more());
              names.forEach((name) => test(name, () {}));
              test('', () {}, tags: tags);
            }
            """;
        var extract = Read("test/cart_test.dart", Text);

        Assert.Equal(
            [
                Row("", null, cases: true),
                Row(".'adds'", "adds"),
                Row(".'is ' \"joined\"", "is joined", tags: "db,slow,fast"),
                Row(".'Cart'.'adds $count rows'", null, "Cart", tags: "db,slow,rows"),
                Row(".'Cart'.'of $kind'.r'costs $1'", "costs $1", "Cart > ?", cases: true, tags: "db,slow,kinds"),
                Row(".'Cart'.'reads'", "reads", "Cart", cases: true),
                Row(".'Cart'.'after'", "after", "Cart"),
                Row(".'each'.'holds'", "holds", "each", cases: true),
                Row(".'once'", "once", cases: true),
                Row(".name", null, cases: true),
                Row(".''", null),
            ],
            RunnerTestRow.Of(extract));
        Assert.Equal(
            ["'Cart'", "'of $kind'", "'each'"],
            extract.Nodes.Where(node => node.Test && node.Listed is null).Select(node => node.Name));
        Assert.Null(extract.Problem("dart", CodeFileText.Lines(Text).Count));
        Assert.Null(Read("test/a_test.dart", "void main() { test('a\\uD83D', () {}, tags: 'b\\uD83D'); }").Problem("dart", 1));

        static RunnerTestRow Row(string id, string? name, string? groups = null, bool cases = false, string tags = "db,slow")
            => new($"dart:test/cart_test.dart.main{id}", CodeTestFrameworks.Dart, name, groups, Cases: cases, Tags: tags);
    }

    /// <summary>
    /// What a file's tags and a group's are is held once, however many tests carry them: by each that adds none - the file's
    /// own test among them - and before what one adds.
    /// </summary>
    [Fact]
    public void AFilesTags_AndAGroups_AreHeldOnce_HoweverManyTestsCarryThem()
    {
        var extract = Read("test/cart_test.dart", """
            @Tags(['db'])
            library;

            void main() {
              test('adds', () {});
              group('Cart', () {
                test('empties', () {}, tags: 'db');
                test('crawls', () {}, tags: 'slow');
              }, tags: 'db');
            }
            """);
        var tags = extract.Nodes.Select(node => node.Listed?.Tags).OfType<CodeTestNames<string>>().ToList();

        Assert.Equal(["db", "db", "db", "db,slow"], tags.Select(each => string.Join(',', each)));
        Assert.Same(tags[0], tags[1]);
        Assert.Same(tags[0], tags[2]);
        Assert.Same(tags[0], tags[3].Before);
    }

    /// <summary>
    /// A file's tags are those <c>package:test</c>'s annotation gives it, past an import's prefix too, and none where the
    /// file says the annotation is another library's: its prefix does, or the import that shows it.
    /// </summary>
    [Theory]
    [InlineData("@Tags(['db'])", "import 'package:test/test.dart';", "db")]
    [InlineData("@t.Tags(['db'])", "import 'package:test/test.dart' as t;", "db")]
    [InlineData("@t.Tags(['db'])", "import 'package:test_api/scaffolding.dart' as t;", "db")]
    [InlineData("@t.Tags(['db'])", "import 'package:flutter_test/flutter_test.dart' as t;", "db")]
    [InlineData("@Tags(['db'])", "import 'package:acme/acme.dart';", "db")]
    [InlineData("@Tags(['db'])", "import 'package:acme/acme.dart' show Tags;", null)]
    [InlineData("@acme.Tags(['db'])", "import 'package:acme/acme.dart' as acme;", null)]
    public void AFilesTags_AreThoseOfPackageTestsAnnotation(string annotation, string directive, string? tags)
        => Assert.Equal(tags, Assert.Single(RunnerTestRow.Of(Read("test/a_test.dart", $"{annotation}\n{directive}\nvoid main() {{}}\n"))).Tags);

    /// <summary>
    /// What the code of a test's description calls is the test's own, in a string's hole too, and a test's word there is a
    /// call like any other: only what stands around the description makes tests. A framework's word given a closure first
    /// has no description, and is a call whose closure is the code it stands in.
    /// </summary>
    [Fact]
    public void ACallInADescription_IsItsTests_AndMakesNone()
    {
        var extract = Read("test/cart_test.dart", """
            void main() {
              test(name('a') + it(() => held()), () { run(); });
              group('of ${kind(test('b', () => kept()))}', () { test('c', () => within()); });
              test(skip: skipped(), 'd', () {});
              group(() { test('e', () => last()); });
            }
            """);

        Assert.Equal(
            [("main", null, null), ("name('a') + it(() => held())", null, null), ("'c'", "c", "?"), ("'d'", "d", null), ("'e'", "e", null)],
            RunnerTestRow.Of(extract).Select(row => (extract.Nodes.Single(node => node.Id == row.Id).Name, row.Name, row.Groups)));
        Assert.Equal(
            [
                ("name('a') + it(() => held())", "name it held run"), ("'of ${kind(test('b', () => kept()))}'", "kind test kept"), ("'c'", "within"), ("'d'", "skipped"), ("main", "group"),
                ("'e'", "last"),
            ],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Calls).GroupBy(reference => reference.From)
                .Select(calls => (extract.Nodes.Single(node => node.Id == calls.Key).Name, string.Join(' ', calls.Select(call => call.Name)))));
    }

    /// <summary>
    /// Tests nested 2,500 deep in one another's descriptions - as the code of each, and as that of a string's hole
    /// in each - are one test, named once by all of that, in a child given a small stack: no text of it is part of another's
    /// name. Of ten thousand calls nested in one another's closures, as no helper's test is written, none is one, and none is
    /// spelled out, which would write some gigabytes: reading them all writes 31 megabytes, 3.2 kilobytes a closure at
    /// every count measured - less than 64.
    /// </summary>
    [Fact]
    public async Task TestsInDescriptions_AndCallsInClosures_AreNamedOnce_HoweverDeepTheyNest()
        => Assert.Equal(new ChildRunAnswer(0, "2 2499 2 2499 1 10000 True", ""), await ChildRun.MethodAsync(typeof(DartAffectedTests), nameof(DeepDescriptions), TestContext.Current.CancellationToken));

    /// <summary>
    /// The child of <see cref="TestsInDescriptions_AndCallsInClosures_AreNamedOnce_HoweverDeepTheyNest"/>: of the tests
    /// nested as code, of those nested in holes and of the calls in closures in turn, how many nodes there are and how many
    /// calls; and whether reading the last allocated less than 64 megabytes (31 measured).
    /// </summary>
    internal static string DeepDescriptions() => SmallStack.Run(() =>
    {
        const int Deep = 2_500;

        var code = Read("test/a.dart", "void main() { " + string.Concat(Enumerable.Repeat("test(", Deep)) + "'a'" + new string(')', Deep) + "; }");
        var holes = Read("test/b.dart", "void main() { " + string.Concat(Enumerable.Repeat("test('${", Deep)) + "a" + string.Concat(Enumerable.Repeat("}')", Deep)) + "; }");
        var before = GC.GetAllocatedBytesForCurrentThread();
        var closures = Read("test/c.dart", "void main() { " + string.Concat(Enumerable.Repeat("a(() { ", Deep * 4)) + string.Concat(Enumerable.Repeat("}); ", Deep * 4)) + "}");
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        return string.Create(CultureInfo.InvariantCulture, $"{Counts(code)} {Counts(holes)} {Counts(closures)} {allocated < 64 * 1024 * 1024}");

        static string Counts(FileExtract extract)
            => string.Create(CultureInfo.InvariantCulture, $"{extract.Nodes.Count} {extract.References.Count(reference => reference.Kind == CodeEdgeKinds.Calls)}");
    });

    /// <summary>
    /// A directive whose URI names nothing - one that is blank, whatever the directive - is an import of no file, the
    /// file's declarations are read, and its extract is a sound one.
    /// </summary>
    [Theory]
    [InlineData("import ' ';")]
    [InlineData("import ' ' if (dart.library.io) 'b.dart' as b;")]
    [InlineData("export '\\t';")]
    [InlineData("part ' ';")]
    [InlineData("part of ' ';")]
    public void ADirective_OfABlankUri_IsNoImport(string directive)
    {
        var text = $"{directive}\nvoid f() {{}}\n";
        var extract = Read("lib/a.dart", text);

        Assert.Empty(extract.Imports);
        Assert.Equal(["dart:lib/a.dart.f"], extract.Nodes.Select(node => node.Id.Whole()));
        Assert.Null(extract.Problem("dart", CodeFileText.Lines(text).Count));
    }

    /// <summary>
    /// The URI a directive names is whole text - a character its escape cuts from its pair is the replacement character -
    /// and so is the scope a part is put in by one; and a configuration's that is blank stands in for nothing.
    /// </summary>
    [Fact]
    public void ADirectivesUri_IsWholeText()
    {
        const char Replacement = (char)0xFFFD;
        const string Library = "import 'a\\uD83D.dart' if (dart.library.io) 'b\\uD83D.dart' if (dart.library.html) ' ';\nexport 'c\\uD83D.dart';\npart 'd\\uD83D.dart';\n";
        const string Part = "part of 'f\\uD83D.dart';\nvoid g() {}\n";
        var library = Read("lib/a.dart", Library);
        var part = Read("lib/e.dart", Part);

        Assert.Equal([$"a{Replacement}.dart", $"b{Replacement}.dart", $"c{Replacement}.dart", $"d{Replacement}.dart"], library.Imports.Select(import => import.Target));
        Assert.Null(library.Problem("dart", CodeFileText.Lines(Library).Count));
        Assert.Equal([$"f{Replacement}.dart"], part.Imports.Select(import => import.Target));
        Assert.Equal([$"dart:lib/f{Replacement}.dart.g"], part.Nodes.Select(node => node.Id.Whole()));
        Assert.Null(part.Problem("dart", CodeFileText.Lines(Part).Count));
    }

    /// <summary>
    /// An import costs the names it hides itself, however many the file's other imports of its library hide: what is hidden
    /// is what every one of them hides. Ten thousand such imports, hiding two names beside another import's hundred
    /// thousand, allocate 5.7 megabytes - 592 bytes an import, measured.
    /// </summary>
    [Fact]
    public void AnImport_CostsTheNamesItHidesItself()
    {
        var library = new DartImportedLibrary(["package:path/"], []);
        string[] from = ["src/path.dart", "package:path/path.dart"];
        string[] hide = ["n1", "other"];

        Assert.False(library.Import(["src/path.dart"], null, null, null));
        Assert.True(library.Import(from, null, null, [.. Enumerable.Range(0, 100_000).Select(number => string.Create(CultureInfo.InvariantCulture, $"n{number}"))]));

        var before = GC.GetAllocatedBytesForCurrentThread();

        for (var count = 0; count < 10_000; count++)
        {
            library.Import(from, null, null, hide);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Null(library.Named(["n1"]));
        Assert.Equal(["n2"], library.Named(["n2"]));
        Assert.Equal(["other"], library.Named(["other"]));
        Assert.True(allocated < 16 * 1024 * 1024, $"it allocated {allocated} bytes");
    }

    /// <summary>
    /// The declarations of a body that leaves out what ends each are each read up to the next, inferred or typed, in work
    /// linear in how many they are - the tokens looked at - where reading each to the block's end would read the later
    /// declarators of all that follow it again; and the declarators of one statement each have their value read alone,
    /// never on to the statement's end, so many of them are read in work linear in how many they are too. Each later
    /// declarator is still its declaration's local, no use, and the last one's value still says its type.
    /// </summary>
    [Fact]
    public void DeclarationsOfABodyLeftOpen_AreEachReadUpToTheNext()
    {
        // Each two declarations alike, one inferred and one typed, so each two cost alike.
        static string Text(int twos)
            => "void f() { " + string.Concat(Enumerable.Range(0, 2 * twos).Select(at => string.Create(CultureInfo.InvariantCulture, $"{(at % 2 == 0 ? "var" : "int")} a{at} = 0, b{at} = 0 ")))
                + "var a = 0, b = Model(); b.run(); }\n";
        static string Statement(int many) => "void f() { var " + string.Join(", ", Enumerable.Range(0, many).Select(at => string.Create(CultureInfo.InvariantCulture, $"a{at} = Model()"))) + "; a0.run(); }\n";

        LinearWork.Holds(twos => () => Read("lib/many.dart", Text(twos)), 100);
        LinearWork.Holds(many => () => Read("lib/one.dart", Statement(many)), 200);

        var extract = Read("lib/many.dart", Text(100));
        Assert.DoesNotContain(extract.References, reference => reference.Kind == CodeEdgeKinds.Uses);
        Assert.Equal(
            [(CodeQualifierKinds.Type, "Model")],
            extract.References.Where(reference => reference is { Kind: CodeEdgeKinds.Calls, Name: "run" }).Select(reference => (reference.Qualifier?.Kind, extract.Written(reference.Qualifier))));
    }

    /// <summary>
    /// No value is made of an abstract or a sealed class itself, of a mixin or of an extension; and one may be of any other
    /// type: a class that says only what may be built on it, a mixin class, an enum, an extension type, an alias.
    /// </summary>
    [Fact]
    public void ATypeNoValueIsMadeOf_SaysSo()
    {
        var extract = Read("lib/types.dart", """
            class Plain {}
            base class Built {}
            interface class Shown {}
            final class Last {}
            mixin class Both {}
            abstract class Made { factory Made() => Plain(); }
            abstract interface class Contract {}
            abstract mixin class Mixed {}
            sealed class Shape {}
            mixin Adds {}
            base mixin Keeps {}
            extension Sums on int {}
            extension type Id(int value) {}
            enum Kind { one }
            typedef Alias = Plain;
            class Joined = Plain with Adds;
            abstract class Unjoined = Plain with Adds;
            """);

        Assert.Equal(
            [
                ("Plain", false), ("Built", false), ("Shown", false), ("Last", false), ("Both", false), ("Made", true), ("Contract", true), ("Mixed", true), ("Shape", true),
                ("Adds", true), ("Keeps", true), ("Sums", true), ("Id", false), ("Kind", false), ("Alias", false), ("Joined", false), ("Unjoined", true),
            ],
            extract.Nodes.Where(node => node.Kind == CodeNodeKinds.Type).Select(node => (node.Name, node.Unmade)));
    }

    /// <summary>
    /// A word of one library's is a test as the file imports that library, and every framework's own words are through a
    /// prefix of one too, the types it is given its own; a word the file does not import so, and a member of a value, are
    /// calls.
    /// </summary>
    [Fact]
    public void ATestLibrarysWord_IsATestAsTheFileImportsIt()
    {
        var extract = Read("lib/checks_test.dart", """
            import 'package:bloc_test/bloc_test.dart';
            import 'package:golden_toolkit/golden_toolkit.dart' as golden;
            import 'package:test/test.dart' as t;

            void main() {
              blocTest<Cart, int>('emits', build: () => Cart(), act: (cart) => cart.add());
              golden.testGoldens('paints', (tester) async { paint(); });
              t.group('Cart', () { t.test('empties', () { empty(); }); });
              testGoldens('plain', run);
              cart.test('other', run);
            }
            """);

        Assert.Equal(
            [Row("", null, cases: true), Row(".'emits'", "emits"), Row(".'paints'", "paints"), Row(".'Cart'.'empties'", "empties", "Cart")],
            RunnerTestRow.Of(extract));
        Assert.Equal(
            [(".'emits'", "Cart"), (".'emits'", "add"), (".'paints'", "paint"), (".'Cart'.'empties'", "empty"), ("", "testGoldens"), ("", "test")],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Calls).Select(reference => (reference.From.Whole()["dart:lib/checks_test.dart.main".Length..], reference.Name)));
        Assert.Equal(
            [("dart:lib/checks_test.dart.main.'emits'", "Cart")],
            extract.References.Where(reference => reference is { Kind: CodeEdgeKinds.References, Probe: false }).Select(reference => (reference.From.Whole(), reference.Name)));

        // A file that imports a framework is a test file, wherever it stands, and one that exports it is not.
        Assert.Equal(["check", "'a'"], Read("lib/checks.dart", "import 'package:test/test.dart' show test;\nvoid check() { test('a', () {}); }\n").Nodes.Select(node => node.Name));
        Assert.Equal(["check"], Read("lib/checks.dart", "export 'package:test/test.dart' show test;\nvoid check() { test('a', () {}); }\n").Nodes.Select(node => node.Name));

        static RunnerTestRow Row(string id, string? name, string? groups = null, bool cases = false)
            => new($"dart:lib/checks_test.dart.main{id}", CodeTestFrameworks.Dart, name, groups, Cases: cases);
    }

    /// <summary>
    /// A name written - an assignment, a compound one, an increment before it or after it, a cascade's section - is its
    /// setter's use too (<c>count=</c>), of the same receiver, beside the use of its name a getter answers, and so is a
    /// top-level one: what a setter does is reached from the code that writes it. A read, a comparison and a name a chain
    /// goes on past write nothing, and an operator is read as Dart reads it, the longest one written without a space
    /// (<c>count+++size</c> increments <c>count</c>, not <c>size</c>, and <c>count - -1</c> decrements nothing).
    /// </summary>
    [Fact]
    public void AWrite_IsItsSettersUse()
    {
        var extract = Read("lib/use.dart", """
            void go(Cart cart) {
              cart.count = 3;
              cart.count += 1;
              cart.count++;
              ++cart.count;
              cart..count = 2;
              total = 4;
              print(cart.count);
              if (cart.count == 1) {}
              ++shop.cart.count;
              print(cart.count+++size);
              cart.count~/=2;
              print(cart.count - -1);
            }
            """);

        Assert.Equal(
            [
                ("count", 2, "type Cart"), ("count=", 2, "type Cart"), ("count", 3, "type Cart"), ("count=", 3, "type Cart"), ("count", 4, "type Cart"), ("count=", 4, "type Cart"),
                ("count", 5, "type Cart"), ("count=", 5, "type Cart"), ("count", 6, "type Cart"), ("count=", 6, "type Cart"), ("total", 7, ""), ("total=", 7, ""),
                ("count", 8, "type Cart"), ("count", 9, "type Cart"), ("shop", 10, ""), ("cart", 10, "value shop"), ("count", 10, "value shop.cart"), ("count=", 10, "value shop.cart"),
                ("count", 11, "type Cart"), ("count=", 11, "type Cart"), ("size", 11, ""), ("count", 12, "type Cart"), ("count=", 12, "type Cart"),
                ("count", 13, "type Cart"),
            ],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Uses).Select(reference => (reference.Name, reference.Line, $"{reference.Qualifier?.Kind} {extract.Written(reference.Qualifier)}".Trim())));
    }

    /// <summary>
    /// A test a function declares, or a function inside <c>main</c>, is run where that is called, in groups the text does
    /// not write around it: it is listed by its name and the groups written around it there, then one code makes - the
    /// caller's - with its tags, and a test written in a group of such a function by that group's. One of another function
    /// than <c>main</c>, and a group of its own, refers to it, and is reached from it - and is run with it, so what reaches
    /// the test leads on to that function and to whatever calls it.
    /// </summary>
    [Fact]
    public void ATestAnotherFunctionDeclares_IsListedInTheGroupsItsCallerMakes_AndRefersToIt()
    {
        const string Text = """
            import 'package:test/test.dart';

            void checksCart(Cart cart) {
              test('adds', () { cart.add(); }, tags: 'cart');
              group('Cart', () {
                test('empties', () {});
              });
            }

            void main() {
              void inner() {
                void innermost() { test('innermost', () {}); }
                test('inner', () {});
              }
              void arrow() => test('arrow', () {});
              test('outer', () {});
              group('G', () {
                inner();
                checksCart(Cart());
              });
            }
            """;
        var extract = Read("lib/testing.dart", Text);

        Assert.Equal(
            [
                Row("checksCart.'adds'", "adds", "?", tags: "cart"), Row("checksCart.'Cart'.'empties'", "empties", "? > Cart"), Row("main", null, cases: true),
                Row("main.'innermost'", "innermost", "?"), Row("main.'inner'", "inner", "?"), Row("main.'arrow'", "arrow", "?"), Row("main.'outer'", "outer"),
            ],
            RunnerTestRow.Of(extract));
        Assert.Equal(
            [
                ("dart:lib/testing.dart.checksCart.'Cart'", "dart:lib/testing.dart.checksCart", 5, CodeConfidences.Exact),
                ("dart:lib/testing.dart.checksCart.'Cart'.'empties'", "dart:lib/testing.dart.checksCart", 6, CodeConfidences.Exact),
                ("dart:lib/testing.dart.checksCart.'adds'", "dart:lib/testing.dart.checksCart", 4, CodeConfidences.Exact),
            ],
            Link(("lib/testing.dart", Text)).Edges.Where(edge => edge.Kind == CodeEdgeKinds.References)
                .Select(edge => (edge.From, edge.To, edge.Line, edge.Confidence)).OrderBy(edge => edge.From, StringComparer.Ordinal));
        Assert.Equal(
            ["dart:lib/testing.dart.checksCart.'adds'", "dart:lib/testing.dart.checksCart.'Cart'", "dart:lib/testing.dart.checksCart.'Cart'.'empties'"],
            extract.Nodes.Where(node => node.WithHolder).Select(node => node.Id.Whole()));

        static RunnerTestRow Row(string id, string? name, string? groups = null, bool cases = false, string? tags = null)
            => new($"dart:lib/testing.dart.{id}", CodeTestFrameworks.Dart, name, groups, Cases: cases, Tags: tags);
    }

    /// <summary>
    /// A test a closure kept in a variable makes - its body a block or an arrow - runs where the closure is called, as one a
    /// local function makes: listed in groups its caller makes, never as though <c>main</c>'s own code made it; one a closure
    /// handed to a group makes is that group's.
    /// </summary>
    [Fact]
    public void ATestAKeptClosureMakes_IsListedInTheGroupsItsCallerMakes()
    {
        var rows = RunnerTestRow.Of(Read("lib/testing.dart", """
            import 'package:test/test.dart';

            void main() {
              final check = () {
                test('kept', () {});
              };
              var later = () => test('arrow', () {});
              group('G', () {
                check();
                later();
                test('in group', () {});
              });
            }
            """));

        Assert.Contains(Row("main.'kept'", "kept", "?"), rows);
        Assert.Contains(Row("main.'arrow'", "arrow", "?"), rows);
        Assert.Contains(Row("main.'G'.'in group'", "in group", "G"), rows);

        static RunnerTestRow Row(string id, string? name, string? groups = null)
            => new($"dart:lib/testing.dart.{id}", CodeTestFrameworks.Dart, name, groups);
    }

    /// <summary>
    /// <c>main</c> is a test that is its whole file, by whatever names a runner lists what its code declares: of a file
    /// whose name a runner looks for, one that declares no test itself among them, and of any other test file in which it
    /// declares one. No other function is, nor a method of its name, nor the <c>main</c> of a program.
    /// </summary>
    [Fact]
    public void Main_IsTheTestItsWholeFileIs()
    {
        Assert.Equal(
            [new RunnerTestRow("dart:test/a_test.dart.main", CodeTestFrameworks.Dart, null, Cases: true, Tags: "db")],
            RunnerTestRow.Of(Read("test/a_test.dart", "@Tags(['db'])\nimport 'all.dart';\nvoid main() => runAll();\nvoid other() {}\nclass Main { void main() {} }\n")));
        Assert.Equal(["main", "'a'"], Tests("test/all.dart", "void main() { test('a', () {}); }"));
        Assert.Equal(["main"], Tests("test/all.dart", "void main() { group('a', () {}); }"));
        Assert.Empty(Tests("test/all.dart", "void main() { runAll(); }"));
        Assert.Empty(Tests("bin/main.dart", "void main() { test('a', () {}); }"));

        static IEnumerable<string> Tests(string path, string text) => Read(path, text).Nodes.Where(node => node.Listed is not null).Select(node => node.Name);
    }

    /// <summary>
    /// What is done around tests has no node of its own: in a group it is the group's code, which holds exactly the tests
    /// it is done to, and outside one it is <c>main</c>'s, the whole file's.
    /// </summary>
    [Fact]
    public void WhatRunsAroundTests_IsTheCodeOfWhatHoldsThem()
    {
        var extract = Read("test/cart_test.dart", """
            void main() {
              setUpAll(() => open());
              group('Cart', () {
                setUp(() { fill(); });
                tearDown(clear);
                group('empty', () { setUp(() => drop()); test('a', () {}); });
                test('b', () { add(); });
              });
              tearDownAll(() => close());
            }
            """);

        Assert.Equal(
            [("main", null), ("'Cart'", "main"), ("'empty'", "'Cart'"), ("'a'", "'empty'"), ("'b'", "'Cart'")],
            extract.Nodes.Select(node => (node.Name, NameOf(node.Parent))));
        Assert.Equal(
            [
                ("main", "setUpAll"), ("main", "open"), ("'Cart'", "setUp"), ("'Cart'", "fill"), ("'Cart'", "tearDown"), ("'Cart'", "clear"),
                ("'empty'", "setUp"), ("'empty'", "drop"), ("'b'", "add"), ("main", "tearDownAll"), ("main", "close"),
            ],
            extract.References.Where(reference => reference.Kind is CodeEdgeKinds.Calls or CodeEdgeKinds.Uses).Select(reference => (NameOf(reference.From), reference.Name)));

        string? NameOf(QualifiedName? id) => extract.Nodes.SingleOrDefault(node => node.Id == id)?.Name;
    }

    /// <summary>
    /// A statement of <c>main</c>'s own code or a group's that calls a function with a text and a closure is a test of a
    /// helper's: in its groups by no name, with its tags, the helper's call and its arguments its own code. Not where the
    /// call gives a value, in a string's hole too, where what it calls is a type or a member, where it is given no text
    /// first or no closure, nor in a test's own code or another function's, which the tests may call.
    /// </summary>
    [Fact]
    public void AHelpersCall_IsATest_WhereItIsAStatementGivenATextAndAClosure()
    {
        const string Text = """
            import 'package:patrol/patrol.dart' as p;

            void main() {
              testCart('adds', (cart) { cart.add(); });
              group('Cart', () {
                p.patrolTest('opens', tags: 'e2e', (tester) async { open(); });
                for (final row in rows) testCart('reads $row', body: () => read());
                final made = build('made', () {});
                Fake('fake', () {});
                cart.putIfAbsent('put', () => 1);
                testCart('named', named);
                testCart(title, () {});
                testCart(() {}, 'late');
                print('${format('shown', () => 1)}');
              });
              test('whole', () { retry('inside', () {}); });
            }

            void helper() { retry('outside', () {}); }
            """;
        var extract = Read("test/cart_test.dart", Text);

        Assert.Equal(
            [
                Row("", null, cases: true), Row(".'adds'", null, cases: true), Row(".'Cart'.'opens'", null, "Cart", cases: true, tags: "e2e"),
                Row(".'Cart'.'reads $row'", null, "Cart", cases: true), Row(".'whole'", "whole"),
            ],
            RunnerTestRow.Of(extract));
        Assert.Equal(
            [
                ("main.'adds'", "testCart", null), ("main.'adds'", "add", "value"), ("main.'Cart'.'opens'", "patrolTest", "prefix p"), ("main.'Cart'.'opens'", "open", null),
                ("main.'Cart'.'reads $row'", "testCart", null), ("main.'Cart'.'reads $row'", "read", null), ("main.'Cart'", "build", null), ("main.'Cart'", "Fake", null),
                ("main.'Cart'", "putIfAbsent", "value"), ("main.'Cart'", "testCart", null), ("main.'Cart'", "testCart", null), ("main.'Cart'", "testCart", null),
                ("main.'Cart'", "print", null), ("main.'Cart'", "format", null), ("main.'whole'", "retry", null), ("helper", "retry", null),
            ],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Calls).Select(reference => (
                reference.From.Whole()["dart:test/cart_test.dart.".Length..],
                reference.Name,
                reference.Qualifier is { } qualifier ? $"{qualifier.Kind} {extract.Written(qualifier)}".Trim() : null)));
        Assert.Null(extract.Problem("dart", CodeFileText.Lines(Text).Count));

        static RunnerTestRow Row(string id, string? name, string? groups = null, bool cases = false, string? tags = null)
            => new($"dart:test/cart_test.dart.main{id}", CodeTestFrameworks.Dart, name, groups, Cases: cases, Tags: tags);
    }

    /// <summary>
    /// Linked: the <c>main</c> of each test file refers to the <c>testExecutable</c> of the nearest
    /// <c>flutter_test_config.dart</c> above it, which Flutter runs around it, and to none of another name's file nor of one
    /// further up - whatever the code's own calls of those names link to - and a test file with none above it shows no limit.
    /// </summary>
    [Fact]
    public void Linked_ATestFilesMain_RefersToTheNearestConfigurationAboveIt()
    {
        var linked = Link(
            ("test/flutter_test_config.dart", "Future<void> testExecutable(Future<void> Function() testMain) async { await load(); }\nvoid other() {}\n"),
            ("test/app_test.dart", "void main() { testExecutable(); other(); }\n"),
            ("test/widgets/flutter_test_config.dart", "void testExecutable(void Function() testMain) {}\n"),
            ("test/widgets/cart_test.dart", "void main() {}\n"),
            ("integration_test/app_test.dart", "void main() {}\n"),
            ("test/widgets/config.dart", "void testExecutable() {}\n"));

        Assert.Equal(
            [
                ("dart:test/app_test.dart.main", "dart:test/flutter_test_config.dart.testExecutable", CodeEdgeKinds.References, 1, CodeConfidences.Exact),
                ("dart:test/widgets/cart_test.dart.main", "dart:test/widgets/flutter_test_config.dart.testExecutable", CodeEdgeKinds.References, 1, CodeConfidences.Exact),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.References)
                .Select(edge => (edge.From, edge.To, edge.Kind, edge.Line, edge.Confidence)).OrderBy(edge => edge.From, StringComparer.Ordinal));
        Assert.DoesNotContain(linked.Signs, sign => sign.Value.Contains(CodeGraphLimit.UnprovidedFixture));
    }

    /// <summary>
    /// What is called with no name of it written runs with its type: the unnamed constructor, the value a value's own
    /// field is declared with, an operator, the members Dart or its libraries call on any value, and what is marked an
    /// override, which a framework calls on what is made. A named constructor, a static member, a field given its value
    /// by a constructor, a late one, a variable and a member of any other name are reached by their names alone.
    /// </summary>
    [Fact]
    public void WhatRunsWithItsType_SaysSo()
    {
        var extract = Read("lib/cart.dart", """
            class Cart extends State<CartView> {
              Cart(this.a);
              Cart.named(this.a);
              factory Cart.of(int a) => Cart(a);
              final int a;
              @override
              final int b = 0;
              late final int c = 1;
              static int d = 1;
              @override
              Widget build(BuildContext context) => const Text('x');
              @override
              int get total => 0;
              void dispose() {}
              Cart operator +(Cart other) => this;
              void call() {}
              Map<String, int> toJson() => {};
              static String toString() => '';
              int get hashCode => 1;
            }
            class Plain { factory Plain() => make(); }
            extension type Meters(int value) {}
            extension type Feet.of(int value) {}
            extension Sums on Cart { Cart operator -(Cart other) => this; }
            void toJson() {}
            int e = 1;
            """);

        Assert.Equal(
            ["Cart.new", "Cart.b", "Cart.build", "Cart.total", "Cart.operator+", "Cart.call", "Cart.toJson", "Cart.hashCode", "Plain.new", "Meters.new", "Sums.operator-"],
            extract.Nodes.Where(node => node.WithHolder).Select(node => node.Id.Whole()["dart:lib/cart.dart.".Length..]));
    }

    /// <summary>
    /// A type, a function, a method or a constructor an annotation marks is found by code that does not name it; but not
    /// where each of its annotations only describes it - Dart's own, past a prefix too, or one that tells the compiler how
    /// to compile it - as the one that keeps what the platform calls does not; nor is a field, or <c>main</c>.
    /// </summary>
    [Fact]
    public void AnAnnotationThatHandsADeclarationOn_SaysItIsFound_AndOneThatDescribesItDoesNot()
    {
        var extract = Read("lib/order.dart", """
            import 'package:meta/meta.dart' as meta;

            @immutable
            @JsonSerializable()
            class Order {
              @override
              @meta.protected
              void described() {}
              @Deprecated('old')
              @visibleForTesting
              void old() {}
              @Route.get('/orders')
              void served() {}
              @factoryMethod
              Order.made();
              @JsonKey(name: 'id')
              final int id = 0;
            }
            @meta.sealed
            class Plain {}
            @riverpod
            int total() => 0;
            @pragma('vm:entry-point')
            void background() {}
            @pragma('vm:prefer-inline', true)
            void inlined() {}
            @pragma
            void odd() {}
            @GenerateMocks([Order])
            void main() {}
            enum Kind { @Named('a') one }
            """);

        Assert.Equal(
            ["Order", "Order.served", "Order.made", "total", "background"],
            extract.Nodes.Where(node => node.Found).Select(node => node.Id.Whole()["dart:lib/order.dart.".Length..]));
    }

    /// <summary>
    /// An annotation that only describes is the one its library gives - <c>dart:core</c>, <c>package:meta</c>,
    /// <c>package:test</c> or one that gives theirs - by what it is of, whatever constructor or constant of it is named: one
    /// of its name is not where the file says it is another library's, by its prefix or the import that shows it, nor is one
    /// of another type that names a constructor so. A name an import hides is none it shows, and one of a prefix the file
    /// does not import by, as a part names one, is told by itself.
    /// </summary>
    [Fact]
    public void AnAnnotation_IsItsLibrarys_ByWhatTheFileImports()
    {
        var extract = Read("lib/order.dart", """
            import 'package:acme/acme.dart' as acme;
            import 'package:acme/marks.dart' show Retry, Skip hide Skip;
            import 'package:acme/more.dart' as more show Timeout;
            import 'dart:core' as core;
            import 'package:flutter/foundation.dart' as f;
            import 'package:test/test.dart' as t show Timeout;
            import 'src/marks.dart' show protected;

            @Retry(2)
            void retried() {}
            @acme.Timeout(5)
            void timed() {}
            @protected
            void guarded() {}
            @Validator.required()
            void validated() {}
            @acme.Validator.required()
            void valid() {}
            @Skip()
            void skipped() {}
            @f.immutable
            void fixed() {}
            @t.Timeout.factor(2)
            void slow() {}
            @Timeout.none
            void slower() {}
            @meta.visibleForTesting
            void seen() {}
            @meta.Deprecated('')
            void old() {}
            @core.Deprecated('')
            void older() {}
            """);

        Assert.Equal(["retried", "timed", "guarded", "validated", "valid"], extract.Nodes.Where(node => node.Found).Select(node => node.Name));
    }

    /// <summary>
    /// What finds declarations while it runs is marked as such - <c>dart:mirrors</c> as the file imports it, and the
    /// program <c>Isolate.spawnUri</c> runs - and nothing else of those names is.
    /// </summary>
    [Fact]
    public void WhatFindsADeclarationWhileItRuns_IsMarkedAsFindingIt()
    {
        var extract = Read("lib/find.dart", """
            import 'dart:isolate';
            import 'dart:mirrors' as m;

            void find(Object o, Uri uri) {
              m.reflect(o);
              m.currentMirrorSystem();
              Isolate.spawnUri(uri, [], null);
              reflect(o);
              o.reflect(o);
              Isolate.spawn(run, o);
              Pool.spawnUri(uri);
            }
            """);
        var shown = Read("lib/shown.dart", "import 'dart:mirrors' show reflectClass;\nfinal a = reflectClass(A);\nfinal b = reflectType(A);\n");

        Assert.Equal(
            [
                new ExtractDynamic(5, "reflect of dart:mirrors, which looks into what is declared", DartReading.Reflection) { Reflects = true },
                new ExtractDynamic(6, "currentMirrorSystem of dart:mirrors, which looks into what is declared", DartReading.Reflection) { Reflects = true },
                new ExtractDynamic(7, "Isolate.spawnUri, which runs the program an address names", DartReading.Reflection) { Reflects = true },
            ],
            extract.Dynamic);
        Assert.Equal([new ExtractDynamic(2, "reflectClass of dart:mirrors, which looks into what is declared", DartReading.Reflection) { Reflects = true }], shown.Dynamic);
        CodeGraphContract.Signed(new DartExtractor(), extract, "lib/find.dart");
    }

    /// <summary>
    /// What is passed over is marked unread, once a line - an augmentation, and a declaration written in no way the reader
    /// knows, as a stray closing bracket is - and so is what a text left open takes in; what stands around them is read.
    /// </summary>
    [Fact]
    public void WhatIsPassedOver_AndWhatATextLeftOpenTakesIn_AreMarkedUnread()
    {
        var extract = Read("lib/c.dart", """
            augment class Cart {
              void added() { hidden(); }
            }
            augment void top() {}
            class Point(int x);
            extension type Id(int x);
            extension Sums on Point;
            class Cart {
              int total => 1;
              void add() { count(); }
            }
            } }
            void last() {}
            """);
        var brackets = Read("lib/a.dart", "void f() {\n  g(h([\n");
        var text = Read("lib/b.dart", "final a = 'open;\nvoid f() {}\n");

        Assert.Equal(
            [
                (1, "an augmentation, passed over with its body"), (4, "an augmentation, passed over with its body"), .. ((int[])[5, 6, 7, 9, 12])
                    .Select(line => (line, "a declaration written in no way this reads, passed over with its body")),
            ],
            extract.Dynamic.Select(dynamic => (dynamic.Line, dynamic.Why)));
        Assert.All(extract.Dynamic, dynamic => Assert.Equal((DartReading.PassedOver, true, false), (dynamic.Kind, dynamic.Unread, dynamic.Reflects)));
        Assert.Equal(["Cart", "add", "last"], extract.Nodes.Select(node => node.Name));
        Assert.Equal(["count"], extract.References.Select(reference => reference.Name));
        Assert.Equal(
            [
                new ExtractDynamic(1, "a bracket that never closes: what follows it is read as held in it", DartReading.Unclosed) { Unread = true },
                new ExtractDynamic(2, "a bracket that never closes: what follows it is read as held in it", DartReading.Unclosed) { Unread = true },
            ],
            brackets.Dynamic);
        Assert.Equal([new ExtractDynamic(1, "a string that never closes: what follows its quote is read as its text", DartReading.Unclosed) { Unread = true }], text.Dynamic);
        CodeGraphContract.Signed(new DartExtractor(), extract, "lib/c.dart");
        CodeGraphContract.Signed(new DartExtractor(), text, "lib/b.dart");
    }

    /// <summary>
    /// A hundred thousand texts joined in one path, and as many loops each in the one before, are each read in work linear
    /// in their length - each token scanned and each name of the path joined a counted step (<see cref="LinearWork.Holds"/>),
    /// never by a clock - in a child given a small stack: the texts are one path, and the test in the loops has cases.
    /// </summary>
    [Fact]
    public async Task ALongPath_AndADeepLoop_NeverOverflowNorCrawl()
        => Assert.Equal(new ChildRunAnswer(0, "1 100001 main True in True after False", ""), await ChildRun.MethodAsync(typeof(DartAffectedTests), nameof(LongPathAndDeepLoop), TestContext.Current.CancellationToken));

    /// <summary>
    /// The child of <see cref="ALongPath_AndADeepLoop_NeverOverflowNorCrawl"/>: how many paths the texts make and how many
    /// texts are part of one, then each test listed and whether it has cases.
    /// </summary>
    internal static string LongPathAndDeepLoop() => SmallStack.Run(() =>
    {
        static (FileExtract Path, FileExtract Loop) Both(int length)
            => (Read("lib/a.dart", "final a = 'a'" + string.Concat(Enumerable.Repeat(" + '/b'", length)) + ";"),
                Read("test/a_test.dart", "void main() { " + string.Concat(Enumerable.Repeat("for (;;) ", length)) + "test('in', () {}); test('after', () {}); }"));

        LinearWork.Holds(length => () => Both(length), 2_000, "a long path and a deep loop");

        const int Long = 100_000;
        var (path, loop) = Both(Long);

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{path.Paths?.Count} {Joined(path).Count(literal => literal.Joined)} {string.Join(' ', RunnerTestRow.Of(loop).Select(row => $"{row.Name ?? "main"} {row.Cases}"))}");
    });

    /// <summary>Dart's help says it reads paths and what a runner lists a test by, and every kind of mark it makes is one limit's sign.</summary>
    [Fact]
    public void ItsHelp_SaysItReadsPathsAndTests_AndNamesEachLimit()
    {
        var help = new DartExtractor().Help;

        Assert.Equal(5, new DartExtractor().Version);
        Assert.Contains("each path the code makes of them", help.Reads, StringComparison.Ordinal);
        Assert.Contains("what a runner lists each test by", help.Reads, StringComparison.Ordinal);
        Assert.Equal(
            [
                "inferred-types", "extension-members", "function-values", "reflection", "configurable-imports", "part-of-name", "local-functions", "computed-paths", "other-patterns",
                "package-files", "test-names", "test-helpers", "framework-calls", "builder-code", "passed-over", "unclosed",
            ],
            help.DoesNotSee.Select(limit => limit.Name));
        Assert.Equal(
            [
                (DartReading.DynamicValue, "inferred-types"), (DartReading.FunctionValue, "function-values"), (DartReading.Reflection, "reflection"),
                (DartReading.PassedOver, "passed-over"), (DartReading.Unclosed, "unclosed"),
            ],
            ((string[])[DartReading.DynamicValue, DartReading.FunctionValue, DartReading.Reflection, DartReading.PassedOver, DartReading.Unclosed])
                .Select(sign => (sign, Assert.Single(help.DoesNotSee, limit => limit.Signs.Contains(sign)).Name)));
    }

    private static FileExtract Read(string path, string text) => new DartExtractor().Extract(new CodeFileInput(path, text));

    /// <summary>Each place each literal of <paramref name="extract"/> is written, and whether it is part of a path there.</summary>
    private static List<(string Value, bool Joined)> Joined(FileExtract extract)
        => [.. (extract.Literals ?? []).SelectMany(literal => literal.Places.Select(place => (literal.Value, place.Joined)))];

    /// <summary>The files linked together, each read by Dart's implementation.</summary>
    private static CodeGraphLinked Link(params (string Path, string Text)[] files)
        => CodeGraphLinker.Link([.. files.Select(file => new CodeGraphFile(file.Path, "dart", Read(file.Path, file.Text)))]);
}
