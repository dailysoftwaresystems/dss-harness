using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Walks;

namespace DssHarness.Tests;

/// <summary>
/// The one linker every language uses, over hand-made extracts: each step a reference is looked for in, how sure each makes
/// an edge, what is counted external or unresolved, the forms of import, closed scopes, and the edges derived after.
/// </summary>
public sealed class CodeGraphLinkerTests
{
    /// <summary>A qualifier that names a type finds the member there, exact - by its simple name or its qualified one.</summary>
    [Fact]
    public void ANamedQualifier_FindsTheMemberInThatType_Exact()
    {
        var linked = Link(
            File("a.t", [Type("app.A"), Member("app.A.Run", 0)], scopes: [Open("app")]),
            File("b.t", [Type("app.B"), Member("app.B.Go", 0)], [Call("app.B.Go", "Run", 0, Named("A")), Call("app.B.Go", "Run", 0, Named("app.A"))], [Open("app")]));

        EdgeAssert.Held(Edge("t:app.B.Go", "t:app.A.Run", CodeEdgeKinds.Calls, CodeConfidences.Exact), linked);
        Assert.Empty(linked.External);
    }

    /// <summary>
    /// A qualifier is where the code says and nowhere else: a member the qualifier's type does not hold is external,
    /// though the repository declares that name elsewhere.
    /// </summary>
    [Fact]
    public void AQualifier_LooksNowhereElse_AndAMemberItsTypeLacksIsExternal()
    {
        var linked = Link(
            File("a.t", [Type("app.A"), Type("app.C"), Member("app.C.Run", 0)], scopes: [Open("app")]),
            File("b.t", [Type("app.B"), Member("app.B.Go", 0)], [Call("app.B.Go", "Run", 0, Named("A"))], [Open("app")]));

        Assert.DoesNotContain(linked.Edges, edge => edge.Kind == CodeEdgeKinds.Calls);
        Assert.Equal(1, linked.External["t:app.B.Go"]);
    }

    /// <summary>
    /// <c>this</c> looks in the type and then its bases, nearest first; <c>base</c> skips the type itself; and a name the
    /// type does not declare is found in its bases unqualified too, exact - each base found before any member is looked for.
    /// </summary>
    [Fact]
    public void This_LooksInTheTypeThenItsBases_AndBase_SkipsTheTypeItself()
    {
        var linked = Link(
            File("a.t", [Type("app.A"), Member("app.A.Run", 0), Member("app.A.Only", 0)], scopes: [Open("app")]),
            File("b.t", [Type("app.B"), Member("app.B.Run", 0), Member("app.B.Go", 0) with { Parent = "t:app.B" }],
                [
                    Call("app.B.Go", "Run", 0, new ExtractQualifier(CodeQualifierKinds.This)),
                    Call("app.B.Go", "Run", 0, new ExtractQualifier(CodeQualifierKinds.Base)) with { Line = 2 },
                    Call("app.B.Go", "Only", 0, new ExtractQualifier(CodeQualifierKinds.This)) with { Line = 3 },
                    Call("app.B.Go", "Only", 0) with { Line = 4 },
                    Ref("app.B", CodeEdgeKinds.Inherits, "A"),
                ],
                [Open("app")]));

        EdgeAssert.Held(Edge("t:app.B", "t:app.A", CodeEdgeKinds.Inherits, CodeConfidences.Exact), linked);
        EdgeAssert.Held(new CodeEdge("t:app.B.Go", "t:app.B.Run", CodeEdgeKinds.Calls, 1, CodeConfidences.Exact), linked);
        EdgeAssert.Held(new CodeEdge("t:app.B.Go", "t:app.A.Run", CodeEdgeKinds.Calls, 2, CodeConfidences.Exact), linked);
        EdgeAssert.Held(new CodeEdge("t:app.B.Go", "t:app.A.Only", CodeEdgeKinds.Calls, 3, CodeConfidences.Exact), linked);
        EdgeAssert.Held(new CodeEdge("t:app.B.Go", "t:app.A.Only", CodeEdgeKinds.Calls, 4, CodeConfidences.Exact), linked);
    }

    /// <summary>
    /// Unqualified, a name is looked for in the scopes it is written in from the inside out - the type, its bases, the
    /// namespace - and found there exact, before any import or the repository.
    /// </summary>
    [Fact]
    public void AnUnqualifiedName_IsFoundInTheEnclosingScopes_FromTheInsideOut_Exact()
    {
        var linked = Link(
            File("a.t", [Type("app.Helper"), Type("app.A"), Member("app.A.Go", 0), Member("app.A.Near", 0)], [
                Call("app.A.Go", "Helper", 0),
                Call("app.A.Go", "Near", 0) with { Line = 2 },
            ], [Open("app")]),
            File("b.t", [Type("lib.Helper"), Type("lib.X"), Member("lib.X.Near", 0)], scopes: [Open("lib")]));

        EdgeAssert.Held(Edge("t:app.A.Go", "t:app.Helper", CodeEdgeKinds.Instantiates, CodeConfidences.Exact), linked);
        EdgeAssert.Held(new CodeEdge("t:app.A.Go", "t:app.A.Near", CodeEdgeKinds.Calls, 2, CodeConfidences.Exact), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge.To is "t:lib.Helper" or "t:lib.X.Near" && edge.Kind != CodeEdgeKinds.Contains);
    }

    /// <summary>
    /// Next, what the file imports, in order: the first import that holds the name decides, unique; an import's filters
    /// are applied, and an import reached by a prefix is not looked in unqualified.
    /// </summary>
    [Fact]
    public void Imports_AreLookedInInOrder_WithTheirFilters_AndAPrefixedImportOnlyThroughItsPrefix()
    {
        var linked = Link(
            File("one.t", [Type("one.Log"), Type("one.Hidden")], scopes: [Open("one")]),
            File("two.t", [Type("two.Log"), Type("two.Hidden"), Type("two.Shown")], scopes: [Open("two")]),
            File("three.t", [Type("three.Hidden"), Type("three.Shown")], scopes: [Open("three")]),
            File("use.t", [Member("Go", 0)],
                [
                    Ref("Go", CodeEdgeKinds.References, "Log"),
                    Ref("Go", CodeEdgeKinds.References, "Hidden") with { Line = 2 },
                    Ref("Go", CodeEdgeKinds.References, "Shown") with { Line = 3 },
                    Ref("Go", CodeEdgeKinds.References, "Shown") with { Line = 4, Qualifier = new ExtractQualifier(CodeQualifierKinds.Prefix, "p") },
                ],
                imports:
                [
                    Import(CodeImportForms.Scope, "one") with { Hide = ["Hidden"] },
                    Import(CodeImportForms.Scope, "three") with { Prefix = "p" },
                    Import(CodeImportForms.Scope, "two") with { Show = ["Log", "Hidden"] },
                ]));

        EdgeAssert.Held(new CodeEdge("t:Go", "t:one.Log", CodeEdgeKinds.References, 1, CodeConfidences.Unique), linked);
        EdgeAssert.Held(new CodeEdge("t:Go", "t:two.Hidden", CodeEdgeKinds.References, 2, CodeConfidences.Unique), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge.From == "t:Go" && edge.To is "t:two.Log" or "t:one.Hidden" or "t:three.Hidden");

        // Shown is let through by no import unprefixed: the repository's two are what it may name, a doubt at it and no link.
        EdgeAssert.Held(new CodeEdge("t:Go", "t:two.Shown", CodeEdgeKinds.References, 3, CodeConfidences.Doubted), linked);
        EdgeAssert.Held(new CodeEdge("t:Go", "t:three.Shown", CodeEdgeKinds.References, 3, CodeConfidences.Doubted), linked);
        EdgeAssert.Held(new CodeEdge("t:Go", "t:three.Shown", CodeEdgeKinds.References, 4, CodeConfidences.Exact), linked);
        EdgeAssert.NoneAt(new CodeEdge("t:Go", "t:two.Shown", CodeEdgeKinds.References, 4, CodeConfidences.Exact), linked);
    }

    /// <summary>
    /// A file imported by a relative path, an address or a path's ending makes its top-level declarations visible, and is
    /// an <c>imports</c> edge - exact by path or address, unique or candidates by an ending; a path that climbs out of the
    /// tree names nothing.
    /// </summary>
    [Fact]
    public void FilesImportedByPath_AddressOrEnding_AreVisible_AndImportedEdges()
    {
        var pubspec = File("pubspec.t", [new ExtractNode("t:pkg", CodeNodeKinds.Project, "pkg", "pkg", 1, 1, "pkg")]);
        var linked = Link(
            pubspec with { Extract = pubspec.Extract! with { AddressRoots = [new("package:pkg/", "lib")] } },
            File("lib/a.t", [Type("Near")]),
            File("lib/src/b.t", [Type("Far")]),
            File("x/util.h", [Type("UtilX")]),
            File("y/util.h", [Type("UtilY")]),
            File("z/only.h", [Type("Only")]),
            File("out.t", [Type("Out")]),
            File("lib/use.t", [Member("Go", 0)],
                [
                    Ref("Go", CodeEdgeKinds.References, "Near"),
                    Ref("Go", CodeEdgeKinds.References, "Far") with { Line = 2 },
                    Ref("Go", CodeEdgeKinds.References, "UtilX") with { Line = 3 },
                ],
                imports:
                [
                    Import(CodeImportForms.Relative, "./a.t"),
                    Import(CodeImportForms.Address, "package:pkg/src/b.t") with { Line = 2 },
                    Import(CodeImportForms.Ending, "util.h") with { Line = 3 },
                    Import(CodeImportForms.Ending, "only.h") with { Line = 4 },
                    Import(CodeImportForms.Relative, "../../out.t") with { Line = 5 },
                    Import(CodeImportForms.Address, "package:other/c.t") with { Line = 6 },
                ]));

        EdgeAssert.Held(new CodeEdge("file:lib/use.t", "file:lib/a.t", CodeEdgeKinds.Imports, 1, CodeConfidences.Exact), linked);
        EdgeAssert.Held(new CodeEdge("file:lib/use.t", "file:lib/src/b.t", CodeEdgeKinds.Imports, 2, CodeConfidences.Exact), linked);
        EdgeAssert.Held(new CodeEdge("file:lib/use.t", "file:x/util.h", CodeEdgeKinds.Imports, 3, CodeConfidences.Candidates), linked);
        EdgeAssert.Held(new CodeEdge("file:lib/use.t", "file:y/util.h", CodeEdgeKinds.Imports, 3, CodeConfidences.Candidates), linked);
        EdgeAssert.Held(new CodeEdge("file:lib/use.t", "file:z/only.h", CodeEdgeKinds.Imports, 4, CodeConfidences.Unique), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge.From == "file:lib/use.t" && edge.Line is 5 or 6);

        EdgeAssert.Held(new CodeEdge("t:Go", "t:Near", CodeEdgeKinds.References, 1, CodeConfidences.Unique), linked);
        EdgeAssert.Held(new CodeEdge("t:Go", "t:Far", CodeEdgeKinds.References, 2, CodeConfidences.Unique), linked);
        EdgeAssert.Held(new CodeEdge("t:Go", "t:UtilX", CodeEdgeKinds.References, 3, CodeConfidences.Unique), linked);
    }

    /// <summary>
    /// An import of a file that stands in for the one before it is taken only where that one names no file: beside the
    /// importing file first, then by the path's ending - its edge, and what a name is found through, the one taken alone.
    /// </summary>
    [Fact]
    public void AnImportStandingInForAnother_IsTakenOnlyWhereThatOneNamesNoFile()
    {
        var linked = Link(
            File("src/util.h", [Type("Near")]),
            File("lib/util.h", [Type("Far"), Type("Near") with { Id = "t:Near@lib" }]),
            File("src/a.c", [Member("Go", 0)],
                [Ref("Go", CodeEdgeKinds.References, "Near")],
                imports: [Import(CodeImportForms.Relative, "util.h"), Import(CodeImportForms.Ending, "util.h") with { Fallback = true }]),
            File("app/b.c", [Member("Stop", 0)],
                [Ref("Stop", CodeEdgeKinds.References, "Far")],
                imports: [Import(CodeImportForms.Relative, "util.h"), Import(CodeImportForms.Ending, "util.h") with { Fallback = true }]));

        // Beside the file: that one alone, and no edge to the other file of that name.
        EdgeAssert.Held(new CodeEdge("file:src/a.c", "file:src/util.h", CodeEdgeKinds.Imports, 1, CodeConfidences.Exact), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge.From == "file:src/a.c" && edge.To == "file:lib/util.h");
        EdgeAssert.Held(Edge("t:Go", "t:Near", CodeEdgeKinds.References, CodeConfidences.Unique), linked);

        // None beside it: every file the ending names.
        EdgeAssert.Held(new CodeEdge("file:app/b.c", "file:src/util.h", CodeEdgeKinds.Imports, 1, CodeConfidences.Candidates), linked);
        EdgeAssert.Held(new CodeEdge("file:app/b.c", "file:lib/util.h", CodeEdgeKinds.Imports, 1, CodeConfidences.Candidates), linked);
        EdgeAssert.Held(Edge("t:Stop", "t:Far", CodeEdgeKinds.References, CodeConfidences.Unique), linked);
    }

    /// <summary>
    /// An import looked for upwards is of the nearest file of its name, of the directory it begins at and each above: one
    /// nearer is none where it begins above that, and one it finds nowhere is of no file. One that begins a hundred
    /// thousand directories deep, where the tree has none, costs no walk of them.
    /// </summary>
    [Fact]
    public void AnImportLookedForUpwards_IsOfTheNearestFileOfItsName()
    {
        static ExtractImport Above(string target, string from, int line) => Import(CodeImportForms.Relative, target) with { From = from, Line = line };

        // Each directory walked down the tree, each file walked through an import and each name matched at a place is a step.
        static int Linked(int depth)
            => Link(
                File("base.t", []),
                File("set/only.t", []),
                File("a/base.t", []),
                File("a/b/base.t", []),
                File("a/b/deep.t", []),
                File("a/b/use.t", [], imports:
                [
                    Above("base.t", ".", 1), Above("base.t", "..", 2), Above("base.t", "../..", 3), Above("set/only.t", ".", 4), Above("none.t", ".", 5), Above("base.t", "../../..", 6),
                    .. Enumerable.Range(7, 20).Select(line => Above("deep.t", string.Concat(Enumerable.Repeat("x/", depth)), line)),
                ])).Edges.Count;

        LinearWork.Holds(depth => () => Linked(depth), 500, "an import looked for upwards from deep");

        var deep = string.Concat(Enumerable.Repeat("x/", 100_000));
        var linked = Link(
            File("base.t", []),
            File("set/only.t", []),
            File("a/base.t", []),
            File("a/b/base.t", []),
            File("a/b/deep.t", []),
            File("a/b/use.t", [], imports:
            [
                Above("base.t", ".", 1), Above("base.t", "..", 2), Above("base.t", "../..", 3), Above("set/only.t", ".", 4), Above("none.t", ".", 5), Above("base.t", "../../..", 6),
                .. Enumerable.Range(7, 20).Select(line => Above("deep.t", deep, line)),
            ]));

        Assert.Equal(
            [
                new CodeEdge("file:a/b/use.t", "file:a/b/base.t", CodeEdgeKinds.Imports, 1, CodeConfidences.Exact),
                new CodeEdge("file:a/b/use.t", "file:a/base.t", CodeEdgeKinds.Imports, 2, CodeConfidences.Exact),
                new CodeEdge("file:a/b/use.t", "file:base.t", CodeEdgeKinds.Imports, 3, CodeConfidences.Exact),
                new CodeEdge("file:a/b/use.t", "file:set/only.t", CodeEdgeKinds.Imports, 4, CodeConfidences.Exact),
            ],
            linked.Edges.Where(edge => edge.From == "file:a/b/use.t" && edge.Line < 7).OrderBy(edge => edge.Line));
        Assert.Equal(["file:a/b/deep.t"], linked.Edges.Where(edge => edge.From == "file:a/b/use.t" && edge.Line >= 7).Select(edge => edge.To).Distinct());
    }

    /// <summary>
    /// An import of every level is of each file of its name in its file's directory and in each above it, the tree's root
    /// first - a name of several parts too - and of none where no level holds one: one import, whose text is one name,
    /// however deep its file stands.
    /// </summary>
    [Fact]
    public void AnImportOfEveryLevel_IsOfEachFileOfItsNameAbove()
    {
        static ExtractImport Every(string target, int line) => Import(CodeImportForms.Relative, target) with { EveryLevel = true, Line = line };

        var linked = Link(
            File("base.t", []),
            File("a/base.t", []),
            File("a/b/c/base.t", []),
            File(".config/x.t", []),
            File("a/b/.config/x.t", []),
            File("a/b/use.t", [], imports: [Every("base.t", 1), Every(".config/x.t", 2), Every("none.t", 3)]));

        Assert.Equal(
            [
                new CodeEdge("file:a/b/use.t", "file:a/base.t", CodeEdgeKinds.Imports, 1, CodeConfidences.Exact),
                new CodeEdge("file:a/b/use.t", "file:base.t", CodeEdgeKinds.Imports, 1, CodeConfidences.Exact),
                new CodeEdge("file:a/b/use.t", "file:.config/x.t", CodeEdgeKinds.Imports, 2, CodeConfidences.Exact),
                new CodeEdge("file:a/b/use.t", "file:a/b/.config/x.t", CodeEdgeKinds.Imports, 2, CodeConfidences.Exact),
            ],
            linked.Edges.Where(edge => edge.From == "file:a/b/use.t").OrderBy(edge => edge.Line).ThenBy(edge => edge.To, StringComparer.Ordinal));
        Assert.Equal(
            "it is looked for at every level above the file, which only a path relative to the file is, of no nearest one, no place of a layout, and standing in for no other",
            (Import(CodeImportForms.Relative, "base.t") with { EveryLevel = true, From = "." }).Problem(1));
        Assert.Equal(
            "it is looked for at every level above the file, which only a path relative to the file is, of no nearest one, no place of a layout, and standing in for no other",
            (Import(CodeImportForms.Ending, "base.t") with { EveryLevel = true }).Problem(1));
    }

    /// <summary>
    /// A declaration with no body found beside the one with a body it declares - of its language, qualified name and
    /// parameters - is that one: a call that no scope or import binds may name the body alone, where it might have named
    /// both; one of another name is no such pair.
    /// </summary>
    [Fact]
    public void APrototypeFoundBesideItsBody_IsThatBody()
    {
        var linked = Link(
            File("a.c", [Member("Run", 0) with { Prototype = true }, Member("Run", 0) with { Id = "t:Run~2" }, Member("Two", 0) with { Prototype = true }]),
            File("b.c", [Member("Go", 0), Member("Two", 0) with { Id = "t:Two@b" }, Member("ns.Two", 0) with { Id = "t:ns.Two", Name = "Two" }], [Call("Go", "Run", 0), Call("Go", "Two", 0) with { Line = 2 }]));

        EdgeAssert.Held(Edge("t:Go", "t:Run~2", CodeEdgeKinds.Calls, CodeConfidences.Doubted), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge.Kind == CodeEdgeKinds.Calls && edge.To == "t:Run");

        // Two's prototype and body are one; ns.Two is another declaration of that name, so two candidates are left.
        EdgeAssert.Held(new CodeEdge("t:Go", "t:Two@b", CodeEdgeKinds.Calls, 2, CodeConfidences.Candidates), linked);
        EdgeAssert.Held(new CodeEdge("t:Go", "t:ns.Two", CodeEdgeKinds.Calls, 2, CodeConfidences.Candidates), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge.Kind == CodeEdgeKinds.Calls && edge.To == "t:Two");

        // A prototype that takes otherwise than a body of its name declares none, and is no part of it.
        var unlike = Link(
            File("a.c", [Member("Three", 1) with { MaxArity = 2, Prototype = true }, Member("Three", 1) with { Id = "t:Three~2" }]),
            File("b.c", [Member("Go", 0)], [Call("Go", "Three", 1)]));

        Assert.DoesNotContain(unlike.Edges, edge => edge.Kind == CodeEdgeKinds.Declares);
        Assert.Equal(2, unlike.Edges.Count(edge => edge.Kind == CodeEdgeKinds.Calls));
    }

    /// <summary>A prototype given a body - or a body made a prototype, or renamed - changes what a call beside it finds, so linking again finds that call again.</summary>
    [Theory]
    [InlineData(false, "Run")]
    [InlineData(true, "Other")]
    public void APrototypeMadeABody_IsFoundAgainByACallInAnotherFile(bool prototype, string qualified)
    {
        var go = File("b.c", [Member("Go", 0)], [Call("Go", "Run", 0)]);
        var before = File("a.c", [Member("Run", 0) with { Prototype = true }, Member("Run", 0) with { Id = "t:Run~2" }]);
        var after = File("a.c", [Member("Run", 0) with { Prototype = prototype, Qualified = qualified }, Member("Run", 0) with { Id = "t:Run~2" }]);

        Assert.Single(Link(before, go).Edges, edge => edge.Kind == CodeEdgeKinds.Calls);
        Assert.Equal(2, Again([before, go], [after, go]).Edges.Count(edge => edge.Kind == CodeEdgeKinds.Calls));
    }

    /// <summary>
    /// A member defined outside its type's body - held by no node of that type in its file - is in that type by the scope
    /// it is declared in: <c>this</c> and <c>base</c> look there, as they do for a member its type's body holds.
    /// </summary>
    [Fact]
    public void AMemberDefinedOutsideItsTypesBody_IsInThatTypeByItsScope()
    {
        var linked = Link(
            File("a.h", [Type("app.A"), Member("app.A.Run", 0), Type("app.B"), Member("app.B.Log", 0)], [Ref("app.B", CodeEdgeKinds.Inherits, "A")], [Open("app")]),
            File("b.cc", [Member("app.B.Go", 0)], [Call("app.B.Go", "Log", 0, new ExtractQualifier(CodeQualifierKinds.This)), Call("app.B.Go", "Run", 0, new ExtractQualifier(CodeQualifierKinds.Base)) with { Line = 2 }], [Open("app")]));

        EdgeAssert.Held(new CodeEdge("t:app.B.Go", "t:app.B.Log", CodeEdgeKinds.Calls, 1, CodeConfidences.Exact), linked);
        EdgeAssert.Held(new CodeEdge("t:app.B.Go", "t:app.A.Run", CodeEdgeKinds.Calls, 2, CodeConfidences.Exact), linked);
    }

    /// <summary>
    /// Last, the repository by name and arity, where nothing the code says binds the name: doubted - a doubt at the reference
    /// and no link - an edge to each, however many - a hundred among them, none dropped; none is counted external.
    /// </summary>
    [Fact]
    public void TheRepository_FindsByNameAndArity_DoubtedOrExternal()
    {
        var many = Enumerable.Range(1, 100).Select(at => File($"m{at}.t", [Member($"m{at}.Many", 0) with { Scope = $"m{at}" }], scopes: [Open($"m{at}")]));
        var linked = Link([
            File("one.t", [Member("one.Single", 1) with { Scope = "one" }, Member("one.Single2", 2) with { Scope = "one", Name = "Single" }], scopes: [Open("one")]),
            File("two.t", [Member("two.Pair", 0) with { Scope = "two" }], scopes: [Open("two")]),
            File("three.t", [Member("three.Pair", 0) with { Scope = "three" }], scopes: [Open("three")]),
            .. many,
            File("use.t", [Member("Go", 0)],
                [
                    Call("Go", "Single", 2),
                    Call("Go", "Pair", 0) with { Line = 2 },
                    Call("Go", "Many", 0) with { Line = 3 },
                    Call("Go", "Nothing", 0) with { Line = 4 },
                    Call("Go", "Single", 5) with { Line = 5 },
                ]),
        ]);

        EdgeAssert.Held(new CodeEdge("t:Go", "t:one.Single2", CodeEdgeKinds.Calls, 1, CodeConfidences.Doubted), linked);
        EdgeAssert.Held(new CodeEdge("t:Go", "t:two.Pair", CodeEdgeKinds.Calls, 2, CodeConfidences.Doubted), linked);
        EdgeAssert.Held(new CodeEdge("t:Go", "t:three.Pair", CodeEdgeKinds.Calls, 2, CodeConfidences.Doubted), linked);
        Assert.Equal(
            [.. Enumerable.Range(1, 100).Select(at => $"t:m{at}.Many").Order(StringComparer.Ordinal)],
            linked.Edges.Where(edge => edge is { Line: 3, Kind: CodeEdgeKinds.Calls, Confidence: CodeConfidences.Doubted }).Select(edge => edge.To).Order(StringComparer.Ordinal));
        Assert.Equal(2, linked.External["t:Go"]);
        Assert.Equal(5, linked.References);
    }

    /// <summary>A member that takes any number of arguments is called by any; one with a range by a count within it.</summary>
    [Fact]
    public void Arity_IsARange_AndOneWithNoLeastTakesAny()
    {
        var any = new ExtractNode("t:Any", CodeNodeKinds.Member, "Any", "Any", 1, 1, "Any");
        var ranged = Member("Ranged", 1) with { MaxArity = 3 };
        var open = Member("Open", 1) with { MaxArity = null };

        Assert.True(any.TakesArity(9));
        Assert.True(ranged.TakesArity(3) && ranged.TakesArity(1) && ranged.TakesArity(null));
        Assert.False(ranged.TakesArity(4) || ranged.TakesArity(0));
        Assert.True(open.TakesArity(40));
    }

    /// <summary>
    /// What a closed scope declares is its file's alone: found from that file, by the repository's step too, and external
    /// from any other.
    /// </summary>
    [Fact]
    public void AClosedScopesDeclarations_AreSeenFromItsFileAlone()
    {
        var linked = Link(
            File("a.t", [Member("Go", 0), Type("hidden"), Member("hidden.Secret", 0) with { Scope = "hidden" }], [Call("Go", "Secret", 0)], [new ExtractScope("hidden", Open: false)]),
            File("b.t", [Member("Other", 0)], [Call("Other", "Secret", 0)], [new ExtractScope("hidden", Open: false)]));

        EdgeAssert.Held(Edge("t:Go", "t:hidden.Secret", CodeEdgeKinds.Calls, CodeConfidences.Unique), linked);
        Assert.Equal(1, linked.External["t:Other"]);
    }

    /// <summary>
    /// A closed scope at a file's top - no scope holds it, and it is no type's or namespace's own, as a C file's for its
    /// <c>static</c> names - is one every declaration of the file is written in: what it declares is found exact from
    /// anywhere in the file, after the declaration's own scopes; a closed type's members are not, and another file finds
    /// none of it.
    /// </summary>
    [Fact]
    public void AFilesTopClosedScope_IsOneEveryDeclarationOfItIsWrittenIn()
    {
        var linked = Link(
            File(
                "a.t",
                [Member("Go", 0), Member("Helper", 0) with { Id = "t:a.t:Helper", Scope = "file:a.t" }, Type("Local"), Member("Local.Run", 0) with { Scope = "Local" }],
                [Call("Go", "Helper", 0), Call("Go", "Run", 0)],
                [new ExtractScope("file:a.t", Open: false), new ExtractScope("Local", Open: false)]),
            File("b.t", [Member("Other", 0)], [Call("Other", "Helper", 0)]));

        EdgeAssert.Held(Edge("t:Go", "t:a.t:Helper", CodeEdgeKinds.Calls, CodeConfidences.Exact), linked);
        EdgeAssert.Held(Edge("t:Go", "t:Local.Run", CodeEdgeKinds.Calls, CodeConfidences.Unique), linked);
        Assert.Equal(1, linked.External["t:Other"]);
    }

    /// <summary>
    /// An edge is asked of a link whole (<see cref="CodeGraphLinked.Holds"/>) - its ends, its kind, its line and how sure
    /// it is: of the edges the linker makes, a set in the one order of edges whose own look reads the place alone, and of
    /// edges a link is given otherwise alike. So a row that asks the link sees an edge's confidence change, where one that
    /// asks the set finds the place however sure the edge at it is.
    /// </summary>
    [Fact]
    public void AnEdge_IsAskedOfALinkWhole_AsSureAsItIs()
    {
        var made = CodeGraphLinker.Link(
            [
                File(
                    "a.t",
                    [Member("Go", 0), Member("Helper", 0) with { Id = "t:a.t:Helper", Scope = "file:a.t" }, Type("Local"), Member("Local.Run", 0) with { Scope = "Local" }],
                    [Call("Go", "Helper", 0), Call("Go", "Run", 0)],
                    [new ExtractScope("file:a.t", Open: false), new ExtractScope("Local", Open: false)]),
            ],
            TreeRoots.Any);
        var given = made with { Edges = [.. made.Edges] };
        var unique = Edge("t:Go", "t:Local.Run", CodeEdgeKinds.Calls, CodeConfidences.Unique);
        var exact = unique with { Confidence = CodeConfidences.Exact };

        // The set's own look finds the place of the exact edge the link does not hold: why rows ask the link and not the set.
        Assert.Contains(exact, made.Edges);
        Assert.True(made.Holds(unique));
        Assert.False(made.Holds(exact));
        Assert.True(given.Holds(unique));
        Assert.False(given.Holds(exact));
        EdgeAssert.Held(unique, made);
        EdgeAssert.NoneAt(unique with { Line = 2 }, made);
    }

    /// <summary>
    /// Edges are taken as held in the one order of edges only where they are its set (<see cref="KeptOutput.InOrder"/>), the
    /// one recognition every reader asks: a link's own edges are kept as they are, the very set; a list of them, or a set of
    /// another order, is no such set and is made into one once (<see cref="KeptOutput.Ordered"/>), an edge at each place.
    /// </summary>
    [Fact]
    public void EdgesInTheOneOrder_AreKeptAsTheyAre_AndAnyOtherIsMadeIntoItOnce()
    {
        var linked = CodeGraphLinker.Link([File("a.t", [Member("Go", 0), Member("Run", 0), Member("Stop", 0)], [Call("Go", "Run", 0), Call("Go", "Stop", 0)])], TreeRoots.Any);
        var backwards = System.Collections.Immutable.ImmutableSortedSet.CreateRange(Comparer<CodeEdge>.Create((one, other) => KeptOutput.EdgeOrder.Compare(other, one)), linked.Edges);

        Assert.Same(linked.Edges, KeptOutput.InOrder(linked.Edges));
        Assert.Same(linked.Edges, KeptOutput.Ordered(linked.Edges));
        Assert.Null(KeptOutput.InOrder(backwards));
        Assert.Null(KeptOutput.InOrder([.. linked.Edges]));
        Assert.Equal(linked.Edges.ToArray(), KeptOutput.Ordered(backwards).ToArray());
        Assert.Equal(linked.Edges.ToArray(), KeptOutput.Ordered([.. linked.Edges, linked.Edges[0]]).ToArray());
    }

    /// <summary>
    /// A chain written as links past an import's prefix - of a name or of a type, the prefix one name or several - is found a step a
    /// link however long: its first name past the prefix what the import makes visible by it, each next a member of what the one
    /// before came to, the call exact on the type the last names.
    /// </summary>
    [Fact]
    public void AChainOfLinksPastAnImportsPrefix_IsFoundAStepALink()
    {
        static IEnumerable<ExtractReference> Chain(string from, string prefix, string kind) =>
        [
            Ref(from, CodeEdgeKinds.Uses, "Outer") with { Qualifier = Prefix(prefix) },
            Ref(from, CodeEdgeKinds.Uses, "Inner") with { Qualifier = new ExtractQualifier(kind) { Link = 0 } },
            Ref(from, CodeEdgeKinds.Uses, "Deep") with { Qualifier = new ExtractQualifier(kind) { Link = 1 } },
            Call(from, "Run", 0, new ExtractQualifier(kind) { Link = 2 }),
        ];

        var linked = Link(
            File("lib/shapes.t", [Type("Outer"), Type("Outer.Inner"), Type("Outer.Inner.Deep"), Member("Outer.Inner.Deep.Run", 0)]),
            File("named.t", [Member("Named", 0)], [.. Chain("Named", "ns", CodeQualifierKinds.Named)], imports: [Import(CodeImportForms.Relative, "lib/shapes.t") with { Prefix = "ns" }]),
            File("typed.t", [Member("Typed", 0)], [.. Chain("Typed", "lib.shapes", CodeQualifierKinds.Type)], imports: [Import(CodeImportForms.Relative, "lib/shapes.t") with { Prefix = "lib.shapes" }]));

        Assert.Equal(
            [Edge("t:Named", "t:Outer.Inner.Deep.Run", CodeEdgeKinds.Calls, CodeConfidences.Exact), Edge("t:Typed", "t:Outer.Inner.Deep.Run", CodeEdgeKinds.Calls, CodeConfidences.Exact)],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Calls).OrderBy(edge => edge.From, StringComparer.Ordinal));
        Assert.Empty(linked.External);
    }

    /// <summary>
    /// What a member's body declares - a closed scope its file declares under the member's qualified name, as a Python function's
    /// body and a JavaScript wrapper's are - is seen from that body and the bodies inside it alone: found exact from the member's
    /// own code and from a member declared inside it, by its name and by a type's; and from nowhere else - not by a name the rest
    /// of its file writes alone nor by the name of a type it ends, and not from another file - nor by the repository's step from
    /// anywhere, the body's own code's call on a value whose type nothing says among it: each counted external, a name nothing
    /// that code sees declares.
    /// </summary>
    [Fact]
    public void AMembersBodysDeclarations_AreSeenFromThatBodyAlone()
    {
        var linked = Link(
            File(
                "a.t",
                [Member("Outer", 0), Member("Outer.Helper", 0), Type("Outer.Local"), Member("Outer.Local.Make", 0), Member("Outer.Helper.Inner", 0), Member("Sibling", 0)],
                [
                    Call("Outer", "Helper", 0),
                    Call("Outer", "Helper", 0, new ExtractQualifier(CodeQualifierKinds.Value)),
                    Call("Outer.Helper.Inner", "Helper", 0),
                    Ref("Outer.Helper.Inner", CodeEdgeKinds.References, "Local"),
                    Call("Outer.Helper.Inner", "Make", 0, new ExtractQualifier(CodeQualifierKinds.Type, "Local")),
                    Call("Sibling", "Helper", 0),
                    Call("Sibling", "Helper", 0, new ExtractQualifier(CodeQualifierKinds.Value)),
                    Ref("Sibling", CodeEdgeKinds.References, "Local"),
                    Call("Sibling", "Make", 0, new ExtractQualifier(CodeQualifierKinds.Type, "Local")),
                ],
                [new ExtractScope("Outer", Open: false), new ExtractScope("Outer.Helper", Open: false) { Parent = "Outer" }]),
            File("b.t", [Member("Far", 0)], [Call("Far", "Helper", 0)]));

        Assert.Equal(
            [
                Edge("t:Outer", "t:Outer.Helper", CodeEdgeKinds.Calls, CodeConfidences.Exact),
                Edge("t:Outer.Helper.Inner", "t:Outer.Helper", CodeEdgeKinds.Calls, CodeConfidences.Exact),
                Edge("t:Outer.Helper.Inner", "t:Outer.Local.Make", CodeEdgeKinds.Calls, CodeConfidences.Exact),
                Edge("t:Outer.Helper.Inner", "t:Outer.Local", CodeEdgeKinds.References, CodeConfidences.Exact),
            ],
            linked.Edges.Where(edge => edge.Kind is CodeEdgeKinds.Calls or CodeEdgeKinds.References).OrderBy(edge => edge.From, StringComparer.Ordinal).ThenBy(edge => edge.Kind, StringComparer.Ordinal).ThenBy(edge => edge.To, StringComparer.Ordinal));
        Assert.Equal([("t:Far", 1), ("t:Outer", 1), ("t:Sibling", 4)], linked.External.OrderBy(count => count.Key, StringComparer.Ordinal).Select(count => (count.Key, count.Value)));
    }

    /// <summary>
    /// A global import is made by every file of its language: a name it makes visible is found unique through it from a file
    /// that imports nothing, where the repository alone would give candidates; a file of a language that shares no names with
    /// it neither makes it nor finds what it makes visible by a name alone.
    /// </summary>
    [Fact]
    public void AGlobalImport_IsMadeByEveryFileOfItsLanguage()
    {
        var linked = Link(
            File("usings.t", [], imports: [Import(CodeImportForms.Scope, "lib") with { Global = true }]),
            File("lib.t", [new ExtractNode("t:lib", CodeNodeKinds.Namespace, "lib", "lib", 1, 1, "lib"), Type("lib.Tool")], scopes: [Open("lib")]),
            File("other.t", [Type("other.Tool")], scopes: [Open("other")]),
            File("use.t", [Member("Go", 0)], [Ref("Go", CodeEdgeKinds.References, "Tool")]),
            new CodeGraphFile("elsewhere.u", "u", Extract([new ExtractNode("u:Go", CodeNodeKinds.Member, "Go", "Go", 1, 1, "Go")]) with
            {
                References = [new ExtractReference("u:Go", CodeEdgeKinds.References, "Tool", 1)],
            }));

        EdgeAssert.Held(Edge("t:Go", "t:lib.Tool", CodeEdgeKinds.References, CodeConfidences.Unique), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge.From == "t:Go" && edge.To == "t:other.Tool");
        Assert.DoesNotContain(linked.Edges, edge => edge.From == "u:Go" && edge.Kind == CodeEdgeKinds.References);
        EdgeAssert.Held(Edge("file:usings.t", "t:lib", CodeEdgeKinds.Imports, CodeConfidences.Exact), linked);
    }

    /// <summary>
    /// A scope import's prefix - an alias - stands for what it imports wherever a type's or a scope's name is written:
    /// alone, and as a qualifier no type or scope has as its whole name; exact, from its own file and, made global, from
    /// every file of its language, and from no other.
    /// </summary>
    [Fact]
    public void AScopeImportsPrefix_StandsForWhatItImports_AloneOrAsAQualifier()
    {
        var linked = Link(
            File("lib.t", [Type("lib.Tool"), Member("lib.Tool.Run", 0)], scopes: [Open("lib")]),
            File("usings.t", [], imports: [Import(CodeImportForms.Scope, "lib.Tool") with { Prefix = "Gadget", Global = true }]),
            File("use.t", [Type("app.A"), Member("app.A.Go", 0)],
                [
                    Ref("app.A.Go", CodeEdgeKinds.References, "Kit"),
                    Call("app.A.Go", "Run", 0, Named("Kit")) with { Line = 2 },
                    Ref("app.A.Go", CodeEdgeKinds.References, "Gadget") with { Line = 3 },
                    Call("app.A.Go", "Run", 0, Named("Gadget")) with { Line = 4 },
                ],
                [Open("app")],
                [Import(CodeImportForms.Scope, "lib.Tool") with { Prefix = "Kit" }]),
            new CodeGraphFile("other.u", "u", Extract([new ExtractNode("u:Go", CodeNodeKinds.Member, "Go", "Go", 1, 1, "Go")]) with
            {
                References = [new ExtractReference("u:Go", CodeEdgeKinds.References, "Gadget", 1), new ExtractReference("u:Go", CodeEdgeKinds.References, "Kit", 2)],
            }));

        EdgeAssert.Held(new CodeEdge("t:app.A.Go", "t:lib.Tool", CodeEdgeKinds.References, 1, CodeConfidences.Exact), linked);
        EdgeAssert.Held(new CodeEdge("t:app.A.Go", "t:lib.Tool.Run", CodeEdgeKinds.Calls, 2, CodeConfidences.Exact), linked);
        EdgeAssert.Held(new CodeEdge("t:app.A.Go", "t:lib.Tool", CodeEdgeKinds.References, 3, CodeConfidences.Exact), linked);
        EdgeAssert.Held(new CodeEdge("t:app.A.Go", "t:lib.Tool.Run", CodeEdgeKinds.Calls, 4, CodeConfidences.Exact), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge.From == "u:Go");
        Assert.Equal(2, linked.External["u:Go"]);
    }

    /// <summary>
    /// A dotted name that begins with an alias is that alias's target and the rest, from its own file; a type or a scope
    /// of a written name is found before an alias of it, as a name written alone is in the scopes before the aliases.
    /// </summary>
    [Fact]
    public void ADottedNameBeginningWithAnAlias_IsItsTarget_AndAWholeNameOrAScopesTypeComesFirst()
    {
        var linked = Link(
            File("lib.t", [Type("lib.Tool"), Member("lib.Tool.Run", 0), Type("lib.Kit"), Member("lib.Kit.Run", 0)], scopes: [Open("lib")]),
            File("use.t", [Type("app.Kit"), Member("app.Kit.Run", 0), Type("app.A"), Member("app.A.Go", 0)],
                [
                    Call("app.A.Go", "Run", 0, Named("L.Tool")),
                    Call("app.A.Go", "Run", 0, Named("Kit")) with { Line = 2 },
                    Call("app.A.Go", "Run", 0, Named("lib.Kit")) with { Line = 3 },
                ],
                [Open("app")],
                [Import(CodeImportForms.Scope, "lib") with { Prefix = "L" }, Import(CodeImportForms.Scope, "lib.Kit") with { Prefix = "Kit" }]));

        EdgeAssert.Held(new CodeEdge("t:app.A.Go", "t:lib.Tool.Run", CodeEdgeKinds.Calls, 1, CodeConfidences.Exact), linked);
        EdgeAssert.Held(new CodeEdge("t:app.A.Go", "t:app.Kit.Run", CodeEdgeKinds.Calls, 2, CodeConfidences.Exact), linked);
        EdgeAssert.Held(new CodeEdge("t:app.A.Go", "t:lib.Kit.Run", CodeEdgeKinds.Calls, 3, CodeConfidences.Exact), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge is { From: "t:app.A.Go", To: "t:lib.Kit.Run", Line: 2 });
    }

    /// <summary>
    /// A value of a type the code does not say is found through the member it is - its type's member, exact - and else by
    /// its name alone in the repository, doubted - a doubt at the call and no link - never in the scopes the call is written
    /// in as though it were a call of theirs.
    /// </summary>
    [Fact]
    public void AValueOfNoSaidType_IsFoundThroughTheMemberItIs_ElseByItsNameAlone()
    {
        var linked = Link(
            File("a.t",
                [Type("app.A"), Member("app.A.Save", 0), Value("app.A.repo", "Repo"), Value("app.A.loose", null), Member("app.A.Go", 0), Type("app.Repo"), Member("app.Repo.Save", 0)],
                [
                    Call("app.A.Go", "Save", 0, new ExtractQualifier(CodeQualifierKinds.Value)),
                    Call("app.A.Go", "Save", 0, new ExtractQualifier(CodeQualifierKinds.Value, "repo")) with { Line = 2 },
                    Call("app.A.Go", "Save", 0, new ExtractQualifier(CodeQualifierKinds.Value, "loose")) with { Line = 3 },
                    Call("app.A.Go", "Save", 0) with { Line = 4 },
                ],
                [Open("app")]));

        EdgeAssert.Held(new CodeEdge("t:app.A.Go", "t:app.A.Save", CodeEdgeKinds.Calls, 1, CodeConfidences.Doubted), linked);
        EdgeAssert.Held(new CodeEdge("t:app.A.Go", "t:app.Repo.Save", CodeEdgeKinds.Calls, 1, CodeConfidences.Doubted), linked);
        EdgeAssert.Held(new CodeEdge("t:app.A.Go", "t:app.Repo.Save", CodeEdgeKinds.Calls, 2, CodeConfidences.Exact), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge is { From: "t:app.A.Go", To: "t:app.A.Save", Line: 2 });
        EdgeAssert.Held(new CodeEdge("t:app.A.Go", "t:app.A.Save", CodeEdgeKinds.Calls, 3, CodeConfidences.Doubted), linked);
        EdgeAssert.Held(new CodeEdge("t:app.A.Go", "t:app.A.Save", CodeEdgeKinds.Calls, 4, CodeConfidences.Exact), linked);
    }

    /// <summary>
    /// A named qualifier no type or scope has is a value where a member the scopes hold - a base's among them - has it, and
    /// the call goes through that member's type, as its own file names it; a chain of names, from a value or a type, goes
    /// through each one's type in turn; one that is neither stays external.
    /// </summary>
    [Fact]
    public void ANamedQualifierNamingNoType_IsAValue_AndAChainGoesThroughEachType()
    {
        var linked = Link(
            File("base.t", [Type("app.Base"), Value("app.Base.Repository", "Repo"), Type("app.Repo"), Member("app.Repo.Save", 0), Type("app.Cache"), Value("app.Cache.Instance", "Cache"), Value("app.Cache.Store", "Repo")], scopes: [Open("app")]),
            File("derived.t", [Type("app.Derived"), Member("app.Derived.Go", 0), Value("app.Derived.cache", "Cache")],
                [
                    Ref("app.Derived", CodeEdgeKinds.Inherits, "Base"),
                    Call("app.Derived.Go", "Save", 0, Named("Repository")),
                    Call("app.Derived.Go", "Save", 0, Named("Cache.Instance.Store")) with { Line = 2 },
                    Call("app.Derived.Go", "Save", 0, new ExtractQualifier(CodeQualifierKinds.Value, "cache.Store")) with { Line = 3 },
                    Call("app.Derived.Go", "Save", 0, Named("Console")) with { Line = 4 },
                ],
                [Open("app")]));

        EdgeAssert.Held(new CodeEdge("t:app.Derived.Go", "t:app.Repo.Save", CodeEdgeKinds.Calls, 1, CodeConfidences.Exact), linked);
        EdgeAssert.Held(new CodeEdge("t:app.Derived.Go", "t:app.Repo.Save", CodeEdgeKinds.Calls, 2, CodeConfidences.Exact), linked);
        EdgeAssert.Held(new CodeEdge("t:app.Derived.Go", "t:app.Repo.Save", CodeEdgeKinds.Calls, 3, CodeConfidences.Exact), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge is { From: "t:app.Derived.Go", Line: 4 });
        Assert.Equal(1, linked.External["t:app.Derived.Go"]);
    }

    /// <summary>
    /// A value the scopes hold is the qualifier where no nearer scope declares a type or a scope of its name, before a type
    /// an import has of it; a type a nearer scope declares is the qualifier before the type at the top of that name; a
    /// chain through a value of a type the repository does not declare - in a file whose reader vouches for no type of what
    /// such a value holds - and one through a value of no said type are looked for by the call's name alone, written as a
    /// value's chain or as names a type's may be.
    /// </summary>
    [Fact]
    public void TheNearestOfAValueOrAType_IsTheQualifier_AndAChainThroughAValueOfATypeTheRepositoryLacks_IsLookedForByItsName()
    {
        var linked = Link(
            File("lib.t", [Type("lib.Log"), Member("lib.Log.Info", 0)], scopes: [Open("lib")]),
            File("top.t", [Type("Inner"), Member("Inner.Make", 0)]),
            File("app.t",
                [
                    Type("app.ILog"), Member("app.ILog.Info", 0),
                    Type("app.Base"), Value("app.Base.Log", "ILog"), Value("app.Base.map", "Dictionary`2"), Value("app.Base.loose", null),
                    Type("app.D"), Member("app.D.Go", 0), Type("app.D.Inner"), Member("app.D.Inner.Make", 0),
                    Type("app.Keys"), Member("app.Keys.Contains", 1),
                    Type("app.D.Cfg"), Member("app.D.Cfg.Load", 0), Value("app.Base.Cfg", "Settings"), Type("app.Settings"), Member("app.Settings.Load", 0),
                ],
                [
                    Ref("app.D", CodeEdgeKinds.Inherits, "Base"),
                    Call("app.D.Go", "Info", 0, Named("Log")),
                    Call("app.D.Go", "Make", 0, Named("Inner")) with { Line = 2 },
                    Call("app.D.Go", "Contains", 1, new ExtractQualifier(CodeQualifierKinds.Value, "map.Keys")) with { Line = 3 },
                    Call("app.D.Go", "Contains", 1, Named("map.Keys")) with { Line = 4 },
                    Call("app.D.Go", "Contains", 1, new ExtractQualifier(CodeQualifierKinds.Value, "loose.Keys")) with { Line = 5 },
                    Call("app.D.Go", "Load", 0, Named("Cfg")) with { Line = 6 },
                ],
                [Open("app")],
                [Import(CodeImportForms.Scope, "lib")]));

        Assert.Equal(
            [
                ("t:app.D.Cfg.Load", 6, CodeConfidences.Exact),
                ("t:app.D.Inner.Make", 2, CodeConfidences.Exact),
                ("t:app.ILog.Info", 1, CodeConfidences.Exact),
                ("t:app.Keys.Contains", 3, CodeConfidences.Doubted),
                ("t:app.Keys.Contains", 4, CodeConfidences.Doubted),
                ("t:app.Keys.Contains", 5, CodeConfidences.Doubted),
            ],
            linked.Edges.Where(edge => edge is { From: "t:app.D.Go", Kind: CodeEdgeKinds.Calls }).Select(edge => (edge.To, edge.Line, edge.Confidence)));
        Assert.False(linked.External.ContainsKey("t:app.D.Go"));
    }

    /// <summary>
    /// A type qualifier is a type or a scope alone, though a value of its first name is nearer, which a named one is; a
    /// named chain through a value of no said type, or of a type the repository lacks in a file whose reader vouches for no
    /// type of what it holds, is looked for by the call's name alone, as a value qualifier's is - never as the type its names
    /// name - and a call on a value found by its name alone never makes a type.
    /// </summary>
    [Fact]
    public void ATypeQualifier_IsNeverAValue_AndACallOnAValueOfNoSaidType_NeverMakesAType()
    {
        var linked = Link(
            File("orders.t",
                [new ExtractNode("t:App.Orders", CodeNodeKinds.Namespace, "Orders", "App.Orders", 1, 1, "namespace App.Orders") { Scope = "App" }, Type("App.Orders.OrderLine"), Member("App.Orders.OrderLine.Make", 0)],
                scopes: [Open("App"), Open("App.Orders")]),
            File("shop.t",
                [Type("App.Shop"), Value("App.Shop.Orders", "List`1"), Value("App.Shop.Loose", null), Member("App.Shop.Add", 0), Type("App.Order"), Member("App.Stock.Order", 0)],
                [
                    Call("App.Shop.Add", "Make", 0, new ExtractQualifier(CodeQualifierKinds.Type, "Orders.OrderLine")),
                    Ref("App.Shop.Add", CodeEdgeKinds.References, "OrderLine") with { Line = 2, Qualifier = new ExtractQualifier(CodeQualifierKinds.Type, "Orders") },
                    Call("App.Shop.Add", "Make", 0, Named("Orders.OrderLine")) with { Line = 3 },
                    Call("App.Shop.Add", "Order", 0, Named("Loose.Inner")) with { Line = 4 },
                ],
                [Open("App")]));

        Assert.Equal(
            [
                ("t:App.Orders.OrderLine", 2, CodeEdgeKinds.References, CodeConfidences.Exact),
                ("t:App.Orders.OrderLine.Make", 1, CodeEdgeKinds.Calls, CodeConfidences.Exact),
                ("t:App.Orders.OrderLine.Make", 3, CodeEdgeKinds.Calls, CodeConfidences.Doubted),
                ("t:App.Stock.Order", 4, CodeEdgeKinds.Calls, CodeConfidences.Doubted),
            ],
            linked.Edges.Where(edge => edge.From == "t:App.Shop.Add").Select(edge => (edge.To, edge.Line, edge.Kind, edge.Confidence)));
        Assert.False(linked.External.ContainsKey("t:App.Shop.Add"));
    }

    /// <summary>
    /// A scope qualifier finds the name as that scope declares it, else among the declarations in no scope, exact - and with
    /// no name among those alone - never in a scope the reference is written in, nor in another language's files; what
    /// neither holds is external.
    /// </summary>
    [Fact]
    public void AScopeQualifier_FindsTheNameInThatScope_ElseAtTheTop_OfItsLanguageAlone()
    {
        var linked = Link(
            File("app.t", [Member("App.Go", 0), Member("App.Local", 0), Member("App.Sub.Inner", 0)],
                [
                    Call("App.Go", "Local", 0, new ExtractQualifier(CodeQualifierKinds.Scope, "App")),
                    Call("App.Go", "Helper", 0, new ExtractQualifier(CodeQualifierKinds.Scope, "App")) with { Line = 2 },
                    Call("App.Go", "Local", 0, new ExtractQualifier(CodeQualifierKinds.Scope)) with { Line = 3 },
                    Call("App.Go", "Inner", 0, new ExtractQualifier(CodeQualifierKinds.Scope, "App")) with { Line = 4 },
                    Call("App.Go", "Native", 0, new ExtractQualifier(CodeQualifierKinds.Scope, "App")) with { Line = 5 },
                    Call("App.Go", "Local", 0, new ExtractQualifier(CodeQualifierKinds.Scope, "Lib")) with { Line = 6 },
                    Call("App.Go", "Other", 0, new ExtractQualifier(CodeQualifierKinds.Scope, "App")) with { Line = 7 },
                ],
                [Open("App"), Open("App.Sub")]),
            File("top.t", [Member("Helper", 0), Member("Local", 0)]),
            File("native.c", [Member("Native", 0), Member("App.Other", 0)], scopes: [Open("App")]) with { Language = "c" });

        Assert.Equal(
            [
                ("t:App.Local", 1, CodeConfidences.Exact),
                ("t:Helper", 2, CodeConfidences.Exact),
                ("t:Local", 3, CodeConfidences.Exact),
                ("t:Local", 6, CodeConfidences.Exact),
            ],
            linked.Edges.Where(edge => edge.From == "t:App.Go" && edge.Kind == CodeEdgeKinds.Calls).Select(edge => (edge.To, edge.Line, edge.Confidence)));
        Assert.Equal(3, linked.External["t:App.Go"]);
    }

    /// <summary>
    /// A member declared to extend a type is found, <c>unique</c>, for a call on a value of that type - <c>this</c> among
    /// them - or of a type built on it, or of a type the repository does not declare named alike, where the call's file
    /// reaches it - through an import of its scope or its file, from its own file where it is closed, or from the top -
    /// never as what an override overrides; the type it extends the one its own file names, so a
    /// type of that name elsewhere finds nothing, and a type that holds the name itself comes first; <c>base</c> reaches
    /// one of a base alone, and a value's type is as sure as the extension found through it.
    /// </summary>
    [Fact]
    public void AnExtension_IsFoundWhereReached_ForItsOwnType_ATypeBuiltOnIt_AndATypeTheRepositoryLacks()
    {
        var linked = Link(
            File("ext.t",
                [
                    Type("lib.Ext"),
                    Member("lib.Ext.Describe", 0) with { Extends = "IShape" },
                    Member("lib.Ext.AddAll", 1) with { Extends = "lib.IServices" },
                    Member("lib.Ext.Paint", 0) with { Extends = "app.Shape" },
                    Member("lib.Ext.Spin", 0) with { Extends = "app.Circle" },
                ],
                scopes: [Open("lib")]),
            File("far.t", [Type("far.Hidden"), Member("far.Hidden.Describe", 0) with { Extends = "IShape" }], scopes: [Open("far")]),
            File("other.t", [Type("other.Shape")], scopes: [Open("other")]),
            File("top.t", [Type("Top"), Member("Top.Wrap", 0) with { Extends = "app.Shape" }]),
            File("deep.t", [Type("deep.PathExt"), Member("deep.PathExt.Shine", 0) with { Extends = "app.Shape" }], scopes: [Open("deep")]),
            File("app.t",
                [
                    Type("app.IShape"), Type("app.Shape"), Type("app.Circle"), Member("app.Circle.Go", 0) with { Parent = "t:app.Circle" }, Type("app.Other"),
                    Type("app.Own"), Member("app.Own.Describe", 0), Type("app.Loop"), Type("app.Back"), Value("app.Circle.next", "Circle"),
                    Type("app.LocalExt"), Member("app.LocalExt.Glow", 0) with { Extends = "Shape" },
                ],
                [
                    Ref("app.Shape", CodeEdgeKinds.Implements, "IShape"),
                    Ref("app.Circle", CodeEdgeKinds.Inherits, "Shape"),
                    Ref("app.Own", CodeEdgeKinds.Implements, "IShape"),
                    Ref("app.Loop", CodeEdgeKinds.Inherits, "Back"),
                    Ref("app.Back", CodeEdgeKinds.Inherits, "Loop"),
                    Call("app.Circle.Go", "Describe", 0, Named("Circle")),
                    Call("app.Circle.Go", "AddAll", 1, Named("IServices")) with { Line = 2 },
                    Call("app.Circle.Go", "Describe", 0, Named("Other")) with { Line = 3 },
                    Call("app.Circle.Go", "Paint", 0, Named("other.Shape")) with { Line = 4 },
                    Call("app.Circle.Go", "Paint", 0, new ExtractQualifier(CodeQualifierKinds.This)) with { Line = 5 },
                    Call("app.Circle.Go", "Describe", 0, Named("Own")) with { Line = 6 },
                    Call("app.Circle.Go", "Describe", 0, Named("Loop")) with { Line = 7 },
                    Call("app.Circle.Go", "Spin", 0, new ExtractQualifier(CodeQualifierKinds.Base)) with { Line = 8 },
                    Call("app.Circle.Go", "Paint", 0, new ExtractQualifier(CodeQualifierKinds.Base)) with { Line = 9 },
                    Call("app.Circle.Go", "Paint", 0, new ExtractQualifier(CodeQualifierKinds.Value, "next")) with { Line = 10 },
                    Call("app.Circle.Go", "Wrap", 0, Named("Circle")) with { Line = 11 },
                    Call("app.Circle.Go", "Shine", 0, Named("Circle")) with { Line = 12 },
                    Call("app.Circle.Go", "Glow", 0, Named("Circle")) with { Line = 13 },
                    new ExtractReference("t:app.Circle.Go", CodeEdgeKinds.Overrides, "Paint", 14) { Arity = 0, Qualifier = new ExtractQualifier(CodeQualifierKinds.Base) },
                ],
                [Open("app"), new ExtractScope("app.LocalExt", Open: false) { Parent = "app" }],
                [Import(CodeImportForms.Scope, "lib"), Import(CodeImportForms.Relative, "deep.t")]));

        Assert.Equal(
            [
                ("t:Top.Wrap", 11, CodeConfidences.Unique),
                ("t:app.LocalExt.Glow", 13, CodeConfidences.Unique),
                ("t:app.Own.Describe", 6, CodeConfidences.Exact),
                ("t:deep.PathExt.Shine", 12, CodeConfidences.Unique),
                ("t:lib.Ext.AddAll", 2, CodeConfidences.Unique),
                ("t:lib.Ext.Describe", 1, CodeConfidences.Unique),
                ("t:lib.Ext.Paint", 5, CodeConfidences.Unique),
                ("t:lib.Ext.Paint", 9, CodeConfidences.Unique),
                ("t:lib.Ext.Paint", 10, CodeConfidences.Unique),
            ],
            linked.Edges.Where(edge => edge is { From: "t:app.Circle.Go", Kind: CodeEdgeKinds.Calls }).Select(edge => (edge.To, edge.Line, edge.Confidence)));
        Assert.DoesNotContain(linked.Edges, edge => edge.Kind == CodeEdgeKinds.Overrides);
    }

    /// <summary>
    /// An import of a file makes visible what each file it exports does - each export's filter applied, exports of exports
    /// followed, each file once though they come round again - and an export makes nothing visible to the file that makes
    /// it, which finds the name as though it imported nothing.
    /// </summary>
    [Fact]
    public void AnImportOfAFile_SeesWhatItExports_EachFilterApplied_AndExportsThatComeRoundEnd()
    {
        static ExtractImport Export(string target) => Import(CodeImportForms.Relative, target) with { Export = true };

        var linked = Link(
            File("lib/barrel.t", [Member("Own", 0)], [Call("Own", "Run", 0)], imports: [Export("src/a.t"), Export("src/b.t") with { Hide = ["Hidden"] }]),
            File("lib/src/a.t", [Member("Run", 0)], imports: [Export("../barrel.t")]),
            File("lib/src/b.t", [Member("Stop", 0), Member("Hidden", 0)], imports: [Export("c.t") with { Show = ["Far"] }]),
            File("lib/src/c.t", [Member("Far", 0), Member("Near", 0)]),
            File("z.t", [Member("z.Run", 0)]),
            File("use.t", [Member("Go", 0)],
                [
                    Call("Go", "Run", 0, Prefix("p")),
                    Call("Go", "Stop", 0, Prefix("p")) with { Line = 2 },
                    Call("Go", "Hidden", 0, Prefix("p")) with { Line = 3 },
                    Call("Go", "Far", 0, Prefix("p")) with { Line = 4 },
                    Call("Go", "Near", 0, Prefix("p")) with { Line = 5 },
                ],
                imports: [Import(CodeImportForms.Relative, "lib/barrel.t") with { Prefix = "p" }]));

        Assert.Equal(
            [("t:Far", 4), ("t:Run", 1), ("t:Stop", 2)],
            linked.Edges.Where(edge => edge is { From: "t:Go", Kind: CodeEdgeKinds.Calls, Confidence: CodeConfidences.Exact }).Select(edge => (edge.To, edge.Line)));
        Assert.Equal(2, linked.External["t:Go"]);
        Assert.Equal(
            ["t:Run", "t:z.Run"],
            linked.Edges.Where(edge => edge is { From: "t:Own", Kind: CodeEdgeKinds.Calls }).Select(edge => edge.To).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A declaration kept to a scope is seen from the declarations written in that scope, or in one inside it, alone: its
    /// file and a file that declares into the scope find it by its name; a file that imports it finds none - by its name,
    /// through a prefix, as a type or in the repository - and an extension kept so is reached from that scope alone.
    /// </summary>
    [Fact]
    public void ADeclarationKeptToAScope_IsSeenFromThatScopeAlone()
    {
        var linked = Link(
            File("lib/a.t",
                [
                    Member("lib.a._run", 0) with { SeenIn = "lib.a" },
                    Type("lib.a.T"), Member("lib.a.T.Go", 0) with { Parent = "t:lib.a.T" },
                    Type("lib.a._Hidden") with { SeenIn = "lib.a" }, Member("lib.a._Hidden.Make", 0),
                    Type("lib.a._Ext") with { SeenIn = "lib.a" }, Member("lib.a._Ext.Shine", 0) with { Extends = "Shape", SeenIn = "lib.a" },
                ],
                [Call("lib.a.T.Go", "_run", 0), Call("lib.a.T.Go", "Shine", 0, Named("Shape")) with { Line = 2 }],
                [Open("lib.a")]),
            File("lib/part.t", [Member("lib.a.Use", 0)], [Call("lib.a.Use", "_run", 0) with { Line = 3 }, Call("lib.a.Use", "Make", 0, Named("_Hidden")) with { Line = 4 }]),
            File("shape.t", [Type("Shape")]),
            File("use.t", [Member("Go", 0)],
                [
                    Call("Go", "_run", 0) with { Line = 5 },
                    Call("Go", "_run", 0, Prefix("p")) with { Line = 6 },
                    Call("Go", "Make", 0, Named("_Hidden")) with { Line = 7 },
                    Call("Go", "Shine", 0, Named("Shape")) with { Line = 8 },
                ],
                imports: [Import(CodeImportForms.Relative, "lib/a.t"), Import(CodeImportForms.Relative, "lib/a.t") with { Prefix = "p" }]));

        Assert.Equal(
            [
                ("t:lib.a.T.Go", "t:lib.a._Ext.Shine", 2, CodeConfidences.Unique),
                ("t:lib.a.T.Go", "t:lib.a._run", 1, CodeConfidences.Exact),
                ("t:lib.a.Use", "t:lib.a._Hidden.Make", 4, CodeConfidences.Exact),
                ("t:lib.a.Use", "t:lib.a._run", 3, CodeConfidences.Exact),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Calls).Select(edge => (edge.From, edge.To, edge.Line, edge.Confidence)));
        Assert.Equal(4, linked.External["t:Go"]);
    }

    /// <summary>
    /// A file that shares another's imports imports what that one does, after its own - each import's prefix and filters
    /// with it, a relative path read from the file that made it - so a prefix that file writes, written here as a value no
    /// scope holds, is that import; what the shared file shares in turn is not followed, nor is the file it shares
    /// imported by that: an extension that file reaches is not reached from here.
    /// </summary>
    [Fact]
    public void AFileThatSharesAnothersImports_ImportsWhatThatOneDoes_AndNoFurther()
    {
        var linked = Link(
            File("ext/lib.t", [], scopes: [Open("ext")]),
            File("ext/part.t", [Type("ext.StrExt"), Member("ext.StrExt.Shout", 0) with { Extends = "String", Parent = "t:ext.StrExt" }]),
            File("lib/far.t", [], imports: [Import(CodeImportForms.Relative, "../ext/lib.t") with { Shares = true }]),
            File("lib/near.t", [Member("Near", 0)], [Call("Near", "Shout", 0, new ExtractQualifier(CodeQualifierKinds.Type, "String"))], imports: [Import(CodeImportForms.Relative, "far.t") with { Shares = true }]),
            File("lib/lib.t", [], imports: [Import(CodeImportForms.Relative, "src/run.t") with { Prefix = "p" }, Import(CodeImportForms.Relative, "src/stop.t") with { Hide = ["Stop"] }]),
            File("lib/src/run.t", [Member("Run", 0)]),
            File("lib/src/stop.t", [Member("Stop", 0), Member("Halt", 0)]),
            File("other.t", [Member("other.Stop", 0), Member("other.Halt", 0)]),
            File("lib/part.t", [Member("Go", 0)],
                [
                    Call("Go", "Run", 0, Prefix("p")),
                    Call("Go", "Run", 0, new ExtractQualifier(CodeQualifierKinds.Value, "p")) with { Line = 2 },
                    Call("Go", "Halt", 0) with { Line = 3 },
                    Call("Go", "Stop", 0) with { Line = 4 },
                ],
                imports: [Import(CodeImportForms.Relative, "lib.t") with { Shares = true }]),
            File("lib/sub.t", [Member("Deeper", 0)], [Call("Deeper", "Run", 0, Prefix("p"))], imports: [Import(CodeImportForms.Relative, "part.t") with { Shares = true }]));

        Assert.Equal(
            [("t:Halt", 3, CodeConfidences.Unique), ("t:Run", 1, CodeConfidences.Exact), ("t:Run", 2, CodeConfidences.Exact)],
            linked.Edges.Where(edge => edge is { From: "t:Go", Kind: CodeEdgeKinds.Calls } && edge.Line < 4).Select(edge => (edge.To, edge.Line, edge.Confidence)));
        Assert.Equal(["t:Stop", "t:other.Stop"], linked.Edges.Where(edge => edge is { From: "t:Go", Line: 4 }).Select(edge => edge.To).Order(StringComparer.Ordinal));
        EdgeAssert.Held(Edge("file:lib/part.t", "file:lib/lib.t", CodeEdgeKinds.Imports, CodeConfidences.Exact), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge.From == "t:Deeper" && edge.Kind == CodeEdgeKinds.Calls);
        Assert.DoesNotContain(linked.Edges, edge => edge.From == "t:Near" && edge.Kind == CodeEdgeKinds.Calls);
    }

    /// <summary>
    /// A type written through the prefix a file is imported by - a value's type, a qualifier - is what that import makes
    /// visible of that name, its filter applied: a call on a value of it goes through it.
    /// </summary>
    [Fact]
    public void ATypeWrittenThroughAFilesPrefix_IsWhatThatImportMakesVisibleOfIt()
    {
        var linked = Link(
            File("shape.t", [Type("Shape"), Member("Shape.Draw", 0), Type("Other"), Member("Other.Draw", 0)]),
            File("lib.t",
                [Value("lib.cur", "p.Shape"), Value("lib.hid", "q.Shape"), Member("lib.Go", 0)],
                [
                    Call("lib.Go", "Draw", 0, new ExtractQualifier(CodeQualifierKinds.Value, "cur")),
                    Call("lib.Go", "Draw", 0, new ExtractQualifier(CodeQualifierKinds.Value, "hid")) with { Line = 2 },
                    Call("lib.Go", "Draw", 0, Named("p.Other")) with { Line = 3 },
                ],
                [Open("lib")],
                [Import(CodeImportForms.Relative, "shape.t") with { Prefix = "p" }, Import(CodeImportForms.Relative, "shape.t") with { Prefix = "q", Show = ["Other"] }]));

        Assert.Equal(
            [("t:Other.Draw", 3), ("t:Shape.Draw", 1)],
            linked.Edges.Where(edge => edge is { From: "t:lib.Go", Kind: CodeEdgeKinds.Calls, Confidence: CodeConfidences.Exact }).Select(edge => (edge.To, edge.Line)));
    }

    /// <summary>
    /// A value written with the name of a prefix its file's shared imports make stands for that import alone: where the
    /// import is of no file of the tree, what it names is outside the tree, never a declaration of the name found elsewhere.
    /// </summary>
    [Fact]
    public void AValueNamedAsASharedImportsPrefix_IsThatImportsAlone_OutsideTheTreeWhereItIs()
    {
        var linked = Link(
            File("lib.t", [], imports: [Import(CodeImportForms.Address, "package:far/far.t") with { Prefix = "p" }]),
            File("use.t", [Member("Go", 0)], [Call("Go", "Run", 0, new ExtractQualifier(CodeQualifierKinds.Value, "p"))], imports: [Import(CodeImportForms.Relative, "lib.t") with { Shares = true }]),
            File("run.t", [Member("Run", 0)]));

        Assert.DoesNotContain(linked.Edges, edge => edge is { From: "t:Go", Kind: CodeEdgeKinds.Calls });
        Assert.Equal(1, linked.External["t:Go"]);
    }

    /// <summary>
    /// A type is looked in before its bases and its bases nearest first: the mixins it names, the last first, before what
    /// it inherits and implements, whatever order it names them in - for a call, an override and a dispatch alike - and a
    /// base found among candidates answers with every one of them that holds the name.
    /// </summary>
    [Fact]
    public void ATypesBases_AreLookedInNearestFirst_AMixinBeforeWhatItIsAppliedOver_ACandidateBaseWhole()
    {
        var linked = Link(
            File("i.t", [Type("I"), Member("I.Run", 0) with { Parent = "t:I" }]),
            File("s.t", [Type("S"), Member("S.Run", 0) with { Parent = "t:S" }, Member("S.Stop", 0) with { Parent = "t:S" }]),
            File("m1.t", [Type("M1"), Member("M1.Run", 0) with { Parent = "t:M1" }, Member("M1.Stop", 0) with { Parent = "t:M1" }]),
            File("m2.t", [Type("M2"), Member("M2.Run", 0) with { Parent = "t:M2" }]),
            File("c.t",
                [Type("C"), Member("C.Go", 0) with { Parent = "t:C" }, Member("C.Run", 0) with { Parent = "t:C" }],
                [
                    Ref("C", CodeEdgeKinds.MixesIn, "M1"),
                    Ref("C", CodeEdgeKinds.Inherits, "S") with { Line = 2 },
                    Ref("C", CodeEdgeKinds.MixesIn, "M2") with { Line = 3 },
                    Ref("C", CodeEdgeKinds.Implements, "I") with { Line = 4 },
                    Call("C.Go", "Run", 0, new ExtractQualifier(CodeQualifierKinds.Base)) with { Line = 5 },
                    Call("C.Go", "Stop", 0, new ExtractQualifier(CodeQualifierKinds.This)) with { Line = 6 },
                    new ExtractReference("t:C.Run", CodeEdgeKinds.Overrides, "Run", 7) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Base) },
                ]),
            File("a/base.t", [Type("a.Base"), Member("a.Base.Run", 0) with { Parent = "t:a.Base" }]),
            File("b/base.t", [Type("b.Base"), Member("b.Base.Run", 0) with { Parent = "t:b.Base" }]),
            File("d.t",
                [Type("D"), Member("D.Go", 0) with { Parent = "t:D" }],
                [Ref("D", CodeEdgeKinds.Inherits, "Base"), Call("D.Go", "Run", 0, new ExtractQualifier(CodeQualifierKinds.This)) with { Line = 2 }]),
            File("e.t", [Type("E")], [Ref("E", CodeEdgeKinds.Inherits, "S"), Ref("E", CodeEdgeKinds.MixesIn, "M1") with { Line = 2 }, Ref("E", CodeEdgeKinds.Implements, "I") with { Line = 3 }]));

        EdgeAssert.Held(Edge("t:C.Go", "t:M2.Run", CodeEdgeKinds.Calls, CodeConfidences.Exact) with { Line = 5 }, linked);
        EdgeAssert.Held(Edge("t:C.Go", "t:M1.Stop", CodeEdgeKinds.Calls, CodeConfidences.Exact) with { Line = 6 }, linked);
        Assert.Equal(["t:M2.Run"], linked.Edges.Where(edge => edge is { From: "t:C.Run", Kind: CodeEdgeKinds.Overrides }).Select(edge => edge.To));
        Assert.Equal(["t:M1.Run"], linked.Edges.Where(edge => edge is { From: "t:I.Run", Kind: CodeEdgeKinds.Dispatches } && edge.To != "t:C.Run").Select(edge => edge.To));
        Assert.Equal(
            [("t:a.Base.Run", CodeConfidences.Candidates), ("t:b.Base.Run", CodeConfidences.Candidates)],
            linked.Edges.Where(edge => edge is { From: "t:D.Go", Kind: CodeEdgeKinds.Calls }).Select(edge => (edge.To, edge.Confidence)).Order());
    }

    /// <summary>
    /// Past the first level, what a level's types inherit is still one rank, whichever of them names it - two
    /// grandparents that declare the name both answer - and what a mixin is declared on is not looked in where the mixin is
    /// applied: what it is applied over, the type's own base, answers - for a call and a dispatch alike; what a mixin
    /// implements is.
    /// </summary>
    [Fact]
    public void PastTheFirstLevel_WhatALevelInheritsIsOneRank_AndAMixinsOwnBasesAreNotLookedIn()
    {
        static ExtractNode Method(string qualified) => Member(qualified, 0) with { Parent = $"t:{qualified[..qualified.LastIndexOf('.')]}" };

        var linked = Link(
            File("pa.t", [Type("PA"), Method("PA.F")]),
            File("pb.t", [Type("PB"), Method("PB.F")]),
            File("xy.t", [Type("X"), Type("Y")], [Ref("X", CodeEdgeKinds.Inherits, "PA"), Ref("Y", CodeEdgeKinds.Inherits, "PB") with { Line = 2 }]),
            File("z.t", [Type("Z"), Method("Z.G")],
                [Ref("Z", CodeEdgeKinds.Inherits, "X"), Ref("Z", CodeEdgeKinds.Inherits, "Y") with { Line = 2 }, Call("Z.G", "F", 0, new ExtractQualifier(CodeQualifierKinds.This)) with { Line = 3 }]),
            File("i.t", [Type("I"), Method("I.F")]),
            File("a.t", [Type("A"), Method("A.F")]),
            File("b.t", [Type("B"), Method("B.F")], [Ref("B", CodeEdgeKinds.Inherits, "A")]),
            File("sm.t", [Type("S"), Type("M")], [Ref("S", CodeEdgeKinds.Inherits, "B"), Ref("M", CodeEdgeKinds.Inherits, "A") with { Line = 2 }]),
            File("cl.t", [Type("Closeable"), Method("Closeable.Close"), Type("AutoClose"), Type("Resource"), Method("Resource.Go")],
                [
                    Ref("AutoClose", CodeEdgeKinds.Implements, "Closeable"),
                    Ref("Resource", CodeEdgeKinds.MixesIn, "AutoClose") with { Line = 2 },
                    Call("Resource.Go", "Close", 0, new ExtractQualifier(CodeQualifierKinds.This)) with { Line = 3 },
                ]),
            File("c.t", [Type("C"), Type("D"), Method("D.G")],
                [
                    Ref("C", CodeEdgeKinds.Inherits, "S"),
                    Ref("C", CodeEdgeKinds.MixesIn, "M") with { Line = 2 },
                    Ref("C", CodeEdgeKinds.Implements, "I") with { Line = 3 },
                    Ref("D", CodeEdgeKinds.Inherits, "S") with { Line = 4 },
                    Ref("D", CodeEdgeKinds.MixesIn, "M") with { Line = 5 },
                    Call("D.G", "F", 0, new ExtractQualifier(CodeQualifierKinds.This)) with { Line = 6 },
                ]));

        Assert.Equal(
            [("t:PA.F", CodeConfidences.Candidates), ("t:PB.F", CodeConfidences.Candidates)],
            linked.Edges.Where(edge => edge is { From: "t:Z.G", Kind: CodeEdgeKinds.Calls }).Select(edge => (edge.To, edge.Confidence)).Order());
        Assert.Equal([("t:B.F", CodeConfidences.Exact)], linked.Edges.Where(edge => edge is { From: "t:D.G", Kind: CodeEdgeKinds.Calls }).Select(edge => (edge.To, edge.Confidence)));
        Assert.Equal(["t:B.F"], linked.Edges.Where(edge => edge is { From: "t:I.F", Kind: CodeEdgeKinds.Dispatches }).Select(edge => edge.To));
        EdgeAssert.Held(Edge("t:Resource.Go", "t:Closeable.Close", CodeEdgeKinds.Calls, CodeConfidences.Exact) with { Line = 3 }, linked);
    }

    /// <summary>
    /// A base that two ways up reach answers a dispatch as sure as the surer way, whichever is found first; what a mixin is
    /// declared on is no way up from where the mixin is applied.
    /// </summary>
    [Fact]
    public void ABaseTwoWaysReach_AnswersAsSureAsTheSurerWay_WhicheverComesFirst()
    {
        var linked = Link(
            File("p2.t", [Type("P2"), Type("S2")], [Ref("P2", CodeEdgeKinds.Inherits, "G"), Ref("S2", CodeEdgeKinds.Inherits, "G") with { Line = 2 }], imports: [Import(CodeImportForms.Scope, "n")]),
            File("n.t",
                [
                    Type("n.G"), Member("n.G.Run", 0) with { Parent = "t:n.G" }, Member("n.G.Go", 0) with { Parent = "t:n.G" }, Type("n.P1"),
                    Type("n.I"), Member("n.I.Run", 0) with { Parent = "t:n.I" }, Type("n.T"),
                    Type("n.J"), Member("n.J.Go", 0) with { Parent = "t:n.J" }, Type("n.M2"), Type("n.C2"),
                ],
                [
                    Ref("n.P1", CodeEdgeKinds.Inherits, "G"),
                    Ref("n.T", CodeEdgeKinds.Implements, "I") with { Line = 2 },
                    Ref("n.T", CodeEdgeKinds.Inherits, "P2") with { Line = 3, Qualifier = Prefix("p") },
                    Ref("n.T", CodeEdgeKinds.Inherits, "P1") with { Line = 4 },
                    Ref("n.M2", CodeEdgeKinds.Inherits, "G") with { Line = 5 },
                    Ref("n.C2", CodeEdgeKinds.Implements, "J") with { Line = 6 },
                    Ref("n.C2", CodeEdgeKinds.MixesIn, "M2") with { Line = 7 },
                    Ref("n.C2", CodeEdgeKinds.Inherits, "S2") with { Line = 8, Qualifier = Prefix("p") },
                ],
                imports: [Import(CodeImportForms.Relative, "p2.t") with { Prefix = "p" }],
                scopes: [Open("n")]));

        EdgeAssert.Held(Edge("t:P2", "t:n.G", CodeEdgeKinds.Inherits, CodeConfidences.Unique), linked);
        EdgeAssert.Held(Edge("t:n.P1", "t:n.G", CodeEdgeKinds.Inherits, CodeConfidences.Exact), linked);
        EdgeAssert.Held(Edge("t:n.T", "t:n.I", CodeEdgeKinds.Implements, CodeConfidences.Exact) with { Line = 2 }, linked);
        EdgeAssert.Held(Edge("t:n.T", "t:P2", CodeEdgeKinds.Inherits, CodeConfidences.Exact) with { Line = 3 }, linked);
        EdgeAssert.Held(Edge("t:n.T", "t:n.P1", CodeEdgeKinds.Inherits, CodeConfidences.Exact) with { Line = 4 }, linked);
        Assert.Equal([("t:n.G.Run", CodeConfidences.Exact)], linked.Edges.Where(edge => edge is { From: "t:n.I.Run", Kind: CodeEdgeKinds.Dispatches }).Select(edge => (edge.To, edge.Confidence)));
        EdgeAssert.Held(Edge("t:n.M2", "t:n.G", CodeEdgeKinds.Inherits, CodeConfidences.Exact) with { Line = 5 }, linked);
        Assert.Equal([("t:n.G.Go", CodeConfidences.Unique)], linked.Edges.Where(edge => edge is { From: "t:n.J.Go", Kind: CodeEdgeKinds.Dispatches }).Select(edge => (edge.To, edge.Confidence)));
    }

    /// <summary>
    /// An extension is reached through an import of a file that declares its scope open - a library its part declares it
    /// into - or that exports one that does, each filter on the way letting the extension's own name; a file imported by a
    /// prefix reaches it still, and a scope imported by an alias, which names the scope and imports nothing, does not.
    /// </summary>
    [Fact]
    public void AnExtension_IsReachedThroughWhatAnImportMakesVisible_ItsNameLetByEachFilter()
    {
        CodeGraphFile User(string name, params ExtractImport[] imports)
            => File($"{name}.t", [Member($"{name}.Go", 0)], [Call($"{name}.Go", "Shout", 0, new ExtractQualifier(CodeQualifierKinds.Type, "String"))], imports: imports);

        var library = Import(CodeImportForms.Relative, "ext/lib.t");
        var barrel = Import(CodeImportForms.Relative, "barrel.t");

        var linked = Link(
            File("ext/lib.t", [], scopes: [Open("ext")]),
            File("ext/part.t", [Type("ext.StrExt"), Member("ext.StrExt.Shout", 0) with { Extends = "String", Parent = "t:ext.StrExt" }]),
            File("barrel.t", [], imports: [library with { Export = true }]),
            User("a", library),
            User("b", library with { Hide = ["StrExt"] }),
            User("c", barrel),
            User("d", barrel with { Show = ["Other"] }),
            User("e", library with { Prefix = "p" }),
            User("f", Import(CodeImportForms.Scope, "ext") with { Prefix = "E" }),
            User("g", Import(CodeImportForms.Scope, "ext")));

        Assert.Equal(
            ["t:a.Go", "t:c.Go", "t:e.Go", "t:g.Go"],
            linked.Edges.Where(edge => edge is { To: "t:ext.StrExt.Shout", Kind: CodeEdgeKinds.Calls }).Select(edge => edge.From).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A type whose own scope is closed is its file's alone, as what it declares is: a call in its file finds it, and one
    /// in another file - by its name, its whole qualified name, as the ending of one or as a type it names - finds none,
    /// nor an extension of it.
    /// </summary>
    [Fact]
    public void ATypeWhoseOwnScopeIsClosed_IsItsFilesAlone()
    {
        static CodeGraphFile Local(string path, IReadOnlyList<ExtractReference>? references = null, IReadOnlyList<ExtractNode>? more = null)
            => File(path,
                [Type("app.Helpers") with { Id = $"t:{path}:app.Helpers" }, Member("app.Helpers.Run", 0) with { Id = $"t:{path}:app.Helpers.Run" }, Type($"app.{path[0]}"), Member($"app.{path[0]}.Go", 0), .. more ?? []],
                references,
                [Open("app"), new ExtractScope("app.Helpers", Open: false) { Parent = "app" }],
                [Import(CodeImportForms.Scope, "app.Helpers")]);

        var linked = Link(
            Local("a.t",
                [Call("app.a.Go", "Run", 0, Named("Helpers")), Call("app.a.Go", "Describe", 0, Named("Helpers")) with { Line = 2 }],
                [Type("app.AExt"), Member("app.AExt.Describe", 0) with { Extends = "Helpers" }]),
            Local("b.t"),
            File("c.t", [Type("app.C"), Member("app.C.Go", 0)],
                [
                    Call("app.C.Go", "Run", 0, Named("Helpers")),
                    Call("app.C.Go", "Run", 0, Named("app.Helpers")) with { Line = 2 },
                    Call("app.C.Go", "Run", 0) with { Line = 3 },
                    Ref("app.C.Go", CodeEdgeKinds.References, "Helpers") with { Line = 4 },
                    Call("app.C.Go", "Describe", 0, Named("app.Helpers")) with { Line = 5 },
                    Call("app.C.Go", "Describe", 0, Named("Helpers")) with { Line = 6 },
                ],
                [Open("app")],
                [Import(CodeImportForms.Scope, "app.Helpers")]));

        Assert.Equal(
            [("t:a.t:app.Helpers.Run", 1, CodeConfidences.Exact), ("t:app.AExt.Describe", 2, CodeConfidences.Unique)],
            linked.Edges.Where(edge => edge is { From: "t:app.a.Go", Kind: CodeEdgeKinds.Calls }).Select(edge => (edge.To, edge.Line, edge.Confidence)));
        Assert.DoesNotContain(linked.Edges, edge => edge is { From: "t:app.C.Go", Kind: CodeEdgeKinds.Calls });
        Assert.Equal(6, linked.External["t:app.C.Go"]);
        Assert.Equal(
            [("file:a.t", "t:a.t:app.Helpers"), ("file:b.t", "t:b.t:app.Helpers")],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).Select(edge => (edge.From, edge.To)));
    }

    /// <summary>
    /// A member answers an interface's and a body declares its prototype where they take the same parameters, as far as
    /// their counts say: a default one gives and the other does not changes no parameter, a different most does.
    /// </summary>
    [Fact]
    public void ADefaultGivenInOneAlone_ChangesNoParameter_ForADispatchOrADeclaration()
    {
        var linked = Link(File("a.t",
            [
                Type("I"), Member("I.Run", 1) with { MinArity = 0 },
                Type("C"), Member("C.Run", 1),
                Type("D"), Member("D.Run", 2),
                Member("Work", 2) with { Prototype = true, MinArity = 1 }, Member("Work", 2) with { Id = "t:Work~2" },
            ],
            [Ref("C", CodeEdgeKinds.Implements, "I"), Ref("D", CodeEdgeKinds.Implements, "I")]));

        Assert.Contains(linked.Edges, edge => edge is { From: "t:I.Run", To: "t:C.Run", Kind: CodeEdgeKinds.Dispatches });
        Assert.DoesNotContain(linked.Edges, edge => edge is { From: "t:I.Run", To: "t:D.Run" });
        Assert.Contains(linked.Edges, edge => edge is { From: "t:Work", To: "t:Work~2", Kind: CodeEdgeKinds.Declares });
    }

    /// <summary>
    /// An interface's member dispatches to the member of the same name and arity of each type that implements it, and of
    /// each type derived from one, as sure as the implementing edge.
    /// </summary>
    [Fact]
    public void AnInterfacesMember_DispatchesToEveryImplementation_AndToDerivedTypes()
    {
        var linked = Link(File("a.t",
            [Type("I"), Member("I.Run", 0), Type("C"), Member("C.Run", 0), Member("C.Run1", 1) with { Name = "Run" }, Type("D"), Member("D.Run", 0), Type("E"), Member("E.Run", 0)],
            [Ref("C", CodeEdgeKinds.Implements, "I"), Ref("D", CodeEdgeKinds.Inherits, "C")]));

        EdgeAssert.Held(Edge("t:I.Run", "t:C.Run", CodeEdgeKinds.Dispatches, CodeConfidences.Unique), linked);
        EdgeAssert.Held(Edge("t:I.Run", "t:D.Run", CodeEdgeKinds.Dispatches, CodeConfidences.Unique), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge.Kind == CodeEdgeKinds.Dispatches && edge.To is "t:C.Run1" or "t:E.Run");
    }

    /// <summary>
    /// A declaration with no body declares the one with a body, the same qualified name and arity, of its language - unique
    /// for one, candidates for several - and never one in another file's closed scope.
    /// </summary>
    [Fact]
    public void APrototype_DeclaresItsBody_OfItsLanguage_AndNeverAnotherFilesClosedOne()
    {
        var linked = Link(
            File("a.h", [Member("ns.Run", 0) with { Scope = "ns", Prototype = true }, Member("ns.Two", 0) with { Scope = "ns", Prototype = true }], scopes: [Open("ns")]),
            File("a.c", [Member("ns.Run", 0) with { Id = "t:ns.Run@a.c", Scope = "ns" }, Member("ns.Two", 0) with { Id = "t:ns.Two@a.c", Scope = "ns" }], scopes: [Open("ns")]),
            File("b.c", [Member("ns.Two", 0) with { Id = "t:ns.Two@b.c", Scope = "ns" }, Member("ns.Run", 0) with { Id = "t:ns.Run@b.c", Scope = "ns" }], scopes: [new ExtractScope("ns", Open: false)]),
            File("c.c", [Member("ns.Two", 0) with { Id = "t:ns.Two@c.c", Scope = "ns" }], scopes: [Open("ns")]),
            new CodeGraphFile("a.u", "u", Extract([new ExtractNode("u:ns.Run", CodeNodeKinds.Member, "Run", "ns.Run", 1, 1, "Run") { MinArity = 0, MaxArity = 0 }])));

        EdgeAssert.Held(Edge("t:ns.Run", "t:ns.Run@a.c", CodeEdgeKinds.Declares, CodeConfidences.Unique), linked);
        EdgeAssert.Held(Edge("t:ns.Two", "t:ns.Two@a.c", CodeEdgeKinds.Declares, CodeConfidences.Candidates), linked);
        EdgeAssert.Held(Edge("t:ns.Two", "t:ns.Two@c.c", CodeEdgeKinds.Declares, CodeConfidences.Candidates), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge.Kind == CodeEdgeKinds.Declares && edge.To is "t:ns.Run@b.c" or "t:ns.Two@b.c" or "u:ns.Run");
    }

    /// <summary>A test gives a <c>tests</c> edge to each member it calls directly, as sure as the call; a member that is no test gives none.</summary>
    [Fact]
    public void ATest_TestsEachMemberItCalls_AsSureAsTheCall()
    {
        var linked = Link(
            File("lib.t", [Member("lib.Run", 0) with { Scope = "lib" }, Member("lib.Two", 0) with { Scope = "lib" }], scopes: [Open("lib")]),
            File("lib2.t", [Member("lib2.Two", 0) with { Scope = "lib2" }], scopes: [Open("lib2")]),
            File("test.t", [Member("Checks", 0) with { Test = true }, Member("Helper", 0)],
                [Call("Checks", "Run", 0), Call("Checks", "Two", 0) with { Line = 2 }, Call("Helper", "Run", 0) with { Line = 3 }],
                imports: [Import(CodeImportForms.Scope, "lib") with { Show = ["Run"] }]));

        EdgeAssert.Held(new CodeEdge("t:Checks", "t:lib.Run", CodeEdgeKinds.Tests, 1, CodeConfidences.Unique), linked);
        EdgeAssert.Held(new CodeEdge("t:Checks", "t:lib.Two", CodeEdgeKinds.Tests, 2, CodeConfidences.Doubted), linked);
        EdgeAssert.Held(new CodeEdge("t:Checks", "t:lib2.Two", CodeEdgeKinds.Tests, 2, CodeConfidences.Doubted), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge.From == "t:Helper" && edge.Kind == CodeEdgeKinds.Tests);
    }

    /// <summary>
    /// Every declaration is contained by its parent node, or its file; a type of several parts is one symbol naming each
    /// file, and its members of either part are found through it; every file is a symbol, read or not.
    /// </summary>
    [Fact]
    public void ContainsEdges_Symbols_AndATypeOfSeveralParts()
    {
        var linked = Link(
            File("p1.t", [Type("app.P"), Member("app.P.One", 0) with { Parent = "t:app.P" }], scopes: [Open("app")]),
            File("p2.t", [Type("app.P"), Member("app.P.Two", 0) with { Parent = "t:app.P" }], [Call("app.P.Two", "One", 0, Named("P"))], [Open("app")]),
            new CodeGraphFile("logo.png", null, null));

        EdgeAssert.Held(Edge("file:p1.t", "t:app.P", CodeEdgeKinds.Contains, CodeConfidences.Exact), linked);
        EdgeAssert.Held(Edge("t:app.P", "t:app.P.Two", CodeEdgeKinds.Contains, CodeConfidences.Exact), linked);
        EdgeAssert.Held(Edge("t:app.P.Two", "t:app.P.One", CodeEdgeKinds.Calls, CodeConfidences.Exact), linked);
        Assert.Equal(["p1.t", "p2.t"], Assert.Single(linked.Symbols, symbol => symbol.Id == "t:app.P").Paths);
        Assert.Contains(new CodeGraphSymbol("file:logo.png", CodeNodeKinds.File, ["logo.png"]), linked.Symbols, SymbolComparer.Instance);
        Assert.Equal(linked.Edges.Count, linked.Edges.Distinct().Count());
    }

    /// <summary>
    /// The extracts keep names and not targets: a file that changes to declare a name binds every caller of it in files
    /// that did not change and import what it declares, the next time the tree is linked.
    /// </summary>
    [Fact]
    public void AChangedFilesNewName_BindsAnUnchangedCaller_WhenLinkedAgain()
    {
        var caller = File("caller.t", [Member("Go", 0)], [Call("Go", "Fresh", 0)], imports: [Import(CodeImportForms.Scope, "lib")]);

        var before = Link(caller, File("callee.t", [Member("lib.Old", 0) with { Scope = "lib" }], scopes: [Open("lib")]));
        var after = Link(caller, File("callee.t", [Member("lib.Fresh", 0) with { Scope = "lib" }], scopes: [Open("lib")]));

        Assert.Equal(1, before.External["t:Go"]);
        EdgeAssert.Held(Edge("t:Go", "t:lib.Fresh", CodeEdgeKinds.Calls, CodeConfidences.Unique), after);
        Assert.Empty(after.External);
    }

    /// <summary>
    /// A qualifier that names no container, by its qualified name or as a reference finds a name, falls back to every
    /// container whose qualified name ends with it - at a name's boundary, never inside one.
    /// </summary>
    [Fact]
    public void AQualifierNamingNoContainer_IsEveryOneEndingWithIt_AtANamesBoundary()
    {
        var linked = Link(
            File("a.t", [Type("deep.inner.Box"), Member("deep.inner.Box.Open", 0)], scopes: [Open("deep.inner")]),
            File("b.t", [Type("deep.inner.MyBox"), Member("deep.inner.MyBox.Open", 0)], scopes: [Open("deep.inner")]),
            File("use.t", [Member("Go", 0)], [Call("Go", "Open", 0, Named("inner.Box")), Call("Go", "Open", 0, Named("yBox")) with { Line = 2 }]));

        EdgeAssert.Held(Edge("t:Go", "t:deep.inner.Box.Open", CodeEdgeKinds.Calls, CodeConfidences.Exact), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge is { From: "t:Go", To: "t:deep.inner.MyBox.Open" });
        Assert.Equal(1, linked.External["t:Go"]);
    }

    /// <summary>Bases that name each other and scopes that hold each other end every look: a name is found through them, or counted external.</summary>
    [Fact]
    public void BasesAndScopesInACycle_EndEveryLook()
    {
        var linked = Link(
            File("a.t", [Type("A"), Member("A.Go", 0) with { Parent = "t:A" }, Type("B"), Member("B.OnB", 0), Type("C"), Member("C.Run", 0), Type("I"), Member("I.Run", 0)],
                [
                    Ref("A", CodeEdgeKinds.Inherits, "B"),
                    Ref("B", CodeEdgeKinds.Inherits, "A"),
                    Ref("C", CodeEdgeKinds.Implements, "I"),
                    Ref("I", CodeEdgeKinds.Inherits, "C"),
                    Call("A.Go", "OnB", 0),
                    Call("A.Go", "Missing", 0) with { Line = 2 },
                    Call("A.Go", "Missing", 0, new ExtractQualifier(CodeQualifierKinds.This)) with { Line = 3 },
                ]),
            File("s.t", [Member("x.InX", 0), Member("y.InY", 0)], [Call("x.InX", "InY", 0), Call("x.InX", "Nowhere", 0) with { Line = 2 }],
                [new ExtractScope("x", Open: true) { Parent = "y" }, new ExtractScope("y", Open: true) { Parent = "x" }]));

        EdgeAssert.Held(Edge("t:A.Go", "t:B.OnB", CodeEdgeKinds.Calls, CodeConfidences.Exact), linked);
        Assert.Equal(2, linked.External["t:A.Go"]);
        EdgeAssert.Held(Edge("t:x.InX", "t:y.InY", CodeEdgeKinds.Calls, CodeConfidences.Exact), linked);
        Assert.Equal(1, linked.External["t:x.InX"]);

        // A type is never an interface of its own, though its bases lead back to it.
        EdgeAssert.Held(Edge("t:I.Run", "t:C.Run", CodeEdgeKinds.Dispatches, CodeConfidences.Unique), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge.Kind == CodeEdgeKinds.Dispatches && edge.From == edge.To);
    }

    /// <summary>
    /// Every declaration of a name is an edge to each, however many; an import by a path's ending is an edge to each file
    /// it names, however many - none counted anywhere, none dropped.
    /// </summary>
    [Fact]
    public void EveryCandidate_IsAnEdge_AndAnEndingIsAnImportOfEachFileItNames()
    {
        var five = Enumerable.Range(1, 5).Select(at => File($"f{at}/five.h", [Member($"f{at}.Five", 0) with { Scope = $"f{at}" }], scopes: [Open($"f{at}")]));
        var many = Enumerable.Range(1, 40).Select(at => File($"s{at}/many.h", []));
        var linked = Link([
            .. five,
            .. many,
            File("use.t", [Member("Go", 0)], [Call("Go", "Five", 0)], imports: [Import(CodeImportForms.Ending, "five.h"), Import(CodeImportForms.Ending, "many.h") with { Line = 2 }]),
        ]);

        Assert.Equal(5, linked.Edges.Count(edge => edge is { From: "t:Go", Kind: CodeEdgeKinds.Calls, Confidence: CodeConfidences.Candidates }));
        Assert.Equal(5, linked.Edges.Count(edge => edge is { From: "file:use.t", Kind: CodeEdgeKinds.Imports, Line: 1, Confidence: CodeConfidences.Candidates }));
        Assert.Equal(
            [.. Enumerable.Range(1, 40).Select(at => $"file:s{at}/many.h").Order(StringComparer.Ordinal)],
            linked.Edges.Where(edge => edge is { From: "file:use.t", Kind: CodeEdgeKinds.Imports, Line: 2, Confidence: CodeConfidences.Candidates }).Select(edge => edge.To).Order(StringComparer.Ordinal));
        Assert.Empty(linked.External);
    }

    /// <summary>
    /// A mixin is a base, an edge of its own, whose members are found through it; an override reaches the base's member of
    /// its name and arity; a project reference reaches a project and nothing else.
    /// </summary>
    [Fact]
    public void MixinsOverridesAndProjectReferences_ReachWhatTheyName()
    {
        var linked = Link(
            File("a.t",
                [Type("M"), Member("M.FromMixin", 0), Type("C"), Member("C.Run", 0), Member("C.Go", 0) with { Parent = "t:C" }, Type("D"), Member("D.Run", 0) with { Parent = "t:D" }],
                [
                    Ref("C", CodeEdgeKinds.MixesIn, "M"),
                    Ref("D", CodeEdgeKinds.Inherits, "C"),
                    Call("C.Go", "FromMixin", 0),
                    new ExtractReference("t:D.Run", CodeEdgeKinds.Overrides, "Run", 2) { Arity = 0, Qualifier = new ExtractQualifier(CodeQualifierKinds.Base) },
                ]),
            File("app.proj", [new ExtractNode("t:app", CodeNodeKinds.Project, "app", "app", 1, 1, "app"), Type("lib")], [Ref("app", CodeEdgeKinds.ProjectReference, "lib")]),
            File("lib.proj", [new ExtractNode("t:libproject", CodeNodeKinds.Project, "lib", "lib", 1, 1, "lib")]));

        EdgeAssert.Held(Edge("t:C", "t:M", CodeEdgeKinds.MixesIn, CodeConfidences.Unique), linked);
        EdgeAssert.Held(Edge("t:C.Go", "t:M.FromMixin", CodeEdgeKinds.Calls, CodeConfidences.Exact), linked);
        EdgeAssert.Held(new CodeEdge("t:D.Run", "t:C.Run", CodeEdgeKinds.Overrides, 2, CodeConfidences.Exact), linked);
        EdgeAssert.Held(Edge("t:app", "t:libproject", CodeEdgeKinds.ProjectReference, CodeConfidences.Unique), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge is { From: "t:app", To: "t:lib" });
    }

    /// <summary>
    /// An interface's member dispatches, for a type that does not declare it, to its nearest base's member - never to the
    /// interface's own - and to a derived type's own.
    /// </summary>
    [Fact]
    public void AnInterfacesMember_DispatchesThroughABasesMember()
    {
        var linked = Link(File("a.t",
            [Type("I"), Member("I.Run", 0), Type("B"), Member("B.Run", 0), Type("C"), Type("D"), Member("D.Run", 0)],
            [Ref("C", CodeEdgeKinds.Implements, "I"), Ref("C", CodeEdgeKinds.Inherits, "B"), Ref("D", CodeEdgeKinds.Inherits, "C")]));

        EdgeAssert.Held(Edge("t:I.Run", "t:B.Run", CodeEdgeKinds.Dispatches, CodeConfidences.Unique), linked);
        EdgeAssert.Held(Edge("t:I.Run", "t:D.Run", CodeEdgeKinds.Dispatches, CodeConfidences.Unique), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge is { Kind: CodeEdgeKinds.Dispatches, To: "t:I.Run" });
    }

    /// <summary>
    /// The dispatches of a chain of types of any length - the first implementing an interface and answering its member, each
    /// other deriving the one before - are each type's, each to the first type's member, made in work linear in the chain:
    /// what a type implements and what answers a member for it are made once from its direct base's own and read through
    /// whole, never by a walk up every base from every type (<see cref="LinearWork.Holds"/>), and no chain is too long for
    /// a thread's stack.
    /// </summary>
    [Fact]
    public void TheDispatchesOfAChainOfTypes_AreMadeFromEachTypesDirectBase_InWorkLinearInTheChain()
    {
        static CodeGraphLinked Chain(int deep)
            => Link(File("a.t",
                [Type("I"), Member("I.Run", 0), Type("T0"), Member("T0.Run", 0), .. Enumerable.Range(1, deep).Select(at => Type($"T{at}"))],
                [Ref("T0", CodeEdgeKinds.Implements, "I"), .. Enumerable.Range(1, deep).Select(at => Ref($"T{at}", CodeEdgeKinds.Inherits, $"T{at - 1}"))]));

        LinearWork.Holds(deep => () => Chain(deep), 200, "the dispatches of a chain of types");

        const int Deep = 5_000;
        var linked = Chain(Deep);

        // One edge, given by every type of the chain: the first type's own part and the last's alike.
        var dispatches = Assert.Single(linked.Edges, edge => edge.Kind == CodeEdgeKinds.Dispatches);
        Assert.Equal(("t:I.Run", "t:T0.Run", CodeConfidences.Unique), (dispatches.From, dispatches.To, dispatches.Confidence));

        foreach (var type in (string[])["t:T0", "t:T1", $"t:T{Deep}"])
        {
            Assert.Equal([dispatches], linked.Memory!.Output.Of(new OutputOwner(OutputOwner.Dispatches, type))!.Edges);
        }
    }

    /// <summary>A global import by a relative path is read from the file that makes it, whichever file it is looked in from.</summary>
    [Fact]
    public void AGlobalRelativeImport_IsReadFromTheFileThatMakesIt()
    {
        var linked = Link(
            File("cfg/usings.t", [], imports: [Import(CodeImportForms.Relative, "../lib/tool.t") with { Global = true }]),
            File("lib/tool.t", [new ExtractNode("t:lib/Tool", CodeNodeKinds.Type, "Tool", "Tool", 1, 1, "Tool")]),
            File("other/tool.t", [new ExtractNode("t:other/Tool", CodeNodeKinds.Type, "Tool", "Tool", 1, 1, "Tool")]),
            File("deep/dir/use.t", [Member("Go", 0)], [Ref("Go", CodeEdgeKinds.References, "Tool")]));

        EdgeAssert.Held(Edge("t:Go", "t:lib/Tool", CodeEdgeKinds.References, CodeConfidences.Unique), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge is { From: "t:Go", To: "t:other/Tool" });
        EdgeAssert.Held(Edge("file:cfg/usings.t", "file:lib/tool.t", CodeEdgeKinds.Imports, CodeConfidences.Exact), linked);
    }

    /// <summary>
    /// Address roots are tried the longest prefix first, and two of one prefix in one order - their files' paths' - whatever
    /// order the files that declare them come in.
    /// </summary>
    [Fact]
    public void AddressRoots_AreTriedLongestFirst_AndTwoAlikeInOneOrder()
    {
        CodeGraphFile Root(string path, string prefix, string directory)
            => File(path, []) with { Extract = new FileExtract([]) { AddressRoots = [new(prefix, directory)] } };

        CodeGraphFile[] files =
        [
            Root("one.t", "pkg:", "one"),
            Root("two.t", "pkg:", "two"),
            Root("sub.t", "pkg:sub/", "three"),
            File("one/x.t", []),
            File("two/x.t", []),
            File("three/y.t", []),
            File("one/sub/y.t", []),
            File("use.t", [], imports: [Import(CodeImportForms.Address, "pkg:x.t"), Import(CodeImportForms.Address, "pkg:sub/y.t") with { Line = 2 }]),
        ];

        foreach (var order in new CodeGraphFile[][] { files, [.. Enumerable.Reverse(files)] })
        {
            var linked = Link(order);

            EdgeAssert.Held(new CodeEdge("file:use.t", "file:one/x.t", CodeEdgeKinds.Imports, 1, CodeConfidences.Exact), linked);
            EdgeAssert.Held(new CodeEdge("file:use.t", "file:three/y.t", CodeEdgeKinds.Imports, 2, CodeConfidences.Exact), linked);
            Assert.Equal(2, linked.Edges.Count(edge => edge is { From: "file:use.t", Kind: CodeEdgeKinds.Imports }));
        }
    }

    /// <summary>
    /// A whole address root stands for its address alone - none longer, none it begins - and is a file's; roots of one
    /// prefix are tried in the order their file declares them until one names a file the tree holds, a root that names a
    /// directory or a file it does not hold passed over.
    /// </summary>
    [Fact]
    public void AWholeAddressRoot_StandsForItsAddressAlone_AndRootsAreTriedUntilOneNamesAFile()
    {
        var linked = Link(
            File("pkg.t", []) with
            {
                Extract = new FileExtract([])
                {
                    AddressRoots = [new("pkg", "src/missing.t") { Whole = true }, new("pkg", "src") { Whole = true }, new("pkg", "src/main.t") { Whole = true }, new("pkg", "dist/main.t") { Whole = true }],
                },
            },
            File("src/main.t", []),
            File("dist/main.t", []),
            File("use.t", [], imports: [Import(CodeImportForms.Address, "pkg"), Import(CodeImportForms.Address, "pkg/main.t") with { Line = 2 }, Import(CodeImportForms.Address, "pkgs") with { Line = 3 }]));

        Assert.Equal(
            [new CodeEdge("file:use.t", "file:src/main.t", CodeEdgeKinds.Imports, 1, CodeConfidences.Exact)],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports));
    }

    /// <summary>
    /// A name a declaration is exported by besides its own is what an import of its file by that name finds - by a prefix
    /// or by what it shows, as exact or as sure as its own name would be - and nothing else: its own file, a file that
    /// imports it by no such name, and a reference of that name nowhere imported find nothing by it.
    /// </summary>
    [Fact]
    public void ANameADeclarationIsExportedBy_IsWhatAnImportOfItsFileFindsByIt()
    {
        // Its own name kept to its file's scope: an importer by an export's name still finds it.
        var shape = File("shape.t", [Member("Make", 0) with { Exports = ["default", "build"], SeenIn = "shape" }, Member("Self", 0)], [Call("Self", "default", 0) with { From = "t:Self" }], [Open("shape")]);
        var linked = Link(
            shape,
            File("prefixed.t", [Member("Go", 0)], [Call("Go", "default", 0, Prefix("S"))], imports: [Import(CodeImportForms.Relative, "shape.t") with { Prefix = "S", Show = ["default"] }]),
            File("shown.t", [Member("Go2", 0)], [Call("Go2", "build", 0)], imports: [Import(CodeImportForms.Relative, "shape.t") with { Show = ["build"] }]),
            File("none.t", [Member("Go3", 0)], [Call("Go3", "build", 0)]));

        EdgeAssert.Held(Edge("t:Go", "t:Make", CodeEdgeKinds.Calls, CodeConfidences.Exact), linked);
        EdgeAssert.Held(Edge("t:Go2", "t:Make", CodeEdgeKinds.Calls, CodeConfidences.Unique), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge.From is "t:Self" or "t:Go3" && edge.Kind == CodeEdgeKinds.Calls);

        // By its own name, kept to its scope, no importer finds it.
        var own = Link(shape, File("own.t", [Member("Go4", 0)], [Call("Go4", "Make", 0)], imports: [Import(CodeImportForms.Relative, "shape.t") with { Show = ["Make"] }]));

        Assert.DoesNotContain(own.Edges, edge => edge is { From: "t:Go4", Kind: CodeEdgeKinds.Calls });
    }

    /// <summary>
    /// A local address root gives its meaning to the addresses its own file's directory's files import alone, before any
    /// root that is every file's, the nearest file's first - whatever prefix a farther one's is - and a file in no such
    /// directory is given none by it.
    /// </summary>
    [Fact]
    public void ALocalAddressRoot_IsItsDirectorysFilesAlone_TheNearestFirst_BeforeEveryFilesRoot()
    {
        CodeGraphFile Roots(string path, params ExtractAddressRoot[] roots) => File(path, []) with { Extract = new FileExtract([]) { AddressRoots = roots } };

        var linked = Link(
            Roots("pkg.t", new ExtractAddressRoot("@x/", "global")),
            Roots("apps/cfg.t", new ExtractAddressRoot("@x/", "outer") { Local = true }, new ExtractAddressRoot("@x/deep/", "deeper") { Local = true }),
            Roots("apps/in/cfg.t", new ExtractAddressRoot("@x/", "near") { Local = true }),
            File("global/y.t", []),
            File("apps/outer/y.t", []),
            File("apps/outer/z.t", []),
            File("apps/in/near/y.t", []),
            File("apps/deeper/w.t", []),
            File("apps/in/use.t", [], imports: [Import(CodeImportForms.Address, "@x/y.t"), Import(CodeImportForms.Address, "@x/z.t") with { Line = 2 }, Import(CodeImportForms.Address, "@x/deep/w.t") with { Line = 3 }]),
            File("apps/use.t", [], imports: [Import(CodeImportForms.Address, "@x/y.t")]),
            File("other/use.t", [], imports: [Import(CodeImportForms.Address, "@x/y.t")]));

        Assert.Equal(
            [
                ("file:apps/in/use.t", "file:apps/deeper/w.t", 3), ("file:apps/in/use.t", "file:apps/in/near/y.t", 1), ("file:apps/in/use.t", "file:apps/outer/z.t", 2),
                ("file:apps/use.t", "file:apps/outer/y.t", 1), ("file:other/use.t", "file:global/y.t", 1),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).Select(edge => (edge.From, edge.To, edge.Line)).Order());
    }

    /// <summary>
    /// A local address root of a file at the tree's own root gives its meaning to the addresses that begin with its prefix
    /// alone: an address shorter than the prefix, or another, is given nothing by it - the root's directory, whose path is
    /// empty, is never read as the end of its prefix - and one it begins is given the file under it.
    /// </summary>
    [Fact]
    public void ALocalAddressRootAtTheTreesRoot_GivesOnlyTheAddressesItsPrefixBegins()
    {
        var linked = Link(
            File("map.t", []) with { Extract = new FileExtract([]) { AddressRoots = [new ExtractAddressRoot("pkg:", "lib") { Local = true }] } },
            File("lib/x.t", []),
            File("use.t", [], imports: [Import(CodeImportForms.Address, "x"), Import(CodeImportForms.Address, "pkg:x.t") with { Line = 2 }, Import(CodeImportForms.Address, "other:x.t") with { Line = 3 }]));

        Assert.Equal(
            [("file:use.t", "file:lib/x.t", 2)],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).Select(edge => (edge.From, edge.To, edge.Line)).Order());
    }

    /// <summary>
    /// A concrete type another implements still answers its interface's member; the type implementing it in turn answers
    /// both, and so does a type mixing it in; and the member of an interface reaches every type implementing one that extends
    /// it - never an interface's own.
    /// </summary>
    [Fact]
    public void Dispatch_ReachesThroughImplementedTypes_AndExtendedInterfaces()
    {
        var linked = Link(File("a.t",
            [Type("Repo"), Member("Repo.Run", 0), Type("Impl"), Member("Impl.Run", 0), Type("Mock"), Member("Mock.Run", 0), Type("Mixed"), Member("Mixed.Run", 0), Type("IA"), Member("IA.Go", 0), Type("IB"), Type("C"), Member("C.Go", 0)],
            [Ref("Impl", CodeEdgeKinds.Implements, "Repo"), Ref("Mock", CodeEdgeKinds.Implements, "Impl"), Ref("Mixed", CodeEdgeKinds.MixesIn, "Impl"), Ref("IB", CodeEdgeKinds.Inherits, "IA"), Ref("C", CodeEdgeKinds.Implements, "IB")]));

        EdgeAssert.Held(Edge("t:Repo.Run", "t:Impl.Run", CodeEdgeKinds.Dispatches, CodeConfidences.Unique), linked);
        EdgeAssert.Held(Edge("t:Repo.Run", "t:Mock.Run", CodeEdgeKinds.Dispatches, CodeConfidences.Unique), linked);
        EdgeAssert.Held(Edge("t:Impl.Run", "t:Mock.Run", CodeEdgeKinds.Dispatches, CodeConfidences.Unique), linked);
        EdgeAssert.Held(Edge("t:Repo.Run", "t:Mixed.Run", CodeEdgeKinds.Dispatches, CodeConfidences.Unique), linked);
        EdgeAssert.Held(Edge("t:IA.Go", "t:C.Go", CodeEdgeKinds.Dispatches, CodeConfidences.Unique), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge.Kind == CodeEdgeKinds.Dispatches && edge.To is "t:Repo.Run" or "t:IA.Go");
    }

    /// <summary>
    /// A dispatch is as sure as the least sure edge on its way: a type that inherits one of two types of a name, one of
    /// which implements an interface exactly, answers that interface's member only as one of the candidates; a member
    /// found up a base of two of a name answers as one of them; and two bases it inherits that answer alike each answer as
    /// one.
    /// </summary>
    [Fact]
    public void ADispatch_IsAsSureAsTheLeastSureEdgeOnItsWay()
    {
        var linked = Link(File("a.t",
            [
                Type("n.Repo"), Member("n.Repo.Run", 0), Type("n.Impl"), Member("n.Impl.Run", 0), Type("x.Impl"), Type("m.Mock"), Member("m.Mock.Run", 0),
                Type("n.T"), Type("p.Base"), Member("p.Base.Run", 0), Type("r.Base"),
                Type("n.U"), Type("n.A"), Member("n.A.Run", 0), Type("n.B"), Member("n.B.Run", 0),
            ],
            [
                Ref("n.Impl", CodeEdgeKinds.Implements, "Repo"), Ref("m.Mock", CodeEdgeKinds.Inherits, "Impl"),
                Ref("n.T", CodeEdgeKinds.Implements, "Repo"), Ref("n.T", CodeEdgeKinds.Inherits, "Base"),
                Ref("n.U", CodeEdgeKinds.Implements, "Repo"), Ref("n.U", CodeEdgeKinds.Inherits, "A"), Ref("n.U", CodeEdgeKinds.Inherits, "B"),
            ]));

        EdgeAssert.Held(Edge("t:n.Impl", "t:n.Repo", CodeEdgeKinds.Implements, CodeConfidences.Exact), linked);
        EdgeAssert.Held(Edge("t:m.Mock", "t:n.Impl", CodeEdgeKinds.Inherits, CodeConfidences.Candidates), linked);
        EdgeAssert.Held(Edge("t:n.Repo.Run", "t:n.Impl.Run", CodeEdgeKinds.Dispatches, CodeConfidences.Exact), linked);
        Assert.Equal(CodeConfidences.Candidates, Assert.Single(linked.Edges, edge => edge is { Kind: CodeEdgeKinds.Dispatches, To: "t:m.Mock.Run" }).Confidence);

        EdgeAssert.Held(Edge("t:n.T", "t:p.Base", CodeEdgeKinds.Inherits, CodeConfidences.Candidates), linked);
        Assert.Equal(CodeConfidences.Candidates, Assert.Single(linked.Edges, edge => edge is { Kind: CodeEdgeKinds.Dispatches, To: "t:p.Base.Run" }).Confidence);

        EdgeAssert.Held(Edge("t:n.U", "t:n.A", CodeEdgeKinds.Inherits, CodeConfidences.Exact), linked);
        Assert.Equal(CodeConfidences.Candidates, Assert.Single(linked.Edges, edge => edge is { Kind: CodeEdgeKinds.Dispatches, To: "t:n.A.Run" }).Confidence);
        Assert.Equal(CodeConfidences.Candidates, Assert.Single(linked.Edges, edge => edge is { Kind: CodeEdgeKinds.Dispatches, To: "t:n.B.Run" }).Confidence);
    }

    /// <summary>
    /// Of two ways up to an interface, the surer decides, though the less sure one is found first: a nearer base that
    /// implements one of two interfaces of a name, and a farther one that implements it in its own scope.
    /// </summary>
    [Fact]
    public void ADispatch_TakesTheSurestWayUp_ThoughALessSureOneIsFoundFirst()
    {
        var linked = Link(File("a.t",
            [Type("b.T"), Member("b.T.Run", 0), Type("b.B1"), Type("b.B2"), Type("s.I"), Member("s.I.Run", 0), Type("s.B3"), Type("u.I")],
            [
                Ref("b.T", CodeEdgeKinds.Inherits, "B1"), Ref("b.T", CodeEdgeKinds.Inherits, "B2"),
                Ref("b.B1", CodeEdgeKinds.Implements, "I"), Ref("b.B2", CodeEdgeKinds.Inherits, "B3"), Ref("s.B3", CodeEdgeKinds.Implements, "I"),
            ]));

        EdgeAssert.Held(Edge("t:b.B1", "t:s.I", CodeEdgeKinds.Implements, CodeConfidences.Candidates), linked);
        EdgeAssert.Held(Edge("t:b.B2", "t:s.B3", CodeEdgeKinds.Inherits, CodeConfidences.Unique), linked);
        Assert.Equal(CodeConfidences.Unique, Assert.Single(linked.Edges, edge => edge is { Kind: CodeEdgeKinds.Dispatches, From: "t:s.I.Run" }).Confidence);
    }

    /// <summary>
    /// An interface that extends another by an implements edge is no type that answers it: its member, which has no body,
    /// answers nothing; and the type implementing it answers both - the other's member once, as sure as the less sure of
    /// the two edges up to it.
    /// </summary>
    [Fact]
    public void AnInterfaceExtendedByImplements_AnswersNothing_AndItsImplementerAnswersBothOnce()
    {
        var linked = Link(File("a.t",
            [Type("p.IA"), Member("p.IA.Go", 0), Type("q.IB"), Member("q.IB.Go", 0) with { Prototype = true }, Type("q.C"), Member("q.C.Go", 0)],
            [Ref("q.IB", CodeEdgeKinds.Implements, "IA"), Ref("q.C", CodeEdgeKinds.Implements, "IB")]));

        EdgeAssert.Held(Edge("t:q.IB", "t:p.IA", CodeEdgeKinds.Implements, CodeConfidences.Unique), linked);
        EdgeAssert.Held(Edge("t:q.C", "t:q.IB", CodeEdgeKinds.Implements, CodeConfidences.Exact), linked);
        Assert.Equal(CodeConfidences.Unique, Assert.Single(linked.Edges, edge => edge is { Kind: CodeEdgeKinds.Dispatches, From: "t:p.IA.Go" }).Confidence);
        EdgeAssert.Held(Edge("t:p.IA.Go", "t:q.C.Go", CodeEdgeKinds.Dispatches, CodeConfidences.Unique), linked);
        EdgeAssert.Held(Edge("t:q.IB.Go", "t:q.C.Go", CodeEdgeKinds.Dispatches, CodeConfidences.Exact), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge is { Kind: CodeEdgeKinds.Dispatches, To: "t:q.IB.Go" });
    }

    /// <summary>
    /// An edge found two ways - a call through an import's prefix and the same call through the import itself - is listed
    /// once, as sure as its surest finding, whichever is found first.
    /// </summary>
    [Fact]
    public void AnEdgeFoundTwoWays_IsListedOnce_AsSureAsItsSurestFinding()
    {
        ExtractReference[] plain = [Call("Go", "f", 0)];
        ExtractReference[] prefixed = [Call("Go", "f", 0, new ExtractQualifier(CodeQualifierKinds.Prefix, "l"))];

        foreach (var calls in new[] { plain.Concat(prefixed), prefixed.Concat(plain) })
        {
            var linked = Link(
                File("lib.t", [Member("f", 0)]),
                File("main.t", [Member("Go", 0)], [.. calls], imports: [Import(CodeImportForms.Relative, "lib.t"), Import(CodeImportForms.Relative, "lib.t") with { Prefix = "l" }]));

            Assert.Equal(CodeConfidences.Exact, Assert.Single(linked.Edges, edge => edge is { Kind: CodeEdgeKinds.Calls, From: "t:Go", To: "t:f" }).Confidence);
        }
    }

    /// <summary>
    /// A container a base reference looked for before every base was found is looked for again after: a qualifier its type
    /// holds through a base is found there, exact, and not as every container of that name the repository declares.
    /// </summary>
    [Fact]
    public void AContainerLookedForBeforeEveryBaseWasFound_IsLookedForAgainAfter()
    {
        var linked = Link(File("a.t",
            [Type("Base"), Type("Base.Inner"), Member("Base.Inner.Run", 0), Type("Other"), Type("Other.Inner"), Member("Other.Inner.Run", 0), Type("X"), Type("X.Y"), Member("X.Go", 0)],
            [
                Ref("X.Y", CodeEdgeKinds.Inherits, "Marker") with { Qualifier = Named("Inner") },
                Ref("X", CodeEdgeKinds.Inherits, "Base"),
                Call("X.Go", "Run", 0, Named("Inner")),
            ]));

        EdgeAssert.Held(Edge("t:X.Go", "t:Base.Inner.Run", CodeEdgeKinds.Calls, CodeConfidences.Exact), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge is { From: "t:X.Go", To: "t:Other.Inner.Run" });
    }

    /// <summary>
    /// A link made again after any one file of a tree changed, came or went is the whole link of the tree as it stands - in
    /// every edge, node and count, in order - whatever the change touched: a name, a base, a value's type, an extension, a
    /// scope's parent or whether it is closed, an import by scope, path or address, what every file imports, an address root;
    /// and so is a link made again from one made again.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_IsTheWholeLinkOfTheTreeAsItStands_WhateverOneFileChanged()
    {
        var world = World();

        foreach (var (path, versions) in Versions())
        {
            foreach (var version in versions.Append(null))
            {
                var after = Replaced(world, path, version);

                var forth = MadeAgain(CodeGraphLinker.Link(world, TreeRoots.Any), after);
                MadeAgain(CodeGraphLinker.Link(after, TreeRoots.Any), world);
                MadeAgain(forth, world);
            }
        }
    }

    /// <summary>
    /// What a project's own code reaches is used by the project, exactly, each once and only where the graph holds it, at the
    /// project's first line - by its file where nothing read a project of it - and a link made again as that moves, or as what
    /// it reaches comes and goes, is the whole link of the tree as it stands.
    /// </summary>
    [Fact]
    public void WhatAProjectsOwnCodeReaches_IsUsedByTheProject_AndFollowedByALinkMadeAgain()
    {
        var project = new ExtractNode("t:Shop", CodeNodeKinds.Project, "Shop", "Shop", 1, 1, "Shop");
        CodeGraphFile Building(params string[] reaches) => new("Shop.t", "t", Extract([project]) with { Built = new ExtractBuilt("t", reaches, []) });
        CodeGraphFile Cart(params string[] members) => File("cart.t", [Type("Cart"), .. members.Select(name => Member($"Cart.{name}", 0))]);
        string[] Used(CodeGraphLinked linked) => [.. linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Uses).Select(edge => $"{edge.From} {edge.To} {edge.Line} {edge.Confidence}")];

        var first = CodeGraphLinker.Link([Building("t:Cart.Add", "t:Cart.Sum"), Cart("Add")], TreeRoots.Any);

        Assert.Equal([$"t:Shop t:Cart.Add 1 {CodeConfidences.Exact}"], Used(first));

        var came = MadeAgain(first, [Building("t:Cart.Add", "t:Cart.Sum"), Cart("Add", "Sum")]);

        Assert.Equal([$"t:Shop t:Cart.Add 1 {CodeConfidences.Exact}", $"t:Shop t:Cart.Sum 1 {CodeConfidences.Exact}"], Used(came));

        var moved = MadeAgain(came, [Building("t:Cart.Sum"), Cart("Add", "Sum")]);

        Assert.Equal([$"t:Shop t:Cart.Sum 1 {CodeConfidences.Exact}"], Used(moved));
        Assert.Empty(Used(MadeAgain(moved, [File("Shop.t", [project]), Cart("Add", "Sum")])));

        var unread = new CodeGraphFile("Shop.t", "t", Extract([]) with { Built = new ExtractBuilt("t", ["t:Cart.Sum"], []) });

        Assert.Equal([$"{CodeGraphIds.FileId("Shop.t")} t:Cart.Sum 1 {CodeConfidences.Exact}"], Used(MadeAgain(moved, [unread, Cart("Add", "Sum")])));
    }

    /// <summary>
    /// Over trees made at random - scopes open and closed with their parents, namespaces, imports of every form with
    /// prefixes and filters - one named from the roots another file gives as a runner's configuration among them, those roots
    /// come, gone and changed - global and directory imports, address roots, partial and nested types and their bases, values
    /// and their types, extensions, members' modifiers, every kind of qualifier and of reference, uses among them, data of
    /// every kind - keys, elements, rules - parts and literals, files that bind a value's members as C# does - and one small
    /// change of one file at a time made at random - a value's type, what a member extends, its modifiers, what it takes,
    /// a scope's parent or whether it is closed, an import or one of its fields,
    /// an address root, a base, a type's qualified name or id, a declaration or a namespace come or gone, lines moved, a
    /// language, a file come, gone or made anew - each link made again from the one before is the whole link of the tree as
    /// it then stands.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_IsTheWholeLink_OverTreesAndChangesMadeAtRandom()
    {
        var random = new Random(20_23);

        for (var round = 0; round < 80; round++)
        {
            var tree = Enumerable.Range(0, 9).Select(_ => RandomFile(random)).DistinctBy(file => file.Path).ToArray();
            var linked = CodeGraphLinker.Link(tree, TreeRoots.Any);

            for (var change = 0; change < 30; change++)
            {
                var after = Changed(random, tree);
                (tree, linked) = (after, MadeAgain(linked, after));
            }
        }
    }

    /// <summary>
    /// A link made again places the declarations of the files a change touched alone - come or changed - and keeps every
    /// other file's share of its tables as the link it is made from left it: in a tree of ten, twenty or thirty files whose
    /// every other file calls what the first declares, the first changed is the one file tabled and the one read into the
    /// link's tree, and the first gone is none, however many the tree holds - what it declared taken out of the tables either
    /// way, a change told apart from every file given by what is the very object given before - and each link is the whole link
    /// of its tree, the two made from one memory each, neither changing what the other reads. A whole link tables and reads each
    /// file.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_TablesTheFilesAChangeTouchedAlone_HoweverManyTheTreeHolds()
    {
        foreach (var size in (int[])[10, 20, 30])
        {
            CodeGraphFile[] tree = [File("f0.t", [Member("Run", 0)]), .. Enumerable.Range(1, size - 1).Select(at => File($"f{at}.t", [Member($"Go{at}", 0)], [Call($"Go{at}", "Run", 0)]))];
            var whole = CodeGraphLinker.Link(tree, TreeRoots.Any);

            var changed = MadeAgain(whole, [File("f0.t", [Member("Stop", 0)]), .. tree[1..]]);
            var gone = MadeAgain(whole, tree[1..]);

            Assert.Equal(size - 1, whole.Edges.Count(edge => edge is { Kind: CodeEdgeKinds.Calls, To: "t:Run" }));
            Assert.Equal((size, 1, 0), (whole.Tabled, changed.Tabled, gone.Tabled));
            Assert.Equal((size, 1, 0), (whole.Placed, changed.Placed, gone.Placed));
        }
    }

    /// <summary>
    /// The roots of the layout an import under one is found through are kept as units come and go, never made again of every
    /// unit (<c>LinkTables.LayoutRoots</c>): in trees of ten, twenty and thirty packages, each a unit standing at the tree's
    /// root, the file whose import is under a root changed, a package come and one gone each take as many steps at every size
    /// (each step counted, by <c>Work.Counted</c>), each link the whole link of its tree. Each search of a key's ordered list is
    /// counted as one operation (<c>Work.Operation</c>): the list of the files of one name - every package's - deepens with the
    /// packages, a step down each half, as every ordered set of the link does.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_FindsTheRootsOfTheLayoutInStepsOfItsChange_HoweverManyUnitsTheTreeHolds()
    {
        static CodeGraphFile Package(string directory) => new($"{directory}/init.t", "t", Extract([]) with { FolderUnit = true });
        static CodeGraphFile Use(string called)
        {
            var file = File("use.t", [Member("Go", 0)], [Call("Go", called, 0, Prefix("x"))], imports: [Import(CodeImportForms.Rooted, "x/run.t") with { Prefix = "x" }]);
            return file with { Extract = file.Extract! with { BoundWithin = true } };
        }

        List<long[]> steps = [];

        foreach (var size in (int[])[10, 20, 30])
        {
            CodeGraphFile[] packages = [.. Enumerable.Range(0, size).Select(at => Package($"p{at}"))];
            CodeGraphFile[] kept = [File("src/x/run.t", [Member("Run", 0), Member("Stop", 0)]), Package("src/x")];
            var whole = CodeGraphLinker.Link([Use("Run"), .. kept, .. packages], TreeRoots.Any);
            CodeGraphLinked? changed = null;
            CodeGraphLinked? came = null;
            CodeGraphLinked? gone = null;

            steps.Add(
            [
                DssHarness.Core.Work.Counted(() => changed = CodeGraphLinker.RelinkChange(whole, [Use("Stop")], [], TreeRoots.Any), operations: true),
                DssHarness.Core.Work.Counted(() => came = CodeGraphLinker.RelinkChange(whole, [Package("q")], [], TreeRoots.Any), operations: true),
                DssHarness.Core.Work.Counted(() => gone = CodeGraphLinker.RelinkChange(whole, [], ["p0/init.t"], TreeRoots.Any), operations: true),
            ]);

            Same(CodeGraphLinker.Link([Use("Stop"), .. kept, .. packages], TreeRoots.Any), changed!);
            Same(CodeGraphLinker.Link([Use("Run"), .. kept, .. packages, Package("q")], TreeRoots.Any), came!);
            Same(CodeGraphLinker.Link([Use("Run"), .. kept, .. packages[1..]], TreeRoots.Any), gone!);
        }

        Assert.Equal(steps[0], steps[1]);
        Assert.Equal(steps[0], steps[2]);
    }

    /// <summary>
    /// The ids a link's memory keeps are the tree's as it stands - each file's own and each id a file declares, with how
    /// many files hold it, as the whole link of the tree keeps them - however many changes came before: after ten, twenty or
    /// thirty links each made again from the one before, each renaming what one file declares and putting a file in place
    /// of another, the memory holds the two files' ids and the two declared now, and none a change took out. A memory that
    /// kept an id until a whole link would grow with the history of changes, not with the graph. An id a file of the tree
    /// declares all along is the one object the first link wrote, whichever file declares it now (<c>LinkMemory.Held</c>).
    /// </summary>
    [Fact]
    public void ALinkMadeAgainAndAgain_KeepsTheIdsOfTheTreeAsItStands_HoweverManyChangesCameBefore()
    {
        foreach (var changes in (int[])[10, 20, 30])
        {
            CodeGraphFile[] tree = [File("f0.t", [Member("Run0", 0)]), File("g0.t", [Member("Go", 0)], [Call("Go", "Run0", 0)])];
            var linked = CodeGraphLinker.Link(tree, TreeRoots.Any);
            var go = linked.Memory!.Held("t:Go");

            for (var change = 1; change <= changes; change++)
            {
                tree = [File("f0.t", [Member($"Run{change}", 0)]), File($"g{change}.t", [Member("Go", 0)], [Call("Go", $"Run{change}", 0)])];
                linked = MadeAgain(linked, tree);
                Assert.Equal(IdsHeld(CodeGraphLinker.Link(tree, TreeRoots.Any)), IdsHeld(linked));
            }

            Assert.Equal(["file:f0.t 1", $"file:g{changes}.t 1", "t:Go 1", $"t:Run{changes} 1"], IdsHeld(linked));
            Assert.NotNull(go);
            Assert.Same(go, linked.Memory!.Held("t:Go"));
            Assert.Null(linked.Memory.Held($"t:Run{changes - 1}"));
            Assert.Null(linked.Memory.Held($"file:g{changes - 1}.t"));
        }
    }

    /// <summary>
    /// A link made again looks at the references its change reaches alone - those of the files it touched, and those whose
    /// finding read what it altered or what moved among the bases, found by what they read - however many the tree holds: in
    /// trees of ten, twenty and thirty pairs of a type and one made from it that calls what the first declares, the first
    /// type's file changed, gone, or the file of the type made from it changed, looks at as many references whatever the size,
    /// each link the whole link of its tree; a whole link looks at more the more the tree holds.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_LooksAtTheReferencesItsChangeReaches_HoweverManyTheTreeHolds()
    {
        var (wholes, looked) = (new List<int>(), new List<(int Changed, int Gone, int Made)>());

        foreach (var size in (int[])[10, 20, 30])
        {
            CodeGraphFile[] tree = [.. Enumerable.Range(0, size).SelectMany(at => (CodeGraphFile[])[
                File($"b{at}.t", [Type($"B{at}"), Member($"B{at}.Area{at}", 0)]),
                File($"d{at}.t", [Type($"D{at}"), Member($"D{at}.Go", 0)], [Ref($"D{at}", CodeEdgeKinds.Inherits, $"B{at}"), Call($"D{at}.Go", $"Area{at}", 0)])])];
            var whole = CodeGraphLinker.Link(tree, TreeRoots.Any);
            var (changed, made) = (File("b0.t", [Type("B0"), Member("B0.Size0", 0)]), File("d0.t", [Type("D0"), Member("D0.Go", 0), Member("D0.Stop", 0)], [Ref("D0", CodeEdgeKinds.Inherits, "B0"), Call("D0.Go", "Area0", 0)]));

            var change = ChangeMade(whole, [changed], [], [changed, .. tree[1..]]);
            var gone = ChangeMade(whole, [], ["b0.t"], tree[1..]);
            var madeFrom = ChangeMade(whole, [made], [], [tree[0], made, .. tree[2..]]);

            wholes.Add(whole.Looked);
            looked.Add((change.Looked, gone.Looked, madeFrom.Looked));
        }

        Assert.Equal([looked[0], looked[0], looked[0]], looked);
        Assert.True(wholes[0] < wholes[1] && wholes[1] < wholes[2]);
    }

    /// <summary>
    /// A link made again takes again what the files its change reaches found alone - each file it touched and each one of
    /// whose references it found again - and keeps every other file's part of what it answers, however many the tree holds:
    /// in trees of ten, twenty and thirty pairs of a type and one made from it that calls what the first declares, the first
    /// type's file changed takes it and the file whose call it moved, the first type's file gone takes that file alone, and
    /// the file made from it changed takes itself alone, each link the whole link of its tree; a whole link takes every file.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_TakesWhatTheFilesItsChangeReachesFound_HoweverManyTheTreeHolds()
    {
        foreach (var size in (int[])[10, 20, 30])
        {
            CodeGraphFile[] tree = [.. Enumerable.Range(0, size).SelectMany(at => (CodeGraphFile[])[
                File($"b{at}.t", [Type($"B{at}"), Member($"B{at}.Area{at}", 0)]),
                File($"d{at}.t", [Type($"D{at}"), Member($"D{at}.Go", 0)], [Ref($"D{at}", CodeEdgeKinds.Inherits, $"B{at}"), Call($"D{at}.Go", $"Area{at}", 0)])])];
            var whole = CodeGraphLinker.Link(tree, TreeRoots.Any);
            var (changed, made) = (File("b0.t", [Type("B0"), Member("B0.Size0", 0)]), File("d0.t", [Type("D0"), Member("D0.Go", 0), Member("D0.Stop", 0)], [Ref("D0", CodeEdgeKinds.Inherits, "B0"), Call("D0.Go", "Area0", 0)]));

            var change = ChangeMade(whole, [changed], [], [changed, .. tree[1..]]);
            var gone = ChangeMade(whole, [], ["b0.t"], tree[1..]);
            var madeFrom = ChangeMade(whole, [made], [], [tree[0], made, .. tree[2..]]);

            Assert.Equal((2 * size, 2, 1, 1), (whole.Taken, change.Taken, gone.Taken, madeFrom.Taken));
        }
    }

    /// <summary>
    /// A link made again makes again the parts of the passes made of each file alone that its change reaches alone - each of
    /// the file it touched, and each whose reads it altered, found by what they read - however many the tree holds: in trees
    /// of ten, twenty and thirty files each importing the first by its path and calling what it declares, the first file
    /// changed or another changed makes that file's six parts alone, and the first gone makes its own six and the imports of
    /// each file that imported it - what its going reaches - each link the whole link of its tree; a whole link makes the six
    /// of every file.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_PassesOverTheFilesItsChangeReaches_HoweverManyTheTreeHolds()
    {
        foreach (var size in (int[])[10, 20, 30])
        {
            CodeGraphFile[] tree = [File("f0.t", [Member("Run", 0)]), .. Enumerable.Range(1, size - 1).Select(at => File($"f{at}.t", [Member($"Go{at}", 0)], [Call($"Go{at}", "Run", 0)], imports: [Import(CodeImportForms.Relative, "f0.t")]))];
            var whole = CodeGraphLinker.Link(tree, TreeRoots.Any);
            var first = File("f0.t", [Member("Run", 0), Member("Stop", 0)]);
            var other = File("f1.t", [Member("Go1", 0), Member("Halt", 0)], [Call("Go1", "Run", 0)], imports: [Import(CodeImportForms.Relative, "f0.t")]);

            var changed = ChangeMade(whole, [first], [], [first, .. tree[1..]]);
            var otherChanged = ChangeMade(whole, [other], [], [tree[0], other, .. tree[2..]]);
            var gone = ChangeMade(whole, [], ["f0.t"], tree[1..]);

            Assert.Equal(size - 1, whole.Edges.Count(edge => edge is { Kind: CodeEdgeKinds.Imports, To: "file:f0.t" }));
            Assert.Equal((6 * size, 6, 6, 6 + (size - 1)), (whole.Passed, changed.Passed, otherChanged.Passed, gone.Passed));
        }
    }

    /// <summary>
    /// What the passes made of each file alone read is kept for the tree as it stands, however many changes came before:
    /// after ten, twenty or thirty links each made again from the one before, each moving one file's import from the file
    /// it named to one come in its place, the memory holds as many reads, and as many parts of them, as the whole link of the
    /// tree does - none a change let go of.
    /// </summary>
    [Fact]
    public void ALinkMadeAgainAndAgain_KeepsWhatItsPassesRead_HoweverManyChangesCameBefore()
    {
        foreach (var changes in (int[])[10, 20, 30])
        {
            CodeGraphFile Importing(int change) => File("m.t", [Member("Go", 0)], imports: [Import(CodeImportForms.Relative, $"x{change}.t")]);
            var linked = CodeGraphLinker.Link([Importing(0), File("x0.t", [Member("Run", 0)])], TreeRoots.Any);

            for (var change = 1; change <= changes; change++)
            {
                CodeGraphFile[] tree = [Importing(change), File($"x{change}.t", [Member("Run", 0)])];
                var whole = CodeGraphLinker.Link(tree, TreeRoots.Any);
                linked = MadeAgain(linked, tree);

                Assert.Equal((whole.Memory!.Passes.Reads.Pairs.Count(), whole.Memory.Passes.Readers.Parts), (linked.Memory!.Passes.Reads.Pairs.Count(), linked.Memory.Passes.Readers.Parts));
            }

            Assert.NotEqual(0, linked.Memory!.Passes.Readers.Parts);
        }
    }

    /// <summary>
    /// A link made again makes again the dispatches of the types its change reaches alone, however many the tree holds: in
    /// trees of ten, twenty and thirty files - the first declaring an interface that extends another, each other a type
    /// implementing it - a type's member changed makes its file's six parts and its type's dispatches alone; the first file
    /// given a type of its own, its interface's members and bases as they were, makes its six and the interface's
    /// dispatches alone; and the interface's member changed makes its six and the dispatches of each type implementing it,
    /// and not the interface's own, whose base says what it did.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_DispatchesTheTypesItsChangeReaches_HoweverManyTheTreeHolds()
    {
        foreach (var size in (int[])[10, 20, 30])
        {
            static CodeGraphFile Interface(int arity, params ExtractNode[] more)
                => File("i.t", [Type("J"), Type("I"), Member("I.Run", arity), .. more], [Ref("I", CodeEdgeKinds.Inherits, "J")]);
            static CodeGraphFile Implementing(int at, int arity)
                => File($"c{at}.t", [Type($"C{at}"), Member($"C{at}.Run", arity)], [Ref($"C{at}", CodeEdgeKinds.Implements, "I")]);
            CodeGraphFile[] tree = [Interface(0), .. Enumerable.Range(1, size - 1).Select(at => Implementing(at, 0))];
            var whole = CodeGraphLinker.Link(tree, TreeRoots.Any);

            var typeChanged = ChangeMade(whole, [Implementing(1, 1)], [], [tree[0], Implementing(1, 1), .. tree[2..]]);
            var fileChanged = ChangeMade(whole, [Interface(0, Type("K"))], [], [Interface(0, Type("K")), .. tree[1..]]);
            var interfaceChanged = ChangeMade(whole, [Interface(1)], [], [Interface(1), .. tree[1..]]);

            Assert.Equal(
                (size - 1, size - 2, size - 1, 0),
                (Dispatches(whole), Dispatches(typeChanged), Dispatches(fileChanged), Dispatches(interfaceChanged)));
            Assert.Equal((6 * size + size, 6 + 1, 6 + 1, 6 + size - 1), (whole.Passed, typeChanged.Passed, fileChanged.Passed, interfaceChanged.Passed));
        }

        static int Dispatches(CodeGraphLinked linked) => linked.Edges.Count(edge => edge.Kind == CodeEdgeKinds.Dispatches);
    }

    /// <summary>
    /// A link made again makes again the tests of the tests its change reaches alone, however many the tree holds: in trees of
    /// ten, twenty and thirty test files - each a type built on a type tests are built on, declared in a file of its own, and
    /// a member of it calling a member of another file - one test's call changed makes its file's six parts and the
    /// tests of its type and its member alone, and one more such member come makes those, its own and its type's dispatches; the
    /// file it calls given one more member makes that file's six alone; and the base no longer one tests are built on makes
    /// its file's six and the tests of each type and member, none a test any more.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_MakesTheTestsOfTheTestsItsChangeReaches_HoweverManyTheTreeHolds()
    {
        foreach (var size in (int[])[10, 20, 30])
        {
            static CodeGraphFile Testing(int at, string called) => File(
                $"t{at}.t",
                [Type($"T{at}") with { TestByType = true }, Member($"T{at}.Run", 0) with { TestByType = true, Parent = $"t:T{at}" }],
                [Ref($"T{at}", CodeEdgeKinds.Inherits, "Base"), Call($"T{at}.Run", called, 0)]);
            static CodeGraphFile Came() => File(
                "t1.t",
                [Type("T1") with { TestByType = true }, Member("T1.Run", 0) with { TestByType = true, Parent = "t:T1" }, Member("T1.Check", 0) with { TestByType = true, Parent = "t:T1" }],
                [Ref("T1", CodeEdgeKinds.Inherits, "Base"), Call("T1.Run", "Work", 0), Call("T1.Check", "Work", 0)]);
            static CodeGraphFile Based(bool testBase) => File("base.t", [Type("Base") with { TestBase = testBase }]);
            static CodeGraphFile Worked(params ExtractNode[] more) => File("w.t", [Member("Work", 0), Member("Stop", 0), .. more]);
            CodeGraphFile[] tree = [Based(true), Worked(), .. Enumerable.Range(1, size).Select(at => Testing(at, "Work"))];
            var whole = CodeGraphLinker.Link(tree, TreeRoots.Any);

            var testChanged = ChangeMade(whole, [Testing(1, "Stop")], [], [.. tree[..2], Testing(1, "Stop"), .. tree[3..]]);
            var testCome = ChangeMade(whole, [Came()], [], [.. tree[..2], Came(), .. tree[3..]]);
            var workChanged = ChangeMade(whole, [Worked(Member("Other", 0))], [], [tree[0], Worked(Member("Other", 0)), .. tree[2..]]);
            var baseChanged = ChangeMade(whole, [Based(false)], [], [Based(false), .. tree[1..]]);

            Assert.Equal((size, size, size + 1, size, 0), (Tests(whole), Tests(testChanged), Tests(testCome), Tests(workChanged), Tests(baseChanged)));
            Assert.Equal(
                (6 * (size + 2) + size + 2 * size, 6 + 2, 6 + 1 + 3, 6, 6 + 2 * size),
                (whole.Passed, testChanged.Passed, testCome.Passed, workChanged.Passed, baseChanged.Passed));
        }

        static int Tests(CodeGraphLinked linked) => linked.Edges.Count(edge => edge.Kind == CodeEdgeKinds.Tests);
    }

    /// <summary>
    /// A link made again makes again the tests of a use of a macro that writes a test no more, or again, through a macro
    /// another file changed: where a use calls MY_TEST, which calls TEST, each in a file of its own, the use's calls are tests
    /// while MY_TEST calls TEST, TEST writes a framework's test and is a macro, and none once MY_TEST no longer calls it, TEST
    /// no longer writes one or is no macro - the passes' memory holding at each change what the whole link of the tree holds.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_MakesAgainTheTestsOfAUseOfAMacro_WhereTheMacroItCallsChangedInAnotherFile()
    {
        static CodeGraphFile Framework(bool framework, bool macro) => File("t.h", [Member("TEST", 0) with { SubKind = macro ? "macro" : null, Test = framework }]);
        static CodeGraphFile Mine(bool writing) => File("my.h", [Member("MY_TEST", 0) with { SubKind = "macro" }], writing ? [Call("MY_TEST", "TEST", 0)] : []);
        var use = File("c.t", [Member("Case", 0) with { TestByMacro = true }], [Call("Case", "MY_TEST", 0), Call("Case", "Work", 0)]);
        var work = File("w.t", [Member("Work", 0)]);
        var linked = CodeGraphLinker.Link([Framework(true, true), Mine(true), use, work], TreeRoots.Any);
        List<string[]> tested = [];

        foreach (var (writing, framework, macro) in ((bool, bool, bool)[])[(false, true, true), (true, true, true), (true, false, true), (true, true, true), (true, true, false)])
        {
            CodeGraphFile[] tree = [Framework(framework, macro), Mine(writing), use, work];
            var whole = CodeGraphLinker.Link(tree, TreeRoots.Any);
            linked = MadeAgain(linked, tree);

            tested.Add([.. linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Tests).Select(edge => $"{edge.From} {edge.To}")]);
            Assert.Equal((whole.Memory!.Passes.Reads.Pairs.Count(), whole.Memory.Passes.Readers.Parts), (linked.Memory!.Passes.Reads.Pairs.Count(), linked.Memory.Passes.Readers.Parts));
        }

        string[] tests = ["t:Case t:MY_TEST", "t:Case t:Work"];
        string[][] expected = [[], tests, [], tests, []];
        Assert.Equal(expected, tested);
    }

    /// <summary>
    /// A type is never its own base: one built on a type of its own name is built on the one its file imports, and on none where no other is there.
    /// </summary>
    [Fact]
    public void ATypeBuiltOnItsOwnName_IsBuiltOnTheOneItImports_AndNeverOnItself()
    {
        var alone = File("a.t", [Type("Case")], [Ref("Case", CodeEdgeKinds.Inherits, "Case")]);
        var importing = File("b.t", [Type("own.Case")], [Ref("own.Case", CodeEdgeKinds.Inherits, "Case")], imports: [Import(CodeImportForms.Relative, "lib.t")]);
        var library = File("lib.t", [Type("lib.Case")]);

        Assert.DoesNotContain(CodeGraphLinker.Link([alone], TreeRoots.Any).Edges, edge => edge.Kind == CodeEdgeKinds.Inherits);
        Assert.Equal(["t:own.Case t:lib.Case"], CodeGraphLinker.Link([importing, library], TreeRoots.Any).Edges.Where(edge => edge.Kind == CodeEdgeKinds.Inherits).Select(edge => $"{edge.From} {edge.To}"));
    }

    /// <summary>
    /// A link made again makes again the tests of a member of a type of two files' parts, where the type's mark or its base's
    /// changed, or what it is built on: a member marked a test by its type, in one file, is a test while the type's part in
    /// the other is marked so and is built on a type tests are built on, and none once the type is built on none, the base
    /// no longer is one, or the type's part no longer is marked - the passes' memory holding at each change what the whole
    /// link of the tree holds.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_MakesAgainTheTestsOfAMember_WhereItsTypesMarksChangedInAnotherFile()
    {
        static CodeGraphFile Based(bool testBase) => File("b.t", [Type("Base") with { TestBase = testBase }]);
        static CodeGraphFile Typed(bool marked, bool built) => File("t.t", [Type("T") with { TestByType = marked }], built ? [Ref("T", CodeEdgeKinds.Inherits, "Base")] : []);
        var member = File("m.t", [Type("T"), Member("T.Run", 0) with { TestByType = true, Parent = "t:T" }], [Call("T.Run", "Work", 0)]);
        var work = File("w.t", [Member("Work", 0)]);
        var linked = CodeGraphLinker.Link([Based(true), Typed(true, false), member, work], TreeRoots.Any);
        List<string[]> tested = [];

        foreach (var (testBase, marked, built) in ((bool, bool, bool)[])[(true, true, true), (false, true, true), (true, true, true), (true, false, true), (true, true, true)])
        {
            CodeGraphFile[] tree = [Based(testBase), Typed(marked, built), member, work];
            var whole = CodeGraphLinker.Link(tree, TreeRoots.Any);
            linked = MadeAgain(linked, tree);

            tested.Add([.. linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Tests).Select(edge => $"{edge.From} {edge.To}")]);
            Assert.Equal((whole.Memory!.Passes.Reads.Pairs.Count(), whole.Memory.Passes.Readers.Parts), (linked.Memory!.Passes.Reads.Pairs.Count(), linked.Memory.Passes.Readers.Parts));
        }

        string[] tests = ["t:T.Run t:Work"];
        string[][] expected = [tests, [], tests, [], tests];
        Assert.Equal(expected, tested);
    }

    /// <summary>
    /// A link made again joins again the files its change reaches alone, however many the tree holds: in trees of ten, twenty
    /// and thirty files each reading a data file of its own by name, the first data file gone makes its own six parts, the
    /// join of the one file that read it and the keys' join of what reads in that file alone, the same as it comes back, and
    /// a reader reading another data file makes its own six and the keys' join of what reads in it alone - each link the
    /// whole link of its tree; a whole link makes the six of every file and the keys' join of each reader.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_JoinsAgainTheFilesItsChangeReaches_HoweverManyTheTreeHolds()
    {
        foreach (var size in (int[])[10, 20, 30])
        {
            static CodeGraphFile Reader(int at, int reads) => new($"r{at}.t", "t", new FileExtract([]) { Literals = [new ExtractLiteral($"d{reads}.json", [new ExtractLiteralPlace(1)])] });
            static CodeGraphFile Data(int at) => new($"d{at}.json", "json", new FileExtract([]));
            CodeGraphFile[] tree = [.. Enumerable.Range(0, size).SelectMany(at => (CodeGraphFile[])[Reader(at, at), Data(at)])];
            var whole = CodeGraphLinker.Link(tree, TreeRoots.Any);

            var gone = ChangeMade(whole, [], ["d0.json"], [.. tree.Where(file => file.Path != "d0.json")]);
            var came = ChangeMade(gone, [Data(0)], [], tree);
            var readerChanged = ChangeMade(whole, [Reader(0, 1)], [], [Reader(0, 1), .. tree[1..]]);

            Assert.Equal((size, size - 1, size, size), (Reads(whole), Reads(gone), Reads(came), Reads(readerChanged)));
            Assert.Equal((6 * 2 * size + size, 6 + 1 + 1, 6 + 1 + 1, 6 + 1), (whole.Passed, gone.Passed, came.Passed, readerChanged.Passed));
        }

        static int Reads(CodeGraphLinked linked) => linked.Edges.Count(edge => edge.Kind == CodeEdgeKinds.Reads);
    }

    /// <summary>
    /// A link made again joins to the keys of an assembly's metadata the strings its change reaches alone, however many the
    /// tree holds: in trees of ten, twenty and thirty files below a project that declares the key <c>CliPath</c>, the first
    /// file's string naming it and each other's a name of its own, a file given another string makes its six parts alone, and
    /// the key renamed to the second file's string makes the project's six and the keys' passes of the two files whose strings
    /// named the key before and after - the first's string joined to none, the second's to the key - each link the whole link
    /// of its tree; a whole link makes the six of every file.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_JoinsToTheirKeysTheStringsItsChangeReaches_HoweverManyTheTreeHolds()
    {
        foreach (var size in (int[])[10, 20, 30])
        {
            CodeGraphFile[] tree = [MetadataProject("CliPath"), .. Enumerable.Range(0, size).Select(at => Runner(at, at == 0 ? "CliPath" : $"Name{at}"))];
            var whole = CodeGraphLinker.Link(tree, TreeRoots.Any);

            var runnerChanged = ChangeMade(whole, [Runner(1, "Other")], [], [tree[0], tree[1], Runner(1, "Other"), .. tree[3..]]);
            var renamed = ChangeMade(whole, [MetadataProject("Name1")], [], [MetadataProject("Name1"), .. tree[1..]]);

            string[][] expected = [["t:Locate0"], ["t:Locate0"], ["t:Locate1"]];
            string[][] made = [Joined(whole), Joined(runnerChanged), Joined(renamed)];
            Assert.Equal(expected, made);
            Assert.Equal((6 * (size + 1), 6, 6 + 2), (whole.Passed, runnerChanged.Passed, renamed.Passed));
        }

        static CodeGraphFile Runner(int at, string said)
            => new($"tool/r{at}.t", "t", Extract([Member($"Locate{at}", 0)]) with { Literals = LiteralRow.Table(new LiteralRow(said, 1, $"t:Locate{at}")) });
        static string[] Joined(CodeGraphLinked linked) => [.. linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Uses).Select(edge => edge.From)];
    }

    /// <summary>
    /// A link made again keeps every type's and scope's qualified name and every name of a dot parted at its dots from the
    /// link before, changed by the names of the files its change touched alone (<c>LinkTables.QualifiedNames</c>,
    /// <c>LinkTables.DottedNames</c>): in trees of a hundred and of a thousand files, each declaring in scopes of its own a
    /// type with a method and a type named with a dot with a method, a file given a chain of names to each of the second
    /// file's types calls their methods, exact - the dotted one by its name, as some declaration is named as the chain writes -
    /// and the first type renamed after leaves its call to nothing; each link is the whole link of its tree, its tries those
    /// a whole link makes, place for place, and each change costs fewer counted steps in the larger tree than one for each
    /// file more (each step counted, by <c>Work.Counted</c>), so no trie is made again of every name.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_KeepsTheNamesPartedAtTheirDots_ChangedByItsChangeAlone()
    {
        List<(long Chained, long Renamed)> counted = [];
        var user = File("use.t", [Member("Go", 0)]);
        var chained = File(
            "use.t",
            [Member("Go", 0), Member("s1.Look", 0)],
            [
                new ExtractReference("t:Go", CodeEdgeKinds.Uses, "T1", 1) { Qualifier = Named("n1") },
                Call("Go", "Run", 0, new ExtractQualifier(CodeQualifierKinds.Named) { Link = 0 }),
                new ExtractReference("t:s1.Look", CodeEdgeKinds.Uses, "x", 1) { Qualifier = Named("d1") },
                Call("s1.Look", "Run", 0, new ExtractQualifier(CodeQualifierKinds.Named) { Link = 2 }),
            ]);

        foreach (var size in (int[])[100, 1000])
        {
            CodeGraphFile[] tree = [.. Enumerable.Range(0, size).Select(at => Declaring(at, $"T{at}")), user];
            var whole = CodeGraphLinker.Link(tree, TreeRoots.Any);
            CodeGraphLinked? called = null;
            CodeGraphLinked? renamed = null;

            var steps = (DssHarness.Core.Work.Counted(() => called = CodeGraphLinker.RelinkChange(whole, [chained], [], TreeRoots.Any)), DssHarness.Core.Work.Counted(() => renamed = CodeGraphLinker.RelinkChange(called!, [Declaring(1, "Other")], [], TreeRoots.Any)));
            counted.Add(steps);

            var (calledWhole, renamedWhole) = (CodeGraphLinker.Link([.. tree[..^1], chained], TreeRoots.Any), CodeGraphLinker.Link([tree[0], Declaring(1, "Other"), .. tree[2..^1], chained], TreeRoots.Any));
            Same(calledWhole, called!);
            Same(renamedWhole, renamed!);

            string[][] expected = [["t:n1.T1.Run exact", "t:s1.d1.x.Run exact"], ["t:s1.d1.x.Run exact"]];
            string[][] made = [Calls(called!), Calls(renamed!)];
            Assert.Equal(expected, made);

            string[][] tries = [Places(calledWhole.Memory!.Tables.QualifiedNames, ""), Places(calledWhole.Memory.Tables.DottedNames, ""), Places(renamedWhole.Memory!.Tables.QualifiedNames, ""), Places(renamedWhole.Memory.Tables.DottedNames, "")];
            string[][] kept = [Places(called!.Memory!.Tables.QualifiedNames, ""), Places(called.Memory.Tables.DottedNames, ""), Places(renamed!.Memory!.Tables.QualifiedNames, ""), Places(renamed.Memory.Tables.DottedNames, "")];
            Assert.Equal(tries, kept);
        }

        Assert.InRange(counted[1].Chained - counted[0].Chained, 0L, 1000L - 100 - 1);
        Assert.InRange(counted[1].Renamed - counted[0].Renamed, 0L, 1000L - 100 - 1);

        static CodeGraphFile Declaring(int at, string type) => File(
            $"lib/f{at}.t",
            [
                Type($"n{at}.{type}"),
                Member($"n{at}.{type}.Run", 0),
                new ExtractNode($"t:s{at}.d{at}.x", CodeNodeKinds.Type, $"d{at}.x", $"s{at}.d{at}.x", 1, 1, $"s{at}.d{at}.x") { Scope = QualifiedName.Of($"s{at}") },
                Member($"s{at}.d{at}.x.Run", 0),
            ]);
        static string[] Calls(CodeGraphLinked linked) => [.. linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Calls).Select(edge => $"{edge.To} {edge.Confidence}")];

        // Each place of the trie, its names walked from the top in ordinal order, with how many names run through it and end
        // at it and the qualified name that ends there.
        static string[] Places(CodeGraphLinker.NameTrie trie, string at)
            => [$"{at} {trie.Through} {trie.Ends} {trie.Ended}", .. trie.Next.OrderBy(next => next.Key, StringComparer.Ordinal).SelectMany(next => Places(next.Value, $"{at}/{next.Key}"))];
    }

    /// <summary>
    /// A link made again keeps the node of each declared id from the link before, made again for the ids the files its change
    /// touched held or hold alone (<c>LinkMemory.Symbols</c>): in trees of a hundred and of a thousand files, each declaring
    /// a type of a scope of its own with a method, a type renamed, a file gone and a file come each leave the nodes the whole
    /// link of their tree lists, in its order, each change in fewer counted steps in the larger tree than one for each file
    /// more (each step counted, by <c>Work.Counted</c>); and a type of three parts lists the files that declare it as each
    /// change leaves them - its first part gone, its node where its next part stands, before the type declared after that
    /// part, and a part come before it, there.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_KeepsTheNodeOfEachDeclaredId_ChangedByItsChangeAlone()
    {
        List<long> counted = [];

        foreach (var size in (int[])[100, 1000])
        {
            CodeGraphFile[] tree = [.. Enumerable.Range(0, size).Select(at => Declaring(at, $"T{at}"))];
            var whole = CodeGraphLinker.Link(tree, TreeRoots.Any);
            CodeGraphLinked? renamed = null;
            CodeGraphLinked? gone = null;
            CodeGraphLinked? came = null;

            counted.Add(DssHarness.Core.Work.Counted(() => renamed = CodeGraphLinker.RelinkChange(whole, [Declaring(1, "Other")], [], TreeRoots.Any)));
            counted.Add(DssHarness.Core.Work.Counted(() => gone = CodeGraphLinker.RelinkChange(renamed!, [], ["lib/f2.t"], TreeRoots.Any)));
            counted.Add(DssHarness.Core.Work.Counted(() => came = CodeGraphLinker.RelinkChange(gone!, [Declaring(size, "New")], [], TreeRoots.Any)));

            CodeGraphFile[] afterRename = [tree[0], Declaring(1, "Other"), .. tree[2..]];
            CodeGraphFile[] afterGone = [.. afterRename[..2], .. afterRename[3..]];
            Same(CodeGraphLinker.Link(afterRename, TreeRoots.Any), renamed!);
            Same(CodeGraphLinker.Link(afterGone, TreeRoots.Any), gone!);
            Same(CodeGraphLinker.Link([.. afterGone, Declaring(size, "New")], TreeRoots.Any), came!);

            string[][] expected = [["t:n1.Other", "t:n1.Other.Run"], ["t:n3.T3", "t:n3.T3.Run"], [$"t:n{size}.New", $"t:n{size}.New.Run"]];
            string[][] made = [Declared(renamed!, "lib/f1.t"), Declared(gone!, "lib/f3.t"), Declared(came!, $"lib/f{size}.t")];
            Assert.Equal(expected, made);
            Assert.DoesNotContain(gone!.Symbols, symbol => symbol.Paths.Contains("lib/f2.t", StringComparer.Ordinal));
        }

        Assert.InRange(counted[3] - counted[0], 0L, 1000L - 100 - 1);
        Assert.InRange(counted[4] - counted[1], 0L, 1000L - 100 - 1);
        Assert.InRange(counted[5] - counted[2], 0L, 1000L - 100 - 1);

        // A type of three parts: its first part gone, its node stands where its next part does; a part come before it, there.
        CodeGraphFile[] parts = [Part("p1.t"), File("p2.t", [Type("app.P"), Type("app.Q")]), Part("p3.t")];
        var three = CodeGraphLinker.Link(parts, TreeRoots.Any);
        var firstGone = ChangeMade(three, [], ["p1.t"], parts[1..]);
        var cameBefore = ChangeMade(firstGone, [Part("p0.t")], [], [Part("p0.t"), .. parts[1..]]);

        string[][] files = [Paths(three), Paths(firstGone), Paths(cameBefore)];
        string[][] expectedFiles = [["p1.t", "p2.t", "p3.t"], ["p2.t", "p3.t"], ["p0.t", "p2.t", "p3.t"]];
        Assert.Equal(expectedFiles, files);
        string[][] order = [Order(three), Order(firstGone), Order(cameBefore)];
        Assert.Equal([["t:app.P", "t:app.Q"], ["t:app.P", "t:app.Q"], ["t:app.P", "t:app.Q"]], order);

        static CodeGraphFile Declaring(int at, string type) => File($"lib/f{at}.t", [Type($"n{at}.{type}"), Member($"n{at}.{type}.Run", 0)]);
        static CodeGraphFile Part(string path) => File(path, [Type("app.P")]);
        static string[] Declared(CodeGraphLinked linked, string path) => [.. linked.Symbols.Where(symbol => symbol.Kind != CodeNodeKinds.File && symbol.Paths.Contains(path, StringComparer.Ordinal)).Select(symbol => symbol.Id)];
        static string[] Paths(CodeGraphLinked linked) => [.. Assert.Single(linked.Symbols, symbol => symbol.Id == "t:app.P").Paths];
        static string[] Order(CodeGraphLinked linked) => [.. linked.Symbols.Where(symbol => symbol.Id is "t:app.P" or "t:app.Q").Select(symbol => symbol.Id)];
    }

    /// <summary>
    /// A link made again keeps the node of every declared id where its change shifts the places of a file's declarations -
    /// a member put in above two others, two members swapping places, a type moved to the head of another file - so the new
    /// place of one id is the old place of another: each leaves every node the whole link of its tree lists, in its order,
    /// each read by its id alone as that whole link holds it, and what it names changed (<see cref="CodeGraphLinked.Change"/>)
    /// holds those that came or stand in another file, and none whose place alone moved. Taking out each id's old place and putting its new one in id by id takes out the place just
    /// put for the id before it: the node is lost, and reading it by its id throws.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_KeepsTheNodeOfEveryDeclaredId_WhereItsChangeShiftsTheDeclarationsOfAFile()
    {
        CodeGraphFile[] tree = [File("a.t", [Type("app.C"), Member("app.C.M1", 0), Member("app.C.M2", 0), Type("app.X")]), File("b.t", [Type("app.Y"), Type("app.Z")])];
        var whole = CodeGraphLinker.Link(tree, TreeRoots.Any);

        CodeGraphFile putAbove = File("a.t", [Type("app.C"), Member("app.C.M0", 0), Member("app.C.M1", 0), Member("app.C.M2", 0), Type("app.X")]);
        CodeGraphFile swapped = File("a.t", [Type("app.C"), Member("app.C.M2", 0), Member("app.C.M1", 0), Type("app.X")]);
        CodeGraphFile[] moved = [File("a.t", [Type("app.C"), Member("app.C.M1", 0), Member("app.C.M2", 0)]), File("b.t", [Type("app.X"), Type("app.Y"), Type("app.Z")])];

        Holds([putAbove], [putAbove, tree[1]], ["t:app.C.M0", "t:app.C.M1", "t:app.C.M2"], ["t:app.C.M0"]);
        Holds([swapped], [swapped, tree[1]], ["t:app.C.M1", "t:app.C.M2"], []);
        Holds(moved, moved, ["t:app.X", "t:app.Y", "t:app.Z"], ["t:app.X"]);

        void Holds(CodeGraphFile[] changed, CodeGraphFile[] after, string[] shifted, string[] changedNodes)
        {
            var again = ChangeMade(whole, changed, [], after);
            var made = CodeGraphLinker.Link(after, TreeRoots.Any);
            string[] named = [.. again.Change!.Nodes.Order(StringComparer.Ordinal)];

            // Every id whose place the change shifted reads as the whole link holds it; none is gone.
            CodeGraphSymbol[] shiftedWhole = [.. made.Symbols.Where(symbol => shifted.Contains(symbol.Id, StringComparer.Ordinal)).OrderBy(symbol => symbol.Id, StringComparer.Ordinal)];
            CodeGraphSymbol[] shiftedLine = [.. shifted.Select(id => Assert.IsType<CodeGraphSymbol>(again.SymbolOf(id)))];
            Assert.Equal(changedNodes, named);
            Assert.Equal(shiftedWhole, shiftedLine, SymbolComparer.Instance);
            Assert.All(named, id => Assert.Equal(made.Symbols.Single(symbol => symbol.Id == id), Assert.IsType<CodeGraphSymbol>(again.SymbolOf(id)), SymbolComparer.Instance));
        }
    }

    /// <summary>
    /// A link made again joins a string to a key of an assembly's metadata again where a key of the same id came or went in
    /// another file: the keys' join links the first key of an id alone, the files in their paths' order, so a document's key
    /// of the project's key's id in a file before it takes the string's edge away, and gone again gives it back - each link the
    /// whole link of its tree.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_JoinsAStringToItsMetadataKeyAgain_WhereAKeyOfItsIdCameOrWentInAnotherFile()
    {
        var runner = new CodeGraphFile("tool/r.t", "t", Extract([Member("Locate", 0)]) with { Literals = LiteralRow.Table(new LiteralRow("CliPath", 1, "t:Locate")) });
        var before = new CodeGraphFile("a.json", "json", Extract([new ExtractNode("msbuild:tool/tool.proj#CliPath", CodeNodeKinds.Member, "CliPath", "CliPath", 1, 1, "CliPath") { SubKind = CodeSubKinds.Key }]));
        CodeGraphFile[] alone = [MetadataProject("CliPath"), runner];
        CodeGraphFile[] both = [before, .. alone];

        var whole = CodeGraphLinker.Link(alone, TreeRoots.Any);
        var came = ChangeMade(whole, [before], [], both);
        var gone = ChangeMade(came, [], ["a.json"], alone);

        string[] joined = ["t:Locate msbuild:tool/tool.proj#CliPath"];
        string[][] expected = [joined, [], joined];
        string[][] made = [Uses(whole), Uses(came), Uses(gone)];
        Assert.Equal(expected, made);

        static string[] Uses(CodeGraphLinked linked) => [.. linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Uses).Select(edge => $"{edge.From} {edge.To}")];
    }

    /// <summary>
    /// A link made again joins again the keys of a document for the nodes that read it alone, however many the tree holds: in
    /// trees of ten, twenty and thirty files each reading a data file of its own by name, binding none of it, the first data
    /// file a document of one key, the key renamed makes the document's six parts and the keys' join of the one node that
    /// reads it, its doubt moved to the key of the new name; the second data file given a key makes its six and the keys'
    /// join of the one node that reads it, a doubt of that key come; and the first reader's read moved from its file's own
    /// node to a member of it makes the reader's six and the keys' join of both nodes, the doubt moved from the one to the
    /// other - each link the whole link of its tree; a whole link makes the six of every file and the keys' join of each
    /// node that reads.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_JoinsTheKeysOfADocumentAgain_ForTheNodesThatReadIt_HoweverManyTheTreeHolds()
    {
        foreach (var size in (int[])[10, 20, 30])
        {
            static CodeGraphFile Reader(int at) => new($"r{at}.t", "t", new FileExtract([]) { Literals = [new ExtractLiteral($"d{at}.json", [new ExtractLiteralPlace(1)])] });
            CodeGraphFile[] tree = [.. Enumerable.Range(0, size).SelectMany(at => (CodeGraphFile[])[Reader(at), at == 0 ? Document("d0.json", "Timeout") : Document($"d{at}.json")])];
            var whole = CodeGraphLinker.Link(tree, TreeRoots.Any);

            var renamed = ChangeMade(whole, [Document("d0.json", "Retries")], [], [tree[0], Document("d0.json", "Retries"), .. tree[2..]]);
            var keyed = ChangeMade(whole, [Document("d1.json", "Timeout")], [], [.. tree[..3], Document("d1.json", "Timeout"), .. tree[4..]]);
            var moved = ChangeMade(whole, [Loader], [], [Loader, .. tree[1..]]);

            string[][] expected = [["json:d0.json#Timeout"], ["json:d0.json#Retries"], ["json:d0.json#Timeout", "json:d1.json#Timeout"], ["json:d0.json#Timeout"]];
            string[][] made = [Doubted(whole), Doubted(renamed), Doubted(keyed), Doubted(moved)];
            Assert.Equal(expected, made);
            Assert.Equal((6 * 2 * size + size, 6 + 1, 6 + 1, 6 + 2), (whole.Passed, renamed.Passed, keyed.Passed, moved.Passed));
            Assert.Equal("t:Load", moved.Edges.Single(edge => edge.Kind == CodeEdgeKinds.Uses).From);
        }
    }

    /// <summary>The first reader of a data file, its read made in its member <c>Load</c>.</summary>
    private static CodeGraphFile Loader { get; } = new("r0.t", "t", Extract([Member("Load", 0)]) with { Literals = [new ExtractLiteral("d0.json", [new ExtractLiteralPlace(1) { Node = "t:Load" }])] });

    /// <summary>
    /// A link made again joins again the nodes that read a directory where a document came into it or went from it, by the
    /// places below the directory the join keeps, however many other files the tree holds: in trees of ten, twenty and thirty
    /// files besides a node reading the directory <c>cfg</c> and a document there of one key, a second document come there
    /// makes its own six parts and the keys' join of the node that reads the directory alone, a doubt of the new key come; and
    /// gone again, the same, the doubt gone - each link the whole link of its tree; a whole link makes the six of every file
    /// and the keys' join of the one node that reads.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_JoinsAgainTheNodesThatReadADirectory_WhereADocumentCameOrWentBelowIt_HoweverManyTheTreeHolds()
    {
        foreach (var size in (int[])[10, 20, 30])
        {
            var reader = new CodeGraphFile("r.t", "t", new FileExtract([]) { Literals = [new ExtractLiteral("cfg/", [new ExtractLiteralPlace(1)])] });
            CodeGraphFile[] tree = [reader, Document("cfg/a.json", "Timeout"), .. Enumerable.Range(0, size).Select(at => new CodeGraphFile($"f{at}.t", "t", new FileExtract([])))];
            var whole = CodeGraphLinker.Link(tree, TreeRoots.Any);

            var came = ChangeMade(whole, [Document("cfg/b.json", "Retries")], [], [.. tree, Document("cfg/b.json", "Retries")]);
            var gone = ChangeMade(came, [], ["cfg/b.json"], tree);

            string[][] expected = [["json:cfg/a.json#Timeout"], ["json:cfg/a.json#Timeout", "json:cfg/b.json#Retries"], ["json:cfg/a.json#Timeout"]];
            string[][] made = [Doubted(whole), Doubted(came), Doubted(gone)];
            Assert.Equal(expected, made);
            Assert.Equal((6 * (size + 2) + 1, 6 + 1, 6 + 1), (whole.Passed, came.Passed, gone.Passed));
        }
    }

    /// <summary>
    /// A link made again joins again a read that binds a document to a type where the type it binds came or went in another
    /// file, the document's keys below the place it binds none: bound to the type, the read doubts none of the document's
    /// keys; the type renamed in its own file, the read binds nothing and doubts the document's key; and named back, it
    /// doubts none again - each link the whole link of its tree.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_JoinsAgainARead_WhereTheTypeItBindsCameOrWentInAnotherFile()
    {
        var reader = new CodeGraphFile("reader.t", "t", Extract([Member("app.Read", 0)]) with
        {
            References = [new ExtractReference("t:app.Read", CodeEdgeKinds.References, "Payments", 1)],
            Literals = [new ExtractLiteral("settings.json", [new ExtractLiteralPlace(1) { Node = "t:app.Read", Binds = new ExtractBinding(0) { Under = "Payments" } }])],
            Scopes = [Open("app")],
        });
        CodeGraphFile[] bound = [reader, Document("settings.json", "Other"), Types("Payments")];
        CodeGraphFile[] unbound = [reader, Document("settings.json", "Other"), Types("Billing")];

        var whole = CodeGraphLinker.Link(bound, TreeRoots.Any);
        var renamed = ChangeMade(whole, [Types("Billing")], [], unbound);
        var back = ChangeMade(renamed, [Types("Payments")], [], bound);

        string[][] expected = [[], ["json:settings.json#Other"], []];
        string[][] made = [Doubted(whole), Doubted(renamed), Doubted(back)];
        Assert.Equal(expected, made);

        static CodeGraphFile Types(string type) => new("types.t", "t", Extract([Type($"app.{type}")]) with { Scopes = [Open("app")] });
    }

    /// <summary>
    /// A link made again gives the <c>uses</c> edge from a member a read binds a document's key to the line the member stands
    /// at now: a line put in above the member in the bound type's file - its declarations as they were, the reader and the
    /// document untouched - moves the edge to the member's new line, as the whole link of the tree has it. The line is the
    /// member's file's to say, read under that file's key, so a change of that file alone joins the keys again.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_GivesTheUsesEdgeOfABoundMember_TheLineTheMemberStandsAtNow()
    {
        var reader = new CodeGraphFile("reader.t", "t", Extract([Member("app.Read", 0)]) with
        {
            References = [new ExtractReference("t:app.Read", CodeEdgeKinds.References, "Settings", 1)],
            Literals = [new ExtractLiteral("appsettings.json", [new ExtractLiteralPlace(1) { Node = "t:app.Read", Binds = new ExtractBinding(0) }])],
            Scopes = [Open("app")],
        });
        CodeGraphFile[] tree = [Document("appsettings.json", "Timeout"), reader, Settings(5)];

        var whole = CodeGraphLinker.Link(tree, TreeRoots.Any);
        var moved = ChangeMade(whole, [Settings(6)], [], [tree[0], reader, Settings(6)]);

        string[][] expected = [["t:app.Settings.Timeout json:appsettings.json#Timeout 5"], ["t:app.Settings.Timeout json:appsettings.json#Timeout 6"]];
        string[][] made = [Uses(whole), Uses(moved)];
        Assert.Equal(expected, made);

        static CodeGraphFile Settings(int line) => new("settings.t", "t", Extract([Type("app.Settings"), Value("app.Settings.Timeout", "int") with { Start = line, End = line }]) with { Scopes = [Open("app")] });
        static string[] Uses(CodeGraphLinked linked) => [.. linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Uses).Select(edge => $"{edge.From} {edge.To} {edge.Line}")];
    }

    /// <summary>
    /// A link made again under naming policies other than those of the link it is made from is the whole link under them: a
    /// bound document's key the old policies named no member by joins the member the new ones name, with no file changed and
    /// with one changed apart from the three - the memory keeps the policies it was made under (<c>LinkMemory.KeyNaming</c>),
    /// and nothing of a link made under others is kept but the tree it read.
    /// </summary>
    [Fact]
    public void ALinkMadeAgainUnderOtherNamingPolicies_IsTheWholeLinkUnderThem()
    {
        var reader = new CodeGraphFile("reader.t", "t", Extract([Member("app.Read", 0)]) with
        {
            References = [new ExtractReference("t:app.Read", CodeEdgeKinds.References, "Settings", 1)],
            Literals = [new ExtractLiteral("appsettings.json", [new ExtractLiteralPlace(1) { Node = "t:app.Read", Binds = new ExtractBinding(0) }])],
            Scopes = [Open("app")],
        });
        var settings = new CodeGraphFile("settings.t", "t", Extract([Type("app.Settings"), Value("app.Settings.TimeoutSeconds", "int")]) with { Scopes = [Open("app")] });
        CodeGraphFile[] tree = [Document("appsettings.json", "timeout_seconds"), reader, settings];
        IReadOnlyList<string> snake = [CodebaseGraphShape.SnakeCase];
        var other = File("other.t", [Member("Other", 0)]);

        var whole = CodeGraphLinker.Link(tree, TreeRoots.Any);
        var same = CodeGraphLinker.RelinkChange(whole, [], [], TreeRoots.Any, snake);
        var changed = CodeGraphLinker.RelinkChange(whole, [other], [], TreeRoots.Any, snake);

        Assert.Empty(Uses(whole));
        Same(CodeGraphLinker.Link(tree, TreeRoots.Any, snake), same);
        Same(CodeGraphLinker.Link([.. tree, other], TreeRoots.Any, snake), changed);
        Assert.Equal(["t:app.Settings.TimeoutSeconds json:appsettings.json#timeout_seconds"], Uses(same));

        static string[] Uses(CodeGraphLinked linked) => [.. linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Uses).Select(edge => $"{edge.From} {edge.To}")];
    }

    /// <summary>A JSON document at <paramref name="path"/> holding the keys <paramref name="keys"/>, each at its top.</summary>
    private static CodeGraphFile Document(string path, params string[] keys)
        => new(path, "json", Extract([.. keys.Select(key => new ExtractNode($"json:{path}#{key}", CodeNodeKinds.Member, key, key, 1, 1, key) { SubKind = CodeSubKinds.Key })]));

    /// <summary>The keys each <c>uses</c> edge in doubt of <paramref name="linked"/> reaches, in ordinal order.</summary>
    private static string[] Doubted(CodeGraphLinked linked)
        => [.. linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Uses && edge.Confidence == CodeConfidences.Doubted).Select(edge => edge.To).Order(StringComparer.Ordinal)];

    /// <summary>A project at <c>tool/tool.proj</c> that declares the key <paramref name="key"/> of its assembly's metadata.</summary>
    private static CodeGraphFile MetadataProject(string key) => new("tool/tool.proj", "msbuild", Extract(
    [
        new ExtractNode("msbuild:tool/tool.proj", CodeNodeKinds.Project, "tool.proj", "tool/tool.proj", 1, 3, "tool.proj"),
        new ExtractNode($"msbuild:tool/tool.proj#{key}", CodeNodeKinds.Member, key, key, 2, 2, key) { SubKind = CodeSubKinds.Key, Parent = "msbuild:tool/tool.proj" },
    ]));

    /// <summary>
    /// A link made again joins again the parts of the names its change reaches alone, however many the tree holds: in trees
    /// of ten, twenty and thirty types, each of two parts in files of their own, one part's file given a member makes that
    /// file's six parts and its name's <c>partOf</c> edges alone, the part no longer one makes those alone too, and the
    /// file declaring two parts of a name come in its place makes its six and the edges of both names.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_JoinsThePartsOfTheNamesItsChangeReaches_HoweverManyTheTreeHolds()
    {
        foreach (var size in (int[])[10, 20, 30])
        {
            static CodeGraphFile Other(int at, bool part, params ExtractNode[] more) => File($"p{at}b.t", [Type($"P{at}") with { Part = part, Id = $"t:P{at}~b" }, .. more]);
            CodeGraphFile[] tree = [.. Enumerable.Range(1, size).SelectMany(at => (CodeGraphFile[])[File($"p{at}a.t", [Type($"P{at}") with { Part = true }]), Other(at, true)])];
            var whole = CodeGraphLinker.Link(tree, TreeRoots.Any);

            var grown = ChangeMade(whole, [Other(1, true, Member("P1.Go", 0))], [], [tree[0], Other(1, true, Member("P1.Go", 0)), .. tree[2..]]);
            var parted = ChangeMade(whole, [Other(1, false)], [], [tree[0], Other(1, false), .. tree[2..]]);
            var named = File("p1b.t", [Type("Q1") with { Part = true, Id = "t:Q1~b" }, Type("Q1") with { Part = true, Id = "t:Q1~c" }]);
            var renamed = ChangeMade(whole, [named], [], [tree[0], named, .. tree[2..]]);

            Assert.Equal((size, size, size - 1, size), (PartsOf(whole), PartsOf(grown), PartsOf(parted), PartsOf(renamed)));
            Assert.Equal((6 * 2 * size + size, 6 + 1, 6 + 1, 6 + 2), (whole.Passed, grown.Passed, parted.Passed, renamed.Passed));
        }

        static int PartsOf(CodeGraphLinked linked) => linked.Edges.Count(edge => edge.Kind == CodeEdgeKinds.PartOf);
    }

    /// <summary>
    /// A link made again joins again a Blazor component and its code-behind where the code-behind changed, or a part of the
    /// code-behind's name came in a third file: the component's part is a part of the code-behind's while the two share
    /// their name, whatever namespaces they are in, and of none once the code-behind's type is named otherwise; and a part
    /// whose id comes first, in another file, is the one both others are parts of - the passes' memory holding at each
    /// change what the whole link of the tree holds.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_JoinsAComponentAndItsCodeBehindAgain_WhereTheCodeBehindChanged()
    {
        static CodeGraphFile Behind(string name) => File("Cart.razor.cs", [Type($"App.{name}") with { Part = true }]);
        var component = File("Cart.razor", [Type("Shop.Cart") with { Part = true }]);
        var extra = File("Extra.cs", [Type("App.Cart") with { Part = true, Id = "t:A.Cart" }]);
        var linked = CodeGraphLinker.Link([component, Behind("Cart")], TreeRoots.Any);
        List<string[]> joined = [];

        foreach (var (name, third) in ((string, bool)[])[("Basket", false), ("Cart", false), ("Basket", false), ("Cart", false), ("Cart", true)])
        {
            CodeGraphFile[] tree = [component, Behind(name), .. third ? (CodeGraphFile[])[extra] : []];
            var whole = CodeGraphLinker.Link(tree, TreeRoots.Any);
            linked = MadeAgain(linked, tree);

            joined.Add([.. linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.PartOf).Select(edge => $"{edge.From} {edge.To} {edge.Confidence}")]);
            Assert.Equal((whole.Memory!.Passes.Reads.Pairs.Count(), whole.Memory.Passes.Readers.Parts), (linked.Memory!.Passes.Reads.Pairs.Count(), linked.Memory.Passes.Readers.Parts));
        }

        string[] paired = [$"t:Shop.Cart t:App.Cart {CodeConfidences.Unique}"];
        string[][] expected = [[], paired, [], paired, [$"t:App.Cart t:A.Cart {CodeConfidences.Exact}", $"t:Shop.Cart t:A.Cart {CodeConfidences.Unique}"]];
        Assert.Equal(expected, joined);
    }

    /// <summary>
    /// The parts of a group of many names - a component's and each part its code-behind declares of the component's name, in
    /// a namespace of its own - are walked once a link, however many names the group holds: the link of a hundred, two
    /// hundred and three hundred such parts takes steps in proportion, each name's edges made from the one walk.
    /// </summary>
    [Fact]
    public void ThePartsOfAGroupOfManyNames_AreWalkedOnceALink()
    {
        LinearWork.Holds(
            names =>
            {
                CodeGraphFile[] tree = [File("Cart.razor", [Type("Shop.Cart") with { Part = true }]), File("Cart.razor.cs", [.. Enumerable.Range(0, names).Select(at => Type($"N{at}.Cart") with { Part = true })])];
                return () => Assert.Equal(names, CodeGraphLinker.Link(tree, TreeRoots.Any).Edges.Count(edge => edge.Kind == CodeEdgeKinds.PartOf));
            },
            100,
            "the parts of a group of many names");
    }

    /// <summary>
    /// A link made again dispatches again a type derived from one whose bases moved in another file, and a type given its
    /// first base: where C comes to implement an interface and D, in a file of its own, inherits C, the members of both
    /// answer the interface's once C implements it and neither once it no longer does - the passes' memory holding at each
    /// change what the whole link of the tree holds, none of a type with no base left.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_DispatchesAgainATypeDerivedFromOneWhoseBasesMovedInAnotherFile()
    {
        var face = File("i.t", [Type("I"), Member("I.Run", 0)]);
        var derived = File("d.t", [Type("D"), Member("D.Run", 0)], [Ref("D", CodeEdgeKinds.Inherits, "C")]);
        var plain = File("c.t", [Type("C"), Member("C.Run", 0)]);
        var implementing = File("c.t", [Type("C"), Member("C.Run", 0)], [Ref("C", CodeEdgeKinds.Implements, "I")]);
        var linked = CodeGraphLinker.Link([face, plain, derived], TreeRoots.Any);
        List<string[]> answered = [];

        foreach (var made in (CodeGraphFile[])[implementing, plain, implementing])
        {
            CodeGraphFile[] tree = [face, made, derived];
            var whole = CodeGraphLinker.Link(tree, TreeRoots.Any);
            linked = MadeAgain(linked, tree);

            answered.Add([.. linked.Edges.Where(edge => edge is { From: "t:I.Run", Kind: CodeEdgeKinds.Dispatches }).Select(edge => edge.To)]);
            Assert.Equal((whole.Memory!.Passes.Reads.Pairs.Count(), whole.Memory.Passes.Readers.Parts), (linked.Memory!.Passes.Reads.Pairs.Count(), linked.Memory.Passes.Readers.Parts));
        }

        string[][] expected = [["t:C.Run", "t:D.Run"], [], ["t:C.Run", "t:D.Run"]];
        Assert.Equal(expected, answered);
    }

    /// <summary>
    /// An edge the compilers of two files say - a type's parts in each - is made once, at the line of the one first in the
    /// paths' order; a link made again where that file goes, or no longer says it, makes it at the other's line, and where it
    /// says it again, at its own - the other file touched by none of those changes - as the whole link of each tree does.
    /// </summary>
    [Fact]
    public void AnEdgeTwoFilesSay_IsMadeAtTheLineOfTheFirst_AndAtTheOthersOnceTheFirstNoLongerSaysIt()
    {
        CodeGraphFile Saying(string path, int? line)
        {
            var file = File(path, []);
            return file with { Extract = file.Extract! with { Edges = line is { } at ? [new ExtractEdge("t:I.Go", "t:C.Go", CodeEdgeKinds.Dispatches, at)] : [] } };
        }

        IEnumerable<int> Lines(CodeGraphLinked linked) => linked.Edges.Where(edge => edge is { Kind: CodeEdgeKinds.Dispatches, From: "t:I.Go", To: "t:C.Go" }).Select(edge => edge.Line);

        var declared = File("d.t", [Type("I"), Member("I.Go", 0), Type("C"), Member("C.Go", 0)]);
        var (first, second, quiet) = (Saying("a.t", 3), Saying("b.t", 7), Saying("a.t", null));
        var whole = CodeGraphLinker.Link([first, second, declared], TreeRoots.Any);

        var gone = ChangeMade(whole, [], ["a.t"], [second, declared]);
        var silent = ChangeMade(whole, [quiet], [], [quiet, second, declared]);
        var again = ChangeMade(silent, [first], [], [first, second, declared]);

        Assert.Equal((int[])[3], Lines(whole));
        Assert.Equal((int[])[7], Lines(gone));
        Assert.Equal((int[])[7], Lines(silent));
        Assert.Equal((int[])[3], Lines(again));
    }

    /// <summary>
    /// A member only generated code declares is a node of its own while an edge names it, whichever file says that edge: a call
    /// a compiler bound to it, an edge said from it to what answers it, by a file's own code or by a project's - the edges
    /// joined at that one node however each file came. A link made again of the answer's file alone joins it to the call
    /// linked before, as the whole link of the tree does; where the call's file goes the node stays for the answers' edges,
    /// and where no file says any, it is gone.
    /// </summary>
    [Fact]
    public void AGeneratedMember_IsANodeWhileAnEdgeNamesIt_JoiningACallAndAnAnswerWhicheverFileSaysEither()
    {
        var id = CodeGraphGeneratedMember.Of("Lib", "M:Lib.IGo.Go");
        var use = File("use.t", [Member("Run", 0)], [Call("Run", "Go", 0) with { Targets = [id] }]);
        var answer = File("go.t", [Member("Go", 0)]);
        answer = answer with { Extract = answer.Extract! with { Edges = [new ExtractEdge(id, "t:Go", CodeEdgeKinds.Dispatches, 1)] } };
        var made = File("made.t", [Member("Help", 0)]);
        made = made with { Extract = made.Extract! with { Built = new ExtractBuilt("t", [], []) { Edges = [new ExtractEdge(id, "t:Help", CodeEdgeKinds.Calls, 1)] } } };
        IEnumerable<string> Joined(CodeGraphLinked linked)
            => linked.Symbols.Where(symbol => symbol.Kind == CodeNodeKinds.Generated).Select(symbol => $"{symbol.Id} [{string.Join(", ", symbol.Paths)}]")
                .Concat(linked.Edges.Where(edge => edge.From == id || edge.To == id).Select(edge => $"{edge.From} {edge.Kind} {edge.To}").Order(StringComparer.Ordinal).Reverse());
        var called = CodeGraphLinker.Link([use, made], TreeRoots.Any);

        var joined = ChangeMade(called, [answer], [], [use, made, answer]);
        var answered = ChangeMade(joined, [], ["use.t"], [made, answer]);
        var none = ChangeMade(answered, [], ["go.t", "made.t"], []);

        Assert.Equal([$"{id} []", $"t:Run {CodeEdgeKinds.Calls} {id}", $"{id} {CodeEdgeKinds.Calls} t:Help"], Joined(called));
        Assert.Equal([$"{id} []", $"t:Run {CodeEdgeKinds.Calls} {id}", $"{id} {CodeEdgeKinds.Dispatches} t:Go", $"{id} {CodeEdgeKinds.Calls} t:Help"], Joined(joined));
        Assert.Equal([$"{id} []", $"{id} {CodeEdgeKinds.Dispatches} t:Go", $"{id} {CodeEdgeKinds.Calls} t:Help"], Joined(answered));
        Assert.Empty(Joined(none));
    }

    /// <summary>
    /// What a prototype declares follows the body another file declares: a link made again where that body takes other
    /// arguments no longer declares it, and where it takes the prototype's again, or goes, declares it again or no longer -
    /// the prototype's file touched by none of those changes - as the whole link of each tree does.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_DeclaresAPrototypeAgain_WhereItsBodyChangedInAnotherFile()
    {
        var header = File("a.h", [Member("Run", 0) with { Prototype = true }]);
        CodeGraphFile Body(int arity) => File("b.c", [Member("Run", arity) with { Id = "t:Run~2" }]);
        IEnumerable<CodeEdge> Declared(CodeGraphLinked linked) => linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Declares);
        CodeEdge[] declares = [Edge("t:Run", "t:Run~2", CodeEdgeKinds.Declares, CodeConfidences.Unique)];

        var whole = CodeGraphLinker.Link([header, Body(0)], TreeRoots.Any);
        var other = MadeAgain(whole, [header, Body(1)]);
        var back = MadeAgain(other, [header, Body(0)]);
        var gone = ChangeMade(back, [], ["b.c"], [header]);

        Assert.Equal(declares, Declared(whole));
        Assert.Empty(Declared(other));
        Assert.Equal(declares, Declared(back));
        Assert.Empty(Declared(gone));
    }

    /// <summary>
    /// A link's edges stand in one order - by the id each leaves, then the id it reaches, its kind and its line - whatever
    /// found them and in what order: a file's declarations' edges, and the calls its member makes in the order it writes
    /// them, are listed by their ends; and a link made again from one that held the calls the other way lists them alike.
    /// </summary>
    [Fact]
    public void ALinksEdges_StandInOneOrder_WhateverFoundThemFirst()
    {
        var declared = File("b.t", [Member("Zeta", 0), Member("Beta", 0)]);
        var calls = File("a.t", [Member("Go", 0)], [Call("Go", "Zeta", 0), Call("Go", "Beta", 0)]);
        var linked = CodeGraphLinker.Link([calls, declared], TreeRoots.Any);
        (string From, string To, string Kind)[] ordered =
        [
            ("file:a.t", "t:Go", CodeEdgeKinds.Contains),
            ("file:b.t", "t:Beta", CodeEdgeKinds.Contains),
            ("file:b.t", "t:Zeta", CodeEdgeKinds.Contains),
            ("t:Go", "t:Beta", CodeEdgeKinds.Calls),
            ("t:Go", "t:Zeta", CodeEdgeKinds.Calls),
        ];

        Assert.Equal(ordered, linked.Edges.Select(edge => (edge.From, edge.To, edge.Kind)));

        var turned = File("a.t", [Member("Go", 0)], [Call("Go", "Beta", 0), Call("Go", "Zeta", 0)]);
        Assert.Equal(ordered, MadeAgain(CodeGraphLinker.Link([turned, declared], TreeRoots.Any), [calls, declared]).Edges.Select(edge => (edge.From, edge.To, edge.Kind)));
    }

    /// <summary>
    /// What a file's references found is taken again where what it asks of a declaration they found changed, though nothing
    /// the file holds did: a type named only to read a constant through it gives no edge of its own, and once the constant
    /// is a static field in the other file - or the static field a constant again - the link made again of that change alone
    /// names the type, or no longer does, as the whole link of the tree does.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_TakesAgainAUseOfATypeForItsConstants_WhereTheConstantChangedInAnotherFile()
    {
        CodeGraphFile Rules(string modifier) => File("rules.t", [Type("Rules"), Value("Rules.Mask", "int") with { Modifiers = [modifier] }]);
        var use = File("use.t", [Member("Go", 0)], [Ref("Go", CodeEdgeKinds.Uses, "Rules"), Ref("Go", CodeEdgeKinds.Uses, "Mask") with { Qualifier = new ExtractQualifier(CodeQualifierKinds.Type) { Link = 0 } }]);
        var (constant, field) = (Rules(CodeModifiers.Constant), Rules(CodeModifiers.Static));
        IEnumerable<string> Used(CodeGraphLinked linked) => linked.Edges.Where(edge => edge is { From: "t:Go", Kind: CodeEdgeKinds.Uses }).Select(edge => edge.To);
        var whole = CodeGraphLinker.Link([use, constant], TreeRoots.Any);

        var named = ChangeMade(whole, [field], [], [use, field]);
        var again = ChangeMade(named, [constant], [], [use, constant]);

        Assert.Equal(["t:Rules.Mask"], Used(whole));
        Assert.Equal(["t:Rules", "t:Rules.Mask"], Used(named));
        Assert.Equal(["t:Rules.Mask"], Used(again));
    }

    /// <summary>
    /// A reference a compiler bound is found again where what declares what it was bound to comes, changes or goes in another
    /// file, though its own file did not: bound to what no file holds it makes no edge; once a file declares it a type, the
    /// link made again of that change alone makes the call an instantiation of it; once the file makes it a member, a call of
    /// it; and once the file is gone, no edge again - each as the whole link of the tree does.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_FindsAgainABoundReference_WhereWhatItWasBoundToChangedInAnotherFile()
    {
        var use = File("use.t", [Member("Go", 0)], [Call("Go", "Make", 0) with { Targets = ["t:Make"] }]);
        var (type, member) = (File("make.t", [Type("Make")]), File("make.t", [Member("Make", 0)]));
        IEnumerable<(string To, string Kind)> Made(CodeGraphLinked linked) => linked.Edges.Where(edge => edge.From == "t:Go").Select(edge => (edge.To, edge.Kind));
        var unplaced = CodeGraphLinker.Link([use], TreeRoots.Any);

        var placed = ChangeMade(unplaced, [type], [], [type, use]);
        var changed = ChangeMade(placed, [member], [], [member, use]);
        var gone = ChangeMade(changed, [], ["make.t"], [use]);

        Assert.Equal([], Made(unplaced));
        Assert.Equal([("t:Make", CodeEdgeKinds.Instantiates)], Made(placed));
        Assert.Equal([("t:Make", CodeEdgeKinds.Calls)], Made(changed));
        Assert.Equal([], Made(gone));
    }

    /// <summary>
    /// What a link's memory keeps of what its findings read is what the findings it holds read, however many changes came
    /// before: after ten, twenty and thirty links each made again from the one before, each taking out of one file or giving
    /// it back what another's call finds - that call found again each time, its finding before let go of - the memory holds
    /// as many parts of reads. A memory that kept what a finding let go of read would grow with the history of changes.
    /// </summary>
    [Fact]
    public void ALinkMadeAgainAndAgain_KeepsWhatItsFindingsRead_HoweverManyChangesCameBefore()
    {
        var (declares, declaresNot) = (File("b.t", [Type("B"), Member("B.Area", 0)]), File("b.t", [Type("B")]));
        var made = File("d.t", [Type("D"), Member("D.Go", 0)], [Ref("D", CodeEdgeKinds.Inherits, "B"), Call("D.Go", "Area", 0)]);
        var parts = new List<int>();

        foreach (var changes in (int[])[10, 20, 30])
        {
            var linked = CodeGraphLinker.Link([declares, made], TreeRoots.Any);

            for (var change = 1; change <= changes; change++)
            {
                linked = MadeAgain(linked, [change % 2 == 0 ? declares : declaresNot, made]);
            }

            parts.Add(linked.Memory!.Reads.Parts);
        }

        Assert.Equal([parts[0], parts[0], parts[0]], parts);
    }

    /// <summary>
    /// A link made for its lookups alone, as a whole sync makes it, indexes nothing of what its findings and passes read, which only a link
    /// made from it asks: made then, once, and that link is the one made from a link that held it. Red where every sync, which ends with no
    /// such link, makes and holds it for none.
    /// </summary>
    [Fact]
    public void ALinkMadeForItsLookupsAlone_IndexesWhatItRead_OnlyForALinkMadeFromIt()
    {
        var (declares, declaresNot) = (File("b.t", [Type("B"), Member("B.Area", 0)]), File("b.t", [Type("B")]));
        var made = File("d.t", [Type("D"), Member("D.Go", 0)], [Ref("D", CodeEdgeKinds.Inherits, "B"), Call("D.Go", "Area", 0)]);
        var held = CodeGraphLinker.Link([declares, made], TreeRoots.Any);
        var whole = CodeGraphLinker.Whole([declares, made], TreeRoots.Any, null, indexed: false);

        Assert.True(held.Memory!.Indexed);
        Assert.Equal(held.Edges, whole.Edges);
        Assert.False(whole.Memory!.Indexed);
        Assert.Null(whole.Memory.Passes.Indexed);
        Assert.NotEmpty(whole.Memory.Findings);

        var again = CodeGraphLinker.Relink(whole, [declaresNot, made], TreeRoots.Any);

        Assert.Equal(CodeGraphLinker.Relink(held, [declaresNot, made], TreeRoots.Any).Edges, again.Edges);
        Assert.Equal(held.Memory.Reads.Parts, whole.Memory.Reads.Parts);
        Assert.Equal(held.Memory.Passes.Readers.Parts, whole.Memory.Passes.Readers.Parts);
        Assert.True(whole.Memory.Indexed);
        Assert.NotNull(again.Memory!.Passes.Indexed);
        Assert.NotEqual(0, again.Memory.Reads.Parts);
    }

    /// <summary>
    /// A link made again that runs fewer rounds of the bases than the one it is made from leaves what a base's reference
    /// found in the rounds it did not run to none made from it: T3 inherits the type nested in T2's base, T2 the one nested
    /// in T1's, so T3's base is found in the third round; T1 made to inherit a type that nests none ends the bases a round
    /// after the first, T3's reference not looked at, for nothing it read moved - but the call T3's member makes into its
    /// base found again, for T3's bases moved in a round that link did not run: no base holds what it names now, so it names
    /// it by the name alone, a doubt, as the whole link of the tree does; and a link made from that one, given a chain
    /// of its own that runs three rounds, finds T3's base nowhere, as the whole link of its tree does - where it would take
    /// what T3 found in the third round of the first link, had the second kept it.
    /// </summary>
    [Fact]
    public void ALinkMadeAgainFromOneThatRanFewerRounds_FindsTheBasesOfTheTreeAsItStands()
    {
        static CodeGraphFile Typed(string path, string type, string? name = null, string? through = null) => File(
            path,
            [Type(type)],
            name is null ? [] : [Ref(type, CodeEdgeKinds.Inherits, name) with { Qualifier = through is null ? null : Named(through) }],
            [Open("app")]);

        var deepest = Typed("t3.t", "app.T3", "N", "T2");
        CodeGraphFile[] chain =
        [
            File("deep.t", [Type("app.T0"), Type("app.T0.N"), Type("app.T0.N.N"), Member("app.T0.N.N.Deep", 0) with { Parent = "t:app.T0.N.N" }, Type("app.X")], scopes: [Open("app")]),
            Typed("t1.t", "app.T1", "T0"), Typed("t2.t", "app.T2", "N", "T1"),
            deepest with
            {
                Extract = deepest.Extract! with
                {
                    Nodes = [.. deepest.Extract.Nodes, Member("app.T3.Go", 0) with { Parent = "t:app.T3" }],
                    References = [.. deepest.Extract.References, Call("app.T3.Go", "Deep", 0) with { Line = 2 }],
                },
            },
        ];
        var other = Typed("t1.t", "app.T1", "X");
        CodeGraphFile[] own = [File("uu.t", [Type("app.U0"), Type("app.U0.M")], scopes: [Open("app")]), Typed("u1.t", "app.U1", "U0"), Typed("u2.t", "app.U2", "M", "U1")];

        var whole = CodeGraphLinker.Link(chain, TreeRoots.Any);
        var fewer = ChangeMade(whole, [other], [], [chain[0], other, .. chain[2..]]);
        var more = ChangeMade(fewer, own, [], [chain[0], other, .. chain[2..], .. own]);
        var call = new CodeEdge("t:app.T3.Go", "t:app.T0.N.N.Deep", CodeEdgeKinds.Calls, 2, CodeConfidences.Exact);

        // The edges are compared whole, as sure as each is: a link's edges are kept in the one order of edges, by place, so a
        // set's own look of one would find an edge of its place however sure it is.
        Assert.Equal([Edge("t:app.T3", "t:app.T0.N.N", CodeEdgeKinds.Inherits, CodeConfidences.Exact)], whole.Edges.Where(edge => edge is { From: "t:app.T3", Kind: CodeEdgeKinds.Inherits }));
        Assert.Equal([call], whole.Edges.Where(edge => edge.From == call.From));
        Assert.DoesNotContain(fewer.Edges, edge => edge is { From: "t:app.T3", Kind: CodeEdgeKinds.Inherits });

        // With no base that holds it, the call names its member by the name alone, a doubt, as the whole link of the tree has it.
        Assert.Equal([call with { Confidence = CodeConfidences.Doubted }], fewer.Edges.Where(edge => edge.From == call.From));
        Assert.DoesNotContain(more.Edges, edge => edge is { From: "t:app.T3", Kind: CodeEdgeKinds.Inherits });
        Assert.True(fewer.Memory!.Rounds.Count < whole.Memory!.Rounds.Count && fewer.Memory.Rounds.Count < more.Memory!.Rounds.Count);
    }

    /// <summary>
    /// A link made again by its change alone - the files come or changed, the paths gone - reads into its tree the files the
    /// change gave and no other, however many the tree holds: in trees of ten, twenty and thirty files beside three a
    /// directory's scope is given to, one file changed is one read and one gone none; and a change of the scope that directory
    /// names reads the file that names it and each file of its language under it whose scope its directory gives, three more,
    /// whatever else the tree holds; the three gone are none read, and their directory is gone from the tree the memory keeps.
    /// Each is the whole link of the tree as it then stands, as a link made again from every file of the tree is; a whole link
    /// reads every file.
    /// </summary>
    [Fact]
    public void ALinkMadeAgainByItsChange_ReadsTheFilesTheChangeReaches_HoweverManyTheTreeHolds()
    {
        static CodeGraphFile Names(string scope) => File("Shop/_Imports.t", [], imports: [Import(CodeImportForms.Directory, scope) with { Namespace = true }]);

        static CodeGraphFile Page(int at)
        {
            var page = File($"Shop/Pages/P{at}.t", [Type($"Shop.Pages.P{at}"), Member($"Shop.Pages.P{at}.Show", 0)], [Call($"Shop.Pages.P{at}.Show", "Go", 0)]);
            return page with { Extract = page.Extract! with { FolderScope = "Shop.Pages" } };
        }

        foreach (var size in (int[])[10, 20, 30])
        {
            CodeGraphFile[] tree = [Names("Shop"), .. Enumerable.Range(0, 3).Select(Page), .. Enumerable.Range(0, size).Select(at => File($"Other/O{at}.t", [Member($"Go{at}", 0)], [Call($"Go{at}", "Go", 0)]))];
            var whole = CodeGraphLinker.Link(tree, TreeRoots.Any);

            var changed = ChangeMade(whole, [File("Other/O0.t", [Member("Go", 0)])], [], [.. tree[..^size], File("Other/O0.t", [Member("Go", 0)]), .. tree[^(size - 1)..]]);
            var gone = ChangeMade(whole, [], ["Other/O1.t"], [.. tree.Where(file => file.Path != "Other/O1.t")]);
            var moved = ChangeMade(whole, [Names("Store")], [], [Names("Store"), .. tree[1..]]);
            var emptied = ChangeMade(whole, [], ["Shop/Pages/P0.t", "Shop/Pages/P1.t", "Shop/Pages/P2.t"], [tree[0], .. tree[4..]]);

            Assert.Equal((size + 4, 1, 0, 4, 0), (whole.Placed, changed.Placed, gone.Placed, moved.Placed, emptied.Placed));

            // A directory whose every file went is gone from the tree the memory keeps, which holds the tree as it stands.
            Assert.NotNull(whole.Memory!.Tree.Folder.Under("Shop/Pages/"));
            Assert.Null(emptied.Memory!.Tree.Folder.Under("Shop/Pages/"));
        }
    }

    /// <summary>
    /// A link made again by its change is refused, naming the path, where the change gives two files one path, where it gives
    /// a path both changed and gone, and where it takes out a path the tree does not hold - and where the link it is made from
    /// keeps nothing for one made again: nothing is linked.
    /// </summary>
    [Fact]
    public void ALinkMadeAgainByItsChange_IsRefused_WhereTheChangeDoesNotFitTheTree()
    {
        var linked = CodeGraphLinker.Link([File("a.t", [Member("Run", 0)])], TreeRoots.Any);

        Assert.Equal("two files of the tree have the path 'b.t' (Parameter 'changed')", Assert.Throws<ArgumentException>(() => CodeGraphLinker.RelinkChange(linked, [File("b.t", []), File("b.t", [])], [], TreeRoots.Any)).Message);
        Assert.Equal("the path 'a.t' is both given and gone (Parameter 'gone')", Assert.Throws<ArgumentException>(() => CodeGraphLinker.RelinkChange(linked, [File("a.t", [])], ["a.t"], TreeRoots.Any)).Message);
        Assert.Equal("the path 'c.t' is gone from a tree that does not hold it (Parameter 'gone')", Assert.Throws<ArgumentException>(() => CodeGraphLinker.RelinkChange(linked, [], ["c.t"], TreeRoots.Any)).Message);
        Assert.Equal("the link keeps nothing for one made again from it; link the whole tree (Parameter 'previous')", Assert.Throws<ArgumentException>(() => CodeGraphLinker.RelinkChange(linked with { Memory = null }, [], [], TreeRoots.Any)).Message);
    }

    /// <summary>
    /// A whole root is taken out of the tree of addresses only where it was put in: one never put in - its address none the
    /// tree holds, or one the tree holds by another root alone - and one taken out twice are a defect of what takes it out,
    /// told, never passed over to leave a broken tree to the next link.
    /// </summary>
    [Fact]
    public void AWholeRootNeverPutIn_IsRefusedWhereItIsTakenOut()
    {
        var put = new CodeGraphLinker.AddressRoot("x.org/v1", "s", Whole: true, Under: null, "s/a.t", 0);
        var places = CodeGraphLinker.AddressPlaces.Empty.ToBuilder();
        places.Put(put);

        Assert.Equal("the whole root 'x.org/v2' of 's/b.t' is taken out of places it was never put in", Assert.Throws<InvalidOperationException>(() => places.Take(put with { Prefix = "x.org/v2", Path = "s/b.t" })).Message);
        Assert.Equal("the whole root 'x.org/v1' of 's/b.t' is taken out of a place it was never put in", Assert.Throws<InvalidOperationException>(() => places.Take(put with { Path = "s/b.t" })).Message);

        places.Take(put);

        Assert.Equal("the whole root 'x.org/v1' of 's/a.t' is taken out of places it was never put in", Assert.Throws<InvalidOperationException>(() => places.Take(put)).Message);
    }

    /// <summary>
    /// A whole walk of what a link keeps is a step each entry it goes through, however it is written: every pair of a table -
    /// of the whole making and of the changes since - every list of a table of lists, every value of a set in no order and in
    /// its order; so a whole walk taken where a link made again is held to the steps of its change is seen by the rows that
    /// count them. Whether an ordered set holds any value, and its last, are read off its order, never a walk.
    /// </summary>
    [Fact]
    public void AWholeWalkOfWhatALinkKeeps_IsAStepEachEntry_HoweverItIsWritten()
    {
        var table = KeptTable<string, int>.Whole(new Dictionary<string, int>(StringComparer.Ordinal) { ["a"] = 1, ["b"] = 2, ["c"] = 3 }, StringComparer.Ordinal).ToBuilder();
        table.Remove("a");
        table.Set("d", 4);
        var changed = table.ToImmutable();
        var lists = KeptLists<string, int>.Whole(new Dictionary<string, List<int>>(StringComparer.Ordinal) { ["a"] = [1, 2], ["b"] = [3] }, StringComparer.Ordinal);
        var set = KeptCounts<string>.Whole(["c", "a", "a", "b"], StringComparer.Ordinal, StringComparer.Ordinal);
        var none = KeptCounts<string>.Whole([], StringComparer.Ordinal, StringComparer.Ordinal);

        Assert.Equal(["b", "c", "d"], changed.Pairs.Select(pair => pair.Key).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(5, DssHarness.Core.Work.Counted(() => _ = changed.Pairs.Count()));
        Assert.Equal(5, DssHarness.Core.Work.Counted(() => _ = changed.Pairs.Any(pair => pair.Value > 4)));
        Assert.Equal(2, DssHarness.Core.Work.Counted(() => _ = lists.Pairs.ToList()));
        Assert.Equal(3, DssHarness.Core.Work.Counted(() => _ = set.Values.Where(value => value != "a").ToList()));
        Assert.Equal(["a", "b", "c"], set.Ordered.ToArray());
        Assert.Equal(3, DssHarness.Core.Work.Counted(() => _ = set.Ordered.Where(value => value != "a").ToList()));
        Assert.Equal(1, DssHarness.Core.Work.Counted(() => _ = set.Ordered.First()));

        var last = string.Empty;
        Assert.Equal(0, DssHarness.Core.Work.Counted(() => Assert.True(set.TryLast(out last))));
        Assert.Equal("c", last);
        Assert.Equal(0, DssHarness.Core.Work.Counted(() => Assert.False(set.IsEmpty)));
        Assert.True(none.IsEmpty);
        Assert.False(none.TryLast(out _));
        Assert.Equal("the set keeps no order", Assert.Throws<InvalidOperationException>(() => KeptCounts<string>.Whole(["a"]).IsEmpty).Message);
    }

    /// <summary>
    /// What a link keeps while some owner holds it is held as often as it was put in, its coming and going told, and a take of
    /// what was not put in - or of more than was - is a defect of what takes it out: refused alike by the set of what is held,
    /// by the sums a link keeps, by a tree of names (how often a value's names come to a place), by a trie of dotted names,
    /// by an output's edges at each confidence and by the projects' sums of the link's tables, never a count that reads as
    /// held or a take passed over - one rule (<c>KeptCounts.Moved</c>), one message.
    /// </summary>
    [Fact]
    public void ATakeOfWhatWasNotPutIn_IsRefusedAlike_WhereverALinkCountsWhatIsHeld()
    {
        var held = KeptCounts<string>.Whole(["a", "a", "b"], StringComparer.Ordinal, StringComparer.Ordinal).ToBuilder();

        Assert.False(held.Remove("a"));
        Assert.True(held.Add("c"));
        Assert.False(held.Add("c", 2));
        Assert.True(held.Remove("c", 3));
        Assert.Equal("the count of 'b', 1, is taken out by 2: below none", Assert.Throws<InvalidOperationException>(() => held.Remove("b", 2)).Message);
        Assert.Equal("the count of 'd', 0, is taken out by 1: below none", Assert.Throws<InvalidOperationException>(() => held.Remove("d")).Message);
        Assert.Equal(["a", "b"], held.ToImmutable().Ordered.ToArray());
        Assert.Equal(1, held.CountOf("b"));

        var sums = KeptCounts.None.ToBuilder();
        KeptCounts.Add(sums, "calls", 2);

        Assert.Equal("the count of 'calls', 2, is taken out by 3: below none", Assert.Throws<InvalidOperationException>(() => KeptCounts.Add(sums, "calls", -3)).Message);
        Assert.Equal(2, sums["calls"]);

        // A value whose names come to a place twice is held there until taken out twice; one never put in there, or put in
        // and taken out, is refused, whether the place stands or not.
        var prefixes = KeptPrefixes.Empty.ToBuilder();
        prefixes.Put(["a"], "x", static _ => { });
        prefixes.Put(["a"], "x", static _ => { });
        prefixes.Put(["a"], "y", static _ => { });
        prefixes.Take(["a"], "x", static _ => { });

        Assert.Equal(["x", "y"], prefixes.ToImmutable().Of(["a"], stands: false, static _ => { }).ToArray());
        Assert.Equal("the count of '(0, a, z)', 0, is taken out by 1: below none", Assert.Throws<InvalidOperationException>(() => prefixes.Take(["a"], "z", static _ => { })).Message);

        prefixes.Take(["a"], "x", static _ => { });
        prefixes.Take(["a"], "y", static _ => { });

        Assert.Empty(prefixes.ToImmutable().Of(["a"], stands: false, static _ => { }));
        Assert.Equal("the count of '(0, a, x)', 0, is taken out by 1: below none", Assert.Throws<InvalidOperationException>(() => prefixes.Take(["a"], "x", static _ => { })).Message);

        // A dotted name taken out more often than it was put in, or never put in where another passes.
        var names = CodeGraphLinker.NameTrie.Empty.With((string[])["a.b", "a.b"], 1);

        Assert.Equal("the count of 'a.c', 0, is taken out by 1: below none", Assert.Throws<InvalidOperationException>(() => names.With((string[])["a.c"], -1)).Message);
        Assert.Equal("the count of 'a.b', 2, is taken out by 3: below none", Assert.Throws<InvalidOperationException>(() => names.With((string[])["a.b"], -3)).Message);
        Assert.True(names.With((string[])["a.b"], -1).Next["a"].Next["b"].Named);

        // A part that says, when it is taken out, an edge at a confidence it never gave it at: a defect of what takes it out.
        List<CodeEdge> edges = [new("t:A.Go", "t:B.Run", CodeEdgeKinds.Calls, 3, CodeConfidences.Exact)];
        var owner = OutputOwner.ReferencesOf("a.t");
        var output = KeptOutput.Whole([(owner, new OwnedOutput(edges, [], [], []))]).ToBuilder();
        edges[0] = edges[0] with { Confidence = CodeConfidences.Unique };

        Assert.Equal(
            "the count of 'CodeEdge { From = t:A.Go, To = t:B.Run, Kind = calls, Line = 3, Confidence = unique }', 0, is taken out by 1: below none",
            Assert.Throws<InvalidOperationException>(() => output.Replace(owner, null)).Message);

        // A file the tables never counted, taken out as one that says what the projects compile against is not seen, or as a
        // project that runs a generator.
        var file = new CodeGraphFile("p/p.t", "t", new FileExtract([]));
        var tables = CodeGraphLinker.LinkTables.Whole([]);
        var untold = new CodeGraphLinker.FileTables(file, new CodeGraphLinker.LinkedId("file:p/p.t")) { ProjectsUntold = true };
        var generating = new CodeGraphLinker.FileTables(file, new CodeGraphLinker.LinkedId("file:p/p.t")) { Project = new CodeProject("p/p.t", new FileExtract([])) { Generated = true } };

        Assert.Equal("the count of 'ProjectsUntold', 0, is taken out by 1: below none", Assert.Throws<InvalidOperationException>(() => tables.Changed([(untold, null)])).Message);
        Assert.Equal("the count of 'ProjectsGenerating', 0, is taken out by 1: below none", Assert.Throws<InvalidOperationException>(() => tables.Changed([(generating, null)])).Message);
    }

    /// <summary>
    /// Each lookup of the files' join is read as the one read of the link's keys named for it, and every read of the join
    /// stands for one lookup: the two lists are paired in one place (<c>CodeGraphLinker.ReadOf</c>), by name, never by their
    /// order, so a lookup put in one and not the other, or two swapped, is told here.
    /// </summary>
    [Fact]
    public void EachLookupOfTheFilesJoin_IsReadAsTheReadNamedForIt()
    {
        var lookups = Enum.GetValues<CodeFileJoin.Lookup>();
        string[] named = [.. lookups.Select(lookup => $"Join{lookup}")];

        string[] read = [.. lookups.Select(lookup => CodeGraphLinker.ReadOf(lookup).ToString())];
        Assert.Equal(named, read);
        Assert.Equal(named.Order(StringComparer.Ordinal), Enum.GetNames<CodeGraphLinker.Read>().Where(name => name.StartsWith("Join", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A link made again keeps the address roots of the files its change did not touch as the link it is made from left
    /// them, and changes those of the files it touched alone, each at its place among every root: a reference read from a
    /// file's own address reaches the first file, in its paths' order, whose address it makes as the tree stands - the next
    /// where the first's address moved, none where the file at it went, the first again where it came back - and an address
    /// no root's reaches any more leaves the tree of addresses, those still held kept. Each link is the whole link of its
    /// tree, the files the change touched alone tabled.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_KeepsTheAddressRootsOfTheTreeAsItStands_ChangedByTheFilesItsChangeTouched()
    {
        static CodeGraphFile At(string path, string address, params string[] references)
            => new(path, "t", new FileExtract([])
            {
                AddressRoots = [new(address, path[(path.LastIndexOf('/') + 1)..]) { Whole = true }],
                Imports = [.. references.Select(reference => Import(CodeImportForms.RelativeAddress, reference))],
            });

        static (string From, string To)[] Imported(CodeGraphLinked linked)
            => [.. linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).OrderBy(edge => edge.From, StringComparer.Ordinal).ThenBy(edge => edge.To, StringComparer.Ordinal).Select(edge => (edge.From, edge.To))];

        static int? Place(CodeGraphLinked linked, params string[] segments)
        {
            int? at = CodeGraphLinker.AddressPlaces.Top;

            foreach (var segment in segments)
            {
                at = at is { } from ? linked.Memory!.Tables.Places.Down(from, segment) : null;
            }

            return at;
        }

        var a = At("s/a.t", "https://x.org/v1/a.t", "b.t", "../v2/c.t");
        var (b, c, d) = (At("s/b.t", "https://x.org/v1/b.t"), At("t/c.t", "https://x.org/v2/c.t"), At("u/d.t", "https://x.org/v1/b.t"));
        var whole = CodeGraphLinker.Link([a, b, c, d], TreeRoots.Any);

        var moved = ChangeMade(whole, [At("s/b.t", "https://x.org/v3/b.t")], [], [a, At("s/b.t", "https://x.org/v3/b.t"), c, d]);
        var gone = ChangeMade(moved, [], ["t/c.t"], [a, At("s/b.t", "https://x.org/v3/b.t"), d]);
        var back = ChangeMade(gone, [b, c], [], [a, b, c, d]);

        Assert.Equal([("file:s/a.t", "file:s/b.t"), ("file:s/a.t", "file:t/c.t")], Imported(whole));
        Assert.Equal([("file:s/a.t", "file:t/c.t"), ("file:s/a.t", "file:u/d.t")], Imported(moved));
        Assert.Equal([("file:s/a.t", "file:u/d.t")], Imported(gone));
        Assert.Equal(Imported(whole), Imported(back));
        Assert.Equal((1, 0, 2), (moved.Tabled, gone.Tabled, back.Tabled));

        // The address of the file gone leaves the tree with it, up to the place another address passes; the others stand.
        Assert.NotNull(Place(moved, "https:", "", "x.org", "v2", "c.t"));
        Assert.Null(Place(gone, "https:", "", "x.org", "v2"));
        Assert.NotNull(Place(gone, "https:", "", "x.org", "v1", "b.t"));
        Assert.NotNull(Place(gone, "https:", "", "x.org", "v3", "b.t"));
        Assert.Null(gone.Memory!.Tables.Places.EndOf("https://x.org/v2/c.t"));
        Assert.NotNull(Place(back, "https:", "", "x.org", "v2", "c.t"));
    }

    /// <summary>
    /// References read from a file's own address are each walked from the file's own place in the tree of addresses by its
    /// own segments, never from the top of the address: a file at an address of a directory as many segments deep as it
    /// holds references, each to a file of its own name in that directory - none beside the file itself - and those files
    /// under one root of that directory, is linked in work linear in the references (<see cref="LinearWork.Holds"/>). Read
    /// from the whole address, each reference would cost the address, and the work grow with the square of their count.
    /// Each reference reaches its own file.
    /// </summary>
    [Fact]
    public void ReferencesReadFromALongOwnAddress_AreEachWalkedFromTheFilesOwnPlace_InWorkLinearInTheirCount()
    {
        static string Directory(int many) => "https://example.com/" + string.Concat(Enumerable.Repeat("a/long/directory/", many));

        static CodeGraphFile[] Tree(int many)
            =>
            [
                new("roots.t", "t", new FileExtract([]) { AddressRoots = [new ExtractAddressRoot(Directory(many), "vendor")] }),
                new("s/refs.t", "t", new FileExtract([])
                {
                    AddressRoots = [new(Directory(many) + "refs.t", "refs.t") { Whole = true }],
                    Imports = [.. Enumerable.Range(0, many).Select(at => Import(CodeImportForms.RelativeAddress, $"t{at}.t"))],
                }),
                .. Enumerable.Range(0, many).Select(at => new CodeGraphFile($"vendor/t{at}.t", "t", new FileExtract([]))),
            ];

        LinearWork.Holds(many => () => CodeGraphLinker.Link(Tree(many), TreeRoots.Any), 100, "references read from a long own address");

        Assert.Equal(
            [.. Enumerable.Range(0, 100).Select(at => ("file:s/refs.t", $"file:vendor/t{at}.t")).Order()],
            CodeGraphLinker.Link(Tree(100), TreeRoots.Any).Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).Select(edge => (edge.From, edge.To)).Order());
    }

    /// <summary>
    /// A reference to another authority (<c>//host/..</c>) read from a file's own address is resolved as RFC 3986 resolves a
    /// reference (section 5.2): the scheme the file's address has, the host and the path the reference's, its dot names taken
    /// out - so a file at an https address reaches the https file at that host and path, and one at an http address the http
    /// one, never the other.
    /// </summary>
    [Fact]
    public void AReferenceToAnotherAuthority_ReachesTheFileAtItsHost_ByTheSchemeOfTheAddressItIsReadFrom()
    {
        static CodeGraphFile At(string path, string address, params string[] references)
            => new(path, "t", new FileExtract([])
            {
                AddressRoots = [new(address, path[(path.LastIndexOf('/') + 1)..]) { Whole = true }],
                Imports = [.. references.Select(reference => Import(CodeImportForms.RelativeAddress, reference))],
            });

        var linked = CodeGraphLinker.Link(
        [
            At("s/a.t", "https://x.org/v1/a.t", "//y.org/v2/c.t", "//y.org/v2/../v3/./d.t"),
            At("p/a.t", "http://x.org/v1/a.t", "//y.org/v2/c.t"),
            At("s/c.t", "https://y.org/v2/c.t"), At("s/d.t", "https://y.org/v3/d.t"), At("p/c.t", "http://y.org/v2/c.t"),
        ], TreeRoots.Any);

        Assert.Equal(
            [("file:p/a.t", "file:p/c.t"), ("file:s/a.t", "file:s/c.t"), ("file:s/a.t", "file:s/d.t")],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).Select(edge => (edge.From, edge.To)).Order());
    }

    /// <summary>
    /// A reference read from a file's own address is resolved against an absolute address alone, as RFC 3986 resolves a
    /// reference (section 5.2): a schema at a web address that a package's name and an import map name too, and that names
    /// itself by a name of no scheme as well, with a reference its segments cannot read (a backslash in a name) that comes
    /// to no file, names nothing and the tree links; and so does a reference its segments read, with a root in the tree a
    /// web address could begin with. Read from a name of no scheme, either would fail the whole link.
    /// </summary>
    [Fact]
    public void AReferenceReadFromAFilesOwnAddress_IsResolvedAgainstAnAbsoluteAddressAlone_NeverAPackagesName()
    {
        static CodeGraphFile Schema(string reference) => new("pkg/person.t", "t", new FileExtract([])
        {
            AddressRoots = [new("https://example.com/schemas/person.t", "person.t") { Whole = true }, new("person", "person.t") { Whole = true }],
            Imports = [Import(CodeImportForms.RelativeAddress, reference)],
        });

        var package = new CodeGraphFile("pkg/package.t", "t", new FileExtract([]) { AddressRoots = [new("my-schemas", "person.t") { Whole = true }] });
        var mapping = new CodeGraphFile("pkg/paths.t", "t", new FileExtract([]) { AddressRoots = [new("@app/schema", "person.t") { Whole = true, Local = true }] });
        var web = new CodeGraphFile("paths.t", "t", new FileExtract([]) { AddressRoots = [new("h", "lib")] });

        CodeGraphFile[][] trees = [[Schema("defs\\common.t"), package, mapping], [Schema("common.t"), package, mapping, web]];

        foreach (var tree in trees)
        {
            var linked = CodeGraphLinker.Link(tree, TreeRoots.Any);
            Assert.DoesNotContain(linked.Edges, edge => edge.Kind == CodeEdgeKinds.Imports);
        }
    }

    /// <summary>
    /// A reference read from a file's own address is read from its absolute address alone, one way however it is read - by
    /// its own segments or by <c>Uri</c> from the whole address - so what it reaches is never decided by an unrelated file's
    /// root: a package whose name names the schema and, below it, another of its files gives the reference nothing to reach
    /// by that name, with or without a root in the tree a web address could begin with; and the file at the address the
    /// reference makes of the schema's absolute one is reached either way.
    /// </summary>
    [Fact]
    public void AReferenceReadFromAFilesOwnAddress_ReachesWhatItsAbsoluteAddressReaches_WithOrWithoutAWebRootInTheTree()
    {
        static CodeGraphFile Common(params ExtractAddressRoot[] roots) => new("pkg/common.t", "t", new FileExtract([]) { AddressRoots = roots });

        var schema = new CodeGraphFile("pkg/person.t", "t", new FileExtract([])
        {
            AddressRoots = [new("https://example.com/schemas/person.t", "person.t") { Whole = true }],
            Imports = [Import(CodeImportForms.RelativeAddress, "common.t")],
        });
        var package = new CodeGraphFile("pkg/package.t", "t", new FileExtract([])
        {
            AddressRoots = [new("my-schemas", "person.t") { Whole = true }, new("my-schemas/common.t", "common.t") { Whole = true }],
        });
        var web = new CodeGraphFile("paths.t", "t", new FileExtract([]) { AddressRoots = [new("h", "lib")] });
        var addressed = Common(new ExtractAddressRoot("https://example.com/schemas/common.t", "common.t") { Whole = true });

        foreach (var others in (CodeGraphFile[][])[[], [web]])
        {
            Assert.DoesNotContain(CodeGraphLinker.Link([schema, package, Common(), .. others], TreeRoots.Any).Edges, edge => edge.Kind == CodeEdgeKinds.Imports);
            Assert.Equal(
                [new CodeEdge("file:pkg/person.t", "file:pkg/common.t", CodeEdgeKinds.Imports, 1, CodeConfidences.Exact)],
                CodeGraphLinker.Link([schema, package, addressed, .. others], TreeRoots.Any).Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports));
        }
    }

    /// <summary>
    /// A reference read from a file's own address that is no web one - a URN, written as <c>Uri</c> writes it, whose scheme
    /// alone says so - is read from the whole address as <c>Uri</c> resolves it, never by its segments in the tree of
    /// addresses, whose third segment is a web address's host: it reaches the file at the address <c>Uri</c> makes of it,
    /// and none where <c>Uri</c> makes none - never the file whose address the tree holds below the schema's own.
    /// </summary>
    [Fact]
    public void AReferenceReadFromAnOwnAddressThatIsNoWebOne_IsReadFromTheWholeAddress_NeverByItsSegments()
    {
        const string Own = "urn:example:a/b/person.t";

        static CodeGraphFile At(string path, string address) => new(path, "t", new FileExtract([]) { AddressRoots = [new(address, CodeGraphIds.FileName(path)) { Whole = true }] });

        // The premises: the address is written as Uri writes it, so its scheme alone keeps it from its segments; and what Uri
        // makes of the reference, where it makes one, is the address of one of the files below.
        Assert.Equal(Own, new Uri(Own).AbsoluteUri);
        string[] addresses = ["urn:example:a/b/common.t", "urn:common.t"];
        var made = Uri.TryCreate(new Uri(Own), "common.t", out var uri) ? uri.AbsoluteUri : null;

        if (made is not null)
        {
            Assert.Contains(made, addresses);
        }

        var schema = new CodeGraphFile("pkg/person.t", "t", new FileExtract([])
        {
            AddressRoots = [new(Own, "person.t") { Whole = true }],
            Imports = [Import(CodeImportForms.RelativeAddress, "common.t")],
        });
        CodeGraphFile[] files = [schema, At("pkg/merged.t", addresses[0]), At("pkg/opaque.t", addresses[1]), At("pkg/below.t", $"{Own}/common.t")];

        (string, string, int)[] reached = made is null ? [] : [("file:pkg/person.t", made == addresses[0] ? "file:pkg/merged.t" : "file:pkg/opaque.t", 1)];

        Assert.Equal(reached, ImportEdges(CodeGraphLinker.Link(files, TreeRoots.Any)));
    }

    /// <summary>
    /// An import by an absolute path of the machine reaches the tree's file at that path where the tree's root begins it -
    /// its <c>.</c> passed over and its <c>..</c> taking off the name before it, the root compared as paths compare where the
    /// tree stands, a disk's path with either separator, on a tree on a disk one a single separator begins from that disk's
    /// root - and nothing where the root does not begin it.
    /// </summary>
    [Fact]
    public void AnImportByAPathOfTheMachine_ReachesTheTreesFileThere_WhereTheTreesRootBeginsIt()
    {
        var reader = new CodeGraphFile("cfg/.eslintrc.json", "json", new FileExtract([])
        {
            Imports =
            [
                new(CodeImportForms.Machine, "/work/tree/shared/base.json", 1),
                new(CodeImportForms.Machine, "/work/other/shared/base.json", 2),
                new(CodeImportForms.Machine, "/work/tree/./x/../shared/base.json", 3),
                new(CodeImportForms.Machine, "/work/Tree/shared/base.json", 4),
                new(CodeImportForms.Machine, "/work/tree", 5),
                new(CodeImportForms.Machine, "shared/base.json", 6),
            ],
        });
        CodeGraphFile[] files = [reader, new CodeGraphFile("shared/base.json", "json", new FileExtract([]))];

        static (string, string, int) Reached(int line) => ("file:cfg/.eslintrc.json", "file:shared/base.json", line);

        Assert.Equal([Reached(1), Reached(3)], ImportEdges(CodeGraphLinker.Link(files, root: new CodeGraphTreeRoot("/work/tree", () => StringComparer.Ordinal))));
        Assert.Equal([Reached(1), Reached(3), Reached(4)], ImportEdges(CodeGraphLinker.Link(files, root: new CodeGraphTreeRoot("/work/tree/", () => StringComparer.OrdinalIgnoreCase))));
        Assert.Empty(ImportEdges(CodeGraphLinker.Link(files, new CodeGraphTreeRoot("/work/elsewhere", () => StringComparer.Ordinal))));

        var disk = new CodeGraphFile("cfg/.eslintrc.json", "json", new FileExtract([]) { Imports = [new(CodeImportForms.Machine, "c:/Work/tree/shared/base.json", 1)] });

        Assert.Equal([Reached(1)], ImportEdges(CodeGraphLinker.Link([disk, files[1]], root: new CodeGraphTreeRoot("C:\\work\\tree", () => StringComparer.OrdinalIgnoreCase))));
        Assert.Equal([Reached(1), Reached(3), Reached(4)], ImportEdges(CodeGraphLinker.Link(files, root: new CodeGraphTreeRoot("C:\\work\\tree", () => StringComparer.OrdinalIgnoreCase))));
    }

    /// <summary>
    /// What a project's file names by a path of the machine - an MSBuild import, a file setuptools reads, one Composer loads
    /// first - each tool reads as it stands, whatever the directory it is joined to: the link reaches the tree's file there
    /// where the tree's root begins it, and nothing where it does not.
    /// </summary>
    [Fact]
    public void APathOfTheMachineAProjectsFileNames_ReachesTheTreesFileThere_WhereTheTreesRootBeginsIt()
    {
        (string Path, string Text)[] readers =
        [
            ("app/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\">\n<Import Project=\"/work/tree/build/common.props\" />\n</Project>\n"),
            ("py/pyproject.toml", "[tool.setuptools.dynamic]\nversion = { file = \"/work/tree/./py/../VERSION\" }\n"),
            ("php/composer.json", "{ \"autoload\": { \"files\": [\"/work/tree/src/helpers.php\"] } }\n"),
        ];
        CodeGraphFile[] files =
        [
            .. readers.Select(file => CodeGraphExtractors.OfThisBuild.ClaimantsOf(file.Path)[0].Extractor is var reader
                ? new CodeGraphFile(file.Path, reader.Language, reader.Extract(new CodeFileInput(file.Path, file.Text)))
                : null!),
            .. new[] { "build/common.props", "VERSION", "src/helpers.php" }.Select(path => new CodeGraphFile(path, "json", new FileExtract([]))),
        ];

        Assert.Equal(
            [("file:app/App.csproj", "file:build/common.props", 2), ("file:php/composer.json", "file:src/helpers.php", 1), ("file:py/pyproject.toml", "file:VERSION", 2)],
            ImportEdges(CodeGraphLinker.Link(files, new CodeGraphTreeRoot("/work/tree", () => StringComparer.Ordinal))));
        Assert.Empty(ImportEdges(CodeGraphLinker.Link(files, new CodeGraphTreeRoot("/work/elsewhere", () => StringComparer.Ordinal))));

        var disk = new ComposerExtractor().Extract(new CodeFileInput("php/composer.json", "{ \"autoload\": { \"files\": [\"C:\\\\work\\\\tree\\\\src\\\\helpers.php\"] } }\n"));

        Assert.Equal("C:/work/tree/src/helpers.php", Assert.Single(disk.Imports, import => import.Form == CodeImportForms.Machine).Target);
    }

    /// <summary>
    /// A link made again of a tree that stands elsewhere than the one the link it is made from read finds each import by the
    /// machine's path again, though no file changed - what the tree's root reached before reaching nothing now, and what it
    /// reached nothing for a file now - and gives what a whole link of the tree where it now stands gives: those imports'
    /// pass alone made again, and none where the tree stands where it stood.
    /// </summary>
    [Fact]
    public void ALinkMadeAgainOfATreeStandingElsewhere_FindsEachImportByAPathOfTheMachineAgain()
    {
        var reader = new CodeGraphFile("cfg/.eslintrc.json", "json", new FileExtract([])
        {
            Imports = [new(CodeImportForms.Machine, "/one/shared/base.json", 1), new(CodeImportForms.Machine, "/two/shared/base.json", 2)],
        });
        CodeGraphFile[] files = [reader, new CodeGraphFile("shared/base.json", "json", new FileExtract([]))];
        var one = CodeGraphLinker.Link(files, root: new CodeGraphTreeRoot("/one", () => StringComparer.Ordinal));
        var two = new CodeGraphTreeRoot("/two", () => StringComparer.Ordinal);

        Assert.Equal([("file:cfg/.eslintrc.json", "file:shared/base.json", 1)], ImportEdges(one));
        var moved = CodeGraphLinker.Relink(one, files, root: two);
        var same = CodeGraphLinker.Relink(one, files, root: new CodeGraphTreeRoot("/one", () => StringComparer.Ordinal));

        Assert.Equal([("file:cfg/.eslintrc.json", "file:shared/base.json", 2)], ImportEdges(moved));
        Assert.Equal(ImportEdges(CodeGraphLinker.Link(files, root: two)), ImportEdges(CodeGraphLinker.RelinkChange(one, [], [], root: two)));

        // Linear in what read where the tree stands: the one file's imports passed again where it moved, and nothing where it did not.
        Assert.Equal((1, 0), (moved.Passed, same.Passed));
        Assert.Equal(ImportEdges(one), ImportEdges(same));
    }

    /// <summary>
    /// No link is made of a tree that stands nowhere: a link, whole or made again from another, is told where the tree stands,
    /// and one told none is refused before anything is read - so an import by the machine's absolute path never names nothing
    /// for want of a root.
    /// </summary>
    [Fact]
    public void ALinkToldNoRoot_IsRefused_SoAnImportByAPathOfTheMachineNeverNamesNothingForWantOfOne()
    {
        CodeGraphFile[] files = [new CodeGraphFile("shared/base.json", "json", new FileExtract([]))];
        var linked = CodeGraphLinker.Link(files, TreeRoots.Any);

        Assert.Equal("root", Assert.Throws<ArgumentNullException>(() => CodeGraphLinker.Link(files, null!)).ParamName);
        Assert.Equal("root", Assert.Throws<ArgumentNullException>(() => CodeGraphLinker.Relink(linked, files, null!)).ParamName);
        Assert.Equal("root", Assert.Throws<ArgumentNullException>(() => CodeGraphLinker.RelinkChange(linked, [], [], null!)).ParamName);
    }

    /// <summary>
    /// A reference read from a file's own address names the file an address import of the address it makes names, however
    /// it is read: a schema whose address an import map's prefix root begins reaches the file under that root's directory
    /// that a reference read by its own segments makes, and the one a reference to its own host (<c>//host/..</c>), read
    /// from the whole address, makes - with or without a root in the tree a web address could begin with, which decides
    /// nothing of how another file's reference is read. With the prefix made shorter, ending within the address of the
    /// schema's own directory, each reaches the file under it that what follows the prefix names; moved away, nothing;
    /// moved back, each its file again - each link the whole link of its tree.
    /// </summary>
    [Fact]
    public void AReferenceReadFromAFilesOwnAddress_ReachesTheFileUnderAPrefixRootItBeginsWith_HoweverItIsRead()
    {
        static CodeGraphFile Paths(string prefix) => new("paths.t", "t", new FileExtract([]) { AddressRoots = [new(prefix, "vendor")] });

        var schema = new CodeGraphFile("pkg/person.t", "t", new FileExtract([])
        {
            AddressRoots = [new("https://example.com/schemas/person.t", "person.t") { Whole = true }],
            Imports = [Import(CodeImportForms.RelativeAddress, "defs/common.t"), Import(CodeImportForms.RelativeAddress, "//example.com/schemas/name.t") with { Line = 2 }],
        });
        var web = new CodeGraphFile("web.t", "t", new FileExtract([]) { AddressRoots = [new("h", "lib")] });
        CodeGraphFile[] vendored =
        [
            new("vendor/defs/common.t", "t", new FileExtract([])), new("vendor/name.t", "t", new FileExtract([])),
            new("vendor/schemas/defs/common.t", "t", new FileExtract([])), new("vendor/schemas/name.t", "t", new FileExtract([])),
        ];
        (string, string, int)[] reached = [("file:pkg/person.t", "file:vendor/defs/common.t", 1), ("file:pkg/person.t", "file:vendor/name.t", 2)];
        (string, string, int)[] shorter = [("file:pkg/person.t", "file:vendor/schemas/defs/common.t", 1), ("file:pkg/person.t", "file:vendor/schemas/name.t", 2)];

        foreach (var others in (CodeGraphFile[][])[[], [web]])
        {
            var whole = CodeGraphLinker.Link([schema, Paths("https://example.com/schemas/"), .. vendored, .. others], TreeRoots.Any);
            var shortened = ChangeMade(whole, [Paths("https://example.com/")], [], [schema, Paths("https://example.com/"), .. vendored, .. others]);
            var moved = ChangeMade(shortened, [Paths("https://example.com/other/")], [], [schema, Paths("https://example.com/other/"), .. vendored, .. others]);
            var back = ChangeMade(moved, [Paths("https://example.com/schemas/")], [], [schema, Paths("https://example.com/schemas/"), .. vendored, .. others]);

            Assert.Equal(reached, ImportEdges(whole));
            Assert.Equal(shorter, ImportEdges(shortened));
            Assert.Empty(ImportEdges(moved));
            Assert.Equal(reached, ImportEdges(back));
        }
    }

    /// <summary>
    /// A reference read from a directory's own address - one that ends with <c>/</c> - is read from that directory, as RFC
    /// 3986 merges a reference with the address's path up to its last <c>/</c> (section 5.2.3): a schema at
    /// <c>https://example.com/defs/</c> reaches by <c>common.t</c> the file at <c>https://example.com/defs/common.t</c>, and
    /// by <c>../top.t</c> the one at <c>https://example.com/top.t</c>, with or without a root in the tree a web address could
    /// begin with.
    /// </summary>
    [Fact]
    public void AReferenceReadFromADirectorysOwnAddress_IsReadFromThatDirectory_HoweverItIsRead()
    {
        static CodeGraphFile At(string path, string address, params string[] references)
            => new(path, "t", new FileExtract([])
            {
                AddressRoots = [new(address, path[(path.LastIndexOf('/') + 1)..]) { Whole = true }],
                Imports = [.. references.Select((reference, at) => Import(CodeImportForms.RelativeAddress, reference) with { Line = at + 1 })],
            });

        var web = new CodeGraphFile("web.t", "t", new FileExtract([]) { AddressRoots = [new("h", "lib")] });

        foreach (var others in (CodeGraphFile[][])[[], [web]])
        {
            Assert.Equal(
                [("file:pkg/index.t", "file:pkg/common.t", 1), ("file:pkg/index.t", "file:top.t", 2)],
                ImportEdges(CodeGraphLinker.Link(
                [
                    At("pkg/index.t", "https://example.com/defs/", "common.t", "../top.t"),
                    At("pkg/common.t", "https://example.com/defs/common.t"),
                    At("top.t", "https://example.com/top.t"),
                    .. others,
                ], TreeRoots.Any)));
        }
    }

    /// <summary>
    /// A reference read from a file's own address that has a query is read from that address's path up to its last <c>/</c>, as
    /// RFC 3986 merges one (section 5.2.3), whatever the query holds - a <c>/</c> in it parts no directory: a schema at
    /// <c>https://example.com/v1/order.t?from=a/b</c> reaches by <c>item.t</c> the file at <c>https://example.com/v1/item.t</c>,
    /// and by <c>../top.t</c> the one at <c>https://example.com/top.t</c>; one that is a directory's with a query reads from
    /// that directory; and a reference that climbs and has a query of its own names the directory above with it - one whose
    /// dots are percent-encoded (<c>%2e%2e</c>), which an address reads as the dots they are, climbing as one written with dots
    /// does, with a query or without. Each with or without a root in the tree a web address could begin with, and so with the
    /// file of that address changed, a link made again from the first. Red where the query's <c>/</c> parts the address the tree
    /// of addresses holds, or a <c>..</c> before a query, or an encoded one, is a name.
    /// </summary>
    [Theory]
    [InlineData("https://example.com/v1/order.t?v=1")]
    [InlineData("https://example.com/v1/order.t?from=a/b")]
    [InlineData("https://example.com/v1/order.t?/../../x/")]
    [InlineData("https://example.com/v1/?from=a/b")]
    public void AReferenceReadFromAnOwnAddressWithAQuery_IsReadFromItsPathsDirectory_WhateverTheQueryHolds(string own)
    {
        static CodeGraphFile At(string path, string address, params string[] references)
            => new(path, "t", new FileExtract([])
            {
                AddressRoots = [new(address, path[(path.LastIndexOf('/') + 1)..]) { Whole = true }],
                Imports = [.. references.Select((reference, at) => Import(CodeImportForms.RelativeAddress, reference) with { Line = at + 1 })],
            });

        var web = new CodeGraphFile("web.t", "t", new FileExtract([]) { AddressRoots = [new("h", "lib")] });

        foreach (var others in (CodeGraphFile[][])[[], [web]])
        {
            CodeGraphFile[] tree =
            [
                At("pkg/order.t", own, "item.t", "../top.t", "..?v=2", "%2e%2e/end.t", "%2E%2e?v=3"),
                At("pkg/item.t", "https://example.com/v1/item.t"),
                At("top.t", "https://example.com/top.t"),
                At("home.t", "https://example.com/?v=2"),
                At("end.t", "https://example.com/end.t"),
                At("other.t", "https://example.com/?v=3"),
                .. others,
            ];
            var linked = CodeGraphLinker.Link(tree, TreeRoots.Any);

            Assert.Equal(
                [
                    ("file:pkg/order.t", "file:end.t", 4), ("file:pkg/order.t", "file:home.t", 3), ("file:pkg/order.t", "file:other.t", 5),
                    ("file:pkg/order.t", "file:pkg/item.t", 1), ("file:pkg/order.t", "file:top.t", 2),
                ],
                ImportEdges(linked));

            // Its address taken out of the tree of addresses and put in again: what it reads is as it was, and all of it goes with it.
            CodeGraphFile[] gone = [.. tree.Where(file => file.Path != "pkg/order.t")];
            var without = ChangeMade(linked, [], ["pkg/order.t"], gone);

            Assert.Empty(ImportEdges(without));
            Assert.Equal(ImportEdges(linked), ImportEdges(ChangeMade(without, [tree[0]], [], tree)));
        }
    }

    /// <summary>
    /// A reference read from a file's own address names nothing where it makes that address again, nor where it comes to
    /// the file itself by another address, as the file's own name names nothing - however it is read: two schemas that share
    /// one address, each reading it again by its segments and one by a reference to its own host, read from the whole
    /// address, and one reading an address another file maps to it, give no edge, with or without a root in the tree a web
    /// address could begin with.
    /// </summary>
    [Fact]
    public void AReferenceReadFromAFilesOwnAddress_NamesNeitherThatAddressNorTheFileItself_HoweverItIsRead()
    {
        static CodeGraphFile Schema(string path, params string[] references)
            => new(path, "t", new FileExtract([])
            {
                AddressRoots = [new("https://example.com/schemas/person.t", "person.t") { Whole = true }],
                Imports = [.. references.Select(reference => Import(CodeImportForms.RelativeAddress, reference))],
            });

        var map = new CodeGraphFile("map.t", "t", new FileExtract([]) { AddressRoots = [new("https://example.com/x/self.t", "b/person.t") { Whole = true }] });
        var web = new CodeGraphFile("web.t", "t", new FileExtract([]) { AddressRoots = [new("h", "lib")] });

        foreach (var others in (CodeGraphFile[][])[[], [web]])
        {
            Assert.Empty(ImportEdges(CodeGraphLinker.Link([Schema("a/person.t", "person.t"), Schema("b/person.t", "person.t", "../x/self.t", "//example.com/schemas/person.t"), map, .. others], TreeRoots.Any)));
        }
    }

    /// <summary>
    /// A reference with no path read from a file's own address is that address - an empty one, which names nothing - or its
    /// path with the reference's query, as RFC 3986 reads a reference whose path is empty (section 5.2.2), never the
    /// directory the address is in: a schema reading both reaches the file whose address is its own with that query alone,
    /// never the one at its directory's address, with or without a root in the tree a web address could begin with.
    /// </summary>
    [Fact]
    public void AReferenceWithNoPath_ReadFromAFilesOwnAddress_IsThatAddressWithItsQuery_NeverItsDirectory()
    {
        static CodeGraphFile At(string path, string address, params string[] references)
            => new(path, "t", new FileExtract([])
            {
                AddressRoots = [new(address, path[(path.LastIndexOf('/') + 1)..]) { Whole = true }],
                Imports = [.. references.Select((reference, at) => Import(CodeImportForms.RelativeAddress, reference) with { Line = at + 1 })],
            });

        var web = new CodeGraphFile("web.t", "t", new FileExtract([]) { AddressRoots = [new("h", "lib")] });

        foreach (var others in (CodeGraphFile[][])[[], [web]])
        {
            Assert.Equal(
                [("file:pkg/person.t", "file:pkg/v2.t", 2)],
                ImportEdges(CodeGraphLinker.Link(
                [
                    At("pkg/person.t", "https://example.com/schemas/person.t", string.Empty, "?v=2"),
                    At("pkg/index.t", "https://example.com/schemas/"),
                    At("pkg/v2.t", "https://example.com/schemas/person.t?v=2"),
                    .. others,
                ], TreeRoots.Any)));
        }
    }

    /// <summary>
    /// An import map's name that is an absolute address is the map's file's word for the file it names, never that file's own
    /// address (<c>AddressRoot.Own</c>): a schema a page maps an address to reads its references from its own
    /// <c>$id</c> alone, so one that names no file from there names none - never the file the map's address would make
    /// it, nor what the map maps the address the reference makes to, for a map maps what scripts import - while an address import of the map's address still reaches the schema, and the map's own file reads
    /// nothing from the addresses it maps, which are none of its own either; and so with the map's file changed, a link
    /// made again from the first.
    /// </summary>
    [Fact]
    public void AnImportMapsNameThatIsAnAbsoluteAddress_IsNoFilesOwnAddress()
    {
        static CodeGraphFile Mapping(int line) => new("page.t", "t", new FileExtract([])
        {
            AddressRoots =
            [
                new("https://example.com/vendor/x.t", "schemas/person.t") { Whole = true, Local = true },
                new("https://example.com/vendor/common.t", "vendor/common.t") { Whole = true, Local = true },
                new("https://example.com/schemas/common.t", "vendor/common.t") { Whole = true, Local = true },
            ],
            Imports = [Import(CodeImportForms.Address, "https://example.com/vendor/common.t") with { Line = line }, Import(CodeImportForms.RelativeAddress, "common.t") with { Line = 5 }],
        });

        CodeGraphFile[] others =
        [
            new("schemas/person.t", "t", new FileExtract([])
            {
                AddressRoots = [new("https://example.com/schemas/person.t", "person.t") { Whole = true }],
                Imports = [Import(CodeImportForms.RelativeAddress, "common.t")],
            }),
            new("vendor/common.t", "t", new FileExtract([])),
            new("use.t", "t", new FileExtract([]) { Imports = [Import(CodeImportForms.Address, "https://example.com/vendor/x.t")] }),
        ];

        var linked = CodeGraphLinker.Link([Mapping(1), .. others], TreeRoots.Any);
        var again = ChangeMade(linked, [Mapping(2)], [], [Mapping(2), .. others]);

        Assert.Equal([("file:page.t", "file:vendor/common.t", 1), ("file:use.t", "file:schemas/person.t", 1)], ImportEdges(linked));
        Assert.Equal([("file:page.t", "file:vendor/common.t", 2), ("file:use.t", "file:schemas/person.t", 1)], ImportEdges(again));
    }

    /// <summary>
    /// A reference read from a file's own address not written as <c>Uri</c> writes it - its scheme and host in capitals,
    /// its port the scheme's own - is read as <c>Uri</c> reads that address, from the whole of it: a schema whose root says
    /// <c>HTTPS://Example.com:443/v1/order.t</c> reaches by <c>item.t</c> the file at <c>https://example.com/v1/item.t</c>,
    /// never the one at that address as the root writes it, with or without a root in the tree a web address could begin with.
    /// </summary>
    [Fact]
    public void AReferenceReadFromAnOwnAddressNotWrittenAsUriWritesIt_IsReadAsUriReadsIt()
    {
        static CodeGraphFile At(string path, string address, params string[] references)
            => new(path, "t", new FileExtract([])
            {
                AddressRoots = [new(address, path[(path.LastIndexOf('/') + 1)..]) { Whole = true }],
                Imports = [.. references.Select(reference => Import(CodeImportForms.RelativeAddress, reference))],
            });

        var web = new CodeGraphFile("web.t", "t", new FileExtract([]) { AddressRoots = [new("h", "lib")] });

        foreach (var others in (CodeGraphFile[][])[[], [web]])
        {
            Assert.Equal(
                [("file:pkg/order.t", "file:pkg/item.t", 1)],
                ImportEdges(CodeGraphLinker.Link(
                [
                    At("pkg/order.t", "HTTPS://Example.com:443/v1/order.t", "item.t"),
                    At("pkg/item.t", "https://example.com/v1/item.t"),
                    At("pkg/written.t", "HTTPS://Example.com:443/v1/item.t"),
                    .. others,
                ], TreeRoots.Any)));
        }
    }

    /// <summary>The <c>imports</c> edges of <paramref name="linked"/>, each by the files it joins and its line, in ordinal order.</summary>
    private static (string From, string To, int Line)[] ImportEdges(CodeGraphLinked linked)
        => [.. linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).Select(edge => (edge.From, edge.To, edge.Line)).OrderBy(edge => edge.From, StringComparer.Ordinal).ThenBy(edge => edge.To, StringComparer.Ordinal).ThenBy(edge => edge.Line)];

    /// <summary>
    /// The prefix roots an address import begins with are found a step a character of the address, never among every root
    /// the tree holds (<c>LinkTables.PrefixRoots</c>): in trees whose paths file declares ten, twenty and thirty prefix
    /// roots, the file whose import is read through one changed takes as many steps at every size (each step counted, by
    /// <c>Work.Counted</c>), the import reaching the file under its root; and with the paths file changed - a root gone, and
    /// the one the import was read through given a shorter prefix, under which what follows it names no file - each link is
    /// the whole link of its tree.
    /// </summary>
    [Fact]
    public void AnAddressImport_FindsThePrefixesItBeginsWith_InStepsOfItsCharacters_HoweverManyRootsTheTreeHolds()
    {
        static CodeGraphFile Paths(int roots, string last) => new("paths.t", "t", new FileExtract([])
        {
            AddressRoots = [.. Enumerable.Range(0, roots).Select(at => new ExtractAddressRoot($"p{at}:", "far")), new ExtractAddressRoot(last, "lib")],
        });
        static CodeGraphFile Use(int line) => File("use.t", [Member("Go", 0)], imports: [Import(CodeImportForms.Address, "pkg:a.t") with { Line = line }]);

        List<long> steps = [];

        foreach (var size in (int[])[10, 20, 30])
        {
            var lib = File("lib/a.t", [Type("A")]);
            var whole = CodeGraphLinker.Link([Use(1), Paths(size, "pkg:"), lib], TreeRoots.Any);
            CodeGraphLinked? changed = null;

            steps.Add(DssHarness.Core.Work.Counted(() => changed = CodeGraphLinker.RelinkChange(whole, [Use(2)], [], TreeRoots.Any)));

            Same(CodeGraphLinker.Link([Use(2), Paths(size, "pkg:"), lib], TreeRoots.Any), changed!);
            EdgeAssert.Held(new CodeEdge("file:use.t", "file:lib/a.t", CodeEdgeKinds.Imports, 2, CodeConfidences.Exact), changed!);

            var moved = ChangeMade(changed!, [Paths(size - 1, "pk")], [], [Use(2), Paths(size - 1, "pk"), lib]);
            Assert.DoesNotContain(moved.Edges, edge => edge.Kind == CodeEdgeKinds.Imports);
        }

        Assert.Equal(steps[0], steps[1]);
        Assert.Equal(steps[0], steps[2]);
    }

    /// <summary>
    /// An address under a package whose root holds what its exports give (<see cref="ExtractAddressRoot.Exports"/>) names the
    /// file the one key it picks makes of it, found in steps of the address's characters however many patterns the package
    /// writes: in trees whose package writes ten, twenty and thirty keys with text after their <c>*</c>, the file whose import
    /// is read through one changed takes as many steps at every size (each step counted, by <c>Work.Counted</c>), each link the
    /// whole link of its tree; and with the package's file changed - a pattern gone, and the one the import was read through
    /// given other text after its <c>*</c> - the import finds what the key it picks then gives.
    /// </summary>
    [Fact]
    public void AnAddressUnderAPackage_FindsTheKeyItPicks_InStepsOfItsCharacters_HoweverManyPatternsThePackageWrites()
    {
        static CodeGraphFile Package(int patterns, string last) => new("p/package.t", "t", new FileExtract([])
        {
            AddressRoots =
            [
                new ExtractAddressRoot("p/", ".")
                {
                    Exports = [.. Enumerable.Range(0, patterns).Select(at => new ExtractExport($"./{at}/*.u", [$"./far{at}/*.t"])), new ExtractExport("./*", ["./all/*.t"]), new ExtractExport(last, ["./lib/*/*.t"])],
                },
            ],
        });
        static CodeGraphFile Use(int line) => File("use.t", [Member("Go", 0)], imports: [Import(CodeImportForms.Address, "p/k/a.u") with { Line = line }]);

        List<long> steps = [];

        foreach (var size in (int[])[10, 20, 30])
        {
            CodeGraphFile[] files = [File("p/lib/a/a.t", [Type("A")]), File("p/all/k/a.u.t", [Type("B")])];
            var whole = CodeGraphLinker.Link([Use(1), Package(size, "./k/*.u"), .. files], TreeRoots.Any);
            CodeGraphLinked? changed = null;

            steps.Add(DssHarness.Core.Work.Counted(() => changed = CodeGraphLinker.RelinkChange(whole, [Use(2)], [], TreeRoots.Any)));

            Same(CodeGraphLinker.Link([Use(2), Package(size, "./k/*.u"), .. files], TreeRoots.Any), changed!);
            Assert.Equal([("file:use.t", "file:p/lib/a/a.t", 2)], ImportEdges(changed!));

            var moved = ChangeMade(changed!, [Package(size - 1, "./k/*.v")], [], [Use(2), Package(size - 1, "./k/*.v"), .. files]);
            Assert.Equal([("file:use.t", "file:p/all/k/a.u.t", 2)], ImportEdges(moved));
        }

        Assert.Equal(steps[0], steps[1]);
        Assert.Equal(steps[0], steps[2]);
    }

    /// <summary>
    /// The key an address under a package picks decides (<see cref="PackageExports"/>): while the tree holds none of its
    /// targets, and where it has none, the address names no file, though another key takes it and its file stands - and a
    /// link made again finds the first of the key's targets the tree then holds, as each comes and goes, each link the whole
    /// link of its tree.
    /// </summary>
    [Fact]
    public void TheKeyAnAddressPicks_DecidesWhereItsFileIsMissing_AndIsReadAgainAsItComesAndGoes()
    {
        static CodeGraphFile At(string path) => File(path, []);

        var package = new CodeGraphFile("p/package.t", "t", new FileExtract([])
        {
            AddressRoots = [new ExtractAddressRoot("p/", ".") { Exports = [new ExtractExport("./*", ["./src/*.t"]), new ExtractExport("./x", ["./dist/x.t", "./out/x.t"]), new ExtractExport("./none", [])] }],
        });
        CodeGraphFile[] files =
        [
            package, At("p/src/x.t"), At("p/src/y.t"), At("p/src/none.t"),
            File("use.t", [Member("Go", 0)], imports: [Import(CodeImportForms.Address, "p/x"), Import(CodeImportForms.Address, "p/y") with { Line = 2 }, Import(CodeImportForms.Address, "p/none") with { Line = 3 }]),
        ];
        (string, string, int) other = ("file:use.t", "file:p/src/y.t", 2);
        var (dist, output) = (At("p/dist/x.t"), At("p/out/x.t"));

        var missing = CodeGraphLinker.Link(files, TreeRoots.Any);
        Assert.Equal([other], ImportEdges(missing));

        var second = ChangeMade(missing, [output], [], [.. files, output]);
        Assert.Equal([("file:use.t", "file:p/out/x.t", 1), other], ImportEdges(second));

        var first = ChangeMade(second, [dist], [], [.. files, output, dist]);
        Assert.Equal([("file:use.t", "file:p/dist/x.t", 1), other], ImportEdges(first));

        var gone = ChangeMade(first, [], ["p/dist/x.t", "p/out/x.t"], files);
        Assert.Equal([other], ImportEdges(gone));
    }

    /// <summary>The file at <paramref name="path"/> of a project whose path mappings are <paramref name="mappings"/>, from its own directory, each path taken as it is named.</summary>
    private static CodeGraphFile Project(string path, params (string Pattern, string[] Places)[] mappings) => new(path, "t", new FileExtract([])
    {
        PathMappings = new ExtractPathMappings(".", [.. mappings.Select(mapping => new ExtractPathMapping(mapping.Pattern, mapping.Places))], [new ExtractEnding([string.Empty], [])]),
    });

    /// <summary>The file at <paramref name="path"/> whose one call is of <c>Run</c> through its import of <paramref name="name"/> as a project maps it, on <paramref name="line"/>.</summary>
    private static CodeGraphFile Mapped(string path, string name, int line = 1, bool typescript = false)
        => File(path, [Member("Go", 0)], [Call("Go", "Run", 0, Prefix("p"))], imports: [Import(CodeImportForms.Mapped, name) with { Prefix = "p", Line = line, TypeScript = typescript }]);

    /// <summary>
    /// A name a project maps (<see cref="CodeImportForms.Mapped"/>) names the file the one pattern it picks makes of it, for
    /// the files in the project's directory and below it alone, found in steps of the name's characters however many patterns
    /// the project writes: with ten, twenty and thirty patterns with text after their <c>*</c>, the file whose import is read
    /// through one changed takes as many steps at every size (each step counted, by <c>Work.Counted</c>), each link the whole
    /// link of its tree; a project's own file changed is linked again in steps linear in its patterns; and with the pattern
    /// the import was read through given other text after its <c>*</c>, the import finds what the one it picks then gives.
    /// </summary>
    [Fact]
    public void ANameAProjectMaps_FindsThePatternItPicks_InStepsOfItsCharacters_HoweverManyPatternsTheProjectWrites()
    {
        static CodeGraphFile Config(int patterns, string last)
            => Project("app/cfg.t", [.. Enumerable.Range(0, patterns).Select(at => ($"@{at:D2}/*.u", (string[])[$"far{at:D2}/*.t"])), ("*", ["all/*.t"]), (last, ["../lib/*.t"])]);

        CodeGraphFile[] files = [File("lib/a.t", [Type("A")]), File("app/all/@k/a.u.t", [Type("B")]), Mapped("other/use.t", "@k/a.u")];
        List<long> steps = [];

        foreach (var size in (int[])[10, 20, 30])
        {
            var whole = CodeGraphLinker.Link([Mapped("app/in/use.t", "@k/a.u"), Config(size, "@k/*.u"), .. files], TreeRoots.Any);
            CodeGraphLinked? changed = null;

            steps.Add(DssHarness.Core.Work.Counted(() => changed = CodeGraphLinker.RelinkChange(whole, [Mapped("app/in/use.t", "@k/a.u", line: 2)], [], TreeRoots.Any)));

            Same(CodeGraphLinker.Link([Mapped("app/in/use.t", "@k/a.u", line: 2), Config(size, "@k/*.u"), .. files], TreeRoots.Any), changed!);
            Assert.Equal([("file:app/in/use.t", "file:lib/a.t", 2)], ImportEdges(changed!));

            var moved = ChangeMade(changed!, [Config(size, "@k/*.v")], [], [Mapped("app/in/use.t", "@k/a.u", line: 2), Config(size, "@k/*.v"), .. files]);
            Assert.Equal([("file:app/in/use.t", "file:app/all/@k/a.u.t", 2)], ImportEdges(moved));
        }

        Assert.Equal(steps[0], steps[1]);
        Assert.Equal(steps[0], steps[2]);

        LinearWork.Holds(
            size =>
            {
                var whole = CodeGraphLinker.Link([Mapped("app/in/use.t", "@k/a.u"), Config(size, "@k/*.u"), .. files], TreeRoots.Any);
                return () => CodeGraphLinker.RelinkChange(whole, [Config(size, "@k/*.v")], [], TreeRoots.Any);
            },
            10,
            "a project's patterns changed");
    }

    /// <summary>
    /// The pattern a name picks decides within its project: the first of its places the tree holds is the file, found again
    /// as each comes and goes though another pattern's file stands; and where it gives none, or picks none, the project of a
    /// directory above is asked, then the rest of the run. Two projects of one directory are asked in their paths' order.
    /// Each link is the whole link of its tree.
    /// </summary>
    [Fact]
    public void ThePatternANamePicks_DecidesWithinItsProject_AndIsReadAgainAsItsFilesComeAndGo()
    {
        static CodeGraphFile At(string path) => File(path, []);

        CodeGraphFile[] files =
        [
            Project("cfg.t", ("x/*", ["top/*"])), Project("a/one.t", ("x/y", ["first/y.t", "second/y.t"]), ("x/*", ["all/*"])), Project("a/two.t", ("x/z.t", ["two.t"]), ("x/w.t", ["two.t"])),
            At("a/all/y"), At("a/all/w.t"), At("top/z.t"),
            File("a/b/use.t", [], imports: [Import(CodeImportForms.Mapped, "x/y"), Import(CodeImportForms.Mapped, "x/z.t") with { Line = 2 }, Import(CodeImportForms.Mapped, "x/w.t") with { Line = 3 }]),
        ];
        (string, string, int)[] others = [("file:a/b/use.t", "file:a/all/w.t", 3), ("file:a/b/use.t", "file:a/two.t", 2)];
        var (first, second, above) = (At("a/first/y.t"), At("a/second/y.t"), At("top/y"));

        var missing = CodeGraphLinker.Link(files, TreeRoots.Any);
        Assert.Equal(others, ImportEdges(missing));

        var outer = ChangeMade(missing, [above], [], [.. files, above]);
        Assert.Equal([.. others, ("file:a/b/use.t", "file:top/y", 1)], ImportEdges(outer));

        var two = ChangeMade(outer, [second], [], [.. files, above, second]);
        Assert.Equal([others[0], ("file:a/b/use.t", "file:a/second/y.t", 1), others[1]], ImportEdges(two));

        var one = ChangeMade(two, [first], [], [.. files, above, second, first]);
        Assert.Equal([others[0], ("file:a/b/use.t", "file:a/first/y.t", 1), others[1]], ImportEdges(one));

        var gone = ChangeMade(one, [], ["a/first/y.t", "a/second/y.t", "top/y"], files);
        Assert.Equal(others, ImportEdges(gone));
    }

    /// <summary>
    /// A project's mappings come, changed or gone find again the imports by a name of the files in its directory and below it
    /// alone, however many other projects the tree holds: of two directories' files, and one below the first, a project come
    /// to the first finds again two, one come below it one, and one at the tree's root every one. Each link is the whole link
    /// of its tree.
    /// </summary>
    [Fact]
    public void AProjectsMappingsChanged_FindAgainTheFilesOfItsDirectoryAlone()
    {
        foreach (var others in (int[])[0, 5, 10])
        {
            CodeGraphFile[] files =
            [
                Mapped("a/use.t", "x"), Mapped("a/in/use.t", "x"), Mapped("ab/use.t", "x"), File("lib/x.t", [Member("Run", 0)]),
                .. Enumerable.Range(0, others).SelectMany(at => (CodeGraphFile[])[Project($"o{at}/cfg.t", ("x", ["../lib/x.t"])), Mapped($"o{at}/use.t", "x")]),
            ];
            var away = Enumerable.Range(0, others).Select(at => ($"file:o{at}/use.t", "file:lib/x.t", 1)).OrderBy(edge => edge.Item1, StringComparer.Ordinal).ToArray();
            var (project, moved, below, root) = (Project("a/cfg.t", ("x", ["../lib/x.t"])), Project("a/cfg.t", ("x", ["x.t"])), Project("a/in/cfg.t", ("x", ["../../lib/x.t"])), Project("cfg.t", ("x", ["lib/x.t"])));

            var whole = CodeGraphLinker.Link(files, TreeRoots.Any);
            var come = ChangeMade(whole, [project], [], [.. files, project]);
            var changed = ChangeMade(come, [moved], [], [.. files, moved]);
            var inner = ChangeMade(changed, [below], [], [.. files, moved, below]);
            var gone = ChangeMade(inner, [], ["a/cfg.t", "a/in/cfg.t"], files);
            var all = ChangeMade(gone, [root], [], [.. files, root]);

            Assert.Equal((2, 2, 1, 2, 3 + others), (come.References, changed.References, inner.References, gone.References, all.References));
            Assert.Equal([("file:a/in/use.t", "file:lib/x.t", 1), ("file:a/use.t", "file:lib/x.t", 1), .. away], ImportEdges(come));
            Assert.Equal(away, ImportEdges(changed));
            Assert.Equal([("file:a/in/use.t", "file:lib/x.t", 1), .. away], ImportEdges(inner));
            Assert.Equal(away, ImportEdges(gone));
            Assert.Equal([("file:a/in/use.t", "file:lib/x.t", 1), ("file:a/use.t", "file:lib/x.t", 1), ("file:ab/use.t", "file:lib/x.t", 1), .. away], ImportEdges(all));
        }
    }

    /// <summary>
    /// A name a page's import map maps for the files of its folder and below (<see cref="ExtractAddressRoot.Local"/>) is the
    /// file it gives, before any project's mappings, the nearest among them, are asked; where the tree holds no such file the
    /// projects' are, before what a package of the name is - and to TypeScript's code (<see cref="ExtractImport.TypeScript"/>) the
    /// projects' first, whichever of the files of one folder asks before the other. A page come, changed or gone finds again the files of its folder and below alone, a project's gone the
    /// files under it, and each link is the whole link of its tree.
    /// </summary>
    [Fact]
    public void APagesImportMap_IsAskedBeforeAProjectsMappings_AndReadAgainByTheFilesUnderItAlone()
    {
        static CodeGraphFile Page(string lit) => new("site/page.t", "t", new FileExtract([]) { AddressRoots = [new ExtractAddressRoot("lit", lit) { Whole = true, Local = true }] });
        static CodeGraphFile Lib(string path) => File(path, [Member("Run", 0)]);

        var near = Project("site/in/cfg.t", ("lit", ["../../types/near.t"]));
        CodeGraphFile[] files =
        [
            Mapped("other/use.t", "lit"), Mapped("site/in/typed.t", "lit", typescript: true), Mapped("site/in/use.t", "lit"), Mapped("site/use.t", "lit"), Project("cfg.t", ("lit", ["types/lit.t"])),
            Lib("site/vendor/lit.t"), Lib("types/lit.t"), Lib("types/near.t"), Lib("kept/lit.t"),
            new CodeGraphFile("kept/package.t", "t", new FileExtract([]) { AddressRoots = [new ExtractAddressRoot("lit", "lit.t") { Whole = true }] }),
        ];
        (string, string, int)[] byProjects = [("file:other/use.t", "file:types/lit.t", 1), ("file:site/in/typed.t", "file:types/near.t", 1), ("file:site/in/use.t", "file:types/near.t", 1), ("file:site/use.t", "file:types/lit.t", 1)];
        (string, string, int)[] byThePage = [byProjects[0], byProjects[1], ("file:site/in/use.t", "file:site/vendor/lit.t", 1), ("file:site/use.t", "file:site/vendor/lit.t", 1)];

        var whole = CodeGraphLinker.Link([.. files, near], TreeRoots.Any);
        Assert.Equal(byProjects, ImportEdges(whole));

        var come = ChangeMade(whole, [Page("vendor/lit.t")], [], [.. files, near, Page("vendor/lit.t")]);
        Assert.Equal(byThePage, ImportEdges(come));

        var alone = ChangeMade(come, [], ["site/in/cfg.t"], [.. files, Page("vendor/lit.t")]);
        Assert.Equal([byProjects[0], ("file:site/in/typed.t", "file:types/lit.t", 1), .. byThePage[2..]], ImportEdges(alone));

        var back = ChangeMade(alone, [near], [], [.. files, near, Page("vendor/lit.t")]);
        Assert.Equal(byThePage, ImportEdges(back));

        var missing = ChangeMade(back, [Page("vendor/none.t")], [], [.. files, near, Page("vendor/none.t")]);
        Assert.Equal(byProjects, ImportEdges(missing));

        var given = ChangeMade(missing, [Page("vendor/lit.t")], [], [.. files, near, Page("vendor/lit.t")]);
        Assert.Equal(byThePage, ImportEdges(given));

        var gone = ChangeMade(given, [], ["site/page.t"], [.. files, near]);
        Assert.Equal(byProjects, ImportEdges(gone));
        Assert.Equal((3, 2, 2, 3, 3, 3), (come.References, alone.References, back.References, missing.References, given.References, gone.References));
    }

    /// <summary>
    /// A name each page of one folder maps is, to a script of that folder or below, what any of them names it - each a candidate, for
    /// which page loads the script no file says - and to a page's own code what its own page names it, exactly; a page of a
    /// folder nearer answers before those of one above, and a page that maps other names is asked nothing. A page come, changed and
    /// gone, each link the whole link of its tree. Red where the first page by its path answers for all, and for another page's own code.
    /// </summary>
    [Fact]
    public void TheNameEachPageOfAFolderMaps_IsACandidateToItsScripts_AndItsOwnToEachPage()
    {
        static CodeGraphFile Page(string path, params (string Name, string File)[] maps) => new(path, "t", new FileExtract([])
        {
            AddressRoots = [.. maps.Select(map => new ExtractAddressRoot(map.Name, map.File) { Whole = !map.Name.EndsWith('/'), Local = true })],
            Imports = [Import(CodeImportForms.Address, "lit"), Import(CodeImportForms.Address, "kit/k.t") with { Line = 2 }],
        });
        static CodeGraphFile At(string path) => File(path, []);
        static (string From, string To, string Confidence)[] Reached(CodeGraphLinked linked)
            => [.. linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).OrderBy(edge => edge.From, StringComparer.Ordinal).ThenBy(edge => edge.Line).ThenBy(edge => edge.To, StringComparer.Ordinal).Select(edge => (edge.From, edge.To, edge.Confidence))];

        var one = Page("site/a.t", ("lit", "one/lit.t"), ("kit/", "one"));
        var two = Page("site/b.t", ("lit", "two/lit.t"), ("kit/", "two"));
        var other = Page("site/c.t", ("only", "one/lit.t"));
        CodeGraphFile[] files = [At("site/one/lit.t"), At("site/one/k.t"), At("site/two/lit.t"), At("site/two/k.t"), Mapped("site/in/use.t", "lit"), File("site/use.t", [], imports: [Import(CodeImportForms.Address, "kit/k.t")])];

        const string Sure = CodeConfidences.Exact, Either = CodeConfidences.Candidates;
        (string, string, string)[] ofOne = [("file:site/a.t", "file:site/one/lit.t", Sure), ("file:site/a.t", "file:site/one/k.t", Sure)];
        (string, string, string)[] ofTwo = [("file:site/b.t", "file:site/two/lit.t", Sure), ("file:site/b.t", "file:site/two/k.t", Sure)];
        (string, string, string)[] both =
        [
            .. ofOne, .. ofTwo,
            ("file:site/in/use.t", "file:site/one/lit.t", Either), ("file:site/in/use.t", "file:site/two/lit.t", Either),
            ("file:site/use.t", "file:site/one/k.t", Either), ("file:site/use.t", "file:site/two/k.t", Either),
        ];

        var alone = CodeGraphLinker.Link([one, .. files], TreeRoots.Any);
        Assert.Equal([.. ofOne, ("file:site/in/use.t", "file:site/one/lit.t", Sure), ("file:site/use.t", "file:site/one/k.t", Sure)], Reached(alone));

        var come = ChangeMade(alone, [two], [], [one, two, .. files]);
        Assert.Equal(both, Reached(come));
        Assert.Contains(CodeGraphLimit.CandidateImports, come.Signs["file:site/in/use.t"]);

        // A page that maps another name: its own code takes what the pages beside it map, and nothing else is moved.
        var beside = ChangeMade(come, [other], [], [one, two, other, .. files]);
        Assert.Equal(both, Reached(beside).Where(edge => edge.From != "file:site/c.t"));
        Assert.Equal(["file:site/one/lit.t", "file:site/two/lit.t", "file:site/one/k.t", "file:site/two/k.t"], Reached(beside).Where(edge => edge.From == "file:site/c.t").Select(edge => edge.To));

        // A page of the nearer folder answers for the files under it alone.
        var near = Page("site/in/d.t", ("lit", "../two/lit.t"));
        var nearer = ChangeMade(come, [near], [], [one, two, near, .. files]);
        Assert.Equal([("file:site/in/use.t", "file:site/two/lit.t", Sure)], Reached(nearer).Where(edge => edge.From == "file:site/in/use.t"));
        Assert.Equal(both.Where(edge => edge.Item1 != "file:site/in/use.t"), Reached(nearer).Where(edge => edge.From is not ("file:site/in/use.t" or "file:site/in/d.t")));

        var changed = ChangeMade(come, [Page("site/a.t", ("lit", "two/lit.t"), ("kit/", "two"))], [], [Page("site/a.t", ("lit", "two/lit.t"), ("kit/", "two")), two, .. files]);
        Assert.Equal([("file:site/in/use.t", "file:site/two/lit.t", Sure), ("file:site/use.t", "file:site/two/k.t", Sure)], Reached(changed).Where(edge => edge.From.EndsWith("use.t", StringComparison.Ordinal)));

        var gone = ChangeMade(come, [], ["site/b.t"], [one, .. files]);
        Assert.Equal(Reached(alone), Reached(gone));
    }

    /// <summary>
    /// A name a page's own code imports by what maps names over it is asked of that page's own map first, and what it is answered is kept
    /// for that page alone: two pages of one folder that map one name apart each reach their own file exactly, whichever is linked first,
    /// and a script of the folder reaches both, each a candidate. Red where the answer is kept by the folder, which every page in it shares.
    /// </summary>
    [Fact]
    public void ANameAPagesOwnCodeMaps_IsKeptForThatPageAlone()
    {
        static CodeGraphFile Page(string path, string file) => new(path, "t", new FileExtract([])
        {
            AddressRoots = [new ExtractAddressRoot("lit", file) { Whole = true, Local = true }],
            Imports = [Import(CodeImportForms.Mapped, "lit")],
        });

        var linked = CodeGraphLinker.Link([Page("site/a.t", "one.t"), Page("site/b.t", "two.t"), File("site/one.t", []), File("site/two.t", []), Mapped("site/use.t", "lit")], TreeRoots.Any);

        Assert.Equal(
            [
                ("file:site/a.t", "file:site/one.t", CodeConfidences.Exact), ("file:site/b.t", "file:site/two.t", CodeConfidences.Exact),
                ("file:site/use.t", "file:site/one.t", CodeConfidences.Candidates), ("file:site/use.t", "file:site/two.t", CodeConfidences.Candidates),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).Select(edge => (edge.From, edge.To, edge.Confidence)).Order());
    }

    /// <summary>
    /// A name is asked of the pages of the folders over the file that imports it alone: where each of many folders maps one name, whole
    /// and by a prefix, the scripts of all are linked in work linear in the folders (each step counted, by <c>Work</c>), never a folder's
    /// name held against every other's.
    /// </summary>
    [Fact]
    public void ANameManyFoldersEachMap_IsAskedOfTheFoldersOverItsFileAlone()
        => LinearWork.Holds(
            size =>
            {
                CodeGraphFile[] files =
                [
                    .. Enumerable.Range(0, size).SelectMany(at => new[]
                    {
                        new CodeGraphFile($"f{at}/page.t", "t", new FileExtract([]) { AddressRoots = [new ExtractAddressRoot("lit", "lit.t") { Whole = true, Local = true }, new ExtractAddressRoot("kit/", "kit") { Local = true }] }),
                        File($"f{at}/lit.t", []), File($"f{at}/kit/k.t", []),
                        Mapped($"f{at}/mapped.t", "lit"),
                        File($"f{at}/use.t", [], imports: [Import(CodeImportForms.Address, "lit"), Import(CodeImportForms.Address, "kit/k.t") with { Line = 2 }]),
                    }),
                ];

                return () => Assert.Equal(3 * size, ImportEdges(CodeGraphLinker.Link(files, TreeRoots.Any)).Length);
            },
            10,
            "one name many folders each map");

    /// <summary>
    /// What maps names over a directory is found in a step a directory, however many pages with an import map each holds: many pages in
    /// each directory over many scripts, each in a directory of its own, are linked in work linear in the pages and the scripts; and one
    /// script changed under them takes no step a page (each counted, by <c>Work</c>). Red where each page over a directory is gone through.
    /// </summary>
    [Fact]
    public void WhatMapsNamesOverADirectory_IsFoundInAStepADirectory_HoweverManyPagesEachHolds()
    {
        static CodeGraphFile[] Tree(int pages, int scripts) =>
        [
            .. new[] { "a", "a/b", "a/b/c", "a/b/c/d" }.SelectMany(directory => Enumerable.Range(0, pages).Select(at => new CodeGraphFile($"{directory}/page{at}.t", "t", new FileExtract([])
            {
                AddressRoots = [new ExtractAddressRoot($"name{at}", "lit.t") { Whole = true, Local = true }],
            }))),
            File("a/lit.t", []),
            .. Enumerable.Range(0, scripts).Select(at => Mapped($"a/b/c/d/s{at}/use.t", "name0")),
        ];

        LinearWork.Holds(
            size =>
            {
                var files = Tree(size, size);
                return () => Assert.Equal(size, ImportEdges(CodeGraphLinker.Link(files, TreeRoots.Any)).Length);
            },
            10,
            "pages over directories");

        static long Changed(int pages)
        {
            var whole = CodeGraphLinker.Link(Tree(pages, 1), TreeRoots.Any);
            return DssHarness.Core.Work.Counted(() => CodeGraphLinker.RelinkChange(whole, [Mapped("a/b/c/d/s0/use.t", "name0", line: 2), File("a/b/c/d/new/use.t", [], imports: [Import(CodeImportForms.Mapped, "name0")])], [], TreeRoots.Any));
        }

        // Three hundred pages more in each of the four directories: the deeper trees they are kept in, and no step for each.
        var (few, many) = (Changed(10), Changed(310));
        Assert.True(many - few < 300, $"a script changed under 310 pages a directory took {many} steps, and under 10 {few}");
    }

    /// <summary>
    /// A link made again takes out of the prefix roots (<c>LinkTables.PrefixRoots</c>) exactly what the file it changed or
    /// took out put in - a package's name and a prefix a web address could begin with alike - so a file declaring one of
    /// each, changed, taken out and put back, leaves each link the whole link of its tree, the import through the package's
    /// name reaching its file while the name stands.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_TakesOutOfThePrefixRootsExactlyWhatItsChangedFilePutIn()
    {
        static CodeGraphFile Package(string name) => new("package.t", "t", new FileExtract([])
        {
            AddressRoots = [new ExtractAddressRoot($"{name}/", "lib"), new ExtractAddressRoot("http", "vendor")],
        });

        var use = File("use.t", [Member("Go", 0)], imports: [Import(CodeImportForms.Address, "web/a.t")]);
        var lib = File("lib/a.t", [Type("A")]);
        var reached = new CodeEdge("file:use.t", "file:lib/a.t", CodeEdgeKinds.Imports, 1, CodeConfidences.Exact);
        var whole = CodeGraphLinker.Link([use, Package("web"), lib], TreeRoots.Any);

        var renamed = ChangeMade(whole, [Package("site")], [], [use, Package("site"), lib]);
        var gone = ChangeMade(renamed, [], ["package.t"], [use, lib]);
        var back = ChangeMade(gone, [Package("web")], [], [use, Package("web"), lib]);

        EdgeAssert.Held(reached, whole);
        EdgeAssert.NoneAt(reached, renamed);
        EdgeAssert.NoneAt(reached, gone);
        EdgeAssert.Held(reached, back);
    }

    /// <summary>
    /// A link made again pairs again the Blazor code-behinds its change touched alone - a code-behind come, gone or changed,
    /// and each code-behind of a component come, gone or changed - and keeps every other pair as the link it is made from
    /// left it: a code-behind's part and its component's are one type while both files stand and their names meet, the
    /// code-behind's member reaching what the component declares, and none once either goes or its name moves; a code-behind
    /// is kept as its component's while it stands, whether the component's file does or not. Each link is the whole link of
    /// its tree, the files the change touched alone tabled.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_PairsAgainTheCodeBehindsItsChangeTouched_AndKeepsEveryOther()
    {
        static CodeGraphFile Part(string path, string qualified, params ExtractNode[] members)
            => File(path, [Type(qualified) with { Part = true }, .. members]);

        static string[] Paired(CodeGraphLinked linked)
            => [.. linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.PartOf).Select(edge => string.Join(' ', ((string[])[edge.From, edge.To]).Order(StringComparer.Ordinal))).Order(StringComparer.Ordinal)];

        var component = Part("P/Cart.razor", "P.Cart", Member("P.Cart.Built", 0));
        var codeBehind = File("P/Cart.razor.cs", [Type("Q.Cart") with { Part = true }, Member("Q.Cart.Go", 0)], [Call("Q.Cart.Go", "Built", 0)]);
        var (menu, menuBehind) = (Part("P/Menu.razor", "P.Menu"), Part("P/Menu.razor.cs", "Q.Menu"));
        var renamed = Part("P/Cart.razor", "P.Basket", Member("P.Basket.Built", 0));
        var whole = CodeGraphLinker.Link([component, codeBehind, menu, menuBehind], TreeRoots.Any);

        var gone = ChangeMade(whole, [], ["P/Cart.razor.cs"], [component, menu, menuBehind]);
        var back = ChangeMade(gone, [codeBehind], [], [component, codeBehind, menu, menuBehind]);
        var moved = ChangeMade(back, [renamed], [], [renamed, codeBehind, menu, menuBehind]);
        var again = ChangeMade(moved, [component], [], [component, codeBehind, menu, menuBehind]);
        var alone = ChangeMade(again, [], ["P/Cart.razor"], [codeBehind, menu, menuBehind]);
        var both = ChangeMade(alone, [component], [], [component, codeBehind, menu, menuBehind]);

        Assert.Equal(["t:P.Cart t:Q.Cart", "t:P.Menu t:Q.Menu"], Paired(whole));
        Assert.Contains(whole.Edges, edge => edge is { From: "t:Q.Cart.Go", To: "t:P.Cart.Built", Kind: CodeEdgeKinds.Calls });
        Assert.Equal(["t:P.Menu t:Q.Menu"], Paired(gone));
        Assert.Equal(["t:P.Menu t:Q.Menu"], Paired(moved));
        Assert.Equal(["t:P.Menu t:Q.Menu"], Paired(alone));
        Assert.All((CodeGraphLinked[])[back, again, both], linked => Assert.Equal(Paired(whole), Paired(linked)));
        Assert.Equal((0, 1, 1, 1, 0, 1), (gone.Tabled, back.Tabled, moved.Tabled, again.Tabled, alone.Tabled, both.Tabled));

        // A code-behind is its component's while it stands, whether the component's file does or not, and no longer once gone.
        Assert.Empty(gone.Memory!.Tables.CodeBehindsOf["P/Cart.razor"]);
        Assert.Equal(["P/Cart.razor.cs"], alone.Memory!.Tables.CodeBehindsOf["P/Cart.razor"]);
    }

    /// <summary>
    /// A link made again reads the projects as its tables hold them, changed by the project files its change touched alone:
    /// a C# name reaches the code its project compiles against as the tree then stands - every project's where a project
    /// names one no file of the tree is or while a file says what projects compile against is not seen, its own again where
    /// that name or that file goes, a project it comes to reference too, and every project's from a file whose project went -
    /// and the projects kept are those of the files that stand, with how many files say so and how many projects run a
    /// generator no table names. Each link is the whole link of its tree, the files the change touched alone tabled.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_ReadsTheProjectsItsChangeTouched_AndKeepsEveryOther()
    {
        static CodeGraphFile Read(string path, string text)
        {
            var reader = CodeGraphExtractors.OfThisBuild.ClaimantsOf(path)[0].Extractor;
            return new CodeGraphFile(path, reader.Language, reader.Extract(new CodeFileInput(path, text)));
        }

        static (string From, string To)[] Calls(CodeGraphLinked linked)
            => [.. linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Calls && edge.To.EndsWith(".Run()", StringComparison.Ordinal)).Select(edge => (edge.From, edge.To)).OrderBy(edge => edge.From, StringComparer.Ordinal)];

        static CodeGraphFile Core(string references)
            => Read("src/Core/Core.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup>{references}</ItemGroup></Project>");

        var use = Read("src/Core/Use.cs", "namespace app;\n\nstatic class Shared { public static void Run() { } }\n\nclass Use { void Go() { Helper.Run(); } }\n");
        var tests = Read("tests/Tests/Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><ProjectReference Include=\"../../src/Core/Core.csproj\" /></ItemGroup></Project>");
        var helper = Read("tests/Tests/Helper.cs", "namespace app;\n\nstatic class Helper { public static void Run() { } }\n\nclass Check { void Go() { Shared.Run(); } }\n");
        var (plain, unseen, both) = (Core(string.Empty), Core("<ProjectReference Include=\"../Gone/Gone.csproj\" />"), Core("<ProjectReference Include=\"../../tests/Tests/Tests.csproj\" />"));

        var notes = new CodeGraphFile("notes.t", "t", new FileExtract([]) { ProjectsUnseen = true });
        var generating = plain with { Generators = ["'Writer' of the package 'Generator/1.0.0'"] };
        var whole = CodeGraphLinker.Link([plain, use, tests, helper], TreeRoots.Any);

        var untold = ChangeMade(whole, [unseen], [], [unseen, use, tests, helper]);
        var told = ChangeMade(untold, [plain], [], [plain, use, tests, helper]);
        var loose = ChangeMade(told, [notes], [], [plain, use, tests, helper, notes]);
        var tight = ChangeMade(loose, [], ["notes.t"], [plain, use, tests, helper]);
        var generated = ChangeMade(tight, [generating], [], [generating, use, tests, helper]);
        var plainAgain = ChangeMade(generated, [plain], [], [plain, use, tests, helper]);
        var referenced = ChangeMade(plainAgain, [both], [], [both, use, tests, helper]);
        var gone = ChangeMade(referenced, [], ["src/Core/Core.csproj"], [use, tests, helper]);

        (string, string)[] all = [("csharp:app.Check.Go()", "csharp:app.Shared.Run()"), ("csharp:app.Use.Go()", "csharp:app.Helper.Run()")];
        Assert.Equal([("csharp:app.Check.Go()", "csharp:app.Shared.Run()")], Calls(whole));
        Assert.Equal(all, Calls(untold));
        Assert.Equal(Calls(whole), Calls(told));
        Assert.Equal(all, Calls(loose));
        Assert.Equal(Calls(whole), Calls(tight));
        Assert.Equal(all, Calls(referenced));
        Assert.Equal(all, Calls(gone));
        Assert.Equal((1, 1, 1, 0, 1, 1, 1, 0), (untold.Tabled, told.Tabled, loose.Tabled, tight.Tabled, generated.Tabled, plainAgain.Tabled, referenced.Tabled, gone.Tabled));

        // A file that says what projects compile against is not seen counts while it stands; a project that runs a generator
        // no table names while it says so.
        Assert.Equal((0, 1, 0), (told.Memory!.Tables.ProjectsUntold, loose.Memory!.Tables.ProjectsUntold, tight.Memory!.Tables.ProjectsUntold));
        Assert.Equal((0, 1, 0), (tight.Memory!.Tables.ProjectsGenerating, generated.Memory!.Tables.ProjectsGenerating, plainAgain.Memory!.Tables.ProjectsGenerating));

        // The projects kept are those of the files that stand, by their folders and their files' names.
        Assert.Equal(["src/Core/Core.csproj"], referenced.Memory!.Tables.ProjectsNamed["Core.csproj"].Select(project => project.Path));
        Assert.Empty(gone.Memory!.Tables.ProjectsNamed["Core.csproj"]);
        Assert.Empty(gone.Memory!.Tables.ProjectsIn["src/Core"]);
        Assert.Equal(["tests/Tests/Tests.csproj"], gone.Memory!.Tables.ProjectsIn["tests/Tests"].Select(project => project.Path));
    }

    /// <summary>
    /// The link made again from <paramref name="previous"/> by the change <paramref name="changed"/> and <paramref name="gone"/>,
    /// held to be the whole link of <paramref name="files"/> - the tree as the change leaves it (<see cref="Same"/>) - and to be
    /// what a link made again from every file of that tree gives.
    /// </summary>
    private static CodeGraphLinked ChangeMade(CodeGraphLinked previous, IReadOnlyList<CodeGraphFile> changed, IReadOnlyList<string> gone, IReadOnlyList<CodeGraphFile> files)
    {
        var again = CodeGraphLinker.RelinkChange(previous, changed, gone, TreeRoots.Any);

        Same(CodeGraphLinker.Link(files, TreeRoots.Any), again);
        Same(MadeAgain(previous, files), again);
        return again;
    }

    /// <summary>
    /// The ids the memory of <paramref name="linked"/> keeps, a line each in ordinal order: the id and how many files hold
    /// it - each file's own node's, held by it alone, and each declared id's, by the files that declare it.
    /// </summary>
    private static string[] IdsHeld(CodeGraphLinked linked)
    {
        var memory = linked.Memory!;
        string[] files = [.. memory.Tables.Files.Pairs.Select(pair => $"{pair.Value.Id.Text} 1")];
        string[] declared = [.. memory.Symbols.Kept.Select(pair => $"{pair.Key} {pair.Value.Paths.Count}")];

        return [.. files.Concat(declared).Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// A link made again finds again the references of the file that changed and those that read a name its change added,
    /// and keeps every other: a file whose declarations stand as they stood, its lines moved, has its own found again alone.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_FindsOnlyWhatTheChangeCouldHaveChanged()
    {
        var caller = File("a.t", [Member("Go", 0)], [Call("Go", "Fresh", 0), Call("Go", "Kept", 0) with { Line = 2 }]);
        var other = File("b.t", [Member("Other", 0)], [Call("Other", "Kept", 0)]);
        var kept = File("k.t", [Member("Kept", 0)]);
        var lib = File("lib.t", [Member("Old", 0)], [Call("Old", "Kept", 0)]);
        CodeGraphFile[] before = [caller, other, kept, lib];

        var added = Again(before, [caller, other, kept, File("lib.t", [Member("Old", 0), Member("Fresh", 0) with { Start = 2, End = 2 }], [Call("Old", "Kept", 0)])]);
        var moved = Again(before, [caller, other, kept, File("lib.t", [Member("Old", 0) with { Start = 3, End = 4 }], [Call("Old", "Kept", 0) with { Line = 4 }])]);
        var whole = Linked(before);

        Assert.Equal(4, whole.References);
        Assert.Equal(2, added.References);
        EdgeAssert.Held(Edge("t:Go", "t:Fresh", CodeEdgeKinds.Calls, CodeConfidences.Doubted), added);
        Assert.Equal(1, moved.References);
        EdgeAssert.Held(new CodeEdge("t:Old", "t:Kept", CodeEdgeKinds.Calls, 4, CodeConfidences.Doubted), moved);
    }

    /// <summary>A base that moved in one file finds again a call through that type made in another, and nothing else.</summary>
    [Fact]
    public void ALinkMadeAgain_FollowsABaseThatMoved_IntoAFileThatDidNot()
    {
        var shape = File("shape.t", [Type("Shape"), Member("Shape.Area", 0)]);
        var round = File("round.t", [Type("Round"), Member("Round.Area", 0)]);
        var use = File("use.t", [Type("Use"), Value("Use.circle", "Circle"), Member("Use.Go", 0)], [Call("Use.Go", "Area", 0, Named("circle")), Call("Use.Go", "Use", 0)]);
        var circle = File("circle.t", [Type("Circle")], [Ref("Circle", CodeEdgeKinds.Inherits, "Shape")]);

        var again = Again([shape, round, use, circle], [shape, round, use, File("circle.t", [Type("Circle")], [Ref("Circle", CodeEdgeKinds.Inherits, "Round")])]);

        EdgeAssert.Held(Edge("t:Use.Go", "t:Round.Area", CodeEdgeKinds.Calls, CodeConfidences.Exact), again);
        Assert.Equal(2, again.References);
    }

    /// <summary>
    /// Each kind of thing a finding reads of a file it is not made in, changed alone in that file while the finding's own
    /// file stays as it was: a link made again finds that reference again, and is the whole link - the change altering
    /// what the reading declaration's references find, so a finding that did not keep what it read would keep what it
    /// found before.
    /// </summary>
    /// <param name="read">The thing read, as <see cref="ThingsAFindingReads"/> names it.</param>
    [Theory]
    [MemberData(nameof(ThingsAFindingReads))]
    public void ALinkMadeAgain_FindsAgainAReferenceThatReadWhatAChangeAltered(string read)
    {
        var (reader, before, after) = Reading()[read];

        Assert.NotEqual(Found(Linked(before), reader), Found(Linked(after), reader));
        Again(before, after);
    }

    /// <summary>What the references of the declaration <paramref name="reader"/> found in <paramref name="linked"/>: its edges, its count of names found nowhere, and the signs they gave.</summary>
    private static string Found(CodeGraphLinked linked, string reader)
        => string.Join(
            '\n',
            linked.Edges.Where(edge => edge.From == reader)
                .Select(edge => $"{edge.To} {edge.Kind} {edge.Confidence}")
                .Append($"external {linked.External.GetValueOrDefault(reader)}")
                .Append($"signs {string.Join(", ", linked.Signs.GetValueOrDefault(reader) ?? [])}"));

    /// <summary>Every thing <see cref="Reading"/> changes alone.</summary>
    public static TheoryData<string> ThingsAFindingReads() => [.. Reading().Keys];

    /// <summary>
    /// For each thing a finding reads of another file, the declaration whose reference reads it, a tree, and the same tree
    /// with that one thing of that one file changed - every other file the very same object.
    /// </summary>
    private static Dictionary<string, (string Reader, CodeGraphFile[] Before, CodeGraphFile[] After)> Reading()
    {
        static ExtractQualifier TypeQualifier(string name) => new(CodeQualifierKinds.Type, name);
        static ExtractNode Node(string id, string kind, string qualified, string? scope) => new(id, kind, Last(qualified), qualified, 1, 1, qualified) { Scope = scope is null ? null : QualifiedName.Of(scope) };

        var cases = new Dictionary<string, (string Reader, CodeGraphFile[] Before, CodeGraphFile[] After)>(StringComparer.Ordinal);
        var reader = "t:Go";

        void Case(string read, CodeGraphFile[] kept, CodeGraphFile? was, CodeGraphFile? now)
            => cases[read] = (reader, [.. kept, .. was is null ? [] : new[] { was }], [.. kept, .. now is null ? [] : new[] { now }]);

        var go = Member("Go", 0);

        // The repository by a name: a declaration of it come.
        Case("a name, in the repository", [File("use.t", [go], [Call("Go", "Run", 0)])], null, File("run.t", [Member("Run", 0)]));

        // An extension by its name: a member extending a type nothing declares, which the call's qualifier names.
        Case(
            "a name, among the extensions",
            [File("use.t", [go], [Call("Go", "Run", 0, TypeQualifier("Ghost"))])],
            null,
            File("ext.t", [Type("Ext"), Member("Ext.Run", 0) with { Extends = "Ghost" }]));

        // What a file imported by its path declares at its top.
        var importsLib = File("use.t", [go], [Call("Go", "Run", 0, Prefix("p"))], imports: [Import(CodeImportForms.Relative, "lib.t") with { Prefix = "p" }]);
        Case("a name, at the top of a file imported by its path", [importsLib], File("lib.t", [Member("Stop", 0)]), File("lib.t", [Member("Stop", 0), Member("Run", 0)]));

        // Whether the file an import binding a name names is in the tree: come, so the name is no longer one only an import naming no
        // file of it binds - counted external alike, but its sign gone.
        Case(
            "whether an import binding a name names a file of the tree",
            [Within(File("use.t", [go], [Call("Go", "Run", 0)], imports: [Import(CodeImportForms.Relative, "far.t") with { Show = ["Run"] }]))],
            null,
            File("far.t", [Member("Stop", 0)]));

        // Whether a declaration of a file imported by its path is at its top: one held by another is not.
        Case(
            "whether a declaration is at its file's top",
            [importsLib],
            File("lib.t", [Member("Stop", 0), Member("Run", 0)]),
            File("lib.t", [Member("Stop", 0), Member("Run", 0) with { Parent = "t:Stop" }]));

        // The open scopes of a file imported by its path: one it declares open now, which another file declares into.
        Case(
            "the open scopes of a file imported by its path",
            [importsLib, File("s.t", [Member("lib.Run", 0)])],
            File("lib.t", [Member("Stop", 0)]),
            File("lib.t", [Member("Stop", 0)], scopes: [Open("lib")]));

        // Whether a path is a file of the tree.
        Case("a path", [importsLib], null, File("lib.t", [Member("Run", 0)]));

        // The files of a name an import by a path's ending looks for.
        Case(
            "a file name",
            [File("use.t", [go], [Call("Go", "Run", 0, Prefix("p"))], imports: [Import(CodeImportForms.Ending, "x.t") with { Prefix = "p" }])],
            null,
            File("deep/x.t", [Member("Run", 0)]));

        // The address roots every file declares, which an import by an address is found through: one moved to the file's.
        Case(
            "the address roots",
            [File("use.t", [go], [Call("Go", "Run", 0, Prefix("p"))], imports: [Import(CodeImportForms.Address, "pkg:x.t") with { Prefix = "p" }]), File("lib/x.t", [Member("Run", 0)])],
            new CodeGraphFile("r.t", "t", Extract([]) with { AddressRoots = [new ExtractAddressRoot("pkg:", "elsewhere")] }),
            new CodeGraphFile("r.t", "t", Extract([]) with { AddressRoots = [new ExtractAddressRoot("pkg:", "lib")] }));

        // Whether an address root is whole: one become an address's alone, which no longer stands for the files under it.
        Case(
            "whether an address root is whole",
            [File("use.t", [go], [Call("Go", "Run", 0, Prefix("p"))], imports: [Import(CodeImportForms.Address, "pkg:x.t") with { Prefix = "p" }]), File("lib/x.t", [Member("Run", 0)])],
            new CodeGraphFile("r.t", "t", Extract([]) with { AddressRoots = [new ExtractAddressRoot("pkg:", "lib")] }),
            new CodeGraphFile("r.t", "t", Extract([]) with { AddressRoots = [new ExtractAddressRoot("pkg:", "lib") { Whole = true }] }));

        // What a package's exports give a name under it: the key the address picks come, one's target become the file, and how
        // the lookup takes a path by its end.
        var importsExported = File("use.t", [go], [Call("Go", "Run", 0, Prefix("p"))], imports: [Import(CodeImportForms.Address, "pkg/x") with { Prefix = "p" }]);
        CodeGraphFile Exports(string key, string target, IReadOnlyList<ExtractEnding>? endings = null)
            => new("r.t", "t", Extract([]) with { AddressRoots = [new ExtractAddressRoot("pkg/", "lib") { Exports = [new ExtractExport(key, [target])], Endings = endings }] });

        Case("a key of a package's exports", [importsExported, File("lib/x.t", [Member("Run", 0)])], Exports("./y", "./x.t"), Exports("./x", "./x.t"));
        Case("a target of a package's exports", [importsExported, File("lib/x.t", [Member("Run", 0)])], Exports("./x", "./y.t"), Exports("./x", "./x.t"));
        Case("how a lookup takes a path a package's exports give", [importsExported, File("lib/x.t", [Member("Run", 0)])], Exports("./x", "./x"), Exports("./x", "./x", [new ExtractEnding([""], [".t"])]));

        // How a lookup puts what a key's * stands for in a target: its $ sequences read, where they were not.
        CodeGraphFile Putting(bool sequences) => new("r.t", "t", Extract([]) with { AddressRoots = [new ExtractAddressRoot("pkg/", "lib") { Exports = [new ExtractExport("./*", ["./*.t"])], Sequences = sequences }] });

        Case(
            "how a lookup puts what a key's * stands for",
            [File("use.t", [go], [Call("Go", "Run", 0, Prefix("p"))], imports: [Import(CodeImportForms.Address, "pkg/$$x") with { Prefix = "p" }]), File("lib/$x.t", [Member("Run", 0)])],
            Putting(sequences: false),
            Putting(sequences: true));

        // What a package maps a name under it to: the pattern the name picks come, and one's place become the file.
        CodeGraphFile Versions(string pattern, string place)
            => new("r.t", "t", Extract([]) with { AddressRoots = [new ExtractAddressRoot("pkg/", "lib") { Mappings = new ExtractPathMappings(".", [new ExtractPathMapping(pattern, [place])], [new ExtractEnding([""], [])]) }] });

        Case("a pattern a package maps the names under it by", [importsExported, File("lib/x.t", [Member("Run", 0)])], Versions("y", "x.t"), Versions("x", "x.t"));
        Case("a place a package maps a name under it to", [importsExported, File("lib/x.t", [Member("Run", 0)])], Versions("x", "y.t"), Versions("x", "x.t"));

        // Whether a whole address's file is tried as code tries a path, and whether it is one of several its address may be.
        var importsNamed = File("use.t", [go], [Call("Go", "Run", 0, Prefix("p"))], imports: [Import(CodeImportForms.Address, "pkg") with { Prefix = "p" }]);
        static CodeGraphFile Entries(bool code, bool either, params string[] entries)
            => new("r.t", "t", Extract([]) with { AddressRoots = [.. entries.Select(entry => new ExtractAddressRoot("pkg", entry) { Whole = true, AsCode = code, Either = either })] });

        Case("whether an address's file is tried as code tries a path", [importsNamed, File("lib/x.js", [Member("Run", 0)])], Entries(code: false, either: false, "lib/x"), Entries(code: true, either: false, "lib/x"));
        Case("whether an address's file is one of several", [importsNamed, File("lib/x.t", []), File("lib/y.t", [Member("Run", 0)])], Entries(code: true, either: false, "lib/x.t", "lib/y.t"), Entries(code: true, either: true, "lib/x.t", "lib/y.t"));

        // The group of those its address may be an address's file stands in: one of a later group stands only where none before names a file.
        static CodeGraphFile Grouped(int group)
            => new("r.t", "t", Extract([]) with { AddressRoots = [new ExtractAddressRoot("pkg", "lib/x.t") { Whole = true, AsCode = true, Either = true }, new ExtractAddressRoot("pkg", "lib/y.t") { Whole = true, AsCode = true, Either = true, Group = group }] });

        Case("the group of those its address may be an address's file stands in", [importsNamed, File("lib/x.t", []), File("lib/y.t", [Member("Run", 0)])], Grouped(1), Grouped(0));

        // Whether a package leaves a name to the package.json of the directory it names, which the tree holds.
        Case(
            "whether a package leaves a name to a package.json under it",
            [importsExported, File("lib/x.t", [Member("Run", 0)]), File("lib/x/package.json", [])],
            NestedFirst(Versions("x", "x.t"), true),
            NestedFirst(Versions("x", "x.t"), false));

        static CodeGraphFile NestedFirst(CodeGraphFile file, bool nested) => new(file.Path, file.Language, file.Extract! with { AddressRoots = [file.Extract.AddressRoots[0] with { NestedFirst = nested }] });

        // What a package's mappings are asked for from the directory a name under it names, in place of the name.
        Case(
            "the name a package's mappings are asked for from the directory a name names",
            [importsExported, File("lib/x/x.t", [Member("Run", 0)])],
            Indexed(Versions("y", "x.t"), "z"),
            Indexed(Versions("y", "x.t"), "y"));

        static CodeGraphFile Indexed(CodeGraphFile file, string index) => new(file.Path, file.Language, file.Extract! with { AddressRoots = [file.Extract.AddressRoots[0] with { Index = index }] });

        // What a package's mappings are asked for again from each place they give a name under it, tried as a directory.
        Case("the name a package's mappings are asked for again from each place they give", [importsExported, File("lib/d/x.t", [Member("Run", 0)])], Again("z"), Again("i"));

        static CodeGraphFile Again(string index)
            => new("r.t", "t", Extract([]) with { AddressRoots = [new ExtractAddressRoot("pkg/", "lib") { Mappings = new ExtractPathMappings(".", [new ExtractPathMapping("x", ["d"]), new ExtractPathMapping("i", ["x.t"])], [new ExtractEnding([""], [])]), MappedIndex = index }] });

        // What a package's file says its own directory is loaded as, where a place its mappings give a name under it is that directory.
        Case("what a package's own directory is loaded as, a place its mappings give", [importsExported, File("lib/x.t", [Member("Run", 0)])], OwnLoaded("y.t"), OwnLoaded("x.t"));

        static CodeGraphFile OwnLoaded(string file)
            => new("lib/r.t", "t", Extract([]) with
            {
                AddressRoots = [new ExtractAddressRoot("pkg/", ".") { Mappings = new ExtractPathMappings(".", [new ExtractPathMapping("x", ["."])], [new ExtractEnding([""], [])]), MappedIndex = "i", DirectoryLookup = CodeDirectoryLookups.Configuration }],
                DirectoryFiles = [new(CodeDirectoryLookups.Configuration, [file])],
            });

        // What a project's path mappings give a name: the pattern it picks come, one's place become the file, how the lookup takes
        // a path by its end, the directory the places are from, and the project itself come.
        var importsMapped = Mapped("use.t", "pkg/x");
        CodeGraphFile Maps(string pattern, string place, string from = "lib", string becomes = "")
            => new("r.t", "t", Extract([]) with { PathMappings = new ExtractPathMappings(from, [new ExtractPathMapping(pattern, [place])], [new ExtractEnding([""], [becomes])]) });

        Case("a pattern of a project's path mappings", [importsMapped, File("lib/x.t", [Member("Run", 0)])], Maps("pkg/y", "x.t"), Maps("pkg/x", "x.t"));
        Case("a place of a project's path mappings", [importsMapped, File("lib/x.t", [Member("Run", 0)])], Maps("pkg/x", "y.t"), Maps("pkg/x", "x.t"));
        Case("how a lookup takes a path a project's path mappings give", [importsMapped, File("lib/x.t", [Member("Run", 0)])], Maps("pkg/x", "x"), Maps("pkg/x", "x", becomes: ".t"));
        Case("the directory a project's path mappings are from", [importsMapped, File("lib/x.t", [Member("Run", 0)])], Maps("pkg/x", "x.t", "."), Maps("pkg/x", "x.t"));
        Case("a project's path mappings", [importsMapped, File("lib/x.t", [Member("Run", 0)])], null, Maps("pkg/x", "x.t"));

        // What the manifest of a file's package gives a name of the package's own: what the name gets become the file, one that gives
        // another name, and a nearer manifest come, which gives none.
        var importsOwn = File("app/in/use.t", [go], [Call("Go", "Run", 0, Prefix("p"))], imports: [Import(CodeImportForms.Own, "#x") with { Prefix = "p" }]);
        static CodeGraphFile Owner(string path, params ExtractExport[] names) => new(path, "t", Extract([]) with { OwnNames = names });

        Case("what a name of a package's own gets", [importsOwn, File("app/x.t", [Member("Run", 0)])], Owner("app/own.t", new ExtractExport("#x", ["./y.t"])), Owner("app/own.t", new ExtractExport("#x", ["./x.t"])));
        Case("a name of a package's own", [importsOwn, File("app/x.t", [Member("Run", 0)])], Owner("app/own.t", new ExtractExport("#y", ["./x.t"])), Owner("app/own.t", new ExtractExport("#x", ["./x.t"])));
        Case("the nearest manifest of a file's package", [importsOwn, File("app/x.t", [Member("Run", 0)]), Owner("app/own.t", new ExtractExport("#x", ["./x.t"]))], null, Owner("app/in/own.t"));
        Case("a file a name of a package's own gets", [importsOwn, Owner("app/own.t", new ExtractExport("#x", ["./x.t"]))], null, File("app/x.t", [Member("Run", 0)]));

        // What a file says its directory is loaded as, to the lookup an import of the directory asks by: a file of it come, one
        // given the other's lookup, and the file it gives come to the tree.
        var importsDirectory = File("use.t", [go], [Call("Go", "Run", 0, Prefix("p"))], imports: [Import(CodeImportForms.Relative, "lib/m.t") with { Prefix = "p", Through = CodeDirectoryLookups.Main }]);
        CodeGraphFile Loaded(string lookup, params string[] given) => new("lib/m.t", "t", Extract([]) with { DirectoryFiles = [new ExtractDirectoryFiles(lookup, given)] });

        Case("what a file says its directory is loaded as", [importsDirectory, File("lib/x.t", [Member("Run", 0)])], Loaded(CodeDirectoryLookups.Main, "y.t"), Loaded(CodeDirectoryLookups.Main, "y.t", "x.t"));
        Case("the lookup a file says its directory is loaded as something to", [importsDirectory, File("lib/x.t", [Member("Run", 0)])], Loaded(CodeDirectoryLookups.Code, "x.t"), Loaded(CodeDirectoryLookups.Main, "x.t"));
        Case("a file a directory is loaded as", [importsDirectory, Loaded(CodeDirectoryLookups.Main, "x.t")], null, File("lib/x.t", [Member("Run", 0)]));

        // The roots a runner's configuration gives one that merges it in.
        Case(
            "the roots a runner's configuration gives",
            [File("use.t", [go], [Call("Go", "Run", 0, Prefix("p"))], imports: [Import(CodeImportForms.Relative, "x.t") with { Prefix = "p", RootFrom = "cfg/r.t" }]), File("lib/x.t", [Member("Run", 0)])],
            new CodeGraphFile("cfg/r.t", "t", Extract([]) with { LoadRoots = [new ExtractRoot("app")] }),
            new CodeGraphFile("cfg/r.t", "t", Extract([]) with { LoadRoots = [new ExtractRoot("lib")] }));

        // Whether an address root is local: one become its directory's files' alone, which no longer gives the call's file its meaning.
        Case(
            "whether an address root is local",
            [File("use.t", [go], [Call("Go", "Run", 0, Prefix("p"))], imports: [Import(CodeImportForms.Address, "pkg:x.t") with { Prefix = "p" }]), File("lib/x.t", [Member("Run", 0)])],
            new CodeGraphFile("cfg/r.t", "t", Extract([]) with { AddressRoots = [new ExtractAddressRoot("pkg:", "../lib")] }),
            new CodeGraphFile("cfg/r.t", "t", Extract([]) with { AddressRoots = [new ExtractAddressRoot("pkg:", "../lib") { Local = true }] }));

        // The names a declaration of a file imported by its path is exported by besides its own.
        Case(
            "the names a declaration is exported by",
            [File("use.t", [go], [Call("Go", "default", 0, Prefix("p"))], imports: [Import(CodeImportForms.Relative, "lib.t") with { Prefix = "p" }])],
            File("lib.t", [Member("Run", 0)]),
            File("lib.t", [Member("Run", 0) with { Exports = ["default"] }]));

        // The containers of a qualified name: a type come where a namespace of that name was, whose base holds the call.
        var stop = File("b.t", [Type("B"), Member("B.Stop", 0)]);
        var callsStop = File("use.t", [go], [Call("Go", "Stop", 0, TypeQualifier("lib.A"))]);
        Case(
            "a qualified name",
            [callsStop, stop, File("s.t", [Node("n:lib.A", CodeNodeKinds.Namespace, "lib.A", "lib")])],
            null,
            File("a.t", [Type("lib.A")], [Ref("lib.A", CodeEdgeKinds.Inherits, "B")]));

        // The qualified names a written name's last run ends: a type come whose name ends with the qualifier.
        Case(
            "a name's last run",
            [File("use.t", [go], [Call("Go", "Run", 0, TypeQualifier("in.B"))]), File("m.t", [Member("lib.in.B.Run", 0)])],
            null,
            File("t.t", [Type("lib.in.B")]));

        // The parts of an id: a part come of another qualified name, whose scope holds the call.
        Case(
            "an id",
            [File("use.t", [go], [Call("Go", "Run", 0, TypeQualifier("lib.A"))]), File("a.t", [Type("lib.A")]), File("f.t", [Member("far.A.Run", 0)])],
            null,
            File("b.t", [Node("t:lib.A", CodeNodeKinds.Type, "far.A", "far")]));

        // The scope a type's own scope is declared in, as the type's file places it: the type that holds the call's moved to
        // the scope an extension's type is declared in, so the call's file now reaches the extension.
        reader = "t:lib.T.N.Go";
        Case(
            "the scope a type is",
            [
                File("b.t", [Type("lib.T.N"), Member("lib.T.N.Go", 0) with { Parent = "t:lib.T.N" }], [Call("lib.T.N.Go", "Run", 0, new ExtractQualifier(CodeQualifierKinds.This))]),
                File("x.t", [Type("app.X"), Member("app.X.Run", 0) with { Extends = "lib.T.N" }]),
            ],
            File("a.t", [Type("lib.T")]),
            File("a.t", [Type("lib.T") with { Scope = "app" }]));

        // A type's bases as the first pass found them, which a base named through that type's bases is found again by.
        reader = "t:C";
        Case(
            "a type's first bases",
            [
                File("b1.t", [Type("B1"), Type("B1.Inner")]),
                File("b2.t", [Type("B2"), Type("B2.Inner")]),
                File("c.t", [Type("C")], [Ref("C", CodeEdgeKinds.Inherits, "Inner") with { Qualifier = TypeQualifier("T") }]),
            ],
            File("t.t", [Type("T")], [Ref("T", CodeEdgeKinds.Inherits, "B1")]),
            File("t.t", [Type("T")], [Ref("T", CodeEdgeKinds.Inherits, "B2")]));

        // A type's bases as the second pass found them - through another type's first - which a call on the type looks in.
        reader = "t:Go";
        Case(
            "a type's final bases",
            [
                File("b1.t", [Type("B1"), Type("B1.Inner"), Member("B1.Inner.Run", 0)]),
                File("b2.t", [Type("B2"), Type("B2.Inner"), Member("B2.Inner.Run", 0)]),
                File("t.t", [Type("T")], [Ref("T", CodeEdgeKinds.Inherits, "Inner") with { Qualifier = TypeQualifier("Q") }]),
                File("use.t", [go], [Call("Go", "Run", 0, TypeQualifier("T"))]),
            ],
            File("q.t", [Type("Q")], [Ref("Q", CodeEdgeKinds.Inherits, "B1")]),
            File("q.t", [Type("Q")], [Ref("Q", CodeEdgeKinds.Inherits, "B2")]));

        // A type's bases in their ranks: a mixin become a base it inherits beside another, so a call on the type finds the
        // member each of them declares, where the mixin's alone was nearer.
        Case(
            "a type's bases in their ranks",
            [
                File("m.t", [Type("M"), Member("M.Run", 0) with { Parent = "t:M" }]),
                File("s.t", [Type("S"), Member("S.Run", 0) with { Parent = "t:S" }]),
                File("use.t", [go], [Call("Go", "Run", 0, TypeQualifier("C"))]),
            ],
            File("c.t", [Type("C")], [Ref("C", CodeEdgeKinds.Inherits, "S"), Ref("C", CodeEdgeKinds.MixesIn, "M") with { Line = 2 }]),
            File("c.t", [Type("C")], [Ref("C", CodeEdgeKinds.Inherits, "M"), Ref("C", CodeEdgeKinds.Inherits, "S") with { Line = 2 }]));

        // The scope a container is: closed in its own file, it is that file's alone, and not seen from the call's.
        Case(
            "the scope a container is",
            [File("use.t", [go], [Call("Go", "Run", 0, TypeQualifier("lib.A"))]), File("m.t", [Member("lib.A.Run", 0)])],
            File("a.t", [Type("lib.A")]),
            File("a.t", [Type("lib.A")], scopes: [new ExtractScope("lib.A", Open: false)]));

        // What a declaration is: a type become a namespace of the same id, which has no bases to look in.
        Case(
            "what a declaration is",
            [callsStop, stop],
            File("a.t", [Type("lib.A")], [Ref("lib.A", CodeEdgeKinds.Inherits, "B")]),
            File("a.t", [Node("t:lib.A", CodeNodeKinds.Namespace, "lib.A", "lib")], [Ref("lib.A", CodeEdgeKinds.Inherits, "B")]));

        // What a member takes: the fewest arguments, and the most.
        Case("the fewest arguments a member takes", [File("use.t", [go], [Call("Go", "Run", 0)])], File("run.t", [Member("Run", 1)]), File("run.t", [Member("Run", 1) with { MinArity = 0 }]));
        Case("the most arguments a member takes", [File("use.t", [go], [Call("Go", "Run", 1)])], File("run.t", [Member("Run", 0)]), File("run.t", [Member("Run", 0) with { MaxArity = 1 }]));

        // A value's type, a call on which goes through it.
        reader = "t:lib.U.Go";
        Case(
            "a value's type",
            [
                File("u.t", [Type("lib.U"), Member("lib.U.Go", 0)], [Call("lib.U.Go", "Stop", 0, new ExtractQualifier(CodeQualifierKinds.Value, "cur"))]),
                File("bc.t", [Type("lib.B"), Member("lib.B.Stop", 0), Type("lib.C"), Member("lib.C.Stop", 0)]),
            ],
            File("v.t", [Value("lib.U.cur", "B")]),
            File("v.t", [Value("lib.U.cur", "C")]));

        // What another file imports, which what its extension extends is found through: each of an import's fields, and the
        // language its global imports come by.
        reader = "t:Go";
        var shapes = new[] { File("g.t", [Type("geo.Shape")]), File("f.t", [Type("far.Shape")]), File("use.t", [go], [Call("Go", "Run", 0, TypeQualifier("far.Shape"))]) };
        var extension = new[] { Type("Ext"), Member("Ext.Run", 0) with { Extends = "Shape" } };
        var geo = Import(CodeImportForms.Scope, "geo");
        var importing = File("ext.t", extension, imports: [geo]);

        Case("an import's form", shapes, importing, File("ext.t", extension, imports: [geo with { Form = CodeImportForms.Relative }]));
        Case("an import's target", shapes, importing, File("ext.t", extension, imports: [geo with { Target = "far" }]));
        Case("an import's prefix", shapes, importing, File("ext.t", extension, imports: [geo with { Prefix = "G" }]));
        Case("what an import shows", shapes, importing, File("ext.t", extension, imports: [geo with { Show = ["Other"] }]));
        Case("what an import hides", shapes, importing, File("ext.t", extension, imports: [geo with { Hide = ["Shape"] }]));
        var shares = File("use.t", [go], [Call("Go", "Run", 0, Prefix("p"))], imports: [Import(CodeImportForms.Relative, "lib.t") with { Shares = true }]);

        // What a file imported by its path exports, which a name is found through.
        var importsBarrel = File("use.t", [go], [Call("Go", "Run", 0, Prefix("p"))], imports: [Import(CodeImportForms.Relative, "lib.t") with { Prefix = "p" }]);
        Case(
            "what a file imported by its path exports",
            [importsBarrel, File("run.t", [Member("Run", 0)])],
            File("lib.t", [Member("Stop", 0)]),
            File("lib.t", [Member("Stop", 0)], imports: [Import(CodeImportForms.Relative, "run.t") with { Export = true }]));

        // The scope a declaration is kept to, which the finding's declaration is not written in.
        Case(
            "the scope a declaration is kept to",
            [File("use.t", [go], [Call("Go", "Run", 0)])],
            File("run.t", [Member("lib.Run", 0)]),
            File("run.t", [Member("lib.Run", 0) with { SeenIn = "lib" }]));

        // Whether a file imported by its path has an extract: one read now, which exports what is called.
        Case(
            "whether a file imported by its path has an extract",
            [File("use.t", [go], [Call("Go", "Run", 0, Prefix("p"))], imports: [Import(CodeImportForms.Relative, "lib.t") with { Prefix = "p" }]), File("run.t", [Member("Run", 0)])],
            new CodeGraphFile("lib.t", "t", null),
            File("lib.t", [], imports: [Import(CodeImportForms.Relative, "run.t") with { Export = true }]));

        // Whether a file an extension is reached through has an extract: one read now, which exports the library of the
        // extension's scope.
        Case(
            "whether a file an extension is reached through has an extract",
            [
                File("use.t", [go], [Call("Go", "Shout", 0, TypeQualifier("String"))], imports: [Import(CodeImportForms.Relative, "barrel.t")]),
                File("ext/lib.t", [], scopes: [Open("ext")]),
                File("ext/part.t", [Type("ext.StrExt"), Member("ext.StrExt.Shout", 0) with { Extends = "String", Parent = "t:ext.StrExt" }]),
            ],
            new CodeGraphFile("barrel.t", "t", null),
            File("barrel.t", [], imports: [Import(CodeImportForms.Relative, "ext/lib.t") with { Export = true }]));

        // Whether a file whose imports are shared has an extract: one read now, which imports what is called.
        Case(
            "whether a file whose imports are shared has an extract",
            [shares, File("run.t", [Member("Run", 0)])],
            new CodeGraphFile("lib.t", "t", null),
            File("lib.t", [], imports: [Import(CodeImportForms.Relative, "run.t") with { Prefix = "p" }]));

        // What a file whose imports are shared imports.
        Case(
            "what a file whose imports are shared imports",
            [shares, File("run.t", [Member("Run", 0)])],
            File("lib.t", []),
            File("lib.t", [], imports: [Import(CodeImportForms.Relative, "run.t") with { Prefix = "p" }]));

        Case(
            "the language a file's global imports come by",
            [.. shapes, File("usings.t", [], imports: [geo with { Global = true }])],
            File("ext.t", extension),
            new CodeGraphFile("ext.t", "u", File("ext.t", extension).Extract));

        // A directory's scope import come - a _ViewImports.cshtml written where none was - which a view under it now finds
        // its one declaration through, where it had two.
        reader = "t:Cart";
        Case(
            "a directory's scope import",
            [
                File("Views/Cart.cshtml", [Member("Cart", 0)], [Ref("Cart", CodeEdgeKinds.References, "Helper")]) with { Language = "razor" },
                File("shop.t", [Type("Shop.Web.Helper")], scopes: [Open("Shop.Web")]),
                File("other.t", [Type("Other.Helper")], scopes: [Open("Other")]),
            ],
            null,
            File("Views/_ViewImports.cshtml", [], imports: [Import(CodeImportForms.Directory, "Shop.Web")]) with { Language = "razor" });

        // A declaration's selectors, names it is found by as its own: one come that the reference names.
        reader = "t:Go";
        Case(
            "a declaration's selectors",
            [File("use.t", [go], [Ref("Go", CodeEdgeKinds.Instantiates, "x-cart")])],
            File("cart.t", [Type("Cart")]),
            File("cart.t", [Type("Cart") with { Selectors = ["x-cart"] }]));

        // The templates a declaration names: a template's own name, read on the declaration that names its file its template.
        reader = "t:Body";
        Case(
            "the templates a declaration names",
            [File("cart.t", [Member("Body", 0)], [Call("Body", "Save", 0, new ExtractQualifier(CodeQualifierKinds.This))])],
            File("comp.t", [Type("Comp"), Member("Comp.Save", 0) with { Parent = "t:Comp" }]),
            File("comp.t", [Type("Comp") with { Templates = ["./cart.t"] }, Member("Comp.Save", 0) with { Parent = "t:Comp" }]));

        // Whether a type's members are reached by a receiver alone: its bases passed over by a name written alone in its scope - a
        // namespace's of its name merged with it, which sees its own names and never the type's bases' - and that name found past it.
        reader = "t:lib.Cart.Go";
        Case(
            "whether a type's members are reached by a receiver alone",
            [
                File("b.t", [Member("lib.Cart.Go", 0)], [Call("lib.Cart.Go", "Run", 0)]),
                File("c.t", [Member("lib.Run", 0)]),
                File("d.t", [Type("lib.Base"), Member("lib.Base.Run", 0)]),
            ],
            File("a.t", [Type("lib.Cart")], [Ref("lib.Cart", CodeEdgeKinds.Inherits, "Base")]),
            File("a.t", [Type("lib.Cart") with { MembersByReceiver = true }], [Ref("lib.Cart", CodeEdgeKinds.Inherits, "Base")]));

        // Whether a member added to a type from outside its body is reached by a receiver alone: the scope it is declared in passed over.
        reader = "t:lib.X.Go";
        var outside = new ExtractScope("lib.X", Open: true) { Parent = QualifiedName.Of("lib") };
        Case(
            "whether a member added from outside its type is reached by a receiver alone",
            [File("b.t", [Member("lib.X.Go", 0)], [Call("lib.X.Go", "Run", 0)], scopes: [outside]), File("c.t", [Member("lib.Run", 0)])],
            File("a.t", [Member("lib.X.Run", 0) with { Extends = "X" }]),
            File("a.t", [Member("lib.X.Run", 0) with { Extends = "X", MembersByReceiver = true }]));

        // The members declared to extend a type of a name: one come that extends the function a this is read in, which makes the
        // function a constructor function, whose own this is read on it.
        reader = "t:Go";
        Case(
            "the members declared to extend a type of a name",
            [File("use.t", [go], [Call("Go", "Run", 0, new ExtractQualifier(CodeQualifierKinds.This))])],
            File("ext.t", [Member("Go.Run", 0) with { Extends = "Other" }]),
            File("ext.t", [Member("Go.Run", 0) with { Extends = "Go" }]));

        // What a file of a language that binds its names within the file reaches through another file's imports and layout: each
        // a declaration named Run of an id of its own, so which one a call finds is seen.
        reader = "t:Go";
        static ExtractNode RunAt(string id) => Member("Run", 0) with { Id = id };
        static CodeGraphFile Within(CodeGraphFile file) => file with { Extract = file.Extract! with { BoundWithin = true } };
        static CodeGraphFile Whole(CodeGraphFile file) => file with { Extract = file.Extract! with { WrittenWhole = true } };
        var throughMid = Within(File("use.t", [go], [Call("Go", "Run", 0)], imports: [Import(CodeImportForms.Relative, "mid.t")]));
        var runs = new[] { File("a.t", [RunAt("t:a.Run")]), File("b.t", [RunAt("t:b.Run")]) };

        // Whether a file writes its type names whole, read of another file through the value it declares: the type of the value's type
        // looked for from where the value stands - the repository's of its last name - or, written whole, the one of its whole name alone.
        var throughCart = File("use.t", [Member("app.Go", 0)], [Call("app.Go", "Run", 0, new ExtractQualifier(CodeQualifierKinds.Value, "cart"))], scopes: [Open("app")]);
        var cart = File("x.t", [Type("x.Cart"), Member("x.Cart.Run", 0) with { Parent = "t:x.Cart" }]);
        var valued = File("cart.t", [Value("app.cart", "Cart")], scopes: [Open("app")]);

        reader = "t:app.Go";
        Case("whether a file writes its names whole", [throughCart, cart], valued, Whole(valued));
        Case("whether a file writes its names whole, no longer", [throughCart, cart], Whole(valued), valued);

        // Whether a file binds its names within it, read the same way: the type of the value's type looked for in the repository by its
        // name where the file binds none, and nowhere where it binds all.
        Case("whether a file binds its names within it, read through its value", [throughCart, cart], valued, Within(valued));
        Case("whether a file binds its names within it, read through its value, no longer", [throughCart, cart], Within(valued), valued);
        reader = "t:Go";

        // Whether what another file's import binds is its importers' too: a re-export become one.
        Case(
            "whether an import's names are its importers' too",
            [throughMid, .. runs],
            File("mid.t", [], imports: [Import(CodeImportForms.Relative, "a.t") with { Show = ["Run"] }]),
            File("mid.t", [], imports: [Import(CodeImportForms.Relative, "a.t") with { Show = ["Run"], Reexports = true }]));

        // Whether another file's place is one of two a name may stand at: the place above become a candidate beside it.
        Case(
            "whether an import is one of two places",
            [throughMid, .. runs],
            File("mid.t", [], imports: [Import(CodeImportForms.Relative, "a.t") with { Reexports = true }, Import(CodeImportForms.Relative, "b.t") with { Reexports = true, Fallback = true }]),
            File("mid.t", [], imports: [Import(CodeImportForms.Relative, "a.t") with { Reexports = true, Either = true }, Import(CodeImportForms.Relative, "b.t") with { Reexports = true, Fallback = true }]));

        // The names a file publishes, which an import taking its published names makes visible alone.
        var takesPublished = Within(File("use.t", [go], [Call("Go", "Run", 0)], imports: [Import(CodeImportForms.Relative, "lib.t") with { Published = true }]));
        Case(
            "the names a file publishes",
            [takesPublished],
            new CodeGraphFile("lib.t", "t", Extract([RunAt("t:lib.Run")]) with { Published = ["Stop"] }),
            new CodeGraphFile("lib.t", "t", Extract([RunAt("t:lib.Run")]) with { Published = ["Run"] }));

        // Whether what a file's own such imports take is among what it publishes: its * import's names become its own.
        Case(
            "whether a file publishes what its imports take",
            [takesPublished, new CodeGraphFile("a.t", "t", Extract([RunAt("t:a.Run")]) with { Published = ["Run"] })],
            new CodeGraphFile("lib.t", "t", Extract([]) with { Published = [], Imports = [Import(CodeImportForms.Relative, "a.t") with { Published = true, Reexports = true }] }),
            new CodeGraphFile("lib.t", "t", Extract([]) with { Published = [], PublishesTaken = true, Imports = [Import(CodeImportForms.Relative, "a.t") with { Published = true, Reexports = true }] }));

        // Whether a directory is a unit of its language's layout: a package's file come, so a place of the layout in it is passed
        // over and the one above taken.
        var layout = Within(File(
            "pkg/sub/mod.t",
            [go],
            [Call("Go", "Run", 0, Prefix("h"))],
            imports: [Import(CodeImportForms.Relative, "helper.t") with { Prefix = "h", Layout = true }, Import(CodeImportForms.Relative, "../../helper.t") with { Prefix = "h", Layout = true, Fallback = true }]));
        Case(
            "a unit of the layout",
            [layout, File("pkg/sub/helper.t", [RunAt("t:near.Run")]), File("helper.t", [RunAt("t:far.Run")])],
            null,
            new CodeGraphFile("pkg/sub/init.t", "t", Extract([]) with { FolderUnit = true }));

        // Where another file's export is looked for from: moved up, past the nearest.
        Case(
            "where an export is looked for from",
            [
                Within(File("use.t", [go], [Call("Go", "Run", 0)], imports: [Import(CodeImportForms.Relative, "a/b/mid.t")])),
                File("run.t", [RunAt("t:far.Run")]),
                File("a/run.t", [RunAt("t:near.Run")]),
            ],
            File("a/b/mid.t", [], imports: [Import(CodeImportForms.Relative, "run.t") with { Export = true, From = "." }]),
            File("a/b/mid.t", [], imports: [Import(CodeImportForms.Relative, "run.t") with { Export = true, From = "../.." }]));

        // Whether another file's export is looked for at every level: become so, so the one above is found.
        Case(
            "whether an export is looked for at every level",
            [
                Within(File("use.t", [go], [Call("Go", "Run", 0)], imports: [Import(CodeImportForms.Relative, "a/b/mid.t")])),
                File("run.t", [RunAt("t:far.Run")]),
            ],
            File("a/b/mid.t", [], imports: [Import(CodeImportForms.Relative, "run.t") with { Export = true }]),
            File("a/b/mid.t", [], imports: [Import(CodeImportForms.Relative, "run.t") with { Export = true, EveryLevel = true }]));

        // Which of another's files another file's export is: the folder it stands under, the configuration it is named from the roots
        // of, and the lookup it is what its target's directory is loaded as by, each the other one's.
        CodeGraphFile[] exported = [Within(File("use.t", [go], [Call("Go", "Run", 0)], imports: [Import(CodeImportForms.Relative, "mid.t")])), File("far/run.t", [RunAt("t:far.Run")]), File("near/run.t", [RunAt("t:near.Run")])];
        CodeGraphFile Mid(Func<ExtractImport, ExtractImport> of) => File("mid.t", [], imports: [of(Import(CodeImportForms.Relative, "run.t") with { Export = true })]);

        Case("the folder an export stands under", exported, Mid(import => import with { Under = "near" }), Mid(import => import with { Under = "far" }));
        Case(
            "the configuration an export is named from the roots of",
            [.. exported, .. new[] { "near", "far" }.Select(root => new CodeGraphFile($"{root}.t", "t", Extract([]) with { LoadRoots = [new ExtractRoot(root)] }))],
            Mid(import => import with { RootFrom = "near.t" }),
            Mid(import => import with { RootFrom = "far.t" }));
        Case(
            "the lookup an export is what a directory is loaded as by",
            [.. exported, new CodeGraphFile("loaded.t", "t", Extract([]) with { DirectoryFiles = [new ExtractDirectoryFiles(CodeDirectoryLookups.Code, ["near/run.t"]), new ExtractDirectoryFiles(CodeDirectoryLookups.Main, ["far/run.t"])] })],
            Mid(import => import with { Target = "loaded.t", Through = CodeDirectoryLookups.Code }),
            Mid(import => import with { Target = "loaded.t", Through = CodeDirectoryLookups.Main }));

        // The files of an import's name above where it is looked for from: a nearer one come.
        Case(
            "the files above an import",
            [
                Within(File("a/b/use.t", [go], [Call("Go", "Run", 0, Prefix("x"))], imports: [Import(CodeImportForms.Relative, "run.t") with { Prefix = "x", From = "." }])),
                File("run.t", [RunAt("t:far.Run")]),
            ],
            null,
            File("a/run.t", [RunAt("t:near.Run")]));

        // The files of an import of every level: one come at a level between.
        Case(
            "the files of every level",
            [
                Within(File("a/b/use.t", [go], [Call("Go", "Run", 0, Prefix("x"))], imports: [Import(CodeImportForms.Relative, "run.t") with { Prefix = "x", EveryLevel = true }])),
                File("run.t", [RunAt("t:far.Run")]),
            ],
            null,
            File("a/run.t", [RunAt("t:near.Run")]));

        // The roots of the layout an import under one is found through: a root a project file declares moved, and a unit come
        // that makes the directory it stands in one.
        var rooted = Within(File("use.t", [go], [Call("Go", "Run", 0, Prefix("x"))], imports: [Import(CodeImportForms.Rooted, "x/run.t") with { Prefix = "x" }]));
        var underRoots = new[] { rooted, File("src/x/run.t", [RunAt("t:src.Run")]), File("lib/x/run.t", [RunAt("t:lib.Run")]) };
        Case(
            "a root of the layout a file declares",
            underRoots,
            new CodeGraphFile("project.t", "t", Extract([]) with { LayoutRoots = ["src"] }),
            new CodeGraphFile("project.t", "t", Extract([]) with { LayoutRoots = ["lib"] }));
        Case("a unit that makes a root of the layout", underRoots, null, new CodeGraphFile("src/x/init.t", "t", Extract([]) with { FolderUnit = true }));

        // A unit come above the outermost one: the directory that one stood in a root no longer, the one the unit come stands in
        // one now.
        Case(
            "a unit come above the outermost one",
            [.. underRoots, new CodeGraphFile("src/x/init.t", "t", Extract([]) with { FolderUnit = true })],
            null,
            new CodeGraphFile("src/init.t", "t", Extract([]) with { FolderUnit = true }));

        // What a directory's import serves: become the fixture references' alone, which a test's parameter now reaches a fixture through.
        Case(
            "what an import serves",
            [
                Within(File("tests/t.t", [go], [Ref("Go", CodeEdgeKinds.References, "sample") with { Qualifier = new ExtractQualifier(CodeQualifierKinds.Fixture) }])),
            ],
            File("tests/conf.t", [Member("conf.sample", 0) with { SubKind = CodeSubKinds.Fixture }], scopes: [Open("conf")], imports: [Import(CodeImportForms.Directory, "conf")]),
            File("tests/conf.t", [Member("conf.sample", 0) with { SubKind = CodeSubKinds.Fixture }], scopes: [Open("conf")], imports: [Import(CodeImportForms.Directory, "conf") with { Serves = CodeQualifierKinds.Fixture }]));

        // What a value of no type the code says reaches by a name alone in a file that binds a value's members as C# does: a
        // member made one its type holds alone, which no value reaches.
        static CodeGraphFile ByValue(CodeGraphFile file) => file with { Extract = file.Extract! with { InstancesByValue = true } };
        var run = Member("Card.Run", 0) with { Parent = "t:Card" };
        Case(
            "whether a member is one its type holds alone",
            [ByValue(File("use.t", [go], [Call("Go", "Run", 0, new ExtractQualifier(CodeQualifierKinds.Value))]))],
            File("card.t", [Type("Card"), run]),
            File("card.t", [Type("Card"), run with { Modifiers = [CodeModifiers.Static] }]));

        // What a call returns where its first name is no value's: a value of a type of no file, which reaches nothing the tree
        // declares, till a value an import makes visible is that name, or a base of the type the code is written in is written
        // with type arguments - its members then found by their names.
        reader = "t:Use.Go";
        var card = File("card.t", [Type("Card"), run]);
        var use = Member("Use.Go", 0) with { Parent = "t:Use" };
        ExtractReference[] madeThenRun = [Call("Use.Go", "Make", 0, Named("Item")), Call("Use.Go", "Run", 0, new ExtractQualifier(CodeQualifierKinds.Value) { Link = 0 })];
        Case(
            "a value an import makes visible by a call's first name",
            [ByValue(File("use.t", [Type("Use"), use], madeThenRun, imports: [Import(CodeImportForms.Scope, "lib")])), card],
            File("lib.t", [Member("lib.Stop", 0)], scopes: [Open("lib")]),
            File("lib.t", [Member("lib.Stop", 0), Value("lib.Item", null)], scopes: [Open("lib")]));
        Case(
            "whether a base of the type a call is written in is written with type arguments",
            [ByValue(File("use.t", [Type("Use"), use], [.. madeThenRun, Ref("Use", CodeEdgeKinds.Inherits, "Holder")])), card],
            File("holder.t", [Type("Holder")]),
            File("holder.t", [Type("Holder")], [Ref("Holder", CodeEdgeKinds.Inherits, "Outer`1")]));

        // What a value of a type of no file reaches: an extension of such a type, till it is made one of a type the tree declares.
        Case(
            "what an extension extends, reached on a value of a type of no file",
            [ByValue(File("use.t", [Type("Use"), Value("Use.held", "Ghost"), use], [Call("Use.Go", "Run", 0, new ExtractQualifier(CodeQualifierKinds.Value, "held.next"))])), card],
            File("ext.t", [Type("Ext"), Member("Ext.Run", 0) with { Parent = "t:Ext", Extends = "Ghost" }]),
            File("ext.t", [Type("Ext"), Member("Ext.Run", 0) with { Parent = "t:Ext", Extends = "Card" }]));

        // The keys' join: a key come of a document a read binds to a type, the member its path comes to now a use of it.
        reader = "t:Reader.Timeout";
        Case(
            "a configuration key",
            [
                new CodeGraphFile("reader.t", "t", Extract([Type("Reader"), Value("Reader.Timeout", "int") with { Parent = "t:Reader" }, Member("Load", 0)]) with
                {
                    References = [new ExtractReference("t:Load", CodeEdgeKinds.References, "Reader", 1)],
                    Literals = [new ExtractLiteral("app.json", [new ExtractLiteralPlace(1) { Node = "t:Load", Binds = new ExtractBinding(0) }])],
                }),
            ],
            null,
            new CodeGraphFile("app.json", "json", Extract([new ExtractNode("json:app.json#timeout", CodeNodeKinds.Member, "timeout", "timeout", 1, 1, "timeout") { SubKind = CodeSubKinds.Key }])));

        return cases;
    }

    /// <summary>
    /// A member extending a type of a name several types are - none an import or the member's scopes name - reads its own
    /// <c>this</c> on each of them, never on the first alone: a member one of them declares is found unique, never exact.
    /// </summary>
    [Fact]
    public void AMemberExtendingATypeSeveralAreNamed_ReadsItsThisOnEachOfThem()
    {
        var linked = Link(
            File("lib/w.t", [Type("lib.Widget"), Member("lib.Widget.Draw", 0) with { Parent = "t:lib.Widget" }]),
            File("app/w.t", [Type("app.Widget"), Member("app.Widget.Size", 0) with { Parent = "t:app.Widget" }]),
            File("ext.t", [Member("Ext.Paint", 0) with { Extends = "Widget" }], [Call("Ext.Paint", "Draw", 0, new ExtractQualifier(CodeQualifierKinds.This)), Call("Ext.Paint", "Size", 0, new ExtractQualifier(CodeQualifierKinds.This))]));

        Assert.Equal(
            [Edge("t:Ext.Paint", "t:app.Widget.Size", CodeEdgeKinds.Calls, CodeConfidences.Unique), Edge("t:Ext.Paint", "t:lib.Widget.Draw", CodeEdgeKinds.Calls, CodeConfidences.Unique)],
            linked.Edges.Where(edge => edge.From == "t:Ext.Paint" && edge.Kind == CodeEdgeKinds.Calls));
    }

    /// <summary>
    /// A name written alone in a member's code passes over the scope of members reached by a receiver alone - a type's own that
    /// says so, and the one a member added from outside its type is declared in - and finds what the scope around holds: never
    /// the member itself, nor its sibling.
    /// </summary>
    [Fact]
    public void ANameWrittenAlone_PassesOverTheScopeOfMembersReachedByAReceiverAlone()
    {
        var linked = Link(
            File("lib.t", [Type("lib.Cart") with { MembersByReceiver = true }, Member("lib.Cart.render", 1) with { Parent = "t:lib.Cart" }, Member("lib.render", 1)], [Call("lib.Cart.render", "render", 1)]),
            File("ext.t", [Member("lib.Box.paint", 0) with { Extends = "Box", MembersByReceiver = true }, Member("lib.Box.draw", 0) with { Extends = "Box", MembersByReceiver = true }, Member("lib.draw", 0)], [Call("lib.Box.paint", "draw", 0)], scopes: [new ExtractScope("lib.Box", Open: true) { Parent = QualifiedName.Of("lib") }]));

        Assert.Equal([Edge("t:lib.Cart.render", "t:lib.render", CodeEdgeKinds.Calls, CodeConfidences.Exact)], linked.Edges.Where(edge => edge.From == "t:lib.Cart.render"));
        Assert.Equal([Edge("t:lib.Box.paint", "t:lib.draw", CodeEdgeKinds.Calls, CodeConfidences.Exact)], linked.Edges.Where(edge => edge.From == "t:lib.Box.paint"));
    }

    /// <summary>
    /// A file that keeps its names' kinds apart (<see cref="FileExtract.KindsApart"/>) calls what takes arguments alone, uses a value alone and
    /// reaches a type by neither: where one name is a type, a function and a value, its call is an edge to the function alone, its use to the
    /// value alone, each exact, and a new of the name to the type alone. A file that says so of itself not reaches all three by a call and by a
    /// use, as candidates, and makes the type's edge an instantiation - as every language's file does that keeps no kinds apart.
    /// </summary>
    [Fact]
    public void AFileThatKeepsItsNamesKindsApart_CallsAFunction_UsesAValue_AndReachesATypeByNeither()
    {
        var declared = File("x.t", [Type("x.Cart"), Member("x.Cart", 0) with { Id = "t:x.Cart~2" }, Value("x.Cart", null) with { Id = "t:x.Cart~3" }], scopes: [Open("x")]);
        var use = File(
            "use.t",
            [Member("Go", 0)],
            [
                Call("Go", "Cart", 0, new ExtractQualifier(CodeQualifierKinds.Scope, "x")),
                Ref("Go", CodeEdgeKinds.Uses, "Cart") with { Qualifier = new ExtractQualifier(CodeQualifierKinds.Scope, "x"), Line = 2 },
                Ref("Go", CodeEdgeKinds.Instantiates, "Cart") with { Qualifier = new ExtractQualifier(CodeQualifierKinds.Scope, "x"), Line = 3 },
            ]);
        var apart = Link(declared, use with { Extract = use.Extract! with { KindsApart = true } }).Edges.Where(edge => edge.From == "t:Go").OrderBy(edge => edge.Line).ToList();

        Assert.Equal(
            [
                Edge("t:Go", "t:x.Cart~2", CodeEdgeKinds.Calls, CodeConfidences.Exact),
                Edge("t:Go", "t:x.Cart~3", CodeEdgeKinds.Uses, CodeConfidences.Exact) with { Line = 2 },
                Edge("t:Go", "t:x.Cart", CodeEdgeKinds.Instantiates, CodeConfidences.Exact) with { Line = 3 },
            ],
            apart);

        var together = Link(declared, use).Edges.Where(edge => edge.From == "t:Go").OrderBy(edge => edge.Line).ThenBy(edge => edge.Kind, StringComparer.Ordinal).ThenBy(edge => edge.To, StringComparer.Ordinal).ToList();

        Assert.Equal(
            [
                Edge("t:Go", "t:x.Cart~2", CodeEdgeKinds.Calls, CodeConfidences.Candidates),
                Edge("t:Go", "t:x.Cart~3", CodeEdgeKinds.Calls, CodeConfidences.Candidates),
                Edge("t:Go", "t:x.Cart", CodeEdgeKinds.Instantiates, CodeConfidences.Candidates),
                Edge("t:Go", "t:x.Cart", CodeEdgeKinds.Uses, CodeConfidences.Candidates) with { Line = 2 },
                Edge("t:Go", "t:x.Cart~2", CodeEdgeKinds.Uses, CodeConfidences.Candidates) with { Line = 2 },
                Edge("t:Go", "t:x.Cart~3", CodeEdgeKinds.Uses, CodeConfidences.Candidates) with { Line = 2 },
                Edge("t:Go", "t:x.Cart", CodeEdgeKinds.Instantiates, CodeConfidences.Exact) with { Line = 3 },
            ],
            together);
    }

    /// <summary>
    /// A new in a file that keeps its names' kinds apart (<see cref="FileExtract.KindsApart"/>) makes no constructor function: it is a type
    /// alone, though a member another file declares to extend the function makes one of it - where a new of the name, in a file that says
    /// nothing of the kinds of its names, is an edge to the function.
    /// </summary>
    [Fact]
    public void ANewInAFileThatKeepsItsNamesKindsApart_MakesNoConstructorFunction()
    {
        var declared = new[] { File("widget.t", [Member("Widget", 0)]), File("ext.t", [Member("Widget.draw", 0) with { Extends = "Widget" }]) };
        var use = File("use.t", [Member("Go", 0)], [Ref("Go", CodeEdgeKinds.Instantiates, "Widget")], imports: [Import(CodeImportForms.Relative, "widget.t")]);

        var kept = Link([.. declared, use with { Extract = use.Extract! with { KindsApart = true } }]).Edges.Where(edge => edge.From == "t:Go").ToList();

        Assert.Equal([Edge("t:Go", "t:Widget", CodeEdgeKinds.Instantiates, CodeConfidences.Unique)], Link([.. declared, use]).Edges.Where(edge => edge.From == "t:Go"));
        Assert.Equal([], kept);
    }

    /// <summary>
    /// A file that writes its type names whole (<see cref="FileExtract.WrittenWhole"/>) finds the type or scope of a name's whole qualified name
    /// alone - by a type's qualifier, through the value it declares, by a chain whose head names a type and by a type's chain written as links
    /// past an import's prefix: the one of that whole name, exact, and nothing where none is - never one the scopes its code is in declare by
    /// that name, one an import makes visible nor one whose name ends with it. A file that writes them not is looked for from where the code
    /// stands, as before: the scope's, the import's, the ending's and the value's.
    /// </summary>
    [Fact]
    public void AFileThatWritesItsNamesWhole_FindsTheTypeOfThatWholeNameAlone()
    {
        var declared = new[]
        {
            File(
                "lib.t",
                [
                    Type("Clock"), Member("Clock.Tick", 0) with { Parent = "t:Clock" }, Value("Clock.inner", "Inner") with { Parent = "t:Clock" },
                    Type("Inner"), Member("Inner.Run", 0) with { Parent = "t:Inner" },
                ]),
            File(
                "app.t",
                [
                    Type("app.Clock"), Member("app.Clock.Tick", 0) with { Parent = "t:app.Clock" }, Value("app.Clock.inner", "app.Inner") with { Parent = "t:app.Clock" },
                    Type("app.Inner"), Member("app.Inner.Run", 0) with { Parent = "t:app.Inner" }, Type("app.Lib.Mailer"), Member("app.Lib.Mailer.Send", 0) with { Parent = "t:app.Lib.Mailer" },
                ],
                scopes: [Open("app"), Open("app.Lib")]),
        };
        var use = File(
            "use.t",
            [Member("app.Go", 0), Value("app.clock", "Clock")],
            [
                Call("app.Go", "Tick", 0, new ExtractQualifier(CodeQualifierKinds.Type, "Clock")),
                Call("app.Go", "Send", 0, new ExtractQualifier(CodeQualifierKinds.Type, "Lib.Mailer")) with { Line = 2 },
                Call("app.Go", "Tick", 0, new ExtractQualifier(CodeQualifierKinds.Value, "clock")) with { Line = 3 },
                Call("app.Go", "Run", 0, new ExtractQualifier(CodeQualifierKinds.Value, "Clock.inner")) with { Line = 4 },
            ],
            scopes: [Open("app")]);

        Assert.Equal(
            [
                new CodeEdge("t:app.Go", "t:Clock.Tick", CodeEdgeKinds.Calls, 1, CodeConfidences.Exact),
                new CodeEdge("t:app.Go", "t:Clock.Tick", CodeEdgeKinds.Calls, 3, CodeConfidences.Exact),
                new CodeEdge("t:app.Go", "t:Inner.Run", CodeEdgeKinds.Calls, 4, CodeConfidences.Exact),
            ],
            Link([.. declared, use with { Extract = use.Extract! with { WrittenWhole = true } }]).Edges.Where(edge => edge.From == "t:app.Go").OrderBy(edge => edge.Line));

        Assert.Equal(
            [
                new CodeEdge("t:app.Go", "t:app.Clock.Tick", CodeEdgeKinds.Calls, 1, CodeConfidences.Exact),
                new CodeEdge("t:app.Go", "t:app.Lib.Mailer.Send", CodeEdgeKinds.Calls, 2, CodeConfidences.Exact),
                new CodeEdge("t:app.Go", "t:app.Clock.Tick", CodeEdgeKinds.Calls, 3, CodeConfidences.Exact),
                new CodeEdge("t:app.Go", "t:app.Inner.Run", CodeEdgeKinds.Calls, 4, CodeConfidences.Exact),
            ],
            Link([.. declared, use]).Edges.Where(edge => edge.From == "t:app.Go").OrderBy(edge => edge.Line));

        // A type's chain written as links past an import's prefix is, written whole, the whole name its links spell - which nothing declares -
        // and never what the import makes visible.
        var shapes = File("lib/shapes.t", [Type("Outer"), Type("Outer.Inner"), Type("Outer.Inner.Deep"), Member("Outer.Inner.Deep.Run", 0)]);
        var chain = File(
            "typed.t",
            [Member("Typed", 0)],
            [
                Ref("Typed", CodeEdgeKinds.Uses, "Outer") with { Qualifier = Prefix("lib.shapes") },
                Ref("Typed", CodeEdgeKinds.Uses, "Inner") with { Qualifier = new ExtractQualifier(CodeQualifierKinds.Type) { Link = 0 } },
                Ref("Typed", CodeEdgeKinds.Uses, "Deep") with { Qualifier = new ExtractQualifier(CodeQualifierKinds.Type) { Link = 1 } },
                Call("Typed", "Run", 0, new ExtractQualifier(CodeQualifierKinds.Type) { Link = 2 }),
            ],
            imports: [Import(CodeImportForms.Relative, "lib/shapes.t") with { Prefix = "lib.shapes" }]);
        var typed = Link(shapes, chain).Edges.Where(edge => edge is { From: "t:Typed", Kind: CodeEdgeKinds.Calls }).ToList();
        var whole = Link(shapes, chain with { Extract = chain.Extract! with { WrittenWhole = true } }).Edges.Where(edge => edge is { From: "t:Typed", Kind: CodeEdgeKinds.Calls }).ToList();

        Assert.Equal([Edge("t:Typed", "t:Outer.Inner.Deep.Run", CodeEdgeKinds.Calls, CodeConfidences.Exact)], typed);
        Assert.Equal([], whole);
    }

    /// <summary>
    /// A fixture qualifier reaches a fixture alone - a member of that kind within a kind - as every qualifier that names the kind it
    /// reaches does: through the scope import that serves fixtures, exact; a type of that kind, and a member of none, are not reached.
    /// </summary>
    [Fact]
    public void AFixtureQualifier_ReachesAFixtureMemberAlone()
    {
        var test = File("tests/t.t", [Member("Go", 0)], [Ref("Go", CodeEdgeKinds.References, "sample") with { Qualifier = new ExtractQualifier(CodeQualifierKinds.Fixture) }]);
        IReadOnlyList<CodeEdge> Reached(ExtractNode sample)
            => [.. Link(test, File("tests/conf.t", [sample], scopes: [Open("c")], imports: [Import(CodeImportForms.Directory, "c") with { Serves = CodeQualifierKinds.Fixture }])).Edges.Where(edge => edge.From == "t:Go")];

        Assert.Equal([Edge("t:Go", "t:c.sample", CodeEdgeKinds.References, CodeConfidences.Exact)], Reached(Member("c.sample", 0) with { SubKind = CodeSubKinds.Fixture }));
        Assert.Empty(Reached(Type("c.sample") with { SubKind = CodeSubKinds.Fixture }));
        Assert.Empty(Reached(Member("c.sample", 0)));
    }

    /// <summary>
    /// An import that serves fixtures serves those it lets through alone - where it shows some, no other, and never one it
    /// hides - and one it does not is looked for in the next.
    /// </summary>
    [Fact]
    public void AnImportThatServesFixtures_ServesThoseItLetsThroughAlone()
    {
        var test = File("tests/t.t", [Member("Go", 0)], [Asked("sample"), Asked("other")]);
        var serving = Import(CodeImportForms.Directory, "c") with { Serves = CodeQualifierKinds.Fixture };
        string[] Reached(params ExtractImport[] imports)
            => [.. Link(test, File("tests/conf.t", [Provided("c.sample"), Provided("c.other"), Provided("d.other")], scopes: [Open("c"), Open("d")], imports: imports))
                .Edges.Where(edge => edge.From == "t:Go").Select(edge => edge.To).Order(StringComparer.Ordinal)];

        Assert.Equal(["t:c.other", "t:c.sample"], Reached(serving));
        Assert.Equal(["t:c.sample"], Reached(serving with { Show = ["sample"] }));
        Assert.Equal(["t:c.other"], Reached(serving with { Hide = ["sample"] }));
        Assert.Equal(["t:c.sample", "t:d.other"], Reached(serving with { Show = ["sample"] }, serving with { Target = "d" }));
    }

    /// <summary>
    /// A fixture qualifier that names a language reaches every fixture of the name of that language, wherever it is
    /// declared and whatever the test's own scopes and the imports made for it hold, exact - never another language's, a
    /// member that is no fixture, nor what it is made from - and what links again after one comes finds it.
    /// </summary>
    [Fact]
    public void AFixtureQualifierOfALanguage_ReachesEachOfItsFixturesOfTheName_WhereverItIs()
    {
        var qualifier = new ExtractQualifier(CodeQualifierKinds.Fixture, "t");
        CodeGraphFile[] before =
        [
            File("tests/t.t", [Member("Go", 0), Provided("shared") with { Id = "t:own" }], [Asked("shared") with { Qualifier = qualifier }, Asked("shared") with { From = "t:own", Qualifier = qualifier }]),
            File("tests/conf.t", [Provided("c.shared")], scopes: [Open("c")], imports: [Import(CodeImportForms.Directory, "c") with { Serves = CodeQualifierKinds.Fixture }]),
            File("far/plain.t", [Member("far.shared", 0)]),
            File("far/a.u", [Provided("u.shared")]) with { Language = "u" },
        ];
        var linked = Again(before, [.. before, File("far/b.t", [Provided("far.in.shared")])]);

        Assert.Equal(
            [
                Edge("t:Go", "t:c.shared", CodeEdgeKinds.References, CodeConfidences.Exact), Edge("t:Go", "t:far.in.shared", CodeEdgeKinds.References, CodeConfidences.Exact),
                Edge("t:Go", "t:own", CodeEdgeKinds.References, CodeConfidences.Exact),
            ],
            linked.Edges.Where(edge => edge.From == "t:Go").OrderBy(edge => edge.To, StringComparer.Ordinal));
        Assert.Equal(["t:c.shared", "t:far.in.shared"], linked.Edges.Where(edge => edge.From == "t:own").Select(edge => edge.To).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(
            Link(File("t.t", [Member("Go", 0), Provided("shared")], [Asked("shared") with { Qualifier = new ExtractQualifier(CodeQualifierKinds.Fixture, "u") }])).Edges,
            edge => edge.From == "t:Go");
    }

    /// <summary>A reference <c>Go</c> makes to the fixture <paramref name="name"/> names.</summary>
    private static ExtractReference Asked(string name) => Ref("Go", CodeEdgeKinds.References, name) with { Qualifier = new ExtractQualifier(CodeQualifierKinds.Fixture) };

    /// <summary>A fixture of <paramref name="qualified"/> name.</summary>
    private static ExtractNode Provided(string qualified) => Member(qualified, 0) with { SubKind = CodeSubKinds.Fixture };

    /// <summary>
    /// What a reference found - nothing, or several - gives its node the sign of why, as the way it is written tells it, no language
    /// named, each one thing the linker knows: a fixture no scope and no serving import provides; a name, or a prefix, only an import
    /// that names no file of the tree binds; a name written alone nothing binds, in a file that binds its names within it - none in a
    /// file that does not, and none where an import naming a file of the tree binds the name, though each is counted external
    /// alike - a directory's import, which every file of its language is given, naming a scope and no file, binds none of them;
    /// candidates through an import of two places, both places declaring the name or one alone, as that import's file's own node is
    /// signed beside its edges; and any other candidates. A use, which is recall, and a probe that found nothing, which misses nothing,
    /// give none.
    /// </summary>
    [Fact]
    public void AFinding_GivesItsNodeTheSignOfWhyItFoundNothingOrSeveral()
    {
        static CodeGraphFile Within(CodeGraphFile file) => file with { Extract = file.Extract! with { BoundWithin = true } };

        var linked = Link(
            Within(File("t/test.t", [Member("UsesFixture", 0)], [Ref("UsesFixture", CodeEdgeKinds.References, "sample") with { Qualifier = new ExtractQualifier(CodeQualifierKinds.Fixture) }])),
            Within(File(
                "outside.t",
                [Member("Outside", 0), Member("Prefixed", 0)],
                [Call("Outside", "convert", 1), Call("Prefixed", "get", 0, Prefix("requests"))],
                imports: [Import(CodeImportForms.Relative, "vendor/rates.t") with { Show = ["convert"] }, Import(CodeImportForms.Relative, "requests.t") with { Prefix = "requests" }])),
            Within(File(
                "unbound.t",
                [Member("Unbound", 0), Member("UsesOnly", 0), Member("Probing", 0)],
                [Call("Unbound", "nowhere", 0), Ref("UsesOnly", CodeEdgeKinds.Uses, "absent"), Ref("Probing", CodeEdgeKinds.Calls, "absent") with { Probe = true }])),
            File("open.t", [Member("Open", 0)], [Call("Open", "nowhere", 0)]),
            Within(File("present.t", [Member("Present", 0)], [Call("Present", "missing", 0)], imports: [Import(CodeImportForms.Relative, "lib.t") with { Show = ["missing"] }])),
            File("lib.t", [Member("Other", 0)]),
            Within(File(
                "tools/run.t",
                [Member("Run", 0), Member("Solo", 0)],
                [Call("Run", "pack", 0, Prefix("h")), Call("Solo", "solo", 0, Prefix("h"))],
                imports: [Import(CodeImportForms.Relative, "helper.t") with { Prefix = "h", Either = true }, Import(CodeImportForms.Relative, "../helper.t") with { Prefix = "h", Fallback = true }])),
            File("tools/helper.t", [Member("pack", 0) with { Id = "t:near.pack" }, Member("solo", 0) with { Id = "t:near.solo" }]),
            File("helper.t", [Member("pack", 0) with { Id = "t:far.pack" }]),
            File("duck.t", [Member("Duck", 0)], [Call("Duck", "quack", 0, new ExtractQualifier(CodeQualifierKinds.Value))]),
            File("ducks/a.t", [Member("quack", 0) with { Id = "t:a.quack" }]),
            File("ducks/b.t", [Member("quack", 0) with { Id = "t:b.quack" }]),
            File("top.t", [], imports: [Import(CodeImportForms.Directory, "far") with { Global = true }]));

        Assert.Equal(
            [
                "file:tools/run.t: candidate-imports",
                "t:Duck: candidates",
                "t:Outside: outside-import",
                "t:Prefixed: outside-import",
                "t:Run: candidate-imports",
                "t:Solo: candidate-imports",
                "t:Unbound: unbound",
                "t:UsesFixture: unprovided-fixture",
            ],
            SignsOf(linked));

        // Counted external all the same - a name the repository declares nowhere, one an import of a file of the tree binds - but no
        // sign of either: nothing the linker knows tells why. A directory's import, given to every file of the language, names a
        // scope and no file: it makes no name an outside import's.
        Assert.Equal(1, linked.External["t:Open"]);
        Assert.Equal(1, linked.External["t:Present"]);
        Assert.Equal(
            [Edge("t:Run", "t:far.pack", CodeEdgeKinds.Calls, CodeConfidences.Candidates), Edge("t:Run", "t:near.pack", CodeEdgeKinds.Calls, CodeConfidences.Candidates)],
            linked.Edges.Where(edge => edge.From == "t:Run").OrderBy(edge => edge.To, StringComparer.Ordinal));
        Assert.Equal([Edge("t:Solo", "t:near.solo", CodeEdgeKinds.Calls, CodeConfidences.Candidates)], linked.Edges.Where(edge => edge.From == "t:Solo"));
    }

    /// <summary>
    /// A chain written as links is bound where its head is: a link that found nothing past a head only an import naming no file of
    /// the tree binds gives outside-import, though its own qualifier writes no name - here past a probe that found nothing, which
    /// gives none - and one left candidates through an import taken as several gives candidate-imports, as its head does, both places
    /// declaring the type or one alone: a member of a type an import of two places reaches is a candidate as the type is.
    /// </summary>
    [Fact]
    public void AChainWrittenAsLinks_GivesTheSignItsHeadsImportGives()
    {
        static CodeGraphFile Within(CodeGraphFile file) => file with { Extract = file.Extract! with { BoundWithin = true } };

        var linked = Link(
            Within(File(
                "outside.t",
                [Member("Outside", 0)],
                [Ref("Outside", CodeEdgeKinds.Uses, "version") with { Qualifier = Prefix("np"), Probe = true }, Call("Outside", "split", 0, new ExtractQualifier(CodeQualifierKinds.Type) { Link = 0 })],
                imports: [Import(CodeImportForms.Relative, "vendor/numpy.t") with { Prefix = "np" }])),
            Within(File(
                "tools/run.t",
                [Member("Run", 0), Member("Solo", 0)],
                [
                    Ref("Run", CodeEdgeKinds.Uses, "Box") with { Qualifier = Prefix("h") }, Call("Run", "pack", 0, new ExtractQualifier(CodeQualifierKinds.Type) { Link = 0 }),
                    Ref("Solo", CodeEdgeKinds.Uses, "Crate") with { Qualifier = Prefix("h") }, Call("Solo", "pack", 0, new ExtractQualifier(CodeQualifierKinds.Type) { Link = 2 }),
                ],
                imports: [Import(CodeImportForms.Relative, "helper.t") with { Prefix = "h", Either = true }, Import(CodeImportForms.Relative, "../helper.t") with { Prefix = "h", Fallback = true }])),
            File(
                "tools/helper.t",
                [
                    Type("Box") with { Id = "t:near.Box" }, Member("Box.pack", 0) with { Id = "t:near.Box.pack", Parent = "t:near.Box" },
                    Type("Crate") with { Id = "t:near.Crate" }, Member("Crate.pack", 0) with { Id = "t:near.Crate.pack", Parent = "t:near.Crate" },
                ]),
            File("helper.t", [Type("Box") with { Id = "t:far.Box" }, Member("Box.pack", 0) with { Id = "t:far.Box.pack", Parent = "t:far.Box" }]));

        Assert.Equal(["file:tools/run.t: candidate-imports", "t:Outside: outside-import", "t:Run: candidate-imports", "t:Solo: candidate-imports"], SignsOf(linked));
        Assert.Equal(
            [Edge("t:Run", "t:far.Box.pack", CodeEdgeKinds.Calls, CodeConfidences.Candidates), Edge("t:Run", "t:near.Box.pack", CodeEdgeKinds.Calls, CodeConfidences.Candidates)],
            linked.Edges.Where(edge => edge is { From: "t:Run", Kind: CodeEdgeKinds.Calls }).OrderBy(edge => edge.To, StringComparer.Ordinal));
        Assert.Equal(
            [Edge("t:Solo", "t:near.Crate", CodeEdgeKinds.Uses, CodeConfidences.Candidates), Edge("t:Solo", "t:near.Crate.pack", CodeEdgeKinds.Calls, CodeConfidences.Candidates)],
            linked.Edges.Where(edge => edge.From == "t:Solo"));
    }

    /// <summary>
    /// What an import of two places reaches is a candidate of each, though one place alone declares it, by every way a reference
    /// reaches through one: a name written alone it lets, a member of a type a qualifier names through its prefix, and a member of the
    /// value a chain of names reaches from a type it lets - the type's doubt carried along the chain to what is found on its value. Each
    /// gives the sign of the import, never of a name bound alone.
    /// </summary>
    [Fact]
    public void WhatAnImportOfTwoPlacesReaches_IsACandidate_ANameATypesMemberAndAValuesMemberAlike()
    {
        static CodeGraphFile Within(CodeGraphFile file) => file with { Extract = file.Extract! with { BoundWithin = true } };

        var linked = Link(
            Within(File(
                "tools/run.t",
                [Member("Bare", 0), Member("Named", 0), Member("Valued", 0)],
                [Call("Bare", "solo", 0), Call("Named", "make", 0, new ExtractQualifier(CodeQualifierKinds.Type, "h.Box")), Call("Valued", "go", 0, new ExtractQualifier(CodeQualifierKinds.Value, "Box.inner"))],
                imports:
                [
                    Import(CodeImportForms.Relative, "helper.t") with { Either = true }, Import(CodeImportForms.Relative, "../helper.t") with { Fallback = true },
                    Import(CodeImportForms.Relative, "helper.t") with { Prefix = "h", Either = true }, Import(CodeImportForms.Relative, "../helper.t") with { Prefix = "h", Fallback = true },
                ])),
            File(
                "tools/helper.t",
                [
                    Member("solo", 0) with { Id = "t:near.solo" },
                    Type("Box") with { Id = "t:near.Box" }, Member("Box.make", 0) with { Id = "t:near.Box.make", Parent = "t:near.Box" },
                    Value("Box.inner", "Inner") with { Id = "t:near.Box.inner", Parent = "t:near.Box" },
                    Type("Inner") with { Id = "t:near.Inner" }, Member("Inner.go", 0) with { Id = "t:near.Inner.go", Parent = "t:near.Inner" },
                ]),
            File("helper.t", [Member("other", 0) with { Id = "t:far.other" }]));

        Assert.Equal(
            [
                Edge("t:Bare", "t:near.solo", CodeEdgeKinds.Calls, CodeConfidences.Candidates),
                Edge("t:Named", "t:near.Box.make", CodeEdgeKinds.Calls, CodeConfidences.Candidates),
                Edge("t:Valued", "t:near.Inner.go", CodeEdgeKinds.Calls, CodeConfidences.Candidates),
            ],
            linked.Edges.Where(edge => edge.From is "t:Bare" or "t:Named" or "t:Valued"));
        Assert.Equal(
            ["file:tools/run.t: candidate-imports", "t:Bare: candidate-imports", "t:Named: candidate-imports", "t:Valued: candidate-imports"],
            SignsOf(linked));
    }

    /// <summary>
    /// What a file's node shows the join of files does not see (<see cref="CodeFilesJoined.Signs"/>) is among the signs the
    /// link gives: a place a project copies a file to that no pattern reads, said on that file's node with why, and nothing
    /// else said.
    /// </summary>
    [Fact]
    public void WhatAFilesNodeShowsTheJoinDoesNotSee_IsAmongTheLinksSigns()
    {
        const string App = "src/app/app.project";

        var linked = CodeGraphLinker.Link(
        [
            new CodeGraphFile(App, "project", new FileExtract([new ExtractNode($"project:{App}", CodeNodeKinds.Project, App, App, 1, 1, App)])
            {
                Items = [new ExtractItem(["../../shared/s.txt"], 9) { Copies = true, Seen = "   /s.txt" }],
            }),
            new CodeGraphFile("shared/s.txt", null, null),
        ], TreeRoots.Any);

        Assert.Equal(
            ["file:shared/s.txt: a project copies it to 'src/app/   /s.txt', no path a pattern reads (it holds a name of white space alone), so which sets of files hold it there cannot be asked"],
            SignsOf(linked));
    }

    /// <summary>The signs each node of <paramref name="linked"/> gave, a line a node, in the order of their ids.</summary>
    private static string[] SignsOf(CodeGraphLinked linked)
        => [.. linked.Signs.OrderBy(signs => signs.Key, StringComparer.Ordinal).Select(signs => $"{signs.Key}: {string.Join(", ", signs.Value)}")];

    /// <summary>Two files of one path are no tree: the linker refuses them.</summary>
    [Fact]
    public void TwoFilesOfOnePath_AreRefused()
        => Assert.Throws<ArgumentException>(() => Link(File("a.t", [Member("Go", 0)]), File("a.t", [Member("Stop", 0)])));

    /// <summary>
    /// The link made again from <paramref name="before"/>'s, each file of <paramref name="after"/> that is one of
    /// <paramref name="before"/>'s given as that very object - held to be the whole link of <paramref name="after"/>
    /// (<see cref="MadeAgain"/>) - as an answer of one hop reads it (<see cref="Stood"/>).
    /// </summary>
    private static CodeGraphLinked Again(IReadOnlyList<CodeGraphFile> before, IReadOnlyList<CodeGraphFile> after) => Stood(MadeAgain(CodeGraphLinker.Link(before, TreeRoots.Any), after));

    /// <summary>
    /// The link made again from <paramref name="previous"/> of <paramref name="files"/>, as the linker gives it, sets of
    /// candidates and all - held to be the whole link of <paramref name="files"/> (<see cref="Same"/>), and to find no more
    /// references than it.
    /// </summary>
    private static CodeGraphLinked MadeAgain(CodeGraphLinked previous, IReadOnlyList<CodeGraphFile> files)
    {
        var again = CodeGraphLinker.Relink(previous, files, TreeRoots.Any);
        var whole = CodeGraphLinker.Link(files, TreeRoots.Any);

        Same(whole, again);
        Assert.True(again.References <= whole.References);
        Covered(previous, again);
        return again;
    }

    /// <summary>
    /// Holds <paramref name="again"/>, a link made again, to be <paramref name="whole"/>, the whole link of the same tree: as
    /// an answer of one hop reads each (<see cref="Stood"/>) - every edge and node in order, each name outside the tree, each
    /// sign - and in the sets of candidates it stands its references' candidates for by (<see cref="Sets"/>), which that
    /// reading leaves out.
    /// </summary>
    private static void Same(CodeGraphLinked whole, CodeGraphLinked again)
    {
        var (one, other) = (Stood(whole), Stood(again));

        Assert.Equal(one.Edges, other.Edges);
        Assert.Equal(one.Symbols, other.Symbols, SymbolComparer.Instance);
        Assert.Equal([.. whole.External], [.. again.External]);
        Assert.Equal(SignsOf(whole), SignsOf(again));
        Assert.Equal(Sets(whole), Sets(again));

        // What each keeps of its counts from link to link is what its edges and nodes count.
        Assert.Equal(Counted(whole), Kept(whole));
        Assert.Equal(Counted(again), Kept(again));
    }

    /// <summary>
    /// Holds what <paramref name="after"/>, made again from <paramref name="before"/>, says it changed (<c>CodeGraphLinked.Change</c>)
    /// to name every key whose value differs between the two and no other - each node by its id, each edge by its place, each node's
    /// count of references that named nothing and its signs - and what it reads of each node and edge it names by its key
    /// alone (<c>LinkedSymbols.Of</c>, <c>KeptOutput.EdgeAt</c>) to be what the link answers there.
    /// </summary>
    private static void Covered(CodeGraphLinked before, CodeGraphLinked after)
    {
        var change = Assert.IsType<LinkChange>(after.Change);
        var (nodesBefore, nodesAfter) = (before.Symbols.ToDictionary(node => node.Id, StringComparer.Ordinal), after.Symbols.ToDictionary(node => node.Id, StringComparer.Ordinal));
        var (edgesBefore, edgesAfter) = (before.Edges.ToDictionary(edge => (edge.From, edge.To, edge.Kind, edge.Line)), after.Edges.ToDictionary(edge => (edge.From, edge.To, edge.Kind, edge.Line)));
        var (signsBefore, signsAfter) = (before.Signs.ToDictionary(node => node.Key, node => string.Join('\n', node.Value), StringComparer.Ordinal), after.Signs.ToDictionary(node => node.Key, node => string.Join('\n', node.Value), StringComparer.Ordinal));

        Assert.Equal(nodesBefore.Keys.Union(nodesAfter.Keys, StringComparer.Ordinal).Where(id => !(nodesBefore.TryGetValue(id, out var was) && nodesAfter.TryGetValue(id, out var now) ? SymbolComparer.Instance.Equals(was, now) : nodesBefore.ContainsKey(id) == nodesAfter.ContainsKey(id))).Order(StringComparer.Ordinal), change.Nodes.Order(StringComparer.Ordinal));
        Assert.Equal(edgesBefore.Keys.Union(edgesAfter.Keys).Where(place => edgesBefore.GetValueOrDefault(place) != edgesAfter.GetValueOrDefault(place)).Order(), change.Edges.Order());
        Assert.Equal(before.External.Keys.Union(after.External.Keys, StringComparer.Ordinal).Where(id => before.External.GetValueOrDefault(id) != after.External.GetValueOrDefault(id)).Order(StringComparer.Ordinal), change.External.Order(StringComparer.Ordinal));
        Assert.Equal(signsBefore.Keys.Union(signsAfter.Keys, StringComparer.Ordinal).Where(id => signsBefore.GetValueOrDefault(id) != signsAfter.GetValueOrDefault(id)).Order(StringComparer.Ordinal), change.Signs.Order(StringComparer.Ordinal));

        // The parts of its owners are all it answers, each thing once, and those that moved are the ones it names.
        var (partsBefore, partsAfter) = (Parts(before), Parts(after));
        Assert.Equal(partsBefore.Keys.Union(partsAfter.Keys).Where(owner => partsBefore.GetValueOrDefault(owner) != partsAfter.GetValueOrDefault(owner)).Order(), change.Owners);

        var symbols = Assert.IsType<CodeGraphLinker.LinkedSymbols>(after.Symbols);

        foreach (var id in change.Nodes)
        {
            Assert.True(nodesAfter.TryGetValue(id, out var node) ? SymbolComparer.Instance.Equals(node, symbols.Of(id)) : symbols.Of(id) is null, id);
        }

        foreach (var place in change.Edges)
        {
            Assert.Equal(edgesAfter.GetValueOrDefault(place), after.Memory!.Output.EdgeAt(place));
        }
    }

    /// <summary>What each owner's part of <paramref name="linked"/> says, all of it held to be what the link answers, each thing once (<c>CodeGraphLinked.PartOf</c>).</summary>
    private static Dictionary<LinkOwner, string> Parts(CodeGraphLinked linked)
    {
        var parts = linked.Owners.ToDictionary(owner => owner, owner => Assert.IsType<LinkPart>(linked.PartOf(owner)));

        Assert.Equal(linked.Symbols.Select(node => node.Id).Order(StringComparer.Ordinal), parts.Values.SelectMany(part => part.Nodes).Select(node => node.Id).Order(StringComparer.Ordinal));
        Assert.Equal(linked.Edges, parts.Values.SelectMany(part => part.Edges).Order(KeptOutput.EdgeOrder));
        Assert.Equal(linked.External.OrderBy(node => node.Key, StringComparer.Ordinal), parts.Values.SelectMany(part => part.External).OrderBy(node => node.Key, StringComparer.Ordinal));
        Assert.Equal(linked.Signs.Keys.Order(StringComparer.Ordinal), parts.Values.SelectMany(part => part.Signs).Select(node => node.Key).Order(StringComparer.Ordinal));

        return parts.ToDictionary(part => part.Key, part => string.Join(
            '\n',
            part.Value.Nodes.Select(node => $"{node.Id} {node.Kind} [{string.Join(", ", node.Paths)}] {node.Set?.Id} [{string.Join(", ", node.Names?.Copied ?? [])}] [{string.Join(", ", node.Names?.Embedded ?? [])}]")
                .Concat(part.Value.Edges.Select(edge => edge.ToString()))
                .Concat(part.Value.External.Select(node => $"{node.Key}: {node.Value}"))
                .Concat(part.Value.Signs.Select(node => $"{node.Key}: {string.Join(", ", node.Value)}"))));
    }

    /// <summary>What <paramref name="linked"/>'s edges count of each kind and its nodes other than files' of each scheme, a line each, counted of them all.</summary>
    private static string[] Counted(CodeGraphLinked linked)
        => [.. linked.Edges.CountBy(edge => edge.Kind, StringComparer.Ordinal).OrderBy(kind => kind.Key, StringComparer.Ordinal).Select(kind => $"edges {kind.Key}: {kind.Value}"),
            .. linked.Symbols.Where(symbol => symbol.Kind != CodeNodeKinds.File).CountBy(symbol => CodeGraphIds.Scheme(symbol.Id), StringComparer.Ordinal).OrderBy(scheme => scheme.Key, StringComparer.Ordinal).Select(scheme => $"nodes {scheme.Key}: {scheme.Value}")];

    /// <summary>What <paramref name="linked"/> keeps of the counts <see cref="Counted"/> makes, a line each (<c>CodeGraphLinked.Kinds</c>, <c>CodeGraphLinked.Schemes</c>).</summary>
    private static string[] Kept(CodeGraphLinked linked)
        => [.. linked.Kinds!.Select(kind => $"edges {kind.Key}: {kind.Value}"), .. linked.Schemes!.Select(scheme => $"nodes {scheme.Key}: {scheme.Value}")];

    /// <summary>
    /// The sets of candidates of <paramref name="linked"/>, a line each in ordinal order: each set's node, each edge into a
    /// set and each edge from one to a member, with its kind, line and confidence.
    /// </summary>
    private static string[] Sets(CodeGraphLinked linked)
        => [.. linked.Symbols.Where(symbol => symbol.Kind == CodeNodeKinds.Candidates).Select(symbol => $"set {symbol.Id} in [{string.Join(", ", symbol.Paths)}]")
            .Concat(linked.Edges.Where(edge => CodeCandidateSet.IsId(edge.From) || CodeCandidateSet.IsId(edge.To)).Select(edge => $"{edge.From} {edge.Kind} {edge.To} at {edge.Line}, {edge.Confidence}"))
            .Order(StringComparer.Ordinal)];

    /// <summary>The paths a tree made at random holds its files at.</summary>
    private static readonly string[] RandomPaths = ["lib/x.t", "lib/y.t", "lib/in/w.t", "app/m.t", "app/n.t", "app/ui/v.t", "far/z.t", "top.t", "q/r.t", "s.t"];

    /// <summary>The scopes a tree made at random declares.</summary>
    private static readonly string[] RandomScopes = ["lib", "app", "far", "lib.in", "app.ui"];

    /// <summary>The names a tree made at random declares and names: few enough to meet, enough that a change touches some alone.</summary>
    private static readonly string[] RandomNames = ["A", "B", "C", "D", "E", "F", "G", "H", "Run", "Stop", "Make", "Next"];

    private static T Pick<T>(Random random, IReadOnlyList<T> from) => from[random.Next(from.Count)];

    private static bool Chance(Random random, int one) => random.Next(one) == 0;

    /// <summary>The first parts a dotted name made at random may begin with: a scope, a scope's last part, a name.</summary>
    private static readonly string[] RandomHeads = [.. RandomScopes, "in", "ui", .. RandomNames];

    /// <summary>A name, or a dotted name of two or three parts: a scope, a scope's last part or a name, then names.</summary>
    private static string Dotted(Random random)
        => random.Next(5) switch
        {
            0 or 1 => Pick(random, RandomNames),
            2 => $"{Pick(random, RandomHeads)}.{Pick(random, RandomNames)}.{Pick(random, RandomNames)}",
            _ => $"{Pick(random, RandomHeads)}.{Pick(random, RandomNames)}",
        };

    /// <summary>A file of a tree made at random, at a path of <see cref="RandomPaths"/>.</summary>
    internal static CodeGraphFile RandomFile(Random random, string? at = null)
    {
        var path = at ?? Pick(random, RandomPaths);

        if (Chance(random, 15))
        {
            return new CodeGraphFile(path, "t", null);
        }

        var declared = RandomScopes.Where(_ => Chance(random, 2)).Select(scope => new ExtractScope(scope, Open: !Chance(random, 6)) { Parent = Chance(random, 3) ? QualifiedName.Of(Pick(random, RandomScopes)) : null }).ToList();
        var nodes = new List<ExtractNode>();

        for (var types = random.Next(0, 4); types > 0; types--)
        {
            AddType(random, nodes, declared);
        }

        if (Chance(random, 4) && declared.Count > 0)
        {
            AddNamespace(random, nodes, declared);
        }

        if (Chance(random, 3))
        {
            nodes.Add(new ExtractNode($"t:{path}.Go", CodeNodeKinds.Member, "Go", "Go", 1, 1, "Go") { MinArity = 0, MaxArity = 0 });
        }

        // Now and then data - a configuration key, an element, a style rule, a variable, a mixin, keyframes - of a name code
        // names too, and a type that says it is a part of a declaration other files hold parts of.
        for (var data = Chance(random, 2) ? random.Next(1, 3) : 0; data > 0; data--)
        {
            var name = Pick(random, RandomData);

            if (nodes.All(node => node.Id != $"t:{path}#{name}"))
            {
                nodes.Add(new ExtractNode($"t:{path}#{name}", CodeNodeKinds.Member, name, name, 1, 1, name) { SubKind = Pick(random, RandomDataKinds) });
            }
        }

        if (Chance(random, 4) && nodes.FindIndex(node => node.Kind == CodeNodeKinds.Type) is var part and >= 0)
        {
            nodes[part] = nodes[part] with { Part = true };
        }

        var references = new List<ExtractReference>();

        foreach (var type in nodes.Where(node => node.Kind == CodeNodeKinds.Type && Chance(random, 2)))
        {
            references.Add(RandomBase(random, type.Id.Whole()));
        }

        for (var made = nodes.Count == 0 ? 0 : random.Next(0, 9); made > 0; made--)
        {
            references.Add(RandomReference(random, Pick(random, nodes).Id.Whole(), made, Pick(random, nodes).Id.Whole()));
        }

        // Now and then a file of a language that binds its names within it, one that keeps its names' kinds apart, one that writes its type names
        // whole, one that binds a value's members as C# does, one that says its directory is a unit of its layout or declares a root of it, and
        // one that publishes names - and what its own imports that take published names take.
        IReadOnlyList<string>? published = Chance(random, 3) ? [.. RandomNames.Where(_ => Chance(random, 4))] : null;

        return Marked(random, new CodeGraphFile(path, Chance(random, 12) ? "u" : "t", new FileExtract(nodes)
        {
            References = references,
            Scopes = declared,
            Imports = RandomImports(random),
            AddressRoots = Chance(random, 5) ? [RandomRoot(random)] : [],
            PathMappings = Chance(random, 4) ? RandomMappings(random) : null,
            Literals = nodes.Count > 0 && Chance(random, 3) ? LiteralRow.Table(new LiteralRow(Pick(random, Chance(random, 3) ? RandomPaths : RandomData), 1)) : [],
            Paths = Chance(random, 3) ? RandomReads(random, nodes, references.Count) : null,
            BoundWithin = Chance(random, 4),
            KindsApart = Chance(random, 4),
            WrittenWhole = Chance(random, 4),
            InstancesByValue = Chance(random, 4),
            FolderUnit = Chance(random, 4),
            LayoutRoots = Chance(random, 6) ? [Pick(random, RandomLayoutRoots)] : null,
            Published = published,
            PublishesTaken = published is not null && Chance(random, 2),
            LoadRoots = Chance(random, 4) ? RandomLoadRoots(random) : null,
            DirectoryFiles = Chance(random, 2) ? RandomDirectoryFiles(random) : null,
            OwnNames = Chance(random, 4) ? RandomOwnNames(random) : null,
        }));
    }

    /// <summary>
    /// <paramref name="file"/> with what tests, compilers, projects and directories say of it made at random: macros, some that write a framework's test,
    /// and members written by one; types tests are built on, and types and members a test by theirs; now and then every reference bound by a
    /// compiler, with edges it says; items that name other files; and the scope its directory gives it, or the one it names for those beneath its own.
    /// </summary>
    private static CodeGraphFile Marked(Random random, CodeGraphFile file)
    {
        if (file.Extract is not { } extract)
        {
            return file;
        }

        var directory = CodeGraphIds.DirectoryOf(file.Path).Replace('/', '.');
        var naming = extract.Imports.Where(import => !import.Namespace).ToList();
        var bound = Chance(random, 4);

        if (Chance(random, 5))
        {
            naming.Insert(0, Import(CodeImportForms.Directory, Pick(random, RandomScopes)) with { Namespace = true });
        }

        return file with
        {
            Extract = Told(random, extract with
            {
                Nodes = [.. extract.Nodes.Select(node => node.Kind == CodeNodeKinds.Type ? node with { TestByType = Chance(random, 4), TestBase = Chance(random, 4) }
                    : node.Kind == CodeNodeKinds.Member && node.MinArity is not null ? node with { SubKind = Chance(random, 3) ? "macro" : null, Test = Chance(random, 5), TestByMacro = Chance(random, 4), TestByType = Chance(random, 5) }
                    : node)],
                Imports = naming,
                Bound = bound,
                Edges = bound && extract.Nodes.Count > 0 && Chance(random, 2)
                    ? [.. Enumerable.Range(0, random.Next(1, 4)).Select(at => new ExtractEdge(Pick(random, extract.Nodes).Id.Whole(), RandomId(random), Pick(random, ExtractEdge.Kinds), at + 1))]
                    : null,
                Items = Chance(random, 5) ? [new ExtractItem([Pick(random, ["x.t", "in/*", "../lib/*.t", "../top.t"])], 1) { Copies = Chance(random, 2), Embedded = Chance(random, 2) ? "App.{name}{ext}" : null }] : null,
                FolderScope = Chance(random, 3) ? directory : null,
            }),
        };
    }

    /// <summary><paramref name="extract"/> with each reference bound by its compiler where it is read with one, to one declaration made at random or to none, and by none where it is not.</summary>
    private static FileExtract Told(Random random, FileExtract extract)
        => extract with { References = [.. extract.References.Select(reference => !extract.Bound ? reference with { Targets = null } : reference.Targets is not null ? reference : reference with { Targets = Chance(random, 3) ? [] : [RandomId(random)] })] };

    /// <summary>The id of a type or of a member of one, which some file of a tree made at random may declare.</summary>
    private static string RandomId(Random random)
        => Pick(random, RandomScopes) is var scope && Chance(random, 2) ? $"t:{scope}.{Pick(random, RandomNames)}"
            : Chance(random, 2) ? $"t:{Pick(random, RandomNames)}"
            : $"t:{(Chance(random, 2) ? $"{scope}." : null)}{Pick(random, RandomNames)}.{Pick(random, RandomNames)}({random.Next(0, 2)})";

    /// <summary>
    /// What the code of a file made at random reads by a path it makes: a file, or those below a directory or the whole tree, by the file's own code or by one of <paramref name="nodes"/>; some
    /// beside it, some from a place not seen, and some bound to the type one of its <paramref name="references"/> references names.
    /// </summary>
    private static IReadOnlyList<ExtractPath> RandomReads(Random random, IReadOnlyList<ExtractNode> nodes, int references)
        => [.. Enumerable.Range(0, random.Next(1, 3)).Select(_ => new ExtractPath(Pick(random, ["lib", "app", ".", "lib/in", "x.t", "app/m.t"]), 1)
        {
            Node = nodes.Count > 0 && !Chance(random, 3) ? Pick(random, nodes).Id : null,
            Within = Chance(random, 3) ? "*" : "**",
            Beside = Chance(random, 4),
            Open = Chance(random, 5),
            Binds = references > 0 && Chance(random, 4) ? new ExtractBinding(random.Next(references)) : null,
        })];

    /// <summary>What a file made at random gives the names of a package's own, as its manifest: none, or one or both of two, each a file beside it, below it or above, or another package's name.</summary>
    private static IReadOnlyList<ExtractExport> RandomOwnNames(Random random)
        => [.. ((string[])["#x", "#in/*"]).Where(_ => Chance(random, 2)).Select(name => new ExtractExport(name, [.. Enumerable.Range(0, random.Next(1, 3)).Select(_ => Pick(random, ["./x.t", "./in/*.t", "./gone.t", "./m.t", "pkg:x.t", "@/m"])).Distinct()]))];

    /// <summary>What a file made at random says its directory is loaded as: to one lookup or two, one file or two, some beside it, some above it, some none of the tree's.</summary>
    private static IReadOnlyList<ExtractDirectoryFiles> RandomDirectoryFiles(Random random)
        => [.. CodeDirectoryLookups.All.Take(random.Next(1, 3)).Select(lookup => new ExtractDirectoryFiles(lookup, [.. Enumerable.Range(0, random.Next(1, 3)).Select(_ => Pick(random, ["x.t", "../lib/x.t", "../top.t", "in/w.t", "../app/m.t", "gone.t"])).Distinct()]))];

    /// <summary>The roots a file made at random gives as a runner's configuration: none, one or two, each written alone or joined to its own directory.</summary>
    private static IReadOnlyList<ExtractRoot> RandomLoadRoots(Random random)
        => [.. Enumerable.Range(0, random.Next(3)).Select(_ => new ExtractRoot(Pick(random, ["lib", ".", "in", ".."])) { Beside = Chance(random, 2) }).Distinct()];

    /// <summary>The roots of the layout a file made at random declares, each beside it: some a directory of the tree's paths, one the file's own, one out of the tree.</summary>
    private static readonly string[] RandomLayoutRoots = ["lib", "app", ".", "..", "../../out"];

    /// <summary>The names a tree made at random gives its data and its literals: some a member's name is, as a naming policy writes it.</summary>
    private static readonly string[] RandomData = ["run", "stop", "Run", "Make", "next_one", "timeout"];

    /// <summary>The kinds of data a tree made at random declares, a key the likeliest: each a kind a reference may reach only as <c>Takes</c> lets it.</summary>
    private static readonly string[] RandomDataKinds = [CodeSubKinds.Key, CodeSubKinds.Key, CodeSubKinds.Element, CodeSubKinds.Rule, CodeSubKinds.StyleVariable, CodeSubKinds.StyleMixin, CodeSubKinds.Keyframes];

    /// <summary>The modifiers a member made at random may have: one its type holds alone, a constant, one kept to its type.</summary>
    private static readonly string[] RandomModifiers = [CodeModifiers.Static, CodeModifiers.Constant, CodeModifiers.Private];

    /// <summary>
    /// Adds a type of a scope <paramref name="declared"/> holds, of a type <paramref name="nodes"/> holds - a nested one -
    /// or of none, with members: values of a type or of none, members that take one or no argument, some extending a type,
    /// some with a modifier.
    /// </summary>
    private static void AddType(Random random, List<ExtractNode> nodes, IReadOnlyList<ExtractScope> declared)
    {
        var holders = nodes.Where(node => node.Kind == CodeNodeKinds.Type).Select(node => node.Qualified).ToList();
        var scope = holders.Count > 0 && Chance(random, 4) ? Pick(random, holders)
            : Chance(random, 4) || declared.Count == 0 ? null
            : Pick(random, declared).Name;
        var name = Pick(random, RandomNames);
        var qualified = scope is null ? name : $"{scope}.{name}";

        if (nodes.Any(node => node.Id == $"t:{qualified}"))
        {
            return;
        }

        var type = new ExtractNode($"t:{qualified}", CodeNodeKinds.Type, name, qualified, 1, 1, qualified) { Scope = scope };
        nodes.Add(type);

        for (var members = random.Next(0, 5); members > 0; members--)
        {
            AddMember(random, nodes, type);
        }
    }

    /// <summary>Adds a namespace node for a scope <paramref name="declared"/> holds, placed in its parent where it names one.</summary>
    private static void AddNamespace(Random random, List<ExtractNode> nodes, IReadOnlyList<ExtractScope> declared)
    {
        var scope = Pick(random, declared);
        var dot = scope.Name.Whole().LastIndexOf('.');

        if (nodes.Any(node => node.Id == $"n:{scope.Name}"))
        {
            return;
        }

        var name = scope.Name.Whole();
        nodes.Add(new ExtractNode($"n:{name}", CodeNodeKinds.Namespace, name[(dot + 1)..], name, 1, 1, name) { Scope = dot < 0 ? null : QualifiedName.Of(name[..dot]) });
    }

    /// <summary>Adds a member of <paramref name="type"/>, a type <paramref name="nodes"/> holds, unless one of its id stands there.</summary>
    private static void AddMember(Random random, List<ExtractNode> nodes, ExtractNode type)
    {
        var member = Pick(random, RandomNames);
        var value = Chance(random, 2);
        var arity = random.Next(0, 2);
        var id = value ? $"{type.Id}.{member}" : $"{type.Id}.{member}({arity})";

        // Now and then a second declaration of one name and parameters in a file: a prototype and its body, each its own id.
        id = !value && Chance(random, 6) && nodes.Any(node => node.Id == id) ? $"{id}~2" : id;

        if (nodes.Any(node => node.Id == id))
        {
            return;
        }

        nodes.Add(new ExtractNode(id, CodeNodeKinds.Member, member, $"{type.Qualified}.{member}", 1, 1, member)
        {
            Scope = type.Qualified,
            Parent = type.Id,
            MinArity = value ? null : arity,
            MaxArity = value ? null : arity,
            ValueType = value && !Chance(random, 3) ? Dotted(random) : null,
            Extends = !value && Chance(random, 3) ? Dotted(random) : null,
            Modifiers = Chance(random, 3) ? [Pick(random, RandomModifiers)] : [],
            Prototype = !value && Chance(random, 8),
            Test = !value && Chance(random, 8),
            SeenIn = Chance(random, 8) ? QualifiedName.Of(Pick(random, RandomScopes)) : null,
            Exports = Chance(random, 8) ? [Pick(random, RandomNames)] : null,
        });
    }

    private static ExtractReference RandomBase(Random random, string type)
        => new(type, Pick(random, [CodeEdgeKinds.Inherits, CodeEdgeKinds.Implements, CodeEdgeKinds.MixesIn]), Pick(random, RandomNames), 1)
        {
            Qualifier = random.Next(4) switch
            {
                0 => new ExtractQualifier(CodeQualifierKinds.Type, Pick(random, RandomScopes)),
                1 => new ExtractQualifier(CodeQualifierKinds.Type, Dotted(random)),
                _ => null,
            },
        };

    /// <summary>A reference made at random from <paramref name="from"/>, now and then of a style sheet's kind or to <paramref name="own"/>, a node of its own file.</summary>
    private static ExtractReference RandomReference(Random random, string from, int line, string own)
        => new(from, Pick(random, [CodeEdgeKinds.Calls, CodeEdgeKinds.Calls, CodeEdgeKinds.References, CodeEdgeKinds.Uses]), Pick(random, [.. RandomNames, .. RandomData]), line)
        {
            Arity = random.Next(0, 2),
            Probe = Chance(random, 10),
            Qualifier = random.Next(17) switch
            {
                12 => new ExtractQualifier(CodeQualifierKinds.StyleVariable),
                13 => new ExtractQualifier(CodeQualifierKinds.StyleMixin),
                14 => new ExtractQualifier(CodeQualifierKinds.Keyframes),
                15 => new ExtractQualifier(CodeQualifierKinds.Own, own),
                16 => new ExtractQualifier(CodeQualifierKinds.Fixture),
                0 or 1 => null,
                2 => new ExtractQualifier(CodeQualifierKinds.Named, Dotted(random)),
                3 => new ExtractQualifier(CodeQualifierKinds.Type, Dotted(random)),
                4 => new ExtractQualifier(CodeQualifierKinds.Value, Dotted(random)),
                5 => new ExtractQualifier(CodeQualifierKinds.Value),
                6 => new ExtractQualifier(CodeQualifierKinds.This, null),
                7 => new ExtractQualifier(CodeQualifierKinds.Base, null),
                8 => new ExtractQualifier(CodeQualifierKinds.Scope, random.Next(2) == 0 ? null : QualifiedName.Of(Pick(random, RandomScopes))),
                9 => new ExtractQualifier(CodeQualifierKinds.Selector),
                10 => new ExtractQualifier(CodeQualifierKinds.Key, random.Next(2) == 0 ? null : QualifiedName.Of(Pick(random, ["t", "u"]))),
                _ => new ExtractQualifier(CodeQualifierKinds.Prefix, "p"),
            },
        };

    /// <summary>Up to three imports made at random, one of a file standing in for the one of a file before it now and then.</summary>
    private static List<ExtractImport> RandomImports(Random random)
    {
        var imports = new List<ExtractImport>();

        for (var made = random.Next(0, 4); made > 0; made--)
        {
            var import = RandomImport(random);

            // Now and then an import of a file named from the roots of a runner's configuration it merges in, another file.
            if (import is { Form: CodeImportForms.Relative, Layout: false, Export: false, Published: false, Binds: false, Either: false, Shares: false } && Chance(random, 3))
            {
                import = import with { RootFrom = Pick(random, ["x.t", "../lib/x.t", "../top.t", "in/w.t", "../app/m.t"]) };
            }

            // Now and then an import of what the file it names says its directory is loaded as.
            else if (import is { Form: CodeImportForms.Relative or CodeImportForms.Address, Layout: false } && Chance(random, 3))
            {
                import = import with { Through = Pick(random, [CodeDirectoryLookups.Code, CodeDirectoryLookups.Main]) };
            }

            imports.Add(import.Form is not (CodeImportForms.Scope or CodeImportForms.Directory) && imports.Count > 0 && imports[^1].Form is not (CodeImportForms.Scope or CodeImportForms.Directory) && Chance(random, 2) ? import with { Fallback = true } : import);
        }

        return imports;
    }

    private static ExtractImport RandomImport(Random random)
        => random.Next(6) switch
        {
            3 => Import(CodeImportForms.Directory, Pick(random, [.. RandomScopes, "lib.A", "app.B"])) with { Serves = Chance(random, 3) ? CodeQualifierKinds.Fixture : null },
            5 => Import(CodeImportForms.Rooted, Pick(random, ["x.t", "in/w.t", "m.t", "ui/v.t", "y.t"])) with
            {
                Prefix = Chance(random, 2) ? "p" : null,
                Reexports = Chance(random, 3),
            } is var rooted && rooted.Prefix is null && Chance(random, 4) ? rooted with { Published = true } : rooted,
            0 or 1 => Import(CodeImportForms.Scope, Pick(random, [.. RandomScopes, "lib.A", "app.B", "far.C"])) with
            {
                Prefix = Chance(random, 3) ? Pick(random, ["p", "A"]) : null,
                Global = Chance(random, 6),
                Show = Chance(random, 6) ? [Pick(random, RandomNames)] : null,
                Hide = Chance(random, 6) ? [Pick(random, RandomNames)] : null,
            },
            2 => Import(Pick(random, [CodeImportForms.Relative, CodeImportForms.Ending]), Pick(random, ["../lib/x.t", "x.t", "../top.t", "y.t", "../app/m.t", "in/w.t", "lib/y.t", "z.t"])) with
            {
                Prefix = Chance(random, 3) ? "p" : null,
            } is var file && Chance(random, 4) ? file with { Prefix = null, Export = true, Hide = Chance(random, 3) ? [Pick(random, RandomNames)] : null }
                : file.Prefix is null && Chance(random, 5) ? file with { Shares = true }
                : RandomFileImport(random, file),
            _ => (Chance(random, 3) ? Import(CodeImportForms.Own, Pick(random, ["#x", "#in/w", "#none"]))
                : Chance(random, 2)
                ? Import(CodeImportForms.Address, Pick(random, ["pkg:x.t", "pkg:in/w.t", "q:m.t", "q:ui/v.t"]))
                : Import(CodeImportForms.Mapped, Pick(random, ["x", "@/x", "@/in/w", "@/m", "pkg:x.t"]))) with { TypeScript = Chance(random, 2) },
        };

    /// <summary>
    /// <paramref name="file"/>, an import of a file that is no export, now and then made what a language that binds its names within
    /// the file writes: its names its importers' too, a place of its layout, one of two places a name may stand at, one whose prefix
    /// stands for the one name it shows, or one that takes the names a file publishes.
    /// </summary>
    private static ExtractImport RandomFileImport(Random random, ExtractImport file)
    {
        file = file with
        {
            Reexports = Chance(random, 3),
            Layout = file.Form == CodeImportForms.Relative && Chance(random, 3),
            Either = Chance(random, 6),
        };

        return file.Prefix is not null && Chance(random, 3) ? file with { Binds = true, Show = [Pick(random, RandomNames)] }
            : file.Prefix is null && Chance(random, 5) ? file with { Published = true }
            : file;
    }

    /// <summary>The path mappings a file made at random writes: one to three patterns - one with no star, one with text after it, the catch-all - each of one place or two, from its directory, one above it or one of the machine's.</summary>
    private static ExtractPathMappings RandomMappings(Random random)
        => new(
            Pick(random, [".", "..", "../lib", "/tree/app", "/elsewhere"]),
            [
                .. new[] { "x", "@/*", "@/*/w", "*" }.Where(_ => Chance(random, 2)).DefaultIfEmpty("@/*")
                    .Select(pattern => new ExtractPathMapping(pattern, [.. Enumerable.Range(0, random.Next(1, 3)).Select(_ => Pick(random, ["*", "lib/*", "../app/*", "in/w", "/tree/lib/*", "x.t"]))])),
            ],
            [new ExtractEnding([".t"], []), new ExtractEnding([string.Empty], [".t"])]);

    private static ExtractAddressRoot RandomRoot(Random random)
        => (Chance(random, 3)
            ? new ExtractAddressRoot(Pick(random, ["pkg:x.t", "q:m.t"]), Pick(random, ["../lib/x.t", "../app/m.t", "lib", "x.t"])) { Whole = true, AsCode = Chance(random, 2), Either = Chance(random, 2) }
            : new ExtractAddressRoot(Pick(random, ["pkg:", "q:"]), Pick(random, ["../lib", "../app", "lib", ".", "../../out"]))) is var root && Chance(random, 3) ? root with { Local = true, Either = false } : root;

    /// <summary>
    /// <paramref name="tree"/> with one small change of one file made at random: a value's type, what a member extends and
    /// its modifiers, a scope's parent or whether it is closed, an import, an address root, a base, a declaration come or gone, what holds
    /// one, the kind of data one is, lines moved, a language - or a file come, gone, given another path or made anew.
    /// </summary>
    internal static CodeGraphFile[] Changed(Random random, CodeGraphFile[] tree)
    {
        var file = Pick(random, tree);

        switch (random.Next(17))
        {
            // The file given another path, or another's.
            case 16:
                var moved = Pick(random, RandomPaths);
                return Replaced([.. tree.Where(other => other.Path != file.Path)], moved, file with { Path = moved });

            // What tests, compilers, projects and directories say of one alone.
            case 14 or 15 when file.Extract is not null:
                return Replaced(tree, file.Path, Marked(random, file));

            case 0:
                var made = RandomFile(random);
                return Replaced(tree, made.Path, made);

            case 1 when tree.Length > 2:
                return [.. tree.Where(other => other.Path != file.Path)];
        }

        if (file.Extract is not { } extract)
        {
            return Replaced(tree, file.Path, RandomFile(random, file.Path));
        }

        var nodes = extract.Nodes.ToList();
        var references = extract.References.ToList();
        var scopes = extract.Scopes.ToList();
        var imports = extract.Imports.ToList();
        var roots = extract.AddressRoots.ToList();
        var language = file.Language;

        void Each(Func<ExtractNode, bool> which, Func<ExtractNode, ExtractNode> change)
        {
            var at = nodes.FindIndex(node => which(node));

            if (at >= 0)
            {
                nodes[at] = change(nodes[at]);
            }
        }

        switch (random.Next(21))
        {
            case 0:
                Each(node => node.Kind == CodeNodeKinds.Member && node.MinArity is null && Chance(random, 2), node => node with { ValueType = Chance(random, 4) ? null : Dotted(random) });
                Each(node => Chance(random, 3), node => node with { SeenIn = node.SeenIn is null ? QualifiedName.Of(Pick(random, RandomScopes)) : null });
                Each(node => Chance(random, 4), node => node with { Exports = node.Exports is null ? [Pick(random, RandomNames)] : null });
                break;

            case 13:
                Each(node => node.Kind == CodeNodeKinds.Member && node.MinArity is not null && Chance(random, 2), node => node with { MinArity = 1 - node.MinArity, MaxArity = 1 - node.MinArity });
                break;

            case 14 when imports.Count > 0:
                var changing = random.Next(imports.Count);
                imports[changing] = random.Next(9) switch
                {
                    4 => imports[changing] with { Reexports = !imports[changing].Reexports },
                    5 when imports[changing].Form == CodeImportForms.Relative && !imports[changing].Export => imports[changing] with { Layout = !imports[changing].Layout },
                    6 when imports[changing].Form is not (CodeImportForms.Scope or CodeImportForms.Directory) && !imports[changing].Export => imports[changing] with { Either = !imports[changing].Either },
                    7 when imports[changing] is { Form: not (CodeImportForms.Scope or CodeImportForms.Directory), Prefix: null, Show: null, Hide: null, Export: false, Binds: false } => imports[changing] with { Published = !imports[changing].Published },
                    8 when imports[changing] is { Form: CodeImportForms.Directory, Global: false } => imports[changing] with { Serves = imports[changing].Serves is null ? CodeQualifierKinds.Fixture : null },
                    0 when imports[changing] is { Binds: false, Published: false } => imports[changing] with { Prefix = imports[changing].Prefix is null ? Pick(random, ["p", "A"]) : null },
                    1 when imports[changing] is { Binds: false, Published: false } => imports[changing] with { Show = imports[changing].Show is null ? [Pick(random, RandomNames)] : null },
                    2 when imports[changing] is { Binds: false, Published: false } => imports[changing] with { Hide = imports[changing].Hide is null ? [Pick(random, RandomNames)] : null },
                    3 when imports[changing] is { Form: not (CodeImportForms.Scope or CodeImportForms.Directory), Prefix: null } => imports[changing] with { Export = !imports[changing].Export, Shares = false },
                    // An import made for the language's every file serves no qualifier's references: one that serves loses it.
                    _ => imports[changing] with { Global = !imports[changing].Global, Serves = null },
                };
                break;

            case 15:
                // A type named otherwise, its id kept: its qualified name and its run's end move, and what its members are in stays.
                Each(node => node.Kind == CodeNodeKinds.Type && Chance(random, 2), node => node with { Qualified = Pick(random, [.. RandomHeads, "lib.in"]) + "." + node.Name });
                break;

            case 16 when nodes.FirstOrDefault(node => node.Kind == CodeNodeKinds.Type) is { } renamed:
                // A type whose id is another's: one type of two parts, or two of one - what is in it, and its references, with it.
                var id = $"t:{Pick(random, RandomScopes)}.{renamed.Name}";

                if (nodes.All(node => node.Id != id))
                {
                    nodes = [.. nodes.Select(node => node.Id == renamed.Id ? node with { Id = id } : node.Parent == renamed.Id ? node with { Parent = id } : node)];
                    references = [.. references.Select(reference => reference.From == renamed.Id ? reference with { From = id } : reference)];
                }

                break;

            case 18 when nodes.Count > 1:
                // What holds a declaration: none, which sets it at its file's top where it is in no scope, or another it does not hold itself.
                var held = random.Next(nodes.Count);
                var beneath = Beneath(nodes, nodes[held].Id);
                var others = nodes.Where(node => !beneath.Contains(node.Id)).ToList();
                nodes[held] = nodes[held] with { Parent = nodes[held].Parent is null && others.Count > 0 ? Pick(random, others).Id : null };
                break;

            case 17:
                if (nodes.FirstOrDefault(node => node.Kind == CodeNodeKinds.Namespace) is { } space && Chance(random, 2))
                {
                    var within = Beneath(nodes, space.Id);
                    nodes.RemoveAll(node => within.Contains(node.Id));
                    references.RemoveAll(reference => within.Contains(reference.From));
                }
                else if (scopes.Count > 0)
                {
                    AddNamespace(random, nodes, scopes);
                }

                break;

            case 1:
                Each(node => node.Kind == CodeNodeKinds.Member && node.MinArity is not null && Chance(random, 2), node => node with { Extends = Chance(random, 3) ? null : Dotted(random) });
                Each(node => node.Kind == CodeNodeKinds.Member && Chance(random, 2), node => node with { Modifiers = node.Modifiers.Count > 0 ? [] : [Pick(random, RandomModifiers)] });
                break;

            case 2 when scopes.Count > 0:
                var parented = random.Next(scopes.Count);
                scopes[parented] = scopes[parented] with { Parent = Chance(random, 3) ? null : QualifiedName.Of(Pick(random, RandomScopes)) };
                break;

            case 3 when scopes.Count > 0:
                var toggled = random.Next(scopes.Count);
                scopes[toggled] = scopes[toggled] with { Open = !scopes[toggled].Open };
                break;

            case 4:
                if (imports.Count > 0 && Chance(random, 2))
                {
                    imports.RemoveAt(random.Next(imports.Count));
                }
                else
                {
                    imports.Insert(random.Next(imports.Count + 1), RandomImport(random));
                }

                break;

            case 5:
                roots = roots.Count > 0 && Chance(random, 3) ? [] : roots.Count > 0 && Chance(random, 2) ? [Chance(random, 2) ? roots[0] with { Whole = !roots[0].Whole } : roots[0] with { Local = !roots[0].Local }] : [RandomRoot(random)];
                break;

            case 6:
                var bases = references.FindIndex(reference => reference.Kind is CodeEdgeKinds.Inherits or CodeEdgeKinds.Implements or CodeEdgeKinds.MixesIn);
                var type = nodes.FirstOrDefault(node => node.Kind == CodeNodeKinds.Type);

                if (bases >= 0 && Chance(random, 3))
                {
                    references.RemoveAt(bases);
                }
                else if (bases >= 0)
                {
                    references[bases] = references[bases] with { Name = Pick(random, RandomNames) };
                }
                else if (type is not null)
                {
                    references.Add(RandomBase(random, type.Id.Whole()));
                }

                break;

            case 7:
                if (nodes.FirstOrDefault(node => node.Kind == CodeNodeKinds.Type && Chance(random, 2)) is { } holder)
                {
                    AddMember(random, nodes, holder);
                }
                else
                {
                    AddType(random, nodes, scopes);
                }

                break;

            case 8 when nodes.Count > 0:
                var gone = Beneath(nodes, Pick(random, nodes).Id);
                nodes.RemoveAll(node => gone.Contains(node.Id));
                references.RemoveAll(reference => nodes.All(node => node.Id != reference.From));
                break;

            case 9:
                nodes = [.. nodes.Select(node => node with { Start = node.Start + 1, End = node.End + 2 })];
                references = [.. references.Select(reference => reference with { Line = reference.Line + 3 })];
                break;

            case 10:
                language = language == "t" ? "u" : "t";
                break;

            case 11 when nodes.Count > 0:
                references.Add(RandomReference(random, Pick(random, nodes).Id.Whole(), references.Count + 1, Pick(random, nodes).Id.Whole()));
                break;

            case 19:
                // Data made another kind under its id - a mixin become a function, a key an element - which what may reach
                // it reads.
                Each(node => CodeSubKinds.IsData(node.SubKind) && Chance(random, 2), node => node with { SubKind = Pick(random, RandomDataKinds) });
                break;

            case 20:
                // What a file says of itself that another file's finding reads: whether its names are bound within it, whether it keeps its
                // names' kinds apart, whether it writes its type names whole, whether it binds a value's members as C# does, whether its
                // directory is a unit of its layout, the roots it
                // declares, the names it publishes and whether what its imports take is among them, the roots it gives as a runner's
                // configuration another merges in, its path mappings, what it says its directory is loaded as, and what it gives the
                // names of its package's own.
                extract = random.Next(12) switch
                {
                    11 => extract with { OwnNames = extract.OwnNames is null || Chance(random, 2) ? RandomOwnNames(random) : null },
                    10 => extract with { DirectoryFiles = extract.DirectoryFiles is null || Chance(random, 2) ? RandomDirectoryFiles(random) : null },
                    9 => extract with { PathMappings = extract.PathMappings is null || Chance(random, 2) ? RandomMappings(random) : null },
                    0 => extract with { BoundWithin = !extract.BoundWithin },
                    8 => extract with { InstancesByValue = !extract.InstancesByValue },
                    7 => extract with { LoadRoots = extract.LoadRoots is null ? RandomLoadRoots(random) : null },
                    1 => extract with { FolderUnit = !extract.FolderUnit },
                    2 => extract with { LayoutRoots = extract.LayoutRoots is null ? [Pick(random, RandomLayoutRoots)] : null },
                    3 => extract with { Published = extract.Published is null ? [Pick(random, RandomNames)] : null, PublishesTaken = false },
                    5 => extract with { KindsApart = !extract.KindsApart },
                    6 => extract with { WrittenWhole = !extract.WrittenWhole },
                    _ => extract.Published is null ? extract : extract with { PublishesTaken = !extract.PublishesTaken },
                };
                break;

            default:
                Each(node => node.Kind == CodeNodeKinds.Type && Chance(random, 2), node => node with { Scope = Chance(random, 3) ? null : QualifiedName.Of(Pick(random, RandomScopes)) });
                break;
        }

        // What the file reads by the code of a node it holds no more, or binds by a reference it makes no more, goes with that: an extract of any other no sync links.
        IReadOnlyList<ExtractPath>? paths = extract.Paths?.Where(path => (path.Node is not { } by || nodes.Any(node => node.Id == by)) && (path.Binds is not { } binds || binds.Reference < references.Count)).ToList() is { Count: > 0 } left ? left : null;

        return Replaced(tree, file.Path, file with
        {
            Language = language,
            Extract = Told(random, extract with { Nodes = nodes, References = references, Scopes = scopes, Imports = imports, AddressRoots = roots, Paths = paths }),
        });
    }

    /// <summary>
    /// The node <paramref name="id"/> names and all that stands inside it, at any depth: what goes where it does, and what it may
    /// not be put inside - an extract holds what each of its nodes is declared in, none inside itself (<see cref="FileExtract.Problem"/>),
    /// and a tree of any other is one no sync links.
    /// </summary>
    private static HashSet<QualifiedName> Beneath(IReadOnlyList<ExtractNode> nodes, QualifiedName id)
    {
        var holding = nodes.ToLookup(node => node.Parent, node => node.Id);
        return [.. Walk.Visit([id], at => at, at => holding[at])];
    }

    /// <summary><paramref name="world"/> with the file at <paramref name="path"/> made <paramref name="version"/>, or gone where it is null - and added where it was not there.</summary>
    private static CodeGraphFile[] Replaced(CodeGraphFile[] world, string path, CodeGraphFile? version)
        => [.. world.Where(file => file.Path != path), .. version is null ? [] : new[] { version }];

    /// <summary>A tree that reads every kind of thing a finding may read.</summary>
    private static CodeGraphFile[] World()
        =>
        [
            File("lib/base.t", [Type("lib.Base"), Member("lib.Base.Run", 0), Member("lib.Base.Stop", 0)], scopes: [Open("lib")]),
            File("lib/shape.t", [Type("lib.Shape"), Member("lib.Shape.Area", 0), Value("lib.Shape.Next", "Shape")], [Ref("lib.Shape", CodeEdgeKinds.Inherits, "Base")], [Open("lib")]),
            File("lib/ext.t", [Type("lib.Ext"), Member("lib.Ext.Scale", 1) with { Extends = "Shape" }], scopes: [Open("lib")]),
            File(
                "app/main.t",
                [Type("app.Main"), Member("app.Main.Go", 0), Value("app.Main.shape", "Shape")],
                [
                    Call("app.Main.Go", "Run", 0, Named("shape")),
                    Call("app.Main.Go", "Scale", 1, Named("shape")) with { Line = 2 },
                    Call("app.Main.Go", "Area", 0, new ExtractQualifier(CodeQualifierKinds.Value, "shape.Next")) with { Line = 3 },
                    Call("app.Main.Go", "Helper", 0) with { Line = 4 },
                    Ref("app.Main", CodeEdgeKinds.References, "Shape") with { Line = 5 },
                    Call("app.Main.Go", "Secret", 0) with { Line = 6 },
                    Call("app.Main.Go", "Tool", 0, new ExtractQualifier(CodeQualifierKinds.Prefix, "g")) with { Line = 7 },
                ],
                [Open("app")],
                [Import(CodeImportForms.Scope, "lib")]),
            File("app/helper.t", [Member("app.Helper", 0)], scopes: [new ExtractScope("app", Open: true) { Parent = "lib" }]),
            File("app/rel.t", [Member("Rel", 0)], [Call("Rel", "Base", 0)], imports: [Import(CodeImportForms.Relative, "../lib/base.t"), Import(CodeImportForms.Relative, "tools.t") with { Prefix = "g" }]),
            File("app/tools.t", [Member("Tool", 0)]),
            File("cfg/roots.t", []) with { Extract = new FileExtract([]) { AddressRoots = [new("pkg:", "lib")] } },
            File("app/addr.t", [Member("Addr", 0)], [Call("Addr", "Shape", 0)], imports: [Import(CodeImportForms.Address, "pkg:shape.t")]),
            File("cfg/entry.t", []) with { Extract = new FileExtract([]) { AddressRoots = [new("entry", "../app/tools.t") { Whole = true }] } },
            File("app/entry.t", [Member("Entry", 0)], [Call("Entry", "default", 0, Prefix("e"))], imports: [Import(CodeImportForms.Address, "entry") with { Prefix = "e" }]),
            File("glob.t", [], imports: [Import(CodeImportForms.Scope, "lib") with { Global = true }]),
            File("closed.t", [Member("Go2", 0), Member("hidden.Secret", 0) with { Scope = "hidden" }], [Call("Go2", "Secret", 0)], [new ExtractScope("hidden", Open: false)]),
            File("notes.t", []) with { Extract = null },
        ];

    /// <summary>For each file of <see cref="World"/>, the other versions of it a change may make.</summary>
    private static IEnumerable<(string Path, CodeGraphFile[] Versions)> Versions()
    {
        yield return ("lib/base.t",
        [
            File("lib/base.t", [Type("lib.Base"), Member("lib.Base.Run", 0) with { Start = 4, End = 9 }, Member("lib.Base.Stop", 0)], scopes: [Open("lib")]),
            File("lib/base.t", [Type("lib.Base"), Member("lib.Base.Walk", 0), Member("lib.Base.Stop", 0)], scopes: [Open("lib")]),
            File("lib/base.t", [Type("lib.Base"), Member("lib.Base.Run", 0), Member("lib.Base.Run", 1) with { Id = "t:lib.Base.Run(1)" }], scopes: [Open("lib")]),
            File("lib/base.t", [Type("lib.Base"), Member("lib.Base.Run", 0)], scopes: [new ExtractScope("lib", Open: false)]),
        ]);
        yield return ("lib/shape.t",
        [
            File("lib/shape.t", [Type("lib.Shape"), Member("lib.Shape.Area", 0), Value("lib.Shape.Next", "Shape")], [Ref("lib.Shape", CodeEdgeKinds.Inherits, "Ext")], [Open("lib")]),
            File("lib/shape.t", [Type("lib.Shape"), Member("lib.Shape.Area", 0), Value("lib.Shape.Next", "Base")], scopes: [Open("lib")]),
            File("lib/shape.t", [Type("lib.Shape"), Member("lib.Shape.Run", 0), Value("lib.Shape.Next", null)], [Ref("lib.Shape", CodeEdgeKinds.Inherits, "Base")], [Open("lib")]),
        ]);
        yield return ("lib/ext.t",
        [
            File("lib/ext.t", [Type("lib.Ext"), Member("lib.Ext.Scale", 1) with { Extends = "Base" }], scopes: [Open("lib")]),
            File("lib/ext.t", [Type("lib.Ext"), Member("lib.Ext.Scale", 1)], scopes: [Open("lib")]),
            File("lib/ext.t", [Type("far.Ext"), Member("far.Ext.Scale", 1) with { Extends = "Shape" }], scopes: [Open("far")]),
        ]);
        yield return ("app/main.t",
        [
            File("app/main.t", [Type("app.Main"), Member("app.Main.Go", 0), Value("app.Main.shape", "Base")], [Call("app.Main.Go", "Run", 0, Named("shape"))], [Open("app")], [Import(CodeImportForms.Scope, "lib")]),
            File("app/main.t", [Type("app.Main"), Member("app.Main.Go", 0)], [Call("app.Main.Go", "Rel", 0)], [Open("app")]),
        ]);
        yield return ("app/helper.t",
        [
            File("app/helper.t", [Member("app.Helper", 0)], scopes: [Open("app")]),
            File("app/helper.t", [Member("app.Helper", 0), Member("app.Run", 0)], scopes: [new ExtractScope("app", Open: true) { Parent = "lib" }]),
        ]);
        yield return ("app/rel.t",
        [
            File("app/rel.t", [Member("Rel", 0)], [Call("Rel", "Base", 0)], imports: [Import(CodeImportForms.Relative, "../lib/shape.t")]),
            File("app/rel.t", [Member("Rel", 0)], [Call("Rel", "Base", 0)], imports: [Import(CodeImportForms.Ending, "base.t")]),
        ]);
        yield return ("app/tools.t",
        [
            File("app/tools.t", [Member("Tool", 0), Member("Tool2", 0)]),
            File("app/tools.t", [Member("Tool", 0) with { Exports = ["default"] }]),
        ]);
        yield return ("cfg/entry.t",
        [
            File("cfg/entry.t", []) with { Extract = new FileExtract([]) { AddressRoots = [new("entry", "../app") { Whole = true }] } },
            File("cfg/entry.t", []) with { Extract = new FileExtract([]) { AddressRoots = [new("entry", "../lib/base.t") { Whole = true }, new("entry", "../app/tools.t") { Whole = true }] } },
        ]);
        yield return ("cfg/roots.t",
        [
            File("cfg/roots.t", []) with { Extract = new FileExtract([]) { AddressRoots = [new("pkg:", "app")] } },
            File("cfg/roots.t", []) with { Extract = new FileExtract([]) { AddressRoots = [new("lib:", "lib")] } },
        ]);
        yield return ("app/addr.t", [File("app/addr.t", [Member("Addr", 0)], [Call("Addr", "Shape", 0)], imports: [Import(CodeImportForms.Address, "pkg:base.t")])]);
        yield return ("glob.t",
        [
            File("glob.t", [], imports: [Import(CodeImportForms.Scope, "app") with { Global = true }]),
            File("glob.t", []) with { Language = "u" },
        ]);
        yield return ("closed.t",
        [
            File("closed.t", [Member("Go2", 0), Member("hidden.Secret", 0) with { Scope = "hidden" }], [Call("Go2", "Secret", 0)], [new ExtractScope("hidden", Open: true)]),
        ]);
        yield return ("notes.t", [File("notes.t", [Member("Helper", 0)])]);
        yield return ("app/new.t", [File("app/new.t", [Member("app.Helper", 0), Type("lib.Shape")], scopes: [Open("app"), Open("lib")])]);
    }

    /// <summary>
    /// A key of a document its reader binds to a type - the type argument of a deserialize call given what the code reads -
    /// gains a <c>uses</c> edge from the member of that type its path comes to: its first place a value of the type named
    /// as the default camelCase writes it, each next one of the type the one before is declared with, an item's place the
    /// member before it, which holds what the item holds; a member of any other type of that name gains none. A reader of
    /// the same document that binds none of it is a <c>uses</c> of <c>doubted</c> to each of its keys, and no link.
    /// </summary>
    [Fact]
    public void AKeyOfADocumentItsReaderBindsToAType_IsUsedByTheMemberItsPathComesTo_AndByNoOtherTypesMember()
    {
        string[] paths = ["targets", "targets.x64", "targets.x64.callingConvention", "name", "steps", "steps[0].title", "unread"];

        // Each key inside the one its path is below, as a document's reader writes it.
        ExtractNode Key(string path) => new($"json:app.json#{path}", CodeNodeKinds.Member, CodeKeyPaths.LastName(path), path, 1, 1, path) { SubKind = CodeSubKinds.Key, Parent = HolderOf(path, paths, "json:app.json#") };
        var loader = new CodeGraphFile("loader.t", "t", Extract([Type("app.Loader"), Member("app.Loader.Load", 0), Member("app.Loader.Dump", 0)]) with
        {
            References = [new ExtractReference("t:app.Loader.Load", CodeEdgeKinds.References, "Options", 2)],
            Literals = [new ExtractLiteral("app.json", [new ExtractLiteralPlace(2) { Node = "t:app.Loader.Load", Binds = new ExtractBinding(0) }, new ExtractLiteralPlace(5) { Node = "t:app.Loader.Dump" }])],
            Scopes = [Open("app")],
        });
        var options = new CodeGraphFile("options.t", "t", Extract(
        [
            Type("app.Options"),
            Value("app.Options.Targets", "Targets"),
            Value("app.Options.Name", "string"),
            Value("app.Options.Steps", "List`1"),
            Type("app.Targets"),
            Value("app.Targets.X64", "Arch"),
            Type("app.Arch"),
            Value("app.Arch.CallingConvention", "string"),
            Type("app.Other"),
            Value("app.Other.Name", "string"),
            Value("app.Other.Unread", "string"),
        ]) with { Scopes = [Open("app")] });

        var linked = Linked([new CodeGraphFile("app.json", "json", Extract([.. paths.Select(Key)])), loader, options]);
        var uses = linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Uses && edge.To.StartsWith("json:", StringComparison.Ordinal)).ToList();

        Assert.Equal(
            [
                "t:app.Arch.CallingConvention json:app.json#targets.x64.callingConvention unique",
                "t:app.Options.Name json:app.json#name unique",
                "t:app.Options.Steps json:app.json#steps unique",
                "t:app.Options.Steps json:app.json#steps[0].title unique",
                "t:app.Options.Targets json:app.json#targets unique",
                "t:app.Targets.X64 json:app.json#targets.x64 unique",
            ],
            uses.Where(edge => edge.From != "t:app.Loader.Dump").Select(edge => $"{edge.From} {edge.To} {edge.Confidence}").Order(StringComparer.Ordinal));
        Assert.Equal(
            [.. paths.Select(path => $"json:app.json#{path} 5 doubted").Order(StringComparer.Ordinal)],
            uses.Where(edge => edge.From == "t:app.Loader.Dump").Select(edge => $"{edge.To} {edge.Line} {edge.Confidence}").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The naming policies the link is given say which member a bound document's key is: under the default,
    /// <c>callingConvention</c> is <c>CallingConvention</c> and <c>calling_convention</c> none; under <c>snake_case</c>
    /// alone the other way round; under <c>kebab-case</c> neither.
    /// </summary>
    [Fact]
    public void TheNamingPoliciesSayWhichMemberABoundKeyIs()
    {
        var camel = new ExtractNode("json:a.json#callingConvention", CodeNodeKinds.Member, "callingConvention", "callingConvention", 1, 1, "callingConvention") { SubKind = "key" };
        var snake = new ExtractNode("json:a.json#calling_convention", CodeNodeKinds.Member, "calling_convention", "calling_convention", 2, 2, "calling_convention") { SubKind = "key" };
        var reader = new CodeGraphFile("reader.t", "t", Extract([Member("app.Read", 0), Type("app.Options"), Value("app.Options.CallingConvention", "string")]) with
        {
            References = [new ExtractReference("t:app.Read", CodeEdgeKinds.References, "Options", 1)],
            Literals = [new ExtractLiteral("a.json", [new ExtractLiteralPlace(1) { Node = "t:app.Read", Binds = new ExtractBinding(0) }])],
            Scopes = [Open("app")],
        });

        foreach (var (naming, camelJoined, snakeJoined) in new[] { ((string?)null, true, false), ("snake_case", false, true), ("kebab-case", false, false) })
        {
            var linked = Linked([new CodeGraphFile("a.json", "json", new FileExtract([camel, snake])), reader], naming is null ? null : [naming]);

            Assert.Equal(camelJoined, linked.Edges.Any(edge => edge.To == camel.Id && edge.From == "t:app.Options.CallingConvention"));
            Assert.Equal(snakeJoined, linked.Edges.Any(edge => edge.To == snake.Id && edge.From == "t:app.Options.CallingConvention"));
        }
    }

    /// <summary>
    /// A document bound below a section - a configuration's <c>GetSection("Payments")</c> - is bound there alone: a key below
    /// it is the member its path past the section comes to, and the section's own key and every key beside it are no
    /// member's; and a key of an assembly's metadata is joined, <c>candidates</c>, to each string of its name in a file below
    /// the folder of the project that declares it, and to none elsewhere.
    /// </summary>
    [Fact]
    public void ADocumentBoundBelowASection_IsBoundThereAlone_AndAMetadataKeyIsJoinedToItsProjectsStrings()
    {
        string[] paths = ["Payments", "Payments.TimeoutSeconds", "TimeoutSeconds"];
        ExtractNode Key(string path) => new($"json:appsettings.json#{path}", CodeNodeKinds.Member, CodeKeyPaths.LastName(path), path, 1, 1, path) { SubKind = CodeSubKinds.Key, Parent = HolderOf(path, paths, "json:appsettings.json#") };

        var settings = new CodeGraphFile("appsettings.json", "json", Extract([Key("Payments"), Key("Payments.TimeoutSeconds"), Key("TimeoutSeconds")]));
        var reader = new CodeGraphFile("reader.t", "t", Extract([Member("app.Read", 0), Type("app.Payments"), Value("app.Payments.TimeoutSeconds", "int")]) with
        {
            References = [new ExtractReference("t:app.Read", CodeEdgeKinds.References, "Payments", 1)],
            Literals = [new ExtractLiteral("appsettings.json", [new ExtractLiteralPlace(1) { Node = "t:app.Read", Binds = new ExtractBinding(0) { Under = "Payments" } }])],
            Scopes = [Open("app")],
        });
        var project = MetadataProject("CliPath");
        var runner = new CodeGraphFile("tool/runner.t", "t", Extract([Member("Locate", 0)]) with { Literals = LiteralRow.Table(new LiteralRow("CliPath", 1, "t:Locate")) });
        var elsewhere = new CodeGraphFile("other/runner.t", "t", Extract([Member("Elsewhere", 0)]) with { Literals = LiteralRow.Table(new LiteralRow("CliPath", 1, "t:Elsewhere")) });

        var linked = Linked([settings, reader, project, runner, elsewhere]);

        Assert.Equal(
            [
                "t:Locate msbuild:tool/tool.proj#CliPath candidates",
                "t:app.Payments.TimeoutSeconds json:appsettings.json#Payments.TimeoutSeconds unique",
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Uses).Select(edge => $"{edge.From} {edge.To} {edge.Confidence}").Order(StringComparer.Ordinal));
    }
    /// <summary>
    /// Two declarations of one qualified name that say they are parts - a XAML view and the C# type its <c>x:Class</c>
    /// names - are joined by a <c>partOf</c> edge, exact, from the later id to the first; a declaration that says it is
    /// a part alone, or one of another name, is not.
    /// </summary>
    [Fact]
    public void TwoPartsOfOneDeclarationAreJoinedByPartOf_Exact()
    {
        var view = new ExtractNode("xml:Shop.Cart", CodeNodeKinds.Type, "Cart", "Shop.Cart", 1, 6, "Shop.Cart") { SubKind = "view", Part = true };
        var code = new ExtractNode("c:Shop.Cart", CodeNodeKinds.Type, "Cart", "Shop.Cart", 1, 9, "Shop.Cart") { Part = true };
        var other = new ExtractNode("c:Shop.Cart2", CodeNodeKinds.Type, "Cart2", "Shop.Cart2", 1, 2, "Shop.Cart2") { Part = true };
        var whole = new ExtractNode("c:Shop.Order", CodeNodeKinds.Type, "Order", "Shop.Order", 1, 3, "Shop.Order");

        var linked = Linked(
        [
            new CodeGraphFile("Views/Cart.xaml", "xml", new FileExtract([view])),
            new CodeGraphFile("Cart.xaml.cs", "c", new FileExtract([code, other, whole])),
        ]);

        EdgeAssert.Held(new CodeEdge("xml:Shop.Cart", "c:Shop.Cart", CodeEdgeKinds.PartOf, 1, CodeConfidences.Exact), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge.Kind == CodeEdgeKinds.PartOf && edge.To != "c:Shop.Cart");
    }

    /// <summary>
    /// A <c>$(Name)</c> an MSBuild project writes, a use of a key of the xml extractor's (the <c>key</c> qualifier), reaches
    /// the key of that name a <c>.props</c> file's <c>PropertyGroup</c> declares - held inside the file's section, as a
    /// real extract holds it - and neither the C# property nor the JSON key of that name, which an unqualified use reached.
    /// </summary>
    [Fact]
    public void APropertyAMSBuildProjectUses_ReachesTheXmlKeyOfItsName_AndNoMemberOrOtherKey()
    {
        var project = new CodeGraphFile("app.csproj", "msbuild", new FileExtract([new ExtractNode("msbuild:app.csproj", CodeNodeKinds.Project, "app.csproj", "app.csproj", 1, 3, "app.csproj")])
        {
            References = [new ExtractReference("msbuild:app.csproj", CodeEdgeKinds.Uses, "OutputPath", 2) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Key, "xml") }],
            Imports = [new ExtractImport(CodeImportForms.Relative, "Directory.Build.props", 1)],
        });
        var props = new CodeGraphFile("Directory.Build.props", "xml", new FileExtract(
        [
            new ExtractNode("xml:Directory.Build.props#Project", CodeNodeKinds.Section, "Project", "Directory.Build.props#Project", 1, 3, "Project"),
            new ExtractNode("xml:Directory.Build.props#OutputPath", CodeNodeKinds.Member, "OutputPath", "OutputPath", 2, 2, "OutputPath") { SubKind = CodeSubKinds.Key, Parent = "xml:Directory.Build.props#Project" },
        ]));
        var code = new CodeGraphFile("Build.cs", "c", new FileExtract([Type("App"), Value("App.OutputPath", "string") with { Parent = "t:App" }]));
        var json = new CodeGraphFile("app.json", "json", new FileExtract([new ExtractNode("json:app.json#OutputPath", CodeNodeKinds.Member, "OutputPath", "OutputPath", 1, 1, "OutputPath") { SubKind = CodeSubKinds.Key }]));

        var linked = Linked([project, props, code, json]);

        Assert.Equal(
            [new CodeEdge("msbuild:app.csproj", "xml:Directory.Build.props#OutputPath", CodeEdgeKinds.Uses, 2, CodeConfidences.Exact)],
            linked.Edges.Where(edge => edge.From == "msbuild:app.csproj" && edge.Kind == CodeEdgeKinds.Uses));
    }

    /// <summary>
    /// A <c>$(ratelimit)</c> an MSBuild project writes reaches the property a <c>.props</c> declares as <c>&lt;RateLimit&gt;</c>, as
    /// MSBuild reads a property's name in any case - and a link made again from one whose <c>.props</c> declared no such
    /// property finds it once the file declares it, though the project is unchanged: the use read the folded name, which the
    /// key come alters. A key of a <c>.config</c>, which the XML reading compares as written, is reached in its own spelling
    /// alone. Red where the link finds a key by its name as written alone - the use reached nothing - or where a key come under
    /// another spelling finds no use that read it again.
    /// </summary>
    [Fact]
    public void APropertyUseInAnotherCase_ReachesThePropsKey_AndIsFoundAgainWhenTheKeyComes()
    {
        var project = new CodeGraphFile("app.csproj", "msbuild", new FileExtract([new ExtractNode("msbuild:app.csproj", CodeNodeKinds.Project, "app.csproj", "app.csproj", 1, 3, "app.csproj")])
        {
            References =
            [
                new ExtractReference("msbuild:app.csproj", CodeEdgeKinds.Uses, "ratelimit", 2) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Key, "xml") },
                new ExtractReference("msbuild:app.csproj", CodeEdgeKinds.Uses, "timeout", 3) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Key, "xml") },
            ],
        });

        CodeGraphFile Props(string name) => new("Directory.Build.props", "xml", new FileExtract(
        [
            new ExtractNode("xml:Directory.Build.props#Project", CodeNodeKinds.Section, "Project", "Directory.Build.props#Project", 1, 3, "Project"),
            new ExtractNode($"xml:Directory.Build.props#{name}", CodeNodeKinds.Member, name, name, 2, 2, name) { SubKind = CodeSubKinds.Key, Parent = "xml:Directory.Build.props#Project" },
        ]));

        var config = new CodeGraphFile("app.config", "xml", new FileExtract([new ExtractNode("xml:app.config#Timeout", CodeNodeKinds.Member, "Timeout", "Timeout", 1, 1, "Timeout") { SubKind = CodeSubKinds.Key }]));

        Assert.Equal(
            [new CodeEdge("msbuild:app.csproj", "xml:Directory.Build.props#RateLimit", CodeEdgeKinds.Uses, 2, CodeConfidences.Exact)],
            Linked([project, Props("RateLimit"), config]).Edges.Where(edge => edge.From == "msbuild:app.csproj" && edge.Kind == CodeEdgeKinds.Uses));

        // The project is the same object both times: only what read the folded name is found again.
        var again = Again([project, Props("Other"), config], [project, Props("RATELIMIT"), config]);

        Assert.Equal(
            [new CodeEdge("msbuild:app.csproj", "xml:Directory.Build.props#RATELIMIT", CodeEdgeKinds.Uses, 2, CodeConfidences.Exact)],
            again.Edges.Where(edge => edge.From == "msbuild:app.csproj" && edge.Kind == CodeEdgeKinds.Uses));
    }

    /// <summary>
    /// A node of data - a configuration key, an element, a style rule - is reached by no reference that names it by its
    /// name alone: a call of <c>build()</c> and a use of <c>body</c> written as code names code find the function and the
    /// field of those names, unique, and none of the key, the element or the rule of each name beside them; a use through
    /// an import's prefix - <c>cfg.timeout</c> of a JSON file imported as <c>cfg</c> - reaches the key it names, and a
    /// name an import makes visible by a name the file it imports exports the node by - a CSS module's <c>btn</c>, as
    /// <c>import { btn }</c> binds it - the rule.
    /// </summary>
    [Fact]
    public void DataIsReachedByNoNameAlone_ButAUseThroughAnImportsPrefixReachesTheKey()
    {
        static ExtractNode Data(string id, string name, string subKind) => new(id, CodeNodeKinds.Member, name, name, 1, 1, name) { SubKind = subKind };

        var linked = Linked(
        [
            File("main.t", [Member("Go", 0)],
            [
                Call("Go", "build", 0),
                Ref("Go", CodeEdgeKinds.Uses, "body") with { Line = 2 },
                Ref("Go", CodeEdgeKinds.Uses, "timeout") with { Line = 3, Qualifier = Prefix("cfg") },
                Ref("Go", CodeEdgeKinds.Uses, "btn") with { Line = 4 },
            ], imports: [Import(CodeImportForms.Relative, "config.json") with { Prefix = "cfg" }, Import(CodeImportForms.Relative, "x.module.css"), Import(CodeImportForms.Relative, "lib.t")]),
            File("lib.t", [Member("build", 0), Value("body", null)]),
            new CodeGraphFile("compose.yml", "yaml", Extract([Data("yaml:compose.yml#services.web.build", "build", CodeSubKinds.Key)])),
            new CodeGraphFile("site.css", "css", Extract([Data("css:site.css#body", "body", CodeSubKinds.Rule)])),
            new CodeGraphFile("page.xml", "xml", Extract([Data("xml:page.xml#page/body", "body", CodeSubKinds.Element)])),
            new CodeGraphFile("config.json", "json", Extract([Data("json:config.json#timeout", "timeout", CodeSubKinds.Key)])),
            new CodeGraphFile("x.module.css", "css", Extract([Data("css:x.module.css#.btn", ".btn", CodeSubKinds.Rule) with { Exports = ["btn"] }, Data("css:x.module.css#body", "body", CodeSubKinds.Rule)])),
        ]);

        Assert.Equal(
            [
                new CodeEdge("t:Go", "t:build", CodeEdgeKinds.Calls, 1, CodeConfidences.Unique),
                new CodeEdge("t:Go", "t:body", CodeEdgeKinds.Uses, 2, CodeConfidences.Unique),
                new CodeEdge("t:Go", "json:config.json#timeout", CodeEdgeKinds.Uses, 3, CodeConfidences.Exact),
                new CodeEdge("t:Go", "css:x.module.css#.btn", CodeEdgeKinds.Uses, 4, CodeConfidences.Unique),
            ],
            linked.Edges.Where(edge => edge.From == "t:Go").OrderBy(edge => edge.Line));
    }

    /// <summary>
    /// No node a style sheet declares - a variable, a mixin, a function, keyframes, a font face, a rule - is reached by a
    /// name code writes: a PHP <c>$radius</c> and a C# <c>Button()</c> find the code's own of those names, unique, and a
    /// name the code declares nowhere - <c>spin</c>, <c>darken()</c>, <c>Brand</c>, <c>--gap</c>, <c>.btn</c> - finds
    /// nothing, the sheet's nodes of each name beside them.
    /// </summary>
    [Fact]
    public void AStyleSheetsNodes_AreReachedByNoNameCodeWrites()
    {
        static ExtractNode Styled(string name, string subKind) => new($"css:site.scss#{name}", CodeNodeKinds.Member, name, name, 1, 1, name) { SubKind = subKind };

        var linked = Linked(
        [
            File("app.t", [Member("Go", 0), Member("Button", 0), Value("$radius", null)],
            [
                Call("Go", "Button", 0),
                Ref("Go", CodeEdgeKinds.Uses, "$radius") with { Line = 2 },
                Ref("Go", CodeEdgeKinds.Uses, "spin") with { Line = 3 },
                Call("Go", "darken", 2) with { Line = 4 },
                Ref("Go", CodeEdgeKinds.Uses, "Brand") with { Line = 5 },
                Ref("Go", CodeEdgeKinds.Uses, "--gap") with { Line = 6 },
                Ref("Go", CodeEdgeKinds.Uses, ".btn") with { Line = 7 },
            ]),
            new CodeGraphFile("site.scss", "css", Extract(
            [
                Styled("$radius", CodeSubKinds.StyleVariable),
                Styled("--gap", CodeSubKinds.StyleVariable),
                Styled("Button", CodeSubKinds.StyleMixin),
                Styled("darken", CodeSubKinds.StyleFunction) with { MinArity = 2, MaxArity = 2 },
                Styled("spin", CodeSubKinds.Keyframes),
                Styled("Brand", CodeSubKinds.FontFace),
                Styled(".btn", CodeSubKinds.Rule),
            ])),
        ]);

        Assert.Equal(
            [
                new CodeEdge("t:Go", "t:Button", CodeEdgeKinds.Calls, 1, CodeConfidences.Unique),
                new CodeEdge("t:Go", "t:$radius", CodeEdgeKinds.Uses, 2, CodeConfidences.Unique),
            ],
            linked.Edges.Where(edge => edge.From == "t:Go").OrderBy(edge => edge.Line));
    }

    /// <summary>
    /// What a compiler bound a reference to is linked exactly, and what it only may be of (<see cref="ExtractReference.Perhaps"/>)
    /// is a doubt at the site. Red where a target that only may be the one is linked as the rest are.
    /// </summary>
    [Fact]
    public void ABoundReferencesTargets_AreLinked_AndThoseItOnlyMayBeOf_AreDoubts()
    {
        var linked = Linked(
        [
            new CodeGraphFile("app.t", "t", Extract([Member("Go", 0), Member("Sure", 0), Member("Maybe", 0)]) with
            {
                Bound = true,
                References = [Ref("Go", CodeEdgeKinds.Uses, "Rows") with { Targets = ["t:Sure", "t:Maybe"], Perhaps = ["t:Maybe"] }],
            }),
        ]);

        Assert.Equal(
            [("t:Maybe", CodeConfidences.Doubted), ("t:Sure", CodeConfidences.Exact)],
            linked.Edges.Where(edge => edge is { From: "t:Go", Kind: CodeEdgeKinds.Uses }).Select(edge => (edge.To, edge.Confidence)).Order());
    }

    /// <summary>
    /// A style sheet's own references reach its nodes through the qualifiers that say what each names, each among its
    /// kind alone and its own sheet's first, exact: <c>$radius</c> the variable, an <c>@include button</c> the mixin, an
    /// animation's <c>spin</c> the keyframes and an <c>@extend .btn</c> the rule - none the code's of those names - and a
    /// qualifier that names another kind - a mixin <c>spin</c> - none of them.
    /// </summary>
    [Fact]
    public void AStyleSheetsReferences_ReachItsNodes_ThroughQualifiersThatSayWhatTheyName()
    {
        static ExtractNode Styled(string name, string subKind) => new($"css:site.scss#{name}", CodeNodeKinds.Member, name, name, 1, 9, name) { SubKind = subKind };
        static ExtractReference Styling(string kind, string name, int line, string? qualifier)
            => new("css:site.scss#.card", kind, name, line) { Qualifier = qualifier is null ? null : new ExtractQualifier(qualifier) };

        var linked = Linked(
        [
            new CodeGraphFile("site.scss", "css", Extract(
            [
                Styled(".card", CodeSubKinds.Rule),
                Styled("$radius", CodeSubKinds.StyleVariable),
                Styled("button", CodeSubKinds.StyleMixin),
                Styled("spin", CodeSubKinds.Keyframes),
                Styled(".btn", CodeSubKinds.Rule),
            ]) with
            {
                References =
                [
                    Styling(CodeEdgeKinds.Uses, "$radius", 2, CodeQualifierKinds.StyleVariable),
                    Styling(CodeEdgeKinds.Uses, "button", 3, CodeQualifierKinds.StyleMixin),
                    Styling(CodeEdgeKinds.Uses, "spin", 4, CodeQualifierKinds.Keyframes),
                    Styling(CodeEdgeKinds.Inherits, ".btn", 5, CodeQualifierKinds.Selector),
                    Styling(CodeEdgeKinds.Uses, "spin", 6, CodeQualifierKinds.StyleMixin),
                ],
            }),
            File("app.t", [Member("button", 0), Value("$radius", null), Value("spin", null)]),
        ]);

        Assert.Equal(
            [
                new CodeEdge("css:site.scss#.card", "css:site.scss#$radius", CodeEdgeKinds.Uses, 2, CodeConfidences.Exact),
                new CodeEdge("css:site.scss#.card", "css:site.scss#button", CodeEdgeKinds.Uses, 3, CodeConfidences.Exact),
                new CodeEdge("css:site.scss#.card", "css:site.scss#spin", CodeEdgeKinds.Uses, 4, CodeConfidences.Exact),
                new CodeEdge("css:site.scss#.card", "css:site.scss#.btn", CodeEdgeKinds.Inherits, 5, CodeConfidences.Exact),
            ],
            linked.Edges.Where(edge => edge.From == "css:site.scss#.card").OrderBy(edge => edge.Line));
    }

    /// <summary>
    /// What a file imports is found through the files it exports however long their chain, each file once: a name declared
    /// at the end of five thousand files that each export the next is found from the first - on a thread whose stack is a
    /// fraction of what following the chain by recursion would take.
    /// </summary>
    [Fact]
    public void ANameAtTheEndOfALongChainOfExports_IsFound_OnAStackOfItsOwn()
    {
        const int Chain = 5000;
        var files = Enumerable.Range(0, Chain)
            .Select(at => File($"e/{at}.t", at == Chain - 1 ? [Member("Far", 0)] : [], imports: [new ExtractImport(CodeImportForms.Relative, $"{at + 1}.t", 1) { Export = true }]))
            .Append(File("use.t", [Member("Go", 0)], [Call("Go", "Far", 0)], imports: [Import(CodeImportForms.Relative, "e/0.t")]))
            .ToArray();
        var linked = TestThread.Run(() => Linked(files), 256 * 1024);

        EdgeAssert.Held(new CodeEdge("t:Go", "t:Far", CodeEdgeKinds.Calls, 1, CodeConfidences.Unique), linked);
    }

    /// <summary>
    /// A bound document's key is the name of a value of the type - a field, a property - alone: never a member that is
    /// called, nor one the type holds alone; a policy left out joins nothing, the key's own spelling under <c>exact</c> among
    /// it; and <c>snake_case</c> and <c>kebab-case</c> take one word alone, and a word with digits, as they take several.
    /// </summary>
    [Fact]
    public void ABoundKeyIsAValuesNameAlone_AsTheDeclaredPoliciesWriteIt()
    {
        static ExtractNode Key(string name) => new($"json:a.json#{name}", CodeNodeKinds.Member, name, name, 1, 1, name) { SubKind = CodeSubKinds.Key };

        var keys = new CodeGraphFile("a.json", "json", new FileExtract([Key("timeout"), Key("s3_bucket"), Key("retry-count"), Key("retries"), Key("shared")]));
        var code = new CodeGraphFile("reader.t", "t", Extract(
        [
            Member("app.Read", 0),
            Type("app.Reader"),
            Value("app.Reader.timeout", "int"),
            Value("app.Reader.Timeout", "int"),
            Value("app.Reader.S3Bucket", "string"),
            Value("app.Reader.RetryCount", "int"),
            Member("app.Reader.Retries", 0),
            Value("app.Reader.Shared", "int") with { Modifiers = [CodeModifiers.Static] },
        ]) with
        {
            References = [new ExtractReference("t:app.Read", CodeEdgeKinds.References, "Reader", 1)],
            Literals = [new ExtractLiteral("a.json", [new ExtractLiteralPlace(1) { Node = "t:app.Read", Binds = new ExtractBinding(0) }])],
            Scopes = [Open("app")],
        });

        string[] Joined(params string[] naming)
            => [.. Linked([keys, code], naming.Length == 0 ? null : naming).Edges
                .Where(edge => edge.Kind == CodeEdgeKinds.Uses)
                .Select(edge => $"{edge.From} {edge.To}")
                .Order(StringComparer.Ordinal)];

        Assert.Equal(["t:app.Reader.Timeout json:a.json#timeout", "t:app.Reader.timeout json:a.json#timeout"], Joined());
        Assert.Equal(["t:app.Reader.S3Bucket json:a.json#s3_bucket", "t:app.Reader.Timeout json:a.json#timeout"], Joined(CodebaseGraphShape.SnakeCase));
        Assert.Equal(["t:app.Reader.RetryCount json:a.json#retry-count", "t:app.Reader.Timeout json:a.json#timeout"], Joined(CodebaseGraphShape.KebabCase));
        Assert.Equal(["t:app.Reader.timeout json:a.json#timeout"], Joined(CodebaseGraphShape.Exact));
    }
    /// <summary>
    /// A class a document writes is a use of the rule of that name, looked for among rules alone: the style sheet's
    /// <c>.btn</c> reaches the page that writes <c>class="btn"</c> - the repository's, unique, as the page neither holds
    /// nor links it - and nothing else of that name is its target.
    /// </summary>
    [Fact]
    public void AClassADocumentWrites_IsAUseOfTheRuleOfThatName_AmongRulesAlone()
    {
        var rule = new ExtractNode("css:site.css#.btn", CodeNodeKinds.Member, ".btn", ".btn", 8, 11, ".btn") { SubKind = CodeSubKinds.Rule };
        var member = new ExtractNode("c:Helper", CodeNodeKinds.Member, ".btn", "Helper..btn", 1, 1, ".btn");
        var page = new ExtractNode("html:index.html#body", CodeNodeKinds.Section, "body", "index.html#body", 1, 9, "body");

        var linked = Linked(
        [
            new CodeGraphFile("site.css", "css", new FileExtract([rule])),
            new CodeGraphFile("index.html", "html", new FileExtract([page])
            {
                References = [new ExtractReference(page.Id, CodeEdgeKinds.Uses, ".btn", 5) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Selector) }],
            }),
            new CodeGraphFile("helper.c", "c", new FileExtract([member])),
        ]);

        EdgeAssert.Held(new CodeEdge("html:index.html#body", "css:site.css#.btn", CodeEdgeKinds.Uses, 5, CodeConfidences.Doubted), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge.To == "c:Helper" && edge.Kind == CodeEdgeKinds.Uses);
        Assert.DoesNotContain(linked.External, pair => pair.Key == page.Id);
    }

    /// <summary>
    /// A node standing for a suffix written onto others' (<see cref="ExtractNode.SuffixOf"/>) is matched to a name each
    /// node at each place in the name once, however many others reach it: forty levels of two nodes, each written onto
    /// both below it - a trillion ways down - match a name they write at once, in work linear in the levels (each node
    /// walked in the match a counted step, <see cref="LinearWork.Holds"/>), and one they do not write to nothing.
    /// </summary>
    [Fact]
    public void ANodeWrittenOntoOthers_IsMatchedOnceAtEachPlaceOfTheName_HoweverManyReachIt()
    {
        static ExtractNode Rule(string id, string name) => new($"css:a.css#{id}", CodeNodeKinds.Member, name, name, 1, 1, name) { SubKind = CodeSubKinds.Rule };

        static (List<ExtractNode> Nodes, ExtractNode Page, string Written) Sheets(int levels)
        {
            var nodes = new List<ExtractNode> { Rule(".a", ".a"), Rule(".b", ".a") with { Id = "css:a.css#.a~2" } };

            for (var level = 0; level < levels; level++)
            {
                QualifiedName[] below = [.. (level == 0 ? (string[])["css:a.css#.a", "css:a.css#.a~2"] : [$"css:a.css#l{level - 1}a", $"css:a.css#l{level - 1}b"]).Select(QualifiedName.Of)];
                nodes.Add(Rule($"l{level}a", "&-s") with { SuffixOf = below });
                nodes.Add(Rule($"l{level}b", "&-s") with { SuffixOf = below });
            }

            return (nodes, new ExtractNode("html:p.html#body", CodeNodeKinds.Section, "body", "p.html#body", 1, 2, "body"), ".a" + string.Concat(Enumerable.Repeat("-s", levels)));
        }

        static int Matched(int levels)
        {
            var (nodes, page, written) = Sheets(levels);

            return Link(
                new CodeGraphFile("a.css", "css", Extract(nodes)),
                new CodeGraphFile("p.html", "html", Extract([page]) with
                {
                    References =
                    [
                        new ExtractReference(page.Id, CodeEdgeKinds.Uses, written, 1) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Selector) },
                        new ExtractReference(page.Id, CodeEdgeKinds.Uses, written + "-t", 2) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Selector) },
                    ],
                })).Edges.Count(edge => edge.Kind == CodeEdgeKinds.Uses);
        }

        LinearWork.Holds(levels => () => Matched(levels), 4, "a suffix written onto others at each level");

        const int Levels = 40;
        var (sheet, page, written) = Sheets(Levels);
        var linked = Link(
            new CodeGraphFile("a.css", "css", Extract(sheet)),
            new CodeGraphFile("p.html", "html", Extract([page]) with
            {
                References =
                [
                    new ExtractReference(page.Id, CodeEdgeKinds.Uses, written, 1) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Selector) },
                    new ExtractReference(page.Id, CodeEdgeKinds.Uses, written + "-t", 2) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Selector) },
                ],
            }));

        Assert.Equal(
            [new CodeEdge(page.Id.Whole(), $"css:a.css#l{Levels - 1}a", CodeEdgeKinds.Uses, 1, CodeConfidences.Doubted), new CodeEdge(page.Id.Whole(), $"css:a.css#l{Levels - 1}b", CodeEdgeKinds.Uses, 1, CodeConfidences.Doubted)],
            linked.Edges.Where(edge => edge.From == page.Id));
    }

    /// <summary>
    /// A node standing for a suffix written onto others' (<see cref="ExtractNode.SuffixOf"/>) is read once, however many
    /// candidates reach it: many suffix rules written onto one rule, itself written onto many of their own, match a name
    /// in work linear in them - each node read and each prefix of it a counted step (<see cref="LinearWork.Holds"/>), never
    /// each candidate's asking reading the one rule's prefixes again.
    /// </summary>
    [Fact]
    public void ANodeWrittenOntoOthers_IsReadOnce_HoweverManyCandidatesReachIt()
    {
        static ExtractNode Rule(string id, string name) => new($"css:a.css#{id}", CodeNodeKinds.Member, name, name, 1, 1, name) { SubKind = CodeSubKinds.Rule };

        static int Matched(int many)
        {
            var nodes = new List<ExtractNode>();

            for (var at = 0; at < many; at++)
            {
                nodes.Add(Rule($"p{at}", ".a"));
            }

            nodes.Add(Rule("x", "&-s") with { SuffixOf = [.. Enumerable.Range(0, many).Select(at => QualifiedName.Of($"css:a.css#p{at}"))] });

            for (var at = 0; at < many; at++)
            {
                nodes.Add(Rule($"c{at}", "&-s") with { SuffixOf = [QualifiedName.Of("css:a.css#x")] });
            }

            var page = new ExtractNode("html:p.html#body", CodeNodeKinds.Section, "body", "p.html#body", 1, 2, "body");
            var linked = Link(
                new CodeGraphFile("a.css", "css", Extract(nodes)),
                new CodeGraphFile("p.html", "html", Extract([page]) with
                {
                    References = [new ExtractReference(page.Id, CodeEdgeKinds.Uses, ".a-s-s", 1) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Selector) }],
                }));

            return linked.Edges.Count(edge => edge.Kind == CodeEdgeKinds.Uses && edge.To.StartsWith("css:a.css#c", StringComparison.Ordinal));
        }

        LinearWork.Holds(many => () => Matched(many), 4, "a suffix written onto one rule that many candidates reach");

        Assert.Equal(40, Matched(40));
    }

    /// <summary>
    /// A style sheet's selector is looked for through each of its file's imports in turn as one walk: a file a walk before
    /// reached - here the one hub every import forwards, and each file the hub forwards - is not walked again for the next
    /// import, so a sheet of many imports that share what they forward is linked in work that grows with the files - each
    /// file walked a counted step (<see cref="LinearWork.Holds"/>) - not with the imports times what they share.
    /// </summary>
    [Fact]
    public void AStyleSheetsImports_AreWalkedAsOne_AFileAWalkReachedNeverWalkedAgain()
    {
        static ExtractNode Rule(string path, string name) => new($"css:{path}#{name}", CodeNodeKinds.Member, name, name, 1, 1, name) { SubKind = CodeSubKinds.Rule };
        static ExtractImport Forward(string target) => new(CodeImportForms.Relative, target, 1) { Export = true };

        static int Linked(int imports, int shared)
        {
            var main = Extract([Rule("main.css", ".m")]) with
            {
                Imports = [.. Enumerable.Range(0, imports).Select(at => new ExtractImport(CodeImportForms.Relative, $"i{at}.css", 1))],
                References = [new ExtractReference("css:main.css#.m", CodeEdgeKinds.Uses, ".found", 2) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Selector) }],
            };

            var files = new List<CodeGraphFile> { new("main.css", "css", main) };
            files.AddRange(Enumerable.Range(0, imports).Select(at => new CodeGraphFile($"i{at}.css", "css", Extract([Rule($"i{at}.css", $".i{at}")]) with { Imports = [Forward("hub.css")] })));
            files.Add(new CodeGraphFile("hub.css", "css", Extract([Rule("hub.css", ".hub")]) with { Imports = [.. Enumerable.Range(0, shared).Select(at => Forward($"s{at}.css"))] }));
            files.AddRange(Enumerable.Range(0, shared).Select(at => new CodeGraphFile($"s{at}.css", "css", Extract([Rule($"s{at}.css", $".s{at}")]))));
            files.Add(new CodeGraphFile("elsewhere.css", "css", Extract([Rule("elsewhere.css", ".found")])));

            return Link([.. files]).Edges.Count(edge => edge.Kind == CodeEdgeKinds.Uses);
        }

        LinearWork.Holds(count => () => Linked(count, count), 50, "a style sheet's imports walked as one");

        const int Imports = 3_000;
        const int Shared = 3_000;

        var main = Extract([Rule("main.css", ".m")]) with
        {
            Imports = [.. Enumerable.Range(0, Imports).Select(at => new ExtractImport(CodeImportForms.Relative, $"i{at}.css", 1))],
            References = [new ExtractReference("css:main.css#.m", CodeEdgeKinds.Uses, ".found", 2) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Selector) }],
        };

        var files = new List<CodeGraphFile> { new("main.css", "css", main) };
        files.AddRange(Enumerable.Range(0, Imports).Select(at => new CodeGraphFile($"i{at}.css", "css", Extract([Rule($"i{at}.css", $".i{at}")]) with { Imports = [Forward("hub.css")] })));
        files.Add(new CodeGraphFile("hub.css", "css", Extract([Rule("hub.css", ".hub")]) with { Imports = [.. Enumerable.Range(0, Shared).Select(at => Forward($"s{at}.css"))] }));
        files.AddRange(Enumerable.Range(0, Shared).Select(at => new CodeGraphFile($"s{at}.css", "css", Extract([Rule($"s{at}.css", $".s{at}")]))));
        files.Add(new CodeGraphFile("elsewhere.css", "css", Extract([Rule("elsewhere.css", ".found")])));

        var linked = Link([.. files]);

        Assert.Equal(
            [new CodeEdge("css:main.css#.m", "css:elsewhere.css#.found", CodeEdgeKinds.Uses, 2, CodeConfidences.Doubted)],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Uses));
    }

    /// <summary>
    /// A scope import a file declares for its directory - a Razor <c>_ViewImports.cshtml</c>'s <c>@using</c> - every
    /// file of the language under that directory imports: a view's unqualified name is found through it among the two
    /// the repository declares, and a file of another language that shares names with them, or one outside the subtree,
    /// may name either: a doubt of both.
    /// </summary>
    [Fact]
    public void ADirectorysScopeImport_ReachesEveryFileOfItsLanguageUnderIt_AndNoOther()
    {
        var linked = Linked(
        [
            File("Views/_ViewImports.cshtml", [Member("Imported", 0)], imports: [Import(CodeImportForms.Directory, "Shop.Web")]) with { Language = "razor" },
            File("Views/Cart.cshtml", [Member("Cart", 0)], [Ref("Cart", CodeEdgeKinds.References, "Helper")]) with { Language = "razor" },
            File("Views/Deep/Other.cshtml", [Member("Other", 0)], [Ref("Other", CodeEdgeKinds.References, "Helper") with { Line = 2 }]) with { Language = "razor" },
            File("Elsewhere/None.cshtml", [Member("None", 0)], [Ref("None", CodeEdgeKinds.References, "Helper") with { Line = 3 }]) with { Language = "razor" },
            File("Views/Plain.cs", [Member("Plain", 0)], [Ref("Plain", CodeEdgeKinds.References, "Helper") with { Line = 4 }]) with { Language = "csharp" },
            File("shop.cs", [Type("Shop.Web.Helper")], scopes: [Open("Shop.Web")]) with { Language = "csharp" },
            File("other.cs", [Type("Other.Helper")], scopes: [Open("Other")]) with { Language = "csharp" },
        ]);

        EdgeAssert.Held(new CodeEdge("t:Cart", "t:Shop.Web.Helper", CodeEdgeKinds.References, 1, CodeConfidences.Unique), linked);
        EdgeAssert.Held(new CodeEdge("t:Other", "t:Shop.Web.Helper", CodeEdgeKinds.References, 2, CodeConfidences.Unique), linked);

        // With no scope to say which Helper, the file outside the subtree and the one of another language may name
        // either: a doubt at each, of both, and no link.
        foreach (var from in new[] { "t:None", "t:Plain" })
        {
            var found = linked.Edges.Where(edge => edge.From == from && edge.Kind == CodeEdgeKinds.References).ToList();

            Assert.Equal(2, found.Count);
            Assert.All(found, edge => Assert.Equal(CodeConfidences.Doubted, edge.Confidence));
        }
    }

    /// <summary>
    /// A chain of sixty names after its first and a call on its end, as the C# reader writes it - each name's use a link to
    /// the use of the name before it - resolves every link exact, though every type holds a value and a method of the same
    /// names: each use to the value of the type the name before it is, the call to the method of the last type. A chain cut
    /// short past MostReceiverNames names was a value of no type past them, each name after found by its name alone among
    /// the sixty-one that declare it.
    /// </summary>
    [Fact]
    public void ASixtyCallChain_ResolvesEveryLink()
    {
        var types = string.Concat(Enumerable.Range(0, 61).Select(at => $"class T{at} {{ public T{at + 1} next; public void Run() {{ }} }}\n"));
        var text = $"namespace app;\n{types}class Use {{ T0 head; void Go() {{ head{string.Concat(Enumerable.Repeat(".next", 60))}.Run(); }} }}\n";
        var linked = Link(new CodeGraphFile("src/Chain.cs", "csharp", new CSharpExtractor().Extract(new CodeFileInput("src/Chain.cs", text))));

        static IEnumerable<(string To, string Kind, string Confidence)> Ordered(IEnumerable<(string To, string Kind, string Confidence)> edges)
            => edges.OrderBy(edge => edge.To, StringComparer.Ordinal).ThenBy(edge => edge.Kind, StringComparer.Ordinal);

        Assert.Equal(
            Ordered(
            [
                .. Enumerable.Range(0, 60).Select(at => ($"csharp:app.T{at}.next", CodeEdgeKinds.Uses, CodeConfidences.Exact)),
                ("csharp:app.T60.Run()", CodeEdgeKinds.Calls, CodeConfidences.Exact),
                ("csharp:app.Use.head", CodeEdgeKinds.Uses, CodeConfidences.Exact),
            ]),
            Ordered(linked.Edges.Where(edge => edge is { From: "csharp:app.Use.Go()", Kind: CodeEdgeKinds.Uses or CodeEdgeKinds.Calls }).Select(edge => (edge.To, edge.Kind, edge.Confidence))));
    }

    /// <summary>
    /// A chain on a variable of a declared type - a local's, a parameter's - is read through that type however many names
    /// it holds, as the C# reader writes it: each name's use the value of the type of the name before it, the call on its
    /// end the method of the last type, each exact, though another type holds a method of the call's name. A chain past
    /// one name read as a value of no type uses no name, and finds the call by its name alone, among both.
    /// </summary>
    [Fact]
    public void AChainOnATypedVariable_IsReadThroughItsType_HoweverManyNamesItHolds()
    {
        const string Text = """
            namespace app;
            class Foo { public Mid A; }
            class Mid { public Low B; }
            class Low { public void Bar() { } }
            class Other { public void Bar() { } }
            class Use
            {
                void Go(Foo given)
                {
                    Foo f = given;
                    f.A.B.Bar();
                    given.A.B.Bar();
                }
            }
            """;
        var linked = Link(new CodeGraphFile("src/Use.cs", "csharp", new CSharpExtractor().Extract(new CodeFileInput("src/Use.cs", Text))));

        static IEnumerable<(string To, string Kind, int Line, string Confidence)> Ordered(IEnumerable<(string To, string Kind, int Line, string Confidence)> edges)
            => edges.OrderBy(edge => edge.Line).ThenBy(edge => edge.To, StringComparer.Ordinal);

        Assert.Equal(
            Ordered(
            [
                .. new[] { 11, 12 }.SelectMany(line => new[]
                {
                    ("csharp:app.Foo.A", CodeEdgeKinds.Uses, line, CodeConfidences.Exact),
                    ("csharp:app.Mid.B", CodeEdgeKinds.Uses, line, CodeConfidences.Exact),
                    ("csharp:app.Low.Bar()", CodeEdgeKinds.Calls, line, CodeConfidences.Exact),
                }),
            ]),
            Ordered(linked.Edges.Where(edge => edge is { From: "csharp:app.Use.Go(Foo)", Kind: CodeEdgeKinds.Uses or CodeEdgeKinds.Calls }).Select(edge => (edge.To, edge.Kind, edge.Line, edge.Confidence))));
    }

    /// <summary>
    /// A member read or called on a value of no type the C# reader names may name, by its name alone, an instance's member
    /// alone - a doubt at it, and no link - never a static one nor a constant, which their type's name reaches, nor one
    /// private to a type the code is not written in - and a member declared to extend a type. A value the reader types as one of no file's - a <c>typeof</c>, what
    /// <c>GetType()</c> gives, a member of such a type - and what a call on a type of no file returns, read through a variable
    /// of no said type given it or an <c>is</c>'s pattern, reaches nothing the repository declares but an extension of such a
    /// type, one on <c>object</c> among them: never <c>Card.FullName</c> through a directory's link target. A call on a type
    /// the repository declares, on a value of a type written with type arguments, or of an extension such a value may reach,
    /// leaves what it returns a value whose members it may name by their names, a doubt; and a <c>Path</c> the repository
    /// declares is no type of no file's.
    /// </summary>
    [Fact]
    public void AValueOfNoNamedType_ReachesAnInstancesMemberByItsName_AndOneOfATypeOfNoFileNothingTheRepositoryDeclares()
    {
        const string Text = """
            using System;
            using System.Collections.Generic;
            using System.IO;

            namespace app;

            static class Topics { public static string Described = ""; public const string Kind = ""; }

            class Card
            {
                public string Described = "";
                public string Kind = "";
                public string FullName = "";
                public string Name = "";
                public int Length;
                public void Shout() { }
                public string Trim() => Name;
                public override string ToString() => Name;
            }

            class Shelf
            {
                public List<Card> Cards = [];
                public Card Open(string key) => new();
            }

            class Secret
            {
                private string Described = "";
                void Look(object given) { var other = Pick(given); _ = other.Described; }
                static object Pick(object given) => given;
            }

            static class Loud
            {
                public static void Shout(this object value) { }
                public static T Also<T>(this T value) => value;
            }

            class Use
            {
                static (string Described, int Kind) Test() => default;

                void Go(string path, List<Card> cards, Shelf shelf)
                {
                    var test = Test();
                    _ = test.Described;
                    _ = test.Kind;
                    if (new DirectoryInfo(path).ResolveLinkTarget(returnFinalTarget: true) is { } target) { _ = target.FullName; }
                    var held = new DirectoryInfo(path).ResolveLinkTarget(true);
                    _ = held.FullName;
                    _ = typeof(Use).Name;
                    _ = GetType().Name.Trim();
                    _ = Guid.NewGuid().ToString("N");
                    if (Environment.GetEnvironmentVariable("RUNNER_TEMP") is { Length: > 0 }) { }
                    Path.GetFullPath(path).Shout();
                    path.Also();
                    _ = Guid.NewGuid().Also().Name;
                    _ = cards.Find(null).Name;
                    _ = shelf.Cards.Find(null).Name;
                    _ = shelf.Open(path).Kind;
                }
            }
            """;
        const string OwnPath = """
            namespace app;

            static class Path { public static string GetFullPath(string given) => given; }
            """;

        static CodeGraphFile Read(string path, string text) => new(path, "csharp", new CSharpExtractor().Extract(new CodeFileInput(path, text)));
        static int Line(string written) => Text.Split('\n').ToList().FindIndex(line => line.Contains(written, StringComparison.Ordinal)) + 1;
        static IEnumerable<(string To, string Kind, int Line, string Confidence)> From(CodeGraphLinked linked, string from)
            => linked.Edges.Where(edge => edge.From.StartsWith(from, StringComparison.Ordinal) && edge.Kind is CodeEdgeKinds.Uses or CodeEdgeKinds.Calls)
                .Select(edge => (edge.To, edge.Kind, edge.Line, edge.Confidence))
                .OrderBy(edge => edge.Line).ThenBy(edge => edge.To, StringComparer.Ordinal);

        var linked = Link(Read("src/Use.cs", Text));

        Assert.Equal(
            [
                ("csharp:app.Use.Test()", CodeEdgeKinds.Calls, Line("var test = Test();"), CodeConfidences.Exact),
                ("csharp:app.Card.Described", CodeEdgeKinds.Uses, Line("_ = test.Described;"), CodeConfidences.Doubted),
                ("csharp:app.Card.Kind", CodeEdgeKinds.Uses, Line("_ = test.Kind;"), CodeConfidences.Doubted),
                ("csharp:app.Loud.Shout(object)", CodeEdgeKinds.Calls, Line(".Shout();"), CodeConfidences.Unique),
                ("csharp:app.Loud.Also`1(T)", CodeEdgeKinds.Calls, Line("path.Also();"), CodeConfidences.Unique),
                ("csharp:app.Card.Name", CodeEdgeKinds.Uses, Line("_ = Guid.NewGuid().Also().Name;"), CodeConfidences.Doubted),
                ("csharp:app.Loud.Also`1(T)", CodeEdgeKinds.Calls, Line("_ = Guid.NewGuid().Also().Name;"), CodeConfidences.Unique),
                ("csharp:app.Card.Name", CodeEdgeKinds.Uses, Line("_ = cards.Find(null).Name;"), CodeConfidences.Doubted),
                ("csharp:app.Card.Name", CodeEdgeKinds.Uses, Line("_ = shelf.Cards.Find(null).Name;"), CodeConfidences.Doubted),
                ("csharp:app.Shelf.Cards", CodeEdgeKinds.Uses, Line("_ = shelf.Cards.Find(null).Name;"), CodeConfidences.Exact),
                ("csharp:app.Card.Kind", CodeEdgeKinds.Uses, Line("_ = shelf.Open(path).Kind;"), CodeConfidences.Doubted),
                ("csharp:app.Shelf.Open(string)", CodeEdgeKinds.Calls, Line("_ = shelf.Open(path).Kind;"), CodeConfidences.Exact),
            ],
            From(linked, "csharp:app.Use.Go("));

        // A private member through a value of no named type: from the code of its own type alone.
        Assert.Equal(
            [
                ("csharp:app.Card.Described", CodeEdgeKinds.Uses, Line("void Look("), CodeConfidences.Doubted),
                ("csharp:app.Secret.Described", CodeEdgeKinds.Uses, Line("void Look("), CodeConfidences.Doubted),
                ("csharp:app.Secret.Pick(object)", CodeEdgeKinds.Calls, Line("void Look("), CodeConfidences.Exact),
            ],
            From(linked, "csharp:app.Secret.Look("));

        // A Path of the repository's: what its call returns is a value whose members are found by their names.
        var owned = Link(Read("src/Use.cs", Text), Read("src/Path.cs", OwnPath));

        Assert.Equal(
            [
                ("csharp:app.Card.Shout()", CodeEdgeKinds.Calls, Line(".Shout();"), CodeConfidences.Doubted),
                ("csharp:app.Loud.Shout(object)", CodeEdgeKinds.Calls, Line(".Shout();"), CodeConfidences.Doubted),
                ("csharp:app.Path.GetFullPath(string)", CodeEdgeKinds.Calls, Line(".Shout();"), CodeConfidences.Exact),
            ],
            From(owned, "csharp:app.Use.Go(").Where(edge => edge.Line == Line(".Shout();")));
    }

    /// <summary>
    /// A first name no value the scopes hold is, written where a type's may be, is a type of no file of the repository's -
    /// what a call of a member of it returns a value of such a type too, reaching nothing the repository declares - only where
    /// nothing may make it a value the code reaches unseen: a base of the type the code is written in written with type
    /// arguments, which may be the repository's types; a static import, a member of whose type it may be; a value's name
    /// alone, which the language may give the code; a parameter a type's members read, of a type parameter's type. There
    /// what the call returns is a value whose members it may name by their names: a doubt at it, and no link.
    /// </summary>
    [Fact]
    public void AFirstNameNoValueIs_IsATypeOfNoFile_OnlyWhereNothingMayMakeItAValue()
    {
        const string Text = """
            using System;
            using static app.Statics;

            namespace app;

            class Card { public string Name = ""; public Card Run() => this; }

            static class Statics { public static Card Item = new(); }

            class Plain : Exception { void Go() { _ = Data.Run().Name; } }

            class Holder : Outer<Card> { void Go() { _ = Data.Run().Name; } }

            class Viewer { void Go() { _ = Item.Run().Name; } }

            class Lower { void Go() { _ = other.Run().Name; } }

            class Boxed<T>(T Item) { void Go() { _ = Item.Run().Name; } }
            """;
        var linked = Link(new CodeGraphFile("src/Use.cs", "csharp", new CSharpExtractor().Extract(new CodeFileInput("src/Use.cs", Text))));

        Assert.Equal(
            [
                ("csharp:app.Boxed`1.Go()", CodeConfidences.Doubted),
                ("csharp:app.Holder.Go()", CodeConfidences.Doubted),
                ("csharp:app.Lower.Go()", CodeConfidences.Doubted),
                ("csharp:app.Viewer.Go()", CodeConfidences.Doubted),
            ],
            linked.Edges.Where(edge => edge is { To: "csharp:app.Card.Name", Kind: CodeEdgeKinds.Uses }).Select(edge => (edge.From, edge.Confidence)).OrderBy(edge => edge.From, StringComparer.Ordinal));
    }

    /// <summary>
    /// A member declared to extend the language's root type - C#'s <c>object</c> - is reached by its name from a value of any
    /// type, the repository's or none of its files' - one whose type the code does not write too, what a call of a type of
    /// no file's member returns, after a call or after a type's names alone (<c>Console.Out</c>), whose chain comes to such a
    /// value; and a member a value of a type of none of its files may answer with - an override, or a member of a type built
    /// on such a type, which may implement it - is reached from such a value by its name where its type is written:
    /// <c>Flush</c> on a <c>Stream</c> reaches a stream's of the repository's, <c>ToString</c> on an <c>object</c> an
    /// override, and neither a member of a type built on nothing outside that overrides nothing; on a value whose type the
    /// code does not write, none. An extension of the root type is reached beside a member of the value's type named so that
    /// takes as many arguments, which may not take what the call gives it: each a candidate.
    /// </summary>
    [Fact]
    public void AnExtensionOfTheRootType_AndAMemberAValueOfNoFilesTypeMayAnswerWith_AreReachedByTheirNames()
    {
        const string Text = """
            using System;
            using System.IO;

            namespace app;

            static class Loud { public static void Shout(this object value) { } public static void Shout(this object value, string how) { } }

            class Pipe : Stream { public override void Flush() { } public void Drain() { } }

            class Card { public override string ToString() => ""; public void Flush() { } public void Drain() { } }

            class Bell { public void Shout(int times) { } }

            class Use
            {
                void Go(string path, Stream stream, object boxed)
                {
                    new Card().Shout();
                    new Bell().Shout("loud");
                    stream.Flush();
                    stream.Drain();
                    _ = boxed.ToString();
                    File.OpenRead(path).Shout();
                    Console.Out.Shout();
                    File.OpenRead(path).Flush();
                    Console.Out.Flush();
                }
            }
            """;

        static int Line(string written) => Text.Split('\n').ToList().FindIndex(line => line.Contains(written, StringComparison.Ordinal)) + 1;

        var linked = Link(new CodeGraphFile("src/Use.cs", "csharp", new CSharpExtractor().Extract(new CodeFileInput("src/Use.cs", Text))));

        Assert.Equal(
            [
                ("csharp:app.Loud.Shout(object)", CodeEdgeKinds.Calls, Line("new Card().Shout();"), CodeConfidences.Unique),
                ("csharp:app.Bell.Shout(int)", CodeEdgeKinds.Calls, Line("new Bell().Shout("), CodeConfidences.Candidates),
                ("csharp:app.Loud.Shout(object)", CodeEdgeKinds.Calls, Line("new Bell().Shout("), CodeConfidences.Candidates),
                ("csharp:app.Loud.Shout(object,string)", CodeEdgeKinds.Calls, Line("new Bell().Shout("), CodeConfidences.Candidates),
                ("csharp:app.Pipe.Flush()", CodeEdgeKinds.Calls, Line("stream.Flush();"), CodeConfidences.Unique),
                ("csharp:app.Pipe.Drain()", CodeEdgeKinds.Calls, Line("stream.Drain();"), CodeConfidences.Unique),
                ("csharp:app.Card.ToString()", CodeEdgeKinds.Calls, Line("boxed.ToString();"), CodeConfidences.Unique),
                ("csharp:app.Loud.Shout(object)", CodeEdgeKinds.Calls, Line("File.OpenRead(path).Shout();"), CodeConfidences.Unique),
                ("csharp:app.Loud.Shout(object)", CodeEdgeKinds.Calls, Line("Console.Out.Shout();"), CodeConfidences.Unique),
            ],
            linked.Edges.Where(edge => edge.From == "csharp:app.Use.Go(string,Stream,object)" && edge.Kind == CodeEdgeKinds.Calls && edge.To.StartsWith("csharp:app.", StringComparison.Ordinal))
                .OrderBy(edge => edge.Line).ThenBy(edge => edge.To, StringComparer.Ordinal).Select(edge => (edge.To, edge.Kind, edge.Line, edge.Confidence)));
    }

    /// <summary>
    /// A project file's <c>Using</c> item is imported by every C# file, as a <c>global using</c> is: a static one's members are
    /// values a first name reaches, so what a call of one returns is followed by its members' names - with no such item, the
    /// name is a type of none of the repository's files, and its members reach nothing it declares.
    /// </summary>
    [Fact]
    public void AProjectsUsingItem_IsImportedByEveryCSharpFile_AStaticOnesMembersValuesAFirstNameReaches()
    {
        const string Project = """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <Using Include="app.Statics" Static="true" />
              </ItemGroup>
            </Project>
            """;
        const string Text = """
            namespace app;

            class Card { public string Name = ""; public Card Run() => this; }

            static class Statics { public static Card Item = new(); }

            class Viewer { void Go() { _ = Item.Run().Name; } }
            """;

        static IEnumerable<(string To, string Kind)> Named(CodeGraphLinked linked)
            => linked.Edges.Where(edge => edge.From == "csharp:app.Viewer.Go()" && edge.To.StartsWith("csharp:app.", StringComparison.Ordinal)).Select(edge => (edge.To, edge.Kind));

        Assert.Equal(
            [("csharp:app.Card.Name", CodeEdgeKinds.Uses)],
            Named(NpmExtractorTests.Link(("src/App/App.csproj", Project), ("src/App/Use.cs", Text))));
        Assert.Empty(Named(NpmExtractorTests.Link(("src/App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />"), ("src/App/Use.cs", Text))));
    }

    /// <summary>
    /// What a source generator may write is signed a generator's where it is named, and never found by its name alone: a member
    /// none of the parts of a type declared in parts declares, where a generator writes one of them - a part, or a member, marked
    /// for one of .NET's own, or any where one no table names runs, never one not declared in parts - a call of it too, past
    /// which a chain is a value of a type of
    /// no file, reaching an extension of the root type; and, where a project the code compiles
    /// against runs a generator no table names (<see cref="CodeGraphFile.Generators"/>), a member of a type no file declares,
    /// which such a generator may write - though a type of the repository's built on it may answer it too - but one the language
    /// gives, and any name bound to nothing - in that project's code, in that of each project that references it, and in a file
    /// of no project, never in a project's that does not. Where none runs, a type of none of the repository's files is one of none of them, and what
    /// nothing binds is no generator's.
    /// </summary>
    [Fact]
    public void WhatAGeneratorMayWrite_IsSignedAGenerators_AndNeverFoundByItsNameAlone()
    {
        const string Text = """
            using System;
            using System.IO;
            using System.Text.Json.Serialization;
            using System.Text.RegularExpressions;

            namespace app;

            class Card { public string FullName = ""; public string Made = ""; }

            [JsonSerializable(typeof(string))] partial class Options { }

            partial class Patterns { [GeneratedRegex("a")] private static partial Regex Match(); }

            partial class Plain { }

            [JsonSerializable(typeof(string))] class Pinned { }

            class Settled { }

            class Pipe : Stream { public override void Flush() { } }

            static class Loud { public static void Shout(this object value) { } }

            class Kind : System.Type { public override string Namespace => ""; }

            class Use
            {
                Stream held;

                System.Type kind;

                void OfDirectory(string path) { _ = new DirectoryInfo(path).Parent.FullName; }

                void OfType() { _ = typeof(Use).Name.Made; }

                void OfPartial(Options options) { _ = options.Held.Made; }

                void OfPattern(Patterns patterns) { _ = patterns.Held.Made; }

                void OfPlain(Plain plain) { _ = plain.Held.Made; }

                void OfPlainShout(Plain plain) { plain.Held.Shout(); }

                void OfPinned(Pinned pinned) { _ = pinned.Held.Made; }

                void OfCall(Options options) { _ = options.Make().Made; }

                void OfExtension(Options options) { options.Held.Shout(); }

                void OfSettled(Settled settled) { _ = settled.Held.Made; }

                void OfStream() { held.Flush(); }

                void OfBuiltIn() { _ = kind.Namespace; }
            }
            """;

        const string Parent = "{ _ = new System.IO.DirectoryInfo(path).Parent.FullName; }";
        (string Path, string Text)[] files =
        [
            ("src/App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />"),
            ("src/App/Use.cs", Text),
            ("src/Top/Top.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><ProjectReference Include=\"../App/App.csproj\" /></ItemGroup></Project>"),
            ("src/Top/Top.cs", $"namespace top;\n\nclass Top {{ void Go(string path) {Parent} }}\n"),
            ("src/Far/Far.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />"),
            ("src/Far/Far.cs", $"namespace far;\n\nclass Far {{ void Go(string path) {Parent} }}\n"),
            ("tools/Loose.cs", $"namespace loose;\n\nclass Loose {{ void Go(string path) {Parent} }}\n"),
        ];

        CodeGraphLinked Linked(IReadOnlyList<string>? generators)
            => CodeGraphLinker.Link([.. files.Select(file =>
                CodeGraphExtractors.OfThisBuild.ClaimantsOf(file.Path)[0].Extractor is var reader
                    ? new CodeGraphFile(file.Path, reader.Language, reader.Extract(new CodeFileInput(file.Path, file.Text))) { Generators = file.Path == "src/App/App.csproj" ? generators : null }
                    : throw new InvalidOperationException(file.Path))], TreeRoots.Any);
        static IReadOnlyList<string> Reached(CodeGraphLinked linked)
            => [.. linked.Edges.Where(edge => edge.Kind != CodeEdgeKinds.Contains && edge.To.StartsWith("csharp:app.Card.", StringComparison.Ordinal)).Select(edge => edge.To)];
        static IReadOnlyList<(string From, string To)> Answered(CodeGraphLinked linked)
            => [.. linked.Edges.Where(edge => edge.To is "csharp:app.Kind.Namespace" or "csharp:app.Loud.Shout(object)" or "csharp:app.Pipe.Flush()" && edge.Kind != CodeEdgeKinds.Contains).Select(edge => (edge.From, edge.To)).OrderBy(edge => edge.From, StringComparer.Ordinal)];
        static IReadOnlyList<string> Signed(CodeGraphLinked linked)
            => [.. linked.Signs.Where(sign => (sign.Key.StartsWith("csharp:app.Use.Of", StringComparison.Ordinal) || sign.Key.EndsWith(".Go(string)", StringComparison.Ordinal)) && sign.Value.Contains(CodeGraphLimit.Generator, StringComparer.Ordinal)).Select(sign => sign.Key).Order(StringComparer.Ordinal)];

        var unknown = Linked(["'Writer' of the package 'Generator/1.0.0'"]);
        var none = Linked(null);
        (string From, string To)[] answered =
        [
            ("csharp:app.Use.OfBuiltIn()", "csharp:app.Kind.Namespace"),
            ("csharp:app.Use.OfExtension(Options)", "csharp:app.Loud.Shout(object)"),
            ("csharp:app.Use.OfStream()", "csharp:app.Pipe.Flush()"),
        ];

        Assert.Empty(Reached(unknown));
        Assert.Equal(
            [
                ("csharp:app.Use.OfBuiltIn()", "csharp:app.Kind.Namespace"),
                ("csharp:app.Use.OfExtension(Options)", "csharp:app.Loud.Shout(object)"),
                ("csharp:app.Use.OfPlainShout(Plain)", "csharp:app.Loud.Shout(object)"),
                ("csharp:app.Use.OfStream()", "csharp:app.Pipe.Flush()"),
            ],
            Answered(unknown));
        Assert.Equal(
            [
                "csharp:app.Use.OfCall(Options)",
                "csharp:app.Use.OfDirectory(string)",
                "csharp:app.Use.OfExtension(Options)",
                "csharp:app.Use.OfPartial(Options)",
                "csharp:app.Use.OfPattern(Patterns)",
                "csharp:app.Use.OfPinned(Pinned)",
                "csharp:app.Use.OfPlain(Plain)",
                "csharp:app.Use.OfPlainShout(Plain)",
                "csharp:app.Use.OfSettled(Settled)",
                "csharp:app.Use.OfStream()",
                "csharp:app.Use.OfType()",
                "csharp:loose.Loose.Go(string)",
                "csharp:top.Top.Go(string)",
            ],
            Signed(unknown));
        Assert.Empty(Reached(none));
        Assert.Equal(answered, Answered(none));
        Assert.Equal(["csharp:app.Use.OfCall(Options)", "csharp:app.Use.OfExtension(Options)", "csharp:app.Use.OfPartial(Options)", "csharp:app.Use.OfPattern(Patterns)"], Signed(none));
    }

    /// <summary>
    /// Of a file its compiler binds, a type is marked for one of .NET's own generators by the attribute its compiler binds the
    /// mark to, whatever name writes it - an alias's: a member none of its parts declares, which code no compiler bound names,
    /// is signed a generator's. Of the same file read alone, the alias's name marks nothing.
    /// </summary>
    [Fact]
    public void ABoundMarkForAGenerator_IsTheAttributeItsCompilerBindsItTo_WhateverNameWritesIt()
    {
        const string Patterns = "using Pattern = System.Text.RegularExpressions.GeneratedRegexAttribute;\n\npublic partial class Patterns\n{\n    [Pattern(\"a+\")]\n    private static partial System.Text.RegularExpressions.Regex As();\n}\n";
        var use = new CSharpExtractor().Extract(new CodeFileInput("src/Use.cs", "class Use { void Go(Patterns patterns) { _ = patterns.Held.Made; } }\n"));
        var bound = AffectedTree.BoundInError(("src/Patterns.cs", Patterns)).Queries.ExtractOf("src/Patterns.cs")!;

        IReadOnlyList<string> Signed(FileExtract patterns)
            => [.. CodeGraphLinker.Link([new CodeGraphFile("src/Patterns.cs", CSharpExtractor.Name, patterns), new CodeGraphFile("src/Use.cs", CSharpExtractor.Name, use)], TreeRoots.Any)
                .Signs.Where(sign => sign.Value.Contains(CodeGraphLimit.Generator, StringComparer.Ordinal)).Select(sign => sign.Key)];

        Assert.True(bound.Bound);
        Assert.Equal(["csharp:Use.Go(Patterns)"], Signed(bound));
        Assert.Empty(Signed(new CSharpExtractor().Extract(new CodeFileInput("src/Patterns.cs", Patterns))));
    }

    /// <summary>
    /// A constructor's call of its base's that no file declares may be of one a generator writes in a part of the direct base, and
    /// is signed so; never of one in a part of a type further up, whose constructors that base does not inherit. Red where the
    /// types further up are asked too, which signs both, or where the direct base is not, which signs none.
    /// </summary>
    [Fact]
    public void AConstructorsCallNoFileAnswers_IsAGeneratorsWhereItsDirectBaseIsDeclaredInPartsOneWrites_AndNoTypeFurtherUp()
    {
        const string Text = "public partial class Near\n{\n    [System.Text.RegularExpressions.GeneratedRegex(\"a+\")]\n    private static partial System.Text.RegularExpressions.Regex As();\n}\n\npublic class Plain : Near { }\n\npublic class OfNear : Near { public OfNear() : base(1) { } }\n\npublic class OfPlain : Plain { public OfPlain() : base(1) { } }\n";

        Assert.Equal(
            ["csharp:OfNear.OfNear()"],
            CodeGraphLinker.Link([new CodeGraphFile("src/Types.cs", CSharpExtractor.Name, new CSharpExtractor().Extract(new CodeFileInput("src/Types.cs", Text)))], TreeRoots.Any)
                .Signs.Where(sign => sign.Value.Contains(CodeGraphLimit.Generator, StringComparer.Ordinal)).Select(sign => sign.Key));
    }

    /// <summary>
    /// Of a file its compiler binds, an attribute marks what carries it for one of .NET's own generators by the full metadata
    /// name of the class its compiler binds it to, as a generator finds the attributes it keys on, whatever assembly declares
    /// that class - the repository among them: a class the repository declares by a mark's name makes a member none of the
    /// type's parts declares a generator's; one of that simple name in another namespace marks nothing - though the file read
    /// alone, by the name it is written by, takes it for the mark.
    /// </summary>
    [Fact]
    public void ABoundMarkForAGenerator_IsByItsClassesMetadataName_WhicheverAssemblyDeclaresIt()
    {
        const string Marks = """
            namespace System.Runtime.InteropServices.Marshalling
            {
                public sealed class VirtualMethodIndexAttribute : System.Attribute { public VirtualMethodIndexAttribute(int index) { } }
            }

            namespace Shop
            {
                public sealed class VirtualMethodIndexAttribute : System.Attribute { public VirtualMethodIndexAttribute(int index) { } }
            }
            """;
        const string Native = "public partial interface INative\n{\n    [System.Runtime.InteropServices.Marshalling.VirtualMethodIndex(0)]\n    void Run();\n}\n";
        const string Other = "public partial interface IOther\n{\n    [Shop.VirtualMethodIndex(0)]\n    void Run();\n}\n";
        var use = new CSharpExtractor().Extract(new CodeFileInput("src/Use.cs", "class Use\n{\n    void Native(INative native) { _ = native.Held.Made; }\n\n    void Other(IOther other) { _ = other.Held.Made; }\n}\n"));
        var bound = AffectedTree.BoundExtracts(("src/Marks.cs", Marks), ("src/Native.cs", Native), ("src/Other.cs", Other));

        IReadOnlyList<string> Signed(FileExtract native, FileExtract other)
            => [.. CodeGraphLinker.Link([new CodeGraphFile("src/Native.cs", CSharpExtractor.Name, native), new CodeGraphFile("src/Other.cs", CSharpExtractor.Name, other), new CodeGraphFile("src/Use.cs", CSharpExtractor.Name, use)], TreeRoots.Any)
                .Signs.Where(sign => sign.Value.Contains(CodeGraphLimit.Generator, StringComparer.Ordinal)).Select(sign => sign.Key).Order(StringComparer.Ordinal)];

        Assert.True(bound["src/Native.cs"].Bound);
        Assert.Equal(["csharp:Use.Native(INative)"], Signed(bound["src/Native.cs"], bound["src/Other.cs"]));
        Assert.Equal(
            ["csharp:Use.Native(INative)", "csharp:Use.Other(IOther)"],
            Signed(new CSharpExtractor().Extract(new CodeFileInput("src/Native.cs", Native)), new CSharpExtractor().Extract(new CodeFileInput("src/Other.cs", Other))));
    }

    /// <summary>
    /// A C# name reaches only what the code its file's project compiles against declares: its own project's, and that of each
    /// project it references at any remove - never a project's that references it. Where a project says it compiles against what
    /// is not seen - an assembly by its path, a project no file of the tree is - which code that is, is not told, so the name reaches
    /// any project's.
    /// </summary>
    [Fact]
    public void ACSharpName_ReachesOnlyTheCodeItsProjectCompilesAgainst_ButWhereThatIsNotTold()
    {
        const string Use = """
            namespace app;

            static class Shared { public static void Run() { } }

            class Use { void Go() { Helper.Run(); } }
            """;
        const string Helper = """
            namespace app;

            static class Helper { public static void Run() { } }

            class Check { void Go() { Shared.Run(); } }
            """;
        const string Tests = """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup><ProjectReference Include="../../src/Core/Core.csproj" /></ItemGroup>
            </Project>
            """;

        static IEnumerable<(string From, string To)> Calls(string core)
            => NpmExtractorTests.Link(("src/Core/Core.csproj", core), ("src/Core/Use.cs", Use), ("tests/Tests/Tests.csproj", Tests), ("tests/Tests/Helper.cs", Helper))
                .Edges.Where(edge => edge.Kind == CodeEdgeKinds.Calls && edge.To.EndsWith(".Run()", StringComparison.Ordinal))
                .Select(edge => (edge.From, edge.To))
                .OrderBy(edge => edge.From, StringComparer.Ordinal);

        Assert.Equal([("csharp:app.Check.Go()", "csharp:app.Shared.Run()")], Calls("<Project Sdk=\"Microsoft.NET.Sdk\" />"));

        (string, string)[] both = [("csharp:app.Check.Go()", "csharp:app.Shared.Run()"), ("csharp:app.Use.Go()", "csharp:app.Helper.Run()")];
        Assert.Equal(both, Calls("""
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup><Reference Include="Lib" HintPath="../lib/Lib.dll" /></ItemGroup>
            </Project>
            """));
        Assert.Equal(both, Calls("""
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup><ProjectReference Include="../Gone/Gone.csproj" /></ItemGroup>
            </Project>
            """));
    }

    /// <summary>
    /// A C# type in no namespace is in the global one, which every file of the code its project compiles against is written
    /// in: a name of it written alone, from any namespace, is bound to it, exact. A type in a namespace the code is neither in
    /// nor imports is bound to nothing - a doubt at the code that writes its name, never a link - and one of a project the
    /// code's own does not compile against is none of what it may name, a doubt's or a link's.
    /// </summary>
    [Fact]
    public void ACSharpTypeInNoNamespace_IsNamedFromEveryFileItsProjectCompiles_AndOneInANamespaceNotImportedIsADoubt()
    {
        var linked = NpmExtractorTests.Link(
            ("src/Core/Core.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />\n"),
            ("src/Core/Cart.cs", "public class Cart { }\n"),
            ("src/Core/Hidden.cs", "namespace Far { public class Hidden { } }\n"),
            ("src/Core/Use.cs", "namespace app;\n\nclass Use\n{\n    object Make() => new Cart();\n\n    object Other() => new Hidden();\n\n    object Away() => new Lone();\n}\n"),
            ("src/Other/Other.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />\n"),
            ("src/Other/Lone.cs", "public class Lone { }\n"));

        Assert.Equal(
            [("csharp:app.Use.Make()", "csharp:Cart", CodeConfidences.Exact), ("csharp:app.Use.Other()", "csharp:Far.Hidden", CodeConfidences.Doubted)],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Instantiates).Select(edge => (edge.From, edge.To, edge.Confidence)).OrderBy(edge => edge.From, StringComparer.Ordinal));
    }

    /// <summary>
    /// A C# file read under build units beside a graph (<see cref="CodeFileInput.Units"/>) - a side of a change, read by its text
    /// alone - names only what the units it sees declare (<see cref="FileExtract.Sees"/>): of two assemblies each declaring one
    /// full name, a side of the one sees its own alone, a link as sure as one of its own project's; one that sees both has
    /// both, candidates, as one that may see any does; and a name only a unit it does not see declares is a doubt at the code
    /// naming each - never a link, and never nothing. Each is the call's alone: the one name before its dot qualifies it, and is
    /// no use of the type of its own. Red where a side links what its units do not see: a side of one assembly reaches the
    /// other's, whose change then reaches its tests.
    /// </summary>
    [Fact]
    public void ACSharpSideReadUnderItsAssemblies_NamesOnlyWhatTheAssembliesItSeesDeclare_AndWhatOnlyAnotherDeclaresIsADoubt()
    {
        const string Prices = "public static class Prices\n{\n    public static int Of() => 1;\n}\n";

        static CodeGraphFile Read(string path, string text, IReadOnlyList<string> units, IReadOnlyList<string>? sees)
            => new(path, "csharp", new CSharpExtractor().Extract(new CodeFileInput(path, text) { Units = units }) with { Sees = sees });

        static string Goes(string type) => $"public static class {type}\n{{\n    public static int Go() => Prices.Of();\n}}\n";

        var linked = Link(
            Read("src/Retail/Prices.cs", Prices, ["Retail"], null),
            Read("src/Wholesale/Prices.cs", Prices, ["Wholesale"], null),
            Read("src/Retail/Checkout.cs", Goes("Checkout"), ["Retail"], ["Retail"]),
            Read("src/Outlet/Outlet.cs", Goes("Outlet"), ["Outlet"], ["Outlet"]),
            Read("src/Mall/Mall.cs", Goes("Mall"), ["Mall"], ["Mall", "Retail", "Wholesale"]),
            Read("src/Loose.cs", Goes("Loose"), [], null));

        IEnumerable<(string To, string Kind, string Confidence)> From(string from)
            => linked.Edges.Where(edge => edge.From == from && edge.Kind is CodeEdgeKinds.Calls or CodeEdgeKinds.Uses)
                .Select(edge => (edge.To, edge.Kind, edge.Confidence))
                .Distinct()
                .OrderBy(edge => edge.To, StringComparer.Ordinal);

        (string, string, string)[] Both(string confidence)
            => [("csharp:/Retail/Prices.Of()", CodeEdgeKinds.Calls, confidence), ("csharp:/Wholesale/Prices.Of()", CodeEdgeKinds.Calls, confidence)];

        var own = From("csharp:/Retail/Checkout.Go()").ToList();
        Assert.Equal([("csharp:/Retail/Prices.Of()", CodeEdgeKinds.Calls)], own.Select(edge => (edge.To, edge.Kind)));
        Assert.All(own, edge => Assert.DoesNotContain(edge.Confidence, new[] { CodeConfidences.Candidates, CodeConfidences.Doubted }));
        Assert.Equal(Both(CodeConfidences.Doubted), From("csharp:/Outlet/Outlet.Go()"));
        Assert.Equal(Both(CodeConfidences.Candidates), From("csharp:/Mall/Mall.Go()"));
        Assert.Equal(Both(CodeConfidences.Candidates), From("csharp:Loose.Go()"));
    }

    /// <summary>
    /// A type named only to read its constants through it - fixed where they are declared, the type's alone - is named for
    /// nothing a change of the type does: the code reads each constant, an edge to it, and none to the type. A type named to
    /// read a static field or to call a static method through it is named so, an edge to it beside the member's - in one
    /// expression with a constant's read too, each chain on its own.
    /// </summary>
    [Fact]
    public void ATypeNamedOnlyForItsConstants_IsNoEdge_AndOneNamedForAStaticMemberIs()
    {
        var linked = NpmExtractorTests.Link(
            ("src/Core/Core.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />\n"),
            ("src/Core/Runtime.cs", "namespace Shop.Rules;\n\npublic sealed class Runtime\n{\n    public const string Mask = \"mask\";\n\n    public static readonly string Shared = \"shared\";\n\n    public static string Name() => \"name\";\n}\n"),
            ("src/Core/Search.cs", "namespace Shop.Web;\n\npublic sealed class Search\n{\n    public const string Mask = Rules.Runtime.Mask;\n\n    public static readonly string Shared = Shop.Rules.Runtime.Shared;\n\n    public string Both() => Shop.Rules.Runtime.Mask + Shop.Rules.Runtime.Name();\n}\n"));

        Assert.Equal(
            [
                ("csharp:Shop.Web.Search.Both()", "csharp:Shop.Rules.Runtime", CodeEdgeKinds.Uses),
                ("csharp:Shop.Web.Search.Both()", "csharp:Shop.Rules.Runtime.Mask", CodeEdgeKinds.Uses),
                ("csharp:Shop.Web.Search.Both()", "csharp:Shop.Rules.Runtime.Name()", CodeEdgeKinds.Calls),
                ("csharp:Shop.Web.Search.Mask", "csharp:Shop.Rules.Runtime.Mask", CodeEdgeKinds.Uses),
                ("csharp:Shop.Web.Search.Shared", "csharp:Shop.Rules.Runtime", CodeEdgeKinds.Uses),
                ("csharp:Shop.Web.Search.Shared", "csharp:Shop.Rules.Runtime.Shared", CodeEdgeKinds.Uses),
            ],
            linked.Edges.Where(edge => edge.From.StartsWith("csharp:Shop.Web.Search.", StringComparison.Ordinal) && edge.To.StartsWith("csharp:Shop.Rules.Runtime", StringComparison.Ordinal))
                .Select(edge => (edge.From, edge.To, edge.Kind))
                .Distinct()
                .OrderBy(edge => edge.From, StringComparer.Ordinal)
                .ThenBy(edge => edge.To, StringComparer.Ordinal)
                .ThenBy(edge => edge.Kind, StringComparer.Ordinal));
    }

    /// <summary>
    /// A C# member private to its type - or in a type private to its own - is named only from code written in that type, any
    /// part of it in any file, or in a type declared in it; and a constructor is never a member of a value, so no call made on
    /// one reaches it, through the value's type or by its name - on a value of no said type, a lambda's parameter, which
    /// reaches a member of any type by its name.
    /// </summary>
    [Fact]
    public void APrivateMember_IsNamedFromItsTypeAlone_AndAConstructorIsNoValuesMember()
    {
        const string Box = """
            namespace app;

            class Box
            {
                private int Count;

                public Box() { }

                class Inner { int Read(Box box) => box.Count; }

                private class Hidden { public int Size; }

                int Look(Hidden hidden) => hidden.Size;
            }

            class Other
            {
                int Read(Box box) => box.Count;

                int Peek(Box.Hidden hidden) => hidden.Size;

                void Make(Box box) { box.Box(); }
            }

            class Shelf { public void Box() { } }
            """;
        const string First = """
            namespace app;

            partial class Pair { private int Held; }
            """;
        const string Second = """
            namespace app;

            partial class Pair { int Read() => Held; }

            class Use { void Go() { Each(item => item.Box()); } static void Each(System.Action<Shelf> act) { } }
            """;

        var linked = NpmExtractorTests.Link(("src/App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />"), ("src/App/Box.cs", Box), ("src/App/First.cs", First), ("src/App/Second.cs", Second));

        Assert.Equal(
            [("csharp:app.Box.Inner.Read(Box)", "csharp:app.Box.Count"), ("csharp:app.Box.Look(Hidden)", "csharp:app.Box.Hidden.Size"), ("csharp:app.Pair.Read()", "csharp:app.Pair.Held")],
            linked.Edges.Where(edge => edge.Kind != CodeEdgeKinds.Contains && edge.To is "csharp:app.Box.Count" or "csharp:app.Pair.Held" or "csharp:app.Box.Hidden.Size").Select(edge => (edge.From, edge.To)).OrderBy(edge => edge.From, StringComparer.Ordinal));
        Assert.DoesNotContain(linked.Edges, edge => edge.From == "csharp:app.Other.Make(Box)" && edge.Kind == CodeEdgeKinds.Calls);
        Assert.Equal(
            ["csharp:app.Shelf.Box()"],
            linked.Edges.Where(edge => edge.From == "csharp:app.Use.Go().<lambda1>" && edge.Kind == CodeEdgeKinds.Calls && edge.To.EndsWith(".Box()", StringComparison.Ordinal)).Select(edge => edge.To));
    }

    /// <summary>
    /// A member of a value of a type none of the repository's files declares is the repository's only as its type allows: of a
    /// type the language gives - a string - none; of its root type, what overrides one of its members; of any other, what
    /// a type the repository builds on it by that name declares to answer for it - never a member of a type built on another
    /// type of none of its files, which says nothing of being built on the value's; of one whose type the code does not
    /// write - what a call of a type of no file's member returns - none.
    /// </summary>
    [Fact]
    public void AValuesMemberOfNoFilesType_IsOnlyWhatItsTypeAllows()
    {
        const string Text = """
            using System;
            using System.IO;

            namespace app;

            class Log : Stream { public override long Length => 0; public override string ToString() => ""; }

            class Note : IDisposable { public int Count => 0; public void Dispose() { } }

            class Use
            {
                void Go(string text, object any, Stream stream, Missing other)
                {
                    _ = text.Length;
                    _ = any.ToString();
                    _ = stream.Length;
                    _ = other.Count;
                    _ = Path.GetTempPath().Length;
                }
            }
            """;

        static int Line(string written) => Text.Split('\n').ToList().FindIndex(line => line.Contains(written, StringComparison.Ordinal)) + 1;

        Assert.Equal(
            [("csharp:app.Log.ToString()", Line("any.ToString()")), ("csharp:app.Log.Length", Line("stream.Length"))],
            NpmExtractorTests.Link(("src/App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />"), ("src/App/Use.cs", Text))
                .Edges.Where(edge => edge.From == "csharp:app.Use.Go(string,object,Stream,Missing)" && edge.To.StartsWith("csharp:app.", StringComparison.Ordinal))
                .Select(edge => (edge.To, edge.Line))
                .OrderBy(edge => edge.Line));
    }

    /// <summary>
    /// What a type may hold unseen is asked anew once its bases are found: a base written as a type nested in it asks that while no base is known, and what overrides a member of a type of no file's, declared
    /// two types down from it, is found all the same.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("class Built : Log.Part { }")]
    public void WhatATypeMayHoldUnseen_IsAskedAnewOnceItsBasesAreFound(string asking)
    {
        var text = $$"""
            using System.IO;

            namespace app;

            {{asking}}

            class Middle : Stream { }

            class Log : Middle { public override long Length => 0; }

            class Use
            {
                void Go(Stream stream) { _ = stream.Length; }
            }
            """;

        Assert.Contains(
            NpmExtractorTests.Link(("src/App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />"), ("src/App/Use.cs", text)).Edges,
            edge => edge is { From: "csharp:app.Use.Go(Stream)", To: "csharp:app.Log.Length" });
    }

    /// <summary>
    /// A member of a value of a type none of the repository's files declares, in a file whose reader does not bind a value's
    /// members as C# does - TypeScript's - is found by its name: the reader vouches for no type of what such a value holds,
    /// which may be any of the repository's, so it is never nothing.
    /// </summary>
    [Fact]
    public void AMemberOfAValueOfNoFilesType_WhereTheReaderVouchesForNoType_IsFoundByItsName()
    {
        const string Text = """
            import { Request } from 'express';

            export class Card {
              name = '';
            }

            export function go(req: Request) {
              return req.body.name;
            }
            """;

        Assert.Equal(
            [("typescript:src/app.ts.go", 8)],
            NpmExtractorTests.Link(("src/app.ts", Text)).Edges.Where(edge => edge is { To: "typescript:src/app.ts.Card.name", Kind: CodeEdgeKinds.Uses }).Select(edge => (edge.From, edge.Line)));
    }

    /// <summary>
    /// A chain is stepped a link at a time, each once: the use of each name and the call on its end read the links before
    /// them once, a second statement that writes the same chain from the same declaration steps none of it again, and
    /// another declaration that writes it steps it for itself - three links twice, counted. A chain read again from its
    /// first name for each reference made on it, or kept for each reference rather than for what it says, steps more.
    /// </summary>
    [Fact]
    public void ASharedPrefix_IsResolvedOnce()
    {
        var linked = Link(File("use.t",
            [
                Type("app.H"), Value("app.H.a", "A"), Type("app.A"), Value("app.A.b", "B"), Type("app.B"), Value("app.B.c", "C"),
                Type("app.C"), Member("app.C.Run", 0), Member("app.C.Stop", 0),
                Type("app.Use"), Value("app.Use.head", "H"), Member("app.Use.Go", 0), Member("app.Use.Other", 0),
            ],
            [.. ChainStatement("app.Use.Go", 1, 0, "Run"), .. ChainStatement("app.Use.Go", 2, 4, "Stop"), .. ChainStatement("app.Use.Other", 3, 8, "Run")],
            [Open("app")]));

        Assert.Equal(6, linked.ChainLinks);
        Assert.Equal(
            [
                ("t:app.Use.Go", "t:app.A.b", CodeEdgeKinds.Uses, 1), ("t:app.Use.Go", "t:app.A.b", CodeEdgeKinds.Uses, 2),
                ("t:app.Use.Go", "t:app.B.c", CodeEdgeKinds.Uses, 1), ("t:app.Use.Go", "t:app.B.c", CodeEdgeKinds.Uses, 2),
                ("t:app.Use.Go", "t:app.C.Run", CodeEdgeKinds.Calls, 1), ("t:app.Use.Go", "t:app.C.Stop", CodeEdgeKinds.Calls, 2),
                ("t:app.Use.Go", "t:app.H.a", CodeEdgeKinds.Uses, 1), ("t:app.Use.Go", "t:app.H.a", CodeEdgeKinds.Uses, 2),
                ("t:app.Use.Other", "t:app.A.b", CodeEdgeKinds.Uses, 3), ("t:app.Use.Other", "t:app.B.c", CodeEdgeKinds.Uses, 3),
                ("t:app.Use.Other", "t:app.C.Run", CodeEdgeKinds.Calls, 3), ("t:app.Use.Other", "t:app.H.a", CodeEdgeKinds.Uses, 3),
            ],
            linked.Edges.Where(edge => edge.Kind is CodeEdgeKinds.Uses or CodeEdgeKinds.Calls && edge.Confidence == CodeConfidences.Exact).Select(edge => (edge.From, edge.To, edge.Kind, edge.Line)));
        Assert.Empty(linked.External);
    }

    /// <summary>
    /// A chain of ten thousand names written as links, none a value - a type's whole qualified name, a name before each -
    /// is looked for a link at a time, the chain before each name carried as that one's and never written out: the call on
    /// its end is the type's method, exact, and what the link keeps of the keys it read grows with the names, not with the
    /// square of them, in work linear in the links (each frame of the chain's walk a counted step,
    /// <see cref="LinearWork.Holds"/>). A link whose chain was looked for by its names written out keeps each of the ten
    /// thousand chains' text.
    /// </summary>
    [Fact]
    public void ANamedChainOfTenThousandLinks_IsLookedForALinkAtATime_ItsNamesNeverWrittenOut()
    {
        static (CodeGraphLinked Linked, string Deepest) Chained(int links)
        {
            var names = Enumerable.Range(0, links + 1).Select(at => $"N{at}").ToList();
            var deepest = string.Join('.', names);
            var references = new List<ExtractReference> { new("t:Go", CodeEdgeKinds.Uses, names[1], 1) { Qualifier = Named(names[0]) } };

            for (var at = 2; at <= links; at++)
            {
                references.Add(new ExtractReference("t:Go", CodeEdgeKinds.Uses, names[at], 1) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Named) { Link = at - 2 } });
            }

            references.Add(Call("Go", "Run", 0, new ExtractQualifier(CodeQualifierKinds.Named) { Link = links - 1 }));

            return (Link(File("deep.t", [Type(deepest), Member($"{deepest}.Run", 0)]), File("use.t", [Member("Go", 0)], references)), deepest);
        }

        LinearWork.Holds(links => () => Chained(links).Linked.Edges.Count(edge => edge.Kind == CodeEdgeKinds.Calls), 500, "a named chain of links");

        const int Links = 10_000;
        var (linked, deepest) = Chained(Links);

        Assert.Equal([new CodeEdge("t:Go", $"t:{deepest}.Run", CodeEdgeKinds.Calls, 1, CodeConfidences.Exact)], linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Calls));
        Assert.InRange(linked.Memory!.Keys.Characters, deepest.Length, 20L * deepest.Length);
    }

    /// <summary>
    /// What a file imported makes visible through the files it exports is walked once for the name it is asked for, and
    /// kept: a thousand calls of an extension two thousand exports away, each from a declaration of its own, walk the two
    /// thousand files once, and each finds the extension. A walk made for each call visits them a thousand times.
    /// </summary>
    [Fact]
    public void WhatAnImportExposes_IsWalkedOnceForAName_HoweverManyCallsAskIt()
    {
        const int Depth = 2_000;
        const int Calls = 1_000;

        var linked = Linked(
        [
            .. Enumerable.Range(0, Depth).Select(at => File($"f{at}.t", [], imports: [Import(CodeImportForms.Relative, $"f{at + 1}.t") with { Export = true }])),
            File($"f{Depth}.t", [Type("lib.Ext"), Member("lib.Ext.Shout", 0) with { Extends = "app.Thing" }], scopes: [Open("lib")]),
            File("app.t",
                [Type("app.Thing"), .. Enumerable.Range(0, Calls).Select(at => Member($"app.Thing.Go{at}", 0) with { Parent = "t:app.Thing" })],
                [.. Enumerable.Range(0, Calls).Select(at => Call($"app.Thing.Go{at}", "Shout", 0, new ExtractQualifier(CodeQualifierKinds.This)))],
                [Open("app")],
                [Import(CodeImportForms.Relative, "f0.t")]),
        ]);

        Assert.Equal(
            Enumerable.Range(0, Calls).Select(at => ($"t:app.Thing.Go{at}", CodeConfidences.Unique)).OrderBy(edge => edge.Item1, StringComparer.Ordinal),
            linked.Edges.Where(edge => edge is { Kind: CodeEdgeKinds.Calls, To: "t:lib.Ext.Shout" }).Select(edge => (edge.From, edge.Confidence)).OrderBy(edge => edge.From, StringComparer.Ordinal));
        Assert.Equal(Depth + 1, linked.ExposedFiles);
    }

    /// <summary>
    /// A link made again finds again each reference made through a chain's link that a change moved - the use of each name
    /// after it and the call on its end, which read it through the links before them - and none before it: the value whose
    /// type changed is the second name's, so the use of the first name keeps what it found. A reference that kept only the
    /// keys it read itself would keep the call on the type it named before.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_FindsAgainWhatReadAMovedLinkOfAChain()
    {
        static CodeGraphFile Types(string typeOfB) => File("types.t",
            [
                Type("app.A"), Value("app.A.b", typeOfB), Type("app.B"), Value("app.B.c", "C"), Type("app.D"), Value("app.D.c", "E"),
                Type("app.C"), Member("app.C.Run", 0), Type("app.E"), Member("app.E.Run", 0),
            ],
            scopes: [Open("app")]);

        var use = File("use.t",
            [Type("app.H"), Value("app.H.a", "A"), Type("app.Use"), Value("app.Use.head", "H"), Member("app.Use.Go", 0)],
            [.. ChainStatement("app.Use.Go", 1, 0, "Run")],
            [Open("app")]);

        var again = Again([use, Types("B")], [use, Types("D")]);

        EdgeAssert.Held(Edge("t:app.Use.Go", "t:app.D.c", CodeEdgeKinds.Uses, CodeConfidences.Exact), again);
        EdgeAssert.Held(Edge("t:app.Use.Go", "t:app.E.Run", CodeEdgeKinds.Calls, CodeConfidences.Exact), again);
        Assert.Equal(3, again.References);
    }

    /// <summary>
    /// A base named through the bases of the type that names it, forty levels up: each type inherits the type nested in
    /// the one the type before it inherits - T2 inherits T1.N, which T1's base T0 declares - so each level's base is known
    /// only once the level before it is, and the forty-first type's base is found in the forty-first round of the bases.
    /// Two passes of the bases found the second level's and none past it.
    /// </summary>
    [Fact]
    public void ABaseFortyLevelsUp_IsResolved()
    {
        static string Nested(int depth) => "app.T0" + string.Concat(Enumerable.Repeat(".N", depth));

        var linked = Link(File("deep.t",
            [.. Enumerable.Range(0, 41).Select(depth => Type(Nested(depth))), .. Enumerable.Range(1, 41).Select(level => Type($"app.T{level}"))],
            [
                Ref("app.T1", CodeEdgeKinds.Inherits, "T0"),
                .. Enumerable.Range(2, 40).Select(level => Ref($"app.T{level}", CodeEdgeKinds.Inherits, "N") with { Line = level, Qualifier = Named($"T{level - 1}") }),
            ],
            [Open("app")]));

        Assert.Equal(
            [.. Enumerable.Range(1, 41).Select(level => ($"t:app.T{level}", $"t:{Nested(level - 1)}", CodeConfidences.Exact)).OrderBy(edge => edge.Item1, StringComparer.Ordinal)],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Inherits).Select(edge => (edge.From, edge.To, edge.Confidence)).OrderBy(edge => edge.From, StringComparer.Ordinal));
        Assert.Empty(linked.External);
    }

    /// <summary>
    /// Rounds of the bases that come round end at the revisit: a nested type's base is found through the bases of the type
    /// it is nested in, and that type's base through the nested type's, so each round undoes what the one before found,
    /// until a round finds the bases a round before it found, which no further round leaves - and the link ends there, as
    /// that round found them. Two types that inherit each other end alike, a call through them to a name neither holds
    /// counted external. A loop of rounds that ended only where a round found what the one before did would not end.
    /// </summary>
    [Fact]
    public void ACyclicHierarchy_EndsAtTheRevisit()
    {
        var linked = Link(File("ring.t",
            [
                Type("app.N"), Type("app.N.K"), Type("app.N.K.N"), Type("app.Outer"), Type("app.Outer.C"),
                Type("app.A"), Member("app.A.Go", 0) with { Parent = "t:app.A" }, Type("app.B"),
            ],
            [
                Ref("app.Outer.C", CodeEdgeKinds.Inherits, "N"),
                Ref("app.Outer", CodeEdgeKinds.Inherits, "K") with { Line = 2, Qualifier = Named("app.Outer.C") },
                Ref("app.A", CodeEdgeKinds.Inherits, "B") with { Line = 3 },
                Ref("app.B", CodeEdgeKinds.Inherits, "A") with { Line = 4 },
                Call("app.A.Go", "Missing", 0, new ExtractQualifier(CodeQualifierKinds.This)) with { Line = 5 },
            ],
            [Open("app")]));

        // The rounds: C : N, then Outer : N.K through it, then C : N.K.N through Outer's, then Outer : none through C's,
        // then C : N again - the first round's bases, where the link ends.
        Assert.Equal(
            [("t:app.A", "t:app.B"), ("t:app.B", "t:app.A"), ("t:app.Outer.C", "t:app.N")],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Inherits).Select(edge => (edge.From, edge.To)).OrderBy(edge => edge.From, StringComparer.Ordinal));
        Assert.Equal(1, linked.External["t:app.Outer"]);
        Assert.Equal(1, linked.External["t:app.A.Go"]);
    }

    /// <summary>
    /// Exports twenty thousand files deep are followed on the walk's own stack, in a child given a small stack: an import
    /// of the first file sees what the last one declares, through its prefix. A walk that recursed once an export would
    /// overflow it, and end the child.
    /// </summary>
    [Fact]
    public async Task ExportsTwentyThousandFilesDeep_AreFollowedOnTheWalksOwnStack()
        => Assert.Equal(new ChildRunAnswer(0, $"t:Run {CodeConfidences.Exact}", ""), await ChildRun.MethodAsync(typeof(CodeGraphLinkerTests), nameof(TwentyThousandExports), TestContext.Current.CancellationToken));

    /// <summary>The child of <see cref="ExportsTwentyThousandFilesDeep_AreFollowedOnTheWalksOwnStack"/>: what the call through the first file's prefix found, and how sure.</summary>
    internal static string TwentyThousandExports() => SmallStack.Run(() =>
    {
        var linked = Linked(
        [
            .. Enumerable.Range(0, 20_000).Select(at => File($"f{at}.t", [], imports: [Import(CodeImportForms.Relative, $"f{at + 1}.t") with { Export = true }])),
            File("f20000.t", [Member("Run", 0)]),
            File("use.t", [Member("Go", 0)], [Call("Go", "Run", 0, Prefix("p"))], imports: [Import(CodeImportForms.Relative, "f0.t") with { Prefix = "p" }]),
        ]);

        return string.Join(' ', linked.Edges.Where(edge => edge is { From: "t:Go", Kind: CodeEdgeKinds.Calls }).Select(edge => $"{edge.To} {edge.Confidence}"));
    });

    /// <summary>
    /// The references a reader writes for <c>head.a.b.c.call()</c> in <paramref name="from"/> on <paramref name="line"/>,
    /// its first at <paramref name="first"/> among its file's: a use of each name after the first - the first qualified by
    /// <c>head</c>, each next a link to the use before it - and the call, a link to the last.
    /// </summary>
    private static IEnumerable<ExtractReference> ChainStatement(string from, int line, int first, string call) =>
    [
        new ExtractReference($"t:{from}", CodeEdgeKinds.Uses, "a", line) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Value, "head") },
        new ExtractReference($"t:{from}", CodeEdgeKinds.Uses, "b", line) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Value) { Link = first } },
        new ExtractReference($"t:{from}", CodeEdgeKinds.Uses, "c", line) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Value) { Link = first + 1 } },
        Call(from, call, 0, new ExtractQualifier(CodeQualifierKinds.Value) { Link = first + 2 }) with { Line = line },
    ];

    /// <summary>
    /// A call on a value of no type the code says reaches a member its type holds alone as the code it is made in binds a value's
    /// members (<see cref="FileExtract.InstancesByValueAt"/>): in a file whose parts bind apart - a Razor file's C# beside the
    /// markup around it and a script it holds - the C#'s call reaches no static member, as C# binds it, and the markup's and the
    /// script's find it by its name alone, a doubt.
    /// </summary>
    [Fact]
    public void ACallOnAValue_ReachesAMemberItsTypeHoldsAlone_AsThePartOfTheFileItIsMadeInBinds()
    {
        var onValue = new ExtractQualifier(CodeQualifierKinds.Value);
        var page = EmbeddedCode.Merged(
            new FileExtract([Type("Page")]) { References = [Call("Page", "Run", 0, onValue)] },
            [
                new FileExtract([Member("Page.Code", 0)]) { References = [Call("Page.Code", "Run", 0, onValue)], InstancesByValue = true },
                new FileExtract([Member("Page.Script", 0)]) { References = [Call("Page.Script", "Run", 0, onValue)] },
            ]);

        var linked = CodeGraphLinker.Link(
        [
            new CodeGraphFile("page.t", "t", page),
            File("card.t", [Type("Card"), Member("Card.Run", 0) with { Parent = "t:Card", Modifiers = [CodeModifiers.Static] }]),
        ], TreeRoots.Any);

        Assert.Equal(
            [("t:Page", CodeConfidences.Doubted), ("t:Page.Script", CodeConfidences.Doubted)],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Calls && edge.To == "t:Card.Run").Select(edge => (edge.From, edge.Confidence)).OrderBy(edge => edge.From, StringComparer.Ordinal));
    }

    /// <summary>
    /// References that may each be any of the declarations a name has are one edge each to one node standing for those
    /// declarations (<see cref="CodeCandidateSet"/>), and that node one edge to each of them, made once: n references of a
    /// name m declarations share are n + m edges, never n x m - one string of each id, shared by every edge that names it -
    /// and a test's calls of them are one <c>tests</c> edge to the set of <c>tests</c> of the same members.
    /// </summary>
    [Fact]
    public void ReferencesLeftCandidates_AreOneEdgeEachToOneSetOfThem_NeverOneToEachCandidate()
    {
        const int Declared = 7;
        const int Callers = 11;

        var linked = CodeGraphLinker.Link(
        [
            File("a.t", [.. Enumerable.Range(0, Declared).SelectMany(at => new[] { Type($"app.T{at}"), Member($"app.T{at}.Save", 0) })], scopes: [Open("app")]),
            File("b.t",
                [Type("use.U"), .. Enumerable.Range(0, Callers).Select(at => Member($"use.U.Go{at}", 0)), Member("use.U.Checks", 0) with { Test = true }],
                [.. Enumerable.Range(0, Callers).Select(at => Call($"use.U.Go{at}", "Save", 0, new ExtractQualifier(CodeQualifierKinds.Value))), Call("use.U.Checks", "Save", 0, new ExtractQualifier(CodeQualifierKinds.Value))],
                [Open("use")]),
        ], TreeRoots.Any);

        List<string> saves = [.. Enumerable.Range(0, Declared).Select(at => $"t:app.T{at}.Save").Order(StringComparer.Ordinal)];
        var calls = CodeCandidateSet.IdOf(CodeEdgeKinds.Calls, saves);
        var tests = CodeCandidateSet.IdOf(CodeEdgeKinds.Tests, saves);

        static List<CodeEdge> Ordered(IEnumerable<CodeEdge> edges) => [.. edges.OrderBy(edge => edge.From, StringComparer.Ordinal).ThenBy(edge => edge.To, StringComparer.Ordinal)];

        Assert.Equal(
            Ordered([
                .. Enumerable.Range(0, Callers).Select(at => $"t:use.U.Go{at}").Append("t:use.U.Checks").Select(from => new CodeEdge(from, calls, CodeEdgeKinds.Calls, 1, CodeConfidences.Doubted)),
                .. saves.Select(save => new CodeEdge(calls, save, CodeEdgeKinds.Calls, 0, CodeConfidences.Exact)),
            ]),
            Ordered(linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Calls)));
        Assert.Equal(
            Ordered([new CodeEdge("t:use.U.Checks", tests, CodeEdgeKinds.Tests, 1, CodeConfidences.Doubted), .. saves.Select(save => new CodeEdge(tests, save, CodeEdgeKinds.Tests, 0, CodeConfidences.Exact))]),
            Ordered(linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Tests)));
        Assert.Equal([calls, tests], linked.Symbols.Where(symbol => symbol.Kind == CodeNodeKinds.Candidates).Select(symbol => symbol.Id).Order(StringComparer.Ordinal));
        Assert.All(linked.Symbols.Where(symbol => symbol.Kind == CodeNodeKinds.Candidates), symbol => Assert.Empty(symbol.Paths));

        // Each id is one string, however many edges name it.
        var ends = linked.Edges.SelectMany(edge => new[] { edge.From, edge.To }).ToList();
        Assert.Equal(ends.Distinct(StringComparer.Ordinal).Count(), ends.Distinct(ReferenceEqualityComparer.Instance).Count());
    }

    /// <summary>
    /// The keys' join makes its doubts one node alike: each place code reads a document of several keys and binds none of
    /// them is one <c>uses</c> edge, <c>doubted</c>, to the set of those keys - n places reading a document of m keys are
    /// n + m edges, never n x m.
    /// </summary>
    [Fact]
    public void TheKeysJoin_DoubtsOneSetOfADocumentsKeys_NeverAnEdgeToEach()
    {
        const int Keys = 5;
        const int Places = 6;

        var linked = CodeGraphLinker.Link(
        [
            new CodeGraphFile("d.json", "json", new FileExtract([.. Enumerable.Range(0, Keys).Select(at => new ExtractNode($"json:d.json#k{at}", CodeNodeKinds.Member, $"k{at}", $"k{at}", at + 1, at + 1, $"k{at}") { SubKind = CodeSubKinds.Key })])),
            new CodeGraphFile("reader.c", "c", new FileExtract([new ExtractNode("c:Read", CodeNodeKinds.Member, "Read", "Read", 1, Places, "Read")])
            {
                Literals = LiteralRow.Table([.. Enumerable.Range(0, Places).Select(at => new LiteralRow("d.json", at + 1, "c:Read"))]),
            }),
        ], TreeRoots.Any);

        List<string> keys = [.. Enumerable.Range(0, Keys).Select(at => $"json:d.json#k{at}").Order(StringComparer.Ordinal)];
        var set = CodeCandidateSet.IdOf(CodeEdgeKinds.Uses, keys);
        var uses = linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Uses).ToList();

        Assert.Equal(Places + Keys, uses.Count);
        Assert.Equal(Places, uses.Count(edge => edge.From == "c:Read" && edge.To == set && edge.Confidence == CodeConfidences.Doubted));
        Assert.Equal(keys, uses.Where(edge => edge.From == set).Select(edge => edge.To).Order(StringComparer.Ordinal));
        Assert.Equal([set], linked.Symbols.Where(symbol => symbol.Kind == CodeNodeKinds.Candidates).Select(symbol => symbol.Id));
    }
    /// <summary>
    /// Each id is one string in a link, whichever way an edge comes to name it - a declaration's own, the type a member is
    /// declared in - and a link made from another names each id the other named by the other's very string - a
    /// declaration's, a file's, a set of candidates' - whether an edge is kept from it or found again, so what it keeps of
    /// the one before costs no id's text twice.
    /// </summary>
    [Fact]
    public void ALinkMadeAgain_NamesEachIdTheLinkBeforeNamed_ByThatLinksOwnString()
    {
        var saves = File("a.t", [Type("app.T0"), Member("app.T0.Save", 0) with { Parent = QualifiedName.Of("t:app.T0") }, Type("app.T1"), Member("app.T1.Save", 0) with { Parent = QualifiedName.Of("t:app.T1") }], scopes: [Open("app")]);
        var kept = File("c.t", [Type("use.U"), Member("use.U.Go", 0)], [Call("use.U.Go", "Save", 0, new ExtractQualifier(CodeQualifierKinds.Value))], [Open("use")]);
        CodeGraphFile Again() => File("b.t", [Type("use.V"), Member("use.V.Run", 0)], [Call("use.V.Run", "Save", 0, new ExtractQualifier(CodeQualifierKinds.Value))], [Open("use")]);

        var before = CodeGraphLinker.Link([saves, Again(), kept], TreeRoots.Any);
        var after = CodeGraphLinker.Relink(before, [saves, Again(), kept], TreeRoots.Any);

        static IEnumerable<string> Ids(CodeGraphLinked linked) => linked.Edges.SelectMany(edge => new[] { edge.From, edge.To }).Concat(linked.Symbols.Select(symbol => symbol.Id));

        var written = Ids(before).Distinct(StringComparer.Ordinal).ToDictionary(id => id, StringComparer.Ordinal);
        Assert.Equal(written.Count, Ids(before).Distinct(ReferenceEqualityComparer.Instance).Count());
        EdgeAssert.Held(new CodeEdge("t:app.T0", "t:app.T0.Save", CodeEdgeKinds.Contains, 1, CodeConfidences.Exact), before);
        var set = CodeCandidateSet.IdOf(CodeEdgeKinds.Calls, ["t:app.T0.Save", "t:app.T1.Save"]);
        Assert.Equal(
            [new CodeEdge("t:use.U.Go", set, CodeEdgeKinds.Calls, 1, CodeConfidences.Doubted), new CodeEdge("t:use.V.Run", set, CodeEdgeKinds.Calls, 1, CodeConfidences.Doubted)],
            after.Edges.Where(edge => edge.To == set).OrderBy(edge => edge.From, StringComparer.Ordinal));
        Assert.Empty(Ids(after).Where(id => !ReferenceEquals(written.GetValueOrDefault(id, id), id)).Distinct(StringComparer.Ordinal));
        Assert.Equal(written.Count, Ids(after).Distinct(StringComparer.Ordinal).Count());

        // And it is the whole link in its sets too: of the same members, of one more where a declaration joins them, and of
        // none where one leaves two.
        var three = File("a.t", [.. saves.Extract!.Nodes, Type("app.T2"), Member("app.T2.Save", 0) with { Parent = QualifiedName.Of("t:app.T2") }], scopes: [Open("app")]);
        var one = File("a.t", [Type("app.T0"), Member("app.T0.Save", 0) with { Parent = QualifiedName.Of("t:app.T0") }], scopes: [Open("app")]);

        Assert.Equal(
            [$"set {CodeCandidateSet.IdOf(CodeEdgeKinds.Calls, ["t:app.T0.Save", "t:app.T1.Save", "t:app.T2.Save"])} in []"],
            Sets(MadeAgain(after, [three, Again(), kept])).Where(line => line.StartsWith("set ", StringComparison.Ordinal)));
        Assert.Empty(Sets(MadeAgain(MadeAgain(after, [three, Again(), kept]), [one, Again(), kept])));
        MadeAgain(after, [saves, Again(), kept]);
    }

    /// <summary>
    /// A card counts each node that calls a declaration, or that it calls, once, whichever ways reach it - an edge of its
    /// own, a set of candidates (<see cref="CodeCandidateSet"/>), two sets that both hold it - and counts through each set
    /// once a view: the cards of as many methods of one name as calls of it, each of the methods and each of the callers,
    /// take work linear in the two together (each step counted, by <see cref="LinearWork.Holds"/>), never the two multiplied.
    /// </summary>
    [Fact]
    public void ACardsCallersAndCallees_AreEachNodeOnce_CountedThroughEachSetOnce()
    {
        var value = new ExtractQualifier(CodeQualifierKinds.Value);
        var queries = CodebaseAffectedTests.QueriesOf(
        [
            File("a.t", [Type("app.T0"), Member("app.T0.Save", 0) with { MaxArity = 1 }, Type("app.T1"), Member("app.T1.Save", 0), Type("app.T2"), Member("app.T2.Save", 1)], scopes: [Open("app")]),
            File("b.t",
                [Type("use.U"), Member("use.U.Go", 0), Member("use.U.Run", 0)],
                [Call("use.U.Go", "Save", 0, value), Call("use.U.Go", "Save", 1, value) with { Line = 2 }, Call("use.U.Run", "Save", 0, value), Call("use.U.Run", "Go", 0)],
                [Open("use")]),
        ]);

        // Go may call T0.Save through two sets and Run through one of them: two callers. Go may call all three methods,
        // through two sets that share T0.Save; Run the two of one set, and Go.
        Assert.True(queries.IsCandidates(CodeCandidateSet.IdOf(CodeEdgeKinds.Calls, ["t:app.T0.Save", "t:app.T1.Save"])));
        Assert.True(queries.IsCandidates(CodeCandidateSet.IdOf(CodeEdgeKinds.Calls, ["t:app.T0.Save", "t:app.T2.Save"])));
        Assert.Equal(
            [(2, 0), (2, 0), (1, 0), (1, 3), (0, 3)],
            new[] { "t:app.T0.Save", "t:app.T1.Save", "t:app.T2.Save", "t:use.U.Go", "t:use.U.Run" }.Select(id => (queries.Card(id).Callers, queries.Card(id).Callees)));

        static CodebaseGraphQueries Made(int many)
            => CodebaseAffectedTests.QueriesOf(
            [
                File("a.t", [.. Enumerable.Range(0, many).SelectMany(at => new[] { Type($"app.T{at}"), Member($"app.T{at}.Save", 0) })], scopes: [Open("app")]),
                File("b.t", [Type("use.U"), .. Enumerable.Range(0, many).Select(at => Member($"use.U.Go{at}", 0))], [.. Enumerable.Range(0, many).Select(at => Call($"use.U.Go{at}", "Save", 0, new ExtractQualifier(CodeQualifierKinds.Value)))], [Open("use")]),
            ]);

        const int Many = 20;
        var made = Made(Many);

        Assert.Equal((Many, 0), (made.Card("t:app.T0.Save").Callers, made.Card("t:app.T0.Save").Callees));
        Assert.Equal((0, Many), (made.Card("t:use.U.Go0").Callers, made.Card("t:use.U.Go0").Callees));
        LinearWork.Holds(
            size =>
            {
                var cards = Made(size);
                return () =>
                {
                    for (var at = 0; at < size; at++)
                    {
                        Assert.Equal((size, 0), (cards.Card($"t:app.T{at}.Save").Callers, cards.Card($"t:app.T{at}.Save").Callees));
                        Assert.Equal((0, size), (cards.Card($"t:use.U.Go{at}").Callers, cards.Card($"t:use.U.Go{at}").Callees));
                    }
                };
            },
            Many,
            "the cards of as many methods of one name as calls of it");

        // A function that calls as many names two methods share each as names one method has: each of its own callees
        // looked up once in what its sets reach together, gathered once - never each against each set.
        static CodebaseGraphQueries Wide(int many)
            => CodebaseAffectedTests.QueriesOf(
            [
                File("a.t", [Type("app.P"), Type("app.Q"), Type("app.R"), .. Enumerable.Range(0, many).SelectMany(at => new[] { Member($"app.P.N{at}", 0), Member($"app.Q.N{at}", 0), Member($"app.R.M{at}", 0) })], scopes: [Open("app")]),
                File("b.t", [Type("use.U"), Member("use.U.Go", 0)], [.. Enumerable.Range(0, many).SelectMany(at => new[] { Call("use.U.Go", $"N{at}", 0, new ExtractQualifier(CodeQualifierKinds.Value)), Call("use.U.Go", $"M{at}", 0, new ExtractQualifier(CodeQualifierKinds.Value)) })], [Open("use")]),
            ]);

        var wide = Wide(Many);
        Assert.True(wide.IsCandidates(CodeCandidateSet.IdOf(CodeEdgeKinds.Calls, ["t:app.P.N0", "t:app.Q.N0"])));
        Assert.Equal((0, 3 * Many), (wide.Card("t:use.U.Go").Callers, wide.Card("t:use.U.Go").Callees));
        Assert.Equal((1, 0), (wide.Card("t:app.R.M0").Callers, wide.Card("t:app.R.M0").Callees));
        LinearWork.Holds(
            size =>
            {
                var calls = Wide(size);
                return () => Assert.Equal(3 * size, calls.Card("t:use.U.Go").Callees);
            },
            Many,
            "the card of a function that calls as many names two methods share as names one method has");

        // As many functions, each calling a name as many methods have and a name of its own two methods share: each card
        // counts the hot set's ends whole and goes through its own small one alone - never the hot set's ends for each.
        static CodebaseGraphQueries Hot(int many)
            => CodebaseAffectedTests.QueriesOf(
            [
                File("a.t", [Type("app.Q"), Type("app.R"), .. Enumerable.Range(0, many).SelectMany(at => new[] { Type($"app.P{at}"), Member($"app.P{at}.Get", 0), Member($"app.Q.N{at}", 0), Member($"app.R.N{at}", 0) })], scopes: [Open("app")]),
                File("b.t", [Type("use.U"), .. Enumerable.Range(0, many).Select(at => Member($"use.U.F{at}", 0))], [.. Enumerable.Range(0, many).SelectMany(at => new[] { Call($"use.U.F{at}", "Get", 0, new ExtractQualifier(CodeQualifierKinds.Value)), Call($"use.U.F{at}", $"N{at}", 0, new ExtractQualifier(CodeQualifierKinds.Value)) })], [Open("use")]),
            ]);

        var hot = Hot(Many);
        Assert.True(hot.IsCandidates(CodeCandidateSet.IdOf(CodeEdgeKinds.Calls, ["t:app.Q.N0", "t:app.R.N0"])));
        Assert.Equal((0, Many + 2), (hot.Card("t:use.U.F0").Callers, hot.Card("t:use.U.F0").Callees));
        Assert.Equal((Many, 0), (hot.Card("t:app.P0.Get").Callers, hot.Card("t:app.P0.Get").Callees));
        LinearWork.Holds(
            size =>
            {
                var calls = Hot(size);
                return () =>
                {
                    for (var at = 0; at < size; at++)
                    {
                        Assert.Equal(size + 2, calls.Card($"t:use.U.F{at}").Callees);
                    }
                };
            },
            Many,
            "the cards of as many functions each calling a name as many methods have and one two methods share");
    }

    /// <summary>
    /// A set of candidates stands in an edge of a kind a reference may ask for, or a test's, and in no other: the one rule
    /// of its kinds.
    /// </summary>
    [Fact]
    public void ASetOfCandidates_StandsInAReferencesKindOrATestsAlone()
    {
        Assert.Equal(
            [CodeEdgeKinds.Inherits, CodeEdgeKinds.Implements, CodeEdgeKinds.MixesIn, CodeEdgeKinds.Overrides, CodeEdgeKinds.Calls, CodeEdgeKinds.Instantiates, CodeEdgeKinds.References, CodeEdgeKinds.Uses, CodeEdgeKinds.Spells, CodeEdgeKinds.Tests, CodeEdgeKinds.ProjectReference],
            CodeEdgeKinds.All.Where(CodeCandidateSet.MayStandIn));
        Assert.Equal(
            "A set of candidates stands in no edge of 'declares': only in one a reference may ask for, or a test's. (Parameter 'kind')",
            Assert.Throws<ArgumentException>(() => new CodeCandidateSet(CodeEdgeKinds.Declares, ["t:a.A", "t:b.A"])).Message);
    }

    /// <summary>
    /// A type built on a name several types have is bound to none of them, so a test one of those declares is run by that one and by no type
    /// built on the name; and asking each of as many such types whether it runs a test takes work linear in them (each step
    /// counted, by <see cref="LinearWork.Holds"/>), never each of the one name for each built on it.
    /// </summary>
    [Fact]
    public void ATypeBuiltOnASetOfCandidates_RunsNoTestOfAnyOfThem_ToldInWorkLinearInThem()
    {
        static CodebaseAffectedIndex Built(int many)
            => CodebaseAffectedTests.QueriesOf(
            [
                File("b.t", [.. Enumerable.Range(0, many).Select(at => Type($"b{at}.Base"))], scopes: [.. Enumerable.Range(0, many).Select(at => Open($"b{at}"))]),
                File("d.t", [.. Enumerable.Range(0, many).Select(at => Type($"D{at}"))], [.. Enumerable.Range(0, many).Select(at => Ref($"D{at}", CodeEdgeKinds.Inherits, "Base"))]),
            ]).Affecting;

        const int Many = 20;

        Assert.Equal(["t:b0.Base"], Built(Many).RunnersOf("t:b0.Base", new ExtractTest([])));
        LinearWork.Holds(
            many =>
            {
                var index = Built(many);
                return () => Assert.All(Enumerable.Range(0, many), at => Assert.False(index.RunsTests($"t:D{at}")));
            },
            Many,
            "as many types of one name as types built on it, each asked whether it runs a test");
    }

    /// <summary>
    /// A use of a macro whose name two macros share - one of them writing a framework's test - is a test by its macro
    /// through the set of the two (<see cref="CodeCandidateSet"/>): the set is gone through as a macro would be, and is
    /// never one of the macros its uses are made of.
    /// </summary>
    [Fact]
    public void AUseOfAMacroTwoShareTheNameOf_IsATestByItsMacro_ThroughTheirSet()
    {
        CodeGraphFile[] files =
        [
            File("a.h", [Member("a.TEST_X", 0) with { SubKind = "macro", Test = true }], scopes: [Open("a")]),
            File("b.h", [Member("b.TEST_X", 0) with { SubKind = "macro" }], scopes: [Open("b")]),
            File("u.t", [Type("use.U"), Member("use.U.Uses", 0) with { TestByMacro = true }], [Call("use.U.Uses", "TEST_X", 0, new ExtractQualifier(CodeQualifierKinds.Value))], [Open("use")]),
        ];

        var linked = CodeGraphLinker.Link(files, TreeRoots.Any);
        var set = CodeCandidateSet.IdOf(CodeEdgeKinds.Calls, ["t:a.TEST_X", "t:b.TEST_X"]);
        EdgeAssert.Held(new CodeEdge("t:use.U.Uses", set, CodeEdgeKinds.Calls, 1, CodeConfidences.Doubted), linked);

        var (tests, used) = CodeGraphLinker.TestsByMacro(files.SelectMany(file => file.Extract!.Nodes), linked.Edges);

        Assert.Equal(["t:use.U.Uses"], tests);
        Assert.Equal(["t:a.TEST_X"], used);
    }

    /// <summary>
    /// A name links by itself to a declaration of its own language, or of one its implementation shares names with alone -
    /// never across languages: an Angular component's <c>@Input()</c>, imported from a package, calls no C# member named
    /// <c>Input</c>.
    /// </summary>
    [Fact]
    public void AName_LinksByItselfWithinTheLanguagesThatShareNames_NeverAcrossLanguages()
    {
        const string Component = """
            import { Component, Input } from '@angular/core';

            export class LineComponent {
              @Input() line: string;
            }
            """;
        const string Keys = """
            public static class WorkflowKeys
            {
                public static string[] Input() => [];
            }
            """;

        var linked = Link(
            new CodeGraphFile("web/line.component.ts", "typescript", new TypeScriptExtractor().Extract(new CodeFileInput("web/line.component.ts", Component))),
            new CodeGraphFile("src/WorkflowKeys.cs", "csharp", new CSharpExtractor().Extract(new CodeFileInput("src/WorkflowKeys.cs", Keys))));

        Assert.Contains(linked.Symbols, symbol => symbol.Id == "csharp:WorkflowKeys.Input()");
        Assert.DoesNotContain(linked.Edges, edge => edge.From.StartsWith("typescript:", StringComparison.Ordinal) && edge.To.StartsWith("csharp:", StringComparison.Ordinal));
    }

    private static CodeGraphLinked Link(params CodeGraphFile[] files) => Linked(files);

    /// <summary>The link of <paramref name="files"/> as an answer of one hop reads it (<see cref="Stood"/>).</summary>
    private static CodeGraphLinked Linked(IReadOnlyList<CodeGraphFile> files, IReadOnlyList<string>? keyNaming = null) => Stood(CodeGraphLinker.Link(files, TreeRoots.Any, keyNaming));

    /// <summary>The id of the key of <paramref name="paths"/> the key at <paramref name="path"/> is inside - the longest whose path its own goes on from - none at the top.</summary>
    private static QualifiedName? HolderOf(string path, IReadOnlyList<string> paths, string prefix)
        => paths.Where(other => other.Length < path.Length && path.StartsWith(other, StringComparison.Ordinal) && path[other.Length] is '.' or '[')
            .MaxBy(other => other.Length) is { } holder ? QualifiedName.Of(prefix + holder) : null;

    /// <summary>
    /// <paramref name="linked"/> with each set of candidates read as an edge to each member - the edge into the set's kind,
    /// line and confidence - and the sets' own nodes and edges left out: what these tests say of what a reference reaches,
    /// whichever node the link stands its candidates for by.
    /// </summary>
    internal static CodeGraphLinked Stood(CodeGraphLinked linked)
    {
        var members = linked.Edges.Where(edge => CodeCandidateSet.IsId(edge.From)).ToLookup(edge => edge.From, edge => edge.To, StringComparer.Ordinal);

        return linked with
        {
            Symbols = [.. linked.Symbols.Where(symbol => symbol.Kind != CodeNodeKinds.Candidates)],
            Edges = [.. linked.Edges.Where(edge => !CodeCandidateSet.IsId(edge.From)).SelectMany(edge => CodeCandidateSet.IsId(edge.To) ? members[edge.To].Select(member => edge with { To = member }) : [edge])],
        };
    }

    private static CodeGraphFile File(string path, IReadOnlyList<ExtractNode> nodes, IReadOnlyList<ExtractReference>? references = null, IReadOnlyList<ExtractScope>? scopes = null, IReadOnlyList<ExtractImport>? imports = null)
        => new(path, "t", Extract(nodes) with { References = references ?? [], Scopes = scopes ?? [], Imports = imports ?? [] });

    private static FileExtract Extract(IReadOnlyList<ExtractNode> nodes) => new(nodes);

    private static ExtractScope Open(string name) => new(name, Open: true);

    /// <summary>A type of <paramref name="qualified"/> name, declared in the scope its name holds before its last part.</summary>
    private static ExtractNode Type(string qualified)
        => new($"t:{qualified}", CodeNodeKinds.Type, Last(qualified), qualified, 1, 1, qualified) { Scope = ScopeOf(qualified) };

    /// <summary>A member of <paramref name="qualified"/> name taking exactly <paramref name="arity"/> arguments, in the scope its name holds before its last part.</summary>
    private static ExtractNode Member(string qualified, int arity)
        => new($"t:{qualified}", CodeNodeKinds.Member, Last(qualified), qualified, 1, 1, qualified) { Scope = ScopeOf(qualified), MinArity = arity, MaxArity = arity };

    /// <summary>A value of <paramref name="qualified"/> name - a member no call takes arguments of - declared as <paramref name="type"/> where one is said.</summary>
    private static ExtractNode Value(string qualified, string? type)
        => new($"t:{qualified}", CodeNodeKinds.Member, Last(qualified), qualified, 1, 1, qualified) { Scope = ScopeOf(qualified), ValueType = type };

    private static ExtractReference Call(string from, string name, int arity, ExtractQualifier? qualifier = null)
        => new($"t:{from}", CodeEdgeKinds.Calls, name, 1) { Arity = arity, Qualifier = qualifier };

    private static ExtractReference Ref(string from, string kind, string name) => new($"t:{from}", kind, name, 1);

    private static ExtractQualifier Named(string name) => new(CodeQualifierKinds.Named, name);

    private static ExtractQualifier Prefix(string name) => new(CodeQualifierKinds.Prefix, name);

    private static ExtractImport Import(string form, string target) => new(form, target, 1);

    private static CodeEdge Edge(string from, string to, string kind, string confidence) => new(from, to, kind, 1, confidence);

    private static string Last(string qualified) => qualified[(qualified.LastIndexOf('.') + 1)..];

    private static QualifiedName? ScopeOf(string qualified) => qualified.LastIndexOf('.') is var dot and > 0 ? QualifiedName.Of(qualified[..dot]) : null;

    /// <summary>Symbols compared by all they hold.</summary>
    private sealed class SymbolComparer : IEqualityComparer<CodeGraphSymbol>
    {
        public static SymbolComparer Instance { get; } = new();

        public bool Equals(CodeGraphSymbol? x, CodeGraphSymbol? y)
            => x is not null && y is not null && x.Id == y.Id && x.Kind == y.Kind && x.Paths.SequenceEqual(y.Paths) && x.Set?.Id == y.Set?.Id
                && (x.Names?.Copied ?? []).SequenceEqual(y.Names?.Copied ?? []) && (x.Names?.Embedded ?? []).SequenceEqual(y.Names?.Embedded ?? []);

        public int GetHashCode(CodeGraphSymbol obj) => obj.Id.GetHashCode(StringComparison.Ordinal);
    }
}
