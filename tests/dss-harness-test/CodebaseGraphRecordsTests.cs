using System.Collections.Immutable;
using System.Numerics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DssHarness.Core;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// The codebase graph's model and records hold themselves to their shape: each thing an extract, a manifest, a stored
/// extract and a link result can get wrong is refused by name, and the ids, handles and digests are computed one way.
/// </summary>
public sealed class CodebaseGraphRecordsTests
{
    private static readonly string Blob = new('a', 40);

    private static readonly ExtractNode Node = new("toy:A", CodeNodeKinds.Type, "A", "A", 1, 3, "class A") { BodyStart = 2, Summary = "An A.", MinArity = 0, MaxArity = 1 };

    /// <summary>
    /// Each mark a node, a reference or a test's listing carries, by the property that says it: every one of them that is
    /// written, so one added later is asked after here with no row of its own.
    /// </summary>
    public static TheoryData<string, string> Marks()
    {
        var marks = new TheoryData<string, string>();

        foreach (var type in (Type[])[typeof(ExtractNode), typeof(ExtractReference), typeof(ExtractTest)])
        {
            foreach (var mark in type.GetProperties().Where(property => property.PropertyType == typeof(bool) && property.SetMethod is not null))
            {
                marks.Add(type.Name, mark.Name);
            }
        }

        return marks;
    }

    /// <summary>A mark the stored extract does not carry is lost as the graph is kept, and with it all that goes by it: each comes back as it was written.</summary>
    /// <param name="type">What carries it.</param>
    /// <param name="mark">The property that says it.</param>
    [Theory]
    [MemberData(nameof(Marks))]
    public void EachMark_IsReadBackFromTheStoredExtract(string type, string mark)
    {
        var (node, reference, test) = (Node with { }, new ExtractReference("toy:A", CodeEdgeKinds.Calls, "Go", 2), new ExtractTest([CodeTestFrameworks.XUnit]));
        object marked = type switch { nameof(ExtractNode) => node, nameof(ExtractReference) => reference, _ => test };
        var property = marked.GetType().GetProperty(mark)!;
        property.SetValue(marked, true);
        var back = JsonSerializer.Deserialize<FileExtract>(Json(new FileExtract([node with { Listed = test }]) { References = [reference] }), JsonStateFile.LineOptions)!;

        Assert.Equal(true, property.GetValue(type switch { nameof(ExtractNode) => back.Nodes[0], nameof(ExtractReference) => back.References[0], _ => back.Nodes[0].Listed! }));
    }

    /// <summary>What a group does as its file is loaded comes back from the stored extract, each statement and each call, with the ways what it names has a say in a variable by.</summary>
    [Fact]
    public void WhatLoadingAFileDoes_IsReadBackFromTheStoredExtract()
    {
        IReadOnlyList<ExtractLoaded> loaded = [new ExtractLoaded("mode") { Of = "0f" }, new ExtractLoaded("set")];
        var reference = new ExtractReference(Node.Id, CodeEdgeKinds.Calls, "Go", 2) { Way = 0 };
        var back = JsonSerializer.Deserialize<FileExtract>(Json(new FileExtract([Node with { AtLoad = loaded }]) { References = [reference], Ways = [new ExtractWay { To = [1] }, new ExtractWay { Variables = [Node.Id] }] }), JsonStateFile.LineOptions)!;

        Assert.Equal(loaded, back.Nodes[0].AtLoad!);
        Assert.Equal(0, back.References[0].Way);
        Assert.Equal([1], back.Ways![0].To!);
        Assert.Null(back.Ways[0].Variables);
        Assert.Null(back.Ways[1].To);
        Assert.Equal([Node.Id], back.Ways[1].Variables!);
    }

    /// <summary>An extract that names a way it does not hold, or whose way comes to a variable it does not, is refused with what is wrong.</summary>
    [Fact]
    public void AWayAnExtractDoesNotHold_IsRefused()
    {
        var sound = new FileExtract([Node]) { References = [new ExtractReference(Node.Id, CodeEdgeKinds.Calls, "Go", Node.Start) { Way = 0 }], Ways = [new ExtractWay { Variables = [Node.Id] }] };

        Assert.Null(sound.Problem("toy", Node.End));
        Assert.Equal("a reference to 'Go' has a way it does not hold", (sound with { Ways = null }).Problem("toy", Node.End));
        Assert.Equal("one of its ways is null, goes on by one it does not hold, or comes to a variable it holds no node of", (sound with { Ways = [new ExtractWay { To = [1] }] }).Problem("toy", Node.End));
        Assert.Equal("one of its ways is null, goes on by one it does not hold, or comes to a variable it holds no node of", (sound with { Ways = [new ExtractWay { Variables = ["toy:Gone"] }] }).Problem("toy", Node.End));
        Assert.Equal("it lists no way: where there is none, the list is absent", (sound with { Ways = [], References = [] }).Problem("toy", Node.End));
    }

    /// <summary>What a value is said to be where a test proves its class, beside the one it is declared of.</summary>
    private static readonly ExtractQualifier Proved = new(CodeQualifierKinds.Type, "Loud") { OfValue = true, Or = new ExtractQualifier(CodeQualifierKinds.Type, "Log") { OfValue = true } };

    /// <summary>What a package's exports give the names under it: a key with a target, one with a <c>*</c> and several, one with none; and how the lookup takes each path.</summary>
    private static ExtractAddressRoot Given => new("p/", "packages/p")
    {
        Exports = [new ExtractExport("./x", ["./x.js"]), new ExtractExport("./*.json", ["./c/*.json", "./*/*"]), new ExtractExport("./none", [])],
        Endings = [new ExtractEnding([".json"], []), new ExtractEnding([".js", ""], [".ts", ""])],
        Sequences = true,
    };

    /// <summary>
    /// Two address roots are one where every member is alike, each list by what it holds and its order: a file's own joined
    /// from two reads hold it once (<see cref="FileExtract.Joined"/>), and one with another key, target, ending or what an ending
    /// becomes is another.
    /// </summary>
    [Fact]
    public void AnAddressRoot_IsOneWithAnotherAlike_ByWhatItsListsHold()
    {
        Assert.Equal(Given, Given);
        Assert.Equal(Given.GetHashCode(), Given.GetHashCode());

        ExtractAddressRoot[] others =
        [
            Given with { Prefix = "q/" }, Given with { Directory = "." }, Given with { Whole = true }, Given with { Local = true }, Given with { AsCode = true }, Given with { Either = true }, Given with { Group = 1 }, Given with { Sequences = false }, Given with { NestedFirst = true }, Given with { Index = "tsconfig" }, Given with { MappedIndex = "tsconfig" }, Given with { DirectoryLookup = CodeDirectoryLookups.Configuration }, Given with { Mappings = Maps }, Given with { Mappings = Maps with { From = "." } },
            Given with { Exports = null }, Given with { Exports = [.. Given.Exports!.Reverse()] }, Given with { Exports = [.. Given.Exports!.Skip(1).Prepend(new ExtractExport("./x", ["./y.js"]))] },
            Given with { Exports = [.. Given.Exports!.Skip(1).Prepend(new ExtractExport("./y", ["./x.js"]))] },
            Given with { Endings = null }, Given with { Endings = [new ExtractEnding([".json"], []), new ExtractEnding([".js", ""], [".ts"])] }, Given with { Endings = [new ExtractEnding([".json"], []), new ExtractEnding([".js"], [".ts", ""])] },
        ];

        Assert.All(others, other => Assert.NotEqual(Given, other));
        Assert.Equal(others.Length, others.Distinct().Count());
    }

    /// <summary>A project's path mappings: two patterns, the second with no place, from a directory above, and how the lookup takes each path.</summary>
    private static ExtractPathMappings Maps
        => new("../lib", [new ExtractPathMapping("@app/*", ["src/*", "generated/*"]), new ExtractPathMapping("*", [])], [new ExtractEnding([".json"], []), new ExtractEnding([".js", ""], [".ts", ""])]);

    /// <summary>A project's path mappings are the same as others alike, by what each list holds and its order; from another directory, with another pattern, place or order of them, or another ending, they are others.</summary>
    [Fact]
    public void PathMappings_AreTheSameAsOthersAlike_ByWhatTheirListsHold()
    {
        Assert.Equal(Maps, Maps);
        Assert.Equal(Maps.GetHashCode(), Maps.GetHashCode());

        ExtractPathMappings[] others =
        [
            Maps with { From = "." }, Maps with { Patterns = [.. Maps.Patterns.Reverse()] }, Maps with { Patterns = [Maps.Patterns[0]] },
            Maps with { Patterns = [new ExtractPathMapping("@api/*", ["src/*", "generated/*"]), Maps.Patterns[1]] },
            Maps with { Patterns = [new ExtractPathMapping("@app/*", ["generated/*", "src/*"]), Maps.Patterns[1]] }, Maps with { Endings = [] }, Maps with { Endings = null },
        ];

        Assert.All(others, other => Assert.NotEqual(Maps, other));
        Assert.Equal(others.Length, others.Distinct().Count());
    }

    /// <summary>
    /// Each vocabulary's list holds every name the vocabulary declares, each once and nothing else - the edge kinds' list
    /// with their meanings among them - so a name added to one is never refused by the records, or left out of help, for
    /// want of its line in a list.
    /// </summary>
    [Fact]
    public void EachVocabularysList_HoldsEveryNameItDeclares_EachOnce()
    {
        static string[] Declared(Type vocabulary) =>
        [
            .. vocabulary.GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(field => field.IsLiteral && field.FieldType == typeof(string))
                .Select(field => (string)field.GetRawConstantValue()!)
                .Order(StringComparer.Ordinal),
        ];

        Assert.Equal(Declared(typeof(CodeEdgeKinds)), CodeEdgeKinds.Described.Select(described => described.Kind).Order(StringComparer.Ordinal));
        Assert.Equal(Declared(typeof(CodeEdgeKinds)), CodeEdgeKinds.All.Order(StringComparer.Ordinal));
        Assert.Equal(Declared(typeof(CodeConfidences)), CodeConfidences.All.Order(StringComparer.Ordinal));
        Assert.Equal(Declared(typeof(CodeFileStates)), CodeFileStates.All.Order(StringComparer.Ordinal));
        Assert.Equal(Declared(typeof(CodeImportForms)), CodeImportForms.All.Order(StringComparer.Ordinal));
        Assert.Equal(Declared(typeof(CodeQualifierKinds)), CodeQualifierKinds.All.Order(StringComparer.Ordinal));
        Assert.Equal(Declared(typeof(CodeTestFrameworks)), CodeTestFrameworks.All.Order(StringComparer.Ordinal));
        Assert.Equal(Declared(typeof(GraphAffectedDoubts)), GraphAffectedDoubts.All.Order(StringComparer.Ordinal));
        Assert.Equal(Declared(typeof(CodeNodeKinds)).Where(kind => kind is not (CodeNodeKinds.File or CodeNodeKinds.Files or CodeNodeKinds.Candidates or CodeNodeKinds.Generated)), CodeNodeKinds.Extracted.Order(StringComparer.Ordinal));
    }

    /// <summary>A sound extract has no problem; each way an extract can be wrong is refused, saying what is.</summary>
    [Fact]
    public void AnExtract_IsRefusedForEachThingItGetsWrong()
    {
        var sound = new FileExtract([Node, Node with { Id = "toy:A.b", Kind = CodeNodeKinds.Member, Name = "b", Qualified = "A.b", Start = 2, End = 3, Parent = "toy:A" }])
        {
            Scopes = [new ExtractScope("app", Open: true)],
            Imports = [new ExtractImport(CodeImportForms.Scope, "lib", 1) { Prefix = "l" }],
            AddressRoots = [new ExtractAddressRoot("package:x/", "lib")],
            References = [new ExtractReference("toy:A", CodeEdgeKinds.Calls, "Go", 2) { Arity = 1, Qualifier = new ExtractQualifier(CodeQualifierKinds.Named, "B") }],
            Generated = "a generator wrote it",
            Dynamic = [new ExtractDynamic(3, "a call through a pointer", "pointer-call")],
        };

        Assert.Null(sound.Problem("toy", 3));

        // The same read with the compiler: each of its references bound, to none where it names nothing.
        var compiled = sound with { Bound = true, References = [.. sound.References.Select(reference => reference with { Targets = [] })] };
        Assert.Null(compiled.Problem("toy", 3));
        Assert.Null((sound with { Nodes = [Node with { Summary = "An \U0001F600 A." }] }).Problem("toy", 3));
        Assert.Null((sound with { Nodes = [Node with { Exports = ["default"] }], AddressRoots = [new ExtractAddressRoot("pkg", "src/index.ts") { Whole = true, AsCode = true, Either = true }, Given with { Endings = null, Either = true, Sequences = false }], PathMappings = Maps }).Problem("toy", 3));
        Assert.Null((sound with { PathMappings = Maps with { Endings = null } }).Problem("toy", 3));

        // A prefix's roots of several in their groups' order, another prefix's and a root of no group between them, as a
        // package's exports, then its fields, then its index are declared.
        Assert.Null((sound with
        {
            AddressRoots =
            [
                new ExtractAddressRoot("p", "x.js") { Whole = true, AsCode = true, Either = true },
                new ExtractAddressRoot("q", "q.js") { Whole = true, AsCode = true, Either = true, Group = 1 },
                new ExtractAddressRoot("p", "esm/x.js") { Whole = true, AsCode = true, Either = true },
                new ExtractAddressRoot("p", "cjs/x.js") { Whole = true, AsCode = true, Either = true, Group = 1 },
                new ExtractAddressRoot("q", "q2.js") { Whole = true, AsCode = true, Either = true, Group = 2 },
                new ExtractAddressRoot("p", "lib/x.js") { Whole = true, AsCode = true, Either = true, Group = 1 },
                new ExtractAddressRoot("p", "index.js") { Whole = true, AsCode = true },
            ],
        }).Problem("toy", 3));
        Assert.Null((sound with { Literals = LiteralRow.Table(new LiteralRow("held by a node", 2, "toy:A.b"), new LiteralRow("held by the file", 3)) }).Problem("toy", 3));
        Assert.Null((sound with { NodesByValue = new HashSet<QualifiedName> { "toy:A.b" } }).Problem("toy", 3));
        Assert.Null((sound with { Nodes = [Node with { Selectors = ["app-cart", "x-1", "|money", "|$x_2"] }] }).Problem("toy", 3));

        // A chain of a type is written as links as a chain of a value or of a name is: the type the names its links write.
        Assert.Null((sound with { References = [.. sound.References, new ExtractReference("toy:A", CodeEdgeKinds.Calls, "Run", 2) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Type) { Link = 0 } }] }).Problem("toy", 3));

        // What a runner lists a test by is of a member that is one: marked so, one by its type, or one only a test type runs.
        var member = sound.Nodes[1];
        var listed = new ExtractTest([CodeTestFrameworks.NUnit, CodeTestFrameworks.XUnit]) { Groups = ["in", null], Name = "b", Title = "B", Cases = true, Tags = ["slow"] };
        Assert.Null((sound with { Nodes = [Node, member with { Test = true, Listed = listed }] }).Problem("toy", 3));
        Assert.Null((sound with { Nodes = [Node, member with { TestByType = true, Listed = new ExtractTest([]) }] }).Problem("toy", 3));
        Assert.Null((sound with { Nodes = [Node, member with { Listed = listed with { ByType = true } }] }).Problem("toy", 3));
        Assert.Null((sound with { Nodes = [Node, member with { TestByMacro = true, Listed = listed }] }).Problem("toy", 3));

        // Code a file's top runs may be declared in what runs it, as a component runs its own.
        Assert.Null((sound with { Nodes = [Node with { RunsNone = true, WithProject = true }, member with { WithHolder = true, WithProject = true, Top = true, Textual = true, Entry = true }] }).Problem("toy", 3));
        Assert.Null((sound with
        {
            Paths = [new ExtractPath("../data", 3) { Node = "toy:A", Beside = true }, new ExtractPath(".", 1) { Within = "**/*.json" }, new ExtractPath("..", 1) { Within = "*" }],
            Items =
            [
                new ExtractItem(["../../shared/**/*.json", "data/a.json", "."], 3) { Except = ["../../shared/old/**"], Seen = "seen/{dir}{name}{ext}", Copies = true, Embedded = "App.{dotted}{name}{ext}" },
                new ExtractItem(["protos/**/*.proto"], 1) { Builds = true, Embedded = "{path}" },
            ],
            Unread = "a shell",
        }).Problem("toy", 3));

        const string NoListed = "it says what a runner lists it by, and it is no member that is a test, nor one a test type or its macro makes one";
        const string NoByMacro = "it is a test by the macro it is written by, and it is no member a runner lists";
        const string NoGiven = "a name it gives each file is empty";
        const string NoSeen = "where the project sees a file is told from where it sees it";

        var wrong = new (FileExtract Extract, string Problem)[]
        {
            (sound with { Nodes = [Node with { Test = true, Listed = listed }] }, NoListed),
            (sound with { Nodes = [Node, member with { Listed = listed }] }, NoListed),
            (sound with { Nodes = [member with { Parent = null, Test = true, Listed = listed with { ByType = true } }] }, NoListed),
            (sound with { Nodes = [Node with { TestByMacro = true, Listed = listed }] }, NoByMacro),
            (sound with { Nodes = [Node, member with { TestByMacro = true }] }, NoByMacro),
            (sound with { Nodes = [Node with { Kind = CodeNodeKinds.Namespace }, member with { Listed = listed with { ByType = true } }] }, "its node 'toy:A.b' is a test only a test type runs, and 'toy:A', which holds it, is no type"),
            (sound with { Nodes = [Node, member with { Test = true, Listed = new ExtractTest([CodeTestFrameworks.XUnit, "mine"]) }] }, "the frameworks a runner lists it by are not all ones of xunit, "),
            (sound with { Nodes = [Node, member with { Test = true, Listed = new ExtractTest(null!) }] }, "the frameworks a runner lists it by are not all ones of xunit, "),
            (sound with { Nodes = [Node, member with { Test = true, Listed = listed with { Tags = ["", "slow"] } }] }, "a tag a test of it carries is empty"),
            (sound with { Nodes = [Node, member with { Test = true, Listed = listed with { Name = "" } }] }, "a name a runner lists it by is empty"),
            (sound with { Nodes = [Node, member with { Test = true, Listed = listed with { BuiltOn = true } }] }, "it is run only by a type built on the one that holds it, and not only by a test type"),
            (sound with { Nodes = [Node, member with { Test = true, Listed = listed with { Title = "" } }] }, "a name a runner lists it by is empty"),
            (sound with { Nodes = [Node, member with { Test = true, Listed = listed with { Name = "b\uD83D" } }] }, "a surrogate cut from its pair"),
            (sound with { Nodes = [Node, member with { Test = true, Listed = listed with { Title = "b\uD83D" } }] }, "a surrogate cut from its pair"),
            (sound with { Nodes = [Node, member with { Test = true, Listed = listed with { Tags = ["b\uD83D"] } }] }, "a surrogate cut from its pair"),
            (sound with { Nodes = [Node, member with { Test = true, Listed = listed with { Groups = ["b\uD83D", "in"] } }] }, "a surrogate cut from its pair"),
            (sound with { Nodes = [Node, member with { RunsNone = true }] }, "a runner runs no test of it but of the types built on it, and a node of kind 'member' is no type"),
            (sound with { Nodes = [Node with { Kind = CodeNodeKinds.Namespace, WithProject = true }] }, "its project runs it, and a node of kind 'namespace' is neither a type nor a member"),
            (sound with { Nodes = [Node with { WithHolder = true }] }, "what makes or runs what it is declared in runs it, and a node of kind 'type' is no member"),
            (sound with { Nodes = [Node with { Top = true }] }, "it stands for what its file's top does, it is text that takes its name's place, or a program begins at it, and a node of kind 'type' is no member"),
            (sound with { Nodes = [Node with { Textual = true }] }, "it stands for what its file's top does, it is text that takes its name's place, or a program begins at it, and a node of kind 'type' is no member"),
            (sound with { Nodes = [Node with { Entry = true }] }, "it stands for what its file's top does, it is text that takes its name's place, or a program begins at it, and a node of kind 'type' is no member"),
            (sound with { BuiltInCalls = [] }, "it lists no call of a function its language gives: where there is none, the list is absent"),
            (sound with { BuiltInCalls = [null!] }, "it holds a call of a function its language gives that is null"),
            (sound with { BuiltInCalls = [new ExtractBuiltInCall("", 1)] }, "a function its language gives that it calls has no name"),
            (sound with { BuiltInCalls = [new ExtractBuiltInCall("builtins.repr", 4)] }, "it calls 'builtins.repr' on line 4, outside the file's 3"),
            (sound with { BuiltInCalls = [new ExtractBuiltInCall("builtins.repr", 1) { Node = "toy:Gone" }] }, "'builtins.repr' is called by 'toy:Gone', which it holds no node of"),
            (sound with { Paths = [] }, "it lists no path its code makes: where there is none, the list is absent"),
            (sound with { Paths = [null!] }, "it holds a path that is null"),
            (sound with { Paths = [new ExtractPath("", 1)] }, "the path '' its code makes: it has no names: a path that says none is '.'"),
            (sound with { Paths = [new ExtractPath("data/./a", 1)] }, "the path 'data/./a' its code makes: its names are not cleaned"),
            (sound with { Paths = [new ExtractPath(".", 1) { Beside = true }] }, "the path '.' its code makes: it names nothing, and says nothing of what is read where it begins"),
            (sound with { Paths = [new ExtractPath("../..", 1)] }, "the path '../..' its code makes: it names nothing, and says nothing of what is read where it begins"),
            (sound with { Paths = [new ExtractPath("data", 1) { Within = "../*" }] }, "the path 'data' its code makes: what is read below it, '../*', holds a '..' segment"),
            (sound with { Paths = [new ExtractPath("data", 1) { Within = "" }] }, "the path 'data' its code makes: what is read below it, '', is empty"),
            (sound with { Paths = [new ExtractPath("data", 4)] }, "the path 'data' its code makes: it begins on line 4, outside the file's 3"),
            (sound with { Paths = [new ExtractPath("data", 1) { Node = "toy:Z" }] }, "the path 'data' its code makes is made by 'toy:Z', which it holds no node of"),
            (sound with { Paths = [new ExtractPath("data\uD83D", 1)] }, "a surrogate cut from its pair"),
            (sound with { Paths = [new ExtractPath("data", 1) { Within = "*\uD83D" }] }, "a surrogate cut from its pair"),
            (sound with { Items = [] }, "it lists nothing its project takes in: where there is nothing, the list is absent"),
            (sound with { Items = [null!] }, "it holds an item that is null"),
            (sound with { Items = [new ExtractItem([], 2)] }, "what its project takes in on line 2: it names no file"),
            (sound with { Items = [new ExtractItem(["data"], 2) { Except = [] }] }, "what its project takes in on line 2: it leaves nothing out, and lists what it does"),
            (sound with { Items = [new ExtractItem(["data", "./data"], 2)] }, "what its project takes in on line 2: './data' is not cleaned"),
            (sound with { Items = [new ExtractItem(["data"], 2) { Except = [""] }] }, "what its project takes in on line 2: '' is not cleaned"),
            (sound with { Items = [new ExtractItem(["../data/a**"], 2)] }, "what its project takes in on line 2: '../data/a**' holds '**' inside a segment"),
            (sound with { Items = [new ExtractItem(["data"], 2) { Except = ["a**"] }] }, "what its project takes in on line 2: 'a**' holds '**' inside a segment"),
            (sound with { Items = [new ExtractItem(["data"], 2) { Seen = "" }] }, NoGiven),
            (sound with { Items = [new ExtractItem(["data"], 2) { Embedded = "" }] }, NoGiven),
            (sound with { Items = [new ExtractItem(["data"], 2) { Seen = "{path}" }] }, NoSeen),
            (sound with { Items = [new ExtractItem(["data"], 2) { Seen = "x/{dotted}" }] }, NoSeen),
            (sound with { Items = [new ExtractItem(["data"], 4)] }, "what its project takes in on line 4: it is on line 4, outside the file's 3"),
            (sound with { Items = [new ExtractItem(["data"], 1) { Except = ["x\uD83D"] }] }, "a surrogate cut from its pair"),
            (sound with { Items = [new ExtractItem(["data"], 1) { Seen = "x\uD83D" }] }, "a surrogate cut from its pair"),
            (sound with { Items = [new ExtractItem(["data"], 1) { Embedded = "x\uD83D" }] }, "a surrogate cut from its pair"),
            (sound with { Unread = " " }, "it says its code is in a language nothing reads and not which"),
            (sound with { Unread = "a shell\uD83D" }, "a surrogate cut from its pair"),
            (sound with { Nodes = [Node, Node] }, "two of its nodes are 'toy:A'"),
            (sound with { Nodes = [Node with { Id = "" }] }, "it has no id"),
            (sound with { Nodes = [Node with { Id = "other:A" }] }, "its id does not begin 'toy:'"),
            (sound with { Nodes = [Node with { Kind = CodeNodeKinds.File }] }, "its kind is 'file'"),
            (sound with { Nodes = [Node with { Name = " " }] }, "it has no name"),
            (sound with { Nodes = [Node with { Name = "Sure?\nIt cannot be undone." }] }, "its name is not one line"),
            (sound with { Nodes = [Node with { Qualified = "messages.Sure?\rIt cannot be undone." }] }, "its name is not one line"),
            (sound with { Nodes = [Node with { End = 4 }] }, "its lines 1-4 are not lines of the file's 3"),
            (sound with { Nodes = [Node with { Start = 0 }] }, "its lines 0-3 are not lines"),
            (sound with { Nodes = [Node with { Start = 3, End = 2 }] }, "its lines 3-2 are not lines"),
            (sound with { Nodes = [Node with { BodyStart = 4 }] }, "its body begins on line 4"),
            (sound with { Nodes = [Node with { Signature = "class\nA" }] }, "its signature is not one line"),
            (sound with { Nodes = [Node with { Summary = "one\rtwo" }] }, "its summary is not one line"),
            (sound with { Nodes = [Node with { MinArity = -1 }] }, "its arity is no range"),
            (sound with { Nodes = [Node with { MinArity = 2, MaxArity = 1 }] }, "its arity is no range"),
            (sound with { Nodes = [Node with { MinArity = null, MaxArity = 1 }] }, "its arity is no range"),
            (sound with { Nodes = [Node with { Digest = "ABC" }] }, "its digest is no SHA-256"),
            (sound with { Nodes = [Node with { ValueType = " " }] }, "its value's type is empty"),
            (sound with { Nodes = [Node with { MinArity = 0, Returns = " " }] }, "the type it returns is empty, or it is called by none"),
            (sound with { Nodes = [Node with { MinArity = null, MaxArity = null, Returns = "A" }] }, "the type it returns is empty, or it is called by none"),
            (sound with { Nodes = [Node with { MinArity = 0, ByReference = [] }] }, "an argument it takes by reference is before its first, or it is called by none"),
            (sound with { Nodes = [Node with { MinArity = 0, ByReference = [-1] }] }, "an argument it takes by reference is before its first, or it is called by none"),
            (sound with { Nodes = [Node with { MinArity = null, MaxArity = null, ByReferenceFrom = 0 }] }, "an argument it takes by reference is before its first, or it is called by none"),
            (sound with { Nodes = [Node with { MinArity = 0, Rebinds = [] }] }, "an argument it binds is before its first, or it is called by none"),
            (sound with { References = [new ExtractReference("toy:A", CodeEdgeKinds.Calls, "f", 1) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Value) { OfThis = true } }] }, "its qualifier is reached as a base, and names no type"),
            (sound with { Changes = [] }, "it lists no change of a variable, no condition or no global"),
            (sound with { Changes = [new ExtractChange("other", "f")] }, "is of no kind there is, or names nothing"),
            (sound with { Changes = [new ExtractChange(CodeChangeKinds.Method, "f") { Next = 0 }] }, "is followed by one that is not after it"),
            (sound with { Changes = [new ExtractChange(CodeChangeKinds.Assertion, "f") { On = "A", Of = "B" }] }, "is of no kind there is, or names nothing"),
            (sound with { Changes = [new ExtractChange(CodeChangeKinds.Method, "f") { On = "A" }] }, "is of no kind there is, or names nothing"),
            (sound with { ByDeclaration = true, References = [new ExtractReference("toy:A", CodeEdgeKinds.Calls, "f", 1) { Qualifier = Proved with { Proven = 0 } }] }, "is said on a condition the extract does not hold"),
            (sound with { Unless = [new ExtractUnless(0, 1)] }, "is of no change it holds, or of a condition not before it"),
            (sound with { Unless = [new ExtractUnless(0, 0) { Before = 0 }] }, "is of no change it holds, or of a condition not before it"),
            (sound with { Globals = ["$x", "$x"] }, "a global its functions name is empty, or named twice"),
            (sound with { References = [new ExtractReference("toy:A", CodeEdgeKinds.Calls, "f", 1) { Qualifier = Proved }] }, "and only a file bound by its declarations does"),
            (sound with { ByDeclaration = true, References = [new ExtractReference("toy:A", CodeEdgeKinds.Calls, "f", 1) { Qualifier = Proved with { Unless = 0 } }] }, "is said on a condition the extract does not hold"),
            (sound with { ByDeclaration = true, References = [new ExtractReference("toy:A", CodeEdgeKinds.Calls, "f", 1) { Qualifier = Proved with { Kind = CodeQualifierKinds.Value, OfValue = false } }] }, "names no type it is proved to be"),
            (sound with { ByDeclaration = true, References = [new ExtractReference("toy:A", CodeEdgeKinds.Calls, "f", 1) { Qualifier = Proved with { Or = Proved } }] }, "or more than one thing more"),
            (sound with { ByDeclaration = true, References = [new ExtractReference("toy:A", CodeEdgeKinds.Calls, "f", 1) { Qualifier = Proved with { Or = new ExtractQualifier(CodeQualifierKinds.Value) { Link = 0 } } }] }, "what no reference before it gives"),
            (sound with { Nodes = [Node with { Extends = "" }] }, "the type it extends is empty"),
            (sound with { Nodes = [Node with { SeenIn = " " }] }, "the scope it is seen in is empty"),
            (sound with { Nodes = [Node with { SeenIn = "lib\uD83D" }] }, "a surrogate cut from its pair"),
            (sound with { Nodes = [Node with { Exports = [] }] }, "a name it is exported by is empty, or it lists none"),
            (sound with { Nodes = [Node with { Exports = ["default", " "] }] }, "a name it is exported by is empty, or it lists none"),
            (sound with { Nodes = [Node with { Exports = ["x\uD83D"] }] }, "a surrogate cut from its pair"),
            (sound with { Nodes = [Node with { Selectors = ["cart"] }] }, "a selector it declares names no element with a dash and no pipe after a bar, or it declares none"),
            (sound with { Nodes = [Node with { Selectors = ["app-cart", ".cart"] }] }, "a selector it declares names no element with a dash and no pipe after a bar, or it declares none"),
            (sound with { Nodes = [Node with { Selectors = ["|"] }] }, "a selector it declares names no element with a dash and no pipe after a bar, or it declares none"),
            (sound with { Nodes = [Node with { Selectors = ["|1x"] }] }, "a selector it declares names no element with a dash and no pipe after a bar, or it declares none"),
            (sound with { Nodes = [Node with { Selectors = [] }] }, "a selector it declares names no element with a dash and no pipe after a bar, or it declares none"),
            (sound with { Nodes = [Node with { ValueType = "x\uD83D" }] }, "a surrogate cut from its pair"),
            (sound with { Nodes = [Node, Node with { Id = "toy:B", Parent = "toy:Z" }] }, "is declared inside 'toy:Z', which it holds no node of"),
            (sound with { Nodes = [Node with { End = 2 }, Node with { Id = "toy:B", Start = 2, End = 3, Parent = "toy:A" }] }, "whose lines do not hold it"),
            (sound with { Nodes = [Node with { Parent = "toy:A" }] }, "its node 'toy:A' is declared inside itself, through 'toy:A'"),
            (sound with { Nodes = [Node with { Parent = "toy:B" }, Node with { Id = "toy:B", Parent = "toy:A" }] }, "is declared inside itself, through"),
            (sound with { Nodes = [Node with { Summary = "cut \uD83D" }] }, "it holds text that is no whole UTF-16, a surrogate cut from its pair: 'cut \uD83D'"),
            (sound with { Nodes = [Node with { Name = "\uDE00x" }] }, "a surrogate cut from its pair"),
            (sound with { References = [new ExtractReference("toy:A", CodeEdgeKinds.Calls, "Go\uD83D", 1)] }, "a surrogate cut from its pair"),
            (sound with { Scopes = [new ExtractScope(" ", Open: true)] }, "it holds a scope with no name"),
            (sound with { Scopes = [new ExtractScope("app", true), new ExtractScope("app", false)] }, "it declares the scope 'app' twice"),
            (sound with { Imports = [new ExtractImport("wildcard", "lib", 1)] }, "its form is 'wildcard'"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Relative, " ", 1)] }, "it names nothing"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Own, "db", 1)] }, "it is of a name of its package's own, which begins with # and holds more after it"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Own, "#", 1)] }, "it is of a name of its package's own, which begins with # and holds more after it"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Scope, "lib", 4)] }, "it is on line 4, outside the file's 3"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Scope, "lib", 1) { Prefix = "" }] }, "its prefix is empty"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Relative, "a.props", 1) { From = " " }] }, "the directory it is looked for from is empty"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Relative, "a.props", 1) { From = "..\uD83D" }] }, "a surrogate cut from its pair"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Ending, "a.props", 1) { From = ".." }] }, "it is looked for in the directories above one, which only a path relative to the file, and no place of a layout, is"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Relative, "a.props", 1) { From = "..", Layout = true }] }, "it is looked for in the directories above one, which only a path relative to the file, and no place of a layout, is"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Relative, "a.props", 1) { EveryLevel = true, Fallback = true }] }, "it is looked for at every level above the file, which only a path relative to the file is, of no nearest one, no place of a layout, and standing in for no other"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Ending, "x.h", 1) { Fallback = true }] }, "its import of 'x.h' stands in for the import before it, and no import of a file is before it"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Scope, "lib", 1), new ExtractImport(CodeImportForms.Ending, "x.h", 1) { Fallback = true }] }, "no import of a file is before it"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Relative, "x.h", 1), new ExtractImport(CodeImportForms.Scope, "lib", 1) { Fallback = true }] }, "it is of a scope, and stands in for another import: only an import of a file does"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Scope, "lib", 1) { Export = true }] }, "it is of a scope, and is an export: only an import of a file is exported"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Relative, "x.dart", 1) { Export = true, Prefix = "p" }] }, "it is an export with a prefix"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Scope, "lib", 1) { Shares = true }] }, "it is of a scope, and shares its imports: only a file's are shared"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Relative, "x.dart", 1) { Shares = true, Export = true }] }, "it shares its imports, and is an export or has a prefix or a filter"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Relative, "x.dart", 1) { Shares = true, Prefix = "p" }] }, "it shares its imports, and is an export or has a prefix or a filter"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Relative, "x.dart", 1) { Shares = true, Show = ["A"] }] }, "it shares its imports, and is an export or has a prefix or a filter"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Relative, "x.dart", 1) { Shares = true, Hide = ["A"] }] }, "it shares its imports, and is an export or has a prefix or a filter"),
            (sound with { AddressRoots = [new ExtractAddressRoot("package:x/", "")] }, "an address root with no prefix or no directory"),
            (sound with { AddressRoots = [Given with { Exports = null }] }, "its address root of 'p/': it has endings of the files its exports give, and no exports"),
            (sound with { AddressRoots = [new ExtractAddressRoot("p/", "lib") { Sequences = true }] }, "its address root of 'p/': it says how its exports read a name, and has no exports"),
            (sound with { AddressRoots = [Given with { AsCode = true }] }, "its address root of 'p/': its file is tried as code tries a path, which only a whole address's is"),
            (sound with { AddressRoots = [new ExtractAddressRoot("p/", "lib") { Either = true }] }, "its address root of 'p/': it is one of the files its address may be, which only a root of every file's imports, whole or with exports, is"),
            (sound with { AddressRoots = [new ExtractAddressRoot("p", "x.js") { Whole = true, Local = true, Either = true }] }, "its address root of 'p': it is one of the files its address may be, which only a root of every file's imports, whole or with exports, is"),
            (sound with { AddressRoots = [new ExtractAddressRoot("p", "x.js") { Whole = true, AsCode = true, Group = 1 }] }, "its address root of 'p': it stands in a group of the files its address may be past the first, which only a whole address's root of them does"),
            (sound with { AddressRoots = [Given with { Endings = null, Either = true, Sequences = false, Group = 1 }] }, "its address root of 'p/': it stands in a group of the files its address may be past the first, which only a whole address's root of them does"),
            (sound with { AddressRoots = [new ExtractAddressRoot("p", "x.js") { Whole = true, AsCode = true, Either = true, Group = -1 }] }, "its address root of 'p' stands in the group -1 of the files its address may be, after one of a later group of that prefix, or below 0: the groups of one prefix stand in their order"),
            (sound with { AddressRoots = [new ExtractAddressRoot("p", "cjs/x.js") { Whole = true, AsCode = true, Either = true, Group = 1 }, new ExtractAddressRoot("p", "x.js") { Whole = true, AsCode = true, Either = true }] }, "its address root of 'p' stands in the group 0 of the files its address may be, after one of a later group of that prefix, or below 0: the groups of one prefix stand in their order"),
            (sound with { AddressRoots = [new ExtractAddressRoot("p", "x.js") { Whole = true, AsCode = true, Either = true }, new ExtractAddressRoot("p", "cjs/x.js") { Whole = true, AsCode = true, Either = true, Group = 1 }, new ExtractAddressRoot("p", "y.js") { Whole = true, AsCode = true, Either = true }] }, "its address root of 'p' stands in the group 0 of the files its address may be, after one of a later group of that prefix, or below 0: the groups of one prefix stand in their order"),
            (sound with { AddressRoots = [new ExtractAddressRoot("p/", "lib") { NestedFirst = true }] }, "its address root of 'p/': it leaves a name to a package.json of the directory it names, and has no path mappings"),
            (sound with { AddressRoots = [new ExtractAddressRoot("p/", "lib") { Index = "tsconfig" }] }, "its address root of 'p/': it asks its path mappings for a file of the directory an address names, and has none, or names no file there"),
            (sound with { AddressRoots = [new ExtractAddressRoot("p/", "lib") { Mappings = Maps, Index = "a/tsconfig" }] }, "its address root of 'p/': it asks its path mappings for a file of the directory an address names, and has none, or names no file there"),
            (sound with { AddressRoots = [new ExtractAddressRoot("p/", "lib") { Mappings = Maps, Index = ".." }] }, "its address root of 'p/': it asks its path mappings for a file of the directory an address names, and has none, or names no file there"),
            (sound with { AddressRoots = [new ExtractAddressRoot("p/", "lib") { Mappings = Maps, Index = "\uD83D" }] }, "a surrogate cut from its pair"),
            (sound with { AddressRoots = [new ExtractAddressRoot("p/", "lib") { MappedIndex = "tsconfig" }] }, "its address root of 'p/': it asks its path mappings again for a file of each directory they give, and has none, asks them for a directory's file in place of an address's, or names no file there"),
            (sound with { AddressRoots = [new ExtractAddressRoot("p/", "lib") { Mappings = Maps, Index = "tsconfig", MappedIndex = "tsconfig" }] }, "its address root of 'p/': it asks its path mappings again for a file of each directory they give, and has none, asks them for a directory's file in place of an address's, or names no file there"),
            (sound with { AddressRoots = [new ExtractAddressRoot("p/", "lib") { Mappings = Maps, MappedIndex = "." }] }, "its address root of 'p/': it asks its path mappings again for a file of each directory they give, and has none, asks them for a directory's file in place of an address's, or names no file there"),
            (sound with { AddressRoots = [new ExtractAddressRoot("p/", "lib") { Mappings = Maps, MappedIndex = "\uD83D" }] }, "a surrogate cut from its pair"),
            (sound with { AddressRoots = [new ExtractAddressRoot("p/", ".") { Mappings = Maps, MappedIndex = "tsconfig", DirectoryLookup = "nothing" }] }, "its address root of 'p/': it tries its own directory by a lookup of what that directory is loaded as, which only a root of its file's own directory that asks its path mappings for a directory's file does, by a lookup there is"),
            (sound with { AddressRoots = [new ExtractAddressRoot("p/", ".") { Mappings = Maps, DirectoryLookup = CodeDirectoryLookups.Configuration }] }, "its address root of 'p/': it tries its own directory by a lookup of what that directory is loaded as, which only a root of its file's own directory that asks its path mappings for a directory's file does, by a lookup there is"),
            (sound with { AddressRoots = [new ExtractAddressRoot("p/", "lib") { Mappings = Maps, Index = "tsconfig", DirectoryLookup = CodeDirectoryLookups.Configuration }] }, "its address root of 'p/': it tries its own directory by a lookup of what that directory is loaded as, which only a root of its file's own directory that asks its path mappings for a directory's file does, by a lookup there is"),
            (sound with { AddressRoots = [Given with { Mappings = Maps }] }, "its address root of 'p/': it has path mappings, which only a root of the names under a package with no exports has, whose prefix ends with /"),
            (sound with { AddressRoots = [new ExtractAddressRoot("p", "lib") { Mappings = Maps }] }, "its address root of 'p': it has path mappings, which only a root of the names under a package with no exports has, whose prefix ends with /"),
            (sound with { AddressRoots = [new ExtractAddressRoot("p/", "lib") { Mappings = Maps with { Patterns = [] } }] }, "its address root of 'p/': its path mappings: they have no pattern: where there is none, they are absent"),
            (sound with { AddressRoots = [new ExtractAddressRoot("p/", "lib") { Mappings = Maps with { Patterns = [new ExtractPathMapping("\uD83D", [])] } }] }, "a surrogate cut from its pair"),
            (sound with { AddressRoots = [Given with { Whole = true }] }, "its address root of 'p/': it has exports, which only a root of the names under a package has, whose prefix ends with /"),
            (sound with { AddressRoots = [Given with { Prefix = "p" }] }, "its address root of 'p': it has exports, which only a root of the names under a package has, whose prefix ends with /"),
            (sound with { AddressRoots = [Given with { Exports = [new ExtractExport("x", [])] }] }, "its address root of 'p/': a key of its exports does not begin with ., or a target of one is empty"),
            (sound with { AddressRoots = [Given with { Exports = [new ExtractExport("./x", ["./x.js", ""])] }] }, "its address root of 'p/': a key of its exports does not begin with ., or a target of one is empty"),
            (sound with { AddressRoots = [Given with { Exports = [new ExtractExport("./x", []), new ExtractExport("./y", []), new ExtractExport("./x", ["./x.js"])] }] }, "its address root of 'p/': it has a key of its exports twice"),
            (sound with { AddressRoots = [Given with { Endings = [new ExtractEnding([], [".js"])] }] }, "its address root of 'p/': the endings of the files its exports give hold one of no ending, or one that is null"),
            (sound with { AddressRoots = [Given with { Either = true }] }, "its address root of 'p/': whether it is one of the files its address may be is not whether its exports are code's, which have no endings: code's lookup takes each file they give, and every other lookup the first"),
            (sound with { AddressRoots = [Given with { Endings = null }] }, "its address root of 'p/': whether it is one of the files its address may be is not whether its exports are code's, which have no endings: code's lookup takes each file they give, and every other lookup the first"),
            (sound with { AddressRoots = [Given with { Endings = null, Either = true }] }, "its address root of 'p/': whether it says how its exports read a name as a lookup of its own does is not whether they are a lookup of its own's, which has endings: code's, of none, reads no $ sequence, and TypeScript's own reads them"),
            (sound with { AddressRoots = [Given with { Sequences = false }] }, "its address root of 'p/': whether it says how its exports read a name as a lookup of its own does is not whether they are a lookup of its own's, which has endings: code's, of none, reads no $ sequence, and TypeScript's own reads them"),
            (sound with { AddressRoots = [Given with { Exports = [new ExtractExport("./\uD83D", [])] }] }, "a surrogate cut from its pair"),
            (sound with { AddressRoots = [Given with { Exports = [new ExtractExport("./x", ["./\uD83D"])] }] }, "a surrogate cut from its pair"),
            (sound with { AddressRoots = [Given with { Endings = [new ExtractEnding([""], [".\uD83D"])] }] }, "a surrogate cut from its pair"),
            (sound with { PathMappings = Maps with { From = " " } }, "its path mappings: they are from a directory that is empty"),
            (sound with { PathMappings = Maps with { Patterns = [] } }, "its path mappings: they have no pattern: where there is none, they are absent"),
            (sound with { PathMappings = Maps with { Patterns = [new ExtractPathMapping("x", [null!])] } }, "its path mappings: a pattern of them, its places or one of those is null"),
            (sound with { PathMappings = Maps with { Patterns = [new ExtractPathMapping("x", []), new ExtractPathMapping("y", []), new ExtractPathMapping("x", ["x.js"])] } }, "its path mappings: they have a pattern twice"),
            (sound with { PathMappings = Maps with { Endings = [new ExtractEnding([], [".js"])] } }, "its path mappings: the endings of the files they give hold one of no ending, or one that is null"),
            (sound with { PathMappings = Maps with { From = "\uD83D" } }, "a surrogate cut from its pair"),
            (sound with { PathMappings = Maps with { Patterns = [new ExtractPathMapping("\uD83D", [])] } }, "a surrogate cut from its pair"),
            (sound with { PathMappings = Maps with { Patterns = [new ExtractPathMapping("x", ["\uD83D"])] } }, "a surrogate cut from its pair"),
            (sound with { PathMappings = Maps with { Endings = [new ExtractEnding([""], [".\uD83D"])] } }, "a surrogate cut from its pair"),
            (sound with { References = [new ExtractReference("toy:Z", CodeEdgeKinds.Calls, "Go", 1)] }, "is made from 'toy:Z', which it holds no node of"),
            (sound with { References = [new ExtractReference("toy:A", CodeEdgeKinds.Dispatches, "Go", 1)] }, "its kind is 'dispatches'"),
            (sound with { References = [new ExtractReference("toy:A", CodeEdgeKinds.Calls, "", 1)] }, "it names nothing"),
            (sound with { References = [new ExtractReference("toy:A", CodeEdgeKinds.Calls, "Go", 0)] }, "it is on line 0"),
            (sound with { References = [new ExtractReference("toy:A", CodeEdgeKinds.Calls, "Go", 1) { Arity = -1 }] }, "its arity is below zero"),
            (sound with { References = [new ExtractReference("toy:A", CodeEdgeKinds.Calls, "Go", 1) { Qualifier = new ExtractQualifier("super") }] }, "its qualifier's kind is 'super'"),
            (sound with { References = [new ExtractReference("toy:A", CodeEdgeKinds.Calls, "Go", 1) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Prefix) }] }, "its qualifier names nothing"),
            (sound with { References = [new ExtractReference("toy:A", CodeEdgeKinds.Calls, "Go", 1) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Named, " ") }] }, "its qualifier names nothing"),
            (sound with { References = [new ExtractReference("toy:A", CodeEdgeKinds.Calls, "Go", 1) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Type) }] }, "its qualifier names nothing"),
            (sound with { References = [new ExtractReference("toy:A", CodeEdgeKinds.Calls, "Go", 1) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Value, "") }] }, "its qualifier's name is empty"),
            (sound with { References = [new ExtractReference("toy:A", CodeEdgeKinds.Calls, "Go", 1) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Scope, " ") }] }, "its qualifier's name is empty"),
            (sound with { References = [new ExtractReference("toy:A", CodeEdgeKinds.Calls, "Go", 1) { Qualifier = new ExtractQualifier(CodeQualifierKinds.This, " ") }] }, "its qualifier's name is empty"),
            (sound with { References = [.. sound.References, new ExtractReference("toy:A", CodeEdgeKinds.Calls, "Run", 2) { Qualifier = new ExtractQualifier(CodeQualifierKinds.This) { Link = 0 } }] }, "a reference to 'Run' links its qualifier of kind 'this', and only a chain of a value, of a name or of a type is written as links"),
            (sound with { References = [.. sound.References, new ExtractReference("toy:A", CodeEdgeKinds.Calls, "Run", 2) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Type, "B") { Link = 0 } }] }, "a reference to 'Run' links its qualifier and names 'B' too: a linked chain's names are its links'"),
            (sound with { Generated = " " }, "it says it is generated and not why"),
            (sound with { Gives = new ExtractSettings("Py test", 0, new Dictionary<string, IReadOnlyList<string>>()) }, "it gives settings of the kind 'Py test', which is no kind's name"),
            (sound with { Gives = new ExtractSettings("pytest", -1, new Dictionary<string, IReadOnlyList<string>>()) }, "it gives settings of 'pytest' at the rank -1, below zero"),
            (sound with { Gives = new ExtractSettings("pytest", 0, new Dictionary<string, IReadOnlyList<string>> { [" "] = ["test_*.py"] }) }, "it gives a setting of 'pytest' with no name, or with no words"),
            (sound with { Dynamic = [new ExtractDynamic(1, "", "macro")] }, "it marks a line dynamic and not why"),
            (sound with { Dynamic = [new ExtractDynamic(9, "macro", "macro")] }, "it marks line 9 dynamic, outside its 3 lines"),
            (sound with { Literals = LiteralRow.Table(new LiteralRow("value", 2, "toy:Z")) }, "its literal 'value' is held by 'toy:Z', which it holds no node of"),
            (sound with { Nodes = [Node with { Selectors = ["app-cart", " "] }] }, "a selector it declares names no element with a dash and no pipe after a bar, or it declares none"),
            (sound with { Nodes = [Node with { Kind = CodeNodeKinds.Namespace, TestByType = true }] }, "it is a test by its type, and a node of kind 'namespace' is neither a type nor a member a type holds"),
            (sound with { Nodes = [Node with { Id = "toy:b", Kind = CodeNodeKinds.Member, Name = "b", Qualified = "b", TestByType = true }] }, "its node 'toy:b': it is a member that is a test by its type, and no type holds it"),
            (sound with { Nodes = [Node with { Kind = CodeNodeKinds.Namespace }, Node with { Id = "toy:A.b", Kind = CodeNodeKinds.Member, Name = "b", Qualified = "A.b", Start = 2, End = 3, Parent = "toy:A", TestByType = true }] }, "its node 'toy:A.b' is a test by its type, and 'toy:A', which holds it, is no type"),
            (sound with { Nodes = [Node with { Kind = CodeNodeKinds.Namespace, TestBase = true }] }, "it is a type tests are built on, and a node of kind 'namespace' is no type"),
            (sound with { Nodes = [Node, Node with { Id = "toy:A.b", Kind = CodeNodeKinds.Member, Name = "b", Qualified = "A.b", Start = 2, End = 3, Parent = "toy:A", TestBase = true }] }, "it is a type tests are built on, and a node of kind 'member' is no type"),
            (sound with { Nodes = [Node with { Joined = true }] }, "it is the own member of the type it extends, and it extends none"),
            (sound with { Nodes = [Node with { Kind = CodeNodeKinds.Namespace, MembersByReceiver = true }] }, "its members are reached by a receiver alone, and a node of kind 'namespace' is no type, nor a member that extends one"),
            (sound with { Nodes = [Node, Node with { Id = "toy:A.b", Kind = CodeNodeKinds.Member, Name = "b", Qualified = "A.b", Start = 2, End = 3, Parent = "toy:A", MembersByReceiver = true }] }, "its members are reached by a receiver alone, and a node of kind 'member' is no type, nor a member that extends one"),
            (sound with { Nodes = [Node with { Templates = [] }] }, "a template it names is empty, or it names none"),
            (sound with { Nodes = [Node with { Templates = [""] }] }, "a template it names is empty, or it names none"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Relative, "m.py", 1) { Published = true, Prefix = "m" }] }, "it takes the names a file publishes, and so names no prefix, filters none and stands for nothing else"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Relative, "m.py", 1) { Published = true, Show = ["A"] }] }, "it takes the names a file publishes, and so names no prefix, filters none and stands for nothing else"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Relative, "m.py", 1) { Published = true, Export = true }] }, "it takes the names a file publishes, and so names no prefix, filters none and stands for nothing else"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Scope, "lib", 1) { Published = true }] }, "it is of a scope, and takes the names a file publishes: only an import of a file does"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Scope, "lib", 1) { Layout = true }] }, "it names a place of a layout, which only a path relative to the file does"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Rooted, "m.py", 1) { Layout = true }] }, "it names a place of a layout, which only a path relative to the file does"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Relative, "m.py", 1) { Layout = true, Export = true }] }, "it names a place a name is looked for, which is no export: an export names a file"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Relative, "m.py", 1) { Binds = true, Show = ["A"] }] }, "its prefix stands for the one name it shows, and so it has a prefix and shows one name, hiding none"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Relative, "m.py", 1) { Binds = true, Prefix = "A", Show = ["A", "B"] }] }, "its prefix stands for the one name it shows, and so it has a prefix and shows one name, hiding none"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Relative, "m.py", 1) { Binds = true, Prefix = "A", Show = ["A"], Hide = ["B"] }] }, "its prefix stands for the one name it shows, and so it has a prefix and shows one name, hiding none"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Scope, "lib", 1) { Binds = true, Prefix = "A", Show = ["A"] }] }, "its prefix stands for a name a file shows, which only an import of a file that is no export does"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Scope, "lib", 1) { Either = true }] }, "it is one of two places a name may stand at, which only an import of a file that is no export is"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Relative, "m.py", 1) { Either = true, Export = true }] }, "it is one of two places a name may stand at, which only an import of a file that is no export is"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Directory, "tests", 1) { Serves = "fixtures" }] }, "it serves the references of the qualifier 'fixtures', which is none of"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Relative, "m.py", 1) { Serves = CodeQualifierKinds.Fixture }] }, "it serves one qualifier's references, which only an import of a directory's every file, made for that directory's files alone, does"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Relative, "m.py", 1) { Serves = CodeQualifierKinds.Fixture, Export = true }] }, "it serves one qualifier's references, which only an import of a directory's every file, made for that directory's files alone, does"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Directory, "tests", 1) { Serves = CodeQualifierKinds.Fixture, Global = true }] }, "it serves one qualifier's references, which only an import of a directory's every file, made for that directory's files alone, does"),
            (sound with { Published = ["A", " "] }, "a name it publishes is empty"),
            (sound with { Published = ["A\uD83D"] }, "a surrogate cut from its pair"),
            (sound with { PublishesTaken = true }, "it publishes what its imports take, and publishes nothing of its own"),
            (sound with { LeftOut = [] }, "a name of the code no build compiles is empty, named twice or out of ordinal order, or it names none"),
            (sound with { LeftOut = ["A", ""] }, "a name of the code no build compiles is empty, named twice or out of ordinal order, or it names none"),
            (sound with { LeftOut = ["A", "A"] }, "a name of the code no build compiles is empty, named twice or out of ordinal order, or it names none"),
            (sound with { LeftOut = ["b", "A"] }, "a name of the code no build compiles is empty, named twice or out of ordinal order, or it names none"),
            (sound with { LeftOut = ["A\uD83D"] }, "a surrogate cut from its pair"),
            (sound with { ProjectsAt = [] }, "a directory of a project it installs is empty, or it names none"),
            (sound with { ProjectsAt = ["../lib", " "] }, "a directory of a project it installs is empty, or it names none"),
            (sound with { ProjectsAt = ["lib\uD83D"] }, "a surrogate cut from its pair"),
            (sound with { LayoutRoots = [] }, "a root of its layout it names is empty, or it names none"),
            (sound with { LayoutRoots = ["src", ""] }, "a root of its layout it names is empty, or it names none"),
            (sound with { LayoutRoots = ["src\uD83D"] }, "a surrogate cut from its pair"),
            (sound with { Sees = [] }, "a build unit it sees is empty or named twice, or it names none"),
            (sound with { Sees = ["Retail", " "] }, "a build unit it sees is empty or named twice, or it names none"),
            (sound with { Sees = ["Retail", "Retail"] }, "a build unit it sees is empty or named twice, or it names none"),
            (sound with { Sees = ["Retail\uD83D"] }, "a surrogate cut from its pair"),
            (sound with { NodesByValue = new HashSet<QualifiedName>() }, "it names the nodes whose code binds a value's members as C# does, and none, or the whole file binds so"),
            (sound with { InstancesByValue = true, NodesByValue = new HashSet<QualifiedName> { "toy:A.b" } }, "it names the nodes whose code binds a value's members as C# does, and none, or the whole file binds so"),
            (sound with { NodesByValue = new HashSet<QualifiedName> { "toy:Gone" } }, "it says the code of 'toy:Gone' binds a value's members as C# does, which it holds no node of"),
            (sound with { LoadRoots = [new ExtractRoot("src"), new ExtractRoot("src")] }, "a root a runner names what it loads from that it gives is null, empty or not cleaned, or given twice"),
            (sound with { LoadRoots = [new ExtractRoot("src/../lib")] }, "a root a runner names what it loads from that it gives is null, empty or not cleaned, or given twice"),
            (sound with { LoadRoots = [new ExtractRoot(" ") { Beside = true }] }, "a root a runner names what it loads from that it gives is null, empty or not cleaned, or given twice"),
            (sound with { LoadRoots = [new ExtractRoot("src\uD83D")] }, "a surrogate cut from its pair"),
            (sound with { DirectoryFiles = [] }, "what it says its directory is loaded as is none, is of a lookup that is none of code, main, configuration or given twice, or names no file, or one empty, not cleaned or twice"),
            (sound with { DirectoryFiles = [new ExtractDirectoryFiles("entry", ["a.js"])] }, "what it says its directory is loaded as is none, is of a lookup that is none of code, main, configuration or given twice, or names no file, or one empty, not cleaned or twice"),
            (sound with { DirectoryFiles = [new ExtractDirectoryFiles(CodeDirectoryLookups.Main, [])] }, "what it says its directory is loaded as is none, is of a lookup that is none of code, main, configuration or given twice, or names no file, or one empty, not cleaned or twice"),
            (sound with { DirectoryFiles = [new ExtractDirectoryFiles(CodeDirectoryLookups.Main, ["./a.js"])] }, "what it says its directory is loaded as is none, is of a lookup that is none of code, main, configuration or given twice, or names no file, or one empty, not cleaned or twice"),
            (sound with { DirectoryFiles = [new ExtractDirectoryFiles(CodeDirectoryLookups.Main, ["a.js", "a.js"])] }, "what it says its directory is loaded as is none, is of a lookup that is none of code, main, configuration or given twice, or names no file, or one empty, not cleaned or twice"),
            (sound with { DirectoryFiles = [new ExtractDirectoryFiles(CodeDirectoryLookups.Main, ["a.js"]), new ExtractDirectoryFiles(CodeDirectoryLookups.Main, ["b.js"])] }, "what it says its directory is loaded as is none, is of a lookup that is none of code, main, configuration or given twice, or names no file, or one empty, not cleaned or twice"),
            (sound with { DirectoryFiles = [new ExtractDirectoryFiles(CodeDirectoryLookups.Main, ["a\uD83D.js"])] }, "a surrogate cut from its pair"),
            (sound with { OwnNames = [new ExtractExport("db", ["./db.js"])] }, "a name of its package's own it gives does not begin with # or is given twice, or what one gets is empty"),
            (sound with { OwnNames = [new ExtractExport("#", ["./db.js"])] }, "a name of its package's own it gives does not begin with # or is given twice, or what one gets is empty"),
            (sound with { OwnNames = [new ExtractExport("#db", [" "])] }, "a name of its package's own it gives does not begin with # or is given twice, or what one gets is empty"),
            (sound with { OwnNames = [new ExtractExport("#db", []), new ExtractExport("#db", ["./db.js"])] }, "a name of its package's own it gives does not begin with # or is given twice, or what one gets is empty"),
            (sound with { OwnNames = [new ExtractExport("#db", ["./db\uD83D.js"])] }, "a surrogate cut from its pair"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Relative, "x/package.json", 1) { Through = "entry" }] }, "it is of what the file it names says its directory is loaded as by 'entry', which is none of code, main, configuration"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Scope, "lib", 1) { Through = CodeDirectoryLookups.Main }] }, "it is of what the file it names says its directory is loaded as, which only an import of one place, by a path, an address or a name of its package's own, is"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Relative, "x", 1) { TypeScript = true }] }, "it is read as TypeScript reads what another file says of its target"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Mapped, "@x", 1) { Through = CodeDirectoryLookups.Code }] }, "it is of what the file it names says its directory is loaded as, which only an import of one place, by a path, an address or a name of its package's own, is"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Relative, "package.json", 1) { Through = CodeDirectoryLookups.Main, EveryLevel = true }] }, "it is of what the file it names says its directory is loaded as, which only an import of one place, by a path, an address or a name of its package's own, is"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Relative, "package.json", 1) { Through = CodeDirectoryLookups.Main, RootFrom = "vite.config.ts" }] }, "it is of what the file it names says its directory is loaded as, which only an import of one place, by a path, an address or a name of its package's own, is"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Own, "#db", 1) { Through = CodeDirectoryLookups.Code }] }, "it is a name of its package's own a tool's lookup takes, which is no lookup of code: an import of code says none, and a tool's is read as no language reads one"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Own, "#db", 1) { Through = CodeDirectoryLookups.Configuration, TypeScript = true }] }, "it is a name of its package's own a tool's lookup takes, which is no lookup of code: an import of code says none, and a tool's is read as no language reads one"),
            (sound with { Code = new ExtractCode([], []) }, "what of the files below it its project builds as its code: it names no language whose files it says of"),
            (sound with { Code = new ExtractCode(["csharp", "csharp"], []) }, "what of the files below it its project builds as its code: a language whose files it says of is empty or named twice"),
            (sound with { Code = new ExtractCode([" "], []) }, "what of the files below it its project builds as its code: a language whose files it says of is empty or named twice"),
            (sound with { Code = new ExtractCode(["csharp"], null!) }, "what of the files below it its project builds as its code: it lists no steps: where its items take nothing, the list is empty"),
            (sound with { Code = new ExtractCode(["csharp"], [null!]) }, "what of the files below it its project builds as its code: it holds a step that is null"),
            (sound with { Code = new ExtractCode(["csharp"], [new ExtractCodeStep(["gen/**"])]) { ByPlace = true } }, "what of the files below it its project builds as its code: it says nothing where a file stands does not: where so, it is absent"),
            (sound with { Code = new ExtractCode(["csharp"], [new ExtractCodeStep([])]) }, "what of the files below it its project builds as its code: it names no file"),
            (sound with { Code = new ExtractCode(["csharp"], [new ExtractCodeStep(["gen/**"]) { Except = [] }]) }, "what of the files below it its project builds as its code: it leaves nothing out, and lists what it does"),
            (sound with { Code = new ExtractCode(["csharp"], [new ExtractCodeStep(["gen/**"]) { Out = true, Except = ["gen/a.cs"] }]) }, "what of the files below it its project builds as its code: it takes files out, and leaves some of them out"),
            (sound with { Code = new ExtractCode(["csharp"], [new ExtractCodeStep(["../shared/a.cs"])]) }, "what of the files below it its project builds as its code: '../shared/a.cs' is not cleaned, or names no file below the project's folder"),
            (sound with { Code = new ExtractCode(["csharp"], [new ExtractCodeStep(["gen/./a.cs"])]) }, "what of the files below it its project builds as its code: 'gen/./a.cs' is not cleaned, or names no file below the project's folder"),
            (sound with { Code = new ExtractCode(["csharp"], [new ExtractCodeStep(["gen/**"]) { Except = ["."] }]) }, "what of the files below it its project builds as its code: '.' is not cleaned, or names no file below the project's folder"),
            (sound with { Code = new ExtractCode(["csharp"], [new ExtractCodeStep(["gen/a**.cs"])]) }, "what of the files below it its project builds as its code: 'gen/a**.cs' holds '**' inside a segment"),
            (sound with { Code = new ExtractCode(["csharp"], [new ExtractCodeStep(["gen\uD83D.cs"])]) }, "a surrogate cut from its pair"),
            (sound with { Code = new ExtractCode(["csharp\uD83D"], []) }, "a surrogate cut from its pair"),
            (sound with { Generates = [] }, "it names no language a generator writes code in: where there is none, the list is absent"),
            (sound with { Generates = ["csharp", "csharp"] }, "a language it says a generator writes code in is empty, or named twice"),
            (sound with { Generates = [" "] }, "a language it says a generator writes code in is empty, or named twice"),
            (sound with { Generates = ["csharp\uD83D"] }, "a surrogate cut from its pair"),
            (sound with { SaysOfCode = true, Code = new ExtractCode(["csharp"], []) }, "it says which of the code below it is its own, as a project does, and that it may say so of the projects that import it, as a file they import does"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Scope, "System", 1) { Of = "csharp" }] }, "it is made by the files of another language, which only an import every file of a language makes, naming that language, is"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Scope, "System", 1) { Global = true, Of = " " }] }, "it is made by the files of another language, which only an import every file of a language makes, naming that language, is"),
            (sound with { Imports = [new ExtractImport(CodeImportForms.Scope, "System", 1) { Global = true, Of = "csharp\uD83D" }] }, "a surrogate cut from its pair"),
            (sound with { Dynamic = [new ExtractDynamic(1, "a computed __all__", null!)] }, "it marks line 1 dynamic and names no kind of what it saw"),
            (sound with { Dynamic = [new ExtractDynamic(1, "a computed __all__", " ")] }, "it marks line 1 dynamic with a kind that is empty"),
            (sound with { Dynamic = [new ExtractDynamic(1, "a computed __all__", "computed\uD83D")] }, "a surrogate cut from its pair"),
            (sound with { Dynamic = [new ExtractDynamic(1, "a type's members", "reflection") { Node = "toy:Gone" }] }, "it marks line 1 in 'toy:Gone', which it holds no node of"),
            (sound with { Nodes = [Node with { Anonymous = true }] }, "it is an anonymous function, and a node of sub-kind '' is no delegate"),
        };

        Assert.All(wrong, pair => Assert.Contains(pair.Problem, pair.Extract.Problem("toy", 3), StringComparison.Ordinal));
    }

    /// <summary>
    /// A chain goes on as a link from a reference only where that reference's qualifier writes names - one of its own, or a
    /// link to one that writes them in turn (<see cref="ExtractQualifier.WritesNames"/>): the one rule the extract holds every
    /// link to and every reader asks before it writes one, so a reader never writes a link the extract refuses.
    /// </summary>
    /// <param name="kind">The kind of the qualifier a chain links to.</param>
    /// <param name="name">The name it writes; none where it writes none.</param>
    /// <param name="linked">Whether it links on to a reference made before it.</param>
    /// <param name="writes">Whether it writes names.</param>
    [Theory]
    [InlineData(CodeQualifierKinds.Value, null, false, false)]
    [InlineData(CodeQualifierKinds.Value, "cart", false, true)]
    [InlineData(CodeQualifierKinds.Value, null, true, true)]
    [InlineData(CodeQualifierKinds.Named, "app", false, true)]
    [InlineData(CodeQualifierKinds.Named, null, true, true)]
    [InlineData(CodeQualifierKinds.Type, null, true, true)]
    [InlineData(CodeQualifierKinds.This, null, false, false)]
    [InlineData(CodeQualifierKinds.This, "cart", false, true)]
    [InlineData(CodeQualifierKinds.Base, null, false, false)]
    public void AChainLinksOn_OnlyFromAQualifierThatWritesNames(string kind, string? name, bool linked, bool writes)
    {
        var qualifier = new ExtractQualifier(kind, name is null ? null : QualifiedName.Of(name)) { Link = linked ? 0 : null };
        var extract = new FileExtract([Node])
        {
            References =
            [
                new ExtractReference("toy:A", CodeEdgeKinds.Uses, "app", 1) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Named, "root") },
                new ExtractReference("toy:A", CodeEdgeKinds.Uses, "lines", 2) { Qualifier = qualifier },
                new ExtractReference("toy:A", CodeEdgeKinds.Calls, "Go", 3) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Value) { Link = 1 } },
            ],
        };

        Assert.Equal(writes, qualifier.WritesNames);
        Assert.Equal(
            writes ? null : "a reference to 'Go' links its qualifier to the reference to 'lines', whose qualifier writes no name",
            extract.Problem("toy", 3));
    }

    /// <summary>
    /// Which nodes' code binds a value's members as C# does, where a file's parts do not all bind so - a Razor file's C# beside a
    /// script - is written by the store, each node by its place, and read back as it was; moved, each id follows its node; and an
    /// extract that binds so as a whole, or not at all, writes none.
    /// </summary>
    [Fact]
    public void TheNodesWhoseCodeBindsAValuesMembersAsCSharpDoes_AreWrittenByTheStore_AndReadBackAsTheyWere()
    {
        var extract = new FileExtract([Node, Node with { Id = "toy:A.b", Kind = CodeNodeKinds.Member, Name = "b", Qualified = "A.b", Start = 2, End = 3, Parent = "toy:A" }])
        {
            NodesByValue = new HashSet<QualifiedName> { "toy:A.b" },
        };

        var text = Json(extract);
        var back = JsonSerializer.Deserialize<FileExtract>(text, JsonStateFile.LineOptions)!;

        Assert.Null(extract.Problem("toy", 3));
        Assert.Null(back.Problem("toy", 3));
        Assert.Equal(text, Json(back));
        Assert.False(back.InstancesByValue);
        Assert.Equal([false, true], back.Nodes.Select(node => back.InstancesByValueAt(node.Id)));

        var moved = back.Renamed(name => QualifiedName.Of($"{name.Whole()}2"));
        Assert.Equal([("toy:A2", false), ("toy:A.b2", true)], moved.Nodes.Select(node => (node.Id.Whole(), moved.InstancesByValueAt(node.Id))));

        Assert.DoesNotContain("nodesByValue", Json(extract with { NodesByValue = null, InstancesByValue = true }), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("nodesByValue", Json(extract with { NodesByValue = null }), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Every field an extract may set is written by the store and read back as it was: a node's element selectors, its templates, the
    /// type it extends, whether its members are reached by a receiver alone, whether it is a test by its type and whether tests are built on it,
    /// the names it parametrizes the tests of the types built on it by, whether it is the own member of the type it extends; an import's prefix
    /// standing for the name it shows, whether its names are its importers' too, whether it takes a file's published names, whether it
    /// names a place of a layout, whether it is one of two places, whether it is under a root of the layout and the qualifier it
    /// serves, whether it is looked for at every level above the file, the folder it stands under, the configuration it is named from
    /// the roots of, the lookup it is what its target's directory is loaded as by, and whether it is an address read
    /// from the file's own; what a directory is loaded as; the roots a configuration gives; what a package's exports give, and how a lookup takes each path they give; a reference that is a probe, one made around its node, and one to a generator's mark; the names a file publishes, whether what its imports take
    /// is among them, whether its names are bound within it, whether it keeps its names' kinds apart, whether it writes its type names whole,
    /// whether it binds by its declarations alone, what a member of it returns, what its path mappings say, whether its directory is a unit of its layout and the roots it declares, the build units it sees; a mark's kind, the node it is in, and whether it is code
    /// nothing reads; what a runner lists each test by, each group once, however many tests are in it, one code names among them; what
    /// runs a node besides what names it; whether a literal is part of a path, and the paths its code makes; what its project takes in; and
    /// that its language is one nothing reads. Written again, the extract read back is the very text it was read from; renamed,
    /// each id of a node it holds is given the new one - a mark's node too - and an id of code
    /// outside is kept.
    /// </summary>
    [Fact]
    public void EveryFieldOfAnExtract_IsWrittenByTheStore_AndReadBackAsItWas()
    {
        var extract = new FileExtract(
        [
            Node with { Selectors = ["app-cart", "cart-view"], Templates = ["cart.html"], MembersByReceiver = true, TestByType = true, TestBase = true },
            Node with { Id = "toy:A.b", Kind = CodeNodeKinds.Member, Name = "b", Qualified = "A.b", Start = 2, End = 3, Parent = "toy:A", Extends = "Shape", Joined = true, MembersByReceiver = true, MinArity = 0, Returns = "Shape", ByReference = [0, 2], ByReferenceFrom = 3, Rebinds = [1] },
        ])
        {
            Imports =
            [
                new ExtractImport(CodeImportForms.Relative, "lines.py", 1) { Prefix = "Line", Show = ["Line"], Binds = true, Reexports = true, Layout = true, Either = true },
                new ExtractImport(CodeImportForms.Relative, "stars.py", 1) { Published = true, Reexports = true },
                new ExtractImport(CodeImportForms.Rooted, "pkg/cart.py", 2) { Fallback = true },
                new ExtractImport(CodeImportForms.Directory, "tests", 1) { Serves = CodeQualifierKinds.Fixture },
                new ExtractImport(CodeImportForms.Relative, "a.props", 1) { From = ".." },
                new ExtractImport(CodeImportForms.Relative, "global.json", 1) { EveryLevel = true },
                new ExtractImport(CodeImportForms.Relative, "Dockerfile", 1) { Under = "web" },
                new ExtractImport(CodeImportForms.Relative, "setup.ts", 1) { RootFrom = "../vite.config.ts" },
                new ExtractImport(CodeImportForms.Address, "pkg/sub/package.json", 1) { Through = CodeDirectoryLookups.Main },
                new ExtractImport(CodeImportForms.RelativeAddress, "item.json", 1) { Fallback = true },
                new ExtractImport(CodeImportForms.Scope, "System", 1) { Global = true, Of = "csharp" },
            ],
            References =
            [
                new ExtractReference("toy:A.b", CodeEdgeKinds.Overrides, "b", 2) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Base), Probe = true },
                new ExtractReference("toy:A.b", CodeEdgeKinds.References, "Shape", 2) { Around = true, At = 17 },
                new ExtractReference("toy:A", CodeEdgeKinds.References, "GeneratedRegexAttribute", 1) { Generator = true },
                new ExtractReference("toy:A.b", CodeEdgeKinds.Calls, "log", 2) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Type, "Log") { OfValue = true } },
                new ExtractReference("toy:A.b", CodeEdgeKinds.Calls, "log", 3) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Type, "Log") { OfValue = true, Unless = 1, Proven = 2, Or = new ExtractQualifier(CodeQualifierKinds.Value) { Link = 3, Unless = 0 } } },
                new ExtractReference("toy:A.b", CodeEdgeKinds.Calls, "make", 3) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Type, "Log") { OfThis = true } },
            ],
            Changes = [new ExtractChange(CodeChangeKinds.Function, "swap") { Argument = 1, Closure = true, Next = 1 }, new ExtractChange(CodeChangeKinds.Global, "$x"), new ExtractChange(CodeChangeKinds.Assertion, "is") { On = "A", Of = "B", Through = "C" }],
            Unless = [new ExtractUnless(0, 1), new ExtractUnless(1, 2) { Before = 0, Also = 0 }, new ExtractUnless(2, 3)],
            Globals = ["$x", "*"],
            LeftOut = ["Old", "older"],
            AddressRoots = [Given, Given with { Prefix = "q/", Endings = null, Either = true, Sequences = false }, new ExtractAddressRoot("p", "x.js") { Whole = true, Local = true, AsCode = true }, new ExtractAddressRoot("g", "g.js") { Whole = true, AsCode = true, Either = true, Group = 1 }, new ExtractAddressRoot("p/", ".") { Mappings = Maps, NestedFirst = true }, new ExtractAddressRoot("q/", ".") { Mappings = Maps, Index = "tsconfig" }, new ExtractAddressRoot("r/", ".") { Mappings = Maps, MappedIndex = "tsconfig", DirectoryLookup = CodeDirectoryLookups.Configuration }],
            PathMappings = Maps,
            Published = ["A", "b"],
            PublishesTaken = true,
            BoundWithin = true,
            KindsApart = true,
            WrittenWhole = true,
            ByDeclaration = true,
            FolderUnit = true,
            TestsBelow = true,
            Gives = new ExtractSettings("pytest", 2, new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { ["python_files"] = ["check_*.py", "tests.py"], ["python_classes"] = [] }),
            LayoutRoots = ["src", "."],
            ProjectsAt = ["../lib"],
            LoadRoots = [new ExtractRoot("src") { Beside = true }, new ExtractRoot(".")],
            DirectoryFiles = [new ExtractDirectoryFiles(CodeDirectoryLookups.Code, ["src/a.ts", "a.js"]), new ExtractDirectoryFiles(CodeDirectoryLookups.Main, ["a.js"])],
            OwnNames = [new ExtractExport("#db", ["./src/db.js", "@acme/db"]), new ExtractExport("#lib/*", [])],
            Sees = ["Retail", "Shared"],
            Dynamic =
            [
                new ExtractDynamic(3, "a module's __all__ the code computes", "computed-exports"),
                new ExtractDynamic(3, "a type's members listed", "reflection") { Node = "toy:A.b" },
                new ExtractDynamic(3, "a block in another language", "blocks") { Unread = true },
                new ExtractDynamic(1, "its tool is not installed here: install it", CodeGraphResolverMarks.PartlyBound),
            ],
            Literals = [new ExtractLiteral("data", [new ExtractLiteralPlace(2) { Node = "toy:A.b", Joined = true }, new ExtractLiteralPlace(3) { Node = "toy:A.b", Binds = new ExtractBinding(1) }])],
            Paths =
            [
                new ExtractPath("../data/a.json", 2) { Node = "toy:A.b", Beside = true, Binds = new ExtractBinding(1) { Under = "Payments.Retry" } },
                new ExtractPath(".", 3) { Within = "**/*.json", Open = true },
            ],
            Items =
            [
                new ExtractItem(["../shared/**", "data/a.json"], 1) { Except = ["../shared/old/*"], Seen = "{dir}{name}{ext}", Copies = true, Embedded = "App.{dotted}{name}{ext}" },
                new ExtractItem(["protos/*.proto"], 2) { Builds = true },
            ],
            Unread = "a shell",
            Lack = new ExtractLack("toy", "its tool is not installed here: install it") { Project = "src/toy.proj" },
            Generates = ["csharp"],
            SaysOfCode = true,
            TakesUnseenCode = true,
            ProjectsUnseen = true,
        };

        Assert.Null(extract.Problem("toy", 3));

        var text = Json(extract);
        var back = JsonSerializer.Deserialize<FileExtract>(text, JsonStateFile.LineOptions)!;

        Assert.Equal(text, Json(back));
        Assert.Equal(extract.DirectoryFiles!, back.DirectoryFiles!);
        Assert.Equal(extract.References[4], back.References[4]);
        Assert.Equal((extract.Changes, extract.Unless, extract.Globals), (back.Changes, back.Unless, back.Globals), (one, other) => one.Item1!.SequenceEqual(other.Item1!) && one.Item2!.SequenceEqual(other.Item2!) && one.Item3!.SequenceEqual(other.Item3!));
        Assert.Equal([1], back.Nodes[1].Rebinds!);
        Assert.True(back.References[5].Qualifier!.OfThis);
        Assert.Equal(([0, 2], 3), (back.Nodes[1].ByReference!.ToArray(), back.Nodes[1].ByReferenceFrom!.Value), (one, other) => one.Item1.SequenceEqual(other.Item1) && one.Item2 == other.Item2);
        Assert.Equal(extract.OwnNames!, back.OwnNames!);
        Assert.Empty(JsonSerializer.Deserialize<FileExtract>(Json(extract with { OwnNames = [] }), JsonStateFile.LineOptions)!.OwnNames!);
        Assert.Equal(extract.LoadRoots!, back.LoadRoots!);
        Assert.Equal(
            extract.Imports.Select(import => (import.Form, import.Target, import.Under, import.RootFrom, import.Through)),
            back.Imports.Select(import => (import.Form, import.Target, import.Under, import.RootFrom, import.Through)));
        Assert.Equal(extract.Lack, back.Lack);
        Assert.Equal([null, 17, null, null, null, null], back.References.Select(reference => reference.At));
        Assert.Equal(["app-cart", "cart-view"], back.Nodes[0].Selectors!);
        Assert.Equal(["cart.html"], back.Nodes[0].Templates!);
        Assert.Equal(("Shape", true), (back.Nodes[1].Extends, back.Nodes[1].Joined));
        Assert.Equal([(true, true, true), (true, false, false)], back.Nodes.Select(node => (node.MembersByReceiver, node.TestByType, node.TestBase)));

        var anonymous = new FileExtract([Node, Node with { Id = "toy:A.<lambda1>", Kind = CodeNodeKinds.Member, Name = "<lambda1>", Qualified = "A.<lambda1>", Start = 2, End = 2, Signature = "lambda x:", Parent = "toy:A", BodyStart = null, Summary = null, MinArity = null, MaxArity = null, SubKind = CodeSubKinds.Delegate, Anonymous = true }]);
        Assert.Null(anonymous.Problem("toy", 3));
        var anonymousBack = JsonSerializer.Deserialize<FileExtract>(Json(anonymous), JsonStateFile.LineOptions)!;
        Assert.Equal([false, true], anonymousBack.Nodes.Select(node => node.Anonymous));

        var outside = CodeGraphOutside.Of("System.Runtime", "M:System.String.Join(System.String,System.String[])");
        var bound = new FileExtract([Node with { At = 4 }, Node with { Id = "toy:B", Name = "B", Qualified = "B", Start = 2, At = 30 }])
        {
            Bound = true,
            References = [new ExtractReference("toy:A", CodeEdgeKinds.Calls, "B", 2) { Targets = ["toy:B", outside] }, new ExtractReference("toy:A", CodeEdgeKinds.Calls, "Gone", 3) { Targets = [] }],
            Edges = [new ExtractEdge("toy:A", "toy:B", CodeEdgeKinds.Dispatches, 2)],
            Dynamic = [new ExtractDynamic(2, "types listed", "reflection") { Node = "toy:B" }],
        };
        Assert.Null(bound.Problem("toy", 3));
        var boundBack = JsonSerializer.Deserialize<FileExtract>(Json(bound), JsonStateFile.LineOptions)!;
        Assert.Equal(Json(bound), Json(boundBack));
        Assert.True(boundBack.Bound);
        Assert.Equal([4, 30], boundBack.Nodes.Select(node => node.At ?? -1));
        Assert.Equal([["toy:B", outside], []], boundBack.References.Select(reference => reference.Targets!));
        Assert.Equal([new ExtractEdge("toy:A", "toy:B", CodeEdgeKinds.Dispatches, 2)], boundBack.Edges!);
        Assert.Equal("toy:B", boundBack.Dynamic[0].Node?.Whole());

        var moved = boundBack.Renamed(name => QualifiedName.Of($"{name.Whole()}2"));
        Assert.Equal([["toy:B2", outside], []], moved.References.Select(reference => reference.Targets!));
        Assert.Equal([new ExtractEdge("toy:A2", "toy:B2", CodeEdgeKinds.Dispatches, 2)], moved.Edges!);
        Assert.Equal("toy:B2", moved.Dynamic[0].Node?.Whole());
        Assert.Equal(
            [
                (CodeImportForms.Relative, "Line", null, "Line", true, true, false, true, true, false, (string?)null),
                (CodeImportForms.Relative, null, null, null, false, true, true, false, false, false, null),
                (CodeImportForms.Rooted, null, null, null, false, false, false, false, false, true, null),
                (CodeImportForms.Directory, null, null, null, false, false, false, false, false, false, CodeQualifierKinds.Fixture),
                (CodeImportForms.Relative, null, null, null, false, false, false, false, false, false, null),
                (CodeImportForms.Relative, null, null, null, false, false, false, false, false, false, null),
                (CodeImportForms.Relative, null, "web", null, false, false, false, false, false, false, null),
                (CodeImportForms.Relative, null, null, null, false, false, false, false, false, false, null),
                (CodeImportForms.Address, null, null, null, false, false, false, false, false, false, null),
                (CodeImportForms.RelativeAddress, null, null, null, false, false, false, false, false, true, null),
                (CodeImportForms.Scope, null, null, null, false, false, false, false, false, false, null),
            ],
            back.Imports.Select(import => (import.Form, import.Prefix, import.Under, import.Show is { } show ? string.Join(',', show) : null, import.Binds, import.Reexports, import.Published, import.Layout, import.Either, import.Fallback, import.Serves)));
        Assert.Equal([null, null, null, null, "..", null, null, null, null, null, null], back.Imports.Select(import => import.From));
        Assert.Equal([false, false, false, false, false, true, false, false, false, false, false], back.Imports.Select(import => import.EveryLevel));
        Assert.Equal([null, null, null, null, null, null, null, null, null, null, "csharp"], back.Imports.Select(import => import.Of));
        Assert.Equal(
            [(null, null), (null, null), (null, null), (null, null), (null, null), (null, null), (null, null), ("../vite.config.ts", null), (null, CodeDirectoryLookups.Main), (null, null), ((string?)null, (string?)null)],
            back.Imports.Select(import => (import.RootFrom, import.Through)));
        Assert.Equal([(true, false, false), (false, true, false), (false, false, true), (false, false, false), (false, false, false), (false, false, false)], back.References.Select(reference => (reference.Probe, reference.Around, reference.Generator)));
        Assert.Equal([Given, Given with { Prefix = "q/", Endings = null, Either = true, Sequences = false }, new ExtractAddressRoot("p", "x.js") { Whole = true, Local = true, AsCode = true }, new ExtractAddressRoot("g", "g.js") { Whole = true, AsCode = true, Either = true, Group = 1 }, new ExtractAddressRoot("p/", ".") { Mappings = Maps, NestedFirst = true }, new ExtractAddressRoot("q/", ".") { Mappings = Maps, Index = "tsconfig" }, new ExtractAddressRoot("r/", ".") { Mappings = Maps, MappedIndex = "tsconfig", DirectoryLookup = CodeDirectoryLookups.Configuration }], back.AddressRoots);
        Assert.Equal(Maps, back.PathMappings);
        Assert.Equal(["A", "b"], back.Published!);
        Assert.Equal((true, true, true, true), (back.PublishesTaken, back.BoundWithin, back.FolderUnit, back.TestsBelow));
        Assert.Equal(("pytest", 2), (back.Gives!.Kind, back.Gives.Rank));
        Assert.Equal(["python_classes:", "python_files:check_*.py,tests.py"], back.Gives.Values.OrderBy(value => value.Key, StringComparer.Ordinal).Select(value => $"{value.Key}:{string.Join(',', value.Value)}"));
        Assert.Equal(new ExtractQualifier(CodeQualifierKinds.Type, "Log") { OfValue = true }, back.References[3].Qualifier);
        Assert.Equal([null, "Shape"], back.Nodes.Select(node => node.Returns));
        Assert.Equal((true, true, true), (back.KindsApart, back.WrittenWhole, back.ByDeclaration));
        Assert.Equal(["src", "."], back.LayoutRoots!);
        Assert.Equal(["../lib"], back.ProjectsAt!);
        Assert.Equal(["Old", "older"], back.LeftOut!);
        Assert.Equal(["Retail", "Shared"], back.Sees!);
        Assert.Equal(
            [("computed-exports", false, null), ("reflection", false, "toy:A.b"), ("blocks", true, (string?)null), (CodeGraphResolverMarks.PartlyBound, false, null)],
            back.Dynamic.Select(dynamic => (dynamic.Kind, dynamic.Unread, dynamic.Node?.Whole())));
        Assert.Equal([(2, "toy:A.b", true, (ExtractBinding?)null), (3, "toy:A.b", false, new ExtractBinding(1))], Assert.Single(back.Literals!).Places.Select(place => (place.Line, place.Node?.Whole(), place.Joined, place.Binds)));
        Assert.Equal(
            [("../data/a.json", 2, "toy:A.b", true, false, null, new ExtractBinding(1) { Under = "Payments.Retry" }), (".", 3, null, false, true, "**/*.json", (ExtractBinding?)null)],
            back.Paths!.Select(path => (path.Names, path.Line, path.Node?.Whole(), path.Beside, path.Open, path.Within, path.Binds)));
        Assert.Equal(
            [
                ("../shared/** data/a.json", 1, "../shared/old/*", "{dir}{name}{ext}", true, "App.{dotted}{name}{ext}", false),
                ("protos/*.proto", 2, null, null, false, null, true),
            ],
            back.Items!.Select(item => (string.Join(' ', item.Files), item.Line, item.Except is { } except ? string.Join(' ', except) : null, item.Seen, item.Copies, item.Embedded, item.Builds)));
        Assert.Equal("a shell", back.Unread);
        Assert.Equal(["csharp"], back.Generates!);
        Assert.True(back.SaysOfCode);
        Assert.True(back.TakesUnseenCode);
        Assert.True(back.ProjectsUnseen);

        // A use of a macro that is a test by the macro it is written by, read back as one.
        var byMacro = new FileExtract([Node, Node with { Id = "toy:A.b", Kind = CodeNodeKinds.Member, Name = "b", Qualified = "A.b", Start = 2, End = 3, Parent = "toy:A", TestByMacro = true, Listed = new ExtractTest([CodeTestFrameworks.XUnit]) }]);
        var byMacroText = Json(byMacro);
        var byMacroBack = JsonSerializer.Deserialize<FileExtract>(byMacroText, JsonStateFile.LineOptions)!;

        Assert.Null(byMacro.Problem("toy", 3));
        Assert.Equal(byMacroText, Json(byMacroBack));
        Assert.Equal([false, true], byMacroBack.Nodes.Select(node => node.TestByMacro));

        // A field left at its default is not written, so an extract that sets none of them is written as it was before they were.
        var plain = Json(new FileExtract([Node]) { References = [new ExtractReference("toy:A", CodeEdgeKinds.Calls, "Go", 2)], Dynamic = [new ExtractDynamic(2, "a call through a pointer", "pointer-call")] });

        Assert.DoesNotContain("membersByReceiver", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("testByType", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("testByMacro", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("projectWide", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("testBase", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("around", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("publishesTaken", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("layoutRoots", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("folderUnit", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("boundWithin", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("kindsApart", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("writtenWhole", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("unnamed", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("generates", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("saysOfCode", plain, StringComparison.Ordinal);
        Assert.Equal("{\"nodes\":[{\"id\":\"toy:A\",\"kind\":\"type\",\"name\":\"A\",\"qualified\":\"A\",\"start\":1,\"end\":3,\"signature\":\"class A\",\"bodyStart\":2,\"summary\":\"An A.\",\"modifiers\":[],\"minArity\":0,\"maxArity\":1}]", plain[..plain.IndexOf(",\"scopes\"", StringComparison.Ordinal)]);
        Assert.DoesNotContain(new[] { "\"paths\"", "\"items\"", "\"unread\"", "\"groups\"", "\"tags\"", "\"literals\"" }, field => plain.Contains(field, StringComparison.Ordinal));
    }

    /// <summary>
    /// What a runner lists each test by, and what runs a node besides what names it, is written by the store and read back
    /// as it was. Each group is written once, by its own name - none where code makes it - and the place of the one around
    /// it, and each tag by its name and the place of the one before it, however many tests have it, and those tests hold
    /// the one read back; a place that is none before its own, and a tag with no name, are refused.
    /// </summary>
    [Fact]
    public void WhatATestIsListedBy_IsWrittenByTheStore_EachNameOnce_AndReadBackAsItWas()
    {
        var around = CodeTestNames<string?>.Of(["outer", null])!;
        var tags = CodeTestNames<string>.Of(["slow", "web"])!;
        var extract = new FileExtract(
        [
            Node with { RunsNone = true, WithProject = true },
            Test("b", new ExtractTest([CodeTestFrameworks.Jest, CodeTestFrameworks.Vitest]) { Groups = around, Name = "b", Title = "a B", Cases = true, Tags = tags }),
            Test("c", new ExtractTest([]) { Groups = CodeTestNames<string?>.After(around, "inner"), ByType = true, BuiltOn = true }) with { WithHolder = true, Entry = true },
            Test("d", new ExtractTest([CodeTestFrameworks.Jest]) { Name = "d", Tags = tags.Before }) with { Top = true, Textual = true },
        ]);

        Assert.Null(extract.Problem("toy", 3));

        var text = Json(extract);
        var back = JsonSerializer.Deserialize<FileExtract>(text, JsonStateFile.LineOptions)!;

        Assert.Contains("\"groups\":[{\"name\":\"outer\"},{\"after\":0},{\"name\":\"inner\",\"after\":1}]", text, StringComparison.Ordinal);
        Assert.Contains("\"tags\":[{\"name\":\"slow\"},{\"name\":\"web\",\"after\":0}]", text, StringComparison.Ordinal);
        // Each text is written once: the second time a test's name or its framework's is written, it is the place of the first. So is
        // each list the very one: the empty list the second test's frameworks are is the one every `[]` of its type is, written
        // first as the first node's modifiers.
        Assert.Contains("\"listed\":{\"frameworks\":[\"jest\",\"vitest\"],\"group\":1,\"name\":4,\"title\":\"a B\",\"cases\":true,\"tag\":1}", text, StringComparison.Ordinal);
        Assert.Contains("\"listed\":{\"frameworks\":0,\"group\":2,\"byType\":true,\"builtOn\":true}", text, StringComparison.Ordinal);
        Assert.Contains("\"listed\":{\"frameworks\":[5],\"name\":9,\"tag\":0}", text, StringComparison.Ordinal);
        Assert.Equal(text, Json(back));

        Assert.Equal(
            [
                (null, null, null, false, false, null),
                ("jest vitest", "b", "a B", true, false, "slow web"),
                ("", null, null, false, true, null),
                ("jest", "d", null, false, false, "slow"),
            ],
            back.Nodes.Select(node => node.Listed is { } listed
                ? (string.Join(' ', listed.Frameworks), listed.Name, listed.Title, listed.Cases, listed.ByType, listed.Tags is { } tags ? string.Join(' ', tags) : null)
                : ((string?)null, (string?)null, (string?)null, false, false, (string?)null)));
        Assert.Equal([false, false, true, false], back.Nodes.Select(node => node.Listed?.BuiltOn == true));
        Assert.Equal(["outer", null], back.Nodes[1].Listed!.Groups!);
        Assert.Equal(["outer", null, "inner"], back.Nodes[2].Listed!.Groups!);
        Assert.Null(back.Nodes[3].Listed!.Groups);
        Assert.Same(back.Nodes[1].Listed!.Groups, ((CodeTestNames<string?>)back.Nodes[2].Listed!.Groups!).Before);
        Assert.Same(back.Nodes[3].Listed!.Tags, ((CodeTestNames<string>)back.Nodes[1].Listed!.Tags!).Before);
        Assert.Equal(
            [
                (true, true, false, false, false, false),
                (false, false, false, false, false, false),
                (false, false, true, false, false, true),
                (false, false, false, true, true, false),
            ],
            back.Nodes.Select(node => (node.RunsNone, node.WithProject, node.WithHolder, node.Top, node.Textual, node.Entry)));

        static string Refused(string written) => Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<FileExtract>(written, JsonStateFile.LineOptions)).Message;

        Assert.Contains("a group is named by its place, 1, and is none of the 1 before it", Refused(text.Replace("{\"after\":0}", "{\"after\":1}", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Contains("a group is named by its place, 3, and is none of the 3 before it", Refused(text.Replace("\"group\":2", "\"group\":3", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Contains("a tag is named by its place, -1, and is none of the 2 before it", Refused(text.Replace("\"tag\":1", "\"tag\":-1", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Contains("a tag has no name", Refused(text.Replace("{\"name\":\"slow\"}", "{}", StringComparison.Ordinal)), StringComparison.Ordinal);

        static ExtractNode Test(string name, ExtractTest listed)
            => new($"toy:A.{name}", CodeNodeKinds.Member, name, $"A.{name}", 2, 3, $"void {name}()") { Parent = "toy:A", Test = !listed.ByType, Listed = listed };
    }

    /// <summary>
    /// Each text of an extract's record is written once: a text met again - the very one, or one spelled the same - is written
    /// as the first one's place, and read back as that one instance; each list of texts met again - the very list, or one of the
    /// same texts - is written as its place and read back as that one instance too, so an extract is written the same whichever of
    /// its lists are one object. So a type every reference names, a long address and a list every
    /// configuration of one import repeats cost their length once. A place nothing stands at, and a text written as anything
    /// but a string or a place, are refused.
    /// </summary>
    [Fact]
    public void EachTextOfAnExtract_IsWrittenOnce_AndEachListOnce_AndReadBackAsOneInstance()
    {
        const string Type = "System.Collections.Generic.List<Line>";
        var spelledTheSame = new string(Type.ToCharArray());
        var shown = new List<string> { "Line", "Cart" };
        var extract = new FileExtract([Node])
        {
            Imports =
            [
                new ExtractImport(CodeImportForms.Address, "package:cart/cart.dart", 1) { Show = shown },
                new ExtractImport(CodeImportForms.Address, "package:cart/cart.dart", 2) { Show = shown },
                new ExtractImport(CodeImportForms.Address, "package:cart/cart.dart", 3) { Show = [.. shown] },
            ],
            References =
            [
                new ExtractReference("toy:A", CodeEdgeKinds.Instantiates, Type, 2),
                new ExtractReference("toy:A", CodeEdgeKinds.Instantiates, spelledTheSame, 2),
                new ExtractReference("toy:A", CodeEdgeKinds.Calls, "System.Collections.Generic.List<Line>", 3),
            ],
        };

        var text = Json(extract);

        // A text is written as a string the first time and as its place each time after, whichever instance spells it.
        Assert.Equal(1, text.Split(Type).Length - 1);
        Assert.Matches(
            """\{"from":0,"kind":"instantiates","name":"System\.Collections\.Generic\.List<Line>","line":2\},\{"from":0,"kind":\d+,"name":\d+,"line":2\},\{"from":0,"kind":"calls","name":\d+,"line":3\}""",
            text);

        // A list is written as an array the first time and as its place each time after, whichever instance holds its texts.
        Assert.Equal(1, text.Split("[\"Line\",\"Cart\"]").Length - 1);
        Assert.Matches("""(?:"show":\["Line","Cart"\]).*?(?:"show":\d+\b).*?(?:"show":\d+\b)""", text);
        Assert.Equal(text, Json(extract with { Imports = [.. extract.Imports.Select(import => import with { Show = [.. import.Show!] })] }));

        var back = JsonSerializer.Deserialize<FileExtract>(text, JsonStateFile.LineOptions)!;

        Assert.Equal(text, Json(back));
        Assert.Equal([Type, Type, Type], back.References.Select(reference => reference.Name));
        Assert.Same(back.References[0].Name, back.References[1].Name);
        Assert.Same(back.References[0].Name, back.References[2].Name);
        Assert.Same(back.Imports[0].Show, back.Imports[1].Show);
        Assert.Same(back.Imports[0].Show, back.Imports[2].Show);
        Assert.Equal(["Line", "Cart"], back.Imports[2].Show!);

        static string Refused(string written) => Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<FileExtract>(written, JsonStateFile.LineOptions)).Message;

        // A place nothing stands at is refused, said by the place; so is a text written as anything but a string or a place.
        Assert.Contains("a text is written as its place, 99999, and no text is at that place among the", Refused(Regex.Replace(text, """("name":)\d+(,"line":2\})""", "${1}99999$2")), StringComparison.Ordinal);
        Assert.Contains("a list of texts is written as its place, 99999, and no list is at that place among the", Refused(Regex.Replace(text, """(?:"show":\d+)""", "\"show\":99999")), StringComparison.Ordinal);
        Assert.Contains("a text of the record is written as True", Refused(Regex.Replace(text, """("kind":)\d+(,"name":\d+,"line":2\})""", "\"kind\":true${2}")), StringComparison.Ordinal);
    }

    /// <summary>
    /// The schema of the graph's records is 6 since each extract is kept deflated, and it is the one schema this build reads: a graph of another
    /// is built again whole, by one reader of one form.
    /// </summary>
    [Fact]
    public void TheSchemaOfTheRecords_IsRaisedWithTheDeflatedExtracts_AndIsTheOneRead()
        => Assert.Equal([6], CodeGraphManifest.ReadSchemas());

    /// <summary>
    /// A manifest that follows another - entries replaced, taken out and put in - is digested in steps of what changed alone:
    /// its sum taken from the one it followed, each changed entry there taken out and each here put in, and its journal's
    /// line made of them, the same count of steps whatever the manifest holds besides (<see cref="CodeGraphManifest.SumOf"/>,
    /// <see cref="CodeGraphManifest.Following"/>); and its digest is the one every entry digested makes, in whatever order
    /// they are given.
    /// </summary>
    [Fact]
    public void AManifestFollowingAnother_IsDigestedInStepsOfWhatChangedAlone_ToTheDigestOfEveryEntryInAnyOrder()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };

        LinearWork.Holds(
            size =>
            {
                var (before, after, changed) = Followed(extractors, kept: 50, changed: size);
                return () => Follow(extractors, before, after, changed);
            },
            4,
            "a manifest following another");

        var (few, fewAfter, fewChanged) = Followed(extractors, kept: 10, changed: 4);
        var (many, manyAfter, manyChanged) = Followed(extractors, kept: 10_000, changed: 4);

        Assert.Equal(Work.Counted(() => Follow(extractors, few, fewAfter, fewChanged)), Work.Counted(() => Follow(extractors, many, manyAfter, manyChanged)));

        var (made, line) = Follow(extractors, few, fewAfter, fewChanged);
        var reversed = fewAfter.Reverse().ToDictionary(file => file.Key, file => file.Value, StringComparer.Ordinal);

        Assert.Equal(CodeGraphManifest.DigestOf(extractors, fewAfter), made.Digest);
        Assert.Equal(made.Digest, CodeGraphManifest.DigestOf(extractors, reversed));
        Assert.NotEqual(made.Digest, few.Digest);
        Assert.NotNull(line);
        Assert.Equal(["src/f0.toy", "src/f1.toy", "src/f2.toy", "src/f3.toy", "src/new0.toy", "src/new1.toy", "src/new2.toy", "src/new3.toy"], line.Put.Keys);
        Assert.Equal(["src/f4.toy", "src/f5.toy", "src/f6.toy", "src/f7.toy"], line.Removed);
        Assert.Equal((few.Journal, few.Journal, made.Digest, 13), (made.Journal, line.Journal, line.Digest, line.Units));
        Assert.Equal(made.Digest, few.Applied(line, out var problem).Digest);
        Assert.Null(problem);
        Assert.Null(line.Problem(few));
    }

    /// <summary>
    /// A manifest's digest is of what each entry says of its file's content - its blob, its size, its reading - never of when
    /// the file was written (<see cref="CodeGraphFileEntry.Mtime"/>), which an entry keeps as the look that spares reading the
    /// file again alone: a file touched, or edited and put back, digests as it did, so the link result of the files stands;
    /// one whose size moved digests otherwise.
    /// </summary>
    [Fact]
    public void AManifestsDigest_IsOfItsFilesContent_NeverOfWhenEachWasWritten()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        var files = Files(3).SetItem("src/f1.toy", Entry("src/f1.toy", 1) with { Mtime = new DateTime(2026, 12, 19, 10, 0, 0, DateTimeKind.Utc) });
        var touched = files.SetItem("src/f1.toy", files["src/f1.toy"] with { Mtime = new DateTime(2026, 12, 19, 11, 0, 0, DateTimeKind.Utc) });
        var unlooked = files.SetItem("src/f1.toy", files["src/f1.toy"] with { Mtime = null });
        var grown = files.SetItem("src/f1.toy", files["src/f1.toy"] with { Bytes = 2 });

        Assert.Equal(CodeGraphManifest.DigestOf(extractors, files), CodeGraphManifest.DigestOf(extractors, touched));
        Assert.Equal(CodeGraphManifest.DigestOf(extractors, files), CodeGraphManifest.DigestOf(extractors, unlooked));
        Assert.NotEqual(CodeGraphManifest.DigestOf(extractors, files), CodeGraphManifest.DigestOf(extractors, grown));
    }

    /// <summary>
    /// A manifest whose naming policies are the default said follows one that left them out as one that says them alike:
    /// both join keys alike (<see cref="CodebaseGraphShape.NamingOf"/>), so its sync keeps a line of the journal, never
    /// the record whole over what another process wrote; one under other policies, or of a tree standing elsewhere, is
    /// written whole. Red where two manifests' naming policies are compared as written, or where each stood is not.
    /// </summary>
    [Fact]
    public void AManifestSayingTheDefaultNaming_FollowsOneThatLeftItOut_AsALine()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        var (before, after, changed) = Followed(extractors, kept: 10, changed: 1);
        var said = Made(extractors, before, after, changed) with { KeyNaming = [.. CodebaseGraphShape.DefaultKeyNaming] };

        var line = said.Following(before, changed)?.Line;
        var other = (said with { KeyNaming = [CodebaseGraphShape.SnakeCase] }).Following(before, changed)?.Line;
        var moved = (said with { Tree = before.Tree + "-moved" }).Following(before, changed)?.Line;

        Assert.Null(before.KeyNaming);
        Assert.NotNull(line);
        Assert.Null(other);
        Assert.Null(moved);
    }

    /// <summary>
    /// Whether two namings join keys alike is one rule (<see cref="CodebaseGraphShape.SameNaming"/>), asked alike of two
    /// shapes, of a manifest and the one it follows, and of a link and the memory it is made from: one set of policies
    /// written in two orders is one naming to each - two blocks saying them one shape, a manifest saying the default in
    /// another order followed by a line, a link made again under the other order from its memory tabling nothing - and two
    /// sets are two to each. A naming the doors refuse - none, or a policy the graph joins no key by - is compared alike by
    /// each, never refused at one and compared at another.
    /// </summary>
    [Fact]
    public void OneNamingWrittenInTwoOrders_IsOneToShapesManifestsAndLinksAlike_ByOneRule()
    {
        IReadOnlyList<string> one = [CodebaseGraphShape.SnakeCase, CodebaseGraphShape.CamelCase];
        IReadOnlyList<string> other = [CodebaseGraphShape.CamelCase, CodebaseGraphShape.SnakeCase];
        IReadOnlyList<string> snake = [CodebaseGraphShape.SnakeCase];
        IReadOnlyList<string> unknown = ["PascalCase"];

        static CodebaseGraphShape Shape(IReadOnlyList<string>? keyNaming) => CodebaseGraphShape.Of(null, null, null, null, null, keyNaming);

        foreach (var (first, second, alike) in new (IReadOnlyList<string>? First, IReadOnlyList<string>? Second, bool Alike)[]
        {
            (one, other, true), (null, [CodebaseGraphShape.Exact, CodebaseGraphShape.CamelCase], true), (one, snake, false),
            ([], [], true), (unknown, unknown, true), ([], null, false), (unknown, snake, false),
        })
        {
            Assert.Equal(alike, CodebaseGraphShape.SameNaming(first, second));
            Assert.Equal(alike, Shape(first).SameAs(Shape(second)));
        }

        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        var (before, after, changed) = Followed(extractors, kept: 10, changed: 1);
        var made = Made(extractors, before, after, changed);

        Assert.NotNull((made with { KeyNaming = [CodebaseGraphShape.Exact, CodebaseGraphShape.CamelCase] }).Following(before, changed)?.Line);
        Assert.Null((made with { KeyNaming = snake }).Following(before, changed)?.Line);

        CodeGraphFile[] tree = [new("a.t", "t", new FileExtract([])), new("b.t", "t", new FileExtract([]))];
        var linked = CodeGraphLinker.Link(tree, TreeRoots.Any, one);

        Assert.Equal((0, 2), (CodeGraphLinker.RelinkChange(linked, [], [], TreeRoots.Any, other).Tabled, CodeGraphLinker.RelinkChange(linked, [], [], TreeRoots.Any, snake).Tabled));
    }

    /// <summary>
    /// The manifest's journal takes a line for each manifest that follows the one on disk until a line would take it past
    /// the entries the manifest holds; then the record is written whole and the journal begun anew - so the entries the
    /// store is given to write, record and journal, grow evenly with the syncs that each change one, and never by the
    /// manifest's every entry for each. The manifest read back is the record with each line of its journal, and a line of
    /// an earlier record's journal - a whole writing that stopped before it cleared the journal left it - is never read as
    /// this record's, but counted with the journal, which the next whole writing clears: the store counts what the journal
    /// holds as it reads it, its own lines and another record's alike, so the next sync whose line would take it past the
    /// manifest's entries writes the manifest whole. Red where a read counts no line, or only its own.
    /// </summary>
    [Fact]
    public void TheManifestsJournal_IsWrittenIntoItsRecordOnceItOutgrowsIt_SoEachChangeIsWrittenAtMostTwice()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };

        LinearWork.Grows(
            size =>
            {
                using var directory = new TempDirectory();
                var (store, layout) = Store(directory);
                return Synced(store, layout, extractors, size).Written;
            },
            20,
            "the entries the manifest's syncs write");

        using var temp = new TempDirectory();
        var (kept, run) = Store(temp);
        var (last, written) = Synced(kept, run, extractors, 7);

        Assert.Equal(7L + 6 + 7, written);
        var read = kept.ReadGraphManifest(run)!;

        Assert.Equal((last.Digest, last.Journal), (read.Digest, read.Journal));
        Assert.Equal(Json(last.Files), Json(read.Files));
        Assert.Equal(3, File.ReadAllLines(run.GraphJournalFile).Length);

        // The three lines read hold six: the next sync's line of two would take the journal past the manifest's seven entries.
        var journal = File.ReadAllText(run.GraphJournalFile);
        var next = SyncedOnce(read);
        Assert.NotEqual(read.Journal, next.Journal);
        Assert.False(File.Exists(run.GraphJournalFile));

        var whole = kept.WriteGraphManifest(run, read, null, null, NoFile, null, out _, out _);
        Assert.False(File.Exists(run.GraphJournalFile));
        File.WriteAllText(run.GraphJournalFile, journal);

        var stale = kept.ReadGraphManifest(run)!;

        Assert.Equal((whole.Digest, whole.Journal), (stale.Digest, stale.Journal));
        Assert.Equal(Json(whole.Files), Json(stale.Files));

        // The earlier record's three lines are none of this one's, yet they are in its journal until a whole writing clears it.
        var after = SyncedOnce(stale);
        Assert.NotEqual(stale.Journal, after.Journal);
        Assert.False(File.Exists(run.GraphJournalFile));

        CodeGraphManifest SyncedOnce(CodeGraphManifest from)
        {
            const string path = "src/f0.toy";
            return kept.WriteGraphManifest(run, Made(extractors, from, CodeGraphManifest.Sorted(from.Files).SetItem(path, Entry(path, 2_000_000)), [path]), from, [path], NoFile, null, out _, out _);
        }
    }

    /// <summary>
    /// A manifest's record whose journal holds a line that does not follow it - a path taken out that it does not hold, a
    /// digest that is not the manifest's after it, a mark no line is made with - does not read as one, naming the line and
    /// why: never guessed at; and a
    /// line that would not follow the manifest on disk by that same rule (<see cref="CodeGraphManifest.Applied"/>) is never
    /// appended.
    /// </summary>
    [Fact]
    public void AManifestsJournalLineThatDoesNotFollowIt_IsRefused_NamingTheLine()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var (store, run) = Store(temp);
        var files = Files(10);
        var record = store.WriteGraphManifest(run, Manifest(extractors, files), null, null, NoFile, null, out _, out _);
        var line = new CodeGraphManifestChange(record.Journal!, "1.0.0", null, true, DateTimeOffset.UnixEpoch, new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal), ["src/gone.toy"], record.Digest, JournalLines.MadeName());
        File.WriteAllText(run.GraphJournalFile, Json(line) + "\n");

        var gone = Assert.Throws<HarnessException>(() => store.ReadGraphManifest(run));

        File.WriteAllText(run.GraphJournalFile, Json(line with { Removed = ["src/f0.toy"] }) + "\n");

        var digest = Assert.Throws<HarnessException>(() => store.ReadGraphManifest(run));

        // A mark no line is made with: the journal's end could be taken for another line's.
        File.WriteAllText(run.GraphJournalFile, Json(line with { Mark = "x" }) + "\n");

        var mark = Assert.Throws<HarnessException>(() => store.ReadGraphManifest(run));
        File.Delete(run.GraphJournalFile);

        // A sync whose manifest names a digest its files do not make: its line would not read after the manifest on disk, and
        // the manifest whole would not read either - a defect, refused, nothing written.
        var changed = files.SetItem("src/f0.toy", Entry("src/f0.toy", 100));
        var before = File.ReadAllBytes(run.GraphManifestFile);
        var unwritten = Assert.Throws<InvalidOperationException>(() => store.WriteGraphManifest(run, Made(extractors, record, changed, ["src/f0.toy"]) with { Digest = record.Digest }, record, ["src/f0.toy"], NoFile, null, out _, out _));

        Assert.False(File.Exists(run.GraphJournalFile));
        Assert.Equal(before, File.ReadAllBytes(run.GraphManifestFile));
        Assert.Equal($"Refusing to write '{run.GraphManifestFile}', which would not read back: its digest is not the digest of what it says.", unwritten.Message);
        Assert.Equal($"'{run.GraphManifestFile}' is {OrchestrationStore.GraphManifestKind}, and does not read as one: its journal's line 1: it takes out 'src/gone.toy', which the manifest does not hold. Nothing was changed: a record is never guessed at.", gone.Message);
        Assert.Equal($"'{run.GraphManifestFile}' is {OrchestrationStore.GraphManifestKind}, and does not read as one: its journal's line 1: its digest is not the digest of what the manifest says after it. Nothing was changed: a record is never guessed at.", digest.Message);
        Assert.Equal($"'{run.GraphManifestFile}' is {OrchestrationStore.GraphManifestKind}, and does not read as one: its journal's line 1: its mark is 'x', and a line's is 32 lower-case hexadecimal digits, made anew for it. Nothing was changed: a record is never guessed at.", mark.Message);
    }

    /// <summary>
    /// What decides whether a sync's manifest is a line of its journal is the manifest's follow rule, the one its read takes a
    /// line on by (<see cref="CodeGraphManifest.Applied"/>), in the one owner of a record and its journal: a line the read would
    /// not take on after the manifest on disk - one taking out a path that manifest does not hold - has the manifest written
    /// whole instead, never refused, with why, which the sync says; it reads back as the manifest the sync made. Red where
    /// such a line is refused, or the manifest written whole in silence.
    /// </summary>
    [Fact]
    public void AManifestsLineThatWouldNotFollowTheManifestOnDisk_HasTheManifestWrittenWhole_SayingWhy()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var (store, run) = Store(temp);
        var files = Files(10);
        var record = store.WriteGraphManifest(run, Manifest(extractors, files), null, null, NoFile, null, out _, out var first);
        Assert.Null(first);

        // The premise: the line of this change takes out a path the manifest on disk does not hold, so its read would refuse it.
        var made = Made(extractors, record, files, ["src/never.toy"]);
        var line = made.Following(record, ["src/never.toy"])!.Value.Line;
        Assert.Equal(["src/never.toy"], line.Removed);
        _ = record.Applied(line, out var wrong);
        Assert.Equal("it takes out 'src/never.toy', which the manifest does not hold", wrong);

        var written = store.WriteGraphManifest(run, made, record, ["src/never.toy"], NoFile, null, out var unread, out var unfollowed);

        Assert.Null(unread);
        Assert.Equal(wrong, unfollowed);
        Assert.False(File.Exists(run.GraphJournalFile));
        Assert.NotEqual(record.Journal, written.Journal);
        var read = store.ReadGraphManifest(run)!;
        Assert.Equal((written.Digest, written.Journal, Json(files)), (read.Digest, read.Journal, Json(read.Files)));
    }

    /// <summary>
    /// A manifest read while another process writes it whole - its record written again and its journal cleared between the
    /// read's look at the one and its look at the other - is never older than the manifest on disk when the read began: the
    /// journal is read first, then its record, so the record read is the one the lines read follow, or one written whole
    /// since that holds every change they held - never a record read before its whole writing met with no journal, or with
    /// another record's, after it. No lock is taken, so a reader never waits on a writer. And what was read is known after
    /// for the manifest on disk, as it is: no line read was of that record's journal, so the journal the writing cleared,
    /// holding no line, stands for it.
    /// </summary>
    [Fact]
    public void AManifestRead_WhileAnotherProcessWritesItWhole_IsNeverOlderThanTheManifestOnDiskWhenTheReadBegan()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var (writer, run) = Store(temp);
        var files = Files(8);
        var record = writer.WriteGraphManifest(run, Manifest(extractors, files), null, null, NoFile, null, out _, out _);
        var journaled = writer.WriteGraphManifest(run, Made(extractors, record, files.SetItem("src/f0.toy", Entry("src/f0.toy", 100)), ["src/f0.toy"]), record, ["src/f0.toy"], NoFile, null, out _, out _);
        var lines = File.ReadAllLines(run.GraphJournalFile).Length;
        CodeGraphManifest? whole = null;
        var harness = new HarnessFactory();

        // The read looks at one file - whether it is there, then its bytes - and then at the other: the other process's
        // whole writing comes between the two files, whichever the read looks at first.
        var reader = new OrchestrationStore(new AtLook(harness.FileSystem, 3, [run.GraphManifestFile, run.GraphJournalFile], () => whole = writer.WriteGraphManifest(run, journaled, null, null, NoFile, null, out _, out _)), harness.Output);

        var read = reader.ReadGraphManifest(run)!;

        // What was read is the manifest that writing left, which holds the journal's line - never the record that line
        // followed, read alone.
        Assert.Equal(1, lines);
        Assert.False(File.Exists(run.GraphJournalFile));
        Assert.Equal((journaled.Digest, whole!.Journal), (read.Digest, read.Journal));
        Assert.Equal(Json(journaled.Files), Json(read.Files));
        Assert.True(reader.GraphManifestStands(run, read));
    }

    /// <summary>
    /// Two processes writing one run's manifest follow each other: a sync's manifest is written after the manifest on disk as
    /// the journal's section finds it - the one this process left, where the writings it left are the last on disk, else
    /// as a read finds it - its changes made again over what the other wrote since, and its line follows that one,
    /// never the manifest the sync began from. So the manifest holds every process's changes, whether the other wrote its
    /// record whole or a line of its journal, and each process is answered the manifest written.
    /// </summary>
    [Fact]
    public void TwoProcessesWritingOneManifest_FollowEachOther_WhetherTheOtherWroteTheRecordWholeOrALine()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var (one, run) = Store(temp);
        var (other, _) = Store(temp);
        var files = Files(8);
        var first = one.WriteGraphManifest(run, Manifest(extractors, files), null, null, NoFile, null, out _, out _);
        var (f0, f1, f2) = (Entry("src/f0.toy", 100), Entry("src/f1.toy", 101), Entry("src/f2.toy", 102));

        // The other process writes the record whole, f1 changed; then this one, holding the manifest it wrote, changes f0 and
        // takes f7 out; then the other, holding the manifest it wrote, changes f2.
        var whole = files.SetItem("src/f1.toy", f1);
        var theirs = other.WriteGraphManifest(run, Manifest(extractors, whole), null, null, NoFile, null, out _, out _);
        var mine = one.WriteGraphManifest(run, Made(extractors, first, files.SetItem("src/f0.toy", f0).Remove("src/f7.toy"), ["src/f0.toy", "src/f7.toy"]), first, ["src/f0.toy", "src/f7.toy"], NoFile, null, out _, out _);
        var last = other.WriteGraphManifest(run, Made(extractors, theirs, whole.SetItem("src/f2.toy", f2), ["src/f2.toy"]), theirs, ["src/f2.toy"], NoFile, null, out _, out _);

        var both = whole.SetItem("src/f0.toy", f0).Remove("src/f7.toy");
        var all = both.SetItem("src/f2.toy", f2);
        var read = one.ReadGraphManifest(run)!;

        Assert.Equal((CodeGraphManifest.DigestOf(extractors, both), Json(both)), (mine.Digest, Json(mine.Files)));
        Assert.Equal((CodeGraphManifest.DigestOf(extractors, all), Json(all)), (last.Digest, Json(last.Files)));
        Assert.Equal((last.Digest, last.Journal, Json(all)), (read.Digest, read.Journal, Json(read.Files)));
        Assert.Equal(2, File.ReadAllLines(run.GraphJournalFile).Length);
    }

    /// <summary>
    /// The record of a graph's lookups is written only over the manifest it was linked against, inside the manifest's section: one of an
    /// older manifest - this process's sync's, which another process's sync followed with a newer manifest and its lookups
    /// before this one came to write its own - is not written; one of the manifest on disk is written, whichever
    /// process wrote that manifest, and a process that held the one before it finds that its own no longer stand. Red where a record is
    /// written whatever manifest the disk holds, or another's is taken for a process's own.
    /// </summary>
    [Fact]
    public void ALookupsRecord_IsWrittenOnlyOverTheManifestItWasLinkedAgainst_AndStandsWhileNoOtherIsWritten()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var (one, run) = Store(temp);
        var (other, _) = Store(temp);
        var older = one.WriteGraphManifest(run, Manifest(extractors, Files(2)), null, null, NoFile, null, out _, out _);
        var newer = other.WriteGraphManifest(run, Manifest(extractors, Files(3)), null, null, NoFile, null, out _, out _);
        var theirs = Lookups(newer.Digest, "theirs");
        Assert.True(other.WriteGraphLookups(run, theirs));

        Assert.False(one.WriteGraphLookups(run, Lookups(older.Digest, "older")));
        Assert.False(File.Exists(run.GraphLookupsFile(older.Digest)));
        Assert.True(other.GraphLookupsStand(run, theirs));

        var mine = Lookups(newer.Digest, "mine");
        Assert.True(one.WriteGraphLookups(run, mine));
        Assert.True(one.GraphLookupsStand(run, mine));
        Assert.False(other.GraphLookupsStand(run, theirs));
        Assert.False(one.GraphLookupsStand(run, Lookups(older.Digest, "older")));
    }

    /// <summary>
    /// The record of a graph's lookups never outlives the link it is of: a manifest written takes out the one of its own files, but where the
    /// sync says it keeps it; and it is taken out where that manifest is linked again, never
    /// where another is on disk. So a graph that comes back to the files of an earlier manifest finds none linked before it left them. What an
    /// earlier release kept its link in goes out with any manifest written. Red where a manifest is written with the record before it left there.
    /// </summary>
    [Fact]
    public void ALookupsRecord_IsTakenOutAsItsManifestIsWritten_ButWhereTheSyncKeepsIt()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var (store, run) = Store(temp);
        var first = store.WriteGraphManifest(run, Manifest(extractors, Files(2)), null, null, NoFile, null, out _, out _);
        Assert.True(store.WriteGraphLookups(run, Lookups(first.Digest, "first")));
        var second = store.WriteGraphManifest(run, Manifest(extractors, Files(3)), null, null, NoFile, null, out _, out _);
        Assert.True(store.WriteGraphLookups(run, Lookups(second.Digest, "second")));
        bool[] Here() => [File.Exists(run.GraphLookupsFile(first.Digest)), File.Exists(run.GraphLookupsFile(second.Digest))];
        Assert.Equal([true, true], Here());

        // Of another manifest than the one on disk: that one's stays, and the other's is the sweep's.
        store.TakeGraphLookupsOut(run, first.Digest);
        Assert.Equal([true, true], Here());

        // The manifest written again as it stands, its lookups kept: by this process, and by one that never read it.
        var again = store.WriteGraphManifest(run, Manifest(extractors, Files(3)), second, [], NoFile, null, out _, out _, lookupsKept: true);
        Assert.Equal(second.Digest, again.Digest);
        File.WriteAllText(run.GraphSymbolsFile, "{}\n");
        File.WriteAllText(run.GraphSymbolsJournalFile, "{}\n");
        _ = Store(temp).Store.WriteGraphManifest(run, Manifest(extractors, Files(3)), again, [], NoFile, null, out _, out _, lookupsKept: true);
        Assert.Equal([true, true], Here());
        Assert.False(File.Exists(run.GraphSymbolsFile));
        Assert.False(File.Exists(run.GraphSymbolsJournalFile));

        // The files of the first again: no lookups linked of them before are left to stand for them.
        _ = store.WriteGraphManifest(run, Manifest(extractors, Files(2)), null, null, NoFile, null, out _, out _);
        Assert.Equal([false, true], Here());

        // The manifest's own, as it is linked again.
        Assert.True(store.WriteGraphLookups(run, Lookups(first.Digest, "first")));
        store.TakeGraphLookupsOut(run, first.Digest);
        Assert.Equal([false, true], Here());
    }

    /// <summary>A record of lookups that names no file, or one by more than a name beside it, is none that reads.</summary>
    [Fact]
    public void ALookupsRecord_IsRefusedForEachThingItGetsWrong()
    {
        var record = Lookups("digest", "one");

        Assert.Null(record.Problem());
        Assert.Equal("it says nothing of what its lookups were made of", (record with { Made = record.Made with { Graph = " " } }).Problem());
        Assert.Equal("it names no file", (record with { Files = [] }).Problem());
        Assert.All(
            new GraphLookupsRecordFile[] { new("", "d"), new("../one.bin", "d"), new("one.bin", "") },
            file => Assert.Equal("it names a file by nothing, or by more than a name beside it", (record with { Files = [file] }).Problem()));
    }

    /// <summary>The record of lookups of the manifest of <paramref name="graph"/>, held in one file named <paramref name="name"/>.</summary>
    private static GraphLookupsRecord Lookups(string graph, string name)
        => new(new(graph, CodeGraphLinker.Revision, null, null, 0, 0, [], [], 0, 0, 0), [new($"{name}.bin", "digest")]);

    /// <summary>
    /// Two whole writings of one run's manifest by two processes, of one length within one tick of the file system's clock
    /// - the later's record made under the name the earlier's left, taking its creation time, as Windows gives it - are
    /// never taken for each other: the process that wrote the earlier, following it with a line, finds the record on disk
    /// names another journal at its head, reads it, and makes its change again over it, so the manifest holds both
    /// processes' changes. Red where whether the manifest on disk is the one a process left is told by the files' times
    /// and lengths, which leave the two alike: the line is written under the earlier's journal, which no reader follows.
    /// </summary>
    [Fact]
    public void TwoWholeWritingsOfOneLengthWithinOneTick_AreNeverTakenForEachOther_AndALineFollowsTheOneOnDisk()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        var at = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        using var temp = new TempDirectory();
        var (one, run) = Store(temp, files => new OneTick(files, at));
        var (other, _) = Store(temp, files => new OneTick(files, at));
        var files = Files(8);
        var first = one.WriteGraphManifest(run, Manifest(extractors, files), null, null, NoFile, null, out _, out _);
        var length = new FileInfo(run.GraphManifestFile).Length;

        // The other process writes the record whole again, f1 changed to as many bytes: a record of the same length, under a
        // journal of its own.
        var whole = files.SetItem("src/f1.toy", Entry("src/f1.toy", 9));
        var theirs = other.WriteGraphManifest(run, Manifest(extractors, whole), null, null, NoFile, null, out _, out _);
        var written = new FileInfo(run.GraphManifestFile).Length;
        var f0 = Entry("src/f0.toy", 100);

        var mine = one.WriteGraphManifest(run, Made(extractors, first, files.SetItem("src/f0.toy", f0), ["src/f0.toy"]), first, ["src/f0.toy"], NoFile, null, out _, out _);

        var both = whole.SetItem("src/f0.toy", f0);
        var read = Store(temp).Store.ReadGraphManifest(run)!;
        Assert.Equal(length, written);
        Assert.NotEqual(first.Journal, theirs.Journal);
        Assert.Equal((CodeGraphManifest.DigestOf(extractors, both), theirs.Journal, Json(both)), (read.Digest, read.Journal, Json(read.Files)));
        Assert.Equal((read.Digest, read.Journal), (mine.Digest, mine.Journal));
        Assert.Single(File.ReadAllLines(run.GraphJournalFile));
    }

    /// <summary>
    /// A journal whose torn last line another process took back and replaced by a whole line of its very length - within
    /// one tick of the file system's clock, so the journal stands as it stood - is never taken for the one a process read
    /// before: that process knows the last line it read by its mark, which the journal no longer ends with, reads the
    /// manifest again, and its line follows the other's. Red where whether the journal is the one read is told by its
    /// times and length, which leave the two alike: the line follows the manifest before the other's line, and the
    /// manifest no longer reads.
    /// </summary>
    [Fact]
    public void AJournalWhoseTornLineALineOfItsLengthReplaced_IsNeverTakenForTheOneRead_AndALineFollowsIt()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        var at = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        using var temp = new TempDirectory();
        var (one, run) = Store(temp, files => new OneTick(files, at));
        var (other, _) = Store(temp, files => new OneTick(files, at));
        var files = Files(8);
        var (f0, f1, f2) = (Entry("src/f0.toy", 100), Entry("src/f1.toy", 101), Entry("src/f2.toy", 102));
        var first = other.WriteGraphManifest(run, Manifest(extractors, files), null, null, NoFile, null, out _, out _);
        var journaled = other.WriteGraphManifest(run, Made(extractors, first, files.SetItem("src/f0.toy", f0), ["src/f0.toy"]), first, ["src/f0.toy"], NoFile, null, out _, out _);

        // The other process's next line, torn by a kill before its line feed - of the length that line is, whatever mark it
        // is made with: this process reads the manifest before it.
        var theirs = files.SetItem("src/f0.toy", f0).SetItem("src/f1.toy", f1);
        var (_, next) = Follow(extractors, journaled, theirs, ["src/f1.toy"]);
        File.AppendAllText(run.GraphJournalFile, new string('x', Json(next!).Length + 1));
        var length = new FileInfo(run.GraphJournalFile).Length;
        var read = one.ReadGraphManifest(run)!;

        // The other process writes that line again, whole, in the torn one's place.
        var again = other.WriteGraphManifest(run, Made(extractors, journaled, theirs, ["src/f1.toy"]), journaled, ["src/f1.toy"], NoFile, null, out _, out _);
        var written = new FileInfo(run.GraphJournalFile).Length;

        var mine = one.WriteGraphManifest(run, Made(extractors, read, files.SetItem("src/f0.toy", f0).SetItem("src/f2.toy", f2), ["src/f2.toy"]), read, ["src/f2.toy"], NoFile, null, out _, out _);

        var all = theirs.SetItem("src/f2.toy", f2);
        var after = Store(temp).Store.ReadGraphManifest(run)!;
        Assert.Equal((length, journaled.Digest), (written, read.Digest));
        Assert.Equal((CodeGraphManifest.DigestOf(extractors, theirs), again.Journal), (again.Digest, read.Journal));
        Assert.Equal((CodeGraphManifest.DigestOf(extractors, all), Json(all)), (after.Digest, Json(after.Files)));
        Assert.Equal(after.Digest, mine.Digest);
        Assert.Equal(3, File.ReadAllLines(run.GraphJournalFile).Length);
    }

    /// <summary>
    /// A manifest this process left on disk is known there for the one it left by the names its writings put in it - its
    /// record's journal at the record's head, its journal's last line's mark at the journal's end - on a file system that
    /// tells no file's times as on any: a sync by paths that follows it reads the record's head and the journal's last
    /// bytes alone, never either whole, each sync a line of the journal; a read reads both whole. Red where whether the
    /// manifest on disk is the one left is told by the files' times, which such a file system never confirms, so each
    /// sync reads it whole again.
    /// </summary>
    [Fact]
    public void AManifestThisProcessLeft_IsKnownOnDiskByTheNamesItsWritingsPutInIt_NeverReadWhole()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (_, run) = Store(temp);
        var looked = new ReadsWhole(new NoTimes(harness.FileSystem));
        var store = new OrchestrationStore(looked, harness.Output);
        var files = Files(8);
        var first = store.WriteGraphManifest(run, Manifest(extractors, files), null, null, NoFile, null, out _, out _);
        var one = files.SetItem("src/f0.toy", Entry("src/f0.toy", 100));
        var second = store.WriteGraphManifest(run, Made(extractors, first, one, ["src/f0.toy"]), first, ["src/f0.toy"], NoFile, null, out _, out _);
        var two = one.SetItem("src/f1.toy", Entry("src/f1.toy", 101));
        var third = store.WriteGraphManifest(run, Made(extractors, second, two, ["src/f1.toy"]), second, ["src/f1.toy"], NoFile, null, out _, out _);
        var unread = looked.Whole.ToList();

        var read = store.ReadGraphManifest(run)!;

        Assert.Empty(unread);
        Assert.Equal([run.GraphJournalFile, run.GraphManifestFile], looked.Whole);
        Assert.Equal((third.Digest, first.Journal, Json(two)), (read.Digest, read.Journal, Json(read.Files)));
        Assert.Equal(2, File.ReadAllLines(run.GraphJournalFile).Length);
    }

    /// <summary>
    /// A line of a manifest's journal, as the store appends it, ends with the bytes its mark tells it by
    /// (<see cref="JournalLines.EndOf"/>) - its mark written last, then its close and its line feed - and a
    /// record's head names its journal first, read alone (<see cref="JsonStateFile.FirstString"/>): one that begins with
    /// another member, or holds no object, names none.
    /// </summary>
    [Fact]
    public void AJournalsLine_EndsWithItsMark_AndARecordsHead_NamesItsJournalFirst()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var (store, run) = Store(temp);
        var files = Files(40);
        var first = store.WriteGraphManifest(run, Manifest(extractors, files), null, null, NoFile, null, out _, out _);
        _ = store.WriteGraphManifest(run, Made(extractors, first, files.SetItem("src/f0.toy", Entry("src/f0.toy", 100)), ["src/f0.toy"]), first, ["src/f0.toy"], NoFile, null, out _, out _);
        var line = JsonSerializer.Deserialize<CodeGraphManifestChange>(File.ReadAllLines(run.GraphJournalFile)[0], JsonStateFile.LineOptions)!;
        var head = Path.Combine(temp.Path, "head.json");
        var name = JsonStateFile.MemberName(nameof(CodeGraphManifest.Journal));

        Assert.True(File.ReadAllBytes(run.GraphJournalFile).AsSpan().EndsWith(JournalLines.EndOf(line.Mark)));
        Assert.Equal(first.Journal, JsonStateFile.FirstString(new HarnessFactory().FileSystem, run.GraphManifestFile, name));

        File.WriteAllText(head, "{\"schema\": 5, \"journal\": \"a\"}");
        Assert.Null(JsonStateFile.FirstString(new HarnessFactory().FileSystem, head, name));
        File.WriteAllText(head, "[\"journal\"]");
        Assert.Null(JsonStateFile.FirstString(new HarnessFactory().FileSystem, head, name));
        File.WriteAllText(head, "{\"journal\": 5}");
        Assert.Null(JsonStateFile.FirstString(new HarnessFactory().FileSystem, head, name));
        File.WriteAllText(head, "{\"journal\": \"" + new string('a', 200));
        Assert.Null(JsonStateFile.FirstString(new HarnessFactory().FileSystem, head, name));
        File.WriteAllText(head, "{\"journal\": \"" + new string('a', 200) + "\"");
        Assert.Equal(new string('a', 200), JsonStateFile.FirstString(new HarnessFactory().FileSystem, head, name));
    }

    /// <summary>
    /// A record whose head names its journal in text that does not decode - a lone surrogate's escape - names none, its
    /// decoding's failure never raised past the look: whether the manifest on disk is the one held is no, and the manifest
    /// read whole does not read, as a record that does not read is found - which a sync writes whole again. Red where the
    /// head's text is decoded raw.
    /// </summary>
    [Fact]
    public void ARecordsHeadWhoseJournalDoesNotDecode_NamesNone_AndTheManifestIsReadAsOneThatDoesNotRead()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var (store, run) = Store(temp);
        var held = store.WriteGraphManifest(run, Manifest(extractors, Files(4)), null, null, NoFile, null, out _, out _);
        File.WriteAllText(run.GraphManifestFile, File.ReadAllText(run.GraphManifestFile).Replace($"\"{held.Journal}\"", "\"\\ud800\"", StringComparison.Ordinal));

        Assert.Null(JsonStateFile.FirstString(new HarnessFactory().FileSystem, run.GraphManifestFile, JsonStateFile.MemberName(nameof(CodeGraphManifest.Journal))));
        Assert.False(store.GraphManifestStands(run, held));

        var refused = Assert.Throws<HarnessException>(() => store.ReadGraphManifest(run));
        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith($"'{run.GraphManifestFile}' is {OrchestrationStore.GraphManifestKind}, and does not read as one: ", refused.Message, StringComparison.Ordinal);
        Assert.EndsWith(". Nothing was changed: a record is never guessed at.", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A record whose head's first member has a name that does not decode - a lone surrogate's escape in place of the
    /// journal's name's first letter - names none, its decoding's failure never raised past the look, as a value's is not:
    /// whether the manifest on disk is the one held is no, and the manifest read whole does not read, as a record that does
    /// not read is found - which a sync writes whole again. Red where the name is compared by the JSON reader's own
    /// comparison, which raises on it.
    /// </summary>
    [Fact]
    public void ARecordsHeadWhoseFirstNameDoesNotDecode_NamesNone_AndTheManifestIsReadAsOneThatDoesNotRead()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var (store, run) = Store(temp);
        var held = store.WriteGraphManifest(run, Manifest(extractors, Files(4)), null, null, NoFile, null, out _, out _);
        var text = File.ReadAllText(run.GraphManifestFile);
        var name = $"\"{JsonStateFile.MemberName(nameof(CodeGraphManifest.Journal))}\":";
        Assert.Equal(1, text.Split(name).Length - 1);
        File.WriteAllText(run.GraphManifestFile, text.Replace(name, "\"\\ud800ournal\":", StringComparison.Ordinal));

        Assert.Null(JsonStateFile.FirstString(new HarnessFactory().FileSystem, run.GraphManifestFile, JsonStateFile.MemberName(nameof(CodeGraphManifest.Journal))));
        Assert.False(store.GraphManifestStands(run, held));

        var refused = Assert.Throws<HarnessException>(() => store.ReadGraphManifest(run));
        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.True(refused.Unreadable);
        Assert.StartsWith($"'{run.GraphManifestFile}' is {OrchestrationStore.GraphManifestKind}, and does not read as one: ", refused.Message, StringComparison.Ordinal);
        Assert.EndsWith(". Nothing was changed: a record is never guessed at.", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// An extract whose file's standing the disk will not give is one that could not be read, said as every record of the
    /// store is - its path, what it is, why, and that nothing was changed - never raised raw past the store as the disk's
    /// own failure. Red where the look at its standing is made outside the store's one reading.
    /// </summary>
    [Fact]
    public void AnExtractWhoseStandingTheDiskWillNotGive_CouldNotBeRead_SaidAsEveryRecordOfTheStoreIs()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (_, run) = Store(temp);
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(harness.FileSystem);
        var store = new OrchestrationStore(files, harness.Output);
        var path = run.GraphExtractFile("e0.json");
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.StandingOf) && arguments?[0] as string == path)
            {
                throw new IOException("the disk is unreadable");
            }
        };

        var refused = Assert.Throws<HarnessException>(() => store.ReadGraphExtract(path, out _, out _));

        Assert.Equal(HarnessExit.FileFailed, refused.ExitCode);
        Assert.False(refused.Unreadable);
        Assert.Equal($"'{path}', {OrchestrationStore.GraphExtractKind}, could not be read: the disk is unreadable. Nothing was changed.", refused.Message);
    }

    /// <summary>
    /// A journal that ends in a torn line - a writer killed before its line feed, after the journal's last whole line or
    /// as its first - stands for the manifest a read found there, by its last whole line, as the read reads it: each look
    /// after the read reads the journal back from its end over the torn line, never the journal or the record whole, and
    /// the sync by paths that follows it reads neither whole either, its line appended where the torn one was taken back.
    /// Red where the journal's last bytes are compared as they are, torn line and all, so such a journal never stands
    /// until the next line is appended - every look after the read answered no, and the next sync reading the manifest
    /// whole again.
    /// </summary>
    /// <param name="tornAlone">Whether the torn line is the journal's first, with no whole line before it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AJournalEndingInATornLine_StandsForTheManifestReadThere_ByItsLastWholeLine(bool tornAlone)
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var (writer, run) = Store(temp);
        var files = Files(8);
        var held = writer.WriteGraphManifest(run, Manifest(extractors, files), null, null, NoFile, null, out _, out _);
        var one = files.SetItem("src/f0.toy", Entry("src/f0.toy", 100));

        if (!tornAlone)
        {
            held = writer.WriteGraphManifest(run, Made(extractors, held, one, ["src/f0.toy"]), held, ["src/f0.toy"], NoFile, null, out _, out _);
        }

        File.AppendAllText(run.GraphJournalFile, "{\"journal\":\"" + new string('x', 5000));
        var lines = tornAlone ? 0 : 1;
        var harness = new HarnessFactory();
        var looked = new ReadsWhole(harness.FileSystem);
        var reader = new OrchestrationStore(looked, harness.Output);

        var read = reader.ReadGraphManifest(run)!;
        var readWhole = looked.Whole.Count;
        var stands = Enumerable.Range(0, 4).Select(_ => reader.GraphManifestStands(run, read)).ToList();
        var standsWhole = looked.Whole.Count;
        var before = tornAlone ? files : one;
        var after = before.SetItem("src/f1.toy", Entry("src/f1.toy", 101));
        var synced = reader.WriteGraphManifest(run, Made(extractors, read, after, ["src/f1.toy"]), read, ["src/f1.toy"], NoFile, null, out _, out _);

        Assert.Equal((held.Digest, held.Journal), (read.Digest, read.Journal));
        Assert.Equal([true, true, true, true], stands);
        Assert.Equal(readWhole, standsWhole);
        Assert.Equal(readWhole, looked.Whole.Count);
        Assert.Equal((CodeGraphManifest.DigestOf(extractors, after), held.Journal), (synced.Digest, synced.Journal));
        Assert.Equal(lines + 1, File.ReadAllLines(run.GraphJournalFile).Length);

        var again = Store(temp).Store.ReadGraphManifest(run)!;
        Assert.Equal((synced.Digest, Json(after)), (again.Digest, Json(again.Files)));
    }

    /// <summary>
    /// A journal that holds another record's lines alone - left by a whole writing that stopped before it cleared the
    /// journal - stands for the manifest a read found there, by the mark of the last whole line read, whatever journal it is
    /// of: each look after the read reads the journal's end and the record's head alone, never either whole, however many
    /// looks there are. Red where only a line of the record's own journal is held, so such a journal never stands and every
    /// look is answered no - each sync and check after it reading the manifest whole again.
    /// </summary>
    [Fact]
    public void AJournalHoldingAnotherRecordsLinesAlone_StandsForTheManifestReadThere_LookAfterLook()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var (writer, run) = Store(temp);
        var files = Files(8);
        var first = writer.WriteGraphManifest(run, Manifest(extractors, files), null, null, NoFile, null, out _, out _);
        _ = writer.WriteGraphManifest(run, Made(extractors, first, files.SetItem("src/f0.toy", Entry("src/f0.toy", 100)), ["src/f0.toy"]), first, ["src/f0.toy"], NoFile, null, out _, out _);
        var left = File.ReadAllBytes(run.GraphJournalFile);
        var whole = writer.WriteGraphManifest(run, Manifest(extractors, Files(6)), null, null, NoFile, null, out _, out _);
        File.WriteAllBytes(run.GraphJournalFile, left);
        var harness = new HarnessFactory();
        var looked = new ReadsWhole(harness.FileSystem);
        var reader = new OrchestrationStore(looked, harness.Output);

        var read = reader.ReadGraphManifest(run)!;
        var readWhole = looked.Whole.Count;
        var stands = Enumerable.Range(0, 4).Select(_ => reader.GraphManifestStands(run, read)).ToList();

        Assert.Equal((whole.Digest, whole.Journal), (read.Digest, read.Journal));
        Assert.Equal([true, true, true, true], stands);
        Assert.Equal(readWhole, looked.Whole.Count);
    }

    /// <summary>
    /// A look at whether the manifest on disk is the one held reads the journal's end before the record's head: another
    /// process's whole writing between the two - which clears the journal - is found by the head read after it, so a
    /// manifest held with no line is never taken for the one on disk then. Red where the head is read first, the journal's
    /// end found empty after the other's writing, and the look answered yes for a manifest the disk no longer holds.
    /// </summary>
    [Fact]
    public void AManifestWrittenWholeBetweenALooksTwoReads_IsNeverTakenForTheOneHeld()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (other, run) = Store(temp);
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(harness.FileSystem);
        var store = new OrchestrationStore(files, harness.Output);
        var held = store.WriteGraphManifest(run, Manifest(extractors, Files(8)), null, null, NoFile, null, out _, out _);
        CodeGraphManifest? written = null;
        var armed = 1;
        watch.Before = (method, arguments) =>
        {
            // The look's first read opens the journal to read its end back: a whole writing here comes between its two reads.
            if (method == nameof(IFileSystem.OpenRead) && arguments?[0] as string == run.GraphJournalFile && Interlocked.Exchange(ref armed, 0) == 1)
            {
                written = other.WriteGraphManifest(run, Manifest(extractors, Files(6)), null, null, NoFile, null, out _, out _);
            }
        };

        Assert.False(store.GraphManifestStands(run, held));
        Assert.NotNull(written);
        Assert.Equal(written.Journal, JsonStateFile.FirstString(harness.FileSystem, run.GraphManifestFile, JsonStateFile.MemberName(nameof(CodeGraphManifest.Journal))));
    }

    /// <summary>
    /// Two processes whose syncs each took out one path - the other's written first - each write a line that follows the
    /// manifest on disk: the later names no path that manifest holds as it does, so it takes out nothing that manifest does
    /// not hold, and the manifest reads after both, as each process was answered it. Red where a sync's changes made again
    /// over the manifest on disk name every path the sync changed.
    /// </summary>
    [Fact]
    public void TwoProcessesTakingOutOnePath_EachWriteALineThatFollowsTheManifestOnDisk_AndTheManifestReads()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var (one, run) = Store(temp);
        var (other, _) = Store(temp);
        var files = Files(8);
        var first = one.WriteGraphManifest(run, Manifest(extractors, files), null, null, NoFile, null, out _, out _);
        var theirs = other.ReadGraphManifest(run)!;
        var gone = files.Remove("src/f7.toy");

        var written = other.WriteGraphManifest(run, Made(extractors, theirs, gone, ["src/f7.toy"]), theirs, ["src/f7.toy"], NoFile, null, out _, out _);
        var mine = one.WriteGraphManifest(run, Made(extractors, first, gone, ["src/f7.toy"]), first, ["src/f7.toy"], NoFile, null, out _, out _);
        var read = one.ReadGraphManifest(run)!;
        var lines = File.ReadAllLines(run.GraphJournalFile).Select(text => JsonSerializer.Deserialize<CodeGraphManifestChange>(text, JsonStateFile.LineOptions)!).ToList();

        Assert.Equal((CodeGraphManifest.DigestOf(extractors, gone), Json(gone)), (read.Digest, Json(read.Files)));
        Assert.Equal((read.Digest, read.Digest), (written.Digest, mine.Digest));
        Assert.Equal(2, lines.Count);
        Assert.Equal(["src/f7.toy"], lines[0].Removed);
        Assert.Empty(lines[1].Removed);
        Assert.Empty(lines[1].Put);
    }

    /// <summary>
    /// A path two processes' syncs both changed, otherwise, is the later's only where the file stands as that sync's entry
    /// says when it writes, by the one rule a check holds a file to (<see cref="CodeGraphFileEntry.StandsAs(CodeGraphFileEntry?, FileStanding?, DateTime?)"/>):
    /// its size and its time, that time older than the record the later's last whole sync wrote, as git trusts an entry
    /// older than its index - then what that sync found is the file, whatever the other's entry says. The other's
    /// otherwise: the file standing as that one, as neither, telling no time, gone, or written in the tick of that record
    /// or after - so it may have been written again since with neither moving - or no whole sync of the later's own
    /// stamped one; the path then left for the next sync or check of it, which finds the file not standing as the entry
    /// says, or hashes it. Never simply the later writer's; and no other path's file is looked at.
    /// </summary>
    [Fact]
    public void APathTwoProcessesChangedOtherwise_IsTheOneTheFileStandsAsWhenTheLaterWrites()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        var at = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var synced = at.AddSeconds(5);
        var blob = new string('b', 40);
        var (v1, v2) = (Entry("src/f0.toy", 1) with { Mtime = at }, Entry("src/f0.toy", 2) with { Mtime = at.AddSeconds(1) });
        var alike = v1 with { Blob = blob, Extract = CodeGraphIds.ExtractName(blob, "src/f0.toy", "toy", 1) };

        CodeGraphFileEntry Kept(FileStanding? now, DateTime? since, CodeGraphFileEntry? theirs = null)
        {
            using var temp = new TempDirectory();
            var (one, run) = Store(temp);
            var (other, _) = Store(temp);
            var files = Files(8).SetItem("src/f1.toy", Entry("src/f1.toy", 11));
            var first = one.WriteGraphManifest(run, Manifest(extractors, files), null, null, NoFile, null, out _, out _);
            var read = other.ReadGraphManifest(run)!;
            _ = other.WriteGraphManifest(run, Made(extractors, read, files.SetItem("src/f0.toy", theirs ?? v2), ["src/f0.toy"]), read, ["src/f0.toy"], NoFile, null, out _, out _);
            var mine = one.WriteGraphManifest(
                run,
                Made(extractors, first, files.SetItem("src/f0.toy", v1).Remove("src/f1.toy"), ["src/f0.toy", "src/f1.toy"]),
                first,
                ["src/f0.toy", "src/f1.toy"],
                path => path == "src/f0.toy" ? now : throw new InvalidOperationException($"'{path}' was looked at"),
                since,
                out _, out _);
            var after = one.ReadGraphManifest(run)!;

            Assert.Equal((after.Digest, Json(after.Files)), (mine.Digest, Json(mine.Files)));
            Assert.False(after.Files.ContainsKey("src/f1.toy"));
            return after.Files["src/f0.toy"];
        }

        Assert.Equal(v2, Kept(new FileStanding(2, at.AddSeconds(1), at), synced));
        Assert.Equal(v1, Kept(new FileStanding(1, at, at), synced));
        Assert.Equal(v1, Kept(new FileStanding(1, at, at), synced, alike));

        // A write within the time's grain: the file stands at this sync's size and time, which are not older than the record
        // of its last whole sync - or no whole sync of its own stamped one - so it may have been written again since.
        Assert.Equal(v2, Kept(new FileStanding(1, at, at), at));
        Assert.Equal(alike, Kept(new FileStanding(1, at, at), at, alike));
        Assert.Equal(v2, Kept(new FileStanding(1, at, at), null));
        Assert.Equal(v2, Kept(new FileStanding(3, at.AddSeconds(2), at), synced));
        Assert.Equal(v2, Kept(new FileStanding(1, null, null), synced));
        Assert.Equal(v2, Kept(null, synced));
    }

    /// <summary>
    /// A manifest's journal another process's whole writing clears between the read's look at it and its read of it - there
    /// when looked at, gone when opened - is none, as a journal that is not there is: the manifest read is the one that
    /// writing left, never a failure of the read.
    /// </summary>
    [Fact]
    public void AManifestsJournal_ClearedBetweenTheReadsLookAtItAndItsRead_IsNone_AndTheManifestReadIsTheOneThatWritingLeft()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var (writer, run) = Store(temp);
        var files = Files(8);
        var record = writer.WriteGraphManifest(run, Manifest(extractors, files), null, null, NoFile, null, out _, out _);
        var journaled = writer.WriteGraphManifest(run, Made(extractors, record, files.SetItem("src/f0.toy", Entry("src/f0.toy", 100)), ["src/f0.toy"]), record, ["src/f0.toy"], NoFile, null, out _, out _);
        var lines = File.ReadAllLines(run.GraphJournalFile).Length;
        CodeGraphManifest? whole = null;
        var harness = new HarnessFactory();

        // The journal is looked at first, then opened: the other process's whole writing comes between the two.
        var reader = new OrchestrationStore(new AtLook(harness.FileSystem, 2, [run.GraphJournalFile], () => whole = writer.WriteGraphManifest(run, journaled, null, null, NoFile, null, out _, out _)), harness.Output);

        var read = reader.ReadGraphManifest(run)!;

        Assert.Equal(1, lines);
        Assert.False(File.Exists(run.GraphJournalFile));
        Assert.Equal((journaled.Digest, whole!.Journal), (read.Digest, read.Journal));
        Assert.Equal(Json(journaled.Files), Json(read.Files));
    }

    /// <summary>
    /// A view's overlay made again at the paths that moved - of the view's files or of the base's - is the one a making of
    /// it over every file of both finds (<see cref="CodeGraphView.OverlayAt"/>, <see cref="CodeGraphView.OverlayOf"/>), from
    /// a record this process made or one read back alike, and its work grows evenly with those paths and not at all with
    /// the files either holds besides.
    /// </summary>
    [Fact]
    public void AViewsOverlay_IsMadeAgainAtThePathsThatMovedAlone_AsAMakingOverEveryFileFindsIt()
    {
        LinearWork.Holds(
            size =>
            {
                var (view, files, baseFiles, moved) = Moved(kept: 50, moved: size);
                return () => view.OverlayAt(files, baseFiles, moved);
            },
            4,
            "a view's overlay made again");

        var (few, fewFiles, fewBase, fewMoved) = Moved(kept: 10, moved: 4);
        var (many, manyFiles, manyBase, manyMoved) = Moved(kept: 10_000, moved: 4);

        Assert.Equal(Work.Counted(() => few.OverlayAt(fewFiles, fewBase, fewMoved)), Work.Counted(() => many.OverlayAt(manyFiles, manyBase, manyMoved)));

        // The view changed f0 and put in v, deleted f1 and f3; then the base changes f2 to the view's, but for its time,
        // takes out f3, changes f4 and puts in f9, and the view changes f5, deletes f6, puts f0 and f1 back as the base
        // holds them, takes out v and puts in w.
        var baseBefore = Files(8);
        var viewBefore = baseBefore.SetItem("src/f0.toy", Entry("src/f0.toy", 100)).Remove("src/f1.toy").SetItem("src/v.toy", Entry("src/v.toy", 101)).SetItem("src/f2.toy", Entry("src/f2.toy", 102)).Remove("src/f3.toy");
        var (overlay, deleted) = CodeGraphView.OverlayOf(viewBefore, baseBefore);
        var record = new CodeGraphView(CodeGraphManifest.CurrentSchema, "agent", "/tree", "base", null, false, DateTimeOffset.UnixEpoch, overlay, deleted);
        var baseAfter = baseBefore.SetItem("src/f2.toy", Entry("src/f2.toy", 102) with { Mtime = DateTime.UnixEpoch }).Remove("src/f3.toy").SetItem("src/f4.toy", Entry("src/f4.toy", 104)).SetItem("src/f9.toy", Entry("src/f9.toy", 9));
        var viewAfter = viewBefore.SetItem("src/f5.toy", Entry("src/f5.toy", 105)).Remove("src/f6.toy").SetItem("src/f0.toy", baseBefore["src/f0.toy"]).SetItem("src/f1.toy", baseBefore["src/f1.toy"]).Remove("src/v.toy").SetItem("src/w.toy", Entry("src/w.toy", 106));
        string[] paths = ["src/f2.toy", "src/f3.toy", "src/f4.toy", "src/f9.toy", "src/f5.toy", "src/f6.toy", "src/f0.toy", "src/f1.toy", "src/v.toy", "src/w.toy"];

        var whole = CodeGraphView.OverlayOf(viewAfter, baseAfter);
        var made = record.OverlayAt(viewAfter, baseAfter, paths);
        var read = (record with { Files = new Dictionary<string, CodeGraphFileEntry>(overlay, StringComparer.Ordinal), Deleted = [.. deleted] }).OverlayAt(viewAfter, baseAfter, paths);

        Assert.Equal(["src/f0.toy", "src/f2.toy", "src/v.toy"], overlay.Keys);
        Assert.Equal(["src/f1.toy", "src/f3.toy"], deleted);
        Assert.Equal(["src/f4.toy", "src/f5.toy", "src/w.toy"], whole.Files.Keys);
        Assert.Equal(baseBefore["src/f4.toy"], whole.Files["src/f4.toy"]);
        Assert.Equal(["src/f6.toy", "src/f9.toy"], whole.Deleted);
        Assert.Equal<KeyValuePair<string, CodeGraphFileEntry>>(whole.Files, made.Files);
        Assert.Equal<string>(whole.Deleted, made.Deleted);
        Assert.Equal<KeyValuePair<string, CodeGraphFileEntry>>(whole.Files, read.Files);
        Assert.Equal<string>(whole.Deleted, read.Deleted);
    }

    /// <summary><paramref name="count"/> files read by <c>toy</c>, each of its own size.</summary>
    private static ImmutableSortedDictionary<string, CodeGraphFileEntry> Files(int count)
        => ImmutableSortedDictionary.CreateRange(StringComparer.Ordinal, Enumerable.Range(0, count).Select(at => KeyValuePair.Create($"src/f{at}.toy", Entry($"src/f{at}.toy", at))));

    /// <summary>The entry of a file read by <c>toy</c>, of <paramref name="bytes"/>.</summary>
    private static CodeGraphFileEntry Entry(string path, long bytes)
        => new(Blob, CodeFileStates.Parsed, bytes) { Language = "toy", Extract = CodeGraphIds.ExtractName(Blob, path, "toy", 1) };

    /// <summary>
    /// A manifest of <paramref name="kept"/> files and twice <paramref name="changed"/> more, its sum made, and the files
    /// after a sync that replaced the first <paramref name="changed"/>, took out the next as many and put in as many new.
    /// </summary>
    private static (CodeGraphManifest Before, ImmutableSortedDictionary<string, CodeGraphFileEntry> After, IReadOnlyCollection<string> Changed) Followed(CodeGraphExtractorVersion[] extractors, int kept, int changed)
    {
        var files = Files(kept + (2 * changed));
        var before = new CodeGraphManifest(CodeGraphManifest.CurrentSchema, "1.0.0", extractors, "/tree", null, false, DateTimeOffset.UnixEpoch, files, CodeGraphManifest.DigestOf(extractors, files)) { Journal = JournalLines.MadeName() };
        _ = before.Sum;

        var replaced = Enumerable.Range(0, changed).Select(at => KeyValuePair.Create($"src/f{at}.toy", Entry($"src/f{at}.toy", 1_000_000 + at))).ToList();
        var removed = Enumerable.Range(changed, changed).Select(at => $"src/f{at}.toy").ToList();
        var added = Enumerable.Range(0, changed).Select(at => KeyValuePair.Create($"src/new{at}.toy", Entry($"src/new{at}.toy", at))).ToList();
        var after = files.SetItems(replaced).RemoveRange(removed).SetItems(added);

        return (before, after, [.. replaced.Select(file => file.Key), .. removed, .. added.Select(file => file.Key)]);
    }

    /// <summary>
    /// A view of <paramref name="kept"/> files and twice <paramref name="moved"/> more over a base that holds them alike, its
    /// overlay made; the view's files after it changed the first <paramref name="moved"/> and the base's after it changed
    /// the next as many; and the paths that moved.
    /// </summary>
    private static (CodeGraphView View, ImmutableSortedDictionary<string, CodeGraphFileEntry> Files, ImmutableSortedDictionary<string, CodeGraphFileEntry> BaseFiles, IReadOnlyCollection<string> Moved) Moved(int kept, int moved)
    {
        var files = Files(kept + (2 * moved));
        var (overlay, deleted) = CodeGraphView.OverlayOf(files, files);
        var view = new CodeGraphView(CodeGraphManifest.CurrentSchema, "agent", "/tree", "base", null, false, DateTimeOffset.UnixEpoch, overlay, deleted);
        var mine = Enumerable.Range(0, moved).Select(at => KeyValuePair.Create($"src/f{at}.toy", Entry($"src/f{at}.toy", 1_000_000 + at))).ToList();
        var theirs = Enumerable.Range(moved, moved).Select(at => KeyValuePair.Create($"src/f{at}.toy", Entry($"src/f{at}.toy", 1_000_000 + at))).ToList();

        return (view, files.SetItems(mine), files.SetItems(theirs), [.. mine.Select(file => file.Key), .. theirs.Select(file => file.Key)]);
    }

    /// <summary>The manifest of <paramref name="after"/> following <paramref name="before"/>, made as a sync makes it, with its journal's line.</summary>
    private static (CodeGraphManifest Manifest, CodeGraphManifestChange Line) Follow(CodeGraphExtractorVersion[] extractors, CodeGraphManifest before, ImmutableSortedDictionary<string, CodeGraphFileEntry> after, IReadOnlyCollection<string> changed)
        => Made(extractors, before, after, changed).Following(before, changed) ?? throw new InvalidOperationException("no line follows the manifest");

    /// <summary>The view of <paramref name="agent"/> over <paramref name="manifest"/>, holding <c>src/f{at}.toy</c> otherwise for each of <paramref name="ats"/>.</summary>
    private static CodeGraphView Viewed(string agent, CodeGraphManifest manifest, IEnumerable<int> ats)
        => new(
            CodeGraphManifest.CurrentSchema,
            agent,
            "/tree",
            manifest.Digest,
            null,
            false,
            DateTimeOffset.UnixEpoch,
            ats.Select(at => $"src/f{at}.toy").ToImmutableSortedDictionary(path => path, path => Entry(path, 1_000_000), StringComparer.Ordinal),
            []);

    /// <summary>The extract a view's entry of <paramref name="path"/> names (<see cref="Entry"/>).</summary>
    private static string ViewedExtract(string path) => CodeGraphIds.ExtractName(Blob, path, "toy", 1);

    /// <summary>The manifest a sync makes of <paramref name="after"/> from <paramref name="before"/> by <paramref name="changed"/>, its sum taken from that one's, before it is kept.</summary>
    private static CodeGraphManifest Made(CodeGraphExtractorVersion[] extractors, CodeGraphManifest before, ImmutableSortedDictionary<string, CodeGraphFileEntry> after, IReadOnlyCollection<string> changed)
        => new(CodeGraphManifest.CurrentSchema, "1.0.0", extractors, "/tree", null, true, DateTimeOffset.UnixEpoch, after, CodeGraphManifest.DigestOf(extractors, CodeGraphManifest.SumOf(after, before, changed)));

    /// <summary>The manifest of <paramref name="files"/> a whole sync makes, before it is kept.</summary>
    private static CodeGraphManifest Manifest(CodeGraphExtractorVersion[] extractors, IReadOnlyDictionary<string, CodeGraphFileEntry> files)
        => new(CodeGraphManifest.CurrentSchema, "1.0.0", extractors, "/tree", null, false, DateTimeOffset.UnixEpoch, files, CodeGraphManifest.DigestOf(extractors, files));

    /// <summary>A tree of no file: what a sync's write is told of a file it looks at.</summary>
    private static FileStanding? NoFile(string path) => null;

    /// <summary>
    /// A manifest of <paramref name="size"/> files written whole, then <paramref name="size"/> times one file of it replaced
    /// and the manifest written as a sync writes it - a line of the journal, or the record whole: the last manifest
    /// written, and how many entries the store was given to write - a line's each, a record's every one.
    /// </summary>
    private static (CodeGraphManifest Last, long Written) Synced(OrchestrationStore store, OrchestratorLayout layout, CodeGraphExtractorVersion[] extractors, int size)
    {
        var manifest = store.WriteGraphManifest(layout, Manifest(extractors, Files(size)), null, null, NoFile, null, out _, out _);
        long written = manifest.Files.Count;

        for (var at = 0; at < size; at++)
        {
            var path = $"src/f{at}.toy";
            var next = store.WriteGraphManifest(layout, Made(extractors, manifest, CodeGraphManifest.Sorted(manifest.Files).SetItem(path, Entry(path, 1_000_000 + at)), [path]), manifest, [path], NoFile, null, out _, out _);

            // A line's entries are the one path it changed; a whole writing's, every one.
            written += next.Journal == manifest.Journal ? 1 : next.Files.Count;
            manifest = next;
        }

        return (manifest, written);
    }

    /// <summary>
    /// An extract whose nodes nest a hundred thousand deep is checked in work linear in its nodes - each node looked at and
    /// each holder walked up a counted step (<see cref="LinearWork.Holds"/>): a node found to end at the root is never
    /// walked up again.
    /// </summary>
    [Fact]
    public void AnExtractNestedAHundredThousandDeep_IsCheckedInWorkLinearInItsNodes()
    {
        static List<ExtractNode> Nest(int depth)
            => [.. Enumerable.Range(0, depth).Select(at => new ExtractNode($"toy:N{at}", CodeNodeKinds.Section, $"N{at}", $"N{at}", 1, 1, $"N{at}") { Parent = at == 0 ? null : QualifiedName.Of($"toy:N{at - 1}") })];

        LinearWork.Holds(depth => () => Assert.Null(new FileExtract(Nest(depth)).Problem("toy", 1)), 2_000, "an extract nested deep, checked");

        const int Depth = 100_000;
        var nodes = Nest(Depth);

        Assert.Null(new FileExtract(nodes).Problem("toy", 1));

        // One that comes round to itself through its holders is still refused.
        nodes[0] = nodes[0] with { Parent = $"toy:N{Depth - 1}" };

        Assert.Equal("its node 'toy:N0' is declared inside itself, through 'toy:N0'", new FileExtract(nodes).Problem("toy", 1));
    }

    /// <summary>
    /// A path a project file writes relative to its own directory is made one clean path - its <c>.</c> and <c>..</c> out,
    /// a <c>..</c> kept where it climbs above that directory - and a line a reader names is the file's nearest one.
    /// </summary>
    [Fact]
    public void APathRelativeToADirectory_IsMadeClean_AndALineIsTheFilesNearest()
    {
        Assert.Equal(
            ["src", "src/x", "../shared", "../../a", ".", ".", "a/c"],
            new[] { "./src/", "src\\.\\x", "../shared", "a/../../../a", "./", "a/..", "a/b/../c" }.Select(CodeGraphIds.Clean));
        Assert.Equal([1, 1, 3, 3, 1], new[] { (0, 3), (1, 3), (3, 3), (9, 3), (5, 0) }.Select(pair => FileExtract.LineWithin(pair.Item1, pair.Item2)));
    }

    /// <summary>The digests the core sets are each node's lines', and a node whose lines are not the file's is left without one.</summary>
    [Fact]
    public void TheCoresDigests_AreEachNodesLines_AndNoneWhereItsLinesAreNotTheFiles()
    {
        const string Text = "class A\r\n  go\r\nend\r\n";
        var lines = CodeFileText.Lines(Text);
        var digested = new FileExtract([Node, Node with { Id = "toy:B", End = 9 }]).WithDigests(Text);

        Assert.Equal(FileContentHash.OfText("class A\n  go\nend"), digested.Nodes[0].Digest);

        Assert.Equal(CodeGraphIds.Digest(CodeFileText.Lines("class A\n  go\nend"), 1, 3), digested.Nodes[0].Digest);
        Assert.Equal(CodeGraphIds.Digest(lines, 2, 3), CodeGraphIds.Digest(CodeText.Of(Text), 2, 3));
        Assert.Null(digested.Nodes[1].Digest);
        Assert.Throws<ArgumentOutOfRangeException>(() => CodeGraphIds.Digest(lines, 2, 4));

        // A digest the implementation set is never kept: the core's replaces it, and none is left where the lines are not the file's.
        var set = new FileExtract([Node with { Digest = new string('0', 64) }, Node with { Id = "toy:B", End = 9, Digest = new string('0', 64) }]).WithDigests(Text);

        Assert.Equal(digested.Nodes[0].Digest, set.Nodes[0].Digest);
        Assert.Null(set.Nodes[1].Digest);
    }

    /// <summary>A sync line is refused for each thing it gets wrong, and the store appends none it would not read back.</summary>
    [Fact]
    public void ASyncLine_IsRefusedForEachThingItGetsWrong_AndTheStoreAppendsNone()
    {
        var line = new CodeGraphSyncLine(DateTimeOffset.UnixEpoch, "base", "map#1", 3, 3, 2, 1, 0, 0.5) { Rebuilt = "no graph was read", SeededFrom = "earlier" };

        Assert.Null(line.Problem());
        Assert.Equal("it names no view", (line with { View = " " }).Problem());
        Assert.Equal("it says nothing of why it synced", (line with { Why = "" }).Problem());
        Assert.Equal("it counts files below zero", (line with { Listed = -1 }).Problem());
        Assert.Equal("it counts files below zero", (line with { Hashed = -1 }).Problem());
        Assert.Equal("it counts files below zero", (line with { Extracted = -1 }).Problem());
        Assert.Equal("it counts files below zero", (line with { Reused = -1 }).Problem());
        Assert.Equal("it counts files below zero", (line with { Removed = -1 }).Problem());
        Assert.Equal("it counts files below zero", (line with { Unreadable = -1 }).Problem());
        Assert.Equal("its time is no time a clock gives", (line with { Seconds = double.NaN }).Problem());
        Assert.Equal("its time is no time a clock gives", (line with { Seconds = -0.1 }).Problem());
        Assert.Equal("its time is no time a clock gives", (line with { Seconds = double.PositiveInfinity }).Problem());
        Assert.Equal("it says the graph was built again and not why", (line with { Rebuilt = " " }).Problem());
        Assert.Equal("it says it was seeded and not from which run", (line with { SeededFrom = "" }).Problem());
        Assert.Equal("it says the manifest was written again whole and not why", (line with { Rewritten = " " }).Problem());
        Assert.Null((line with { EdgeKinds = [new(CodeEdgeKinds.Calls, 2), new(CodeEdgeKinds.Contains, 1)] }).Problem());
        Assert.Equal("it counts edges of no kind", (line with { EdgeKinds = [new(" ", 2)] }).Problem());
        Assert.Equal("it counts a kind of edge it holds none of", (line with { EdgeKinds = [new(CodeEdgeKinds.Calls, 0)] }).Problem());
        Assert.Equal("it counts a kind of edge twice", (line with { EdgeKinds = [new(CodeEdgeKinds.Calls, 1), new(CodeEdgeKinds.Calls, 2)] }).Problem());
        Assert.Equal("it says what a sync owes and not that it failed", (line with { Owed = ["a.toy"] }).Problem());
        Assert.Equal("a path a sync owes, '../a.toy', is not a path relative to the tree, spelt with forward slashes", (line with { Failed = "the disk is full", Owed = ["a.toy", "../a.toy"] }).Problem());
        Assert.Equal("it says its sync was not whole, which it says by leaving it out", (line with { Whole = false }).Problem());
        Assert.Equal("it says its sync went through whole and failed", (line with { Whole = true, Failed = "the disk is full" }).Problem());
        Assert.Equal("it says its sync took no path, which it says by leaving it out", (line with { Took = [] }).Problem());
        Assert.Equal("it says what its sync took and that it failed", (line with { Took = ["a.toy"], Failed = "the disk is full" }).Problem());
        Assert.Equal("it says what its sync took and that it went through whole, which takes every place", (line with { Took = ["a.toy"], Whole = true }).Problem());
        Assert.Equal("a path a sync took, '/a.toy', is not a path relative to the tree, spelt with forward slashes", (line with { Took = ["a.toy", "/a.toy"] }).Problem());
        Assert.Null((line with { Failed = "the disk is full", Owed = [] }).Problem());
        Assert.Null((line with { Whole = true }).Problem());
        Assert.Null((line with { Took = ["a.toy", "lib"] }).Problem());
        Assert.Equal("it says its check looked at no file, which it says by leaving it out", (line with { Checked = [] }).Problem());
        Assert.Equal("it says what its check looked at and that it failed", (line with { Checked = ["a.toy"], Failed = "the disk is full" }).Problem());
        Assert.Equal("it says what its check looked at and that it went through whole, which no check does", (line with { Checked = ["a.toy"], Whole = true }).Problem());
        Assert.Equal("it says what a check looked at and what a sync by paths took, which no one sync does", (line with { Checked = ["a.toy"], Took = ["b.toy"] }).Problem());
        Assert.Equal("a file a check looked at, '../a.toy', is not a path relative to the tree, spelt with forward slashes", (line with { Checked = ["a.toy", "../a.toy"] }).Problem());
        Assert.Null((line with { Checked = ["a.toy", "lib/b.toy"] }).Problem());
        Assert.Null((line with { Lent = ["csharp"], NotLent = ["dart: a reason"] }).Problem());
        Assert.Equal("it says no language is lent, or kept from it, which it says by leaving it out", (line with { Lent = [] }).Problem());
        Assert.Equal("it says no language is lent, or kept from it, which it says by leaving it out", (line with { NotLent = [] }).Problem());
        Assert.Equal("it names no language that is lent, or kept from it", (line with { NotLent = [" "] }).Problem());

        using var directory = new TempDirectory();
        var (store, layout) = Store(directory);

        var refused = Assert.Throws<InvalidOperationException>(() => store.AppendGraphSync(layout, line with { Seconds = double.NaN }));
        Assert.Contains("its time is no time a clock gives", refused.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(layout.GraphSyncFile));

        store.AppendGraphSync(layout, line);
        Assert.Single(File.ReadAllLines(layout.GraphSyncFile));
    }

    /// <summary>
    /// What a view owes is read from the sync log in one pass: each place a sync after an agent's write was given and failed,
    /// since the view's last whole sync that went through - which takes every one - once, with the newest failure's why, the
    /// whole tree first as no path and the rest by path; a sync by paths whose line names no path it took takes none, a
    /// failed whole sync takes none, and another view's lines are not its own. The lines read back from the store as they
    /// were written.
    /// </summary>
    [Fact]
    public void WhatAViewOwes_IsEachPlaceASyncAfterAWriteFailedToTake_SinceItsLastWholeSync()
    {
        static CodeGraphSyncLine Synced(string view) => new(DateTimeOffset.UnixEpoch, view, "s1", 1, 1, 1, 0, 0, 0.1);
        static CodeGraphSyncLine Unsynced(string view, string why, params string[] owed) => new(DateTimeOffset.UnixEpoch, view, "s1:create_file", 0, 0, 0, 0, 0, 0) { Failed = why, Owed = owed };

        CodeGraphSyncLine[] lines =
        [
            Unsynced("base", "cleared", "a.toy"),
            Synced("base") with { Whole = true },
            Unsynced("base", "first", "b.toy", "a.toy"),
            Unsynced("w", "another view's", "c.toy"),
            Synced("base"),
            Synced("base") with { Failed = "a whole sync that failed" },
            Unsynced("base", "the runner's"),
            Unsynced("base", "newest", "b.toy"),
        ];

        Assert.Equal(
            [new CodeGraphOwed(null, "the runner's"), new CodeGraphOwed("a.toy", "first"), new CodeGraphOwed("b.toy", "newest")],
            CodeGraphSyncLine.OwedOf(lines, "base"));
        Assert.Equal([new CodeGraphOwed("c.toy", "another view's")], CodeGraphSyncLine.OwedOf(lines, "w"));
        Assert.Empty(CodeGraphSyncLine.OwedOf([.. lines, Synced("base") with { Whole = true }], "base"));

        using var directory = new TempDirectory();
        var (store, layout) = Store(directory);

        foreach (var line in lines)
        {
            store.AppendGraphSync(layout, line);
        }

        Assert.Equal(CodeGraphSyncLine.OwedOf(lines, "base"), CodeGraphSyncLine.OwedOf(store.ReadGraphSyncs(layout), "base"));
        Assert.Equal([true], store.ReadGraphSyncs(layout).Select(line => line.Whole).OfType<bool>());
    }

    /// <summary>
    /// A sync by paths that went through owes nothing of what it took: each place the view owed at a path its line names
    /// (<see cref="CodeGraphSyncLine.Took"/>), or beneath one, is owed no more - never a place whose name only begins as the
    /// path's does, nor one above it, nor the whole tree, which only a whole sync takes, nor another view's - and a place a
    /// later sync fails to take is owed again. The lines read back from the store as they were written, what each took
    /// among them.
    /// </summary>
    [Fact]
    public void WhatASyncByPathsTook_IsOwedNoMore_AtItOrBeneathIt_AndTheRestStaysOwed()
    {
        static CodeGraphSyncLine Took(string view, params string[] took) => new(DateTimeOffset.UnixEpoch, view, "s1:fold", 1, 1, 1, 0, 0, 0.1) { Took = took };
        static CodeGraphSyncLine Unsynced(string view, string why, params string[] owed) => new(DateTimeOffset.UnixEpoch, view, "s1:create_file", 0, 0, 0, 0, 0, 0) { Failed = why, Owed = owed };

        CodeGraphSyncLine[] lines =
        [
            Unsynced("base", "first", "src/a.toy", "src/deep/b.toy", "src.toy", "src0", "src0/c.toy", "lib", "other/d.toy"),
            Unsynced("base", "the runner's"),
            Unsynced("w", "another view's", "src/a.toy"),
            Took("base", "src", "other/d.toy", "lib/deep/e.toy"),
            Unsynced("base", "newest", "src/deep/b.toy"),
        ];

        Assert.Equal(
            [new CodeGraphOwed(null, "the runner's"), new CodeGraphOwed("lib", "first"), new CodeGraphOwed("src.toy", "first"), new CodeGraphOwed("src/deep/b.toy", "newest"), new CodeGraphOwed("src0", "first"), new CodeGraphOwed("src0/c.toy", "first")],
            CodeGraphSyncLine.OwedOf(lines, "base"));
        Assert.Equal([new CodeGraphOwed("src/a.toy", "another view's")], CodeGraphSyncLine.OwedOf(lines, "w"));
        Assert.Equal([new CodeGraphOwed(null, "the runner's"), new CodeGraphOwed("src.toy", "first"), new CodeGraphOwed("src0", "first"), new CodeGraphOwed("src0/c.toy", "first")], CodeGraphSyncLine.OwedOf([.. lines, Took("base", "lib", "src/deep/b.toy")], "base"));

        using var directory = new TempDirectory();
        var (store, layout) = Store(directory);

        foreach (var line in lines)
        {
            store.AppendGraphSync(layout, line);
        }

        Assert.Equal(CodeGraphSyncLine.OwedOf(lines, "base"), CodeGraphSyncLine.OwedOf(store.ReadGraphSyncs(layout), "base"));
        Assert.Equal(["src", "other/d.toy", "lib/deep/e.toy"], Assert.Single(store.ReadGraphSyncs(layout), line => line.Took is not null).Took!);
    }

    /// <summary>
    /// A check that went through owes nothing of the files it looked at (<see cref="CodeGraphSyncLine.Checked"/>): each
    /// place the view owed at such a file is owed no more - the file alone, never a place beneath its path, nor one whose
    /// name only begins as its does, nor the whole tree, nor another view's - and one a later sync fails to take is owed
    /// again; a check that failed takes none. The lines read back from the store as they were written, what each looked
    /// at among them.
    /// </summary>
    [Fact]
    public void WhatACheckLookedAt_IsOwedNoMore_ThatFileAlone_AndTheRestStaysOwed()
    {
        static CodeGraphSyncLine Checked(string view, params string[] looked) => new(DateTimeOffset.UnixEpoch, view, "s1:graph", 0, 0, 0, 0, 0, 0.1) { Checked = looked };
        static CodeGraphSyncLine Unsynced(string view, string why, params string[] owed) => new(DateTimeOffset.UnixEpoch, view, "s1:create_file", 0, 0, 0, 0, 0, 0) { Failed = why, Owed = owed };

        CodeGraphSyncLine[] lines =
        [
            Unsynced("base", "first", "a.toy", "a.toy/x.toy", "a.toys", "b.toy", "c.toy"),
            Unsynced("base", "the runner's"),
            Unsynced("w", "another view's", "a.toy"),
            Checked("base", "a.toy", "c.toy"),
            Unsynced("base", "newest", "c.toy"),
            new CodeGraphSyncLine(DateTimeOffset.UnixEpoch, "base", "s1:graph", 0, 0, 0, 0, 0, 0) { Failed = "git did not answer", Owed = ["b.toy"] },
        ];

        Assert.Equal(
            [new CodeGraphOwed(null, "the runner's"), new CodeGraphOwed("a.toy/x.toy", "first"), new CodeGraphOwed("a.toys", "first"), new CodeGraphOwed("b.toy", "git did not answer"), new CodeGraphOwed("c.toy", "newest")],
            CodeGraphSyncLine.OwedOf(lines, "base"));
        Assert.Equal([new CodeGraphOwed("a.toy", "another view's")], CodeGraphSyncLine.OwedOf(lines, "w"));

        using var directory = new TempDirectory();
        var (store, layout) = Store(directory);

        foreach (var line in lines)
        {
            store.AppendGraphSync(layout, line);
        }

        Assert.Equal(CodeGraphSyncLine.OwedOf(lines, "base"), CodeGraphSyncLine.OwedOf(store.ReadGraphSyncs(layout), "base"));
        Assert.Equal(["a.toy", "c.toy"], Assert.Single(store.ReadGraphSyncs(layout), line => line.Checked is not null).Checked!);
    }

    /// <summary>
    /// What a view owes is read in steps that grow by the same count for each line, each place owed and each place a path
    /// took: a place a sync by paths took is found among those owed as one range of them, so the places owed elsewhere cost
    /// only the steps of their own lines, however many there are, and never one step of any path taken.
    /// </summary>
    [Fact]
    public void WhatAViewOwes_IsReadInStepsLinearInItsLines_EachPlaceTakenFoundAmongThoseOwedAsARange()
    {
        static CodeGraphSyncLine Took(params string[] took) => new(DateTimeOffset.UnixEpoch, "base", "s1:fold", 1, 1, 1, 0, 0, 0.1) { Took = took };
        static CodeGraphSyncLine Unsynced(params string[] owed) => new(DateTimeOffset.UnixEpoch, "base", "s1:create_file", 0, 0, 0, 0, 0, 0) { Failed = "the disk is full", Owed = owed };

        // Each place elsewhere a path of its own, in one line of its own: a line owing none would owe the whole tree.
        static List<CodeGraphSyncLine> Lines(int size, int elsewhere)
            => [
                .. elsewhere > 0 ? [Unsynced([.. Enumerable.Range(0, elsewhere).Select(each => $"x/{each}.toy")])] : Array.Empty<CodeGraphSyncLine>(),
                .. Enumerable.Range(0, size).Select(each => Unsynced($"d{each}/a.toy", $"d{each}/b.toy")),
                .. Enumerable.Range(0, size).Select(each => Took($"d{each}")),
            ];

        LinearWork.Holds(
            size =>
            {
                var lines = Lines(size, 0);
                return () => CodeGraphSyncLine.OwedOf(lines, "base");
            },
            4,
            "what a view owes");

        var few = Lines(4, 0);
        var many = Lines(4, 1_000);

        Assert.Empty(CodeGraphSyncLine.OwedOf(few, "base"));
        Assert.Equal(1_000, CodeGraphSyncLine.OwedOf(many, "base").Count);

        // The line owing the places elsewhere is a step, and each place it owes one: nothing more.
        Assert.Equal(Work.Counted(() => CodeGraphSyncLine.OwedOf(few, "base")) + 1 + 1_000, Work.Counted(() => CodeGraphSyncLine.OwedOf(many, "base")));
    }

    /// <summary>
    /// A resolver's record is read and written by the store as the resolver's own type, which says what is wrong with it: one
    /// that is something reads back as written, one that is not is never written, and one that does not read is told by what
    /// the resolver calls it and answered none, so the resolver asks it again - the store names no language.
    /// </summary>
    [Fact]
    public void AResolversRecord_IsKeptAsItsOwnType_ToldByWhatItsResolverCallsIt()
    {
        using var directory = new TempDirectory();
        var (store, _) = Store(directory);
        var file = directory.Combine("resolved", "projects", "shop.json");
        const string What = "a toy package's record of the run's codebase graph";

        store.WriteGraphResolved(file, What, new ToyRecord("shop", ["a.toy"]));
        Assert.Equal(new ToyRecord("shop", ["a.toy"]).Files, store.ReadGraphResolved<ToyRecord>(file, What)!.Files);
        Assert.Null(store.ReadGraphResolved<ToyRecord>(directory.Combine("resolved", "projects", "none.json"), What));

        var refused = Assert.Throws<InvalidOperationException>(() => store.WriteGraphResolved(file, What, new ToyRecord(" ", [])));
        Assert.Contains("it names no package", refused.Message, StringComparison.Ordinal);

        File.WriteAllText(file, "{\"package\":\" \",\"files\":[]}");

        // One there that does not read is told, with why - never taken in silence for one that is not there, which is told
        // nothing.
        var output = Substitute.For<IHarnessOutput>();
        var asking = new OrchestrationStore(new HarnessFactory().FileSystem, output);

        Assert.Null(asking.ReadGraphResolved<ToyRecord>(file, What));
        Assert.Null(asking.ReadGraphResolved<ToyRecord>(directory.Combine("resolved", "projects", "none.json"), What));
        output.Received(1).Warn("graph", $"'{file}' is {What}, and does not read as one: it names no package. It is taken as none: the graph's sync makes it again.");
        output.ReceivedWithAnyArgs(1).Warn(default!, default!);
    }

    /// <summary>
    /// A C# project's record of readings that each went through - its build tool's reading, a reference that is no project's,
    /// its generators' run, its restore - holds null wherever nothing failed, and reads back from the store as it was
    /// written, what its builds write, copy and read, the folders they write to and the item type names made through a value of the build's - told or not - with it: never refused as one that does not read, so the next sync asks its build tool nothing of it again.
    /// </summary>
    [Fact]
    public void ACSharpProjectsRecordOfReadingsThatWentThrough_ReadsBackFromTheStore()
    {
        using var directory = new TempDirectory();
        var (store, _) = Store(directory);
        var file = directory.Combine("resolved", "csharp", "projects", "app.json");
        var read = new CSharpProjectRead("/r/App/App.csproj", [new CSharpBuild("net10.0", ["/r/App/Use.cs"], [new CSharpReference("/sdk/System.Runtime.dll", null), new CSharpReference("/r/Lib/bin/Lib.dll", "/r/Lib/Lib.csproj")])
        {
            Outputs = ["/r/App/bin/App.dll"],
            Copies = [new CSharpCopy("/r/App/bin/Lib.dll", "/r/Lib/bin/Lib.dll")],
            ItemTypes = new CSharpItemTypes(["EmbeddedResource", "ProjectReference"], ["/r/App/App.csproj", "/sdk/Sdk.targets"], "/sdk/Roslyn") { Key = "key", Computed = ["%(_MSBuildProjectReferenceExistent.OutputItemType)"], Probed = ["/r/App/App.csproj.user", "/r/Shared/*.targets"] },
            ItemFiles = [new CSharpItemFile("/r/Shared/logo.txt", "/r/App/App.csproj")],
            OutputFolders = ["/r/App/bin", "/r/App/obj"],
            Untold = ["'@(Made)': it names an item list, which makes no one name"],
        }], null);
        var record = new CSharpProjectRecord(CSharpProjectRecord.CurrentSchema, "App/App.csproj", "inputs", "outside", read, ["App"])
        {
            Prepared = new ResolverPrepared.Ran("csharp", "/r/App/App.csproj", "dotnet restore", "/r/App", null, []),
            Generated = [new CSharpGeneratedRecord("from", new CSharpGenerated(["/r/App/obj/g.cs"], null))],
            Emitted = [new CSharpEmitted(0, "made", "metadata", "/r/graph/generated/app/0/metadata/App.dll")],
            Writes = ["/r/App/bin/App.dll", "/r/App/obj/ref/App.dll"],
        };

        Assert.Null(record.Problem());

        store.WriteGraphResolved(file, CSharpProjectRecord.What, record);
        var back = store.ReadGraphResolved<CSharpProjectRecord>(file, CSharpProjectRecord.What);

        Assert.NotNull(back);
        Assert.Equal(Json(record), Json(back));
        Assert.Null(back.Read.Why);
        Assert.Equal(new string?[] { null, "/r/Lib/Lib.csproj" }, back.Read.Builds[0].References.Select(reference => reference.Project));
        Assert.Equal([new CSharpItemFile("/r/Shared/logo.txt", "/r/App/App.csproj")], back.Read.Builds[0].ItemFiles);
        Assert.Equal(["EmbeddedResource", "ProjectReference"], back.Read.Builds[0].ItemTypes!.Types);
        Assert.Equal(("key", "/sdk/Roslyn"), (back.Read.Builds[0].ItemTypes!.Key, back.Read.Builds[0].ItemTypes!.Toolset));
        Assert.Equal(["%(_MSBuildProjectReferenceExistent.OutputItemType)"], back.Read.Builds[0].ItemTypes!.Computed);
        Assert.Equal(["/r/App/App.csproj.user", "/r/Shared/*.targets"], back.Read.Builds[0].ItemTypes!.Probed);
        Assert.Equal(["'@(Made)': it names an item list, which makes no one name"], back.Read.Builds[0].Untold);
        Assert.Equal(["/r/App/bin", "/r/App/obj"], back.Read.Builds[0].OutputFolders);
        Assert.Null(Assert.IsType<ResolverPrepared.Ran>(back.Prepared).Failed);
        Assert.Null(back.Generated[0].Generated.Why);
    }

    /// <summary>
    /// A C# project's record of generators' runs kept though they did not write all they write - one stopped before them, one
    /// run without a project it references and an assembly that is not there - reads back from the store as it was written,
    /// each it ran without with its project and why; and one that holds no list of what a run ran without is refused.
    /// </summary>
    [Fact]
    public void ACSharpProjectsRecordOfGeneratorRunsKeptThoughPartial_ReadsBackFromTheStore()
    {
        using var directory = new TempDirectory();
        var (store, _) = Store(directory);
        var file = directory.Combine("resolved", "csharp", "projects", "app.json");
        var listed = new CSharpItemTypes([], [], null) { Key = "key" };
        var read = new CSharpProjectRead("/r/App/App.csproj", [new CSharpBuild("net8.0", ["/r/App/Use.cs"], []) { ItemTypes = listed }, new CSharpBuild("net10.0", ["/r/App/Use.cs"], []) { ItemTypes = listed }], null);
        var compilations = new CSharpCompilations(new PhysicalFileSystem(FilePermissionsFactory.Create()), StringComparer.Ordinal, directory.Path, directory.Combine(".kept"));
        CSharpLeftOut[] without = [CSharpLeftOut.To("Lib/obj/ref/Lib.dll", "Lib/Lib.csproj", CSharpUnreferenced.Of(directory.Combine("Lib", "Lib.csproj"), "it is not compiled: why", compilations)), CSharpLeftOut.NotThere("/o/Gone.dll")];
        var record = new CSharpProjectRecord(CSharpProjectRecord.CurrentSchema, "App/App.csproj", "inputs", "outside", read, ["App"])
        {
            Generated =
            [
                new CSharpGeneratedRecord("one", new CSharpGenerated([], null) { Stopped = "they did not run: its compiler stopped before them: Use.cs(1,9): error CS1002: ; expected" }),
                new CSharpGeneratedRecord("two", new CSharpGenerated(["/r/App/obj/g.cs"], null) { Without = without }),
            ],
        };

        Assert.Null(record.Problem());

        store.WriteGraphResolved(file, CSharpProjectRecord.What, record);
        var back = store.ReadGraphResolved<CSharpProjectRecord>(file, CSharpProjectRecord.What);

        Assert.NotNull(back);
        Assert.Equal(Json(record), Json(back));
        Assert.Equal("they did not run: its compiler stopped before them: Use.cs(1,9): error CS1002: ; expected", back.Generated[0].Generated.Stopped);
        Assert.Equal([("Lib/obj/ref/Lib.dll", "Lib/Lib.csproj", "it is not compiled: why"), ("/o/Gone.dll", null, "it is not there")], back.Generated[1].Generated.Without.Select(each => (each.Reference, each.Project, each.Why)));
        Assert.Equal("it misses a list", (record with { Generated = [new CSharpGeneratedRecord("two", new CSharpGenerated([], null) { Without = null! })] }).Problem());
    }

    /// <summary>
    /// What the resolver's preparation did for a project is kept in the one shape both its cases are written in: one that ran
    /// - what it said, the names it ran without - and one not run - why - are written so and each read back as the case it
    /// is, its doubt the same, as is a record of that shape the store holds; one of a shape no release wrote - holding a
    /// member no writer writes, as a build before this shape wrote its doubt, or missing the names its child ran without,
    /// which every writer writes - is none; and one holding why it was not run beside what a run leaves holds both, and one
    /// saying no why is neither: each refused as a record that does not read - made again, never read as either, never
    /// thrown.
    /// </summary>
    [Fact]
    public void WhatAPreparationDid_IsKeptInTheOneShapeItsWriterWrites_EachCaseReadAsItself_AnotherShapeRefused()
    {
        using var directory = new TempDirectory();
        var (store, _) = Store(directory);
        var file = directory.Combine("resolved", "csharp", "projects", "app.json");
        var record = new CSharpProjectRecord(CSharpProjectRecord.CurrentSchema, "App/App.csproj", "inputs", "outside", new CSharpProjectRead("/r/App/App.csproj", [], "its build tool failed"), ["App"]);
        var ran = new ResolverPrepared.Ran("csharp", "/r/App/App.csproj", "dotnet restore", "/r/App", "error NU1101: gone", ["FEED_TOKEN"]);
        var unrun = new ResolverPrepared.Unrun("csharp", "/r/App/App.csproj", "dotnet restore", "/r/App", "its folder cannot be told");

        foreach (var (prepared, members) in new (ResolverPrepared, string)[] { (ran, "language project command directory failed withheld"), (unrun, "language project command directory withheld unrun") })
        {
            store.WriteGraphResolved(file, CSharpProjectRecord.What, record with { Prepared = prepared });
            var written = JsonNode.Parse(File.ReadAllText(file))!["prepared"]!.AsObject();
            var back = store.ReadGraphResolved<CSharpProjectRecord>(file, CSharpProjectRecord.What)!.Prepared;

            Assert.Equal(members, string.Join(' ', written.Select(member => member.Key)));
            Assert.Equal(prepared.GetType(), back!.GetType());
            Assert.Equal(prepared.Doubt, back.Doubt);
        }

        Assert.Equal(
            "'dotnet restore' in '/r/App' was not run: its folder cannot be told",
            Assert.IsType<ResolverPrepared.Unrun>(Kept("""{"language":"csharp","project":"/r/App/App.csproj","command":"dotnet restore","directory":"/r/App","withheld":[],"unrun":"its folder cannot be told"}""")).Doubt);
        Assert.Null(Assert.IsType<ResolverPrepared.Ran>(Kept("""{"language":"csharp","project":"/r/App/App.csproj","command":"dotnet restore","directory":"/r/App","withheld":[]}""")).Doubt);
        Assert.Null(Read("""{"language":"csharp","project":"/r/App/App.csproj","command":"dotnet restore","directory":"/r/App","failed":"error","withheld":[],"unrun":"its folder cannot be told"}"""));
        Assert.Null(Read("""{"language":"csharp","project":"/r/App/App.csproj","command":"dotnet restore","directory":"/r/App","withheld":["FEED_TOKEN"],"unrun":"its folder cannot be told"}"""));
        Assert.Null(Read("""{"language":"csharp","project":"/r/App/App.csproj","command":"dotnet restore","directory":"/r/App","withheld":[],"unrun":" "}"""));
        Assert.Null(Read("""{"language":"csharp","project":"/r/App/App.csproj","command":"dotnet restore","directory":"/r/App","withheld":[],"doubt":null}"""));
        Assert.Null(Read("""{"language":"csharp","project":"/r/App/App.csproj","command":"dotnet restore","directory":"/r/App"}"""));

        // The record as the store holds it, its preparation the one given, read back.
        CSharpProjectRecord? Read(string preparation)
        {
            store.WriteGraphResolved(file, CSharpProjectRecord.What, record);
            var text = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            text["prepared"] = JsonNode.Parse(preparation);
            File.WriteAllText(file, text.ToJsonString());
            return store.ReadGraphResolved<CSharpProjectRecord>(file, CSharpProjectRecord.What);
        }

        ResolverPrepared? Kept(string preparation) => Read(preparation)!.Prepared;
    }

    /// <summary>
    /// The mark of a resolver's record found not to read is put as every record of the store a sync keeps is: its wait for a
    /// program that holds the mark ends at the stop of the work the read is made for, the record left unmarked and said so -
    /// never a put handed none, which would wait past that stop for as long as the holder held the mark.
    /// </summary>
    [Fact]
    public void AResolversRecordFoundNotToRead_IsMarkedUnderTheStopOfItsWork()
    {
        using var directory = new TempDirectory();
        using var stop = new CancellationTokenSource();
        var file = directory.Combine("resolved", "projects", "shop.json");
        var marks = directory.Combine("resolved", "unread");
        var mark = Path.Combine(marks, "shop");
        const string What = "a toy package's record of the run's codebase graph";
        var output = Substitute.For<IHarnessOutput>();
        var held = new StoppedWhileHeld(new HarnessFactory().FileSystem, nameof(IFileSystem.WriteAtomic), stop);
        var store = new OrchestrationStore(held, output);
        ToyRecord? read;
        bool unread;

        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "{\"package\":\" \",\"files\":[]}");

        using (FileHolds.StoppedBy(stop.Token))
        {
            read = store.ReadGraphResolved<ToyRecord>(file, What, marks, "shop", "shop/shop.toyproj", out unread);
        }

        // The mark's put was the one held, and the work's stop, handed to it, ended its wait: nothing marked, and said so.
        Assert.Equal((null, true), (read, unread));
        Assert.Equal((mark, true), (held.Held, held.Stopped));
        Assert.False(File.Exists(mark));

        var stopped = StoppedLeavingException.LeftUndone(StoppedWhileHeld.Undone(mark), stop.Token).Message.TrimEnd('.');

        output.Received(1).Warn("graph", $"'{file}' is {What}, and does not read as one: it names no package; nor could it be marked for the graph's next sync to make again: {stopped}. It is taken as none: the graph's sync makes it again where it reaches it.");
        output.ReceivedWithAnyArgs(1).Warn(default!, default!);
    }

    /// <summary>A toy resolver's record of a package: what the store keeps for a resolver that is not C#'s.</summary>
    private sealed record ToyRecord(string Package, IReadOnlyList<string> Files) : ICodeGraphResolvedRecord
    {
        public string? Problem() => string.IsNullOrWhiteSpace(Package) ? "it names no package" : null;
    }

    /// <summary>
    /// An extract is kept deflated, smaller than its JSON, and reads back as it was; one left as plain JSON, cut
    /// short anywhere in what it holds, or with one byte of it otherwise, does not read as one, told why. One cut within the
    /// checksum after what it holds is whole or none: no file is ever answered in part.
    /// </summary>
    [Fact]
    public void AnExtract_IsKeptDeflated_AndIsNoneWhereItsBytesAreNotThoseWritten()
    {
        using var directory = new TempDirectory();
        var (store, layout) = Store(directory);
        var file = layout.GraphExtractFile(CodeGraphIds.ExtractName(Blob, "src/a.toy", "toy", 1));
        var extract = new FileExtract([.. Enumerable.Range(0, 40).Select(at => new ExtractNode($"toy:N{at}", CodeNodeKinds.Type, $"N{at}", $"N{at}", at + 1, at + 1, $"class N{at}"))]);

        store.WriteGraphExtract(file, new CodeGraphStoredExtract(CodeGraphManifest.CurrentSchema, "toy", 1, Blob, "src/a.toy", 40, extract.WithDigests(string.Concat(Enumerable.Range(0, 40).Select(at => $"class N{at}\n")))));
        var written = File.ReadAllBytes(file);
        var json = CodebaseGraphTree.ExtractText(file);

        Assert.InRange(written.Length, 1, json.Length / 2);
        Assert.Equal(extract.Nodes.Select(node => node.Id), Read()!.Extract.Nodes.Select(node => node.Id));

        File.WriteAllText(file, json);
        Assert.Null(store.ReadGraphExtract(file, out var plain, out _));
        Assert.StartsWith("it does not inflate: ", plain, StringComparison.Ordinal);

        foreach (var length in new[] { 1, 2, 12, written.Length / 2, written.Length - 16 })
        {
            File.WriteAllBytes(file, written[..length]);
            Assert.Null(store.ReadGraphExtract(file, out var cut, out _));
            Assert.NotNull(cut);
        }

        File.WriteAllBytes(file, written[..^1]);
        Assert.Equal(extract.Nodes.Select(node => node.Id), (store.ReadGraphExtract(file, out _, out _)?.Extract ?? extract).Nodes.Select(node => node.Id));

        var otherwise = (byte[])written.Clone();
        otherwise[written.Length / 2] ^= 0x10;
        File.WriteAllBytes(file, otherwise);
        Assert.Null(store.ReadGraphExtract(file, out var why, out _));
        Assert.NotNull(why);

        CodeGraphStoredExtract? Read()
        {
            var read = store.ReadGraphExtract(file, out var unread, out _);
            Assert.Null(unread);
            return read;
        }
    }

    /// <summary>
    /// A take-out of an extract that did not read takes out the very file that was read: one a sync wrote there since - a new
    /// file renamed over it - stands otherwise, and is kept; the one read, standing as it was, goes. Neither is a take-out
    /// left undone: the file read is gone either way, so nothing is answered. Red where the take-out takes out whatever
    /// stands at the path.
    /// </summary>
    [Fact]
    public void AnExtractTakenOut_IsTheVeryFileThatWasRead_NeverOneASyncWroteSince()
    {
        using var directory = new TempDirectory();
        var (store, layout) = Store(directory);
        var name = CodeGraphIds.ExtractName(Blob, "src/a.toy", "toy", 1);
        var file = layout.GraphExtractFile(name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "no record");
        var replaced = file + ".made";

        Assert.Null(store.ReadGraphExtract(file, out var unread, out var read));
        Assert.NotNull(unread);
        File.WriteAllText(replaced, "no record either");
        File.Move(replaced, file, overwrite: true);

        Assert.Null(store.DeleteGraphExtract(layout, name, "src/a.toy", read!, TestContext.Current.CancellationToken));
        Assert.True(File.Exists(file));
        Assert.Null(store.ReadGraphExtract(file, out _, out var again));
        Assert.Null(store.DeleteGraphExtract(layout, name, "src/a.toy", again!, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(file));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(file)!));
        Assert.Empty(store.GraphExtractsUnread(layout));
    }

    /// <summary>
    /// A take-out removes by the file's own standing, weighed once it is moved aside in one step, never by a look and a
    /// removal of whatever stands at the path after it: one a sync renamed over the file read between the look and the move
    /// is put back as it was, never removed, and nothing aside is left; one gone between them - the run's removal among it,
    /// the file alone or its folder with it - is out of the graph, taken out as surely, never answered as one that could not
    /// be, on every system. None is marked. Red where the take-out removes whatever stands at the path after its look, or
    /// answers a file gone, or its folder, as one it could not take out - as it did on Windows, whose rename raised a plain
    /// <see cref="IOException"/> for either.
    /// </summary>
    [Theory]
    [InlineData("renamed over")]
    [InlineData("gone")]
    [InlineData("folder gone")]
    public void AnExtractTakenOut_ByItsStandingOnceMovedAside_KeepsOneASyncRenamedOverItAfterTheLook_AndTakesAGoneOneForTakenOut(string between)
    {
        using var directory = new TempDirectory();
        var name = CodeGraphIds.ExtractName(Blob, "src/a.toy", "toy", 1);
        var (store, layout) = Store(directory, inner => new BeforeTheFirstMove(inner, source =>
        {
            if (between == "renamed over")
            {
                File.WriteAllText(source + ".made", "no record either");
                File.Move(source + ".made", source, overwrite: true);
                return;
            }

            File.Delete(source);

            if (between == "folder gone")
            {
                Directory.Delete(Path.GetDirectoryName(source)!);
            }
        }));
        var file = layout.GraphExtractFile(name);
        var folder = Path.GetDirectoryName(file)!;
        Directory.CreateDirectory(folder);
        File.WriteAllText(file, "no record");

        Assert.Null(store.ReadGraphExtract(file, out var unread, out var read));
        Assert.NotNull(unread);

        List<string>? left = between switch
        {
            "renamed over" => ["no record either"],
            "gone" => [],
            _ => null,
        };

        Assert.Null(store.DeleteGraphExtract(layout, name, "src/a.toy", read!, TestContext.Current.CancellationToken));
        Assert.Equal(left, Directory.Exists(folder) ? Directory.EnumerateFiles(folder).Select(File.ReadAllText).ToList() : null);
        Assert.Empty(store.GraphExtractsUnread(layout));
    }

    /// <summary>
    /// What becomes of extracts a read found untold is worded once, for a read of one and a check's refusal of many alike:
    /// the graph's next sync makes again each not there or taken out and each left there marked; the next read that meets one
    /// left there tries again first; one that could not be marked leaves it to the reads. Red where a wording is changed in
    /// one form and not the others, or the count's words are not the count's.
    /// </summary>
    [Fact]
    public void WhatBecomesOfExtractsFoundUntold_IsWordedOnce_ForOneAndForMany()
    {
        var marked = new GraphExtractLeft("held", Marked: true);
        var unmarked = new GraphExtractLeft("held", Marked: false);

        Assert.Equal(
            [
                "the graph's next sync makes it again",
                "the graph's next sync makes them again",
                "the graph's next sync makes it again - it is left there marked for it - and the next read that meets it before then tries again to take it out",
                "the graph's next sync makes them again - each left there marked for it - and the next read that meets an extract left there before then tries again to take it out",
                "the next read that meets it tries again to take it out, and the graph's next sync makes again what it finds not there or marked",
                "the next read that meets an extract left there tries again to take it out, and the graph's next sync makes again what it finds not there or marked",
            ],
            [
                GraphExtractLeft.ThenOf([null]),
                GraphExtractLeft.ThenOf([null, null]),
                GraphExtractLeft.ThenOf([marked]),
                GraphExtractLeft.ThenOf([null, marked]),
                GraphExtractLeft.ThenOf([unmarked]),
                GraphExtractLeft.ThenOf([marked, unmarked]),
            ]);
    }

    /// <summary>
    /// An extract found not to read whose file was not there as its standing was looked at - one that came there between the
    /// look and the read - is never said taken out: nothing confirms which file was read, so it is left, marked for the
    /// graph's next sync to make again - which would otherwise take the file there for present - and why is answered. Red
    /// where nothing is answered, or nothing is marked.
    /// </summary>
    [Fact]
    public void AnExtractFoundNotToRead_WhoseStandingWasNotThere_IsLeftAndMarked_NeverSaidTakenOut()
    {
        using var directory = new TempDirectory();
        var (store, layout) = Store(directory);
        var name = CodeGraphIds.ExtractName(Blob, "src/a.toy", "toy", 1);
        var file = layout.GraphExtractFile(name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "no record");

        Assert.Equal(
            new GraphExtractLeft("how it stood as it was read is not known, for no file was there as it was looked at, so nothing confirms the file there is the one read", Marked: true),
            store.DeleteGraphExtract(layout, name, "src/a.toy", read: null, TestContext.Current.CancellationToken));
        Assert.True(File.Exists(file));
        Assert.Equal([(name, "src/a.toy")], store.GraphExtractsUnread(layout).Select(mark => (mark.Key, mark.Value)));

        store.ClearGraphExtractUnread(layout, name);
        Assert.Empty(store.GraphExtractsUnread(layout));
    }

    /// <summary>
    /// A take-out's move waits while another program holds the file, each wait told, and the caller's stop ends it: the file
    /// read is left where it was - nothing moved aside, nothing left beside it - marked for the graph's next sync to make
    /// again, though that stop stands as the mark is written, and why is answered, with what the move waited on. Red where
    /// the move is given no stop of the caller's, and moves the file all the same; where the mark's write is not made once
    /// the stop was asked; or where what the stop left undone is not said.
    /// </summary>
    [Fact]
    public void AnExtractTakeOut_TheCallerStopsAsItsMoveWaits_LeavesTheFileReadThereMarked_SayingWhy()
    {
        using var directory = new TempDirectory();
        using var stop = new CancellationTokenSource();
        var name = CodeGraphIds.ExtractName(Blob, "src/a.toy", "toy", 1);

        // The caller stops as the move aside waits for another program to let go of the file.
        StoppedWhileHeld? held = null;
        var (store, layout) = Store(directory, inner => held = new StoppedWhileHeld(inner, nameof(IFileSystem.ReplaceFileAsync), stop));
        var file = layout.GraphExtractFile(name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "no record");

        Assert.Null(store.ReadGraphExtract(file, out var unread, out var read));
        Assert.NotNull(unread);

        var left = store.DeleteGraphExtract(layout, name, "src/a.toy", read!, stop.Token);

        Assert.Equal(new GraphExtractLeft($"its move aside was stopped before it was done: {StoppedWhileHeld.Undone(held!.Held!)}", Marked: true), left);
        Assert.Equal([file], Directory.EnumerateFiles(Path.GetDirectoryName(file)!));
        Assert.Equal("no record", File.ReadAllText(file));
        Assert.Equal([(name, "src/a.toy")], store.GraphExtractsUnread(layout).Select(mark => (mark.Key, mark.Value)));
    }

    /// <summary>
    /// The mark of an extract a take-out left there is written under the stop the take-out was given: a wait of its write on
    /// another program's hold ends by it, and the extract is said as left unmarked, with why and what the write waited on -
    /// a clean-up's stop never raised over the read. Red where the mark's write waits on no stop, or raises it.
    /// </summary>
    [Fact]
    public void AnExtractLeftThere_WhoseMarkTheCallerStopsAsItsWriteWaits_IsSaidNotMarked()
    {
        using var directory = new TempDirectory();
        using var stop = new CancellationTokenSource();
        var name = CodeGraphIds.ExtractName(Blob, "src/a.toy", "toy", 1);
        var (store, layout) = Store(
            directory,
            inner => new StoppedWhileHeld(new BeforeEachMove(inner, (_, _, _) => throw new IOException("the file is held")), nameof(IFileSystem.WriteAtomic), stop));
        var file = layout.GraphExtractFile(name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "no record");

        Assert.Null(store.ReadGraphExtract(file, out var unread, out var read));
        Assert.NotNull(unread);

        Assert.Equal(
            new GraphExtractLeft(
                $"the file is held; nor could it be marked for the graph's next sync to make again: The work was stopped, and {StoppedWhileHeld.Undone(layout.GraphExtractUnreadFile(name))}",
                Marked: false),
            store.DeleteGraphExtract(layout, name, "src/a.toy", read!, stop.Token));
        Assert.Equal("no record", File.ReadAllText(file));
        Assert.Empty(store.GraphExtractsUnread(layout));
    }

    /// <summary>
    /// An extract a take-out moved aside that cannot be removed there is out of the graph, and left for the graph's sweep -
    /// said, naming where it is left and why, never left without a word. Red where it is left unsaid.
    /// </summary>
    [Fact]
    public void AnExtractMovedAside_ThatCannotBeRemoved_IsLeftForTheSweep_AndSaid()
    {
        using var directory = new TempDirectory();
        var output = Substitute.For<IHarnessOutput>();
        var (_, layout) = Store(directory);
        string? aside = null;
        var store = new OrchestrationStore(
            new BeforeEachMove(new HarnessFactory().FileSystem, (_, _, destination) => aside = destination, refused: path => path == aside ? "the file is held" : null),
            output);
        var name = CodeGraphIds.ExtractName(Blob, "src/a.toy", "toy", 1);
        var file = layout.GraphExtractFile(name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "no record");

        Assert.Null(store.ReadGraphExtract(file, out var unread, out var read));
        Assert.NotNull(unread);

        Assert.Null(store.DeleteGraphExtract(layout, name, "src/a.toy", read!, TestContext.Current.CancellationToken));
        Assert.Equal([aside!], Directory.EnumerateFiles(Path.GetDirectoryName(file)!));
        Assert.EndsWith(OrchestrationStore.GraphExtractAsideExtension, aside!, StringComparison.Ordinal);
        Assert.Empty(store.GraphExtractsUnread(layout));
        output.Received(1).Warn(
            "graph",
            $"the extract '{file}', found not to read, was moved aside to '{aside}' to be taken out, and could not be removed there: the file is held. It is out of the graph, named by no record, for the graph's sweep to remove.");
        output.ReceivedWithAnyArgs(1).Warn(default!, default!);
    }

    /// <summary>
    /// A file a take-out moved aside whose standing there cannot be looked at is never removed - nothing confirms it is the
    /// file read - but put back where it was, marked for the graph's next sync to make again, and why answered; nothing is
    /// left aside, and nothing said beside the answer. Red where it is removed, or put back and said taken out.
    /// </summary>
    [Fact]
    public void AFileMovedAside_WhoseStandingThereCannotBeLookedAt_IsPutBackAndMarked_SayingWhy()
    {
        using var directory = new TempDirectory();
        var output = Substitute.For<IHarnessOutput>();
        var (_, layout) = Store(directory);
        var name = CodeGraphIds.ExtractName(Blob, "src/a.toy", "toy", 1);
        var file = layout.GraphExtractFile(name);
        var store = new OrchestrationStore(
            new BeforeEachMove(
                new HarnessFactory().FileSystem,
                (_, _, _) => { },
                unseen: path => path.EndsWith(OrchestrationStore.GraphExtractAsideExtension, StringComparison.Ordinal) ? "the disk is unwell" : null),
            output);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "no record");

        Assert.Null(store.ReadGraphExtract(file, out var unread, out var read));
        Assert.NotNull(unread);

        Assert.Equal(
            new GraphExtractLeft("how it stands could not be looked at: the disk is unwell", Marked: true),
            store.DeleteGraphExtract(layout, name, "src/a.toy", read!, TestContext.Current.CancellationToken));
        Assert.Equal([file], Directory.EnumerateFiles(Path.GetDirectoryName(file)!));
        Assert.Equal("no record", File.ReadAllText(file));
        Assert.Equal([(name, "src/a.toy")], store.GraphExtractsUnread(layout).Select(mark => (mark.Key, mark.Value)));
        output.DidNotReceiveWithAnyArgs().Warn(default!, default!);
    }

    /// <summary>
    /// A file a take-out moved aside that is another's - a sync renamed it over the one read between the look and the move -
    /// and that cannot be put back, its move back refused or stopped by the caller as it waits, is left aside for the graph's
    /// sweep, the path holding none, which the next sync makes again - said, naming where it is left and why, never left
    /// without a word; nothing is marked, for nothing is there. Red where it is left unsaid, or the move back is given no
    /// stop of the caller's, or what the stopped move waited on is not said.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFileMovedAside_ThatCannotBePutBack_IsLeftForTheSweep_AndSaid(bool stopped)
    {
        using var directory = new TempDirectory();
        using var stop = new CancellationTokenSource();
        var output = Substitute.For<IHarnessOutput>();
        var (_, layout) = Store(directory);
        string? aside = null;
        var store = new OrchestrationStore(
            new BeforeEachMove(
                new HarnessFactory().FileSystem,
                (move, source, destination) =>
                {
                    if (move == 1)
                    {
                        // A sync renames its own over the file read between the look and the move aside.
                        aside = destination;
                        File.WriteAllText(source + ".made", "no record either");
                        File.Move(source + ".made", source, overwrite: true);
                    }
                    else if (stopped)
                    {
                        stop.Cancel();
                    }
                    else
                    {
                        throw new IOException("the file is held");
                    }
                }),
            output);
        var name = CodeGraphIds.ExtractName(Blob, "src/a.toy", "toy", 1);
        var file = layout.GraphExtractFile(name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "no record");

        Assert.Null(store.ReadGraphExtract(file, out var unread, out var read));
        Assert.NotNull(unread);

        var why = stopped ? $"Its move back was stopped before it was done: {StoppedWhileHeld.Undone(file)}." : "the file is held.";

        Assert.Null(store.DeleteGraphExtract(layout, name, "src/a.toy", read!, stop.Token));
        Assert.Equal([aside!], Directory.EnumerateFiles(Path.GetDirectoryName(file)!));
        Assert.Equal("no record either", File.ReadAllText(aside!));
        Assert.Empty(store.GraphExtractsUnread(layout));
        output.Received(1).Warn(
            "graph",
            $"the file at '{file}', moved aside to '{aside}' as the extract found not to read there was taken out, could not be put back: {why} It is left there, named by no record, for the graph's sweep to remove; '{file}' holds none, which the graph's next sync makes again.");
        output.ReceivedWithAnyArgs(1).Warn(default!, default!);
    }

    /// <summary>
    /// The real file system, doing <c>before</c> to each move it is asked for - given its number from 1, its source and its
    /// destination - before it makes it, and refusing each removal <c>refused</c> gives why for. A move whose own stop
    /// <c>before</c> asked is one that waited on another program's hold as it was asked: the stop ends it as the real wait's
    /// does, saying what it left undone (<see cref="StoppedWhileHeld.Undone"/>).
    /// </summary>
    private sealed class BeforeEachMove(IFileSystem inner, Action<int, string, string> before, Func<string, string?>? refused = null, Func<string, string?>? unseen = null) : PassThroughFileSystem(inner)
    {
        private int _moves;

        public override FileStanding? StandingOf(string path)
            => unseen?.Invoke(path) is { } why ? throw new IOException(why) : base.StandingOf(path);

        public override async Task ReplaceFileAsync(string source, string destination, CancellationToken cancellationToken)
        {
            before(Interlocked.Increment(ref _moves), source, destination);

            if (cancellationToken.IsCancellationRequested)
            {
                throw StoppedLeavingException.LeftUndone(StoppedWhileHeld.Undone(destination), cancellationToken);
            }

            await base.ReplaceFileAsync(source, destination, cancellationToken);
        }

        public override void DeleteFile(string path)
        {
            if (refused?.Invoke(path) is { } why)
            {
                throw new IOException(why);
            }

            base.DeleteFile(path);
        }
    }

    /// <summary>The real file system, doing <c>before</c> to the source of the first move it is asked for, before it moves it.</summary>
    private sealed class BeforeTheFirstMove(IFileSystem inner, Action<string> before) : PassThroughFileSystem(inner)
    {
        private int _moves;

        public override async Task ReplaceFileAsync(string source, string destination, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _moves) == 1)
            {
                before(source);
            }

            await base.ReplaceFileAsync(source, destination, cancellationToken);
        }
    }

    /// <summary>
    /// On a file system that tells no file's times, an extract a sync wrote over the one read since - of the very length -
    /// is never taken for it: a standing with no time confirms nothing (<see cref="FileStanding.StandsAs"/>), so nothing
    /// is taken out, and the next read finds the file as it is - and the take-out answers why it left the file there, for
    /// the read to say in place of a take-out it did not do. Red where the take-out holds the file to its standing by
    /// equality, which two standings of one length and no times pass, or answers nothing for the file it left.
    /// </summary>
    [Fact]
    public void AnExtractTakenOut_OnAFileSystemOfNoTimes_IsNeverOneASyncWroteSinceOfTheSameLength()
    {
        using var directory = new TempDirectory();
        var (_, layout) = Store(directory);
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(new NoTimes(harness.FileSystem), harness.Output);
        var name = CodeGraphIds.ExtractName(Blob, "src/a.toy", "toy", 1);
        var file = layout.GraphExtractFile(name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "no record");
        var replaced = file + ".made";

        Assert.Null(store.ReadGraphExtract(file, out var unread, out var read));
        Assert.NotNull(unread);
        Assert.Equal((9L, (DateTime?)null), (read!.Length, read.Written));
        File.WriteAllText(replaced, "no recorc");
        File.Move(replaced, file, overwrite: true);

        Assert.Equal(new GraphExtractLeft("nothing confirms the file there is the one read, for the file system tells none of its times", Marked: true), store.DeleteGraphExtract(layout, name, "src/a.toy", read, TestContext.Current.CancellationToken));
        Assert.Equal("no recorc", File.ReadAllText(file));
        Assert.Equal([(name, "src/a.toy")], store.GraphExtractsUnread(layout).Select(mark => (mark.Key, mark.Value)));
    }

    /// <summary>
    /// Every record of the graph reads back from the strict store as it was written - an extract with every field, a
    /// manifest whose entry names no blob, a link result - and one the store would not read back is never written.
    /// </summary>
    [Fact]
    public void EachRecord_ReadsBackFromTheStore_AsItWasWritten()
    {
        using var directory = new TempDirectory();
        var (store, layout) = Store(directory);
        const string Text = "class A\n  go\nend\n";
        var lines = CodeFileText.Lines(Text);
        var extract = new FileExtract([Node with { SubKind = "class", Scope = "app", Modifiers = ["public", "static"], Prototype = true, Test = true, Summary = "An \U0001F600 A." }, Node with { Id = "toy:A.b", Kind = CodeNodeKinds.Member, Name = "b", Qualified = "A.b", Start = 2, End = 3, Parent = "toy:A", BodyStart = null, MinArity = null, MaxArity = null, ValueType = "Repo", Extends = "A" }])
        {
            Scopes = [new ExtractScope("app", Open: true) { Parent = "root" }, new ExtractScope("root", Open: false)],
            Imports = [new ExtractImport(CodeImportForms.Scope, "lib", 1) { Prefix = "l", Show = ["X"], Hide = ["Y"], Global = true }],
            AddressRoots = [new ExtractAddressRoot("package:x/", "lib")],
            References =
            [
                new ExtractReference("toy:A", CodeEdgeKinds.Calls, "Go", 2) { Arity = 1, Qualifier = new ExtractQualifier(CodeQualifierKinds.Named, "B") },
                new ExtractReference("toy:A", CodeEdgeKinds.Calls, "Save", 3) { Arity = 0, Qualifier = new ExtractQualifier(CodeQualifierKinds.Value, "repo.Store") },
            ],
            Generated = "a generator wrote it",
            Dynamic = [new ExtractDynamic(3, "a call through a pointer", "pointer-call")],
        }.WithDigests(Text);
        var stored = new CodeGraphStoredExtract(CodeGraphManifest.CurrentSchema, "toy", 1, Blob, "src/a.toy", lines.Count, extract);
        var file = layout.GraphExtractFile(CodeGraphIds.ExtractName(Blob, "src/a.toy", "toy", 1));

        store.WriteGraphExtract(file, stored);
        Assert.Equal(Json(stored), Json(store.ReadGraphExtract(file, out _, out _)!));

        // A manifest's files are in ordinal order, as it is read back.
        var files = new SortedDictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal)
        {
            ["src/a.toy"] = new(Blob, CodeFileStates.Parsed, 10) { Language = "toy", Extract = CodeGraphIds.ExtractName(Blob, "src/a.toy", "toy", 1) },
            ["link"] = new(null, CodeFileStates.Link, 0),
        };
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        var manifest = new CodeGraphManifest(CodeGraphManifest.CurrentSchema, "1.0.0", extractors, directory.Path, null, true, DateTimeOffset.UnixEpoch, files, CodeGraphManifest.DigestOf(extractors, files));

        var written = store.WriteGraphManifest(layout, manifest, null, null, NoFile, null, out _, out _);
        var manifestRead = store.ReadGraphManifest(layout)!;
        Assert.Null(manifestRead.Files["link"].Blob);
        Assert.Null(manifestRead.Head);
        Assert.Equal(Json(written), Json(manifestRead));

        // A record the store would not read back is refused before a byte is written.
        var other = layout.GraphExtractFile(CodeGraphIds.ExtractName(Blob, "src/b.toy", "toy", 1));
        var refused = Assert.ThrowsAny<Exception>(() => store.WriteGraphExtract(other, stored with { Extract = extract with { Nodes = [Node with { Summary = "\uD83D" }] } }));
        Assert.Contains("a surrogate cut from its pair", refused.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(other));
    }

    /// <summary>A handle is the first six characters of an id's digest, lengthened for every id that shares them until none does.</summary>
    [Fact]
    public void AHandle_IsSixCharacters_LengthenedOnlyWhereTwoShareThem()
    {
        var ids = Enumerable.Range(0, 20_000).Select(at => $"toy:N{at}").ToList();
        var hashes = ids.ToDictionary(id => id, FileContentHash.OfText, StringComparer.Ordinal);
        var groups = ids.GroupBy(id => hashes[id][..CodeGraphIds.HandleLength], StringComparer.Ordinal).ToList();
        var clash = groups.First(group => group.Count() > 1).ToList();
        var alone = groups.First(group => group.Count() == 1).Single();

        var handles = CodeGraphIds.Handles(ids);

        Assert.Equal(ids.Count, handles.Values.Distinct(StringComparer.Ordinal).Count());
        // Each of a clash is lengthened exactly past what it shares with another, and no further.
        static int Shared(string one, string other)
        {
            var at = 0;

            while (at < one.Length && one[at] == other[at])
            {
                at++;
            }

            return at;
        }

        Assert.All(clash, id => Assert.Equal(1 + clash.Where(other => other != id).Max(other => Shared(hashes[id], hashes[other])), handles[id].Length));
        Assert.Equal(hashes[alone][..CodeGraphIds.HandleLength], handles[alone]);
        Assert.All(handles, pair => Assert.StartsWith(pair.Value, hashes[pair.Key], StringComparison.Ordinal));
    }

    /// <summary>A file entry is refused for each thing it gets wrong: its state, its blob, its size, and an extract named where it was not read.</summary>
    [Fact]
    public void AFileEntry_IsRefusedForEachThingItGetsWrong()
    {
        var read = new CodeGraphFileEntry(Blob, CodeFileStates.Parsed, 10) { Language = "toy", Extract = "aa/x.toy-1.json" };

        Assert.Null(read.Problem());
        Assert.Null(new CodeGraphFileEntry(null, CodeFileStates.Link, 0).Problem());
        Assert.Null(new CodeGraphFileEntry(new string('b', 64), CodeFileStates.Binary, 3).Problem());

        Assert.Contains("its state is 'lost'", (read with { State = "lost" }).Problem(), StringComparison.Ordinal);
        Assert.Equal("it names no blob", (read with { Blob = null }).Problem());
        Assert.Contains("is no object id", (read with { Blob = Blob.ToUpperInvariant() }).Problem(), StringComparison.Ordinal);
        Assert.Contains("is no object id", (read with { Blob = Blob[..39] }).Problem(), StringComparison.Ordinal);
        Assert.Equal("its size is below zero", (read with { Bytes = -1 }).Problem());
        Assert.Equal("it is parsed and names no extract", (read with { Extract = null }).Problem());
        Assert.Equal("it is binary and names an extract", (read with { State = CodeFileStates.Binary }).Problem());
        Assert.Equal("it is parsed and names no implementation", (read with { Language = null }).Problem());
        Assert.NotNull((read with { Extract = "../x.json" }).Problem());
        Assert.Null((read with { Settings = "digest" }).Problem());
        Assert.Equal("it names the settings it was read with and no extract", new CodeGraphFileEntry(new string('b', 64), CodeFileStates.Binary, 3) { Settings = "digest" }.Problem());
    }

    /// <summary>
    /// A path two processes' syncs changed otherwise, whose file may not be looked at as the later writes, is the other's still - this
    /// sync, which found it gone, takes it out only where nothing is there. Red where a look that fails ends the write, or is taken for
    /// a file that is gone (CodeGraphManifest.Over).
    /// </summary>
    [Fact]
    public void APathBothSyncsChanged_WhoseFileMayNotBeLookedAt_StaysTheOthers()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        var followed = Of(new string('a', 40));
        var onDisk = Of(new string('b', 40));
        var gone = Holding(new(StringComparer.Ordinal));

        var unlooked = gone.Over(onDisk, followed, ["a.bin"], _ => throw new UnauthorizedAccessException("it is closed to this user"), null);
        var looked = gone.Over(onDisk, followed, ["a.bin"], _ => null, null);

        Assert.Equal((onDisk.Files["a.bin"], 0), (unlooked.Manifest.Files["a.bin"], unlooked.Changed.Count));
        Assert.Equal((0, 1), (looked.Manifest.Files.Count, looked.Changed.Count));

        CodeGraphManifest Of(string blob) => Holding(new(StringComparer.Ordinal) { ["a.bin"] = new(blob, CodeFileStates.Binary, 3) });

        CodeGraphManifest Holding(Dictionary<string, CodeGraphFileEntry> files)
            => new(CodeGraphManifest.CurrentSchema, "1.0.0", extractors, "/tree", null, false, DateTimeOffset.UnixEpoch, files, CodeGraphManifest.DigestOf(extractors, files)) { Journal = JournalLines.MadeName() };
    }

    /// <summary>
    /// A manifest is refused for another schema, no tool or tree, an implementation unnamed or named twice, a path that is
    /// none, a bad entry, a file read by an implementation it names no version of or naming another extract than that
    /// version makes of its blob, and a digest that is not its own.
    /// </summary>
    [Fact]
    public void AManifest_IsRefusedForEachThingItGetsWrong()
    {
        var files = new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal) { ["src/a.toy"] = new(Blob, CodeFileStates.Parsed, 10) { Language = "toy", Extract = CodeGraphIds.ExtractName(Blob, "src/a.toy", "toy", 1) } };
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        var manifest = new CodeGraphManifest(CodeGraphManifest.CurrentSchema, "1.0.0", extractors, "/tree", null, false, DateTimeOffset.UnixEpoch, files, CodeGraphManifest.DigestOf(extractors, files)) { Journal = JournalLines.MadeName() };

        Assert.Null(manifest.Problem());

        // It names the journal its lines carry.
        Assert.Equal("it names no journal, which every manifest of its schema does", (manifest with { Journal = null }).Problem());
        Assert.Equal("it names its journal by nothing", (manifest with { Journal = " " }).Problem());

        // A line of its journal follows one read by the same readings alone: of another reading, it is written whole.
        Dictionary<string, string> one = new(StringComparer.Ordinal) { ["toy"] = "one" };
        Assert.NotNull((manifest with { Readings = one }).Following(manifest with { Readings = new Dictionary<string, string>(one, StringComparer.Ordinal) }, []));
        Assert.Null((manifest with { Readings = one }).Following(manifest with { Readings = new Dictionary<string, string>(StringComparer.Ordinal) { ["toy"] = "two" } }, []));
        Assert.Null((manifest with { Readings = one }).Following(manifest, []));

        // Two that name different languages contradict each other in none: the one's changes are made over the other, which
        // then records the readings of both - as a line only where the one on disk records them already, for no line names one.
        Dictionary<string, string> none = new(StringComparer.Ordinal);
        Dictionary<string, string> marks = new(StringComparer.Ordinal) { ["markdown"] = "two" };
        Assert.True((manifest with { Readings = one }).ReadsAlike(manifest with { Readings = none }));
        Assert.True((manifest with { Readings = none }).ReadsAlike(manifest with { Readings = one }));
        Assert.True((manifest with { Readings = one }).ReadsAlike(manifest with { Readings = marks }));
        Assert.False((manifest with { Readings = one }).ReadsAlike(manifest with { Readings = new Dictionary<string, string>(marks, StringComparer.Ordinal) { ["toy"] = "two" } }));
        Assert.False((manifest with { Readings = none }).ReadsAlike(manifest));
        Assert.False(manifest.ReadsAlike(manifest with { Readings = none }));
        Assert.Null((manifest with { Readings = one }).Following(manifest with { Readings = none }, []));
        Assert.Null((manifest with { Readings = none }).Following(manifest with { Readings = one }, []));

        var onDisk = manifest with { Readings = one };
        var both = (manifest with { Readings = marks }).Over(onDisk, manifest, [], _ => null, null).Manifest;
        var held = (manifest with { Readings = none }).Over(onDisk, manifest, [], _ => null, null).Manifest;
        Assert.Equal([("markdown", "two"), ("toy", "one")], both.Readings!.Select(reading => (reading.Key, reading.Value)).Order());
        Assert.Null(both.Following(onDisk, []));
        Assert.Equal([("toy", "one")], held.Readings!.Select(reading => (reading.Key, reading.Value)));
        Assert.NotNull(held.Following(onDisk, []));

        // The sum it holds once made is no part of what it says: a manifest whose sum is made equals one whose is not.
        var unsummed = new CodeGraphManifest(CodeGraphManifest.CurrentSchema, "1.0.0", extractors, "/tree", null, false, DateTimeOffset.UnixEpoch, files, CodeGraphManifest.DigestOf(extractors, files)) { Journal = JournalLines.MadeName() };
        var summed = unsummed with { };
        _ = summed.Sum;
        Assert.Equal(unsummed, summed);
        Assert.Equal(unsummed.GetHashCode(), summed.GetHashCode());
        Assert.Equal($"its schema is {CodeGraphManifest.CurrentSchema + 1}, and this build reads {SchemaAlone.Reads(CodeGraphManifest.ReadSchemas())}", (manifest with { Schema = CodeGraphManifest.CurrentSchema + 1 }).Problem());
        Assert.Equal("it names no tool", (manifest with { Tool = "" }).Problem());
        Assert.Equal("it names no tree", (manifest with { Tree = " " }).Problem());
        Assert.Contains("it names an implementation as 'toy' at version 0", (manifest with { Extractors = [new("toy", 0)] }).Problem(), StringComparison.Ordinal);
        Assert.Null((manifest with { Readings = new Dictionary<string, string> { ["toy"] = "one" } }).Problem());
        Assert.Equal("it names a reading of no language or of no key", (manifest with { Readings = new Dictionary<string, string> { ["toy"] = " " } }).Problem());
        Assert.NotNull((manifest with { Files = new Dictionary<string, CodeGraphFileEntry> { ["../a.toy"] = files["src/a.toy"] } }).Problem());
        Assert.Equal("its file 'src/a.toy': its size is below zero", (manifest with { Files = new Dictionary<string, CodeGraphFileEntry> { ["src/a.toy"] = files["src/a.toy"] with { Bytes = -1 } } }).Problem());
        Assert.Equal("it names the implementation 'toy' twice", (manifest with { Extractors = [new("toy", 1), new("toy", 2)] }).Problem());
        Assert.Equal("its file 'src/a.toy' was read by 'toy', which it names no version of", (manifest with { Extractors = [new("other", 1)] }).Problem());
        Assert.Equal(
            $"its file 'src/a.toy' names the extract '{files["src/a.toy"].Extract}', which is not the one 'toy' at version 2 makes of its blob",
            (manifest with { Extractors = [new("toy", 2)] }).Problem());
        Assert.Equal(
            "its file 'src/a.toy' names the extract 'aa/x.json', which is not the one 'toy' at version 1 makes of its blob",
            (manifest with { Files = new Dictionary<string, CodeGraphFileEntry> { ["src/a.toy"] = files["src/a.toy"] with { Extract = "aa/x.json" } } }).Problem());
        Assert.Equal("its digest is not the digest of what it says", (manifest with { Digest = "0" }).Problem());

        // A file read with settings names the extract made of them: one that says it was read with others names another.
        var settled = files["src/a.toy"] with { Settings = "digest", Extract = CodeGraphIds.ExtractName(Blob, "src/a.toy", "toy", 1, "digest") };
        var withSettings = new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal) { ["src/a.toy"] = settled };
        Assert.Null((manifest with { Files = withSettings, Digest = CodeGraphManifest.DigestOf(extractors, withSettings) }).Problem());
        var otherSettings = new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal) { ["src/a.toy"] = settled with { Settings = "other" } };
        Assert.Equal(
            $"its file 'src/a.toy' names the extract '{settled.Extract}', which is not the one 'toy' at version 1 makes of its blob",
            (manifest with { Files = otherSettings, Digest = CodeGraphManifest.DigestOf(extractors, otherSettings) }).Problem());

        // Its key naming is held to the shape's one rule of a sound keyNaming - the one the definition's check words for its
        // block - a policy named twice among it.
        Assert.Equal("its keyNaming names no policy", (manifest with { KeyNaming = [] }).Problem());
        Assert.Equal("its keyNaming names 'camelCase' more than once", (manifest with { KeyNaming = ["camelCase", "PascalCase", "camelCase"] }).Problem());
        Assert.Equal("its keyNaming names 'PascalCase', which is none of 'camelCase', 'snake_case', 'kebab-case', 'exact'", (manifest with { KeyNaming = ["PascalCase"] }).Problem());
        Assert.Null((manifest with { KeyNaming = ["snake_case", "exact"] }).Problem());
        Assert.Equal(
            [(KeyNamingFault.Twice, "camelCase"), (KeyNamingFault.Twice, "PascalCase"), (KeyNamingFault.Unknown, "PascalCase")],
            CodebaseGraphShape.NamingProblems(["camelCase", "PascalCase", "camelCase", "PascalCase"]));
        Assert.Throws<ArgumentException>(() => CodebaseGraphShape.NamingOf(["exact", "exact"]));

        // When it was synced and the tool that synced it are not what the link result is made from.
        Assert.Equal(manifest.Digest, CodeGraphManifest.DigestOf(extractors, new Dictionary<string, CodeGraphFileEntry>(files)));
        Assert.Null((manifest with { Tool = "2.0.0", SyncedAt = DateTimeOffset.UtcNow }).Problem());
    }

    /// <summary>A stored extract is refused for another schema, no implementation, no blob, a path that is none, no line, no extract, a node with no digest, and an extract that is not sound.</summary>
    [Fact]
    public void AStoredExtract_IsRefusedForEachThingItGetsWrong()
    {
        var extract = new FileExtract([Node]).WithDigests("class A\ngo\nend");
        var stored = new CodeGraphStoredExtract(CodeGraphManifest.CurrentSchema, "toy", 1, Blob, "src/a.toy", 3, extract);

        Assert.Null(stored.Problem());
        Assert.Equal($"its schema is 0, and this build reads {SchemaAlone.Reads(CodeGraphManifest.ReadSchemas())}", (stored with { Schema = 0 }).Problem());
        Assert.Equal("it names no implementation", (stored with { Version = 0 }).Problem());
        Assert.Equal("it names no blob", (stored with { Blob = "x" }).Problem());
        Assert.NotNull((stored with { Path = "/abs" }).Problem());
        Assert.Equal("its file has no line", (stored with { Lines = 0 }).Problem());
        Assert.Equal("it holds no extract", (stored with { Extract = null! }).Problem());
        Assert.Equal("its node 'toy:A' has no digest", (stored with { Extract = new FileExtract([Node]) }).Problem());
        Assert.Contains("its lines 1-3 are not lines of the file's 2", (stored with { Lines = 2 }).Problem(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A manifest's digest is the hash of the text its implementations serialize to with the sum, modulo 2^256, of the hash
    /// of each file's entry serialized with its path - so it is of no order of the files, and moved by one file alone: of
    /// a few files, and of many, whose sum carries past each half of its bits and past its whole.
    /// </summary>
    [Fact]
    public void AManifestsDigest_IsTheHashOfItsImplementationsAndTheSumOfEachFilesEntrysHash()
    {
        var files = new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal)
        {
            ["src/b.toy"] = new(Blob, CodeFileStates.Parsed, 10) { Language = "toy", Extract = "aa/b.json" },
            ["src/a.toy"] = new(Blob, CodeFileStates.Parsed, 20) { Language = "toy", Extract = "aa/a.json" },
            ["link"] = new(null, CodeFileStates.Link, 0),
        };
        var many = Files(64);
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };

        Assert.Equal(Expected(files), CodeGraphManifest.DigestOf(extractors, files));
        Assert.Equal(Expected(many), CodeGraphManifest.DigestOf(extractors, many));
        Assert.Equal(CodeGraphManifest.DigestOf(extractors, files), CodeGraphManifest.DigestOf(extractors, files.Reverse().ToDictionary(file => file.Key, file => file.Value, StringComparer.Ordinal)));

        string Expected(IReadOnlyDictionary<string, CodeGraphFileEntry> entries)
        {
            var sum = entries.Aggregate(BigInteger.Zero, (total, file) => (total + new BigInteger(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { path = file.Key, entry = file.Value }, JsonStateFile.LineOptions)), isUnsigned: true, isBigEndian: true)) % (BigInteger.One << 256));
            var bytes = sum.ToByteArray(isUnsigned: true, isBigEndian: true);
            return FileContentHash.OfText(JsonSerializer.Serialize(new { extractors, files = Convert.ToHexStringLower([.. new byte[32 - bytes.Length], .. bytes]) }, JsonStateFile.LineOptions));
        }
    }

    /// <summary>
    /// Whether a view names an extract at a path is asked of the index of the views, as the sweep of a sync by paths asks it -
    /// each view's record held to the index by its head alone - in steps of the views and the paths asked, whatever the views
    /// hold: the index the process that wrote the views holds while its writings are the last on disk, its record's head and
    /// its journal's end read, and no file read whole for it, neither the index nor a view's record. Red on the files read
    /// whole where the index, or each view's record, is read whole for it - a read no step counts - and on its count too where
    /// the index is read and held again at each ask.
    /// </summary>
    [Fact]
    public void WhatTheViewsName_IsAskedInStepsOfThePathsAsked_WhateverTheViewsHold()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        var measured = new List<long>();

        foreach (var size in new[] { 10, 20, 30 })
        {
            using var temp = new TempDirectory();
            ReadsWhole? over = null;
            var (store, run) = Store(temp, files => over = new ReadsWhole(files));
            var looked = over!;
            var manifest = store.WriteGraphManifest(run, Manifest(extractors, Files(size)), null, null, NoFile, null, out _, out _);

            foreach (var agent in new[] { "a", "b" })
            {
                _ = store.WriteGraphView(run, Viewed(agent, manifest, Enumerable.Range(0, size)), _ => throw new InvalidOperationException("the base on disk is the view's"));
            }

            var readWhole = looked.Whole.ToList();
            var answers = new List<bool>();
            measured.Add(Work.Counted(() =>
            {
                var views = store.GraphViewsNamingListedHeld(run, out var unnamed)!;
                answers.AddRange([views.Names("src/f0.toy", ViewedExtract("src/f0.toy")), views.Names("src/f1.toy", "other"), views.Names("src/none.toy", ViewedExtract("src/none.toy")), unnamed.Count == 0]);
            }));

            Assert.Equal([true, false, false, true], answers);

            // The index and both views' records are on disk, each a file the ask could read whole: it reads none of them so.
            Assert.True(File.Exists(run.GraphViewsIndexFile));
            Assert.Equal(["a", "b"], store.GraphViews(run));
            Assert.Equal(readWhole, looked.Whole.ToList());
        }

        Assert.True(measured[0] > 0);
        Assert.Equal(measured[0], measured[1]);
        Assert.Equal(measured[0], measured[2]);
    }

    /// <summary>
    /// Views an earlier release wrote, which kept no index of them, are never taken as naming nothing: the first that asks
    /// makes the index whole of every view's record and keeps it; then each view written or taken out keeps what it names anew
    /// and no longer in it, which another process reads as the index; and where no index reads and a view's record does not
    /// either, nothing is said of what the views name. Red where no index is taken for views that name nothing, or a view's
    /// writing or taking out leaves the index as it was.
    /// </summary>
    [Fact]
    public void ViewsAnEarlierReleaseWrote_AreNamedByTheIndexMadeOfThem_AndEachViewWrittenSinceKeepsIt()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var (store, run) = Store(temp);
        var harness = new HarnessFactory();
        var manifest = store.WriteGraphManifest(run, Manifest(extractors, Files(4)), null, null, NoFile, null, out _, out _);
        harness.FileSystem.CreateDirectory(run.GraphViewsDirectory);
        JsonStateFile.Write(harness.FileSystem, run.GraphViewFile("old"), Viewed("old", manifest, [0, 1]), TestContext.Current.CancellationToken, JsonStateFile.LineOptions);

        Assert.True(store.GraphViewsNamingHeld(run)!.Names("src/f0.toy", ViewedExtract("src/f0.toy")));
        Assert.True(File.Exists(run.GraphViewsIndexFile));

        _ = store.WriteGraphView(run, Viewed("new", manifest, [2, 3]), _ => throw new InvalidOperationException("the base on disk is the view's"));
        Assert.True(File.Exists(run.GraphViewsIndexJournalFile));
        store.DeleteGraphView(run, "old");

        var other = new OrchestrationStore(harness.FileSystem, harness.Output).GraphViewsNamingHeld(run)!;

        Assert.Equal(
            [false, false, true, true],
            [.. new[] { "src/f0.toy", "src/f1.toy", "src/f2.toy", "src/f3.toy" }.Select(path => other.Names(path, ViewedExtract(path)))]);

        File.Delete(run.GraphViewsIndexFile);
        File.Delete(run.GraphViewsIndexJournalFile);
        File.WriteAllText(run.GraphViewFile("torn"), "{");

        var unread = Assert.Throws<HarnessException>(() => new OrchestrationStore(harness.FileSystem, Substitute.For<IHarnessOutput>()).GraphViewsNamingHeld(run));
        Assert.True(unread.Unreadable);
        Assert.StartsWith($"'{run.GraphViewFile("torn")}' is {OrchestrationStore.GraphViewKind}, and does not read as one: ", unread.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A view's record an earlier release's process wrote beside this build's index of the views - one of an agent the index
    /// holds nothing of, and one written again over a view the index took on - or one a writing the index never took on wrote,
    /// is told by its head, which names no writing the index took on: the sweep of a sync by paths reads it, takes what it
    /// names into the index and names its agent to be said - once: a record that names no writing is written again as it
    /// stands under one of its own, so no later sweep, of this process or another, reads or names it again; a view the index
    /// holds whose record is gone is taken out of it; and a whole sync's making of the index whole names a view written so
    /// since, written again and named alike, and the writing of each record that names one. Each is kept on disk, read alike
    /// by another process. Red where the sweep asks the index alone, the index loses a writing it took on, a record that names
    /// no writing is left so and named again at the next sweep, or a whole sync keeps the index as it stood.
    /// </summary>
    [Fact]
    public void AViewsRecordTheIndexDoesNotName_IsReadAndTakenIn_AndAViewGoneTakenOut()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var (store, run) = Store(temp);
        var harness = new HarnessFactory();
        var manifest = store.WriteGraphManifest(run, Manifest(extractors, Files(6)), null, null, NoFile, null, out _, out _);
        var none = (Func<CodeGraphManifest, CodeGraphView>)(_ => throw new InvalidOperationException("the base on disk is the view's"));

        foreach (var (agent, at) in new[] { ("a", 0), ("gone", 1), ("kept", 2) })
        {
            _ = store.WriteGraphView(run, Viewed(agent, manifest, [at]), none);
        }

        // An earlier release's process writes, keeping no index: a's view again, a view of its own, and takes gone's out; and
        // kept's record is written again by a writing the index never took on, as one stopped before it kept the index.
        JsonStateFile.Write(harness.FileSystem, run.GraphViewFile("a"), Viewed("a", manifest, [3]), TestContext.Current.CancellationToken, JsonStateFile.LineOptions);
        JsonStateFile.Write(harness.FileSystem, run.GraphViewFile("old"), Viewed("old", manifest, [4]), TestContext.Current.CancellationToken, JsonStateFile.LineOptions);
        JsonStateFile.Write(harness.FileSystem, run.GraphViewFile("kept"), Viewed("kept", manifest, [2]) with { Writing = JournalLines.MadeName() }, TestContext.Current.CancellationToken, JsonStateFile.LineOptions);
        File.Delete(run.GraphViewFile("gone"));
        string[] paths = ["src/f0.toy", "src/f1.toy", "src/f2.toy", "src/f3.toy", "src/f4.toy", "src/f5.toy"];
        OrchestrationStore Other() => new(harness.FileSystem, Substitute.For<IHarnessOutput>());

        var swept = store.GraphViewsNamingListedHeld(run, out var unnamed)!;

        Assert.Equal([("a", true, (string?)null), ("kept", false, null), ("old", true, null)], unnamed);
        Assert.Equal([false, false, true, true, true, false], [.. paths.Select(path => swept.Names(path, ViewedExtract(path)))]);
        Assert.Equal([false, false, true, true, true, false], [.. paths.Select(path => Other().GraphViewsNamingHeld(run)!.Names(path, ViewedExtract(path)))]);

        // Said once: each record an earlier release wrote now names a writing of its own, which the index took on, so no later
        // sweep, of another process alike, reads or names it again; what each names is as it was.
        Assert.Equal([true, true], [.. new[] { "a", "old" }.Select(agent => Other().ReadGraphView(run, agent)!.Writing is not null)]);
        Assert.Equal(["src/f3.toy", "src/f4.toy"], [.. new[] { "a", "old" }.Select(agent => Other().ReadGraphView(run, agent)!.Files.Keys.Single())]);
        _ = Other().GraphViewsNamingListedHeld(run, out var again);
        Assert.Empty(again);

        JsonStateFile.Write(harness.FileSystem, run.GraphViewFile("later"), Viewed("later", manifest, [5]), TestContext.Current.CancellationToken, JsonStateFile.LineOptions);
        Assert.False(store.GraphViewsNamingHeld(run)!.Names("src/f5.toy", ViewedExtract("src/f5.toy")));

        var made = store.MakeGraphViewsIndexWhole(run);

        var other = Other();
        Assert.Equal([("later", true, (string?)null)], made.Unnamed);
        Assert.Null(made.Unkept);
        Assert.NotNull(other.ReadGraphView(run, "later")!.Writing);
        Assert.True(other.GraphViewsNamingHeld(run)!.Names("src/f5.toy", ViewedExtract("src/f5.toy")));
        _ = other.GraphViewsNamingListedHeld(run, out var after);
        Assert.Empty(after);
        var whole = store.MakeGraphViewsIndexWhole(run);
        Assert.Empty(whole.Unnamed);
        Assert.Null(whole.Unkept);
    }

    /// <summary>
    /// A view's record written again is named by the index of the views before it is written - what it names anew held beside
    /// what the index named of the view - and what it names no longer leaves the index once it is: so a writing that fails,
    /// or stops, at the record leaves the index naming what either record names, more than the record on disk, never less,
    /// and the sweep of a sync by paths - the record's head naming the writing the index took on - keeps each extract it
    /// names; the next writing, which has the index take the record on disk on first, leaves the index naming what its own
    /// record names alone. Red where the record is written before the index names what it names anew, what it names no longer
    /// leaves the index before the record is written, or a record taken on leaves what a failed writing put in beside.
    /// </summary>
    [Fact]
    public void AViewsRecordWrittenAgain_IsNamedByTheIndexBeforeItIsWritten_AndWhatItNamesNoLongerLeavesOnceItIs()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        OrchestratorLayout? layout = null;
        var failing = false;
        var atTheRecord = new List<bool[]>();
        string[] paths = ["src/f0.toy", "src/f1.toy", "src/f2.toy", "src/f3.toy"];
        bool[] Named(OrchestrationStore reader) => [.. paths.Select(path => reader.GraphViewsNamingHeld(layout!)!.Names(path, ViewedExtract(path)))];
        OrchestrationStore Other() => new(harness.FileSystem, Substitute.For<IHarnessOutput>());
        var (store, run) = Store(temp, files => new IndexWritesWatched(files, path =>
        {
            if (layout is not null && string.Equals(path, layout.GraphViewFile("a"), StringComparison.Ordinal))
            {
                atTheRecord.Add(Named(Other()));

                if (failing)
                {
                    throw new IOException("the disk is full");
                }
            }
        }));
        layout = run;
        var manifest = store.WriteGraphManifest(run, Manifest(extractors, Files(4)), null, null, NoFile, null, out _, out _);
        var none = (Func<CodeGraphManifest, CodeGraphView>)(_ => throw new InvalidOperationException("the base on disk is the view's"));

        _ = store.WriteGraphView(run, Viewed("a", manifest, [0, 1]), none);
        _ = store.WriteGraphView(run, Viewed("a", manifest, [1, 2]), none);
        var written = Named(Other());
        failing = true;
        var failed = Record.Exception(() => store.WriteGraphView(run, Viewed("a", manifest, [3]), none));
        var afterFailed = Named(Other());
        var swept = Other().GraphViewsNamingListedHeld(run, out var unnamed)!;
        var sweptNames = paths.Select(path => swept.Names(path, ViewedExtract(path))).ToArray();
        failing = false;
        _ = store.WriteGraphView(run, Viewed("a", manifest, [1]), none);

        Assert.Equal(("the disk is full", true), (failed?.Message, failed is IOException));
        Assert.Equal([[true, true, false, false], [true, true, true, false], [false, true, true, true], [false, true, true, false]], atTheRecord);
        Assert.Equal([false, true, true, false], written);
        Assert.Equal([false, true, true, true], afterFailed);
        Assert.Empty(unnamed);
        Assert.Equal([false, true, true, true], sweptNames);

        // What the failed writing put in beside is out, and what the next one's record names no longer with it.
        Assert.Equal([false, true, false, false], Named(Other()));
    }

    /// <summary>
    /// A view's record written whose taking on the index could not write stands as written, and that is said: the index names
    /// what the view named before beside what it names now, so no sweep takes out an extract either names; and the sweep of a
    /// sync by paths - the record's head naming a writing the index did not take on - reads it, takes it in and names it as
    /// one a writing of this build's left, after which the index names what the record names alone. Red where the failure
    /// stops the writing, or goes unsaid, or the sweep takes the index for the record.
    /// </summary>
    [Fact]
    public void AViewsRecordTheIndexCouldNotTakeOn_StandsAsWrittenAndIsSaid_AndTheSweepTakesItIn()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var output = Substitute.For<IHarnessOutput>();
        var run = CodebaseGraphTree.RecordLess(new HarnessLayout(temp.Path, temp.Path), "run");
        var indexWrites = -1;
        var store = new OrchestrationStore(
            new IndexWritesWatched(harness.FileSystem, path =>
            {
                if (indexWrites >= 0
                    && (string.Equals(path, run.GraphViewsIndexFile, StringComparison.Ordinal) || string.Equals(path, run.GraphViewsIndexJournalFile, StringComparison.Ordinal))
                    && ++indexWrites == 2)
                {
                    throw new IOException("the disk is full");
                }
            }),
            output);
        string[] paths = ["src/f0.toy", "src/f1.toy", "src/f2.toy"];
        OrchestrationStore Other() => new(harness.FileSystem, Substitute.For<IHarnessOutput>());
        var manifest = store.WriteGraphManifest(run, Manifest(extractors, Files(3)), null, null, NoFile, null, out _, out _);
        var none = (Func<CodeGraphManifest, CodeGraphView>)(_ => throw new InvalidOperationException("the base on disk is the view's"));
        _ = store.WriteGraphView(run, Viewed("a", manifest, [0, 1]), none);
        indexWrites = 0;

        var written = store.WriteGraphView(run, Viewed("a", manifest, [1, 2]), none);

        output.Received(1).Warn("graph", OrchestrationStore.ViewNotTakenOn(run, "a", "the disk is full"));
        output.ReceivedWithAnyArgs(1).Warn(default!, default!);
        var record = Other().ReadGraphView(run, "a")!;
        Assert.Equal(written.Writing, record.Writing);
        Assert.Equal(["src/f1.toy", "src/f2.toy"], record.Files.Keys);
        Assert.Equal([true, true, true], [.. paths.Select(path => Other().GraphViewsNamingHeld(run)!.Names(path, ViewedExtract(path)))]);

        var swept = Other().GraphViewsNamingListedHeld(run, out var unnamed)!;

        Assert.Equal([("a", false, (string?)null)], unnamed);
        Assert.Equal([false, true, true], [.. paths.Select(path => swept.Names(path, ViewedExtract(path)))]);
        Assert.Equal([false, true, true], [.. paths.Select(path => Other().GraphViewsNamingHeld(run)!.Names(path, ViewedExtract(path)))]);
    }

    /// <summary>
    /// The sweep that takes in a view's record an earlier release wrote, where the index of the views can be neither written
    /// nor taken out, is answered what that record names, though the index on disk names nothing of it: it removes nothing the
    /// view names, and it is answered that the index did not take the record on, and why, for it to say once - the store says
    /// nothing of the record itself; and the next, the index writable again, takes the record in, written by then under a
    /// writing of its own; and a writing of this build's that stopped before the index took it on is answered alike, never
    /// raised. Red where the sweep is answered the index as it reads on disk, or the record as taken on.
    /// </summary>
    [Fact]
    public void AViewTakenInThatTheIndexCouldNotTakeOn_IsNamedToTheSweepThatTookItIn()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var output = Substitute.For<IHarnessOutput>();
        var run = CodebaseGraphTree.RecordLess(new HarnessLayout(temp.Path, temp.Path), "run");
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(harness.FileSystem);
        var store = new OrchestrationStore(files, output);
        var manifest = store.WriteGraphManifest(run, Manifest(extractors, Files(3)), null, null, NoFile, null, out _, out _);
        _ = store.WriteGraphView(run, Viewed("a", manifest, [0]), _ => throw new InvalidOperationException("the base on disk is the view's"));
        JsonStateFile.Write(harness.FileSystem, run.GraphViewFile("old"), Viewed("old", manifest, [1]), TestContext.Current.CancellationToken, JsonStateFile.LineOptions);
        string[] paths = ["src/f0.toy", "src/f1.toy", "src/f2.toy"];
        OrchestrationStore Other() => new(harness.FileSystem, Substitute.For<IHarnessOutput>());
        bool[] Named(CodeGraphViewsNaming naming) => [.. paths.Select(path => naming.Names(path, ViewedExtract(path)))];
        Action<string, object?[]?> held = (method, arguments) =>
        {
            if (method is nameof(IFileSystem.WriteAtomic) or nameof(IFileSystem.WriteAtomicIntoExisting) or nameof(IFileSystem.OpenForAppend) or nameof(IFileSystem.DeleteFile)
                && arguments?[0] is string path && (path == run.GraphViewsIndexFile || path == run.GraphViewsIndexJournalFile))
            {
                throw new IOException("the file is held");
            }
        };
        watch.Before = held;

        var swept = store.GraphViewsNamingListedHeld(run, out var unnamed);
        watch.Before = null;

        Assert.Equal([("old", true, "the file is held")], unnamed);
        Assert.Equal([true, true, false], Named(swept));
        output.Received(1).Warn("graph", OrchestrationStore.ViewsIndexUnkept(run, new GraphViewsIndexUnkept("the file is held", "the file is held", Unread: false)));
        output.ReceivedWithAnyArgs(1).Warn(default!, default!);

        // The index on disk names nothing of it, and neither does what this process holds of that index.
        Assert.Equal([true, false, false], Named(Other().GraphViewsNamingHeld(run)));
        Assert.Equal([true, false, false], Named(store.GraphViewsNamingHeld(run)));

        var next = store.GraphViewsNamingListedHeld(run, out var again);

        Assert.Equal([("old", false, (string?)null)], again);
        Assert.Equal([true, true, false], Named(next));
        Assert.Equal([true, true, false], Named(Other().GraphViewsNamingHeld(run)));

        // A writing of this build's that stopped before the index took it on, met while the index is held again: answered as
        // not taken on, alike, never raised.
        JsonStateFile.Write(harness.FileSystem, run.GraphViewFile("a"), Viewed("a", manifest, [2]) with { Writing = JournalLines.MadeName() }, TestContext.Current.CancellationToken, JsonStateFile.LineOptions);
        watch.Before = held;

        var last = store.GraphViewsNamingListedHeld(run, out var stopped);

        Assert.Equal([("a", false, "the file is held")], stopped);
        Assert.Equal([false, true, true], Named(last));
    }

    /// <summary>
    /// A view's record is told as taken in once it is, by the sweep of a sync by paths and by a whole sync's making of the
    /// index whole alike: where the record of the second of two views an earlier release wrote cannot be written again, the
    /// first is told, the second is not, and why is - raised by the sweep, answered by the whole sync. Red where a view is told
    /// before it is taken in, or the first goes untold for the second.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AViewIsToldAsTakenIn_OnceItIs_ThoughTheNextOnesRecordCouldNotBeWritten(bool whole)
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var run = CodebaseGraphTree.RecordLess(new HarnessLayout(temp.Path, temp.Path), "run");
        var store = new OrchestrationStore(
            new IndexWritesWatched(harness.FileSystem, path =>
            {
                if (string.Equals(path, run.GraphViewFile("second"), StringComparison.Ordinal))
                {
                    throw new IOException("the disk is full");
                }
            }),
            Substitute.For<IHarnessOutput>());
        var manifest = store.WriteGraphManifest(run, Manifest(extractors, Files(2)), null, null, NoFile, null, out _, out _);
        harness.FileSystem.CreateDirectory(run.GraphViewsDirectory);
        JsonStateFile.Write(harness.FileSystem, run.GraphViewFile("first"), Viewed("first", manifest, [0]), TestContext.Current.CancellationToken, JsonStateFile.LineOptions);
        JsonStateFile.Write(harness.FileSystem, run.GraphViewFile("second"), Viewed("second", manifest, [1]), TestContext.Current.CancellationToken, JsonStateFile.LineOptions);

        if (whole)
        {
            var made = store.MakeGraphViewsIndexWhole(run);

            Assert.Equal([("first", true, (string?)null)], made.Unnamed);
            Assert.Equal(new GraphViewsIndexUnkept("the disk is full", Left: null, Unread: false), made.Unkept);
            return;
        }

        IReadOnlyList<(string Agent, bool Earlier, string? Untaken)> unnamed = [];
        var raised = Assert.Throws<IOException>(() => store.GraphViewsNamingListedHeld(run, out unnamed));

        Assert.Equal("the disk is full", raised.Message);
        Assert.Equal([("first", true, (string?)null)], unnamed);
    }

    /// <summary>
    /// After two writings of a view's record that stopped - the first once its record was written, before the index of the
    /// views took it on, the second before its own was - the index names what the record on disk names, beside what the record
    /// before it and the one after it name: the second takes the record on disk on before it holds what its own names anew in
    /// the place of what the first did. Red where what is coming is replaced with the record on disk never taken on.
    /// </summary>
    [Fact]
    public void AfterTwoWritingsOfAViewThatStopped_TheIndexNamesWhatTheRecordOnDiskNames()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var run = CodebaseGraphTree.RecordLess(new HarnessLayout(temp.Path, temp.Path), "run");
        var indexWrites = -1;
        var atTheRecord = false;
        var files = new IndexWritesWatched(harness.FileSystem, path =>
        {
            var index = string.Equals(path, run.GraphViewsIndexFile, StringComparison.Ordinal) || string.Equals(path, run.GraphViewsIndexJournalFile, StringComparison.Ordinal);

            if ((index && indexWrites >= 0 && ++indexWrites == 2) || (atTheRecord && string.Equals(path, run.GraphViewFile("a"), StringComparison.Ordinal)))
            {
                throw new InvalidOperationException("the process stops here");
            }
        });
        var store = new OrchestrationStore(files, Substitute.For<IHarnessOutput>());
        var manifest = store.WriteGraphManifest(run, Manifest(extractors, Files(3)), null, null, NoFile, null, out _, out _);
        var none = (Func<CodeGraphManifest, CodeGraphView>)(_ => throw new InvalidOperationException("the base on disk is the view's"));
        string[] paths = ["src/f0.toy", "src/f1.toy", "src/f2.toy"];
        bool[] Named() => [.. paths.Select(path => new OrchestrationStore(harness.FileSystem, Substitute.For<IHarnessOutput>()).GraphViewsNamingHeld(run).Names(path, ViewedExtract(path)))];
        _ = store.WriteGraphView(run, Viewed("a", manifest, [0]), none);

        indexWrites = 0;
        var first = Assert.Throws<InvalidOperationException>(() => store.WriteGraphView(run, Viewed("a", manifest, [0, 1]), none));
        var afterFirst = Named();
        indexWrites = -1;
        atTheRecord = true;
        var second = Assert.Throws<InvalidOperationException>(() => new OrchestrationStore(files, Substitute.For<IHarnessOutput>()).WriteGraphView(run, Viewed("a", manifest, [0, 2]), none));

        Assert.Equal(("the process stops here", "the process stops here"), (first.Message, second.Message));
        Assert.Equal(["src/f0.toy", "src/f1.toy"], store.ReadGraphView(run, "a")!.Files.Keys);
        Assert.Equal([true, true, false], afterFirst);
        Assert.Equal([true, true, true], Named());
    }

    /// <summary>
    /// A view's record is written reading no other view's record where no index of the views stands - or one is there that does
    /// not read, which is told, once, and taken out - so one of another agent that cannot be read stops nothing; the index is
    /// left to the next that asks what the views name, which makes it of every view's record, this one's among them. Red where
    /// a view's writing makes the index of every view's record, or leaves one that does not read to be told at each.
    /// </summary>
    [Fact]
    public void AViewsRecordWrittenWhereNoIndexStands_ReadsNoOtherViewsRecord_AndTheNextThatAsksMakesTheIndex()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var output = Substitute.For<IHarnessOutput>();
        var run = CodebaseGraphTree.RecordLess(new HarnessLayout(temp.Path, temp.Path), "run");
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(harness.FileSystem);
        var store = new OrchestrationStore(files, output);
        var manifest = store.WriteGraphManifest(run, Manifest(extractors, Files(4)), null, null, NoFile, null, out _, out _);
        var none = (Func<CodeGraphManifest, CodeGraphView>)(_ => throw new InvalidOperationException("the base on disk is the view's"));
        _ = store.WriteGraphView(run, Viewed("a", manifest, [0]), none);
        _ = store.WriteGraphView(run, Viewed("b", manifest, [1]), none);
        File.WriteAllText(run.GraphViewsIndexFile, "[]");
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.OpenRead) && arguments?[0] as string == run.GraphViewFile("b"))
            {
                throw new IOException("the disk is unwell");
            }
        };

        _ = store.WriteGraphView(run, Viewed("a", manifest, [2]), none);

        output.Received(1).Warn("graph", Arg.Is<string>(said => said.StartsWith($"'{run.GraphViewsIndexFile}' is {OrchestrationStore.GraphViewsIndexKind}, and does not read as one: ", StringComparison.Ordinal)));
        Assert.Equal((false, false), (File.Exists(run.GraphViewsIndexFile), File.Exists(run.GraphViewsIndexJournalFile)));

        _ = store.WriteGraphView(run, Viewed("a", manifest, [3]), none);

        output.ReceivedWithAnyArgs(1).Warn(default!, default!);
        Assert.False(File.Exists(run.GraphViewsIndexFile));

        watch.Before = null;
        var naming = store.GraphViewsNamingHeld(run);

        Assert.Equal([false, true, false, true], [.. new[] { "src/f0.toy", "src/f1.toy", "src/f2.toy", "src/f3.toy" }.Select(path => naming.Names(path, ViewedExtract(path)))]);
        Assert.True(File.Exists(run.GraphViewsIndexFile));
    }

    /// <summary>
    /// An index of the views that could not be written as a view's record is about to be stops nothing: the index is taken
    /// out - or, where its record cannot be taken out either, stands as it was - and that is said once, with why, saying
    /// nothing of what was changed, and the record is written; and the sweep of a sync by paths finds what it names. An index
    /// whose record is gone is out though its journal, held by another program that lets it be neither taken out nor read, is
    /// not, and is said so once: the journal no record names is never opened. Red where the failure stops the writing, goes
    /// unsaid, or an index that could be taken out is left; or where one that is out is said to stand as it was, or the view's
    /// record is then said not taken on.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("record")]
    [InlineData("journal")]
    public void AnIndexOfTheViewsThatCouldNotBeWritten_StopsNoViewsWriting_AndIsTakenOutOrLeft_SaidWithWhy(string? kept)
    {
        var stays = kept == "record";
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var output = Substitute.For<IHarnessOutput>();
        var run = CodebaseGraphTree.RecordLess(new HarnessLayout(temp.Path, temp.Path), "run");
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(harness.FileSystem);
        var store = new OrchestrationStore(files, output);
        var manifest = store.WriteGraphManifest(run, Manifest(extractors, Files(3)), null, null, NoFile, null, out _, out _);
        var none = (Func<CodeGraphManifest, CodeGraphView>)(_ => throw new InvalidOperationException("the base on disk is the view's"));
        _ = store.WriteGraphView(run, Viewed("a", manifest, [0, 1]), none);
        Assert.True(File.Exists(run.GraphViewsIndexJournalFile));
        var (full, held) = (true, stays);
        watch.Before = (method, arguments) =>
        {
            if (arguments?[0] is not string path || (path != run.GraphViewsIndexFile && path != run.GraphViewsIndexJournalFile))
            {
                return;
            }

            // The first writing of the index, the first taking out of its record, and every one of its journal.
            if (full && method is nameof(IFileSystem.WriteAtomic) or nameof(IFileSystem.WriteAtomicIntoExisting) or nameof(IFileSystem.OpenForAppend))
            {
                full = false;
                throw new IOException("the disk is full");
            }

            if (held && method == nameof(IFileSystem.DeleteFile))
            {
                held = false;
                throw new IOException("the file is held");
            }

            // A journal held, from where the index could not be written on, by a program that shares no read: neither taken out nor read.
            if (kept == "journal" && !full && method is nameof(IFileSystem.DeleteFile) or nameof(IFileSystem.OpenRead) && path == run.GraphViewsIndexJournalFile)
            {
                throw new IOException("the file is held");
            }
        };

        var written = store.WriteGraphView(run, Viewed("a", manifest, [1, 2]), none);
        watch.Before = null;

        Assert.Equal((false, false), (full, held));
        Assert.Equal(written.Writing, store.ReadGraphView(run, "a")!.Writing);
        output.Received(1).Warn("graph", "the index of the views of the codebase graph of 'run' could not be kept: the disk is full. " + (stays
            ? "It stands as it was, for it could not be taken out either: the file is held. No extract a view names is lost for it: the next that asks what the views name holds each view's record to it."
            : "It was taken out, and no extract a view names is lost for it: the next that asks what the views name makes it again of every view's record."));
        output.ReceivedWithAnyArgs(1).Warn(default!, default!);

        // The index that stayed took the view's record on once it was written: whole, its journal cleared, for a line of it would
        // have the journal hold more than the index does.
        Assert.Equal((stays, kept == "journal"), (File.Exists(run.GraphViewsIndexFile), File.Exists(run.GraphViewsIndexJournalFile)));

        var swept = new OrchestrationStore(harness.FileSystem, Substitute.For<IHarnessOutput>()).GraphViewsNamingListedHeld(run, out _);

        Assert.Equal([false, true, true], [.. new[] { "src/f0.toy", "src/f1.toy", "src/f2.toy" }.Select(path => swept.Names(path, ViewedExtract(path)))]);
    }

    /// <summary>
    /// A record whose being there cannot be told fails its read as one this process could not read, its command changing
    /// nothing, and what goes on past it - a whole sync's making of the index of the views whole - says what failed alone,
    /// never that nothing was changed. Red where the failure names no cause of its own.
    /// </summary>
    [Fact]
    public void ARecordWhoseBeingThereCannotBeTold_SaysWhatFailedAlone_ToWhatGoesOnPastIt()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var run = CodebaseGraphTree.RecordLess(new HarnessLayout(temp.Path, temp.Path), "run");
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(harness.FileSystem);
        var store = new OrchestrationStore(files, Substitute.For<IHarnessOutput>());
        var manifest = store.WriteGraphManifest(run, Manifest(extractors, Files(1)), null, null, NoFile, null, out _, out _);
        _ = store.WriteGraphView(run, Viewed("a", manifest, [0]), _ => throw new InvalidOperationException("the base on disk is the view's"));
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.KindOf) && arguments?[0] as string == run.GraphViewFile("a"))
            {
                throw new IOException("the disk is unwell");
            }
        };
        var cause = $"'{run.GraphViewFile("a")}', {OrchestrationStore.GraphViewKind}, could not be read: the disk is unwell.";

        var refused = Assert.Throws<HarnessException>(() => store.ReadGraphView(run, "a"));
        var made = store.MakeGraphViewsIndexWhole(run);

        Assert.Equal((HarnessExit.FileFailed, $"{cause} Nothing was changed.", cause), (refused.ExitCode, refused.Message, refused.Cause));
        Assert.Equal(new GraphViewsIndexUnkept(cause, Left: null, Unread: false), made.Unkept);
    }

    /// <summary>
    /// A view taken out is gone though the index of the views could not be kept of it: the index is taken out, that is said
    /// with why, and nothing is raised. Red where the taking out fails for an index nothing but the sweep needs.
    /// </summary>
    [Fact]
    public void AViewTakenOut_IsGone_ThoughTheIndexOfTheViewsCouldNotBeKept_WhichIsSaid()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var output = Substitute.For<IHarnessOutput>();
        var run = CodebaseGraphTree.RecordLess(new HarnessLayout(temp.Path, temp.Path), "run");
        var failing = false;
        var store = new OrchestrationStore(
            new IndexWritesWatched(harness.FileSystem, path =>
            {
                if (failing && (string.Equals(path, run.GraphViewsIndexFile, StringComparison.Ordinal) || string.Equals(path, run.GraphViewsIndexJournalFile, StringComparison.Ordinal)))
                {
                    throw new IOException("the disk is full");
                }
            }),
            output);
        var manifest = store.WriteGraphManifest(run, Manifest(extractors, Files(2)), null, null, NoFile, null, out _, out _);
        var none = (Func<CodeGraphManifest, CodeGraphView>)(_ => throw new InvalidOperationException("the base on disk is the view's"));
        _ = store.WriteGraphView(run, Viewed("a", manifest, [0]), none);
        _ = store.WriteGraphView(run, Viewed("b", manifest, [1]), none);
        failing = true;

        store.DeleteGraphView(run, "a");

        Assert.Equal(["b"], store.GraphViews(run));
        Assert.False(File.Exists(run.GraphViewsIndexFile));
        output.Received(1).Warn("graph", OrchestrationStore.ViewsIndexUnkept(run, new GraphViewsIndexUnkept("the disk is full", Left: null, Unread: false)));
        output.ReceivedWithAnyArgs(1).Warn(default!, default!);
    }

    /// <summary>
    /// A line of the journal of the index of the views is of one kind - a view taken out, a record coming, or one taken on -
    /// and holds nothing of another's, and what it or the index holds of a record coming is held as what is taken on is: each
    /// path and each extract named. Red where a line of two kinds, or a name of white space coming, reads as one.
    /// </summary>
    [Fact]
    public void AnIndexOfTheViewsAndEachOfItsLines_HoldWhatTheirKindSays_OrSayWhatIsWrong()
    {
        var put = new Dictionary<string, string>(StringComparer.Ordinal) { ["src/a.toy"] = "extract" };
        var blank = new Dictionary<string, string>(StringComparer.Ordinal) { ["src/a.toy"] = " " };
        var empty = new Dictionary<string, string>(StringComparer.Ordinal);
        CodeGraphViewsIndexChange Line(string? writing, bool gone, bool coming, IReadOnlyDictionary<string, string> named, params string[] removed)
            => new("journal", "a", writing, gone, coming, named, removed, JournalLines.MadeName());
        CodeGraphViewsIndex Index(CodeGraphIndexedView view)
            => new(CodeGraphViewsIndex.CurrentSchema, new Dictionary<string, CodeGraphIndexedView>(StringComparer.Ordinal) { ["a"] = view });

        Assert.All(
            new[] { Line("w", false, false, put, "src/b.toy"), Line(null, false, false, put), Line(null, true, false, empty), Line(null, false, true, put) },
            line => Assert.Null(line.Problem()));
        Assert.All(
            new[] { Line("w", true, false, empty), Line(null, true, true, empty), Line(null, true, false, put), Line(null, true, false, empty, "src/b.toy") },
            line => Assert.Equal("it takes a view out and holds more", line.Problem()));
        Assert.All(
            new[] { Line("w", false, true, put), Line(null, false, true, put, "src/b.toy") },
            line => Assert.Equal("it is of a record coming and holds one taken on", line.Problem()));
        Assert.All(
            new[] { Line("w", false, false, blank), Line(null, false, true, blank), Line("w", false, false, put, " ") },
            line => Assert.Equal("it misses a list", line.Problem()));
        Assert.Null(Index(new CodeGraphIndexedView("w", put) { Coming = put }).Problem());
        Assert.Equal("it misses a list", Index(new CodeGraphIndexedView("w", put) { Coming = blank }).Problem());
        Assert.Equal("it misses a list", Index(new CodeGraphIndexedView("w", blank)).Problem());
        Assert.Equal("it misses a list", Index(null!).Problem());
    }

    /// <summary>
    /// An index of the views whose journal holds a line of two kinds is none, told once: the next that asks what the views
    /// name makes it again of every view's record, and no view is taken as gone for the line. Red where the line is taken on.
    /// </summary>
    [Fact]
    public void AnIndexOfTheViewsWithALineOfTwoKinds_IsMadeAgainOfEveryViewsRecord_AndTold()
    {
        var extractors = new[] { new CodeGraphExtractorVersion("toy", 1) };
        using var temp = new TempDirectory();
        var (store, run) = Store(temp);
        var harness = new HarnessFactory();
        var output = Substitute.For<IHarnessOutput>();
        var manifest = store.WriteGraphManifest(run, Manifest(extractors, Files(2)), null, null, NoFile, null, out _, out _);
        _ = store.WriteGraphView(run, Viewed("a", manifest, [0, 1]), _ => throw new InvalidOperationException("the base on disk is the view's"));
        var line = File.ReadAllText(run.GraphViewsIndexJournalFile);
        Assert.Contains("\"gone\":false", line, StringComparison.Ordinal);
        File.WriteAllText(run.GraphViewsIndexJournalFile, line.Replace("\"gone\":false", "\"gone\":true", StringComparison.Ordinal));

        var naming = new OrchestrationStore(harness.FileSystem, output).GraphViewsNamingHeld(run);

        Assert.Equal([true, true], [.. new[] { "src/f0.toy", "src/f1.toy" }.Select(path => naming.Names(path, ViewedExtract(path)))]);
        output.Received(1).Warn("graph", Arg.Is<string>(said => said.Contains("it takes a view out and holds more", StringComparison.Ordinal)));
    }

    /// <summary>
    /// What a writing of a mark that stopped left beside the marks - the temporary the file system writes one whole under - is
    /// no mark, of a resolver's record as of an extract: it names nothing to be made again, and goes with the next forgetting
    /// of the marks, whatever that keeps. Red where each file there is listed as a mark, or one left stays for good.
    /// </summary>
    [Fact]
    public void WhatAStoppedWritingOfAMarkLeft_IsNoMark_AndGoesWithTheNextForgetting()
    {
        using var temp = new TempDirectory();
        var (store, run) = Store(temp);
        var marks = temp.Combine("projects-unread");
        Directory.CreateDirectory(marks);
        File.WriteAllText(Path.Combine(marks, "one"), "App/App.csproj");
        File.WriteAllText(TemporaryBeside.For(Path.Combine(marks, "two")), "Lib/Lib.csproj");
        var extracts = Path.Combine(run.GraphExtractsUnreadDirectory, "ab");
        Directory.CreateDirectory(extracts);
        File.WriteAllText(Path.Combine(extracts, "one.json"), "src/a.toy");
        File.WriteAllText(TemporaryBeside.For(Path.Combine(extracts, "two.json")), "src/b.toy");

        Assert.Equal([("one", "App/App.csproj")], store.GraphResolvedUnread(marks).Select(mark => (mark.Key, mark.Value)));
        Assert.Equal([("ab/one.json", "src/a.toy")], store.GraphExtractsUnread(run).Select(mark => (mark.Key, mark.Value)));

        store.ForgetGraphResolvedUnread(marks, new HashSet<string>(StringComparer.Ordinal) { "one" }, name => name);
        store.ForgetGraphExtractsUnread(run, _ => true);

        Assert.Equal([Path.Combine(marks, "one")], Directory.EnumerateFiles(marks));
        Assert.Equal([Path.Combine(extracts, "one.json")], Directory.EnumerateFiles(extracts));

        store.ForgetGraphExtractsUnread(run, name => name != "ab/one.json");

        Assert.Empty(Directory.EnumerateFiles(extracts));
    }

    /// <summary>The real file system, handing the path of each file written whole or appended to <paramref name="before"/> before it is, which may throw.</summary>
    private sealed class IndexWritesWatched(IFileSystem inner, Action<string> before) : PassThroughFileSystem(inner)
    {
        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            before(path);
            base.WriteAtomic(path, write, cancellationToken);
        }

        public override void WriteAtomicIntoExisting(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            before(path);
            base.WriteAtomicIntoExisting(path, write, cancellationToken);
        }

        public override IAppendFile OpenForAppend(string path)
        {
            before(path);
            return base.OpenForAppend(path);
        }
    }

    /// <summary>
    /// A line of a record's journal is held, as it is appended, to what a read holds it to, whichever record it is - the C#
    /// resolver's index as the manifest and the link result: one of another journal than its record's, or one its own rule
    /// finds wrong (a project that misses a list), is refused and nothing is appended, so no line is written that the next
    /// read would not take on. Red where the store appends the line its caller gives unasked.
    /// </summary>
    [Fact]
    public void AJournalLineThatWouldNotReadBack_IsRefusedAsItIsAppended_WhicheverRecordItIsOf()
    {
        using var directory = new TempDirectory();
        var (store, _) = Store(directory);
        var record = directory.Combine("index.json");
        var journal = directory.Combine("index.journal.jsonl");
        var index = new CSharpTreeIndex(CSharpTreeIndex.CurrentSchema, 1, [], new Dictionary<string, string>(StringComparer.Ordinal), new Dictionary<string, string>(StringComparer.Ordinal));
        string? named = null;

        void Written(Func<string, CSharpTreeIndexChange?>? lineOf)
            => store.WriteGraphResolvedJournaled<CSharpTreeIndex, CSharpTreeIndexChange>(record, journal, CSharpTreeIndex.What, 10, lineOf, name => index with { Journal = named = name });

        CSharpTreeIndex Read()
            => store.ReadGraphResolvedJournaled<CSharpTreeIndex, CSharpTreeIndexChange>(record, journal, CSharpTreeIndex.What, out _)!;

        static CSharpTreeIndexChange Line(string of)
            => new(of, [], [], new Dictionary<string, string?>(StringComparer.Ordinal), new Dictionary<string, string>(StringComparer.Ordinal), JournalLines.MadeName());

        Written(null);
        Assert.False(File.Exists(journal));
        Written(Line);
        var appended = File.ReadAllText(journal);

        var other = Assert.Throws<InvalidOperationException>(() => Written(_ => Line("other")));
        Assert.Equal($"Refusing to write '{journal}', which would not read back: it is of the journal 'other', and the record's is '{named}'.", other.Message);
        Assert.Equal(named, Read().Journal);

        var missing = Assert.Throws<InvalidOperationException>(() => Written(name => Line(name) with { Put = [new CSharpIndexedProject("App/App.csproj", null!, [], [], false) { Units = null!, Bind = null! }] }));
        Assert.Equal($"Refusing to write '{journal}', which would not read back: it misses a list.", missing.Message);

        Assert.Equal(appended, File.ReadAllText(journal));
        Assert.Equal(named, Read().Journal);
    }

    /// <summary>
    /// A line of a resolver's record kept with a journal after it is asked only over the record this process left or read,
    /// still the last on disk: one asked over a record another process wrote since is a defect of its writer, refused with
    /// nothing written - never a whole writing over the other's in silence. Red where the store writes the record whole where
    /// it cannot append the line asked.
    /// </summary>
    [Fact]
    public void ALineOfAResolversRecord_AskedOverOneAnotherProcessWrote_IsRefused_NothingWritten()
    {
        using var directory = new TempDirectory();
        var (store, _) = Store(directory);
        var other = new OrchestrationStore(store.FileSystem, Substitute.For<IHarnessOutput>());
        var record = directory.Combine("index.json");
        var journal = directory.Combine("index.journal.jsonl");
        var index = new CSharpTreeIndex(CSharpTreeIndex.CurrentSchema, 1, [], new Dictionary<string, string>(StringComparer.Ordinal), new Dictionary<string, string>(StringComparer.Ordinal));

        void Written(OrchestrationStore by, Func<string, CSharpTreeIndexChange?>? lineOf)
            => by.WriteGraphResolvedJournaled<CSharpTreeIndex, CSharpTreeIndexChange>(record, journal, CSharpTreeIndex.What, 10, lineOf, name => index with { Journal = name });

        static CSharpTreeIndexChange Line(string of)
            => new(of, [], [], new Dictionary<string, string?>(StringComparer.Ordinal), new Dictionary<string, string>(StringComparer.Ordinal), JournalLines.MadeName());

        Written(store, null);
        Written(other, null);
        var others = File.ReadAllText(record);

        var refused = Assert.Throws<InvalidOperationException>(() => Written(store, Line));

        Assert.Equal($"Refusing to write '{record}' by a line of its journal: the record on disk is not the one this process left or read last, and a line is asked only over that one; nothing was written.", refused.Message);
        Assert.Equal(others, File.ReadAllText(record));
        Assert.False(File.Exists(journal));
    }

    /// <summary>
    /// Whether a resolver's record kept with a journal after it is still as a read went by it
    /// (<see cref="OrchestrationStore.GraphResolvedStill"/>) is told whatever the read found - none there, a writing, or one
    /// that does not read - each still so until another process writes the record, whole or by a line of its own journal, and
    /// no longer after. Red where a read that found none, or one that did not read, is taken as still whatever came since, or
    /// a writing as still once another process appended a line.
    /// </summary>
    [Fact]
    public void AResolversRecord_IsStillAsAReadWentByIt_UntilAnotherProcessWritesIt()
    {
        using var directory = new TempDirectory();
        var (store, _) = Store(directory);
        var other = new OrchestrationStore(store.FileSystem, Substitute.For<IHarnessOutput>());
        var record = directory.Combine("index.json");
        var journal = directory.Combine("index.journal.jsonl");
        var index = new CSharpTreeIndex(CSharpTreeIndex.CurrentSchema, 1, [], new Dictionary<string, string>(StringComparer.Ordinal), new Dictionary<string, string>(StringComparer.Ordinal));

        void Written(Func<string, CSharpTreeIndexChange?>? lineOf)
            => other.WriteGraphResolvedJournaled<CSharpTreeIndex, CSharpTreeIndexChange>(record, journal, CSharpTreeIndex.What, 10, lineOf, name => index with { Journal = name });

        OrchestrationStore.JournaledRead Read()
        {
            _ = store.ReadGraphResolvedJournaled<CSharpTreeIndex, CSharpTreeIndexChange>(record, journal, CSharpTreeIndex.What, out var read);
            return read;
        }

        bool Still(OrchestrationStore.JournaledRead read) => store.GraphResolvedStill(record, journal, CSharpTreeIndex.What, read);

        static CSharpTreeIndexChange Line(string of)
            => new(of, [], [], new Dictionary<string, string?>(StringComparer.Ordinal), new Dictionary<string, string>(StringComparer.Ordinal), JournalLines.MadeName());

        var none = Read();
        Assert.Equal(new OrchestrationStore.JournaledRead(null, null), none);
        Assert.True(Still(none));
        Written(null);
        Assert.False(Still(none));

        var read = Read();
        Assert.NotNull(read.Writing);
        Assert.True(Still(read));
        Written(Line);
        Assert.False(Still(read));

        File.WriteAllText(record, "not a record\n");
        var unread = Read();
        Assert.Null(unread.Writing);
        Assert.True(Still(unread));
        Written(null);
        Assert.False(Still(unread));
    }

    /// <summary>
    /// A read of a resolver's record that runs beside this process's own writing of it - a comparison's read of the C# index,
    /// which takes no gate, landing between two lines a bind of the same process appends - holds what it read only over what
    /// the process held as the read began, and answers the writing it read alone: it never steps back over the writing the
    /// process left while it ran, so the bind's next line is appended over the bind's own writing, never refused, and what
    /// the read went by is the writing it read, never the one left after it. Red where a read sets what the process holds
    /// whatever came since, or answers the writing the process holds once it is done.
    /// </summary>
    [Fact]
    public void AReadOfAResolversRecord_BesideThisProcesssOwnWritingOfIt_NeverStepsBackOverThatWriting()
    {
        using var directory = new TempDirectory();
        var record = directory.Combine("index.json");
        var journal = directory.Combine("index.journal.jsonl");
        JournalThenRecord? files = null;
        var (store, _) = Store(directory, inner => files = new JournalThenRecord(inner, journal, record));
        var index = new CSharpTreeIndex(CSharpTreeIndex.CurrentSchema, 1, [], new Dictionary<string, string>(StringComparer.Ordinal), new Dictionary<string, string>(StringComparer.Ordinal));

        OrchestrationStore.JournaledWriting Written(Func<string, CSharpTreeIndexChange?>? lineOf)
            => store.WriteGraphResolvedJournaled<CSharpTreeIndex, CSharpTreeIndexChange>(record, journal, CSharpTreeIndex.What, 10, lineOf, name => index with { Journal = name });

        static CSharpTreeIndexChange Line(string of)
            => new(of, [], [], new Dictionary<string, string?>(StringComparer.Ordinal), new Dictionary<string, string>(StringComparer.Ordinal), JournalLines.MadeName());

        _ = Written(null);
        var first = Written(Line);
        OrchestrationStore.JournaledWriting? between = null;

        // The bind's next line lands after the read took the journal's lines and before it took the record.
        files!.Between = () => between = Written(Line);
        _ = store.ReadGraphResolvedJournaled<CSharpTreeIndex, CSharpTreeIndexChange>(record, journal, CSharpTreeIndex.What, out var read);

        Assert.NotNull(between);
        Assert.NotEqual(first, between);
        Assert.Equal(new OrchestrationStore.JournaledRead(first, null), read);

        // The bind's line after it is appended over its own writing: the process still holds that writing, not the read's.
        var last = Written(Line);
        Assert.Equal(last, store.GraphResolvedStanding(record, journal, CSharpTreeIndex.What));
        Assert.False(store.GraphResolvedStill(record, journal, CSharpTreeIndex.What, read));
        Assert.Equal(3, File.ReadAllLines(journal).Length);
    }

    /// <summary>
    /// A read of a resolver's record that begins while this process holds nothing of it - its own writing under way, what it
    /// held taken out as that writing began - and that the writing's line lands in, after the read took the journal's lines
    /// and before it took the record, holds what it read only where the process still holds nothing: it never sets what it
    /// read over the line the process left while it ran, so the bind's next line is appended over the bind's own writing,
    /// never refused. Red where a read that began holding nothing sets what it read whatever came since.
    /// </summary>
    [Fact]
    public void AReadOfAResolversRecord_BegunWhileThisProcesssOwnWritingHoldsNothing_NeverSetsWhatItReadOverThatWriting()
    {
        using var directory = new TempDirectory();
        var record = directory.Combine("index.json");
        var journal = directory.Combine("index.journal.jsonl");
        JournalThenRecord? files = null;
        PausedAppend? appends = null;
        var (store, _) = Store(directory, inner => files = new JournalThenRecord(appends = new PausedAppend(inner, journal), journal, record));
        using var pausing = appends!;
        var index = new CSharpTreeIndex(CSharpTreeIndex.CurrentSchema, 1, [], new Dictionary<string, string>(StringComparer.Ordinal), new Dictionary<string, string>(StringComparer.Ordinal));

        OrchestrationStore.JournaledWriting Written(Func<string, CSharpTreeIndexChange?>? lineOf)
            => store.WriteGraphResolvedJournaled<CSharpTreeIndex, CSharpTreeIndexChange>(record, journal, CSharpTreeIndex.What, 10, lineOf, name => index with { Journal = name });

        static CSharpTreeIndexChange Line(string of)
            => new(of, [], [], new Dictionary<string, string?>(StringComparer.Ordinal), new Dictionary<string, string>(StringComparer.Ordinal), JournalLines.MadeName());

        _ = Written(null);
        var first = Written(Line);
        OrchestrationStore.JournaledWriting? between = null;

        // The bind's next line, paused once what the process held of the record is taken out and before the line is appended.
        // A writer that ends before it pauses lets the row go on, never waited on: what it threw is thrown at its join.
        pausing.Armed = true;
        var writer = TestThread.Start(() =>
        {
            try
            {
                between = Written(Line);
            }
            finally
            {
                pausing.Entered.Set();
            }
        });

        // The writer released and joined whatever the row meets - a read that fails before the line lands among it - so a
        // failure turns the row red, and no writer is left waiting.
        OrchestrationStore.JournaledRead read;

        try
        {
            pausing.Entered.Wait(TestContext.Current.CancellationToken);

            // The read begins holding nothing; the line lands after it took the journal's lines and before it took the record.
            files!.Between = () =>
            {
                pausing.Release.Set();
                writer.Join();
            };

            _ = store.ReadGraphResolvedJournaled<CSharpTreeIndex, CSharpTreeIndexChange>(record, journal, CSharpTreeIndex.What, out read);
        }
        finally
        {
            pausing.Release.Set();
            writer.Join();
        }

        Assert.NotNull(between);
        Assert.NotEqual(first, between);
        Assert.Equal(new OrchestrationStore.JournaledRead(first, null), read);

        // The bind's line after it is appended over its own writing: the process holds that writing, not the read's.
        var last = Written(Line);
        Assert.Equal(last, store.GraphResolvedStanding(record, journal, CSharpTreeIndex.What));
        Assert.Equal(3, File.ReadAllLines(journal).Length);
    }

    /// <summary>
    /// An extract's names are written against its nodes' parents' where that is shorter - an id and a qualified name as
    /// what they keep of the parent's and the rest, a name that would keep too little whole - and a scope's against its
    /// parent's where the two can never be written against each other, so scopes that are each other's parents - a Dart
    /// library and its part - are kept by name; never between the two halves of a surrogate pair, and read back as they
    /// were. One that keeps more than its base holds, or keeps some of a parent its node has none of, and nodes declared
    /// inside each other, are refused.
    /// </summary>
    [Fact]
    public void AnExtractsNames_AreWrittenAgainstTheirParents_AndOnesThatDoNotRead_AreRefused()
    {
        var extract = new FileExtract(
        [
            new ExtractNode("toy:Alpha", CodeNodeKinds.Type, "Alpha", "Alpha", 1, 3, "class Alpha"),
            new ExtractNode("toy:Alpha.beta", CodeNodeKinds.Member, "beta", "Alpha.beta", 2, 2, "Alpha.beta") { Parent = "toy:Alpha" },
        ])
        {
            Scopes =
            [
                new ExtractScope("Alpha", Open: true),
                new ExtractScope("Alpha.Inner", Open: true) { Parent = "Alpha" },
                new ExtractScope("lib/shapes.dart", Open: true) { Parent = "shapes" },
                new ExtractScope("shapes", Open: true) { Parent = "lib/shapes.dart" },
            ],
        };
        var text = Json(extract);

        Assert.Contains("\"id\":[9,\".beta\"]", text, StringComparison.Ordinal);
        Assert.Contains("\"qualified\":[5,\".beta\"]", text, StringComparison.Ordinal);
        Assert.Contains("\"signature\":\"Alpha.beta\"", text, StringComparison.Ordinal);
        Assert.Contains("{\"name\":[5,\".Inner\"],\"open\":true,\"parentAt\":0}", text, StringComparison.Ordinal);
        Assert.Contains("{\"name\":\"lib/shapes.dart\",\"open\":true,\"parentAt\":3}", text, StringComparison.Ordinal);
        Assert.Contains("{\"name\":\"shapes\",\"open\":true,\"parent\":\"lib/shapes.dart\"}", text, StringComparison.Ordinal);
        Assert.Equal(
            [("Alpha", null), ("Alpha.Inner", "Alpha"), ("lib/shapes.dart", "shapes"), ("shapes", "lib/shapes.dart")],
            JsonSerializer.Deserialize<FileExtract>(text, JsonStateFile.LineOptions)!.Scopes.Select(scope => (scope.Name.Whole(), scope.Parent?.Whole())));
        Assert.Equal(text, Json(JsonSerializer.Deserialize<FileExtract>(text, JsonStateFile.LineOptions)));

        static string Refused(string written) => Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<FileExtract>(written, JsonStateFile.LineOptions)).Message;

        Assert.Contains("a name keeps 99 characters of a name of 9", Refused(text.Replace("[9,\".beta\"]", "[99,\".beta\"]", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Contains("node 0's id keeps characters of a parent it has none of", Refused(text.Replace("\"id\":\"toy:Alpha\"", "\"id\":[3,\":Alpha\"]", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Contains(
            "node 0 is written, through what it is written against, against itself",
            Refused(text.Replace("\"signature\":\"class Alpha\"", "\"signature\":\"class Alpha\",\"parent\":1", StringComparison.Ordinal)),
            StringComparison.Ordinal);

        var kept = new string('p', 20);
        Assert.Equal(new StoredName("\U0001F600x", 20), StoredName.Against($"{kept}\U0001F600x", [("id", $"{kept}\U0001F601")]));
    }

    /// <summary>
    /// A file nested thousands deep - each node's id and qualified name its whole path - is kept in an extract and in lookups
    /// that grow with its depth and not with the square of it, each name written against its parent's and each id
    /// against its container's: twice as deep is about twice the bytes, a few hundred a level; and each reads back to the
    /// very ids, names and handles the reader and the link gave. Names written whole come to four times the bytes for twice
    /// the depth, and thousands a level.
    /// </summary>
    [Fact]
    public void ADeepFilesExtractAndLookups_GrowWithItsDepth_AndReadBackTheSameIds()
    {
        using var directory = new TempDirectory();
        var (store, layout) = Store(directory);
        var harness = new HarnessFactory();

        (long Extract, long Lookups) Kept(int depth)
        {
            var text = string.Concat(Enumerable.Repeat("{\"a\":", depth)) + "1" + new string('}', depth);
            var lines = CodeFileText.Lines(text);
            var extract = new JsonExtractor().Extract(new CodeFileInput("deep.json", text)).WithDigests(text);
            var file = layout.GraphExtractFile(CodeGraphIds.ExtractName(Blob, "deep.json", "json", 1));

            store.WriteGraphExtract(file, new CodeGraphStoredExtract(CodeGraphManifest.CurrentSchema, "json", 1, Blob, "deep.json", lines.Count, extract));
            var read = store.ReadGraphExtract(file, out _, out _)!.Extract;

            Assert.Equal(depth, read.Nodes.Count);
            Assert.Equal(
                extract.Nodes.Select(node => (node.Id, node.Qualified, node.Signature, node.Scope, node.Parent)),
                read.Nodes.Select(node => (node.Id, node.Qualified, node.Signature, node.Scope, node.Parent)));

            var linked = CodeGraphLinker.Link([new CodeGraphFile("deep.json", "json", extract)], TreeRoots.Any);
            var symbols = CodeGraphSymbolsFile.Of(linked, "graph");
            var entries = new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal) { ["deep.json"] = new(Blob, CodeFileStates.Parsed, 1) { Language = "json", Lines = lines.Count, Extract = "deep" } };
            var kept = new GraphLookupsWriter(GraphLookupsSource.Of(linked, entries, new Dictionary<string, CodeGraphFile>(StringComparer.Ordinal) { ["deep.json"] = new("deep.json", "json", extract) }, _ => false), beneath: null)
                .Write(harness.FileSystem, layout.GraphLookupsDirectory, counted => new("graph", CodeGraphLinker.Revision, null, null, counted.Nodes, 0, [], [], counted.Names, counted.NextNode, counted.NextFile), TestContext.Current.CancellationToken)!;
            var back = GraphLookupsAlike.Whole(kept);

            Assert.Equal(symbols.Nodes.Select(node => (node.Id, node.Handle)), back.Nodes.Select(node => (node.Id, node.Handle)));
            Assert.Equal(symbols.Edges, back.Edges);
            return (new FileInfo(file).Length, kept.Layers.Sum(layer => layer.Tables.Bytes));
        }

        var half = Kept(2_500);
        var whole = Kept(5_000);

        Assert.InRange((double)whole.Extract / half.Extract, 1.8, 2.3);
        Assert.InRange((double)whole.Lookups / half.Lookups, 1.8, 2.3);
        Assert.InRange(whole.Extract, 1, 5_000L * 600);
        Assert.InRange(whole.Lookups, 1, 5_000L * 600);
    }

    /// <summary>
    /// A document nested thousands deep that no file reads, read by its reader and linked again, keeps no link key of its
    /// nodes: a document's keys are reached only by a reference that says it names one and by the keys' join, never by a name
    /// alone, so no finding reads them, and what the link keeps of the keys it may read again is the same at any depth. Its
    /// link made again, the file given anew, is the whole link of it, in work linear in its depth.
    /// </summary>
    [Fact]
    public void ADeepDocumentNothingReads_KeepsNoKeyOfItsNodes_AndIsLinkedAgainInWorkLinearInItsDepth()
    {
        static CodeGraphFile Deep(int depth)
        {
            var text = string.Concat(Enumerable.Repeat("{\"a\":", depth)) + "1" + new string('}', depth);
            return new CodeGraphFile("deep.json", "json", new JsonExtractor().Extract(new CodeFileInput("deep.json", text)).WithDigests(text));
        }

        static long Kept(int depth)
        {
            var file = Deep(depth);
            var linked = CodeGraphLinker.Link([file], TreeRoots.Any);
            var relinked = CodeGraphLinker.Relink(linked, [file with { }], TreeRoots.Any);

            Assert.Equal(depth + 1, relinked.Symbols.Count);
            Assert.Equal([.. linked.Symbols.Select(symbol => symbol.Id)], [.. relinked.Symbols.Select(symbol => symbol.Id)]);
            Assert.Equal(linked.Edges, relinked.Edges);
            return relinked.Memory!.Keys.Characters;
        }

        Assert.Equal(Kept(2_500), Kept(5_000));

        LinearWork.Holds(
            depth =>
            {
                var file = Deep(depth);
                var linked = CodeGraphLinker.Link([file], TreeRoots.Any);
                return () => CodeGraphLinker.Relink(linked, [file with { }], TreeRoots.Any);
            },
            1_000,
            "a deep document linked again");
    }

    /// <summary>
    /// An extract's name holds its blob, the whole digest of its path, its implementation and version: a renamed file is
    /// read again, a raised version too. One read
    /// with settings a configuration gave holds their digest with its path's, of the same length.
    /// </summary>
    [Fact]
    public void AnExtractsName_HoldsItsBlobPathImplementationAndVersion()
    {
        var name = CodeGraphIds.ExtractName(Blob, "src/a.toy", "toy", 2);

        Assert.Equal($"aa/{Blob}-{FileContentHash.OfText("src/a.toy")}.toy-2.json.gz", name);
        Assert.NotEqual(name, CodeGraphIds.ExtractName(Blob, "src/b.toy", "toy", 2));
        Assert.NotEqual(name, CodeGraphIds.ExtractName(Blob, "src/a.toy", "toy", 3));

        var settled = CodeGraphIds.ExtractName(Blob, "src/a.toy", "toy", 2, "digest");
        Assert.Equal((name.Length, false), (settled.Length, settled == name));
        Assert.NotEqual(settled, CodeGraphIds.ExtractName(Blob, "src/a.toy", "toy", 2, "other"));
    }

    /// <summary>A store over a real directory - through <paramref name="over"/>, where given - and a run's layout in it.</summary>
    private static (OrchestrationStore Store, OrchestratorLayout Layout) Store(TempDirectory directory, Func<IFileSystem, IFileSystem>? over = null)
    {
        var harness = new HarnessFactory();
        return (new OrchestrationStore(over is null ? harness.FileSystem : over(harness.FileSystem), harness.Output), CodebaseGraphTree.RecordLess(new HarnessLayout(directory.Path, directory.Path), "run"));
    }

    /// <summary>
    /// A file system on which <paramref name="between"/> runs once, just before the <paramref name="look"/>th look at any of
    /// <paramref name="watched"/> - whether one is there, or an opening of its bytes - so what another process does between
    /// two looks of a read is scripted by their place alone.
    /// </summary>
    private sealed class AtLook(IFileSystem inner, int look, IReadOnlyList<string> watched, Action between) : PassThroughFileSystem(inner)
    {
        private int _looks;

        public override PathKind KindOf(string path)
        {
            Looked(path);
            return base.KindOf(path);
        }

        public override Stream OpenRead(string path)
        {
            Looked(path);
            return base.OpenRead(path);
        }

        private void Looked(string path)
        {
            if (watched.Contains(path, StringComparer.Ordinal) && ++_looks == look)
            {
                between();
            }
        }
    }

    /// <summary>
    /// A file system on which <see cref="Between"/>, once set, runs once: at the first opening of <paramref name="record"/>'s
    /// bytes after a look at <paramref name="journal"/> - whether it is there, or an opening of its bytes - the place, in a
    /// read of a record kept with a journal after it, between the journal's lines and the record they follow.
    /// </summary>
    private sealed class JournalThenRecord(IFileSystem inner, string journal, string record) : PassThroughFileSystem(inner)
    {
        private bool _journalLooked;

        /// <summary>What runs between the two; null once it ran, or where none is set.</summary>
        public Action? Between { get; set; }

        public override bool FileExists(string path)
        {
            Looked(path);
            return base.FileExists(path);
        }

        public override PathKind KindOf(string path)
        {
            Looked(path);
            return base.KindOf(path);
        }

        public override PathKind KindOf(string path, bool linkKind)
        {
            Looked(path);
            return base.KindOf(path, linkKind);
        }

        public override Stream OpenRead(string path)
        {
            if (Between is { } between && _journalLooked && string.Equals(path, record, StringComparison.Ordinal))
            {
                Between = null;
                between();
            }

            Looked(path);
            return base.OpenRead(path);
        }

        private void Looked(string path) => _journalLooked |= Between is not null && string.Equals(path, journal, StringComparison.Ordinal);
    }

    /// <summary>A file system whose next opening of <paramref name="log"/> for appending, once armed, waits until it is released, telling it entered first.</summary>
    private sealed class PausedAppend(IFileSystem inner, string log) : PassThroughFileSystem(inner), IDisposable
    {
        /// <summary>Whether the next opening of the log waits.</summary>
        public bool Armed { get; set; }

        /// <summary>Set as the opening waits.</summary>
        public ManualResetEventSlim Entered { get; } = new();

        /// <summary>Lets the opening go on.</summary>
        public ManualResetEventSlim Release { get; } = new();

        public override IAppendFile OpenForAppend(string path)
        {
            if (Armed && string.Equals(path, log, StringComparison.Ordinal))
            {
                Armed = false;
                Entered.Set();
                Release.Wait(TestContext.Current.CancellationToken);
            }

            return base.OpenForAppend(path);
        }

        public void Dispose()
        {
            Entered.Dispose();
            Release.Dispose();
        }
    }

    /// <summary>
    /// What reading a record of the graph that does not read tells through <paramref name="output"/>, the store's: the one
    /// warning of the graph's, the record answered none - the graph makes it again.
    /// </summary>
    private static string Warned(IHarnessOutput output, Func<object?> read)
    {
        output.ClearReceivedCalls();
        Assert.Null(read());
        var arguments = Assert.Single(output.ReceivedCalls()).GetArguments();
        Assert.Equal("graph", arguments[0]);
        return Assert.IsType<string>(arguments[1]);
    }

    /// <summary>A record as the store writes it, on one line.</summary>
    private static string Json<T>(T record) => JsonSerializer.Serialize(record, JsonStateFile.LineOptions);

    /// <summary>The real file system, noting the most bytes any one read of a file asked for, and any one write of one gave.</summary>
    private sealed class Transfers(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>The most bytes one read asked for.</summary>
        public int LargestRead { get; private set; }

        /// <summary>The most bytes one write gave.</summary>
        public int LargestWrite { get; private set; }

        public override Stream OpenRead(string path) => new Noted(base.OpenRead(path), this);

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken) => base.WriteAtomic(path, stream => write(new Noted(stream, this)), cancellationToken);

        /// <summary>A stream that notes each read's and each write's size.</summary>
        private sealed class Noted(Stream inner, Transfers noted) : Stream
        {
            public override bool CanRead => inner.CanRead;

            public override bool CanSeek => false;

            public override bool CanWrite => inner.CanWrite;

            public override long Length => throw new NotSupportedException();

            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

            public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

            public override int Read(Span<byte> buffer)
            {
                noted.LargestRead = Math.Max(noted.LargestRead, buffer.Length);
                return inner.Read(buffer);
            }

            public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

            public override void Write(ReadOnlySpan<byte> buffer)
            {
                noted.LargestWrite = Math.Max(noted.LargestWrite, buffer.Length);
                inner.Write(buffer);
            }

            public override void Flush() => inner.Flush();

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    inner.Dispose();
                }

                base.Dispose(disposing);
            }
        }
    }

    /// <summary>
    /// A fact two builds of a file may each make - a mark - is one by its
    /// contents: two that hold alike lists, each its own, are equal and hash alike, and every member it holds is weighed, so
    /// two that differ in any one are two (<see cref="ListContents"/>).
    /// </summary>
    [Theory]
    [InlineData(typeof(ExtractDynamic))]
    public void AFactTwoBuildsMayEachMake_IsOneByItsContents_EveryMemberItHoldsWeighed(Type type)
    {
        var sample = Sample(type);
        var again = Sample(type);

        Assert.Equal(sample, again);
        Assert.Equal(sample.GetHashCode(), again.GetHashCode());

        foreach (var property in type.GetProperties().Where(property => property.SetMethod is { IsPublic: true }))
        {
            var other = Sample(type);
            property.SetValue(other, Value(property.PropertyType, first: false));
            Assert.False(sample.Equals(other), $"{type.Name}.{property.Name} is not weighed");
        }

        // A fact of the type, each member given its first value: each list a new one.
        static object Sample(Type type)
        {
            var made = type.GetConstructors().Single().Invoke([.. type.GetConstructors().Single().GetParameters().Select(parameter => Value(parameter.ParameterType, first: true))]);

            foreach (var property in type.GetProperties().Where(property => property.SetMethod is { IsPublic: true }))
            {
                property.SetValue(made, Value(property.PropertyType, first: true));
            }

            return made;
        }

        // A value of a member's type: its first, or another.
        static object Value(Type type, bool first)
            => type == typeof(string) ? (first ? "a" : "b")
                : type == typeof(int) || type == typeof(int?) ? (first ? 1 : 2)
                : type == typeof(bool) ? first
                : type == typeof(QualifiedName) ? QualifiedName.Of(first ? "csharp:A" : "csharp:B")
                : type == typeof(IReadOnlyList<string>) ? new List<string> { first ? "a" : "b" }
                : throw new InvalidOperationException($"no value of {type} is made here: name one for the member that holds it");
    }
}
