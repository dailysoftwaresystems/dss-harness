using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>
/// The records a bound graph keeps hold only what reads: a bound extract is refused for each thing it gets wrong of what a
/// compiler says - a target where no compiler read it, an empty or a stray list of edges, an edge that is wrong, a declaration
/// named by nothing, where a node was read at where no compiler read it or before its text - and is written by the store and
/// read back as it was, every member of it; an extract some of whose
/// references are left out names each kept one where it stands, and two readings of one text joined are one; a C# project's record is refused for each thing it misses, and a record that does not read is
/// never taken: its project is asked again.
/// </summary>
public sealed class CodebaseGraphBoundRecordsTests
{
    /// <summary>Why an id that begins as one of a declaration only generated code declares is refused where it is of no such shape (<see cref="CodeGraphGeneratedMember.Problem"/>).</summary>
    private const string Misnamed = "which names no declaration only generated code declares: such an id is 'generated:', the container that declares it, which holds no colon, ':' and the id its toolchain gives it there, neither empty";

    private static readonly ExtractNode Node = new("toy:A", CodeNodeKinds.Type, "A", "A", 1, 3, "class A") { BodyStart = 2, Summary = "An A.", MinArity = 0, MaxArity = 1 };

    private static readonly ExtractNode Member = Node with { Id = "toy:A.b", Kind = CodeNodeKinds.Member, Name = "b", Qualified = "A.b", Start = 2, End = 3, Signature = "b()", Parent = "toy:A", BodyStart = null, Summary = null, MinArity = null, MaxArity = null };

    /// <summary>
    /// A bound extract is refused for each thing it gets wrong of what a compiler says, with what: a reference's targets where
    /// the extract is no compiler's, a list of edges that is empty or held where no compiler read the file, an edge that runs
    /// from or to nothing, is of another kind, stands outside the file or is null, a target named by nothing, a constructor
    /// it runs named by nothing or told of a reference bound to nothing, one said to name only the type a declaration is of that names no type or that its
    /// compiler bound to none, and where a node was read at, said of an extract no compiler read or before its
    /// file's text begins.
    /// </summary>
    [Fact]
    public void ABoundExtract_IsRefusedForEachThingItGetsWrongOfWhatACompilerSays()
    {
        var sound = new FileExtract([Node, Member])
        {
            Bound = true,
            References = [new ExtractReference("toy:A.b", CodeEdgeKinds.Calls, "Go", 2) { Targets = ["toy:A"] }],
            Edges = [new ExtractEdge("toy:A", "toy:A.b", CodeEdgeKinds.Dispatches, 2)],
        };

        Assert.Null(sound.Problem("toy", 3));

        (FileExtract Extract, string Problem)[] wrong =
        [
            (sound with { Bound = false, Edges = null }, "a reference to 'Go' is bound by a compiler, and the extract is not read with one"),
            (sound with { References = [new ExtractReference("toy:A.b", CodeEdgeKinds.Calls, "Go", 2)] }, "a reference to 'Go' is bound by no compiler, and the extract is read with one"),
            (sound with { Edges = [] }, "it lists no edge the compiler says: where there is none, the list is absent"),
            (sound with { Bound = false, References = [new ExtractReference("toy:A.b", CodeEdgeKinds.Calls, "Go", 2)] }, "it holds edges a compiler says, and is not read with one"),
            (sound with { Edges = [new ExtractEdge("toy:A", " ", CodeEdgeKinds.Dispatches, 2)] }, "an edge the compiler says: it runs from or to nothing"),
            (sound with { Edges = [new ExtractEdge("generated:Toys", "toy:A.b", CodeEdgeKinds.Dispatches, 2)] }, $"an edge the compiler says: it runs from or to 'generated:Toys', {Misnamed}"),
            (sound with { Edges = [new ExtractEdge("toy:A", "generated::M:A.Go", CodeEdgeKinds.Dispatches, 2)] }, $"an edge the compiler says: it runs from or to 'generated::M:A.Go', {Misnamed}"),
            (sound with { Edges = [new ExtractEdge("toy:A", "toy:A.b", "reads", 2)] }, $"an edge the compiler says: its kind is 'reads', which is none of {string.Join(", ", ExtractEdge.Kinds)}"),
            (sound with { Edges = [new ExtractEdge("toy:A", "toy:A.b", CodeEdgeKinds.Dispatches, 4)] }, "an edge the compiler says: it is on line 4, outside the file's 3"),
            (sound with { Edges = [null!] }, "it holds an edge the compiler says that is null"),
            (sound with { References = [new ExtractReference("toy:A.b", CodeEdgeKinds.Calls, "Go", 2) { Targets = ["toy:A", " "] }] }, "a reference to 'Go': a declaration it is bound to is named by nothing"),
            (sound with { References = [new ExtractReference("toy:A.b", CodeEdgeKinds.Calls, "Go", 2) { Targets = ["toy:A", "generated:Toys:"] }] }, $"a reference to 'Go': it is bound to 'generated:Toys:', {Misnamed}"),
            (sound with { References = [new ExtractReference("toy:A.b", CodeEdgeKinds.Calls, "Go", 2) { Targets = ["toy:A"], Constructor = ["toy:A", " "] }] }, "a reference to 'Go': a constructor it runs is named by nothing"),
            (sound with { References = [new ExtractReference("toy:A.b", CodeEdgeKinds.Calls, "Go", 2) { Constructor = ["toy:A"] }] }, "a reference to 'Go': it runs a constructor its compiler binds, and is bound to nothing"),
            (sound with { Bound = false, Nodes = [Node with { At = 0 }, Member], References = [new ExtractReference("toy:A.b", CodeEdgeKinds.Calls, "Go", 2)], Edges = null }, "its node 'toy:A' says where a resolver read it, and the extract is not read with one"),
            (sound with { Nodes = [Node, Member with { At = -1 }] }, "its node 'toy:A.b': it begins at -1 of its file's text, before the text begins"),
            (sound with { References = [new ExtractReference("toy:A.b", CodeEdgeKinds.Calls, "Go", 2) { Targets = ["toy:A"], MakesNone = true }] }, "a reference to 'Go': it names only the type a declaration is of, and names no type"),
            (sound with { References = [new ExtractReference("toy:A.b", CodeEdgeKinds.References, "A", 2) { Targets = [], MakesNone = true }] }, "a reference to 'A': it names only the type a declaration is of, and its compiler bound it to none"),
            (sound with { References = [new ExtractReference("toy:A.b", CodeEdgeKinds.Instantiates, "A", 2) { Targets = ["toy:A"], Implied = true }] }, "a reference to 'A': it runs a constructor no word writes, and calls nothing"),
            (sound with { References = [new ExtractReference("toy:A.b", CodeEdgeKinds.Calls, "A", 2) { Targets = [], Implied = true }] }, "a reference to 'A': it runs a constructor no word writes, and its compiler bound it to none"),
            (sound with { References = [new ExtractReference("toy:A.b", CodeEdgeKinds.Uses, "A", 2) { Targets = ["toy:A"], Perhaps = ["toy:A.b"] }] }, "a reference to 'A': it only may be of what its compiler bound it to none of, or it says so of nothing"),
            (sound with { References = [new ExtractReference("toy:A.b", CodeEdgeKinds.Uses, "A", 2) { Targets = ["toy:A"], Perhaps = [] }] }, "a reference to 'A': it only may be of what its compiler bound it to none of, or it says so of nothing"),
        ];

        Assert.Null((sound with { References = [new ExtractReference("toy:A.b", CodeEdgeKinds.References, "A", 2) { Targets = ["toy:A"], MakesNone = true }] }).Problem("toy", 3));

        Assert.Null((sound with { Nodes = [Node with { At = 0 }, Member with { At = 12 }] }).Problem("toy", 3));

        Assert.All(wrong, pair => Assert.Equal(pair.Problem, pair.Extract.Problem("toy", 3)));
    }

    /// <summary>
    /// Every member of a bound extract is written by the store and read back as it was: where each declaration is read at, a
    /// reference's targets - one outside the repository, none - and the constructor it runs, the edges its compiler says, a mark
    /// of what finds declarations as it runs and the node it is in, an anonymous function, and a reference that names only the
    /// type a declaration is of. Written again, the extract read back is the very text it was read from.
    /// </summary>
    [Fact]
    public void EveryMemberOfABoundExtract_IsWrittenByTheStore_AndReadBackAsItWas()
    {
        var outside = CodeGraphOutside.Of("System.Runtime", "M:System.String.Join(System.String,System.String[])");
        var lambda = Member with { Id = "toy:A.<lambda1>", Name = "<lambda1>", Qualified = "A.<lambda1>", Start = 3, End = 3, Signature = "lambda x:", Parent = "toy:A.b", SubKind = CodeSubKinds.Delegate, Anonymous = true, At = 40 };
        var extract = new FileExtract([Node with { At = 4 }, Member with { At = 12, Initialized = true }, lambda])
        {
            Bound = true,
            Builds = [new ExtractBuild("Toy.proj one", ["ONE"]), new ExtractBuild("Toy.proj two", [])],
            References =
            [
                new ExtractReference("toy:A.b", CodeEdgeKinds.Calls, "Join", 2) { Targets = [outside], Constructor = [outside] },
                new ExtractReference("toy:A.b", CodeEdgeKinds.Calls, "Name", 3) { Targets = ["toy:A"], Constructor = ["toy:A"] },
                new ExtractReference("toy:A.b", CodeEdgeKinds.Calls, "Run", 3) { Targets = [], Constructor = [] },
                new ExtractReference("toy:A.b", CodeEdgeKinds.References, "A", 3) { Targets = ["toy:A"], MakesNone = true },
                new ExtractReference("toy:A.b", CodeEdgeKinds.Calls, "A", 3) { Targets = ["toy:A"], Implied = true },
                new ExtractReference("toy:A.b", CodeEdgeKinds.Uses, "Rows", 3) { Targets = ["toy:A", "toy:A.b"], Perhaps = ["toy:A.b"] },
            ],
            Edges = [new ExtractEdge("toy:A", "toy:A.b", CodeEdgeKinds.Dispatches, 2)],
            Dynamic = [new ExtractDynamic(2, "types listed", "reflection") { Node = "toy:A.b" }],
        };

        Assert.Null(extract.Problem("toy", 3));

        var text = Json(extract);
        var back = JsonSerializer.Deserialize<FileExtract>(text, JsonStateFile.LineOptions)!;

        Assert.Equal(text, Json(back));
        Assert.True(back.Bound);
        Assert.Equal([4, 12, 40], back.Nodes.Select(node => node.At ?? -1));
        Assert.Equal([false, false, true], back.Nodes.Select(node => node.Anonymous));
        Assert.Equal([false, true, false], back.Nodes.Select(node => node.Initialized));
        Assert.Equal(["Toy.proj one: ONE", "Toy.proj two: "], back.Builds!.Select(build => $"{build.Name}: {string.Join(' ', build.Symbols)}"));
        Assert.Equal([[outside], ["toy:A"], [], ["toy:A"], ["toy:A"], ["toy:A", "toy:A.b"]], back.References.Select(reference => reference.Targets!));
        Assert.Equal([[outside], ["toy:A"], []], back.References.Take(3).Select(reference => reference.Constructor!));
        Assert.Null(back.References[3].Constructor);
        Assert.Equal([false, false, false, true, false, false], back.References.Select(reference => reference.MakesNone));
        Assert.Equal([false, false, false, false, true, false], back.References.Select(reference => reference.Implied));
        Assert.Equal(["toy:A.b"], back.References[5].Perhaps!);
        Assert.All(back.References.Take(5), reference => Assert.Null(reference.Perhaps));
        Assert.Equal(["toy:A.b2"], back.Renamed(name => QualifiedName.Of($"{name.Whole()}2")).References[5].Perhaps!);
        Assert.Equal([new ExtractEdge("toy:A", "toy:A.b", CodeEdgeKinds.Dispatches, 2)], back.Edges!);
        var mark = Assert.Single(back.Dynamic);
        Assert.Equal("toy:A.b", mark.Node?.Whole());
    }

    /// <summary>
    /// What a project's own code reaches (<see cref="FileExtract.Built"/>) is written by the store and read back as it was, every
    /// member of it, written again the very text it was read from - a mark in one of its declarations with that one's id, an edge
    /// from one of any kind its code names a thing by; and an extract is refused for each thing it gets wrong.
    /// </summary>
    [Fact]
    public void WhatAProjectsOwnCodeReaches_IsWrittenAndReadBackAsItWas_AndRefusedForEachThingItGetsWrong()
    {
        var generated = CodeGraphGeneratedMember.Of("Toys", "M:Toys.IGreeter.Say");
        var kind = CodeGraphGeneratedMember.Of("Toys", "T:Toys.Outer.Greeter`1");
        var sound = new ExtractBuilt("toy", ["toy:A", "toy:B"], ["Made.g.cs"])
        {
            Dynamic = [new ExtractDynamic(1, "types listed", "reflection"), new ExtractDynamic(1, "none of its code is given", CodeGraphResolverMarks.Unplaced) { Node = generated }],
            Edges = [new ExtractEdge(generated, "toy:A", CodeEdgeKinds.Calls, 1), new ExtractEdge(generated, "toy:B", CodeEdgeKinds.Inherits, 1), new ExtractEdge("toy:A", generated, CodeEdgeKinds.Instantiates, 1)],
            Types = [new ExtractBuiltType(kind, ["Outer", "Greeter`1"], "Toys") { RunsNone = true }, new ExtractBuiltType(CodeGraphGeneratedMember.Of("Toys", "T:Top"), ["Top"], null) { Test = true }],
        };
        var extract = new FileExtract([]) { Built = sound };
        var text = Json(extract);
        var back = JsonSerializer.Deserialize<FileExtract>(text, JsonStateFile.LineOptions)!;

        Assert.Null(extract.Problem("toy", 3));
        Assert.Equal(text, Json(back));
        Assert.Equal(["toy:A", "toy:B"], back.Built!.Reaches);
        Assert.Equal(["Made.g.cs"], back.Built.Files);
        Assert.Equal("toy", back.Built.Language);
        Assert.Equal([null, generated], back.Built.Dynamic!.Select(mark => mark.Node?.Whole()));
        Assert.Equal(sound.Edges!, back.Built.Edges!);
        Assert.Equal(
            [(kind, "Outer Greeter`1", "Toys", true, false), (CodeGraphGeneratedMember.Of("Toys", "T:Top"), "Top", null, false, true)],
            back.Built.Types!.Select(type => (type.Id, string.Join(' ', type.Names), type.Scope, type.RunsNone, type.Test)));
        Assert.DoesNotContain("uilt", Json(new FileExtract([])), StringComparison.Ordinal);

        (ExtractBuilt Built, string Problem)[] wrong =
        [
            (sound with { Language = " " }, "its language is named by nothing"),
            (sound with { Reaches = [" "] }, "it reaches what is no node of the repository's"),
            (sound with { Reaches = [CodeGraphOutside.Of("System.Runtime", "T:System.String")] }, "it reaches what is no node of the repository's"),
            (sound with { Files = [""] }, "it is read of a file named by nothing"),
            (sound with { Dynamic = [] }, "it lists no mark, no edge or no type: where there is none, the list is absent"),
            (sound with { Edges = [] }, "it lists no mark, no edge or no type: where there is none, the list is absent"),
            (sound with { Types = [] }, "it lists no mark, no edge or no type: where there is none, the list is absent"),
            (sound with { Types = [new ExtractBuiltType("toy:A", ["A"], null)] }, "it holds the type 'toy:A', which is no declaration only generated code declares"),
            (sound with { Types = [new ExtractBuiltType("generated:Toys", ["A"], null)] }, $"it holds the type 'generated:Toys', {Misnamed}"),
            (sound with { Types = [new ExtractBuiltType(kind, [], null)] }, $"it holds the type {kind}, named or scoped by nothing"),
            (sound with { Types = [new ExtractBuiltType(kind, ["Outer", " "], null)] }, $"it holds the type {kind}, named or scoped by nothing"),
            (sound with { Types = [new ExtractBuiltType(kind, ["Outer"], "")] }, $"it holds the type {kind}, named or scoped by nothing"),
            (sound with { Edges = [new ExtractEdge("toy:B", "toy:A", CodeEdgeKinds.Calls, 1)] }, "it says an edge between declarations no declaration only generated code declares is an end of"),
            (sound with { Edges = [new ExtractEdge(generated, "generated:Toys:", CodeEdgeKinds.Calls, 1)] }, $"it runs from or to 'generated:Toys:', {Misnamed}"),
            (sound with { Reaches = ["toy:A", "generated:Toys"] }, $"it reaches 'generated:Toys', {Misnamed}"),
            (sound with { Edges = [new ExtractEdge(generated, "toy:A", CodeEdgeKinds.Contains, 1)] }, $"its kind is '{CodeEdgeKinds.Contains}', which is none of {string.Join(", ", ExtractEdge.Named)}"),
            (sound with { Edges = [new ExtractEdge("toy:A", generated, CodeEdgeKinds.Inherits, 1)] }, $"its kind is '{CodeEdgeKinds.Inherits}', which is none of {string.Join(", ", ExtractEdge.Added)}"),
            (sound with { Edges = [new ExtractEdge("toy:A", generated, CodeEdgeKinds.Calls, 2)] }, "it is on line 2, outside the file's 1"),
            (sound with { Dynamic = [new ExtractDynamic(1, "x", "reflection") { Node = "toy:A" }] }, "it marks line 1 in 'toy:A', which it holds no node of"),
            (sound with { Dynamic = [new ExtractDynamic(2, "x", "reflection")] }, "it marks line 2 dynamic, outside its 1 lines"),
        ];

        Assert.All(wrong, pair => Assert.Equal($"what its project's own code reaches: {pair.Problem}", (extract with { Built = pair.Built }).Problem("toy", 3)));

        // A mark of its code in none of its declarations stands in the project; one in one of them, in that one, met by what reaches it alone.
        var project = extract with { Nodes = [new ExtractNode("toy:proj", CodeNodeKinds.Project, "proj", "proj", 1, 1, "proj")] };
        Assert.Equal(["toy:proj", generated], project.Marks.Select(mark => mark.Node?.Whole()));

        // An edge it says is text a store writes, held whole as every other.
        var cut = CodeGraphGeneratedMember.Of("Toys", "M:Toys.Cut\uD83D");
        Assert.Equal(
            $"it holds text that is no whole UTF-16, a surrogate cut from its pair: '{cut}'",
            (extract with { Built = sound with { Edges = [new ExtractEdge(cut, "toy:A", CodeEdgeKinds.Calls, 1)] } }).Problem("toy", 3));
    }

    /// <summary>
    /// An extract some of whose references are left out (<see cref="FileExtract.Kept"/>) names each kept one where it now
    /// stands in every field that names a reference by its place - a chain's link, what a literal and a path bind what they
    /// read by. A field that names one left out is a defect said, never a place made up.
    /// </summary>
    [Fact]
    public void AnExtractSomeOfWhoseReferencesAreLeftOut_NamesEachKeptOneWhereItNowStands()
    {
        var extract = new FileExtract([Node, Member])
        {
            References =
            [
                new ExtractReference("toy:A.b", CodeEdgeKinds.References, "Box", 2),
                new ExtractReference("toy:A.b", CodeEdgeKinds.References, "Settings", 3),
                new ExtractReference("toy:A.b", CodeEdgeKinds.Calls, "Run", 3) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Type, "Io") },
                new ExtractReference("toy:A.b", CodeEdgeKinds.Uses, "Text", 3) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Value) { Link = 2 } },
            ],
            Literals = [new ExtractLiteral("a.json", [new ExtractLiteralPlace(3) { Node = "toy:A.b", Binds = new ExtractBinding(1) }])],
            Paths = [new ExtractPath("a.json", 3) { Node = "toy:A.b", Binds = new ExtractBinding(1) }],
        };

        Assert.Null(extract.Problem("toy", 3));

        var kept = extract.Kept(reference => reference.Name != "Box");

        Assert.Null(kept.Problem("toy", 3));
        Assert.Equal(["Settings", "Run", "Text"], kept.References.Select(reference => reference.Name));
        Assert.Equal(1, kept.References[2].Qualifier?.Link);
        Assert.Equal([0, 0], new[] { kept.Literals![0].Places[0].Binds!.Reference, kept.Paths![0].Binds!.Reference });
        Assert.Throws<System.Diagnostics.UnreachableException>(() => extract.Kept(reference => reference.Name != "Settings"));
    }

    /// <summary>
    /// Two readings of one text joined (<see cref="FileExtract.Joined"/>) are one extract that holds each reference of either
    /// once: one either binds is bound to what it binds; it runs each constructor either binds it to, and a node both hold is
    /// exported by each name either gives it - each the first reading's first. Red where a list of names is one reading's alone.
    /// </summary>
    [Fact]
    public void TwoReadingsOfOneTextJoined_HoldEachReferenceOfEitherOnce_BoundToWhatEitherBinds()
    {
        var reading = new FileExtract([Node, Member with { Exports = ["b"] }])
        {
            Bound = true,
            References =
            [
                new ExtractReference("toy:A.b", CodeEdgeKinds.Calls, "Run", 2) { Targets = [], Constructor = ["toy:A"] },
                new ExtractReference("toy:A.b", CodeEdgeKinds.Calls, "Box", 3) { Targets = ["toy:A"] },
            ],
        };
        var other = new FileExtract([Node, Member with { Exports = ["c"] }])
        {
            Bound = true,
            References =
            [
                new ExtractReference("toy:A.b", CodeEdgeKinds.Calls, "Go", 3) { Targets = ["toy:A"] },
                new ExtractReference("toy:A.b", CodeEdgeKinds.Calls, "Run", 2) { Targets = ["toy:A"], Constructor = ["toy:B"] },
            ],
        };

        Assert.Null(reading.Problem("toy", 3));
        Assert.Null(other.Problem("toy", 3));

        var joined = reading.Joined(other, [null, 0]);

        Assert.Null(joined.Problem("toy", 3));
        Assert.Equal(
            ["Run toy:A", "Box toy:A", "Go toy:A"],
            joined.References.Select(reference => $"{reference.Name} {string.Join(' ', reference.Targets!)}"));
        Assert.Equal(["toy:A", "toy:B"], joined.References[0].Constructor!);
        Assert.Equal(["b", "c"], joined.Nodes[1].Exports!);
    }

    /// <summary>
    /// A reference two readings of one text both make runs a constructor no word writes (<see cref="ExtractReference.Implied"/>) only
    /// where both say so: where one reading says it is a call of its own, it may give the constructor anything. Red where either
    /// reading's word is enough.
    /// </summary>
    [Fact]
    public void AReferenceTwoReadingsJoin_RunsAConstructorNoWordWrites_WhereBothSayIt()
    {
        static ExtractReference Ran(int line, bool implied) => new("toy:A.b", CodeEdgeKinds.Calls, "A", line) { Targets = ["toy:A"], Implied = implied };

        var reading = new FileExtract([Node, Member]) { Bound = true, References = [Ran(2, true), Ran(3, true), Ran(3, false)] };
        var other = new FileExtract([Node, Member]) { Bound = true, References = [Ran(2, true), Ran(3, false), Ran(3, true)] };

        var joined = reading.Joined(other, [0, 1, 2]);

        Assert.Null(joined.Problem("toy", 3));
        Assert.Equal([true, false, false], joined.References.Select(reference => reference.Implied));
    }

    /// <summary>
    /// A reference two readings of one text both make only may be of a target (<see cref="ExtractReference.Perhaps"/>) where
    /// neither says it is: one a reading is sure of is a link. Red where either reading's doubt, or the first's word, is enough.
    /// </summary>
    [Fact]
    public void AReferenceTwoReadingsJoin_OnlyMayBeOfATarget_WhereNeitherIsSureOfIt()
    {
        static ExtractReference Named(int line, IReadOnlyList<string> targets, IReadOnlyList<string>? perhaps) => new("toy:A.b", CodeEdgeKinds.Uses, "A", line) { Targets = targets, Perhaps = perhaps };

        var reading = new FileExtract([Node, Member]) { Bound = true, References = [Named(1, ["toy:A"], ["toy:A"]), Named(2, ["toy:A"], ["toy:A"]), Named(3, ["toy:A"], null), Named(3, ["toy:A"], ["toy:A"])] };
        var other = new FileExtract([Node, Member]) { Bound = true, References = [Named(1, ["toy:A"], ["toy:A"]), Named(2, ["toy:A"], null), Named(3, ["toy:A.b"], ["toy:A.b"]), Named(3, [], null)] };

        var joined = reading.Joined(other, [0, 1, 2, 3]);

        Assert.Null(joined.Problem("toy", 3));
        Assert.Equal(["toy:A", "", "toy:A.b", "toy:A"], joined.References.Select(reference => string.Join(' ', reference.Perhaps ?? [])));
        Assert.Equal(["", "toy:A", "toy:A", ""], joined.References.Select(reference => string.Join(' ', reference.SureTargets())));
    }

    /// <summary>
    /// A reference two readings of one text both make names a type only as the type a declaration is of
    /// (<see cref="ExtractReference.MakesNone"/>) only where both say so: where one reading binds it otherwise, it may make a value
    /// of the type there. Red where the first reading's word is kept alone, or where either reading's is enough.
    /// </summary>
    [Fact]
    public void AReferenceTwoReadingsJoin_NamesOnlyADeclarationsType_WhereBothSayIt()
    {
        static ExtractReference Named(int line, bool makesNone) => new("toy:A.b", CodeEdgeKinds.References, "A", line) { Targets = ["toy:A"], MakesNone = makesNone };

        var reading = new FileExtract([Node, Member]) { Bound = true, References = [Named(2, true), Named(3, true), Named(3, false)] };
        var other = new FileExtract([Node, Member]) { Bound = true, References = [Named(2, true), Named(3, false), Named(3, true)] };

        var joined = reading.Joined(other, [0, 1, 2]);

        Assert.Null(joined.Problem("toy", 3));
        Assert.Equal([true, false, false], joined.References.Select(reference => reference.MakesNone));
    }

    /// <summary>
    /// An extract bound to nothing (<see cref="FileExtract.UnboundBy"/>) says of no reference that it names only the type a
    /// declaration is of (<see cref="ExtractReference.MakesNone"/>), as none is bound to a type: it stays sound. Red where the
    /// word is kept on a reference bound to nothing, which is refused.
    /// </summary>
    [Fact]
    public void AnExtractBoundToNothing_SaysOfNoReferenceThatItNamesOnlyADeclarationsType()
    {
        var extract = new FileExtract([Node, Member]) { Bound = true, References = [new ExtractReference("toy:A.b", CodeEdgeKinds.References, "A", 2) { Targets = ["toy:A"], MakesNone = true }] };

        var unbound = extract.UnboundBy("its toolchain failed");

        Assert.Null(unbound.Problem("toy", 3));
        Assert.False(Assert.Single(unbound.References).MakesNone);
    }

    /// <summary>
    /// A C# project's record is refused for each thing it misses, with what: another schema, no project, no digest of what its
    /// build tool read, none of what its build reads outside the tree, no reading, a list it lacks - a build's generators or
    /// its analyzers not read among them, the metadata of its builds emitted or a part of one -, a reading that holds no build
    /// and says no why - which no ask of the build tool gives -, a build that lists no item types and says no why or says
    /// why and lists them, and a listing neither keyed nor saying why it is not kept; while a reading of a build and none of
    /// why, one of why and no build, a build's generators with both its lists and a build's metadata emitted whole, are
    /// sound. A listing that says why it is not kept holds no key, whatever it is given.
    /// </summary>
    [Fact]
    public void ACSharpProjectsRecord_IsRefusedForEachThingItMisses()
    {
        var sound = new CSharpProjectRecord(CSharpProjectRecord.CurrentSchema, "App/App.csproj", "0123", "4567", CSharpProjectRead.Unread("App.csproj", "not read"), []);
        var keyed = new CSharpItemTypes([], [], null) { Key = "key" };

        Assert.Null(sound.Problem());
        Assert.Null((sound with { Read = new CSharpProjectRead("App.csproj", [new CSharpBuild("net10.0", ["/target:library"], []) { ItemTypes = keyed }], null) }).Problem());
        Assert.Null((sound with { Read = new CSharpProjectRead("App.csproj", [new CSharpBuild("net10.0", ["/target:library"], []) { ItemTypes = new CSharpItemTypes([], [], null) { Unkeyed = "why" } }], null) }).Problem());
        Assert.Equal([null, null, null], new[] { keyed with { Unkept = new(CSharpUnkeptKind.Path, "why") }, keyed with { Refused = "why" }, keyed with { Unkeyed = "why" } }.Select(types => types.Key));
        Assert.Equal(
            [null, null, null, null, null, null],
            new[]
            {
                keyed with { Unkept = new(CSharpUnkeptKind.Path, "why") } with { Unkept = null },
                keyed with { Refused = "why" } with { Refused = null },
                keyed with { Unkeyed = "why" } with { Unkeyed = null },
                new CSharpItemTypes([], [], null) { Unkept = new(CSharpUnkeptKind.Call, "why"), Key = "key" } with { Unkept = null },
                new CSharpItemTypes([], [], null) { Refused = "why", Key = "key" } with { Refused = null },
                new CSharpItemTypes([], [], null) { Unkeyed = "why", Key = "key" } with { Unkeyed = null },
            }.Select(types => types.Key));
        Assert.Equal("key", (keyed with { Unkept = null, Refused = null, Unkeyed = null }).Key);
        Assert.Equal([true, true, false, false], new[] { CSharpUnkeptKind.Run, CSharpUnkeptKind.Path, (CSharpUnkeptKind)7, (CSharpUnkeptKind)(-1) }.Select(JsonStateFile.Named));
        Assert.Null((sound with { Generators = [new CSharpBuildGenerators(["Shop.Made"], ["its analyzer 'Gone.dll' is no file"])] }).Problem());
        Assert.Null((sound with { Emitted = [new CSharpEmitted(0, "made", "metadata", "/graph/generated/app/0/metadata/App.dll")] }).Problem());

        (CSharpProjectRecord Record, string Problem)[] wrong =
        [
            (sound with { Schema = CSharpProjectRecord.CurrentSchema + 1 }, $"its schema is {CSharpProjectRecord.CurrentSchema + 1}, and this build reads {CSharpProjectRecord.CurrentSchema}"),
            (sound with { Project = " " }, "it names no project"),
            (sound with { Inputs = string.Empty }, "it names no digest of what its build tool read"),
            (sound with { Outside = " " }, "it names no digest of what its compilation reads outside the tree"),
            (sound with { Read = null! }, "it holds no reading of its build tool's"),
            (sound with { Watched = null! }, "it misses a list"),
            (sound with { Generators = null! }, "it misses a list"),
            (sound with { Generators = [null!] }, "it misses a list"),
            (sound with { Generators = [new CSharpBuildGenerators(null!, [])] }, "it misses a list"),
            (sound with { Generators = [new CSharpBuildGenerators([], null!)] }, "it misses a list"),
            (sound with { Generated = null! }, "it misses a list"),
            (sound with { Emitted = null! }, "it misses a list"),
            (sound with { Emitted = [null!] }, "it misses a list"),
            (sound with { Emitted = [new CSharpEmitted(0, null!, "metadata", "/graph/App.dll")] }, "it misses a list"),
            (sound with { Emitted = [new CSharpEmitted(0, "made", null!, "/graph/App.dll")] }, "it misses a list"),
            (sound with { Emitted = [new CSharpEmitted(0, "made", "metadata", null!)] }, "it misses a list"),
            (sound with { Read = new CSharpProjectRead("App.csproj", null!, null) }, "it misses a list"),
            (sound with { Read = new CSharpProjectRead("App.csproj", [new CSharpBuild("net10.0", ["/target:library"], []) { ItemFiles = null! }], null) }, "it misses a list"),
            (sound with { Read = new CSharpProjectRead("App.csproj", [new CSharpBuild("net10.0", ["/target:library"], []) { ItemTypes = new CSharpItemTypes(null!, [], null) }], null) }, "it misses a list"),
            (sound with { Read = new CSharpProjectRead("App.csproj", [new CSharpBuild("net10.0", ["/target:library"], []) { ItemTypes = new CSharpItemTypes([], null!, null) }], null) }, "it misses a list"),
            (sound with { Read = new CSharpProjectRead("App.csproj", [new CSharpBuild("net10.0", ["/target:library"], []) { ItemTypes = new CSharpItemTypes([], [], null) { Computed = null! } }], null) }, "it misses a list"),
            (sound with { Read = new CSharpProjectRead("App.csproj", [new CSharpBuild("net10.0", ["/target:library"], []) { ItemTypes = new CSharpItemTypes([], [], null) { Probed = null! } }], null) }, "it misses a list"),
            (sound with { Read = new CSharpProjectRead("App.csproj", [new CSharpBuild("net10.0", ["/target:library"], []) { ItemTypes = new CSharpItemTypes([], [], null) { Unset = null! } }], null) }, "it misses a list"),
            (sound with { Read = new CSharpProjectRead("App.csproj", [new CSharpBuild("net10.0", ["/target:library"], []) { Untold = null! }], null) }, "it misses a list"),
            (sound with { Read = new CSharpProjectRead("App.csproj", [], null) }, "its reading holds no build and says no why"),
            (sound with { Read = new CSharpProjectRead("App.csproj", [new CSharpBuild("net10.0", ["/target:library"], [])], null) }, "a build of its reading lists no item types and says no why"),
            (sound with { Read = new CSharpProjectRead("App.csproj", [CSharpBuild.Unread("net10.0", "why") with { ItemTypes = keyed }], null) }, "a build of its reading says why it is not read and lists item types"),
            (sound with { Read = new CSharpProjectRead("App.csproj", [new CSharpBuild("net10.0", ["/target:library"], []) { ItemTypes = new CSharpItemTypes([], [], null) }], null) }, "a listing of its reading is neither keyed nor says why it is not kept"),
            (sound with { Read = new CSharpProjectRead("App.csproj", [new CSharpBuild("net10.0", ["/target:library"], []) { ItemTypes = new CSharpItemTypes([], [], null) { Unkept = new((CSharpUnkeptKind)7, "why") } }], null) }, "a listing of its reading is never kept of a kind no name gives"),
            (sound with { Read = new CSharpProjectRead("App.csproj", [new CSharpBuild("net10.0", ["/target:library"], []) { ItemTypes = new CSharpItemTypes([], [], null) { Unkept = new(CSharpUnkeptKind.Path, " ") } }], null) }, "a listing of its reading is never kept and says no why"),
        ];

        Assert.All(wrong, pair => Assert.Equal(pair.Problem, pair.Record.Problem()));
    }

    /// <summary>
    /// A C# project's record that does not read - text that is no record, or a record that misses what it must hold - is
    /// never taken as the project's answer: the project is asked of its build tool again, and its files bound.
    /// </summary>
    [Theory]
    [InlineData("not a record\n")]
    [InlineData("{}\n")]
    public Task AProjectsRecordThatDoesNotRead_IsNeverTaken_ItsProjectIsAskedAgain(string corrupt) => AskedAgainAsync(_ => corrupt);

    /// <summary>
    /// A C# project's record whose reading holds no build and says no why - what no ask of the build tool gives, kept beside an
    /// unchanged digest of what it read - is never taken as the project's answer, never a project said to compile nothing:
    /// the project is asked of its build tool again, and its files bound.
    /// </summary>
    [Fact]
    public Task AProjectsRecordOfNoBuildAndNoWhy_IsNeverTaken_ItsProjectIsAskedAgain()
        => AskedAgainAsync(text =>
        {
            var record = JsonNode.Parse(text)!.AsObject();
            var read = Assert.Single(record, property => string.Equals(property.Key, "Read", StringComparison.OrdinalIgnoreCase)).Value!.AsObject();
            var builds = Assert.Single(read, property => string.Equals(property.Key, "Builds", StringComparison.OrdinalIgnoreCase)).Key;

            Assert.NotEmpty(read[builds]!.AsArray());
            Assert.DoesNotContain(read, property => string.Equals(property.Key, "Why", StringComparison.OrdinalIgnoreCase) && property.Value is not null);
            read[builds] = new JsonArray();
            return record.ToJsonString() + "\n";
        });

    /// <summary>
    /// A tree of one project bound, its project's record then made <paramref name="corrupt"/> of what it held, and bound again:
    /// asserts the project was asked of its build tool again - its properties, its item types (no record keeps them), where its
    /// build writes, which its evaluation says beside them, its compiler command line -, its generators run again and its file
    /// bound.
    /// </summary>
    private static async Task AskedAgainAsync(Func<string, string> corrupt)
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var entries = CSharpTrees.Write(temp, ("App/App.csproj", new MsbuildProject().Text), ("App/Shop.cs", "namespace Shop;\npublic static class Use { public static int Go() => Two(); private static int Two() => 2; }\n"));
        MsbuildDouble.Restored(temp.Combine("App", "App.csproj"));
        await CSharpTrees.BindAsync(build, temp, entries);
        var asked = build.Started.Count;

        var records = Directory.GetFiles(temp.Combine(".resolved", "projects"), "*.json");
        Assert.Single(records);
        File.WriteAllText(records[0], corrupt(File.ReadAllText(records[0])));
        var bound = await CSharpTrees.BindAsync(build, temp, entries);

        Assert.Equal(["msbuild", "msbuild", "msbuild", "msbuild", "exec"], build.Started.Skip(asked).Select(request => request.Arguments[0]));
        Assert.Equal(["csharp:/App/Shop.Use.Two()"], CSharpTrees.Targets(bound["App/Shop.cs"].Extract, "csharp:/App/Shop.Use.Go()", "Two"));
    }

    private static string Json<T>(T record) => JsonSerializer.Serialize(record, JsonStateFile.LineOptions);
}
