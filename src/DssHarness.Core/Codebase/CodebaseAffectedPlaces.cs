using System.Globalization;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The places the walk of what changes affect goes through (<see cref="CodebaseAffected"/>), and the steps of each. A
/// place is a node and what of it the changes reach: what depends on a type is another matter where only what makes it
/// changed than where all it declares did, what depends on a base's member another where an override of it changed than
/// where it did itself, and what depends on a file another where its text changed than where what loading it does did.
/// So each node is gone through once for each of those, and what each is gone on from by is one rule whatever led there.
/// A place of what changed has the steps it had before and has no more (<see cref="GraphBefore.Steps"/>), so what a
/// change took out is gone through to another that one did, and to what is left.
/// </summary>
/// <param name="queries">The view walked.</param>
/// <param name="before">What the changes changed was before them.</param>
internal sealed class CodebaseAffectedPlaces(CodebaseGraphQueries queries, IReadOnlyList<GraphBefore> before)
{
    // ---- What of a node a place is ----

    /// <summary>A member or a section as it is: what its own code does or says.</summary>
    public const string Declaration = "declaration";

    /// <summary>
    /// A field or a property of a value where what it holds changed, itself or by what its code calls, reads or finds:
    /// whoever names it finds that, and so does what reads a value with no name of it - equality, a printer, a serializer -
    /// so whoever makes a value may. Where only a type it names changed, it is a <see cref="Declaration"/>.
    /// </summary>
    public const string Valued = "valued";

    /// <summary>A member something that answers for it changed: whoever asks it may be answered otherwise, though it is as it was and so is everything else that answers for it.</summary>
    public const string Raised = "raised";

    /// <summary>A type as what makes it, names it, is built on it and runs its tests finds it.</summary>
    public const string Type = "type";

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

    /// <summary>The tests below a folder, by its path.</summary>
    public const string Under = "under";

    /// <summary>The files of a language below a folder, by the language's name, a space and the folder's path.</summary>
    public const string Below = "below";

    /// <summary>The tests a type, a file or the files of a set run.</summary>
    public const string Runs = "runs";

    /// <summary>A test as a type runs it, or as none does, by its order among those met (<see cref="RunOf"/>).</summary>
    public const string Run = "run";

    /// <summary>The code that finds declarations as it runs and holds a name, by that name.</summary>
    public const string Named = "named";

    /// <summary>The code that finds declarations as it runs and names what a type is built on, by that.</summary>
    public const string Based = "based";

    /// <summary>The generated files left out of the graph's links that hold a name, by that name.</summary>
    public const string Holding = "holding";

    /// <summary>The generated files left out of the graph's links that read a file, or a set of files it is in, by its id.</summary>
    public const string Reading = "reading";

    /// <summary>A generated file left out of the graph's links.</summary>
    public const string Generated = "generated";

    /// <summary>
    /// A key a project gives a path to a program it builds to run it under (<see cref="ExtractRun.Key"/>), as what finds
    /// the program by it: whoever names it.
    /// </summary>
    public const string Located = "located";

    /// <summary>
    /// What a function makes to run where it is called - a test, a group (<see cref="CodebaseAffectedIndex.CalledIn"/>) - and
    /// what each function it calls makes so, by the function's id: a place of its own, so a function is gone through once
    /// however many groups, tests and files' tops call it, each of which steps to it alone. A set of candidates called that
    /// one such function is a member of is such a place too, by the set's id, which steps to those members: so many that
    /// call a set of many go through it once (<see cref="CodebaseAffectedIndex.MakingCalled"/>).
    /// </summary>
    public const string Made = "made";

    /// <summary>
    /// What a set of candidates (<see cref="CodeNodeKinds.Candidates"/>) is to a walk that came to it: a place of its own, by
    /// the way it was come to (<see cref="Way"/>), so a set is gone through once however many of its members, or of what
    /// names it, the walk reaches - and on by that way alone, which follows the set's kind one way only, the way it came: to
    /// what names it from a member, to each member from what names it. Its place is
    /// <c>through:&lt;way&gt; &lt;set's id&gt;</c>.
    /// </summary>
    public const string Through = "through";

    // ---- How a step no edge is leads from one place to another: what the one reached does to the one before ----

    /// <summary>It declares it, holds it, or is the project it is built with.</summary>
    private const string Holds = "holds";

    /// <summary>It is declared in it, or stands in it.</summary>
    private const string Held = "held";

    /// <summary>It runs it with itself, though nothing calls it.</summary>
    private const string RunsIt = "runs";

    /// <summary>It is run by it.</summary>
    private const string RunBy = "runBy";

    /// <summary>It may find it as it runs.</summary>
    private const string Finds = "finds";

    /// <summary>It is generated code that holds the name of it.</summary>
    private const string Names = "names";

    /// <summary>It is given a path to what the project of the program it begins builds.</summary>
    private const string Locates = "locates";

    // ---- The edges each place is gone on from by ----

    private static readonly string[] Namers = [GraphRelations.Tests, GraphRelations.Callers, GraphRelations.Users, GraphRelations.References];
    private static readonly string[] Raisers = [GraphRelations.Overrides, GraphRelations.Dispatchers];
    private static readonly string[] OfFiles = [GraphRelations.Readers, GraphRelations.IncludedBy];

    /// <summary>What calls, uses, makes or names a node, its tests first.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Naming = [.. Namers.SelectMany(GraphRelations.Edges)];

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

    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Readers = GraphRelations.Edges(GraphRelations.Readers);
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Importing = [(GraphSide.In, CodeEdgeKinds.Imports)];
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Taking = [(GraphSide.In, CodeEdgeKinds.Includes)];
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Takes = [(GraphSide.Out, CodeEdgeKinds.Includes)];
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Building = [(GraphSide.In, CodeEdgeKinds.ProjectReference)];
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Built = [(GraphSide.Out, CodeEdgeKinds.ProjectReference)];
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Bases = GraphRelations.Edges(GraphRelations.Bases);

    // ---- The ways a place goes on by edges a set of candidates may stand in ----

    /// <summary>
    /// One way a place is gone on from over edges a set of candidates may stand in: its name, the edges it follows, the place
    /// each node reached is (<paramref name="At"/>; none where it leads nowhere), and the step it is made (<paramref name="Then"/>).
    /// A set it reaches is a place of its own (<see cref="Through"/>), gone on from by the same way's edges: a way follows
    /// each kind a set may stand in (<see cref="CodeCandidateSet.MayStandIn"/>) one way only, so from a set, whose edges are
    /// all of its kind, it goes on the way it came - to what names the set where a member led to it, to each member where
    /// what names the set did - and the set's place need say no side. A way that would follow such a kind both ways is
    /// refused as it is made.
    /// </summary>
    internal sealed record Way(string Name, IReadOnlyList<(GraphSide Side, string Kind)> Edges, Func<CodebaseAffectedPlaces, GraphStep, string?> At, Func<GraphStep, GraphStep> Then)
    {
        /// <summary>The edges it follows, each kind a set of candidates may stand in one way only.</summary>
        public IReadOnlyList<(GraphSide Side, string Kind)> Edges { get; } = OneWayEach(Name, Edges);

        private static IReadOnlyList<(GraphSide Side, string Kind)> OneWayEach(string name, IReadOnlyList<(GraphSide Side, string Kind)> edges)
            => edges.GroupBy(edge => edge.Kind, StringComparer.Ordinal).FirstOrDefault(kind => CodeCandidateSet.MayStandIn(kind.Key) && kind.Select(edge => edge.Side).Distinct().Skip(1).Any()) is { } both
                ? throw new ArgumentException($"The way '{name}' follows '{both.Key}' both ways, which a set of candidates may stand in: from a set it could not tell which way it came.", nameof(edges))
                : edges;
    }

    /// <summary>What calls, uses, makes or names a node, each where what it does is.</summary>
    private static readonly Way ByNaming = new("naming", Naming, (places, step) => places.Namer(step), step => step);

    /// <summary>What a member answers for, and the other parts and half of its declaration, as raised.</summary>
    private static readonly Way ByRaisingAlike = new("raised", [.. Raising, .. Alike], (_, step) => Key(Raised, step.To), step => step);

    /// <summary>What a member answers for, as raised.</summary>
    private static readonly Way ByRaising = new("raising", Raising, (_, step) => Key(Raised, step.To), step => step);

    /// <summary>What is built on a node or answers for it, each where it is.</summary>
    private static readonly Way ByAnswering = new("answering", Answering, (places, step) => places.At(step.To), step => step);

    /// <summary>What a type is built on, as what finds declarations as it runs by it.</summary>
    private static readonly Way ByBases = new("based", Bases, (_, step) => Key(Based, step.To), step => step);

    /// <summary>What names a node and finds declarations as it runs, each as what it does: it may find what it names.</summary>
    private static readonly Way ByFinding = new("finding", Naming, (places, step) => places._index.Finds(step.To) ? places.Does(step.To) : null, step => Step(step.To, Finds, CodeConfidences.Candidates));

    /// <summary>The projects a solution is built of, each where it is.</summary>
    private static readonly Way ByBuilt = new("built", Built, (_, step) => Key(Project, step.To), step => step);

    /// <summary>The projects built on a project, each where it is: a solution, which builds no code of its own, left out.</summary>
    private static readonly Way ByBuilding = new("building", Building, (places, step) => places._index.IsSolution(step.To) ? null : Key(Project, step.To), step => step);

    private static readonly IReadOnlyDictionary<string, Way> Ways = new[] { ByNaming, ByRaisingAlike, ByRaising, ByAnswering, ByBases, ByFinding, ByBuilt, ByBuilding }.ToDictionary(way => way.Name, StringComparer.Ordinal);

    /// <summary>Whether <paramref name="place"/> is a set of candidates a walk goes through (<see cref="Through"/>).</summary>
    /// <param name="place">A place, as a walk names it.</param>
    public static bool IsThrough(string place) => Parsed(place).As.StartsWith(Through + ":", StringComparison.Ordinal);

    private readonly CodebaseAffectedIndex _index = queries.Affecting;

    private readonly ILookup<GraphAffecting, GraphWas> _was = before.SelectMany(was => was.Changes).ToLookup(was => was.Change);

    private readonly ILookup<string, GraphStep> _before = before
        .SelectMany(was => was.Steps)
        .SelectMany(from => from.Value.Select(step => (Place: from.Key, Step: step)))
        .ToLookup(from => from.Place, from => from.Step, StringComparer.Ordinal);

    private readonly ILookup<string, GraphAffectedDoubt> _doubts = before
        .SelectMany(was => was.Doubts)
        .ToLookup(at => at.Key, at => at.Value, StringComparer.Ordinal);

    private readonly Dictionary<string, IReadOnlyList<GraphStep>> _steps = new(StringComparer.Ordinal);
    private readonly List<(string Test, string? Type)> _runs = [];
    private readonly Dictionary<(string Test, string? Type), int> _runOrders = [];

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
        string[] places = queries.KindOfNode(id) switch
        {
            CodeNodeKinds.Type => [Type, Whole, Based, Runs],
            CodeNodeKinds.Member or CodeNodeKinds.Section => [Declaration, Valued, Raised],
            CodeNodeKinds.File => [Loaded, Whole, Content, Runs],
            CodeNodeKinds.Project => [Project, Taken],
            CodeNodeKinds.Files => [Content, Runs],
            _ => [],
        };

        return Work.Each(places).Select(place => Key(place, id));
    }

    /// <summary>The test a place of <see cref="Run"/> is of, and the type that runs it: null where none does.</summary>
    /// <param name="of">Its order, as the place says it.</param>
    public (string Test, string? Type) RunOf(string of) => _runs[int.Parse(of, NumberStyles.None, CultureInfo.InvariantCulture)];

    /// <summary>
    /// The node <paramref name="place"/> is of, by id; null where it is of none, or of a set (<see cref="SetOf"/>), which no
    /// answer lists - told by its id, so a set a change took a member from, which the view after it holds no more, is no
    /// node either.
    /// </summary>
    /// <param name="place">A place, as a walk names it.</param>
    public string? NodeOf(string place) => Parsed(place) switch
    {
        (Under or Below or Named or Holding or Reading or Made, _) => null,
        (Run, var of) => RunOf(of).Test,
        var (_, of) => IsSet(of) ? null : of,
    };

    /// <summary>
    /// The set <paramref name="place"/> is of, by id - of files (<see cref="CodeFileSet"/>) or of candidates
    /// (<see cref="CodeCandidateSet"/>) - told by its id, whether or not a view holds it; null where it is of none.
    /// </summary>
    /// <param name="place">A place, as a walk names it.</param>
    public static string? SetOf(string place) => Parsed(place) switch
    {
        (Under or Below or Named or Holding or Reading or Made or Run, _) => null,
        var (_, of) => IsSet(of) ? of : null,
    };

    /// <summary>Whether <paramref name="id"/>, a node's, is a set's: of files or of candidates, by its id alone.</summary>
    private static bool IsSet(string id) => CodeFileSet.IsId(id) || CodeCandidateSet.IsId(id);

    /// <summary>
    /// Each step of <paramref name="place"/>, once: told the first time it is asked, each step told a counted one
    /// (<see cref="Work.Each{T}"/>), and the same each time after.
    /// </summary>
    /// <param name="place">A place, as a walk names it.</param>
    public IReadOnlyList<GraphStep> Steps(string place)
        => _steps.TryGetValue(place, out var known) ? known : _steps[place] = [.. Work.Each(Onward(place).Concat(_before[place].Where(IsHere))).Distinct()];

    /// <summary>What <paramref name="change"/> changed was before it, once for each time it was asked what that was; none where it never was.</summary>
    /// <param name="change">A change.</param>
    public IEnumerable<GraphWas> Was(GraphAffecting change) => _was[change];

    /// <summary>The doubts there were at <paramref name="place"/> before the changes, and are no more.</summary>
    /// <param name="place">A place, as a walk names it.</param>
    public IEnumerable<GraphAffectedDoubt> DoubtsBefore(string place) => _doubts[place];

    /// <summary>
    /// The steps kept for <paramref name="place"/> that lead to a place this view does not hold (<see cref="IsHere"/>
    /// refuses them): what reached it before by them is not known, and is said where the view still holds the place
    /// (<see cref="CodebaseAffected"/>), never dropped.
    /// </summary>
    /// <param name="place">A place, as a walk names it.</param>
    public IEnumerable<GraphStep> LostBefore(string place) => _before[place].Where(step => !IsHere(step));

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
        Finds => $"may find {from} as it runs",
        Names => $"is generated code that names {from}",
        Locates => $"is given where the program {from} begins is built",
        _ => CodebaseContextPack.Phrase(step, from),
    };

    private IEnumerable<GraphStep> Onward(string place)
    {
        var (@as, of) = Parsed(place);

        return @as switch
        {
            Declaration => OfDeclaration(of),
            Valued => queries.PartsOf(of).Select(part => TypeOf(part.Node)).OfType<string>().Select(type => Step(Key(Type, type), Holds)).Prepend(Step(Key(Declaration, of), Holds)),
            Raised => Follow(of, ByNaming)
                .Concat(Follow(of, ByRaisingAlike))
                .Concat(queries.PartsOf(of).Take(1).SelectMany(part => OfGenerated(OuterOf(part.Node)))),
            Type => OfType(of),
            Whole => OfWhole(of),
            Loaded => OfLoaded(of),
            Content => OfContent(of),
            Project => OfProject(of),
            Under => OfFolder(of),
            Below => OfLanguage(Parsed(of).As, Parsed(of).Of),
            Runs => OfRuns(of),
            Named => _index.FindingByName(of).Select(Does).OfType<string>().Select(to => Step(to, Finds, CodeConfidences.Candidates)),
            Based => Follow(of, ByFinding)
                .Concat(Follow(of, ByBases)),
            Holding => _index.GeneratedHolding(of).Select(path => Step(Key(Generated, CodeGraphIds.FileId(path)), Names, CodeConfidences.Candidates)),
            Reading => _index.GeneratedReading(of).Select(path => Step(Key(Generated, CodeGraphIds.FileId(path)), CodeEdgeKinds.Reads, CodeConfidences.Candidates)),
            Located => Follow(of, ByNaming),
            Made => _index.MadeBy(of).Select(At).OfType<string>().Select(made => Step(made, Held))
                .Concat(_index.MakingCalled(of).Select(function => Step(Key(Made, function), Held))),
            _ when @as.Split(':') is [Through, var way] => Follow(of, Ways[way]),
            _ => [],
        };
    }

    // ---- The steps of each place ----

    /// <summary>The steps of <paramref name="change"/>, once each, each told a counted step (<see cref="Work.Each{T}"/>).</summary>
    /// <param name="change">A change.</param>
    public IReadOnlyList<GraphStep> Began(GraphAffecting change) => [.. Work.Each(OfChange(change)).Distinct()];

    /// <summary>The step to the project <paramref name="id"/> names, as what a doubt is of.</summary>
    /// <param name="id">A project's id, the view's.</param>
    public static GraphStep OfDoubt(string id) => Step(Key(Project, id), Holds);

    /// <summary>The step to every test the tree holds: those below its root (<see cref="Under"/>), as each test's that is in no project.</summary>
    public static GraphStep OfEveryTest() => Step(Key(Under, string.Empty), Holds);

    /// <summary>
    /// What a change begins at. A declaration changed or added is it - a type with all it declares, for its own lines say
    /// what that is; a value's field or property as what it holds. A change that names none is one of what loading the
    /// file does, for its other lines are its imports and what it does outside its declarations. The file's text is
    /// changed by each, and a file the tree holds no more is in every set its path was. What it began at as it was before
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
            yield return Step(Key(Whole, change.Id), Holds);
        }
        else if (Does(change.Id) is { } changed)
        {
            yield return Step(changed, Holds);
        }

        yield return Step(Key(Content, file), Holds);

        foreach (var step in _was[change].SelectMany(was => was.Began).Where(IsHere))
        {
            yield return step;
        }
    }

    /// <summary>Whether <paramref name="step"/>, of a view before, leads to a place of this one, or to one that still says something of what changed; one it refuses is a doubt said (<see cref="LostBefore"/>), never dropped.</summary>
    private bool IsHere(GraphStep step)
        => Parsed(step.To) is var (@as, of)
            && (@as is Under or Below or Named or Holding or Reading || _before.Contains(step.To) || _doubts.Contains(step.To) || queries.KindOfNode(of) is not null);

    private IEnumerable<GraphStep> OfDeclaration(string id)
        => Follow(id, ByNaming)
            .Concat(Follow(id, ByRaising))
            .Concat(Follow(id, ByAnswering))
            .Concat(queries.PartsOf(id).SelectMany(part => OfDeclared(id, part.Path, part.Node)));

    /// <summary>What <paramref name="node"/>, a member or a section the file at <paramref name="path"/> declares, leads to by its marks and where it stands.</summary>
    private IEnumerable<GraphStep> OfDeclared(string id, string path, ExtractNode node)
    {
        var file = CodeGraphIds.FileId(path);
        var holder = _index.Holder(node);
        var type = TypeOf(node);

        if (node.WithHolder)
        {
            // What a type's own code, and no value's, does is done before any of its members is reached.
            yield return Step(type is not null ? Key(IsTypes(node) ? Whole : Type, type) : holder is not null ? Key(Declaration, holder) : Key(Loaded, file), RunsIt);
        }
        else if (type is not null && node is { Listed: null, Test: false } && (node.Found || (_index.IsHandedOn(type) && !IsTypes(node) && !IsKept(node))))
        {
            // Code the graph does not link may call it: on a value of its type, which whoever makes one gave it, or by its type.
            yield return Step(Key(Type, type), Holds);
        }

        if ((node.Top && !node.WithHolder) || node.Textual)
        {
            yield return Step(Key(Loaded, file), Holds);
        }

        if (node.WithProject)
        {
            foreach (var project in ProjectsOf(path))
            {
                yield return Step(project, RunsIt);
            }
        }

        // A program is run as a process by what finds it, which no edge of code reaches: by each key a project that builds
        // the program's to run it gives a path to it under, and what names that key. Where none does, it is a doubt.
        if (node.Entry)
        {
            foreach (var key in _index.ProjectsOf(path).SelectMany(_index.ProgramRunnersOf).SelectMany(runner => runner.Keys).Distinct(StringComparer.Ordinal))
            {
                yield return Step(Key(Located, key), Locates);
            }
        }

        // A part of a document or of a data file is its file's text, which what loads a file of code too - a component
        // that holds a style sheet - loads with the rest; and it is no name code finds a declaration by.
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
            foreach (var held in _index.HeldBy(id).Select(At).OfType<string>())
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

        foreach (var step in OfName(node.Name, OuterOf(node)))
        {
            yield return step;
        }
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
                yield return Step(Key(Type, type), RunsIt);
            }
        }
    }

    /// <summary>What a declaration named <paramref name="name"/> leads to by its name: what may find it by that, and the generated code that names <paramref name="outer"/> (<see cref="OuterOf"/>).</summary>
    private IEnumerable<GraphStep> OfName(string name, string outer)
        => _index.FindingByName(name).Any() ? OfGenerated(outer).Prepend(Step(Key(Named, name), Holds)) : OfGenerated(outer);

    /// <summary>What leads to the generated code that holds the name <paramref name="outer"/>.</summary>
    private IEnumerable<GraphStep> OfGenerated(string outer) => _index.GeneratedHolding(outer).Any() ? [Step(Key(Holding, outer), Holds)] : [];

    /// <summary>The name code names <paramref name="node"/> by first: its type's, or its own where it is in none.</summary>
    private string OuterOf(ExtractNode node)
        => TypeOf(node) is { } type ? queries.PartsOf(type).Select(part => part.Node.Name).FirstOrDefault(node.Name) : node.Name;

    private IEnumerable<GraphStep> OfType(string id)
    {
        var parts = queries.PartsOf(id);

        return Follow(id, ByNaming)
            .Concat(Follow(id, ByAnswering))
            .Concat(Follow(id, ByBases))
            .Concat(parts.Where(part => part.Node.WithProject).SelectMany(part => ProjectsOf(part.Path)).Select(project => Step(project, RunsIt)))
            .Concat(parts.Take(1).SelectMany(part => OfName(part.Node.Name, part.Node.Name)))
            .Concat(OfRuns(id).Take(1).Select(_ => Step(Key(Runs, id), RunsIt)));
    }

    private IEnumerable<GraphStep> OfWhole(string id)
        => CodeGraphIds.PathOf(id) is { } path
            ? queries.InFile(path).Where(held => held != id).Select(All).OfType<string>().Select(held => Step(held, Held)).Prepend(Step(Key(Content, id), Holds))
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
            foreach (var step in Follow(id, Importing, to => CodeGraphIds.PathOf(to.To) is { } importer && _index.IsCode(importer) ? Key(Loaded, to.To) : null))
            {
                yield return step;
            }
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
    /// What a file, or a set of files, leads to where its text changed: what reads it, and the sets it is in; what
    /// generated code the graph does not link reads it by; each project that takes it in, and no further; what imports it -
    /// but for code that imports code, which is reached by what that declares, and by what loading it does - the project
    /// it declares; and, of a file every test below its directory runs with (<see cref="FileExtract.TestsBelow"/>), those
    /// tests, whatever project holds them, or none.
    /// </summary>
    private IEnumerable<GraphStep> OfContent(string id)
    {
        var path = CodeGraphIds.PathOf(id);
        var code = path is not null && _index.IsCode(path);

        return Follow(id, Readers, to => Does(to.To))
            .Concat((path is null ? [] : _index.ReadInGenerated(path)).Select(read => Step(Key(Reading, read), Holds)))
            .Concat(Follow(id, Taking, to => queries.IsSet(to.To) ? Key(Content, to.To) : Key(Taken, to.To)))
            .Concat(Follow(id, Importing, to => Importer(to.To)))
            .Concat((path is null ? [] : queries.InFile(path)).Where(held => queries.KindOfNode(held) == CodeNodeKinds.Project).Select(held => Step(Key(Project, held), Held)))
            .Concat(path is not null && queries.ExtractOf(path) is { TestsBelow: true } ? [Step(Key(Under, CodeGraphIds.DirectoryOf(path)), Holds)] : []);

        string? Importer(string to)
            => CodeGraphIds.PathOf(to) is not { } importer || !_index.IsCode(importer) ? Key(Content, to)
                : code ? null
                : Key(_index.HandsOn(importer) ? Loaded : Whole, to);
    }

    private IEnumerable<GraphStep> OfProject(string id)
        => _index.IsSolution(id)
            ? Follow(id, ByBuilt)
            : Follow(id, ByBuilding)
                .Concat(_index.FoldersOf(id).Select(folder => Step(Key(Under, folder), Held)))
                .Concat(Follow(id, Takes, to => queries.IsSet(to.To) || _index.HasTests(CodeGraphIds.PathOf(to.To)!) ? Key(Runs, to.To) : null).Select(step => Step(step.To, Held)));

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
    /// no type and those its types run; a type's those it declares or is given, and those of each type declared in it,
    /// which what a framework runs around its own tests may be run around too.
    /// </summary>
    private IEnumerable<GraphStep> OfRuns(string id)
        => queries.IsSet(id)
            ? queries.FilesOf(id).Where(_index.HasTests).Select(held => Step(Key(Runs, CodeGraphIds.FileId(held)), Held))
            : CodeGraphIds.PathOf(id) is { } path
            ? _index.TestsIn(path).Select(test => Step(RunKey(test, null), Held))
                .Concat(queries.InFile(path).Where(held => queries.KindOfNode(held) == CodeNodeKinds.Type && _index.RunsTests(held)).Select(type => Step(Key(Runs, type), Held)))
            : _index.TestsOf(id).Select(test => Step(RunKey(test, id), RunBy))
                .Concat(_index.HeldBy(id).Where(held => queries.KindOfNode(held) == CodeNodeKinds.Type).Select(type => Step(Key(Runs, type), Held)));

    // ---- Steps ----

    /// <summary>
    /// The place the node <paramref name="id"/> is, where what an edge leads to it from is something its code does: a type
    /// as whatever makes or names it finds it, a file as what loading it does - its text, where it is no code. Null for a
    /// namespace, which does nothing, and for what the view does not hold.
    /// </summary>
    private string? At(string id) => queries.KindOfNode(id) switch
    {
        CodeNodeKinds.Type => Key(Type, id),
        CodeNodeKinds.Member or CodeNodeKinds.Section => Key(Declaration, id),
        CodeNodeKinds.Project => Key(Project, id),
        CodeNodeKinds.File => Key(_index.IsCode(CodeGraphIds.PathOf(id)!) ? Loaded : Content, id),
        CodeNodeKinds.Files => Key(Content, id),
        _ => null,
    };

    /// <summary><see cref="At"/> of the node <paramref name="id"/> where all of it changed: a type with all it declares.</summary>
    private string? All(string id) => queries.KindOfNode(id) == CodeNodeKinds.Type ? Key(Whole, id) : At(id);

    /// <summary><see cref="At"/> of the node <paramref name="id"/> where what its own code does changed: a value's field or property as what it holds.</summary>
    private string? Does(string id)
        => queries.PartsOf(id).Any(part => part.Node is { Kind: CodeNodeKinds.Member, MinArity: null, Listed: null, Test: false } && !IsTypes(part.Node) && TypeOf(part.Node) is not null)
            ? Key(Valued, id)
            : At(id);

    /// <summary>The place of what <paramref name="step"/> says calls, uses, makes or names a node: as what it does, but where it only names the node's type.</summary>
    private string? Namer(GraphStep step) => step.Kind == CodeEdgeKinds.References ? At(step.To) : Does(step.To);

    /// <summary>Each step over one of <paramref name="edges"/> from the node <paramref name="id"/>, to the place <paramref name="at"/> says of it; none where it says none.</summary>
    private IEnumerable<GraphStep> Follow(string id, IReadOnlyList<(GraphSide Side, string Kind)> edges, Func<GraphStep, string?> at)
        => queries.StepsBySet(id, edges).Select(step => (Step: step, At: at(step))).Where(step => step.At is not null).Select(step => step.Step with { To = step.At!, Order = 0 });

    /// <summary>
    /// Each step <paramref name="way"/> makes from the node <paramref name="id"/> - a set of candidates gone on from among
    /// them, the way it came (<see cref="Way"/>) - each to the place the way says of what it reaches, and to the place of a
    /// set of candidates it reaches (<see cref="Through"/>), which goes on by the way alone.
    /// </summary>
    private IEnumerable<GraphStep> Follow(string id, Way way)
        => queries.StepsWalked(id, way.Edges)
            .Select(step => (Step: step, At: queries.IsCandidates(step.To) ? Key($"{Through}:{way.Name}", step.To) : way.At(this, step)))
            .Where(step => step.At is not null)
            .Select(step => way.Then(step.Step with { To = step.At!, Order = 0 }));

    private static GraphStep Step(string to, string kind, string confidence = CodeConfidences.Exact) => new(to, GraphSide.In, kind, confidence);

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

    /// <summary>Whether <paramref name="node"/>, a member, is its type's own, and no value's.</summary>
    private static bool IsTypes(ExtractNode node) => Is(node, CodeModifiers.Static) || Is(node, CodeModifiers.Constant);

    /// <summary>Whether <paramref name="node"/>, a member, is kept to its type or its library, so nothing outside the tree calls it.</summary>
    private static bool IsKept(ExtractNode node) => node.SeenIn is not null || Is(node, CodeModifiers.Private);

    private static bool Is(ExtractNode node, string modifier) => node.Modifiers.Contains(modifier, StringComparer.Ordinal);
}
