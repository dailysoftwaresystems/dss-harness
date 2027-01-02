using System.Collections.Frozen;
using System.Globalization;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The places the walk of what changes affect goes through (<see cref="CodebaseAffected"/>), and the steps of each: from
/// what changed to each member whose code holds a reference bound to it, and so on, to the tests. A place is a node and
/// what of it the changes reach: what depends on a type is another matter where only what makes it changed than where all
/// it declares did, what depends on a base's member another where an override of it changed than where it did itself, and
/// what depends on a file another where its text changed than where what loading it does did. So each node is gone through
/// once for each of those, and what each is gone on from by is one rule whatever led there. A step is a reference bound to
/// one declaration, or what a test framework, a build or the language itself is known to run - never what a value may be, a
/// name alone, nor one of several candidates (<see cref="CodebaseAffectedIndex.Sure"/>).
/// A place of what changed has the steps it had before and has no more (<see cref="GraphBefore.Steps"/>), so what a
/// change took out is gone through to another that one did, and to what is left.
/// </summary>
/// <param name="queries">The view walked.</param>
/// <param name="before">What the changes changed was before them.</param>
/// <param name="unread">What of the changes could not be read (<see cref="CodebaseAffectedLacks.Unread"/>).</param>
internal sealed class CodebaseAffectedPlaces(CodebaseGraphQueries queries, IReadOnlyList<GraphBefore> before, IReadOnlyList<GraphLacking> unread)
{
    // ---- What of a node a place is ----

    /// <summary>A member or a section as it is: what its own code does or says.</summary>
    public const string Declaration = "declaration";

    /// <summary>
    /// A field or a property its type's value is made with a value of, where only the rest of it changed - an attribute, an
    /// accessor (<see cref="GraphAffecting.Own"/>): what its <see cref="Declaration"/> is but what makes its type, which runs its
    /// initializer alone (<see cref="ExtractNode.Initialized"/>).
    /// </summary>
    public const string Own = "own";

    /// <summary>
    /// One definition of a function or a variable whose name several files each define, two programs' (<see cref="CodebaseAffectedDefinitions"/>),
    /// by the file that holds it and its id (<see cref="KeyOfDefinition"/>): what names it in its own file, and what is bound
    /// to any of them (<see cref="Either"/>). The node's <see cref="Declaration"/> is then all of them, which a change of
    /// what only declares the name is of.
    /// </summary>
    public const string Defined = "defined";

    /// <summary>
    /// What is every definition's alike of a function or a variable several files each define, by the name: first of all what
    /// names it from a file that defines none, for the program that file is built into says which it is bound to, and no file
    /// does. It is no node's, and each definition steps to it, so this is gone through once however many they are.
    /// </summary>
    public const string Either = "either";

    /// <summary>A type as what makes it, names it, is built on it and runs its tests finds it.</summary>
    public const string Type = "type";

    /// <summary>
    /// A type of a language whose compiler says what goes by its layout (<see cref="ICodeGraphExtractor.SaysMeasures"/>), as that finds it: what asks its size or an offset, gives its
    /// fields by their order or reads its bytes (<see cref="CodeEdgeKinds.Measures"/>), and each type that lies by it - one that holds it or is built on it - as
    /// this again. Never what only names it, points to one or names its fields.
    /// </summary>
    public const string Laid = "laid";

    /// <summary>
    /// A type as what makes a value of it says no constructor of: what a constructor of a file its compiler binds leads to
    /// besides what that compiler binds to it - each <c>new</c> and each constructor that chains to it is bound to the one it
    /// runs, so it is reached by that alone (<see cref="OfConstructed"/>).
    /// </summary>
    public const string Constructed = "constructed";

    /// <summary>
    /// A type as what makes a value of it, or of a type built on it, finds it: code that constructs it, or gives it as a type
    /// argument or a <c>typeof</c> to what makes one, and a test framework that makes it to run its tests - never code that only declares
    /// something of it, names a static member on it or gives it to what makes none. What a call no reference of the repository says comes to is reached here: a member that answers another
    /// in a type (<see cref="HalfOf"/>), and one that answers code outside the repository.
    /// </summary>
    public const string Making = "making";

    /// <summary>
    /// An interface or an alias as a compiler that makes code of it reads it (<see cref="CodebaseAffectedIndex.CompilesTypes"/>): what a change of
    /// a member of it leads to besides what names that member.
    /// </summary>
    public const string Compiled = "compiled";

    /// <summary>A type or a file with everything it declares.</summary>
    public const string Whole = "whole";

    /// <summary>A file with everything it declares and what loading it does, which every file that loads it meets.</summary>
    public const string Loaded = "loaded";

    /// <summary>The text of a file, or of any of a set of files.</summary>
    public const string Content = "content";

    /// <summary>A project that takes a file in: where it leads, and no further - what reads the file there is found by the name the project gives it.</summary>
    public const string Taken = "taken";

    /// <summary>A project as it is built.</summary>
    public const string Project = "project";

    /// <summary>
    /// A project something of which changed, asked only where a language's tool was lacking (<see cref="Lacked"/>):
    /// it leads to nothing but each project built on it (<see cref="CodebaseAffectedIndex.BuiltOn"/>), or that may be
    /// (<see cref="MayDepend"/>), at any remove, and, of one of them that is bound to nothing, to all its tests (<see cref="Every"/>).
    /// </summary>
    public const string Depended = "depended";

    /// <summary>
    /// Every project of a kind whose files do not tell the whole of what it is built on (<see cref="CodebaseAffectedIndex.Unseen"/>), by
    /// the kind's name: where each project something of which changed leads, as each of them may be built on it.
    /// </summary>
    public const string MayDepend = "mayDepend";

    /// <summary>The same of a project taken whole (<see cref="Every"/>), each of them taken whole as well.</summary>
    public const string EveryUnseen = "everyUnseen";

    /// <summary>
    /// A project taken whole, as it or one it is built on is bound to nothing and something of it, or of what it is built on,
    /// changed: every test of the files it is built of (<see cref="CodebaseAffectedIndex.FilesOfProject"/>), and each project built on it as whole.
    /// </summary>
    public const string Every = "every";

    /// <summary>
    /// A file that changed, or that imports one that did at any remove, asked only where a language's tool failed on a file alone
    /// (<see cref="CodebaseAffectedIndex.Failed"/>): it leads to nothing but each file that imports it, and, of one the tool failed on, to
    /// what may be reached through that (<see cref="Beyond"/>).
    /// </summary>
    public const string Imported = "imported";

    /// <summary>A file its language's tool failed on, or that imports one at any remove, where a change may be reached through that one: the tests of the file, and each file that imports it.</summary>
    public const string Beyond = "beyond";

    /// <summary>The tests below a folder, by its path.</summary>
    public const string Under = "under";

    /// <summary>
    /// The tests below a folder of a language a kind of project builds by standing above its files, by the kind's name, a
    /// space and the folder's path: a project's own there, where its items say nothing of which of its code is its own.
    /// </summary>
    public const string Tested = "tested";

    /// <summary>The files of a language below a folder, by the language's name, a space and the folder's path.</summary>
    public const string Below = "below";

    /// <summary>The tests a type, a file or the files of a set run.</summary>
    public const string Runs = "runs";

    /// <summary>A test as a type runs it, or as none does, by its order among those met (<see cref="RunOf"/>).</summary>
    public const string Run = "run";

    /// <summary>
    /// What a function makes to run where it is called - a test, a group (<see cref="CodebaseAffectedIndex.CalledIn"/>) - and
    /// what each function it calls makes so, by the function's id: a place of its own, so a function is gone through once
    /// however many groups, tests and files' tops call it, each of which steps to it alone (<see cref="CodebaseAffectedIndex.MakingCalled"/>).
    /// </summary>
    public const string Made = "made";

    /// <summary>
    /// A way by which what the code of a test file names has a say in what a variable of it is given as the file is loaded, by the file's
    /// path and the way's place (<see cref="FileExtract.Ways"/>): it leads to those it goes on by, and to the variables it comes to. It is no node's.
    /// </summary>
    public const string Way = "way";

    /// <summary>
    /// What a file with tests runs as it is loaded, by the file (<see cref="ICodeGraphExtractor.BodiesRun"/>): what it does there may stop the file from being loaded, which each of its tests
    /// meets alike, so one of them runs where none does by any other way (<see cref="RunFor"/>). It is no node's.
    /// </summary>
    public const string Load = "load";

    /// <summary>
    /// A member a call of which may come to another that answers for it - overrides it, or is what a call of it dispatches
    /// to: what calls, uses or names it, and the place of each member it answers for in turn and
    /// of its other halves, a call of which may come to the same. A member that answers for it steps to it as one half of
    /// its gate, the other its type's (<see cref="HalfOf"/>).
    /// </summary>
    public const string Dispatched = "dispatched";

    /// <summary>
    /// What is past a gate (<see cref="HalfOf"/>), by the gate's place: each place a walk is asked of that reaches both of
    /// its halves - a test that calls what its member answers for and makes a value of a type that declares it - as one walk
    /// over every gate it meets finds them (<see cref="CodebaseAffectedWalk.Gated"/>). It is no node's.
    /// </summary>
    public const string Admits = "admits";

    /// <summary>
    /// The kinds of place that are of no node and that every view holds, whatever it holds: what a walk's own folders, tests
    /// and languages are - the one list <see cref="NodeOf"/> and <see cref="IsHere"/> read.
    /// </summary>
    private static readonly FrozenSet<string> OfNoNode = new[] { Under, Tested, Below, MayDepend, EveryUnseen, Load }.ToFrozenSet(StringComparer.Ordinal);

    // ---- How a step no edge is leads from one place to another: what the one reached does to the one before ----

    /// <summary>It declares it, holds it, or is the project it is built with.</summary>
    private const string Holds = "holds";

    /// <summary>It is declared in it, or stands in it.</summary>
    private const string Held = "held";

    /// <summary>It is bound to nothing, and what changed is of it, or of what it is built on.</summary>
    private const string Lacks = "lacks";

    /// <summary>It is a file its language's tool failed on, and what changed is in it, or in what it imports.</summary>
    private const string Fails = "fails";

    /// <summary>It is a project something says is built on it (<see cref="CodebaseAffectedIndex.BuiltOn"/>).</summary>
    private const string BuildsOn = "buildsOn";

    /// <summary>It is a project that may be, as its files do not tell.</summary>
    private const string MayBuildOn = "mayBuildOn";

    /// <summary>It runs it with itself, though nothing calls it.</summary>
    private const string RunsIt = "runs";

    /// <summary>It is a test that runs again, which a mark taken off it had silenced (<see cref="ExtractNode.Only"/>).</summary>
    private const string Silenced = "silenced";

    /// <summary>It reads a variable that loading its file leaves another value in than it did (<see cref="ExtractNode.AtLoad"/>).</summary>
    private const string ReadsLoaded = "readsLoaded";

    /// <summary>It is a variable that what this says has a say in the value of, as its file is loaded (<see cref="Way"/>).</summary>
    private const string MadeOf = "madeOf";

    /// <summary>It is a test of the file this is run in as that is loaded (<see cref="Load"/>).</summary>
    private const string LoadsIt = "loadsIt";

    /// <summary>It is run by it.</summary>
    private const string RunBy = "runBy";

    /// <summary>It is the member whose code writes it, a lambda (<see cref="ExtractNode.Anonymous"/>).</summary>
    private const string Writes = "writes";

    /// <summary>It is a type a value of which lies in memory as this says, by a field of it (<see cref="ICodeGraphExtractor.LiesBy"/>).</summary>
    private const string Lies = "lies";

    /// <summary>It is a constant of an enumeration counted from one whose value this says (<see cref="ExtractNode.CountsOn"/>).</summary>
    private const string Counts = "counts";

    /// <summary>It is a project whose own code, which is no node of its own, reaches it (<see cref="FileExtract.SaidEdges"/>).</summary>
    private const string Compiles = "compiles";

    /// <summary>It declares a member a call of what that member answers for comes to on a value of it: the value's half of the member's gate (<see cref="HalfOf"/>).</summary>
    private const string Answers = "answers";

    /// <summary>It is what a member answers for, a call of which comes to that member on a value of a type that declares it: the call's half of the member's gate (<see cref="HalfOf"/>).</summary>
    private const string AnsweredBy = "answeredBy";

    /// <summary>It is past a gate: it reaches both of its halves (<see cref="Admits"/>).</summary>
    private const string PastGate = "pastGate";

    // ---- The edges each place is gone on from by ----

    private static readonly string[] Namers = [GraphRelations.Tests, GraphRelations.Callers, GraphRelations.Users, GraphRelations.References];
    /// <summary>
    /// What a member answers for: what it overrides, and what dispatches to it - a call of either comes to it only on a value
    /// of a type that holds it, which something made (<see cref="OfDeclaration"/>).
    /// </summary>
    private static readonly string[] Raisers = [GraphRelations.Overrides, GraphRelations.Dispatchers];
    private static readonly string[] OfFiles = [GraphRelations.Readers, GraphRelations.IncludedBy];

    /// <summary>What calls, uses, makes or names a node, its tests first: never what only writes its name (<see cref="CodeEdgeKinds.Spells"/>), which runs none of it.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Naming = [.. Namers.SelectMany(GraphRelations.Edges).Where(edge => edge.Kind != CodeEdgeKinds.Spells).Append((GraphSide.In, CodeEdgeKinds.Measures)).Distinct()];

    /// <summary>What goes by how a value of a type lies in memory.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Measuring = [(GraphSide.In, CodeEdgeKinds.Measures)];

    /// <summary>What a member answers for.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Raising = [.. Raisers.SelectMany(GraphRelations.Edges)];

    /// <summary>The other parts and the other half of a declaration.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Alike = [.. GraphRelations.Edges(GraphRelations.Parts), (GraphSide.Out, CodeEdgeKinds.Declares), (GraphSide.In, CodeEdgeKinds.Declares)];

    /// <summary>What is built on a node or answers for it, with the rest of its declaration.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Answering =
    [
        .. GraphRelations.Affected.Except(Namers).Except(Raisers).Except(OfFiles).Except([GraphRelations.Parts]).SelectMany(GraphRelations.Edges),
        .. Alike,
    ];

    /// <summary>What a type only generated code declares makes a value of it by: each constructor.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Constructors = [(GraphSide.Out, CodeEdgeKinds.Instantiates)];

    /// <summary>What calls a node.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Calling = [(GraphSide.In, CodeEdgeKinds.Calls)];

    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Readers = GraphRelations.Edges(GraphRelations.Readers);
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Compiling = [(GraphSide.In, CodeEdgeKinds.Uses), (GraphSide.In, CodeEdgeKinds.References), (GraphSide.In, CodeEdgeKinds.Inherits)];
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Importing = [(GraphSide.In, CodeEdgeKinds.Imports)];
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Including = [(GraphSide.Out, CodeEdgeKinds.Imports)];
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Called = [(GraphSide.Out, CodeEdgeKinds.Calls)];
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Taking = [(GraphSide.In, CodeEdgeKinds.Includes)];
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Takes = [(GraphSide.Out, CodeEdgeKinds.Includes)];
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Building = [(GraphSide.In, CodeEdgeKinds.ProjectReference)];
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Built = [(GraphSide.Out, CodeEdgeKinds.ProjectReference)];

    private readonly CodebaseAffectedIndex _index = queries.Affecting;

    private readonly Lazy<CodebaseAffectedLacks> _lacks = new(() => LacksOf(queries, before, unread));

    /// <summary>What languages' resolvers lacked of the view, of the sides the changes were compared by (<see cref="GraphBefore.Lacking"/>), and of the changed files that could not be read (<see cref="CodebaseAffectedLacks.Unread"/>).</summary>
    public CodebaseAffectedLacks Lacked => _lacks.Value;

    private static CodebaseAffectedLacks LacksOf(CodebaseGraphQueries queries, IReadOnlyList<GraphBefore> before, IReadOnlyList<GraphLacking> unread)
    {
        var sides = GraphLacking.Together(before.SelectMany(one => one.Lacking ?? []));

        return sides.Count + unread.Count == 0 ? queries.Affecting.Lacks : new CodebaseAffectedLacks(queries, queries.Affecting, [.. queries.Affecting.Lacking, .. sides, .. unread]);
    }

    private readonly ILookup<GraphAffecting, GraphWas> _was = before.SelectMany(was => was.Changes).ToLookup(was => was.Change);

    private readonly ILookup<string, GraphStep> _before = before
        .SelectMany(was => was.Steps)
        .SelectMany(from => from.Value.Select(step => (Place: from.Key, Step: step)))
        .ToLookup(from => from.Place, from => from.Step, StringComparer.Ordinal);

    private readonly Dictionary<string, IReadOnlyList<GraphStep>> _steps = new(StringComparer.Ordinal);

    /// <summary>What names each function or variable whose definitions were asked of, by the name (<see cref="NamersOf"/>).</summary>
    private readonly Dictionary<string, NamedBy> _namers = new(StringComparer.Ordinal);
    private readonly List<(string Test, string? Type)> _runs = [];

    /// <summary>What includes each file asked of within a declaration (<see cref="TakenIn"/>).</summary>
    private readonly Dictionary<string, (IReadOnlyList<(GraphStep Step, bool IsMember)> Within, bool Elsewhere, bool IsList)> _takenIn = new(StringComparer.Ordinal);

    /// <summary>Whether each file asked of links every making of a value (<see cref="SaysEachMaking"/>).</summary>
    private readonly Dictionary<string, bool> _saysMakings = new(StringComparer.Ordinal);

    /// <summary>The files with tests no compiler reads, by the language asked of (<see cref="Unread"/>).</summary>
    private readonly Dictionary<string, IReadOnlyList<string>> _unreadTests = new(StringComparer.Ordinal);

    /// <summary>What each include of a file asked of stands within (<see cref="HoldersIn"/>).</summary>
    private readonly Dictionary<string, (Dictionary<int, ExtractNode> Held, HashSet<int> Unheld)> _holders = new(StringComparer.Ordinal);

    /// <summary>The lines of each file asked of whose texts may be used where nothing is told (<see cref="IsNamed"/>).</summary>
    private readonly Dictionary<string, HashSet<int>> _untold = new(StringComparer.Ordinal);

    /// <summary>What lies as a type written within its declaration does, by the file and the type's name with where it stands (<see cref="WrittenWith"/>).</summary>
    private readonly Dictionary<string, ILookup<(string Name, char By, string In), string>> _writtenWith = new(StringComparer.Ordinal);

    /// <summary>Whether code may ask how a value of each type asked of lies (<see cref="ICodeGraphExtractor.IsLaidOut"/>), by any part of it.</summary>
    private readonly Dictionary<string, bool> _laidOut = new(StringComparer.Ordinal);

    /// <summary>The constants counted from each one of a file that says a value, by the file and that one's id (<see cref="CountedFrom"/>).</summary>
    private readonly Dictionary<string, ILookup<string, string>> _countedFrom = new(StringComparer.Ordinal);

    /// <summary>What each file asked of includes, at any remove, itself among it, by id (<see cref="IsOfItsOwnMacro"/>).</summary>
    private readonly Dictionary<string, HashSet<string>> _includes = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Test, string? Type), int> _runOrders = [];

    /// <summary>Whether a part of each member asked of is declared in a type (<see cref="IsOfAType"/>).</summary>
    private readonly Dictionary<string, bool> _ofTypes = new(StringComparer.Ordinal);

    /// <summary>The place of <paramref name="of"/> as <paramref name="as"/> says, as a walk names it.</summary>
    /// <param name="as">What of it the place is.</param>
    /// <param name="of">A node's id, or what else that says it is by.</param>
    public static string Key(string @as, string of) => $"{@as} {of}";

    /// <summary>What <paramref name="place"/> is and what it is of, as <see cref="Key"/> puts them together.</summary>
    /// <param name="place">A place, as a walk names it.</param>
    public static (string As, string Of) Parsed(string place)
    {
        var space = place.IndexOf(' ', StringComparison.Ordinal);
        return (place[..space], place[(space + 1)..]);
    }

    /// <summary>Every place the node <paramref name="id"/> may be, the tests it is run as left out; none for what the view does not hold.</summary>
    /// <param name="id">A node's id.</param>
    public IEnumerable<string> Of(string id)
    {
        if (_index.Definitions.SeveralOf(id) is { } several)
        {
            return Work.Each(several.Of.Values.SelectMany(held => held).Where(one => one.Id == id))
                .Select(one => KeyOfDefinition(one.Path, id))
                .Append(Key(Either, several.Name))
                .Append(Key(Declaration, id));
        }

        string[] places = queries.KindOfNode(id) switch
        {
            CodeNodeKinds.Type => [Type, Constructed, Making, Compiled, Whole, Runs],
            CodeNodeKinds.Member when IsInitialized(id) => [Declaration, Own],
            CodeNodeKinds.Member or CodeNodeKinds.Section => [Declaration],
            CodeNodeKinds.Generated => queries.GeneratedType(id) is not null ? [Declaration, Constructed, Making, Runs] : [Declaration],
            CodeNodeKinds.File => [Loaded, Whole, Content, Runs],
            CodeNodeKinds.Project => [Project, Taken],
            CodeNodeKinds.Files => [Content, Runs],
            _ => [],
        };

        return Work.Each(places).Select(place => Key(place, id));
    }

    /// <summary>The place of the definition of the node <paramref name="id"/> in the file at <paramref name="path"/> (<see cref="Defined"/>).</summary>
    /// <param name="path">The file, relative to the tree with forward separators.</param>
    /// <param name="id">The definition's id.</param>
    public static string KeyOfDefinition(string path, string id) => Key(Defined, $"{path}\0{id}");

    /// <summary>What <paramref name="place"/> is of, by id, and the file that holds it where it is one definition of several (<see cref="Defined"/>); null of any other place, whose files the view tells by the id.</summary>
    /// <param name="place">A place, as a walk names it.</param>
    public static (string Id, string? Path) DefinitionAt(string place)
        => Parsed(place) is (Defined, var of) && of.IndexOf('\0', StringComparison.Ordinal) is >= 0 and var at ? (of[(at + 1)..], of[..at]) : (Parsed(place).Of, null);

    /// <summary>What <paramref name="place"/> is of, by id.</summary>
    /// <param name="place">A place, as a walk names it.</param>
    public static string IdOf(string place) => DefinitionAt(place).Id;

    /// <summary>
    /// <paramref name="place"/>, of the view <paramref name="then"/> is of, as this one names it: a function one file defined
    /// is that file's where several do now, and one of several is the function's where its file alone does. Any other is itself.
    /// </summary>
    /// <param name="place">A place of the view before.</param>
    /// <param name="then">The places of the view before.</param>
    public string Named(string place, CodebaseAffectedPlaces then)
    {
        var (@as, _) = Parsed(place);
        var (id, path) = DefinitionAt(place);

        switch (@as)
        {
            case Defined:
                return _index.Definitions.Of(id) is { } now && (now.Several || (now.Of.Count > 0 && !now.Of.ContainsKey(path!))) ? place : Key(Declaration, id);

            case Declaration when _index.Definitions.SeveralOf(id) is { } several && then._index.Definitions.Of(id) is { Several: false, Of: var held }
                && held.Keys.FirstOrDefault() is { } one && several.Holds(one, id):
                return KeyOfDefinition(one, id);

            default:
                return place;
        }
    }

    /// <summary>The test a place of <see cref="Run"/> is of, and the type that runs it: null where none does.</summary>
    /// <param name="of">Its order, as the place says it.</param>
    public (string Test, string? Type) RunOf(string of) => _runs[int.Parse(of, NumberStyles.None, CultureInfo.InvariantCulture)];

    /// <summary>
    /// The node <paramref name="place"/> is of, by id; null where it is of none, or of a set (<see cref="CodeFileSet.IsId"/>), which no
    /// answer lists - told by its id, so a set a change took a member from, which the view after it holds no more, is no
    /// node either.
    /// </summary>
    /// <param name="place">A place, as a walk names it.</param>
    public string? NodeOf(string place) => Parsed(place) switch
    {
        var (@as, _) when OfNoNode.Contains(@as) => null,
        (Made or Admits or Either or Way, _) => null,
        (Run, var of) => RunOf(of).Test,
        (Defined, _) => IdOf(place),
        var (_, of) => CodeFileSet.IsId(of) ? null : of,
    };

    /// <summary>
    /// Each step of <paramref name="place"/>, once: told the first time it is asked, each step told a counted one
    /// (<see cref="Work.Each{T}"/>), and the same each time after.
    /// </summary>
    /// <param name="place">A place, as a walk names it.</param>
    public IReadOnlyList<GraphStep> Steps(string place)
        => _steps.TryGetValue(place, out var known) ? known : _steps[place] = [.. Work.Each(Onward(place).Concat(_before[place].Where(IsHere))).Distinct()];

    /// <summary>
    /// Has <see cref="Load"/> of the file at <paramref name="path"/> lead to the first of its tests as they stand in it, of those <paramref name="isListed"/> says a runner may be told to run, one that surely runs before one whose code says it may not (<see cref="ExtractNode.Skips"/>), one with a name before one without; whether it has one.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="isListed">Whether a place is a test's that may be run.</param>
    public bool RunFor(string path, Func<string, bool> isListed)
    {
        var file = CodeGraphIds.FileId(path);
        var skipping = new Dictionary<string, bool>(StringComparer.Ordinal);
        var first = Walks.Walk.Visit([Key(Runs, file)], place => place, place => Steps(place).Select(step => step.To).Where(to => Parsed(to).As is Runs or Run), comparer: StringComparer.Ordinal)
            .Where(isListed)
            .MinBy(place => queries.PartsOf(NodeOf(place)!).Where(part => part.Path == path).Select(part => (MaySkip(part.Node), part.Node.Listed?.Name is null, part.Node.Start)).DefaultIfEmpty((true, true, int.MaxValue)).Min());

        // Itself, or what holds it.
        bool MaySkip(ExtractNode test)
        {
            if (test.Skips || test.Parent is not { } parent)
            {
                return test.Skips;
            }

            var holder = parent.Whole();
            return skipping.TryGetValue(holder, out var known) ? known : skipping[holder] = queries.PartIn(holder, path) is { } part && MaySkip(part.Node);
        }

        if (first is not null)
        {
            _steps[Key(Load, file)] = [Step(first, LoadsIt)];
        }

        return first is not null;
    }

    /// <summary>The step to what the file at <paramref name="path"/> runs as it is loaded (<see cref="Load"/>), where <paramref name="node"/> of it runs then and the file has tests: a group of them, and, where its language runs those then, a type's body and a variable of its or of the file's top.</summary>
    private IEnumerable<GraphStep> OfLoad(string path, ExtractNode node)
        => (node is { Test: true, SubKind: "testGroup" }
                || (ReaderOf(path)?.BodiesRun == true && (node.Kind == CodeNodeKinds.Type || (node.Kind == CodeNodeKinds.Member && ExtractMembers.IsVariable(node) && (node.Parent is not { } parent || queries.KindOfNode(parent.Whole()) != CodeNodeKinds.Member)))))
            && _index.HasTests(path) ? [Step(Key(Load, CodeGraphIds.FileId(path)), Holds)] : [];

    /// <summary>What <paramref name="change"/> changed was before it, once for each time it was asked what that was; none where it never was.</summary>
    /// <param name="change">A change.</param>
    public IEnumerable<GraphWas> Was(GraphAffecting change) => _was[change];

    /// <summary>
    /// How the place a step leads to stands to <paramref name="from"/>, as a clause that follows its name: what its edge
    /// says (<see cref="CodebaseContextPack.Phrase"/>), and what it does of a step no edge is.
    /// </summary>
    /// <param name="step">The step.</param>
    /// <param name="from">How an answer names the node it is from.</param>
    public static string Said(GraphStep step, string from) => step.Kind switch
    {
        Holds => $"holds {from}",
        Held => $"is in {from}",
        RunsIt => $"runs {from} with it",
        RunBy => $"is run by {from}",
        ReadsLoaded => $"reads a variable that loading the file leaves another value in, by what {from} did there or does",
        LoadsIt => $"is a test of the file, which runs {from} as it is loaded",
        MadeOf => $"is given a value as its file is loaded that {from} has a say in",
        Silenced => $"runs again: a mark to run alone, taken off {from} or what holds it, had silenced it",
        BuildsOn => $"is built on {from}",
        MayBuildOn => $"may be built on {from}, as its project files do not tell the whole of what it is built on",
        Lacks => $"is bound to nothing here, so what of it reaches {from} is not known",
        Fails => $"is a file its language's tool failed on, so what of it reaches {from} is not known",
        Answers => $"declares {from}, which a call of what it answers for comes to on a value of it",
        AnsweredBy => $"is answered by {from}, which a call of it comes to on a value of a type that declares {from}",
        PastGate => $"calls what {from} answers for and makes a value of a type that declares {from}, itself or by what it runs",
        Writes => $"writes {from}, a lambda of its code",
        Compiles => $"compiles generated code that reaches {from}",
        Lies => $"holds a field that lies in memory as {from} says",
        Counts => $"is counted from a constant whose value {from} says",
        _ => CodebaseContextPack.Phrase(step, from),
    };

    private IEnumerable<GraphStep> Onward(string place)
    {
        var (@as, of) = Parsed(place);

        return @as switch
        {
            Declaration => OfDeclaration(of),
            Defined when DefinitionAt(place) is (var id, { } path) => OfDefinition(path, id),
            Either => NamersOf(of) is { } either ? either.Free : [],
            Own => OfDeclaration(of, own: true),
            Type => OfType(of),
            Laid => OfLaid(of),
            Constructed => OfConstructed(of),
            Making => OfMaking(of),
            Compiled => OfCompiled(of),
            Whole => OfWhole(of),
            Loaded => OfLoaded(of),
            Content => OfContent(of),
            Project => OfProject(of),
            Depended => OfBuiltOn(of, MayDepend, DependedAt),
            MayDepend => _index.Unseen(of).Select(project => Step(DependedAt(project), MayBuildOn)),
            EveryUnseen => _index.Unseen(of).Select(project => Step(Key(Every, project), MayBuildOn)),
            Every => OfEvery(of),
            Imported => (CodeGraphIds.PathOf(of) is { } file && _index.Failed.Contains(file) ? [Step(Key(Beyond, of), Fails)] : Enumerable.Empty<GraphStep>())
                .Concat(Follow(of, Importing, step => Key(Imported, step.To))),
            Beyond => Follow(of, Importing, step => Key(Beyond, step.To)).Prepend(Step(Key(Runs, of), Held)),
            Under => OfFolder(of),
            Tested when Parsed(of) is var (what, by) => OfTested(what, by),
            Below when Parsed(of) is var (what, by) => OfLanguage(what, by),
            Runs => OfRuns(of),
            Dispatched => OfDispatched(of),
            Way => OfWay(of),
            Made => _index.MadeBy(of).Select(Does).OfType<string>().Select(made => Step(made, Held))
                .Concat(_index.MakingCalled(of).Select(function => Step(Key(Made, function), Held))),
            _ => [],
        };
    }

    // ---- The steps of each place ----

    /// <summary>The steps of <paramref name="change"/>, once each, each told a counted step (<see cref="Work.Each{T}"/>).</summary>
    /// <param name="change">A change.</param>
    public IReadOnlyList<GraphStep> Began(GraphAffecting change) => [.. Work.Each(OfChange(change)).Distinct()];

    /// <summary>
    /// What <paramref name="change"/> begins at besides (<see cref="Began"/>) where a language's tool was lacking: each project the
    /// file is of, whole where that project is bound to nothing (<see cref="Every"/>), else as what is built on it may be
    /// (<see cref="Depended"/>) - but one of code no implementation reads that only stands above the file (<see cref="CodebaseAffectedIndex.MayBuildOf"/>). Nothing where none was, for a change whose own file did not change, and for a document's.
    /// </summary>
    /// <param name="change">A change.</param>
    public IEnumerable<GraphStep> BeganLacked(GraphAffecting change)
        => Lacked.Lacking.Count == 0 || change.Rebound || !_index.IsBuiltOf(change.Path) ? []
            : _index.ProjectsOf(change.Path).Where(project => _index.MayBuildOf(project, change.Path)).Select(project => Lacked.IsLacked(project) ? Step(Key(Every, project), Lacks) : Step(Key(Depended, project), Holds));

    /// <summary>
    /// What <paramref name="change"/> begins at besides (<see cref="Began"/>) where a language's tool failed on a file alone: the file changed, as what
    /// imports it finds it (<see cref="Imported"/>). Nothing where none failed, and for a change whose own file did not change.
    /// </summary>
    /// <param name="change">A change.</param>
    public IEnumerable<GraphStep> BeganFailed(GraphAffecting change)
        => _index.Failed.Count > 0 && !change.Rebound && CodeGraphIds.FileId(change.Path) is var file && queries.Holds(file) ? [Step(Key(Imported, file), Holds)] : [];

    /// <summary>The step to every test the tree holds: those below its root (<see cref="Under"/>), as each test's that is in no project.</summary>
    public static GraphStep OfEveryTest() => Step(Key(Under, string.Empty), Holds);

    /// <summary>
    /// What a change begins at. A declaration changed or added is it: a type by its own head alone, so what makes, names or is
    /// built on it, and none of the members it declares, each a change of its own where it is one - only what makes it, where
    /// only its primary constructor changed (<see cref="GraphAffecting.Making"/>), what goes by how it lies, where only that did (<see cref="GraphAffecting.Layout"/>), and what prints it, where only the order of a
    /// record's values did (<see cref="GraphAffecting.Printed"/>); a member as what its own code does, which
    /// of a value's field or property its type is made with is what makes that type too (<see cref="ExtractNode.Initialized"/>), unless only the rest of the member changed
    /// (<see cref="GraphAffecting.Own"/>). A change that names none is one of what loading the
    /// file does, for its other code is what it does outside its declarations. The file's text is
    /// changed by each but one of what a reference binds to (<see cref="GraphAffecting.Rebound"/>), and a file the tree holds no
    /// more is in every set its path was. What it began at as it was before
    /// and does no more, it begins at too.
    /// </summary>
    private IEnumerable<GraphStep> OfChange(GraphAffecting change)
    {
        var file = CodeGraphIds.FileId(change.Path);

        if (change.Id is null)
        {
            if (queries.Holds(file))
            {
                yield return Step(Key(Loaded, file), Holds);
            }
        }
        else if (queries.KindOfNode(change.Id) == CodeNodeKinds.Type)
        {
            var made = Step(Key(Making, change.Id), Holds);

            foreach (var step in change.Part switch
            {
                GraphAffecting.Making => [made],
                GraphAffecting.Layout => [Step(LaidOut(change.Id), Holds)],
                GraphAffecting.Printed => OfPrinted(change.Id),
                GraphAffecting.MakingAndPrinted => OfPrinted(change.Id).Prepend(made),
                _ => [Step(Key(Type, change.Id), Holds)],
            })
            {
                yield return step;
            }
        }
        else if ((change.Part == GraphAffecting.Own && IsInitialized(change.Id) ? Key(Own, change.Id) : DoesIn(change.Path, change.Id)) is { } changed)
        {
            yield return Step(changed, Holds);

            foreach (var type in queries.PartsOf(change.Id).Select(part => TypeOf(part.Node)).OfType<string>().Distinct(StringComparer.Ordinal).Where(type => _index.ErasesTypes(type) && IsTypeAlone(type)))
            {
                yield return Step(Key(Compiled, type), Holds);
            }
        }

        if (change.Id is { } id && queries.PartIn(id, change.Path) is { } part)
        {
            // Whether a macro is defined at all is asked where nothing uses it (#ifdef), which no compiler says: one that was not there before, or is no more, is what its file is loaded with.
            if (part.Node.Textual && !_was[change].Any(was => was.Held))
            {
                yield return Step(Key(Loaded, file), Holds);
            }

            foreach (var step in OfText(change.Path, part.Node, changed: true))
            {
                yield return step;
            }
        }

        if (!change.Rebound)
        {
            yield return Step(Key(Content, file), Holds);
        }

        foreach (var way in change is { Names: { } names, Id: { } from } ? names.Split(' ').SelectMany(name => WaysIn(change.Path).ByNode[(from, name)]).OfType<int>().Distinct() : [])
        {
            yield return Step(KeyOfWay(change.Path, way), Holds);
        }

        foreach (var step in _was[change].SelectMany(was => was.Began).Where(IsHere))
        {
            yield return step;
        }
    }

    /// <summary>
    /// What <paramref name="node"/>, of a file whose text others include, leads to besides as a part of that text. A file included within a declaration - an enumeration, a
    /// function's body, a table - is that declaration's text, whatever its lines are read as: what changed of it changed each such declaration, and what a line of it does,
    /// the function or the variable that holds it does. Included at a file's top, a use of a macro is what each includer makes of it, which the names of one say nothing of for another:
    /// it is code its file is loaded with, but where the macro is that file's own or of what it includes, one thing for all, and something names what it makes. So is
    /// all that changed of a file that is a list by its name (<see cref="ICodeGraphExtractor.IsListOfText"/>), or that braces of no node include (<see cref="ExtractImport.Unheld"/>).
    /// </summary>
    /// <param name="path">The file that holds it.</param>
    /// <param name="node">The node.</param>
    /// <param name="changed">Whether it changed itself; what it names did, otherwise.</param>
    private IEnumerable<GraphStep> OfText(string path, ExtractNode node, bool changed)
    {
        if (queries.Files.GetValueOrDefault(path)?.Language is not { } language || CodeGraphExtractors.OfThisBuild.Find(language) is not { IncludesText: true } reader)
        {
            yield break;
        }

        var (within, elsewhere, list) = TakenIn(path);

        foreach (var (step, isMember) in within)
        {
            if (changed || isMember)
            {
                yield return step;
            }
        }

        // A test a macro writes is run by its framework and named by nothing, so of one the macro alone is asked.
        if (elsewhere && (changed || !node.Test) && (node.TestByMacro
            ? !IsOfItsOwnMacro(path, node.Id.Whole()) || (!node.Test && !_index.Sure(node.Id.Whole(), Naming).Any(step => step.To != node.Id.Whole()))
            : changed && (list || reader.IsListOfText(path))))
        {
            yield return Step(Key(Loaded, CodeGraphIds.FileId(path)), Holds);
        }
    }

    /// <summary>
    /// Whether all that may use the text <paramref name="node"/> is in the file at <paramref name="path"/>, a macro's, is told: a compiler bound the file in every unit that reads it, something names the
    /// macro, and its resolver marks no use of it as one that may be where nothing says (<see cref="CodeGraphResolverMarks.UsesUntold"/>).
    /// </summary>
    private bool IsNamed(string path, ExtractNode node)
    {
        if (!IsBoundFile(path))
        {
            return false;
        }

        if (!_untold.TryGetValue(path, out var untold))
        {
            untold = _untold[path] = Work.Each(queries.ExtractOf(path)!.Dynamic)
                .Where(mark => mark.Kind is CodeGraphResolverMarks.UsesUntold or CodeGraphResolverMarks.PartlyBound).Select(mark => mark.Kind == CodeGraphResolverMarks.PartlyBound ? 0 : mark.Line).ToHashSet();
        }

        return !untold.Contains(0) && !untold.Contains(node.Start) && _index.Sure(node.Id.Whole(), Naming).Any(step => step.To != node.Id.Whole());
    }

    /// <summary>Whether each macro the use <paramref name="id"/> in the file at <paramref name="path"/> is of is defined there or in what that includes, at any remove, or by no file of the tree: then it is one thing to all that include the file.</summary>
    private bool IsOfItsOwnMacro(string path, string id)
    {
        var macros = _index.Sure(id, Called).SelectMany(step => queries.PartsOf(step.To)).Where(part => part.Node.Textual).ToList();

        if (macros.All(macro => macro.Path == path))
        {
            return true;
        }

        if (!_includes.TryGetValue(path, out var included))
        {
            included = _includes[path] = Walk.Visit([CodeGraphIds.FileId(path)], file => file, file => _index.Sure(file, Including).Select(step => step.To), comparer: StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        }

        return macros.All(macro => included.Contains(CodeGraphIds.FileId(macro.Path)));
    }

    /// <summary>
    /// The declarations that include the file at <paramref name="path"/> within themselves, itself or through what else includes it, each as it changed, with whether it is a member and no type; and whether
    /// anything includes it outside of any, or nothing does; and whether it is, there, the text of braces that are no node's.
    /// </summary>
    private (IReadOnlyList<(GraphStep Step, bool IsMember)> Within, bool Elsewhere, bool IsList) TakenIn(string path)
    {
        if (_takenIn.TryGetValue(path, out var known))
        {
            return known;
        }

        var within = new List<(GraphStep Step, bool IsMember)>();
        var (elsewhere, list) = (false, false);
        var seen = new HashSet<string>(StringComparer.Ordinal) { path };
        var left = new Queue<string>(seen);

        while (left.TryDequeue(out var taken))
        {
            foreach (var step in _index.SureAt(CodeGraphIds.FileId(taken), Importing))
            {
                if (CodeGraphIds.PathOf(step.To) is not { } importer || queries.ExtractOf(importer) is not { } extract)
                {
                    continue;
                }

                list |= step.Lines.Any(HoldersIn(importer, extract).Unheld.Contains);

                foreach (var line in step.Lines)
                {
                    if (HoldersIn(importer, extract).Held.TryGetValue(line, out var holder))
                    {
                        var (held, isMember) = (holder.Id.Whole(), holder.Kind == CodeNodeKinds.Member);

                        if ((isMember ? DoesIn(importer, held) : Key(Type, held)) is { } place)
                        {
                            within.Add((Step(place, Holds), isMember));
                        }

                        // A line more or less gives each constant of an enumeration after it another value, and one with no name is no node of the type that holds it.
                        if (!isMember)
                        {
                            within.Add((Step(Key(Whole, CodeGraphIds.FileId(path)), Holds), false));
                        }
                    }
                    else
                    {
                        elsewhere = true;

                        if (seen.Add(importer))
                        {
                            left.Enqueue(importer);
                        }
                    }
                }
            }
        }

        return _takenIn[path] = ([.. within.Distinct()], elsewhere || within.Count == 0, list);
    }

    /// <summary>The innermost type or member each include of the file at <paramref name="path"/> stands within, by its line, and the lines of those within braces of no node; neither for one at the file's top. Told once a file, in one pass of its declarations.</summary>
    private (Dictionary<int, ExtractNode> Held, HashSet<int> Unheld) HoldersIn(string path, FileExtract extract)
    {
        if (_holders.TryGetValue(path, out var known))
        {
            return known;
        }

        var nodes = Work.Each(extract.Nodes).Where(node => node is { Kind: CodeNodeKinds.Type or CodeNodeKinds.Member, Textual: false } && node.Start < node.End).OrderBy(node => node.Start).ThenByDescending(node => node.End).ToList();
        var open = new Stack<ExtractNode>();
        var holders = new Dictionary<int, ExtractNode>();
        var next = 0;

        foreach (var line in extract.Imports.Select(import => import.Line).Distinct().Order())
        {
            for (; next < nodes.Count && nodes[next].Start < line; next++)
            {
                while (open.TryPeek(out var before) && before.End < nodes[next].Start)
                {
                    _ = open.Pop();
                }

                open.Push(nodes[next]);
            }

            while (open.TryPeek(out var ended) && ended.End < line)
            {
                _ = open.Pop();
            }

            if (open.TryPeek(out var holder))
            {
                holders[line] = holder;
            }
        }

        return _holders[path] = (holders, [.. extract.Imports.Where(import => import.Unheld).Select(import => import.Line)]);
    }

    /// <summary>What prints a value of the record <paramref name="id"/> in the order it declares its own in: the member its compiler makes that reads each (<see cref="CodeGraphGeneratedMember.IsPrinting"/>); none where code writes that.</summary>
    private IEnumerable<GraphStep> OfPrinted(string id)
        => Work.Each(_index.HeldBy(id)).SelectMany(held => _index.Sure(held, Calling)).Select(step => step.To).Where(CodeGraphGeneratedMember.IsPrinting).Distinct(StringComparer.Ordinal)
            .Select(printing => Step(Key(Declaration, printing), Holds));

    /// <summary>Whether <paramref name="step"/>, of a view before, leads to a place of this one, or to one that still says something of what changed.</summary>
    private bool IsHere(GraphStep step)
    {
        return OfNoNode.Contains(Parsed(step.To).As) || _before.Contains(step.To) || queries.KindOfNode(IdOf(step.To)) is not null;
    }

    /// <summary>
    /// What a member or a section leads to where what its own code does changed: what calls, uses, makes or names it; what is
    /// built on it or answers for it, with the rest of its declaration; and, where it answers for another - overrides it, or
    /// is what a call of it dispatches to (<see cref="Raisers"/>) - its gate (<see cref="HalfOf"/>): what calls what it
    /// answers for, and what makes a value of the type that declares it (<see cref="Making"/>). A call of what it answers for
    /// comes to it only on a value of that type, or of one built on it, so what runs it is what does both: never every caller
    /// of what it answers for, most of which are given another value, nor everything that makes a value, which may call none
    /// of it. A lambda, and a function named as a value, run as far as is known where the member that writes
    /// that does, whatever is done with the value. A type only generated code declares leads where any type does, and to each constructor it makes a value of it by.
    /// Then what its marks and where it stands say. A key of a data file leads to no code that names it: code finds the file by a
    /// text that may be its path and the key by its name, which an answer shows and which chooses no test; what imports the file,
    /// and a project that reads its property, is reached.
    /// </summary>
    private IEnumerable<GraphStep> OfDeclaration(string id, bool own = false)
    {
        if (queries.GeneratedType(id) is not null)
        {
            return OfType(id).Concat(_index.Sure(id, Constructors).Select(step => Step(Key(Declaration, step.To), Held)));
        }

        var key = queries.PartsOf(id).Any(part => part.Node.SubKind is CodeSubKinds.Key or CodeSubKinds.Element);

        return Follow(id, Naming, step => (key && IsOfCode(step.To)) || RunsInitializer(id, step) ? null : MadeAs(id, step) ?? Does(step.To), OwnCodes)
            .Concat(OfAnswering(id))
            .Concat(Follow(id, Answering, step => Does(step.To)))
            .Concat(queries.PartsOf(id).SelectMany(part => OfDeclared(id, part.Path, part.Node, own)))
            .Concat(OfLying(id));

        bool IsOfCode(string to) => CodeGraphGeneratedMember.Is(to) || queries.PartsOf(to).Any(part => _index.IsCode(part.Path));
    }

    /// <summary>Whether a value of its type is made with a value of the member <paramref name="id"/> (<see cref="ExtractNode.Initialized"/>).</summary>
    private bool IsInitialized(string id) => queries.PartsOf(id).Any(part => part.Node.Initialized);

    /// <summary>
    /// Whether <paramref name="step"/> only says that making a value of its type runs the initializer of <paramref name="id"/>
    /// (<see cref="CodebaseAffectedIndex.OnlyInitializes"/>). What makes the type is reached as that (<see cref="Making"/>), where the
    /// initializer changed, and never by what else changed of the member, nor by what only names the type; code that reads the
    /// member or calls what it holds, a constructor's among it, is reached as any that names it.
    /// </summary>
    private bool RunsInitializer(string id, GraphStep step)
        => step is { Side: GraphSide.In, Kind: CodeEdgeKinds.Calls } && IsInitialized(id) && _index.OnlyInitializes(step.To, id);

    /// <summary>
    /// What the definition of <paramref name="id"/> in the file at <paramref name="path"/> leads to, one of several files'
    /// (<see cref="Defined"/>): what names it in that file, what is every definition's alike (<see cref="Either"/>), and what its own
    /// marks say. Nothing where that file defines it no more.
    /// </summary>
    private IEnumerable<GraphStep> OfDefinition(string path, string id)
    {
        if (_index.Definitions.Of(id) is not { } named || !named.Holds(path, id))
        {
            return [];
        }

        var naming = NamersOf(id)!;

        return naming.Own[(path, id)]
            .Concat(naming.Free.Count == 0 ? [] : [Step(Key(Either, named.Name), Holds)])
            .Concat(queries.PartIn(id, path) is { } part ? OfDeclared(id, part.Path, part.Node, own: false) : []);
    }

    /// <summary>
    /// What names the function or the variable of <paramref name="id"/>'s name, told once a name: by the definition each is
    /// bound to where its own file holds one, and those of no file that does; with these what is every definition's alike - what
    /// it answers for, is built on it and lies in memory by it, but the other declarations of its name, whose own callers are those same, and what
    /// the marks of what only declares it say - so none of it is gone through once for each definition.
    /// </summary>
    private NamedBy? NamersOf(string id)
    {
        if (_index.Definitions.Of(id) is not { } named)
        {
            return null;
        }

        if (_namers.TryGetValue(named.Name, out var known))
        {
            return known;
        }

        var own = new List<((string Path, string Id) Of, GraphStep Step)>();
        var free = new List<GraphStep>();

        foreach (var one in named.Ids)
        {
            foreach (var step in _index.SureAt(one, Naming))
            {
                foreach (var file in _index.Definitions.FilesMaking(step.To, step.Lines, one, SimpleNameOf(one)))
                {
                    Work.Step();

                    if (DoesIn(file, step.To) is not { } place)
                    {
                        continue;
                    }

                    var leading = OwnCodes(one, step with { To = place, Order = 0, Lines = [] });

                    if (named.Own(file, one) is { Count: > 0 } held)
                    {
                        own.AddRange(held.Select(definition => ((definition.Path, definition.Id), leading)));
                    }
                    else
                    {
                        free.Add(leading);
                    }
                }
            }

            free.AddRange(OfLying(one));
            free.AddRange(OfAnswering(one)
                .Concat(Follow(one, Answering, step => named.Ids.Contains(step.To, StringComparer.Ordinal) ? null : Does(step.To)))
                .Concat(Work.Each(queries.PartsOf(one)).Where(part => part.Node.Prototype).SelectMany(part => OfDeclared(one, part.Path, part.Node, own: false))));
        }

        return _namers[named.Name] = new NamedBy(own.ToLookup(one => one.Of, one => one.Step), [.. free.Distinct()]);
    }

    private string SimpleNameOf(string id) => queries.PartsOf(id) is [var part, ..] ? part.Node.Name : string.Empty;

    /// <summary>
    /// <see cref="Does"/> of the node <paramref name="id"/> as the file at <paramref name="path"/> holds it: that file's
    /// definition where several files each hold one - of what declares it beside that one too - and all of them where it only
    /// declares it; null where the file holds neither and another defines it, so what of it was there is no more.
    /// </summary>
    private string? DoesIn(string path, string id)
    {
        if (_index.Definitions.Of(id) is not { Of.Count: > 0 } named || (!named.Several && named.Holds(path, id)))
        {
            return Does(id);
        }

        return named.Holds(path, id) ? KeyOfDefinition(path, id)
            : queries.PartIn(id, path) is null ? null
            : named.Several && named.Of.TryGetValue(path, out var held) ? KeyOfDefinition(path, held[0].Id)
            : Does(id);
    }

    /// <summary>
    /// The type <paramref name="step"/> leads to from <paramref name="id"/>, a constructor only generated code declares, over that
    /// type's edge to it (<see cref="CodeEdgeKinds.Instantiates"/>): as what may make one and names no constructor
    /// (<see cref="Constructed"/>); a type that only as a value of it is made runs <paramref name="id"/>, the constructor of one it is built on
    /// (<see cref="CodebaseAffectedIndex.OnlyInitializes"/>), as what makes one (<see cref="Making"/>); null for any other step.
    /// </summary>
    private string? MadeAs(string id, GraphStep step)
        => !IsType(step.To) ? null
            : step.Kind == CodeEdgeKinds.Instantiates && CodeGraphGeneratedMember.Is(id) ? Key(Constructed, step.To)
            : step is { Side: GraphSide.In, Kind: CodeEdgeKinds.Calls } && _index.OnlyInitializes(step.To, id) ? Key(Making, step.To)
            : null;

    /// <summary>Whether <paramref name="id"/> names a type: one a file declares, or only generated code.</summary>
    private bool IsType(string id) => queries.KindOfNode(id) == CodeNodeKinds.Type || queries.GeneratedType(id) is not null;

    /// <summary>How an answer names what <paramref name="place"/> is of (<see cref="NameOf(string)"/>): one definition of several files' with its own file.</summary>
    /// <param name="place">A place of a node.</param>
    internal string NameAt(string place) => DefinitionAt(place) is (var id, { } path) ? $"{NameOf(id)} in {path}" : NameOf(NodeOf(place)!);

    /// <summary>
    /// The files that each define what the place <paramref name="place"/> of <see cref="Either"/> names - a function's name with its
    /// parameters, where its language has a program hold each of them -, in order: a program holds one of those definitions. None of
    /// any other place.
    /// </summary>
    /// <param name="place">A place.</param>
    internal IReadOnlyList<string> DefinedAt(string place)
        => Parsed(place) is (Either, var of) && _index.Definitions.Of(of) is { } named ? [.. Work.Each(named.Of.Keys).Order(StringComparer.Ordinal)] : [];

    /// <summary>How many files define the name the place <paramref name="place"/> of <see cref="Either"/> is of; null of any other place.</summary>
    /// <param name="place">A place.</param>
    internal int? DefinersOf(string place) => Parsed(place) is (Either, var of) ? _index.Definitions.Of(of)?.Of.Count : null;

    /// <summary>How an answer names what <paramref name="change"/> is of, as <see cref="NameAt"/> names its place.</summary>
    /// <param name="change">A change.</param>
    internal string NameOf(GraphAffecting change)
        => change.Id is { } id && _index.Definitions.SeveralOf(id)?.Holds(change.Path, id) == true ? NameAt(KeyOfDefinition(change.Path, id)) : NameOf(change.Id ?? CodeGraphIds.FileId(change.Path));

    /// <summary>How an answer names <paramref name="id"/>: a file by its path, a declaration by its qualified name.</summary>
    internal string NameOf(string id) => CodeGraphIds.PathOf(id) ?? (queries.PartsOf(id) is [var part, ..] ? part.Node.Qualified.Whole() : id);

    /// <summary>
    /// The two halves of the gate of <paramref name="id"/>, where it answers for another member in a type
    /// (<see cref="OfDeclaration"/>): the place of each member it answers for, what calls it, and that of what makes a value of
    /// the type that declares it (<see cref="Making"/>) - of a static one, what names that type, for a call comes to it on the type
    /// a type parameter is given and on no value; none where it answers for none, or is in no type.
    /// </summary>
    private IEnumerable<GraphStep> OfAnswering(string id)
    {
        var raised = _index.Sure(id, Raising).Select(step => step.To).Distinct(StringComparer.Ordinal).ToList();
        var types = raised.Count == 0 ? [] : queries.PartsOf(id).Select(part => TypeOf(part.Node) is { } type ? Key(IsTypes(part.Node) ? Type : Making, type) : null).OfType<string>().Distinct(StringComparer.Ordinal).ToList();

        return types.Count == 0 ? [] : raised.Select(member => Step(Key(Dispatched, member), AnsweredBy)).Concat(types.Select(type => Step(type, Answers)));
    }

    /// <summary>
    /// What a call of <paramref name="id"/>, a member another answers for, leads to (<see cref="Dispatched"/>): what calls,
    /// uses or names it, and the place of each member it answers for in turn and of its other halves, a call of which may
    /// come to the same.
    /// </summary>
    private IEnumerable<GraphStep> OfDispatched(string id)
        => Follow(id, Naming, step => Does(step.To), OwnCodes)
            .Concat(_index.Sure(id, Raising).Concat(_index.Sure(id, Alike))
                .Select(step => step.To)
                .Where(other => other != id)
                .Distinct(StringComparer.Ordinal)
                .Select(other => Step(Key(Dispatched, other), AnsweredBy)));

    /// <summary>
    /// Which half of a gate <paramref name="step"/> is, where it is one. A member that answers for another - overrides it,
    /// or is what a call of it dispatches to - runs only where a call of what it answers for is made on a value of a type
    /// that declares it: its place steps to what calls what it answers for (<see cref="Dispatched"/>, the call's half) and
    /// to its type as what makes a value of it (<see cref="Making"/>, the value's half), and what it leads to past them is what
    /// reaches both (<see cref="CodebaseAffectedWalk.Gated"/>) - never what reaches one alone: a test that makes every
    /// service a composition root holds runs a method of one only where it calls what that method answers for, and one that
    /// calls what it answers for runs it only where it makes that value. A place with a step of the value's half is a gate;
    /// a step of the call's half from a place that is none - from a member a call of which may come to one it answers for
    /// in turn - is a step as any other.
    /// </summary>
    /// <param name="step">A step of a place.</param>
    public static GateHalf HalfOf(GraphStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        return step.Kind switch
        {
            AnsweredBy => GateHalf.Call,
            Answers => GateHalf.Value,
            _ => GateHalf.None,
        };
    }

    /// <summary>A step past a gate (<see cref="Admits"/>): from the gate to its place, or from there to a place past it.</summary>
    /// <param name="to">The place it leads to.</param>
    public static GraphStep Past(string to) => Step(to, PastGate);

    /// <summary>What <paramref name="node"/>, a member or a section the file at <paramref name="path"/> declares, leads to by its marks and where it stands - where <paramref name="own"/>, but by its initializer (<see cref="Own"/>).</summary>
    private IEnumerable<GraphStep> OfDeclared(string id, string path, ExtractNode node, bool own)
    {
        var file = CodeGraphIds.FileId(path);
        var holder = _index.Holder(node);
        var type = TypeOf(node);

        if (node.Initialized && !own && type is not null)
        {
            yield return Step(Key(Making, type), RunsIt);
        }

        // A static constructor its compiler binds is run by what it says runs it: what it stores to, or its type; an operator, by each expression it binds to it.
        // A member defined outside its type - C++'s, in a source - is run with that type, which its declaration there says, and never with the source that holds its body.
        if (node.WithHolder && !(IsBoundConstructor(path, node) && IsTypes(node)) && !(node.Unwritten && IsBoundFile(path)) && (type is not null || !IsOfAType(id)))
        {
            // What a type's own code, and no value's, does is done before any of its members is reached. What answers code
            // outside the repository, and what a test framework runs with its class, runs where a value of the type is made.
            yield return Step(
                type is null ? holder is not null ? Key(Declaration, holder) : Key(Loaded, file)
                    : IsBoundConstructor(path, node) ? Key(Constructed, type)
                    : Key(IsTypes(node) && !IsBoundFile(path) ? Whole : Making, type),
                RunsIt);
        }

        if ((node.Top && !node.WithHolder) || (node.Textual && !IsNamed(path, node)))
        {
            yield return Step(Key(Loaded, file), Holds);
        }

        foreach (var step in OfText(path, node, changed: false).Concat(OfLoad(path, node)))
        {
            yield return step;
        }

        if (node.WithProject && queries.ExtractOf(path)?.Programs is { } programs && programs.Around.Contains(id, StringComparer.Ordinal))
        {
            // Around the tests of the programs its file is built into, and of each file no build tells the programs of.
            foreach (var held in programs.Files.Concat(Unread(queries.Files.GetValueOrDefault(path)?.Language)).Where(_index.HasTests).Distinct(StringComparer.Ordinal))
            {
                yield return Step(Key(Runs, CodeGraphIds.FileId(held)), RunsIt);
            }
        }
        else if (node.WithProject)
        {
            foreach (var project in ProjectsOf(path))
            {
                yield return Step(project, RunsIt);
            }
        }

        // A lambda runs, as far as is known, where the member that writes it does.
        if (node is { SubKind: CodeSubKinds.Delegate, Anonymous: true, Parent: { } writer } && Does(writer.Whole()) is { } writes)
        {
            yield return Step(writes, Writes);
        }

        // A part of a document or of a data file is its file's text, which what loads a file of code too - a component
        // that holds a style sheet - loads with the rest.
        if (node.Kind == CodeNodeKinds.Section || CodeSubKinds.IsData(node.SubKind))
        {
            yield return Step(Key(Content, file), Holds);

            if (_index.IsCode(path))
            {
                yield return Step(Key(Loaded, file), Holds);
            }

            yield break;
        }

        // What runs around a group's tests changes each, and so does what a test runs of its own around those in it.
        if (node.Test || node.TestByType)
        {
            foreach (var held in _index.HeldBy(id).Select(Does).OfType<string>())
            {
                yield return Step(held, Held);
            }
        }

        // What a function it calls makes for its caller - a test, a group - runs in it: in a group, a test, a file's top. Each
        // such function's place holds what it makes, gone through once however many call it.
        if (node.Test || node.Top)
        {
            foreach (var function in _index.MakingCalled(id))
            {
                yield return Step(Key(Made, function), Held);
            }
        }

        if (type is not null)
        {
            foreach (var step in OfMember(id, node, type))
            {
                yield return step;
            }
        }
        else if (node.Listed is not null)
        {
            yield return Step(RunKey(id, null), RunBy);
        }
    }

    /// <summary>The files with tests of <paramref name="language"/>, and of each that shares its names, that no compiler reads: told once a language, in one look at each file.</summary>
    private IReadOnlyList<string> Unread(string? language)
    {
        if (language is null)
        {
            return [];
        }

        if (!_unreadTests.TryGetValue(language, out var known))
        {
            var naming = CodeGraphExtractors.OfThisBuild.Naming(language);
            _unreadTests[language] = known = [.. Work.Each(queries.Files).Where(file => file.Value.Language is { } its && naming.Contains(its) && _index.HasTests(file.Key) && queries.ExtractOf(file.Key) is not { Bound: true, Unbound: null }).Select(file => file.Key)];
        }

        return known;
    }

    /// <summary>
    /// What <paramref name="node"/>, a member of <paramref name="type"/>, leads to by what runs it: each type that runs the
    /// test it is; and, where its own marks say nothing of it, by those of what it overrides - what is a test there, or run
    /// with what holds it, is so with the override in its place, in that type and in each built on it.
    /// </summary>
    private IEnumerable<GraphStep> OfMember(string id, ExtractNode node, string type)
    {
        if (node.Listed is { } own)
        {
            foreach (var runner in _index.RunnersOf(type, own))
            {
                yield return Step(RunKey(id, runner), RunBy);
            }
        }

        foreach (var (over, marked) in _index.MarkedAbove(id))
        {
            if (node.Listed is null && marked.Listed is { } listed)
            {
                foreach (var runner in _index.RunnersOf(type, listed))
                {
                    yield return Step(RunKey(over, runner), RunBy);
                }
            }

            if (!node.WithHolder && marked.WithHolder)
            {
                yield return Step(Key(Making, type), RunsIt);
            }
        }
    }

    /// <summary>What a type leads to: what makes, uses or names it, and what is built on it; with the projects it is run with, and the tests it runs.</summary>
    private IEnumerable<GraphStep> OfType(string id) => Follow(id, Naming, step => Erased(step) ? null : Does(step.To), OwnCodes).Concat(Follow(id, Answering, step => Erased(step) ? null : Does(step.To))).Concat(OfRunning(id)).Concat(OfLying(id))
        .Concat(queries.PartsOf(id).SelectMany(part => OfLoad(part.Path, part.Node)));

    /// <summary>The type <paramref name="id"/> as what goes by its layout finds it: all that names it, where no compiler says which of that does.</summary>
    private string LaidOut(string id) => Key(queries.PartsOf(id).Any(part => ReaderOf(part.Path) is { SaysMeasures: true }) ? Laid : Type, id);

    /// <summary>
    /// What a type leads to where how a value of it lies changed (<see cref="Laid"/>): what its compiler says goes by that, all that names it in a file no compiler bound, and each type
    /// that lies by it. Not another name of it, which may be of a pointer to it as well: what goes by the type through that name the compiler says of the type itself.
    /// </summary>
    private IEnumerable<GraphStep> OfLaid(string id)
        => Follow(id, Measuring, step => queries.KindOfNode(step.To) == CodeNodeKinds.Type ? LaidOut(step.To) : Does(step.To))
            .Concat(Follow(id, Naming, step => step.Kind == CodeEdgeKinds.Measures ? null
                : CodeGraphGeneratedMember.Is(step.To) || queries.PartsOf(step.To) is { Count: > 0 } parts && parts.All(part => IsBoundFile(part.Path)) ? null : Does(step.To)))
            .Concat(Follow(id, [(GraphSide.In, CodeEdgeKinds.Inherits)], step => LaidOut(step.To)))
            .Concat(OfLying(id));

    /// <summary>
    /// Each type that holds a field whose place or size <paramref name="id"/> says (<see cref="ICodeGraphExtractor.LiesBy"/>): a type it holds by value, or a constant or a macro
    /// a bound is of. A value of it is laid out by that, so what makes, measures or holds one is reached, which names the field nowhere. And each constant of an enumeration counted
    /// from one whose value names it, which names nothing itself. None of what no field lies by, a method's say, so the file of nothing that names one is read for this.
    /// </summary>
    private IEnumerable<GraphStep> OfLying(string id)
        => queries.PartsOf(id) is [var part, ..] && ReaderOf(part.Path)?.LaysOut(part.Node) == true
            ? _index.Sure(id, Naming).Where(step => step.Side == GraphSide.In).SelectMany(step => Work.Each(queries.PartsOf(step.To)))
                .Where(field => TypeOf(field.Node) is { } type && IsLaidOut(type) && ReaderOf(field.Path) is { } reader && reader.LiesBy(field.Node, part.Node, reader.SaysMeasures && IsBoundFile(field.Path)))
                .Select(field => Step(LaidOut(TypeOf(field.Node)!), Lies))
                .Concat(part.Node.Kind == CodeNodeKinds.Type ? queries.PartsOf(id).SelectMany(type => WrittenWith(type.Path, type.Node)).Where(type => type != id).Select(type => Step(LaidOut(type), Lies)) : [])
                .Concat(_index.Sure(id, Naming).Where(step => step.Side == GraphSide.In).SelectMany(step => queries.PartsOf(step.To).SelectMany(constant => CountedFrom(constant.Path)[step.To].Select(counted => (constant.Path, Id: counted))))
                    .Select(counted => DoesIn(counted.Path, counted.Id)).OfType<string>().Select(to => Step(to, Counts)))
            : [];

    /// <summary>Of the file at <paramref name="path"/>, by each constant of an enumeration that says a value, those after it that count from it (<see cref="ExtractNode.CountsOn"/>). Read once a file.</summary>
    private ILookup<string, string> CountedFrom(string path)
    {
        if (!_countedFrom.TryGetValue(path, out var known))
        {
            var from = new Dictionary<string, string>(StringComparer.Ordinal);
            var counted = new List<(string From, string Id)>();

            foreach (var node in Work.Each(queries.ExtractOf(path)?.Nodes ?? []).Where(node => node is { Kind: CodeNodeKinds.Member, SubKind: "enumerator" or "constant" }))
            {
                var list = node.Parent?.Whole() ?? string.Empty;

                if (node.CountsOn && from.TryGetValue(list, out var last))
                {
                    counted.Add((last, node.Id.Whole()));
                }
                else
                {
                    from[list] = node.Id.Whole();
                }
            }

            _countedFrom[path] = known = counted.ToLookup(one => one.From, one => one.Id, StringComparer.Ordinal);
        }

        return known;
    }

    private bool IsLaidOut(string type)
        => _laidOut.TryGetValue(type, out var known) ? known
            : _laidOut[type] = queries.PartsOf(type).Any(part => queries.ExtractOf(part.Path) is { } file && ReaderOf(part.Path) is { } reader && reader.IsLaidOut(part.Node, file));

    /// <summary>
    /// What lies as <paramref name="type"/>, a type of the file at <paramref name="path"/>, does because it may be written there within a declaration
    /// (<see cref="ICodeGraphExtractor.TypesWrittenIn"/>): the type whose field that is, or the other name of it. Of a type in another, what that one holds; of any other, by its name
    /// in the file, of another name with where that stands. Read once a file.
    /// </summary>
    private IEnumerable<string> WrittenWith(string path, ExtractNode type)
    {
        const char InType = 't', Field = 'f', Alias = 'a';

        if (!_writtenWith.TryGetValue(path, out var known))
        {
            var reader = ReaderOf(path);
            _writtenWith[path] = known = (reader is null ? [] : Work.Each(queries.ExtractOf(path)?.Nodes ?? []))
                .SelectMany(node => (node.Kind == CodeNodeKinds.Type ? node.Id.Whole() : TypeOf(node)) is not { } of ? []
                    : reader!.TypesWrittenIn(node).SelectMany(name => ((char By, string In)[])
                    [
                        node.Kind == CodeNodeKinds.Type ? (Alias, node.Scope?.Whole() ?? string.Empty) : (Field, string.Empty),
                        .. node.Parent is { } parent ? [(InType, parent.Whole())] : ((char, string)[])[],
                    ], (name, at) => (Key: (name, at.By, at.In), Of: of)))
                .ToLookup(one => one.Key, one => one.Of);
        }

        return type.Parent is { } holder ? known[(type.Name, InType, holder.Whole())] : known[(type.Name, Field, string.Empty)].Concat(known[(type.Name, Alias, type.Scope?.Whole() ?? string.Empty)]);
    }

    private ICodeGraphExtractor? ReaderOf(string path) => queries.Files.GetValueOrDefault(path)?.Language is { } language ? CodeGraphExtractors.OfThisBuild.Find(language) : null;

    /// <summary>
    /// What makes a value of the type <paramref name="id"/> with no constructor said (<see cref="Constructed"/>): all that makes
    /// a value of it (<see cref="OfMaking"/>) but what its compiler binds to the constructor it runs - code whose every
    /// <c>new</c> of it says which (<see cref="CodebaseAffectedIndex.SaysConstructor"/>), and a type built on it whose file a
    /// compiler binds, or that only generated code declares, each of whose constructors is bound to the one it chains to. A
    /// type argument or a <c>typeof</c> given to what makes one - a container's registration -, a framework that makes it to run its tests and code no
    /// compiler binds say none, so each may run any; but a type named in a language whose resolver links every making of a value,
    /// whatever asks for it, runs none (<see cref="SaysEachMaking"/>).
    /// </summary>
    private IEnumerable<GraphStep> OfConstructed(string id)
        => Makers(id, step => step.Kind == CodeEdgeKinds.Instantiates ? _index.SaysConstructor(step.To, id) : SaysEachMaking(step.To))
            .Concat(BuiltOn(id, Constructed, built => CodeGraphGeneratedMember.Is(built) || _index.IsBound(built)))
            .Concat(OfRunning(id));

    /// <summary>
    /// Whether the code of <paramref name="id"/>, wherever it stands, is linked to the constructor of each value it makes (<see cref="ICodeGraphExtractor.SaysEachMaking"/>): never that of a file no compiler
    /// read, or that one build's did not, nor what gives a framework's tests their types, which the framework makes.
    /// </summary>
    private bool SaysEachMaking(string id)
        => queries.PartsOf(id) is { Count: > 0 } parts && parts.All(part =>
        {
            if (part.Node.SubKind == CodeSubKinds.Fixture)
            {
                return false;
            }

            if (!_saysMakings.TryGetValue(part.Path, out var says))
            {
                _saysMakings[part.Path] = says = queries.Files.GetValueOrDefault(part.Path)?.Language is { } language && CodeGraphExtractors.OfThisBuild.Find(language) is { SaysEachMaking: true }
                    && queries.ExtractOf(part.Path) is { Bound: true } extract && !Work.Each(extract.Dynamic).Any(mark => mark.Kind is CodeGraphResolverMarks.Unbound or CodeGraphResolverMarks.PartlyBound);
            }

            return says;
        });

    /// <summary>What makes a value of the type <paramref name="id"/>, or of one built on it (<see cref="Making"/>): the code that does, each type built on it as that is made, and what runs its tests.</summary>
    private IEnumerable<GraphStep> OfMaking(string id) => Makers(id, _ => false).Concat(BuiltOn(id, Making, _ => false)).Concat(OfRunning(id));

    /// <summary>
    /// The code that makes a value of the type <paramref name="id"/> or gives the type to code that may, each as what it does:
    /// all that makes, uses or names it but what names it only where no value is made, as the type a declaration is of
    /// (<see cref="CodebaseAffectedIndex.NamesOnlyAsDeclared"/>), which makes none, and what <paramref name="but"/> takes.
    /// A type whose head names it - <c>Check : IEquatable&lt;Order&gt;</c> - does so only as it is made (<see cref="Making"/>), where a
    /// compiler binds that head: code of a class's own that runs as its file is loaded is another language's.
    /// </summary>
    private IEnumerable<GraphStep> Makers(string id, Func<GraphStep, bool> but)
        => Follow(id, Naming, step => (step.Kind is CodeEdgeKinds.References or CodeEdgeKinds.Uses && _index.NamesOnlyAsDeclared(step.To, id)) || Erased(step) || but(step) ? null
            : IsType(step.To) && (CodeGraphGeneratedMember.Is(step.To) || _index.IsBound(step.To)) ? Key(Making, step.To)
            : Does(step.To), OwnCodes);

    /// <summary>Each type built on the type <paramref name="id"/>, and each other part of it, as <paramref name="as"/>, but one built on it that <paramref name="but"/> takes; any other declaration that answers for it, as what it does.</summary>
    private IEnumerable<GraphStep> BuiltOn(string id, string @as, Func<string, bool> but)
        => Follow(id, Answering, step => Erased(step) || (step.Kind == CodeEdgeKinds.Inherits && but(step.To)) ? null : IsType(step.To) ? Key(@as, step.To) : Does(step.To));

    /// <summary>
    /// Whether <paramref name="step"/>, from a type to what names or implements it, is of a type gone as the code runs
    /// (<see cref="CodebaseAffectedIndex.ErasesTypes"/>), which runs nothing of it. Not one from an alias or an interface: that is
    /// gone too, and leads to what its own name is kept by.
    /// </summary>
    private bool Erased(GraphStep step)
        => step is { Side: GraphSide.In, Kind: CodeEdgeKinds.References or CodeEdgeKinds.Implements } && _index.ErasesTypes(step.To)
            && !IsTypeAlone(step.To);

    /// <summary>Whether the node <paramref name="id"/> names is an interface or an alias in each part of it: none is a class's, whose name stands as the code runs.</summary>
    private bool IsTypeAlone(string id) => queries.PartsOf(id) is { Count: > 0 } parts && parts.All(part => part.Node.SubKind is "type" or "interface");

    /// <summary>What a compiler that reads the type <paramref name="id"/> makes code of (<see cref="Compiled"/>): the code that gives it one, by its own name or that of an alias of it or an interface built on it.</summary>
    private IEnumerable<GraphStep> OfCompiled(string id)
        => Follow(id, Compiling, step => IsTypeAlone(step.To) ? Key(Compiled, step.To) : step.Kind == CodeEdgeKinds.Uses && _index.CompilesTypes(step.To) ? Does(step.To) : null);

    /// <summary>The projects the type <paramref name="id"/> is run with, and the tests it runs.</summary>
    private IEnumerable<GraphStep> OfRunning(string id)
        => queries.PartsOf(id).Where(part => part.Node.WithProject).SelectMany(part => ProjectsOf(part.Path)).Select(project => Step(project, RunsIt))
            .Concat(OfRuns(id).Take(1).Select(_ => Step(Key(Runs, id), RunsIt)));

    /// <summary>Whether <paramref name="node"/>, declared in the file at <paramref name="path"/>, is a constructor whose file its compiler binds, so each <c>new</c> and each chain that runs it is bound to it.</summary>
    private bool IsBoundConstructor(string path, ExtractNode node) => node.SubKind == CodeSubKinds.Constructor && IsBoundFile(path);

    /// <summary>Whether a compiler binds the file at <paramref name="path"/> (<see cref="FileExtract.Bound"/>).</summary>
    private bool IsBoundFile(string path) => queries.ExtractOf(path) is { Bound: true };

    private IEnumerable<GraphStep> OfWhole(string id)
        => CodeGraphIds.PathOf(id) is { } path
            ? queries.InFile(path).Where(held => held != id).Select(held => queries.KindOfNode(held) == CodeNodeKinds.Member ? DoesIn(path, held) : All(held)).OfType<string>().Select(held => Step(held, Held)).Prepend(Step(Key(Content, id), Holds))
            : _index.HeldBy(id).Select(All).OfType<string>().Select(held => Step(held, Held)).Prepend(Step(Key(Type, id), Holds));

    /// <summary>
    /// What a file leads to where what loading it does changed: all it declares; each file of code that imports it, which
    /// loads it - the rest are reached by its text; and, where it makes an import for other files, those: a project's, or
    /// each of its language below its folder.
    /// </summary>
    private IEnumerable<GraphStep> OfLoaded(string id)
    {
        var path = CodeGraphIds.PathOf(id)!;

        yield return Step(Key(Whole, id), Holds);

        if (_index.IsCode(path))
        {
            // The lines each file imports it on, looked for once and only where one may import its types alone.
            var lines = new Lazy<ILookup<string, int>>(() => _index.SureAt(id, Importing).SelectMany(step => step.Lines.Select(line => (step.To, line))).ToLookup(one => one.To, one => one.line, StringComparer.Ordinal));

            foreach (var step in Follow(id, Importing, to => CodeGraphIds.PathOf(to.To) is { } importer && _index.IsCode(importer) && !TypesAlone(importer, to.To, lines) ? Key(Loaded, to.To) : null))
            {
                yield return step;
            }
        }

        // Whether each import the file writes on the lines it imports this one on is of types alone, which loads nothing.
        bool TypesAlone(string importer, string file, Lazy<ILookup<string, int>> lines)
        {
            if (!_index.ErasesTypes(file) || queries.ExtractOf(importer) is not { } extract)
            {
                return false;
            }

            var on = lines.Value[file].ToHashSet();
            var written = Work.Each(extract.Imports).Where(import => on.Contains(import.Line)).ToList();
            return written.Count > 0 && written.All(import => import.TypeOnly);
        }

        if (queries.Files.GetValueOrDefault(path)?.Language is not { } language)
        {
            yield break;
        }

        foreach (var import in queries.ExtractOf(path)?.Imports ?? [])
        {
            if (import.Global)
            {
                foreach (var project in _index.ProjectsOf(path).Select(project => Key(Project, project)).DefaultIfEmpty(Key(Below, $"{language} ")))
                {
                    yield return Step(project, Holds);
                }
            }
            else if (import.Form == CodeImportForms.Directory)
            {
                yield return Step(Key(Below, $"{language} {CodeGraphIds.DirectoryOf(path)}"), Holds);
            }
        }
    }

    /// <summary>
    /// What a file, or a set of files, leads to where its text changed: the file that is no code whose own
    /// language names it by a path - a style sheet's address, a folder a project's file says - and the sets it is in; never code that names it by a text,
    /// which may be a path or not and is a value (<see cref="CodeEdgeKinds.Reads"/>): an answer shows it, and it chooses no
    /// test; each project that takes it in, and no further; what imports it -
    /// but for code that imports code, which is reached by what that declares, and by what loading it does, and a file that
    /// only links to it (<see cref="CodebaseAffectedIndex.LinksAlone"/>) - a document - whose readers read its own text
    /// alone, what follows the link reading this file itself - the project it declares; and, of a file every test below its
    /// directory runs with (<see cref="FileExtract.TestsBelow"/>), those tests, whatever project holds them, or none.
    /// </summary>
    private IEnumerable<GraphStep> OfContent(string id)
    {
        var path = CodeGraphIds.PathOf(id);
        var code = path is not null && _index.IsCode(path);

        return Follow(id, Readers, to => NamesByItsLanguage(to.To) ? Key(Content, to.To) : null)
            .Concat(Follow(id, Taking, to => queries.IsSet(to.To) ? Key(Content, to.To) : Key(Taken, to.To)))
            .Concat(Follow(id, Importing, to => Importer(to.To)))
            .Concat((path is null ? [] : queries.InFile(path)).Where(held => queries.KindOfNode(held) == CodeNodeKinds.Project).Select(held => Step(Key(Project, held), Held)))
            .Concat(path is not null && queries.ExtractOf(path) is { TestsBelow: true } ? [Step(Key(Under, CodeGraphIds.DirectoryOf(path)), Holds)] : []);

        // A path named by a file of no code is its language's word - but a document's link, which carries no change; one a declaration
        // or code names is a text.
        bool NamesByItsLanguage(string to) => queries.IsSet(to) || (CodeGraphIds.PathOf(to) is { } reader && !_index.IsCode(reader) && !_index.LinksAlone(reader));

        string? Importer(string to)
            => CodeGraphIds.PathOf(to) is { } linking && _index.LinksAlone(linking) ? null
                : CodeGraphIds.PathOf(to) is not { } importer || !_index.IsCode(importer) ? Key(Content, to)
                : code ? null
                : Key(_index.HandsOn(importer) ? Loaded : Whole, to);
    }

    /// <summary>
    /// What a project as it is built leads to: a solution to each project it names; any other to each project built on it,
    /// to its own tests by where they stand (<see cref="CodebaseAffectedIndex.TestsHeldBy"/>) - those below the folder of each
    /// file that declares it of a language its kind builds, by the folder and the kind, or, where the file says which of the
    /// code below it is its own, those its code holds, files below a project being no project's code by where they stand
    /// alone - to the tests of each file it takes in, and to those each type only its own code declares runs. One bound to nothing
    /// is taken whole (<see cref="Every"/>).
    /// </summary>
    private IEnumerable<GraphStep> OfProject(string id)
        => _index.IsSolution(id)
            ? Follow(id, Built, step => Key(Project, step.To))
            : (Lacked.IsLacked(id) ? [Step(Key(Every, id), Lacks)] : Enumerable.Empty<GraphStep>())
                .Concat(Follow(id, Building, step => _index.IsSolution(step.To) ? null : Key(Project, step.To)))
                .Concat(_index.TestsHeldBy(id).SelectMany(own => own.Held is { } held
                    ? held.Select(path => Step(Key(Runs, CodeGraphIds.FileId(path)), Held))
                    : [Step(Key(Tested, $"{CodebaseAffectedIndex.LanguageOf(id)} {own.Folder}"), Held)]))
                .Concat(Follow(id, Takes, to => queries.IsSet(to.To) || _index.HasTests(CodeGraphIds.PathOf(to.To)!) ? Key(Runs, to.To) : null).Select(step => Step(step.To, Held)))
                .Concat(queries.PartsOf(id).Select(part => part.Path).Distinct(StringComparer.Ordinal).SelectMany(_index.GeneratedRunnersOf).Select(type => Step(Key(Runs, type), Held)));

    /// <summary>The place of a project built on one something of which changed: whole where it is bound to nothing.</summary>
    private string DependedAt(string project) => Key(Lacked.IsLacked(project) ? Every : Depended, project);

    /// <summary>Each project built on the project <paramref name="id"/>, at the place <paramref name="at"/> gives it, and all that may be, at <paramref name="unseen"/>.</summary>
    private IEnumerable<GraphStep> OfBuiltOn(string id, string unseen, Func<string, string> at)
        => _index.BuiltOn(id).Select(project => Step(at(project), BuildsOn))
            .Concat(_index.Unseen(CodebaseAffectedIndex.LanguageOf(id)).Count == 0 ? [] : [Step(Key(unseen, CodebaseAffectedIndex.LanguageOf(id)), Holds)]);

    /// <summary>What a project taken whole leads to (<see cref="Every"/>).</summary>
    private IEnumerable<GraphStep> OfEvery(string id)
        => OfBuiltOn(id, EveryUnseen, project => Key(Every, project))
            .Concat(_index.FilesOfProject(id).Where(_index.HasTests).Select(path => Step(Key(Runs, CodeGraphIds.FileId(path)), Held)))
            .Concat(queries.PartsOf(id).Select(part => part.Path).Distinct(StringComparer.Ordinal).SelectMany(_index.GeneratedRunnersOf).Select(type => Step(Key(Runs, type), Held)));

    private IEnumerable<GraphStep> OfTested(string kind, string folder)
    {
        var (files, folders) = _index.TestsBuiltUnder(kind, folder);

        return files.Select(path => Step(Key(Runs, CodeGraphIds.FileId(path)), Held)).Concat(folders.Select(inner => Step(Key(Tested, $"{kind} {inner}"), Held)));
    }

    private IEnumerable<GraphStep> OfFolder(string folder)
    {
        var (files, folders) = _index.TestsUnder(folder);

        return files.Select(path => Step(Key(Runs, CodeGraphIds.FileId(path)), Held)).Concat(folders.Select(inner => Step(Key(Under, inner), Held)));
    }

    private IEnumerable<GraphStep> OfLanguage(string language, string folder)
    {
        var (files, folders) = _index.FilesUnder(language, folder);

        return files.Select(path => Step(Key(Whole, CodeGraphIds.FileId(path)), Held)).Concat(folders.Select(inner => Step(Key(Below, $"{language} {inner}"), Held)));
    }

    /// <summary>
    /// The tests a set's files, a file or a type run: a set's are those of each file in it; a file's those it declares in
    /// no type and those its types run - a project's, those of the types only its own code declares too; a type's those it declares or is given, and those of each type declared in it,
    /// which what a framework runs around its own tests may be run around too.
    /// </summary>
    private IEnumerable<GraphStep> OfRuns(string id)
        => queries.IsSet(id)
            ? queries.FilesOf(id).Where(_index.HasTests).Select(held => Step(Key(Runs, CodeGraphIds.FileId(held)), Held))
            : CodeGraphIds.PathOf(id) is { } path
            ? _index.TestsIn(path).Select(test => Step(RunKey(test, null), Held))
                .Concat(queries.InFile(path).Where(held => queries.KindOfNode(held) == CodeNodeKinds.Type && _index.RunsTests(held)).Select(type => Step(Key(Runs, type), Held)))
                .Concat(_index.GeneratedRunnersOf(path).Select(type => Step(Key(Runs, type), Held)))
            : _index.TestsOf(id).Select(test => Step(RunKey(test, id), RunBy))
                .Concat(_index.HeldBy(id).Where(held => queries.KindOfNode(held) == CodeNodeKinds.Type).Select(type => Step(Key(Runs, type), Held)));

    // ---- Steps ----

    /// <summary>
    /// The place the node <paramref name="id"/> is, where what an edge leads to it from is something its code does: a type
    /// as whatever makes or names it finds it, a file as what loading it does - its text, where it is no code; a declaration only
    /// generated code declares, a type too, as a member written is: what names it, or is built on it. Null for a namespace, which does nothing,
    /// and for what the view does not hold.
    /// </summary>
    private string? Does(string id) => queries.KindOfNode(id) switch
    {
        CodeNodeKinds.Type => Key(Type, id),
        CodeNodeKinds.Member or CodeNodeKinds.Section or CodeNodeKinds.Generated => Key(Declaration, id),
        CodeNodeKinds.Project => Key(Project, id),
        CodeNodeKinds.File => Key(_index.IsCode(CodeGraphIds.PathOf(id)!) ? Loaded : Content, id),
        CodeNodeKinds.Files => Key(Content, id),
        _ => null,
    };

    /// <summary><see cref="Does"/> of the node <paramref name="id"/> where all of it changed: a type with all it declares.</summary>
    private string? All(string id) => queries.KindOfNode(id) == CodeNodeKinds.Type ? Key(Whole, id) : Does(id);

    /// <summary>
    /// <paramref name="step"/>, which leads from the node <paramref name="id"/> to what names it, as the step it is
    /// (<see cref="Compiles"/>) where that is a project its own code names it for - one only that code declares among them:
    /// a project's file itself names nothing
    /// declared in code, a key of a data file alone - a property it reads (<see cref="CodeSubKinds.IsData"/>).
    /// </summary>
    private GraphStep OwnCodes(string id, GraphStep step)
        => step.Kind == CodeEdgeKinds.Uses && Parsed(step.To).As == Project && (CodeGraphGeneratedMember.Is(id) || queries.PartsOf(id).Any(part => !CodeSubKinds.IsData(part.Node.SubKind)))
            ? step with { Kind = Compiles }
            : step;

    /// <summary>
    /// Each step over an edge of <paramref name="edges"/> that is a reference bound to one declaration
    /// (<see cref="CodebaseAffectedIndex.Sure"/>) from the node <paramref name="id"/>, to the place <paramref name="at"/> says of
    /// it, none where it says none - as <paramref name="then"/> says it, where given. A step to a function several files each
    /// define is one to each of them whose code makes the reference (<see cref="CodebaseAffectedDefinitions.FilesMaking"/>).
    /// </summary>
    private IEnumerable<GraphStep> Follow(string id, IReadOnlyList<(GraphSide Side, string Kind)> edges, Func<GraphStep, string?> at, Func<string, GraphStep, GraphStep>? then = null)
    {
        // The lines of its edges, looked for once and only where a function several files define makes one of them.
        var lines = new Lazy<ILookup<(string To, GraphSide Side, string Kind), int>>(() => _index.SureAt(id, edges).SelectMany(step => step.Lines.Select(line => (step, line))).ToLookup(one => (one.step.To, one.step.Side, one.step.Kind), one => one.line));

        return _index.Sure(id, edges)
            .Select(step => (Step: step, At: at(step)))
            .Where(step => step.At is not null)
            .SelectMany(step => Places(step.Step, step.At!).Concat(WaysFrom(step.Step)).Select(place => step.Step with { To = place, Order = 0 }))
            .Select(step => then is null ? step : then(id, step));

        // Where what the node is named by has a say in what a variable is given as its file is loaded: that variable too.
        IEnumerable<string> WaysFrom(GraphStep step)
            => step.Side != GraphSide.In ? [] : queries.PartsOf(step.To).Where(part => part.Node.OnWay).Select(part => part.Path).Distinct(StringComparer.Ordinal)
                .SelectMany(path => Work.Each(lines.Value[(step.To, step.Side, step.Kind)]).Distinct().SelectMany(line => WaysIn(path) is var ways
                    && ways.ByTarget[(step.To, line, id)].ToList() is { Count: > 0 } bound ? bound
                    : ways.ByName[(step.To, line, SimpleNameOf(id))].ToList() is { Count: > 0 } named ? named : ways.ByLine[(step.To, line)])
                    .OfType<int>().Distinct().Select(way => KeyOfWay(path, way)));

        IEnumerable<string> Places(GraphStep step, string at)
            => step.Side == GraphSide.In && _index.Definitions.SeveralOf(step.To) is not null && at == Key(Declaration, step.To)
                ? _index.Definitions.FilesMaking(step.To, [.. lines.Value[(step.To, step.Side, step.Kind)]], id, SimpleNameOf(id)).Select(path => DoesIn(path, step.To)).OfType<string>()
                : [at];
    }

    /// <summary>Where a way stands (<see cref="Way"/>).</summary>
    private static string KeyOfWay(string path, int at) => Key(Way, string.Create(CultureInfo.InvariantCulture, $"{path}\0{at}"));

    /// <summary>What the way <paramref name="of"/>, by its file and its place there, leads to.</summary>
    private IEnumerable<GraphStep> OfWay(string of)
    {
        var parted = of.IndexOf('\0', StringComparison.Ordinal);
        var path = of[..parted];

        var at = int.Parse(of.AsSpan(parted + 1), NumberStyles.None, CultureInfo.InvariantCulture);

        if (queries.ExtractOf(path)?.Ways is not { } ways || at >= ways.Count)
        {
            return [];
        }

        return (ways[at].To ?? []).Select(to => Step(KeyOfWay(path, to), Holds))
            .Concat((ways[at].Variables ?? []).Select(variable => DoesIn(path, variable.Whole())).OfType<string>().Select(variable => Step(variable, MadeOf)));
    }

    /// <summary>What the references of the file at <paramref name="path"/> say of their ways, by the node each is made from and its line, with what it is bound to, and with the name it writes.</summary>
    private WaysNamed WaysIn(string path)
    {
        if (!_waysNamed.TryGetValue(path, out var named))
        {
            var references = Work.Each(queries.ExtractOf(path)?.References ?? []).Where(reference => !reference.Probe).Select(reference => (From: reference.From.Whole(), its: reference)).ToList();
            _waysNamed[path] = named = new WaysNamed(
                references.SelectMany(one => (one.its.Targets ?? []).Select(target => (Key: (one.From, one.its.Line, target), one.its.Way))).ToLookup(one => one.Key, one => one.Way),
                references.ToLookup(one => (one.From, one.its.Line, one.its.Name), one => one.its.Way),
                references.ToLookup(one => (one.From, one.its.Line), one => one.its.Way),
                references.ToLookup(one => (one.From, one.its.Name), one => one.its.Way));
        }

        return named;
    }

    private readonly Dictionary<string, WaysNamed> _waysNamed = new(StringComparer.Ordinal);

    /// <summary>The ways of the names a file writes (<see cref="WaysIn"/>), null of one that has none.</summary>
    private sealed record WaysNamed(ILookup<(string From, int Line, string Target), int?> ByTarget, ILookup<(string From, int Line, string Name), int?> ByName, ILookup<(string From, int Line), int?> ByLine, ILookup<(string From, string Name), int?> ByNode);

    /// <summary>The step a change that took a mark off (<see cref="ExtractNode.Only"/>) begins with to a test the mark had silenced.</summary>
    /// <param name="test">The test, by id.</param>
    internal static GraphStep OfSilenced(string test) => Step(Key(Declaration, test), Silenced);

    /// <summary>The step a change of what loading a file does (<see cref="ExtractNode.AtLoad"/>) begins with to what reads a variable it leaves another value in.</summary>
    /// <param name="reader">What reads it, by id.</param>
    internal static GraphStep OfReading(string reader) => Step(Key(Declaration, reader), ReadsLoaded);

    private static GraphStep Step(string to, string kind) => new(to, GraphSide.In, kind, CodeConfidences.Exact);

    /// <summary>The places of the projects the file at <paramref name="path"/> is built with; every test's where it is in none.</summary>
    private IEnumerable<string> ProjectsOf(string path)
        => _index.ProjectsOf(path).Select(project => Key(Project, project)).DefaultIfEmpty(Key(Under, string.Empty));

    /// <summary>The place of the test <paramref name="test"/> as <paramref name="type"/> runs it, or none does.</summary>
    private string RunKey(string test, string? type)
    {
        if (!_runOrders.TryGetValue((test, type), out var order))
        {
            _runOrders[(test, type)] = order = _runs.Count;
            _runs.Add((test, type));
        }

        return Key(Run, order.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>The type <paramref name="node"/> is a member of, by id; null where it is in a member, or in nothing.</summary>
    private string? TypeOf(ExtractNode node) => _index.Holder(node) is { } holder && queries.KindOfNode(holder) == CodeNodeKinds.Type ? holder : null;

    /// <summary>Whether any part of the member <paramref name="id"/> is declared in a type: told once an id, however many parts it has.</summary>
    private bool IsOfAType(string id)
    {
        if (!_ofTypes.TryGetValue(id, out var said))
        {
            _ofTypes[id] = said = queries.PartsOf(id).Any(part => TypeOf(part.Node) is not null);
        }

        return said;
    }

    /// <summary>Whether <paramref name="node"/>, a member, is its type's own, and no value's.</summary>
    private static bool IsTypes(ExtractNode node) => Is(node, CodeModifiers.Static) || Is(node, CodeModifiers.Constant);

    private static bool Is(ExtractNode node, string modifier) => node.Modifiers.Contains(modifier, StringComparer.Ordinal);

    /// <summary>What names one function or variable.</summary>
    /// <param name="Own">The steps to what names it from a file that defines it, by the definition.</param>
    /// <param name="Free">The steps to what names it from any other file, and to what else is every definition's alike.</param>
    private sealed record NamedBy(ILookup<(string Path, string Id), GraphStep> Own, IReadOnlyList<GraphStep> Free);
}

/// <summary>Which half of a gate a step is (<see cref="CodebaseAffectedPlaces.HalfOf"/>).</summary>
internal enum GateHalf
{
    /// <summary>None: a step as any other.</summary>
    None,

    /// <summary>The call's half: to what calls what the gate's member answers for.</summary>
    Call,

    /// <summary>The value's half: to what makes a value of a type that declares the gate's member.</summary>
    Value,
}
