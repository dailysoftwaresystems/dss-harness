using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>The shapes a Dart tree comes in, each bound by the analyzer of this machine's own SDK, and what a change in it chooses: every row holds the tests that must run, and one that must not.</summary>
public sealed class DartShapesTests
{
    private const string Tests = "test/shop_test.dart";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Each test of <paramref name="tree"/> a change of the declaration <paramref name="id"/>, in the file at <paramref name="path"/>, chooses: by its own title, in order.</summary>
    private static IReadOnlyList<string> Chosen(DartTree tree, string path, string? id = null)
        => [.. AffectedTree.Named(tree.Affecting().Affected(path, id is null ? null : $"dart:{path}.{id}").Tests).Select(name => name[(name.IndexOf('\'', StringComparison.Ordinal) + 1)..^1]).Order(StringComparer.Ordinal)];

    /// <summary>A file of tests, one a pair: its title and its body.</summary>
    private static (string Path, string Text) Testing(string imports, params (string Name, string Body)[] tests)
        => (Tests, $"import 'package:test/test.dart';\n{imports}\nvoid main() {{\n{string.Concat(tests.Select(test => $"  test('{test.Name}', () {{ {test.Body} }});\n"))}}}\n");

    /// <summary>
    /// A constructor runs where a value is made by it, by a factory that redirects to it, named or not, and by a class built on its own: a change of it chooses those,
    /// one of another constructor of the type those that run that one, and neither a test that makes no value.
    /// </summary>
    [Fact]
    public async Task AConstructor_IsRunByWhatMakesAValueByIt_AFactoryThatRedirectsToItAmongThem()
    {
        const string Lib = "lib/shop.dart";
        using var tree = new DartTree(
            null,
            (Lib, """
                abstract class Point {
                  factory Point.of(int n) = Diagonal;
                  factory Point.made(int n) = Diagonal.twice;
                  int get x;
                }

                class Diagonal implements Point {
                  Diagonal(int n) : x = n + 0;
                  Diagonal.twice(int n) : x = n * 2;
                  @override
                  final int x;
                }

                class Sub extends Diagonal {
                  Sub() : super(3);
                }

                int apart() => 1;
                """),
            Testing("import 'package:shop/shop.dart';", ("of", "Point.of(1);"), ("made", "Point.made(1);"), ("own", "Diagonal(1);"), ("sub", "Sub();"), ("apart", "apart();")));

        await tree.BindAsync();

        Assert.Equal(["of", "own", "sub"], Chosen(tree, Lib, "Diagonal.new"));
        Assert.Equal(["made"], Chosen(tree, Lib, "Diagonal.twice"));
        Assert.Equal(["of"], Chosen(tree, Lib, "Point.of"));
        Assert.Equal(["instantiates dart:lib/shop.dart.Diagonal", "calls dart:lib/shop.dart.Diagonal.twice"], DartTree.Links(tree[Lib], "dart:lib/shop.dart.Point.made").TakeLast(2));
    }

    /// <summary>
    /// A name an import with conditions gives is bound in each file it may take, whichever the analyzer takes by itself: a change of any of them chooses the tests that come to it, by a
    /// name, through a member of what it gives, by a type nothing writes and by an export; the file that stands in for none chooses none, and no doubt or error is said of any.
    /// </summary>
    [Fact]
    public async Task AnImportWithConditions_IsBoundInEachFileItMayTake()
    {
        using var tree = new DartTree(
            null,
            ("lib/common.dart", "abstract class Store {\n  int size();\n}\n"),
            ("lib/stub.dart", "import 'common.dart';\nclass Kept implements Store {\n  @override\n  int size() => throw 'none';\n}\nKept open() => throw 'none';\nint only() => 0;\n"),
            ("lib/io.dart", "import 'common.dart';\nclass Kept implements Store {\n  @override\n  int size() => 1;\n}\nKept open() => Kept();\nint only() => 1;\n"),
            ("lib/web.dart", "import 'common.dart';\nclass Kept implements Store {\n  @override\n  int size() => 2;\n}\nKept open() => Kept();\nint only() => 2;\n"),
            ("lib/shop.dart", "import 'stub.dart'\n  if (dart.library.io) 'io.dart'\n  if (dart.library.js_interop == 'true') 'web.dart' as at;\nexport 'stub.dart' if (dart.library.io) 'io.dart' if (dart.library.js_interop == 'true') 'web.dart' show only;\nfinal kept = at.open();\nint opened() {\n  at.open();\n  return 1;\n}\nint apart() => 1;\n"),
            Testing("import 'package:shop/shop.dart';", ("opens", "opened();"), ("sizes", "kept.size();"), ("only", "only();"), ("apart", "apart();")));

        await tree.BindAsync();

        foreach (var path in new[] { "lib/stub.dart", "lib/io.dart", "lib/web.dart" })
        {
            Assert.Equal(["opens", "sizes"], Chosen(tree, path, "open"));
            Assert.Equal(["sizes"], Chosen(tree, path, "Kept.size"));
            Assert.Equal(["only"], Chosen(tree, path, "only"));
        }

        Assert.Equal(["calls dart:lib/stub.dart.open", "calls dart:lib/io.dart.open", "calls dart:lib/web.dart.open"], DartTree.Links(tree["lib/shop.dart"], "dart:lib/shop.dart.opened").Where(link => link.StartsWith("calls", StringComparison.Ordinal)));
        Assert.Empty(tree.Entries.Keys.Where(path => path.EndsWith(".dart", StringComparison.Ordinal)).SelectMany(path => DartTree.Marks(tree[path])));
        Assert.Contains(tree.Linked().Edges, edge => edge is { From: "file:lib/shop.dart", To: "file:lib/web.dart", Kind: CodeEdgeKinds.Imports });

        // A member one of them gives is another binding of what sees it, and an edit of a body its own file's alone.
        tree.Write(("lib/web.dart", tree.TextOf("lib/web.dart").Replace("=> 2;\n}", "=> 3;\n}", StringComparison.Ordinal)));
        Assert.Equal(["lib/web.dart"], await tree.BindAsync());
        tree.Write(("lib/web.dart", tree.TextOf("lib/web.dart").Replace("int only()", "int other() => 4;\nint only()", StringComparison.Ordinal)));
        Assert.Equal(["lib/shop.dart", "lib/web.dart", Tests], await tree.BindAsync());
        Assert.Equal(["sizes"], Chosen(tree, "lib/web.dart", "Kept.size"));
    }

    /// <summary>
    /// The older side of a change is bound in each file an import may take as the tree is: what the web's file no longer names chose its tests by what it named before.
    /// </summary>
    [Fact]
    public async Task AVersionOfAnImportWithConditions_IsBoundInEachFileItMayTake()
    {
        const string Shop = "lib/shop.dart";
        using var tree = new DartTree(
            null,
            ("lib/stub.dart", "int open() => 0;\n"),
            ("lib/io.dart", "int open() => 1;\n"),
            (Shop, "int opened() => 1;\n"));
        await tree.BindAsync();

        const string Before = "import 'stub.dart' if (dart.library.io) 'io.dart';\nint opened() => open();\n";
        var held = new DartExtractor().Extract(new CodeFileInput(Shop, Before));
        var side = new Dictionary<string, CodeGraphFileEntry>(tree.Entries, StringComparer.Ordinal) { [Shop] = tree.Entries[Shop] with { Blob = "was" } };
        var version = new CodeGraphVersion(
            tree.Tree(),
            new CodeGraphTree(tree.Root, tree.Tree().Place, side),
            new Dictionary<string, CodeGraphSideText> { [Shop] = new CodeGraphSideText.Whole(Before) },
            path => path == Shop ? held : tree[path])
        {
            Was = path => tree[path],
        };

        var bound = await tree.Resolver.BindVersionAsync(version, Token);

        Assert.Equal(["references outside:dart:core:int", "calls dart:lib/stub.dart.open", "calls dart:lib/io.dart.open"], DartTree.Links(bound[Shop], "dart:lib/shop.dart.opened"));
    }

    /// <summary>
    /// What a generator wrote and git ignores leads on to what its code names: a function reached through a part of it, through a member of a class it declares for one of the
    /// repository's, and through a file only a test imports chooses the tests that come to it, and one nothing of it names, none. Its owner alone says it, and says it again where it is written otherwise.
    /// </summary>
    [Fact]
    public async Task WhatAnIgnoredGeneratedFileNames_IsFollowedThroughIt()
    {
        const string User = "lib/user.dart";
        const string Written = """
            part of 'user.dart';
            mixin _$User {
              String get name => throw 'none';
              User copyWith({String? name}) => throw 'none';
            }
            class _User extends User {
              _User({required this.name}) : super._();
              @override
              final String name;
              @override
              User copyWith({String? name}) => _User(name: trimmed(name ?? this.name));
              @override
              String toString() => shown(name);
            }
            User _$UserFromJson(Map<String, dynamic> json) => _User(name: read(json['name'] as String));
            String unused() => apart();
            """;
        using var tree = new DartTree(
            null,
            (User, """
                part 'user.freezed.dart';
                class User with _$User {
                  User._();
                  factory User({required String name}) = _User;
                  factory User.fromJson(Map<String, dynamic> json) => _$UserFromJson(json);
                }
                String trimmed(String text) => text;
                String read(String text) => text;
                String shown(String text) => text;
                String faked(String text) => text;
                String apart() => 'a';
                """),
            Testing(
                "import 'package:shop/user.dart';\nimport 'fakes.mocks.dart';",
                ("greets", "User(name: 'a').name;"),
                ("reads", "User.fromJson({'name': 'a'}).name;"),
                ("copies", "User(name: 'a').copyWith(name: 'b');"),
                ("fakes", "Fake().fake();"),
                ("apart", "1;")));
        tree.Ignored("lib/user.freezed.dart", Written);
        tree.Ignored("test/fakes.mocks.dart", "import 'package:shop/user.dart';\nclass Fake {\n  String fake() => faked('a');\n}\n");

        await tree.BindAsync();

        Assert.Empty(DartTree.Marks(tree[User]));
        Assert.Empty(DartTree.Marks(tree[Tests]));
        Assert.Equal(["reads"], Chosen(tree, User, "read"));
        Assert.Equal(["copies"], Chosen(tree, User, "trimmed"));
        Assert.Equal(["fakes"], Chosen(tree, User, "faked"));
        Assert.Equal(["copies", "greets", "reads"], Chosen(tree, User, "shown"));
        Assert.Equal(["copies", "greets", "reads"], Chosen(tree, User, "User._"));
        Assert.Empty(Chosen(tree, User, "apart"));
        Assert.Contains(new ExtractEdge("generated:lib/user.freezed.dart:_User.copyWith", "dart:lib/user.dart.trimmed", CodeEdgeKinds.Calls, 1), tree[User].Edges!);
        Assert.DoesNotContain(tree[Tests].Edges!, edge => edge.From.Contains("user.freezed", StringComparison.Ordinal));

        tree.Ignored("lib/user.freezed.dart", Written.Replace("=> _User(name: trimmed(name ?? this.name))", "=> _User(name: apart())", StringComparison.Ordinal));

        Assert.Equal([User], await tree.BindAsync());
        Assert.Empty(Chosen(tree, User, "trimmed"));
        Assert.Equal(["copies"], Chosen(tree, User, "apart"));
    }

    /// <summary>A generated file the repository holds is a file as any: a change of it, and of what is reached through it, chooses the tests that come to it.</summary>
    [Fact]
    public async Task AGeneratedFileInTheRepository_IsFollowedAsAnyFile()
    {
        using var tree = new DartTree(
            null,
            ("lib/user.dart", "part 'user.g.dart';\nclass User {\n  User(this.name);\n  factory User.fromJson(Map<String, dynamic> json) => _$UserFromJson(json);\n  final String name;\n}\nString read(String text) => text;\n"),
            ("lib/user.g.dart", "// GENERATED CODE - DO NOT MODIFY BY HAND\npart of 'user.dart';\nUser _$UserFromJson(Map<String, dynamic> json) => User(read(json['name'] as String));\n"),
            Testing("import 'package:shop/user.dart';", ("reads", "User.fromJson({'name': 'a'}).name;"), ("makes", "User('a').name;")));

        await tree.BindAsync();

        Assert.Equal(["reads"], Chosen(tree, "lib/user.dart", "read"));
        Assert.Equal(["dart:test/shop_test.dart.main.'reads'"], AffectedTree.Named(tree.Affecting().Affected("lib/user.g.dart", "dart:lib/user.dart._$UserFromJson").Tests));
    }

    /// <summary>What build_runner keeps in its own folder of the package, where it writes nothing beside the sources, is followed where the analyzer finds it.</summary>
    [Fact]
    public async Task WhatBuildRunnerKeepsInItsOwnFolder_IsFollowedThroughIt()
    {
        using var tree = new DartTree(
            null,
            ("lib/shop.dart", "import 'package:shop/shop.gen.dart';\nint shop() => made();\n"),
            ("lib/rates.dart", "int rate() => 1;\nint apart() => 1;\n"),
            Testing("import 'package:shop/shop.dart';", ("shop", "shop();"), ("apart", "1;")));
        tree.Ignored(".dart_tool/build/generated/shop/lib/shop.gen.dart", "import 'package:shop/rates.dart';\nint made() => rate();\n");

        await tree.BindAsync();

        Assert.Empty(DartTree.Marks(tree["lib/shop.dart"]));
        Assert.Equal(["shop"], Chosen(tree, "lib/rates.dart", "rate"));
        Assert.Empty(Chosen(tree, "lib/rates.dart", "apart"));
    }

    /// <summary>A file a generator writes that none wrote here leaves the file that names it bound in part, saying what writes it, and nothing it would declare is guessed; written, it is bound whole.</summary>
    [Fact]
    public async Task AGeneratedFileThatIsNotThere_IsSaidWithWhatWritesIt()
    {
        const string User = "lib/user.dart";
        using var tree = new DartTree(null, (User, "part 'user.g.dart';\nint read() => _made();\nint apart() => 1;\n"), Testing("import 'package:shop/user.dart';\nimport 'fakes.g.dart';\nimport 'gone.dart';", ("apart", "apart();"), ("reads", "read();")));

        await tree.BindAsync();

        // One beside a test, which no package holds, is named by where it stands; and one named as no generator's is an error alone.
        Assert.Equal("'test/fakes.g.dart', which a generator writes, is not there: dart run build_runner build writes it, where the package's generator is build_runner's", Assert.Single(tree[Tests].Dynamic, each => each.Kind == CodeGraphResolverMarks.PartlyBound).Why);

        var mark = tree[User].Dynamic[0];
        Assert.Equal((1, CodeGraphResolverMarks.PartlyBound), (mark.Line, mark.Kind));
        Assert.Equal("'lib/user.g.dart', which a generator writes, is not there: dart run build_runner build writes it, where the package's generator is build_runner's", mark.Why);
        var affected = tree.Affecting().Affected(User, "dart:lib/user.dart.apart");
        Assert.Equal(["dart:test/shop_test.dart.main.'apart'"], AffectedTree.Named(affected.Tests));
        Assert.Contains(affected.Doubts, doubt => doubt.Path == User && doubt.Why.Contains("dart run build_runner build", StringComparison.Ordinal));

        tree.Ignored("lib/user.g.dart", "part of 'user.dart';\nint _made() => apart();\n");

        Assert.Contains(User, await tree.BindAsync());
        Assert.Empty(DartTree.Marks(tree[User]));
        Assert.Equal(["apart", "reads"], Chosen(tree, User, "apart"));
    }

    /// <summary>A file that ends inside a bracket is bound as far as it reads: the error is said on its last line, where it is missing, and the rest of its names are linked.</summary>
    [Fact]
    public async Task AFileWithABracketThatNeverCloses_IsBoundAsFarAsItReads()
    {
        const string Broken = "lib/broken.dart";
        using var tree = new DartTree(null, ("lib/shop.dart", "int whole() => 1;\n"), (Broken, "import 'shop.dart';\nint first() => whole();\nint last() {\n  return whole();\n"), Testing("import 'package:shop/broken.dart';", ("first", "first();"), ("apart", "1;")));

        await tree.BindAsync();

        Assert.Equal(["references outside:dart:core:int", "calls dart:lib/shop.dart.whole"], DartTree.Links(tree[Broken], "dart:lib/broken.dart.first"));
        Assert.Contains(tree[Broken].Dynamic, mark => mark is { Kind: CodeGraphResolverMarks.InError, Line: 4 });
        Assert.DoesNotContain(tree[Broken].Dynamic, mark => mark.Kind == CodeGraphResolverMarks.Unbound);
        Assert.Equal(["first"], Chosen(tree, "lib/shop.dart", "whole"));
    }

    /// <summary>
    /// The files Flutter writes of a package's translations are read of what its l10n.yaml says, a language's of the files whose names say it, and of the template where those lack a message
    /// of it: a change of a translation chooses the tests that come to its language's file, and with no l10n.yaml, none.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ATranslation_ChoosesTheTestsOfWhatIsWrittenOfIt_ByWhatItsConfigurationSays(bool configured)
    {
        using var tree = new DartTree(
            null,
            ("assets/words/app_en.arb", "{\"title\": \"Shop\"}\n"),
            ("assets/words/app_pt_BR.arb", "{\"title\": \"Loja\"}\n"),
            ("lib/words/words.dart", "import 'words_en.dart';\nimport 'words_pt.dart';\nabstract class Words {\n  String get title;\n}\nWords wordsOf(String name) => name == 'en' ? WordsEn() : WordsPt();\n"),
            ("lib/words/words_en.dart", "import 'words.dart';\nclass WordsEn extends Words {\n  @override\n  String get title => 'Shop';\n}\n"),
            ("lib/words/words_pt.dart", "import 'words.dart';\nclass WordsPt extends Words {\n  @override\n  String get title => 'Loja';\n}\n"),
            Testing("import 'package:shop/words/words.dart';\nimport 'package:shop/words/words_en.dart';\nimport 'package:shop/words/words_pt.dart';", ("any", "wordsOf('en').title;"), ("en", "WordsEn().title;"), ("pt", "WordsPt().title;"), ("apart", "1;")));

        if (configured)
        {
            tree.Write(("l10n.yaml", "arb-dir: assets/words\ntemplate-arb-file: app_en.arb\noutput-dir: lib/words\noutput-localization-file: words.dart\n"));
        }

        await tree.BindAsync();

        Assert.Equal(configured ? ["any", "pt"] : [], Translated("assets/words/app_pt_BR.arb"));
        Assert.Equal(configured ? ["any", "en"] : [], Translated("assets/words/app_en.arb"));

        // A message a language lacks is written in the template's words.
        tree.Write(("assets/words/app_pt_BR.arb", "{\"@@locale\": \"pt_BR\"}\n"));
        await tree.BindAsync();
        Assert.Equal(configured ? ["any", "en", "pt"] : [], Translated("assets/words/app_en.arb"));

        IReadOnlyList<string> Translated(string path) => [.. AffectedTree.Named(tree.Affecting(path).Affected(path).Tests).Select(name => name[(name.IndexOf('\'', StringComparison.Ordinal) + 1)..^1]).Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// What Flutter's translations say is told in work linear in the packages that have them and in the languages of one: the tree's files are looked at once, and each Dart file's own by its
    /// path. Red where each package looks at every file of the tree, or each language at every file of its folder.
    /// </summary>
    [Fact]
    public void WhatTranslationsSay_IsToldInWorkLinearInThePackages_AndInTheLanguages()
    {
        LinearWork.Holds(count => Asking([.. Enumerable.Range(0, count).Select(at => ($"p{at}/", 1))]), 10, "packages with translations");
        LinearWork.Holds(count => Asking([("", count)]), 10, "languages of a package");

        static Action Asking((string Folder, int Languages)[] packages)
        {
            var files = new Written();

            foreach (var (folder, languages) in packages)
            {
                files.Texts[$"{folder}l10n.yaml"] = "arb-dir: l\noutput-localization-file: words.dart\ntemplate-arb-file: w_en.arb\n";
                files.Texts[$"{folder}l/w_en.arb"] = "{\"title\": \"Shop\"}";

                foreach (var language in Enumerable.Range(0, languages).Select(at => $"x{(char)('a' + (at / 26))}{(char)('a' + (at % 26))}"))
                {
                    files.Texts[$"{folder}l/w_{language}.arb"] = "{\"title\": \"Loja\"}";
                    files.Texts[$"{folder}l/words_{language}.dart"] = string.Empty;
                }
            }

            var root = Path.GetFullPath("tree");
            files.Root = root;
            var tree = new CodeGraphTree(root, root, files.Texts.Keys.ToDictionary(path => path, _ => new CodeGraphFileEntry(string.Empty, CodeFileStates.Listed, 0), StringComparer.Ordinal));

            return () =>
            {
                var translations = new DartTranslations(tree, files);

                foreach (var path in files.Texts.Keys.Where(path => path.EndsWith(".dart", StringComparison.Ordinal)))
                {
                    Assert.Equal([path.Replace("words_", "w_", StringComparison.Ordinal).Replace(".dart", ".arb", StringComparison.Ordinal)], translations.Of(path));
                }
            };
        }
    }

    /// <summary>Files that stand in memory alone, by their paths from <see cref="Root"/>.</summary>
    private sealed class Written() : PassThroughFileSystem(DartTree.Files)
    {
        public Dictionary<string, string> Texts { get; } = new(StringComparer.Ordinal);

        public string Root { get; set; } = string.Empty;

        public override Stream OpenRead(string path) => new MemoryStream(System.Text.Encoding.UTF8.GetBytes(Texts[Path.GetRelativePath(Root, path).Replace('\\', '/')]));
    }

    /// <summary>A workspace whose packages share the one resolution at its root: a change in one chooses the tests of the other that come to it, by the package's own name and by an export with its filters.</summary>
    [Fact]
    public async Task AWorkspace_IsBoundAcrossItsPackages_ThroughABarrelsOwnFilters()
    {
        using var tree = new DartTree(
            null,
            ("packages/core/pubspec.yaml", "name: core\nresolution: workspace\n"),
            ("packages/core/lib/core.dart", "export 'src/prices.dart' show price;\nexport 'src/weights.dart' hide secret;\n"),
            ("packages/core/lib/src/prices.dart", "int price() => 1;\nint hidden() => 2;\n"),
            ("packages/core/lib/src/weights.dart", "int weight() => 1;\nint secret() => 2;\n"),
            Testing("import 'package:core/core.dart';", ("prices", "price();"), ("weighs", "weight();"), ("apart", "1;")));
        tree.Resolved(string.Empty, DartTree.Name, ("core", Path.Combine(tree.Root, "packages", "core")));

        await tree.BindAsync();

        Assert.Equal(["prices"], Chosen(tree, "packages/core/lib/src/prices.dart", "price"));
        Assert.Equal(["weighs"], Chosen(tree, "packages/core/lib/src/weights.dart", "weight"));
        Assert.Empty(Chosen(tree, "packages/core/lib/src/prices.dart", "hidden"));
        Assert.Empty(tree[Tests].Dynamic);
    }

    /// <summary>What Dart's newer declarations run: an extension type's member, an extension's by the value it extends, a mixin's by the class that takes it, a sealed class's by a switch, a record's fields by its typedef, an enum's.</summary>
    [Fact]
    public async Task DartsNewerDeclarations_EachChooseTheTestsThatComeToThem()
    {
        const string Lib = "lib/shop.dart";
        using var tree = new DartTree(
            null,
            (Lib, """
                extension type Cents(int value) {
                  Cents plus(Cents other) => Cents(value + other.value);
                }
                extension Doubling on int {
                  int get doubled => this * 2;
                }
                mixin Logs {
                  void log(String line) {}
                }
                class Service with Logs {
                  void run() => log('ran');
                }
                sealed class Shape {}
                class Circle extends Shape {
                  Circle(this.r);
                  final double r;
                }
                double areaOf(Shape shape) => switch (shape) {
                  Circle(:final r) => r,
                };
                typedef Pair = ({int left, String right});
                Pair pair() => (left: 1, right: 'r');
                enum Level {
                  low(1);
                  const Level(this.weight);
                  final int weight;
                  int get twice => weight * 2;
                }
                """),
            Testing(
                "import 'package:shop/shop.dart';",
                ("cents", "Cents(1).plus(Cents(2));"),
                ("doubles", "3.doubled;"),
                ("logs", "Service().run();"),
                ("switches", "areaOf(Circle(1));"),
                ("pairs", "pair().left;"),
                ("levels", "Level.low.twice;")));

        await tree.BindAsync();

        Assert.Equal(["cents"], Chosen(tree, Lib, "Cents.plus"));
        Assert.Equal(["doubles"], Chosen(tree, Lib, "Doubling.doubled"));
        Assert.Equal(["logs"], Chosen(tree, Lib, "Logs.log"));
        Assert.Equal(["switches"], Chosen(tree, Lib, "Circle.r"));
        Assert.Equal(["pairs"], Chosen(tree, Lib, "pair"));
        Assert.Equal(["levels"], Chosen(tree, Lib, "Level.twice"));
        Assert.Equal(["levels"], Chosen(tree, Lib, "Level.new"));
    }
}
