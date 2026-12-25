using System.Globalization;
using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// The files' join (<see cref="CodeFileJoin"/>), in no language: what a string and a path that code makes name from where
/// the code runs, what a project takes in and the names it gives each file, what code finds by those, and that a link is
/// joined anew with the files a tree holds, in time however many it holds.
/// </summary>
public sealed class CodeFileJoinTests
{
    /// <summary>The file whose code reads, in the project of its folder's parent.</summary>
    private const string Reader = "src/app/code/main.t";

    /// <summary>That project.</summary>
    private const string App = "src/app/app.project";

    // ---- What a string names ----

    /// <summary>
    /// A string names a file by its whole name and the folders it says: from where the code runs - its folder, its
    /// project's, the tree's root - and as the end of a path below its project, all of them, and only where none of those
    /// holds it anywhere; with either separator, in its own case, its climbs followed and then passed over. One file is
    /// sure, and several that end alike are one set.
    /// </summary>
    /// <param name="written">The string.</param>
    /// <param name="files">The tree's other files, a space between them.</param>
    /// <param name="named">How sure each thing it names is, and that, by name.</param>
    [Theory]
    [InlineData("data/a.json", "data/a.json", "unique file:data/a.json")]
    [InlineData("data/a.json", "src/app/data/a.json", "unique file:src/app/data/a.json")]
    [InlineData("data/a.json", "src/app/code/data/a.json", "unique file:src/app/code/data/a.json")]
    [InlineData("data/a.json", "src/app/code/data/a.json src/app/data/a.json data/a.json", "candidates file:data/a.json, candidates files:src/app/**/data/a.json")]
    [InlineData("data\\a.json", "data/a.json", "unique file:data/a.json")]
    [InlineData("/data/a.json", "data/a.json", "unique file:data/a.json")]
    [InlineData("data/a.json", "data/A.json data/a.json.txt data/aa.json", "")]
    [InlineData("a.json", "src/app/x/a.json lib/a.json", "unique file:src/app/x/a.json")]
    [InlineData("a.json", "src/app/x/a.json src/app/y/a.json", "candidates files:src/app/**/a.json")]
    [InlineData("a.json", "src/app/a.json a.json", "candidates file:a.json, candidates file:src/app/a.json")]
    [InlineData("a.json", "lib/a.json", "unique file:lib/a.json")]
    [InlineData("a.json", "lib/a.json src/other/a.json", "candidates files:**/a.json")]
    [InlineData("x/a.json", "lib/x/a.json lib/y/a.json", "unique file:lib/x/a.json")]
    [InlineData("../data/a.json", "src/app/data/a.json", "unique file:src/app/data/a.json")]
    [InlineData("../../data/a.json", "src/data/a.json x/data/a.json", "unique file:src/data/a.json")]
    [InlineData("../../../../data/a.json", "data/a.json x/data/a.json", "unique file:data/a.json")]
    [InlineData("docs/notes", "docs/notes", "unique file:docs/notes")]
    public void AString_NamesAFileByItsWholeName(string written, string files, string named)
        => Assert.Equal(named, Read(Text(written), files));

    /// <summary>
    /// A string names a folder, as everything in it, only where a separator says it may be one: between its names or after
    /// the last, not before the first. One name alone is a folder's only where the code runs from, and two or more are
    /// looked for as a path's end too; and no name at all is none.
    /// </summary>
    /// <param name="written">The string.</param>
    /// <param name="files">The tree's other files, a space between them.</param>
    /// <param name="named">How sure each thing it names is, and that, by name.</param>
    [Theory]
    [InlineData("data", "data/a.json", "")]
    [InlineData("/data", "data/a.json", "")]
    [InlineData("data/", "data/a.json", "unique files:data/**")]
    [InlineData("./data", "data/a.json", "unique files:data/**")]
    [InlineData("data/", "src/app/data/a.json data/a.json", "candidates files:data/**, candidates files:src/app/data/**")]
    [InlineData("data/", "lib/data/a.json src/app/x/data/a.json", "")]
    [InlineData("lib/data", "x/lib/data/a.json", "unique files:x/lib/data/**")]
    [InlineData("lib/data", "x/lib/data/a.json y/lib/data/a.json", "candidates files:**/lib/data/**")]
    [InlineData("lib/data", "x/lib/data/a.json src/app/z/lib/data/a.json", "unique files:src/app/z/lib/data/**")]
    [InlineData("", "data/a.json", "")]
    [InlineData(".", "data/a.json", "")]
    [InlineData("./", "data/a.json", "")]
    [InlineData("..", "data/a.json", "")]
    [InlineData("../..", "data/a.json", "")]
    [InlineData("/", "data/a.json", "")]
    public void AString_NamesAFolderOnlyWhereASeparatorSaysSo(string written, string files, string named)
        => Assert.Equal(named, Read(Text(written), files));

    /// <summary>A string that is part of a path the code makes names nothing of its own, where every place of it is and wherever one is; and each place is read by the node that holds it.</summary>
    [Fact]
    public void AStringThatIsPartOfAPath_NamesNothingThere()
    {
        var extract = new FileExtract([])
        {
            Literals =
            [
                new ExtractLiteral("a.json", [new ExtractLiteralPlace(1) { Joined = true }, new ExtractLiteralPlace(2) { Node = "t:one" }, new ExtractLiteralPlace(3)]),
                new ExtractLiteral("b.json", [new ExtractLiteralPlace(4) { Joined = true }]),
            ],
        };

        Assert.Equal(
            ["t:one reads file:a.json 2", $"file:{Reader} reads file:a.json 3"],
            Edges(CodeFileJoin.Of([new CodeGraphFile(Reader, "t", extract), Held("a.json"), Held("b.json")])));
    }

    /// <summary>
    /// A folder that holds only what names projects is none's: from one the whole tree is the code's, where a project's
    /// folder is looked in first.
    /// </summary>
    [Fact]
    public void ASolution_IsNoProjectCodeRunsFrom()
    {
        CodeGraphFile[] Tree(string? subKind) =>
        [
            new(Reader, "t", Text("a.json")),
            new(App, "project", new FileExtract([ProjectNode(App) with { SubKind = subKind }])),
            Held("src/app/x/a.json"),
            Held("lib/a.json"),
        ];

        Assert.Equal([$"file:{Reader} reads file:src/app/x/a.json 1"], Edges(CodeFileJoin.Of(Tree(null))));
        Assert.Equal([$"file:{Reader} reads files:**/a.json 1"], Edges(CodeFileJoin.Of(Tree(CodeSubKinds.Solution))));
    }

    // ---- What a path the code makes names ----

    /// <summary>
    /// A path that begins at its file's own folder is there and nowhere else, sure; any other is looked for as a string
    /// is, and may be a folder whatever its names. What it says is read below a folder is the set it reads there - alone,
    /// with no name, only where that tells one name from another, or the folder is its file's own.
    /// </summary>
    /// <param name="names">The path's names.</param>
    /// <param name="beside">Whether it begins at its file's folder.</param>
    /// <param name="within">What is read below it.</param>
    /// <param name="files">The tree's other files, a space between them.</param>
    /// <param name="named">How sure each thing it names is, and that, by name.</param>
    [Theory]
    [InlineData("a.json", true, null, "src/app/code/a.json a.json", "exact file:src/app/code/a.json")]
    [InlineData("a.json", true, null, "src/app/a.json a.json", "")]
    [InlineData("../data", true, null, "src/app/data/a.json", "exact files:src/app/data/**")]
    [InlineData(".", true, "**", "a.json", "exact files:src/app/code/**")]
    [InlineData("..", true, "*.json", "a.json", "exact files:src/app/*.json")]
    [InlineData("../../../..", true, "*.json", "a.json", "")]
    [InlineData("a.json", false, null, "lib/a.json", "unique file:lib/a.json")]
    [InlineData("data", false, null, "data/a.json", "unique files:data/**")]
    [InlineData("data", false, "*.json", "data/a.txt", "unique files:data/*.json")]
    [InlineData("data", false, "*.json", "lib/data/a.json", "")]
    [InlineData("lib/data", false, "*.json", "x/lib/data/a.json", "unique files:x/lib/data/*.json")]
    [InlineData("lib/data", false, "**/*.json", "x/lib/data/a.json y/lib/data/a.json", "candidates files:**/lib/data/**/*.json")]
    [InlineData("data/a.json", false, "**", "data/a.json", "")]
    [InlineData(".", false, "**", "a.json", "")]
    [InlineData(".", false, "*/*.*", "a.json", "")]
    [InlineData(".", false, "*.json", "a.json", "candidates files:*.json, candidates files:src/app/*.json, candidates files:src/app/code/*.json")]
    public void APathTheCodeMakes_NamesWhatItSays(string names, bool beside, string? within, string files, string named)
        => Assert.Equal(named, Read(new FileExtract([]) { Paths = [new ExtractPath(names, 1) { Beside = beside, Within = within }] }, files));

    /// <summary>
    /// A path that begins at a value the reader does not see names the tree's file only where that value is the tree, which
    /// nothing says: each thing it may name is doubted, however sure the names alone would be - a doubt where it is made,
    /// never a link.
    /// </summary>
    /// <param name="names">The path's names.</param>
    /// <param name="within">What is read below it.</param>
    /// <param name="files">The tree's other files, a space between them.</param>
    /// <param name="named">How sure each thing it names is, and that, by name.</param>
    [Theory]
    [InlineData("a.json", null, "lib/a.json", "doubted file:lib/a.json")]
    [InlineData("data", "*.json", "data/a.txt", "doubted files:data/*.json")]
    [InlineData("lib/data", "**/*.json", "x/lib/data/a.json y/lib/data/a.json", "doubted files:**/lib/data/**/*.json")]
    [InlineData("data/a.json", "**", "data/a.json", "")]
    public void APathThatBeginsAtAValueNotSeen_IsADoubtOfWhatItMayName(string names, string? within, string files, string named)
        => Assert.Equal(named, Read(new FileExtract([]) { Paths = [new ExtractPath(names, 1) { Open = true, Within = within }] }, files));

    // ---- What a project takes in ----

    /// <summary>
    /// A project includes what its items name: a file, a glob as a set of its own, less what the item leaves out - from its
    /// folder, which it may climb out of, as far as the tree goes. A folder named alone is no file, and leaves nothing
    /// out: a reader that means everything in one writes the glob of it. What the tree does not hold, and what is in no
    /// folder of it, is none; and what the build makes something of, its file imports too.
    /// </summary>
    [Fact]
    public void AProject_IncludesWhatItsItemsName()
    {
        var joined = CodeFileJoin.Of(
        [
            Project(
                new ExtractItem(["a.txt", "data", "../../shared/s.txt", "gone.txt", "gone/**", "../../../out.txt", "../../../**"], 1),
                new ExtractItem(["a.txt", "data/b.json", "data/**", "protos/**"], 2) { Except = ["protos/x/c.proto", "data/b.json", "gone"] },
                new ExtractItem(["protos/**/*.proto"], 3) { Builds = true },
                new ExtractItem(["data/**"], 4) { Except = ["data", "protos"] }),
            Held("src/app/a.txt"),
            Held("src/app/data/b.json"),
            Held("src/app/protos/x/c.proto"),
            Held("shared/s.txt"),
        ]);

        Assert.Equal(
            [
                $"{ProjectId} includes file:src/app/a.txt 1", $"{ProjectId} includes file:shared/s.txt 1",
                $"{ProjectId} includes file:src/app/a.txt 2", $"{ProjectId} includes files:src/app/data/**//src/app/data/b.json 2",
                $"{ProjectId} includes files:src/app/protos/**//src/app/protos/x/c.proto 2",
                $"{ProjectId} includes files:src/app/protos/**/*.proto 3", $"file:{App} imports files:src/app/protos/**/*.proto 3",
                $"{ProjectId} includes files:src/app/data/** 4",
            ],
            Edges(joined));
        Assert.All(joined.Edges, edge => Assert.Equal(CodeConfidences.Exact, edge.Confidence));
        Assert.Equal(
            ["files:src/app/data/**", "files:src/app/data/**//src/app/data/b.json", "files:src/app/protos/**/*.proto", "files:src/app/protos/**//src/app/protos/x/c.proto"],
            joined.Sets.Keys.Order(StringComparer.Ordinal));
        Assert.Empty(joined.Names);
    }

    /// <summary>
    /// The globs of one item that begin in one folder are one set, which writes each of them and what the item leaves out
    /// below that folder once: five thousand globs that leave out five thousand more are one set and one edge, whose id is
    /// as long as they are, where a set of each would write the five thousand left out five thousand times.
    /// </summary>
    [Fact]
    public void TheGlobsOfAnItemInOneFolder_AreOneSet_ThatWritesEachOnce()
    {
        const int Many = 5_000;

        List<string> globs = [.. Enumerable.Range(0, Many).Select(at => $"data/a{at}*")];
        List<string> left = [.. Enumerable.Range(0, Many).Select(at => $"data/b{at}*")];
        var joined = CodeFileJoin.Of([Project(new ExtractItem(globs, 1) { Except = left }), Held("src/app/data/a1.txt")]);
        var id = $"files:{string.Join("///", globs.Select(glob => $"src/app/{glob}"))}{string.Concat(left.Select(glob => $"//src/app/{glob}").Order(StringComparer.Ordinal))}";

        Assert.Equal([id], joined.Sets.Keys);
        Assert.Equal([$"{ProjectId} includes {id} 1"], Edges(joined));
    }

    /// <summary>
    /// The names a project gives each file are its templates filled: where it copies one - below its folder, where the
    /// file stands or where the item says - and what it embeds one by, its folders made identifiers where they are dotted;
    /// the last item that says one of a file is what holds. The folders a glob stands for are all from where it begins,
    /// whatever wildcard is first in it. A file copied to where it stands has no other name.
    /// </summary>
    [Fact]
    public void AFilesNames_AreWhatTheItemsOfItsProjectsSay()
    {
        var joined = CodeFileJoin.Of(
        [
            Project(
                new ExtractItem(["../../shared/**/*.json"], 1) { Copies = true },
                new ExtractItem(["data/c.d.json", "data/gone.json"], 2) { Copies = true, Seen = "seen/{name}{ext}.txt" },
                new ExtractItem(["data/here.json"], 3) { Copies = true },
                new ExtractItem(["texts/**"], 4) { Embedded = "App.{dotted}{name}{ext}", Except = ["texts/none.txt"] },
                new ExtractItem(["texts/{odd}.txt", "texts/one.txt"], 5) { Embedded = "{dir}{path}|{other}" },
                new ExtractItem(["texts/one.txt"], 6) { Embedded = "One" },
                new ExtractItem(["texts/more/**/*.md"], 7) { Embedded = "{dir}{name}", Seen = "x/{dir}" },
                new ExtractItem(["../../out/**/end/*.txt", "../../out/*/one.md"], 8) { Embedded = "{dir}|{name}" }),
            Held("out/a/b/end/deep.txt"),
            Held("out/end/near.txt"),
            Held("out/a/one.md"),
            Held("shared/in/b.json"),
            Held("src/app/data/c.d.json"),
            Held("src/app/data/here.json"),
            Held("src/app/texts/none.txt"),
            Held("src/app/texts/one.txt"),
            Held("src/app/texts/{odd}.txt"),
            Held("src/app/texts/2-x/_/a b.c/two.txt"),
            Held("src/app/texts/-/a._.-/two.txt"),
            Held("src/app/texts/more/y/z/three.md"),
        ]);

        Assert.Equal(
            [
                "out/a/b/end/deep.txt: ; a/b/end/|deep",
                "out/a/one.md: ; a/|one",
                "out/end/near.txt: ; end/|near",
                "shared/in/b.json: src/app/in/b.json;",
                "src/app/data/c.d.json: src/app/seen/c.d.json.txt;",
                "src/app/texts/-/a._.-/two.txt: ; App.texts.__.a._._.two.txt",
                "src/app/texts/2-x/_/a b.c/two.txt: ; App.texts._2_x.__.a_b.c.two.txt",
                "src/app/texts/more/y/z/three.md: ; y/z/three",
                "src/app/texts/one.txt: ; One",
                "src/app/texts/{odd}.txt: ; texts/{odd}.txt|{other}",
            ],
            joined.Names.OrderBy(names => names.Key, StringComparer.Ordinal)
                .Select(names => $"{names.Key}: {string.Join(' ', names.Value.Copied)}; {string.Join(' ', names.Value.Embedded)}".TrimEnd()));
    }

    /// <summary>
    /// A file is found where a project copies it, as one that stands there is, and only from where the code runs. Several
    /// at one path - one that stands there among them, whatever its names hold - are one set: that path's.
    /// </summary>
    [Fact]
    public void ACopiedFile_IsFoundWhereItsCopyStands()
    {
        CodeGraphFile[] tree =
        [
            new(Reader, "t", new FileExtract([]) { Literals = [.. new[] { "seen/here.txt", "here.txt", "s.txt", "seen/" }.Select((text, at) => new ExtractLiteral(text, [new ExtractLiteralPlace(at + 1)]))] }),
            Project(new ExtractItem(["../../shared/s.txt"], 9) { Copies = true, Seen = "seen/here.txt" }),
            Held("shared/s.txt"),
        ];

        Assert.Equal(
            [
                $"{ProjectId} includes file:shared/s.txt 9", $"file:{Reader} reads file:shared/s.txt 1", $"file:{Reader} reads file:shared/s.txt 2",
                $"file:{Reader} reads file:shared/s.txt 3", $"file:{Reader} reads files:src/app/seen/** 4",
            ],
            Edges(CodeFileJoin.Of(tree)));
        Assert.Contains("files:src/app/seen/**", new CodeFileSets(CodeFileJoin.Of(tree).Sets.Values).Holding("shared/s.txt", CodeFileJoin.Of(tree).Names["shared/s.txt"]));

        var both = CodeFileJoin.Of([.. tree, Held("src/app/seen/here.txt")]);

        Assert.Equal(
            [$"{CodeConfidences.Candidates} files:src/app/seen/here.txt"],
            both.Edges.Where(edge => edge is { Kind: CodeEdgeKinds.Reads, Line: 1 }).Select(edge => $"{edge.Confidence} {edge.To}"));
        Assert.Equal(["files:src/app/seen/**", "files:src/app/seen/here.txt"], new CodeFileSets(both.Sets.Values).Holding("src/app/seen/here.txt", null));
        Assert.Equal(["files:src/app/seen/**", "files:src/app/seen/here.txt"], new CodeFileSets(both.Sets.Values).Holding("shared/s.txt", both.Names["shared/s.txt"]));

        var copies = CodeFileJoin.Of(
        [
            new(Reader, "t", Text("seen/a**b.txt")),
            Project(new ExtractItem(["../../shared/s.txt", "../../shared/t.txt"], 9) { Copies = true, Seen = "seen/a**b.txt" }),
            Held("shared/s.txt"),
            Held("shared/t.txt"),
        ]);

        Assert.Equal("candidates files:src/app/seen/a*b.txt", Told(copies));
        Assert.Equal(["files:src/app/seen/a*b.txt"], new CodeFileSets(copies.Sets.Values).Holding("shared/t.txt", copies.Names["shared/t.txt"]));

        // Two projects of one directory copy it to the one place, so it is one file there.
        var item = new ExtractItem(["../../shared/s.txt"], 9) { Copies = true, Seen = "seen/here.txt" };
        var twice = CodeFileJoin.Of([new(Reader, "t", Text("seen/here.txt")), Project(item), Project(item) with { Path = "src/app/Other.proj" }, Held("shared/s.txt")]);

        Assert.Equal(Told(CodeFileJoin.Of([new(Reader, "t", Text("seen/here.txt")), Project(item), Held("shared/s.txt")])), Told(twice));
        Assert.EndsWith(" file:shared/s.txt", Told(twice), StringComparison.Ordinal);
    }

    /// <summary>
    /// A place a project copies a file to that no pattern reads - a name of white space alone in it - is asked of no set of
    /// files, and said on the file's node, with why.
    /// </summary>
    [Fact]
    public void ACopyAtAPlaceNoPatternReads_IsSaidOnItsFilesNode()
    {
        var joined = CodeFileJoin.Of([Project(new ExtractItem(["../../shared/s.txt"], 9) { Copies = true, Seen = "   /s.txt" }), Held("shared/s.txt")]);

        Assert.Equal(
            ["a project copies it to 'src/app/   /s.txt', no path a pattern reads (it holds a name of white space alone), so which sets of files hold it there cannot be asked"],
            joined.Signs["file:shared/s.txt"]);
        Assert.Empty(new CodeFileSets([CodeFileSet.Under("src/app", "**")]).Holding("shared/s.txt", joined.Names["shared/s.txt"]));
    }

    /// <summary>
    /// A string names what is embedded by it: whole; by an ending of two names or more, with the separator before it or
    /// without; or, ending with the separator it goes on after, every one it begins - several as one set, and sure only
    /// where the string says all of them. A word of a name, its extension, and a beginning or an ending cut elsewhere are
    /// none, and so is each where nothing is embedded; and a string that is part of a path may still be such a name.
    /// </summary>
    /// <param name="written">The string.</param>
    /// <param name="named">How sure each thing it names is, and that.</param>
    [Theory]
    [InlineData("App.Data.a.json", "unique file:one")]
    [InlineData("Data.a.json", "unique file:one")]
    [InlineData(".Data.a.json", "unique file:one")]
    [InlineData("a.json", "candidates files:/*a.json")]
    [InlineData("json", "")]
    [InlineData(".json", "")]
    [InlineData("ata.a.json", "")]
    [InlineData("App.", "unique files:/App.*")]
    [InlineData("App.Data.", "unique files:/App.Data.*")]
    [InlineData("App", "")]
    [InlineData("App.Da", "")]
    [InlineData("Same", "candidates files:/Same")]
    [InlineData("texts/", "unique files:/texts/*")]
    [InlineData("texts/in/x", "unique file:five")]
    [InlineData("in/x", "unique file:five")]
    public void AString_NamesWhatIsEmbeddedByIt(string written, string named)
    {
        (string File, string Name)[] embedded =
        [
            ("one", "App.Data.a.json"), ("two", "App.Other.a.json"), ("three", "Same"), ("four", "Same"), ("five", "texts/in/x"),
        ];
        CodeGraphFile[] held = [.. embedded.Select(file => Held(file.File))];
        var reads = new FileExtract([]) { Literals = [new ExtractLiteral(written, [new ExtractLiteralPlace(1) { Joined = true }])] };
        var project = new CodeGraphFile("all.project", "project", new FileExtract([ProjectNode("all.project")]) { Items = [.. embedded.Select(file => new ExtractItem([file.File], 1) { Embedded = file.Name })] });

        Assert.Equal(named, Told(CodeFileJoin.Of([new CodeGraphFile(Reader, "t", reads), project, .. held])));
        Assert.Equal(string.Empty, Told(CodeFileJoin.Of([new CodeGraphFile(Reader, "t", reads), .. held])));
    }

    /// <summary>
    /// A name a file is embedded by is kept in work linear in its length, however many names it is made of - each of its
    /// names once read from its first and once from its last, a place of a tree of names (<see cref="CodeFileJoin.EndingsKept"/>),
    /// never each of its beginnings and endings written apart, which for a name of five thousand names would write a
    /// hundred megabytes - and joined in steps linear in its names (<see cref="LinearWork.Holds"/>); a string is still told
    /// as its ending or its beginning at a boundary of its names.
    /// </summary>
    [Fact]
    public void ANameOfThousandsOfNames_IsKept_InWorkLinearInItsLength()
    {
        static CodeGraphFile[] Files(int names)
        {
            var name = "App." + string.Join('.', Enumerable.Repeat("n", names)) + ".json";
            var reads = new FileExtract([])
            {
                Literals = [new ExtractLiteral("n.n.json", [new ExtractLiteralPlace(1) { Joined = true }]), new ExtractLiteral("App.n.", [new ExtractLiteralPlace(2) { Joined = true }])],
            };
            var project = new CodeGraphFile("all.project", "project", new FileExtract([ProjectNode("all.project")]) { Items = [new ExtractItem(["one"], 1) { Embedded = name }] });
            return [new(Reader, "t", reads), project, Held("one")];
        }

        var join = CodeFileJoin.Join(Files(5_000));

        Assert.Equal("unique file:one, unique files:/App.n.*", Told(join.Joined));

        // The places' names - all.project, one, and the reader's main.t, code, app and src - and the directories' - src;
        // app and src; code, app and src - then App. and each n. from the first, and .json and each .n from the last.
        Assert.Equal((11 + 3 + (6 + 4 + 3 + 3)) + (3 + (3 + 3) + (4 + 3 + 3)) + (4 + (5_000 * 2)) + (5 + (5_000 * 2)), join.EndingsKept);

        LinearWork.Holds(names => () => Assert.Equal("unique file:one, unique files:/App.n.*", Told(CodeFileJoin.Of(Files(names)))), 1_000, "a name of thousands of names joined");
    }

    /// <summary>
    /// What the join keeps of the endings of the places files stand, of their directories and of the names files are
    /// embedded by is each name once, a place of a tree of names that all that end or begin alike share - never an ending
    /// written whole (<see cref="CodeFileJoin.EndingsKept"/>): a file a hundred, two hundred and three hundred names deep,
    /// embedded by a name of as many, keeps each name of its place once, each name of each directory above it once - what
    /// the directories' own paths write - and each name it is embedded by once read from the first and once from the last.
    /// </summary>
    [Fact]
    public void TheEndingsOfADeepPathAndOfALongEmbeddedName_AreKeptANameAPlace()
    {
        foreach (var size in (int[])[100, 200, 300])
        {
            var names = Enumerable.Range(0, size).Select(at => "n" + at.ToString(CultureInfo.InvariantCulture)).ToList();
            var path = string.Join('/', names) + "/f.txt";
            var project = new CodeGraphFile("all.project", "project", new FileExtract([ProjectNode("all.project")])
            {
                Items = [new ExtractItem([path], 1) { Embedded = "App." + string.Join('.', names) + ".json" }],
            });
            var join = CodeFileJoin.Join([project, Held(path)]);

            // Of the places, the project's name and each of the file's; of the directories, each one's names; of the name the
            // file is embedded by, each name with the boundary after it from its first, and with the boundary before it from
            // its last.
            var places = "all.project".Length + names.Sum(name => name.Length) + "f.txt".Length;
            var directories = Enumerable.Range(1, size).Sum(depth => names.Take(depth).Sum(name => name.Length));
            var embedded = "App.".Length + names.Sum(name => name.Length + 1) + ".json".Length + names.Sum(name => name.Length + 1);

            Assert.Equal(places + directories + embedded, join.EndingsKept);
        }
    }

    // ---- A tree that changes ----

    /// <summary>
    /// What a string names follows the files the tree holds: a link made again after one is added or taken away, with no
    /// file that names it changed, is the link made anew, its edges, its sets and the names of its files alike.
    /// </summary>
    [Fact]
    public void AFileAddedOrTakenAway_IsJoinedAnew()
    {
        var reader = new CodeGraphFile(Reader, "t", new FileExtract([]) { Literals = [.. new[] { "a.json", "seen.txt" }.Select(text => new ExtractLiteral(text, [new ExtractLiteralPlace(1)]))] });
        var project = Project(new ExtractItem(["../../shared/s.txt"], 2) { Copies = true, Seen = "seen.txt" });
        var one = Held("lib/a.json");
        var two = Held("other/a.json");
        var shared = Held("shared/s.txt");
        var linked = CodeGraphLinker.Link([reader, project], TreeRoots.Any);

        Assert.Empty(Joined(linked));

        Step([reader, project, one], "file:lib/a.json");
        Step([reader, project, one, two], "files:**/a.json");
        Step([reader, project, one, two, shared], "file:shared/s.txt", "file:shared/s.txt", "files:**/a.json");
        Step([reader, project, two, shared], "file:other/a.json", "file:shared/s.txt", "file:shared/s.txt");
        Step([reader, project, shared], "file:shared/s.txt", "file:shared/s.txt");
        Step([reader, project]);

        void Step(CodeGraphFile[] files, params string[] named)
        {
            linked = CodeGraphLinker.Relink(linked, files, TreeRoots.Any);
            var anew = CodeGraphLinker.Link(files, TreeRoots.Any);

            Assert.Equal(0, linked.References);
            Assert.Equal(named, Joined(linked));
            Assert.Equal(anew.Edges, linked.Edges);
            Assert.Equal(anew.Symbols.Select(Symbol), linked.Symbols.Select(Symbol));
        }

        static IEnumerable<string> Joined(CodeGraphLinked linked)
            => linked.Edges.Where(edge => edge.Kind is CodeEdgeKinds.Reads or CodeEdgeKinds.Includes).Select(edge => edge.To).Order(StringComparer.Ordinal);

        static string Symbol(CodeGraphSymbol symbol)
            => $"{symbol.Id} {string.Join(' ', symbol.Paths)} {symbol.Set?.Id} {string.Join(' ', symbol.Names?.Copied ?? [])}";
    }

    /// <summary>
    /// A tree of forty thousand projects - each with a file of one name, one it embeds and code that names those, what its
    /// neighbours call alike, and what nothing is called - is joined in work linear in them - each file, item, glob, path,
    /// literal, place and name of a set walked a counted step (<see cref="LinearWork.Holds"/>) - with an edge for each
    /// string that names something and one set for what they all name: what a name costs is never how many files have it.
    /// Neither is asking each file which of those sets it is in.
    /// </summary>
    [Fact]
    public void AHugeTree_IsJoinedInWorkLinearInIt_WithAnEdgeForEachStringThatNamesSomething()
    {
        static string At(int at) => at.ToString(CultureInfo.InvariantCulture);

        static List<CodeGraphFile> Tree(int projects)
            => Enumerable.Range(0, projects).SelectMany(at => new[]
            {
                new CodeGraphFile($"p{At(at)}/app.project", "project", new FileExtract([ProjectNode($"p{At(at)}/app.project")])
                {
                    Items = [new ExtractItem(["data/*"], 1) { Embedded = $"App{At(at)}.{{name}}{{ext}}" }],
                }),
                new CodeGraphFile($"p{At(at)}/code/main.t", "t", new FileExtract([])
                {
                    Literals = [.. new[] { "index.json", "shared.json", "absent.json", "data", $"App{At(at)}.index.json", "words of a message" }.Select((text, line) => new ExtractLiteral(text, [new ExtractLiteralPlace(line + 1)]))],
                }),
                Held($"p{At(at)}/data/index.json"),
                Held($"s{At(at)}/shared.json"),
            }).ToList();

        static (int Sets, int Edges, int Held) Joined(int projects)
        {
            var files = Tree(projects);
            var joined = CodeFileJoin.Of(files);
            var sets = new CodeFileSets(joined.Sets.Values);

            return (joined.Sets.Count, joined.Edges.Count, files.Sum(file => sets.Holding(file.Path, joined.Names.GetValueOrDefault(file.Path)).Count));
        }

        LinearWork.Holds(projects => () => Assert.Equal((projects + 2, projects * 5, projects * 3), Joined(projects)), 20, "a tree of projects joined");

        const int Projects = 40_000;

        var files = Tree(Projects);

        var joined = CodeFileJoin.Of(files);
        var sets = new CodeFileSets(joined.Sets.Values);
        var held = files.Sum(file => sets.Holding(file.Path, joined.Names.GetValueOrDefault(file.Path)).Count);

        // One of its data, of each project; one of what they all name; and one of what each embeds by a name that ends alike.
        Assert.Equal(Projects + 2, joined.Sets.Count);
        Assert.Contains("files:**/shared.json", joined.Sets.Keys);
        Assert.Contains("files:/*index.json", joined.Sets.Keys);
        Assert.Equal(Projects * 5, joined.Edges.Count);
        Assert.Equal(Projects * 3, held);
    }

    /// <summary>
    /// A project that copies ten thousand files of a folder, and leaves out as many others of it by their paths, is
    /// joined in work linear in them - each path, item, glob and file asked a counted step (<see cref="LinearWork.Holds"/>)
    /// - and so is asking each file whether the set holds it: a path left out is looked up.
    /// </summary>
    [Fact]
    public void ThousandsOfPathsLeftOut_AreLookedUp_AndNeverEachMatched()
    {
        static void Joined(int files)
        {
            var numbers = Enumerable.Range(0, files).Select(at => at.ToString(CultureInfo.InvariantCulture)).ToList();
            var held = numbers.SelectMany(at => new[] { Held($"src/app/data/in/{at}.json"), Held($"src/app/data/out/{at}.json") })
                .Append(Project(new ExtractItem(["data/**"], 1) { Except = [.. numbers.Select(at => $"data/out/{at}.json")], Copies = true, Seen = "seen/{name}{ext}" }))
                .ToList();

            var joined = CodeFileJoin.Of(held);
            var sets = new CodeFileSets(joined.Sets.Values);

            Assert.Equal(numbers.Select(at => $"src/app/data/in/{at}.json").Order(StringComparer.Ordinal), joined.Names.Keys.Order(StringComparer.Ordinal));
            Assert.Equal(files, held.Count(file => sets.Holding(file.Path, null).Count > 0));
        }

        LinearWork.Holds(files => () => Joined(files), 500, "a project's many paths left out, looked up");

        const int Files = 10_000;

        var numbers = Enumerable.Range(0, Files).Select(at => at.ToString(CultureInfo.InvariantCulture)).ToList();
        var files = numbers.SelectMany(at => new[] { Held($"src/app/data/in/{at}.json"), Held($"src/app/data/out/{at}.json") })
            .Append(Project(new ExtractItem(["data/**"], 1) { Except = [.. numbers.Select(at => $"data/out/{at}.json")], Copies = true, Seen = "seen/{name}{ext}" }))
            .ToList();

        var joined = CodeFileJoin.Of(files);
        var sets = new CodeFileSets(joined.Sets.Values);

        Assert.Equal(numbers.Select(at => $"src/app/data/in/{at}.json").Order(StringComparer.Ordinal), joined.Names.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(Files, files.Count(file => sets.Holding(file.Path, null).Count > 0));
    }

    private static string ProjectId => $"project:{App}";

    // ---- A join made again ----

    /// <summary>
    /// A join made again from another by the paths a change touched holds what the join of its whole tree holds - the
    /// edges, the sets, each file's names and what its node shows - as files come below where a project's items begin, the
    /// items name them otherwise, a file copied goes, another comes with the place its copies stand changed, and the
    /// project goes: the names below where the items begin made again with them, each embedded name and each copy given up
    /// with the name that gave it.
    /// </summary>
    [Fact]
    public void AJoinMadeAgain_HoldsWhatTheJoinOfItsWholeTreeHolds()
    {
        static CodeGraphFile Of(string embedded, string seen) => Project(
            new ExtractItem(["data/**"], 1) { Embedded = embedded },
            new ExtractItem(["../../shared/*.json"], 2) { Copies = true, Seen = seen });

        var reader = new CodeGraphFile(Reader, "t", new FileExtract([]) { Literals = [.. new[] { "App.data.b.json", "Res.a.json", "copied/", "kept/", "s.json" }.Select((text, at) => new ExtractLiteral(text, [new ExtractLiteralPlace(at + 1)]))] });
        CodeGraphFile[] first = [reader, Of("App.{dotted}{name}{ext}", "kept/{name}{ext}"), Held("src/app/data/a.json"), Held("shared/s.json")];
        var trees = new List<CodeGraphFile[]> { first };
        var changes = new List<(string Path, CodeGraphFile? Now)[]>();

        void Then(CodeGraphFile[] tree, params (string Path, CodeGraphFile? Now)[] change)
        {
            trees.Add(tree);
            changes.Add(change);
        }

        Then([.. trees[^1], Held("src/app/data/b.json")], ("src/app/data/b.json", Held("src/app/data/b.json")));
        Then([reader, Of("Res.{name}{ext}", "kept/{name}{ext}"), .. trees[^1][2..]], (App, Of("Res.{name}{ext}", "kept/{name}{ext}")));
        Then([.. trees[^1].Where(file => file.Path != "shared/s.json")], ("shared/s.json", null));
        Then([reader, Of("Res.{name}{ext}", "copied/{name}{ext}"), .. trees[^1][2..], Held("shared/t.json")], (App, Of("Res.{name}{ext}", "copied/{name}{ext}")), ("shared/t.json", Held("shared/t.json")));
        Then([.. trees[^1].Where(file => file.Path != App)], (App, null));

        var join = CodeFileJoin.Join(first);
        List<string> told = [Said(join.Joined)];

        for (var at = 0; at < changes.Count; at++)
        {
            join = join.Changed(changes[at]);
            told.Add(Said(join.Joined));
            Assert.Equal(Said(CodeFileJoin.Of(trees[at + 1])), told[^1]);
        }

        Assert.Equal(
            [
                "shared/s.json: src/app/kept/s.json;|src/app/data/a.json: ; App.data.a.json",
                "shared/s.json: src/app/kept/s.json;|src/app/data/a.json: ; App.data.a.json|src/app/data/b.json: ; App.data.b.json",
                "shared/s.json: src/app/kept/s.json;|src/app/data/a.json: ; Res.a.json|src/app/data/b.json: ; Res.b.json",
                "src/app/data/a.json: ; Res.a.json|src/app/data/b.json: ; Res.b.json",
                "shared/t.json: src/app/copied/t.json;|src/app/data/a.json: ; Res.a.json|src/app/data/b.json: ; Res.b.json",
                string.Empty,
            ],
            told.Select(said => said.Split('\n')[^1]));

        static string Said(CodeFilesJoined joined)
            => string.Join('\n', joined.Edges.Select(edge => string.Create(CultureInfo.InvariantCulture, $"{edge.From} {edge.Kind} {edge.To} {edge.Line} {edge.Confidence}")).Order(StringComparer.Ordinal))
                + "\n" + string.Join(' ', joined.Sets.Keys.Order(StringComparer.Ordinal))
                + "\n" + string.Join(' ', joined.Signs.Keys.Order(StringComparer.Ordinal))
                + "\n" + string.Join('|', joined.Names.OrderBy(names => names.Key, StringComparer.Ordinal).Select(names => $"{names.Key}: {string.Join(' ', names.Value.Copied)}; {string.Join(' ', names.Value.Embedded)}".TrimEnd()));
    }

    /// <summary>
    /// A join made again by the change of one file takes steps in what the change touches alone, however many files the tree
    /// holds: in trees of a hundred, two hundred and three hundred files below where a project's items begin, a file of
    /// them changed, one come and one gone each take as many steps at every size.
    /// </summary>
    [Fact]
    public void AJoinMadeAgain_TakesStepsInWhatItsChangeTouches_HoweverManyTheTreeHolds()
    {
        List<long[]> steps = [];

        foreach (var size in (int[])[100, 200, 300])
        {
            CodeGraphFile[] tree = [Project(new ExtractItem(["data/**"], 1) { Embedded = "App.{dotted}{name}{ext}" }, new ExtractItem(["data/*.json"], 2) { Copies = true }), .. Enumerable.Range(0, size).Select(at => Held($"src/app/data/f{at}.json"))];
            var join = CodeFileJoin.Join(tree);
            var changed = new CodeGraphFile("src/app/data/f0.json", "t", Text("data/f1.json"));

            steps.Add(
            [
                DssHarness.Core.Work.Counted(() => join.Changed([(changed.Path, changed)])),
                DssHarness.Core.Work.Counted(() => join.Changed([("src/app/data/new.json", Held("src/app/data/new.json"))])),
                DssHarness.Core.Work.Counted(() => join.Changed([("src/app/data/f1.json", null)])),
            ]);
        }

        Assert.Equal(steps[0], steps[1]);
        Assert.Equal(steps[0], steps[2]);
    }

    /// <summary>
    /// The files of a set of the names files are embedded by that begin alike are found by the beginning alone, the files
    /// so embedded each asked of the set by its names - the lookups read told by their keys: the place of the beginning's
    /// names (<see cref="KeptPrefixes.Values"/>), then each file's names - one embedded by the beginning whole none of
    /// them, as the set holds none such; and a file embedded so come tells the files of each beginning of its name altered,
    /// the one the set read among them, and a beginning's standing (<see cref="KeptPrefixes.Stands"/>) only where it was
    /// not before.
    /// </summary>
    [Fact]
    public void TheFilesOfASetOfEmbeddedNamesThatBeginAlike_AreFoundByTheBeginning_AndAFileEmbeddedSoAltersItsFiles()
    {
        static CodeGraphFile Of(params string[] files) => Project([.. files.Select((file, at) => new ExtractItem([$"data/{file}"], at + 1) { Embedded = file == "c.json" ? "App.Data." : $"App.Data.{file}" })]);

        var join = CodeFileJoin.Join([Of("a.json", "c.json"), Held("src/app/data/a.json"), Held("src/app/data/b.json"), Held("src/app/data/c.json"), Held("src/app/other.json")]);
        var set = new CodeFileSet("App.Data.*") { Embedded = true };
        var told = new List<(CodeFileJoin.Lookup Lookup, string Key)>();

        Assert.Equal(["src/app/data/a.json"], join.FilesOf(set, (lookup, key) => told.Add((lookup, key))));
        Assert.Equal([CodeFileJoin.Lookup.EmbeddedBegins, CodeFileJoin.Lookup.Names, CodeFileJoin.Lookup.Names], told.Select(one => one.Lookup));
        Assert.DoesNotContain("?", told[0].Key, StringComparison.Ordinal);
        Assert.Equal(["src/app/data/a.json", "src/app/data/c.json"], told.Skip(1).Select(one => one.Key));

        var again = join.Changed([(App, Of("a.json", "c.json", "b.json"))]);
        var altered = again.Altered.Where(one => one.Lookup == CodeFileJoin.Lookup.EmbeddedBegins).Select(one => one.Key).ToList();

        Assert.Equal(["src/app/data/a.json", "src/app/data/b.json"], again.FilesOf(set, (_, _) => { }));
        Assert.Contains(told[0].Key, altered);
        Assert.Equal(["?b.", "files", "files", "files"], altered.Select(key => key.IndexOf('?', StringComparison.Ordinal) is var at and >= 0 ? key[at..] : "files").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A file embedded by two names that begin alike, and end alike, is found by what they share while either is left: the
    /// project made to embed it by one of them alone, the join made again finds it by the beginning and by the ending as the
    /// join of the whole tree does - the file passed each place the names share twice, and is taken out of one only once
    /// neither name passes it.
    /// </summary>
    [Fact]
    public void AFileEmbeddedByTwoNamesThatBeginAndEndAlike_IsFoundByWhatTheyShare_WhileEitherIsLeft()
    {
        static CodeGraphFile Of(params string[] names) => Project([.. names.Select((name, at) => new ExtractItem(["data/a.json"], at + 1) { Embedded = name })]);

        var again = CodeFileJoin.Join([Of("App.Data.x.json", "App.Data.Other.x.json"), Held("src/app/data/a.json")]).Changed([(App, Of("App.Data.x.json"))]);
        var whole = CodeFileJoin.Join([Of("App.Data.x.json"), Held("src/app/data/a.json")]);

        foreach (var set in new[] { new CodeFileSet("App.Data.*") { Embedded = true }, new CodeFileSet("*x.json") { Embedded = true } })
        {
            Assert.Equal(["src/app/data/a.json"], whole.FilesOf(set, (_, _) => { }));
            Assert.Equal(["src/app/data/a.json"], again.FilesOf(set, (_, _) => { }));
        }
    }

    private static FileExtract Text(string written) => new([]) { Literals = [new ExtractLiteral(written, [new ExtractLiteralPlace(1)])] };

    private static CodeGraphFile Held(string path) => new(path, null, null);

    private static ExtractNode ProjectNode(string path) => new($"project:{path}", CodeNodeKinds.Project, path, path, 1, 1, path);

    private static CodeGraphFile Project(params ExtractItem[] items) => new(App, "project", new FileExtract([ProjectNode(App)]) { Items = items.Length > 0 ? items : null });

    /// <summary>What the reader of <paramref name="extract"/> reads in a tree of its project and <paramref name="files"/>, a space between them.</summary>
    private static string Read(FileExtract extract, string files)
        => Told(CodeFileJoin.Of([new CodeGraphFile(Reader, "t", extract), Project(), .. files.Split(' ').Select(Held)]));

    /// <summary>How sure each read of <paramref name="joined"/> is, and what it is of, by name.</summary>
    private static string Told(CodeFilesJoined joined)
        => string.Join(", ", joined.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Reads).OrderBy(edge => edge.To, StringComparer.Ordinal).Select(edge => $"{edge.Confidence} {edge.To}"));

    private static IEnumerable<string> Edges(CodeFilesJoined joined)
        => joined.Edges.Select(edge => string.Create(CultureInfo.InvariantCulture, $"{edge.From} {edge.Kind} {edge.To} {edge.Line}"));
}
